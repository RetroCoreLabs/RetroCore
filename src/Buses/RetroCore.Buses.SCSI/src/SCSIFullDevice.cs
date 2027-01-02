//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The base of a SCSI target: everything a target does on the bus, from its selection to BUS FREE.
// This file holds the connection and the byte handshake. SCSIFullDevice.Messages.cs holds the
// message system, SCSIFullDevice.Commands.cs what happens when a command has come, and
// SCSIFullDevice.Sense.cs the sense store.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
//
// The course of one connection:
//
//   BUS FREE ──selected──> look again one bus settle delay later ──> drive BSY
//        ──SEL false──> ATN true ? MESSAGE OUT : COMMAND
//   COMMAND ──last byte──> OnCommand, command delay, then the device type lines up its steps
//   steps:  DATA IN / DATA OUT, STATUS, MESSAGE IN (COMMAND COMPLETE), BUS FREE
//   ATN true when ACK falls after a byte ──> MESSAGE OUT, then on from where the target was
//   RST true at any time ──> let go of everything, reset
//
// One byte, the asynchronous handshake of S1 5.1.5.1, p.36:
//
//   towards the initiator:  byte on the data lines, REQ ─ ACK seen ─> REQ off ─ ACK off ─> done
//   towards the target:     REQ ─ ACK seen, byte read ─> REQ off ─ ACK off ─> done

using RetroCore.Abstractions.Storage;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The base of a SCSI target.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A device type (a disk, a tape) is built on this type and writes <see cref="ExecuteCommand"/>:
    /// it reads the command bytes and lines up the steps of the answer. The base does the rest:
    /// selection, messages, the bytes of the command, each byte of each step, status and
    /// COMMAND COMPLETE, unit attention, and the sense data kept for the initiator.
    /// </para>
    /// <para>
    /// When the target acts. A target acts when it is told that a line it watches has changed, and
    /// when a wait in bus clocks is over. The waits are those of the standard
    /// (<see cref="ScsiBusTimes"/>). Where a wait is zero clocks, because the bus has zero waits or
    /// the target has no clock speed, the target goes on at once, inside the call that told it. One wait
    /// always ends in a later bus clock: after a target has seen its selection it looks again before it
    /// answers (S1 5.1.3.5, p.34), and the second look is a clock later at the soonest.
    /// </para>
    /// <para>
    /// A target of this type never arbitrates, never disconnects and never reselects; the
    /// standard leaves all three to the maker of a target (S1 5.1.4, p.34).
    /// </para>
    /// </remarks>
    public partial class SCSIFullDevice : SCSIDevice
    {
        // The size of the main store. The longest answer a target sends from it is a list of mode
        // pages or of defects; no document gives a size, and this one is the program's own.
        private const int MainStoreSize = 4096;

        // The value of _phase while the target drives no phase lines.
        private const uint NoPhase = uint.MaxValue;

        private const uint Busy = (uint)SCSIControl.Busy;
        private const uint Select = (uint)SCSIControl.Select;
        private const uint Request = (uint)SCSIControl.Request;
        private const uint Acknowledge = (uint)SCSIControl.Acknowledge;
        private const uint Attention = (uint)SCSIControl.Attention;
        private const uint Reset = (uint)SCSIControl.Reset;
        private const uint Input = (uint)SCSIControl.Input;

        // Fields and not properties from here on: they are read for every byte on the bus.

        /// <summary>
        /// The working state of the target.
        /// </summary>
        internal TargetState State = new TargetState();

        /// <summary>
        /// The main store: the command bytes, and short answers of the device type.
        /// </summary>
        internal ByteStore MainStore = new ByteStore(MainStoreSize);

        // True while the target is working through a change; a change that comes in meanwhile
        // (another device answers inside the target's own line write) is looked at right after.
        private bool _working;
        private bool _lookAgain;

        // True from the first sight of RST until RST is seen false again, so that one reset of the
        // bus resets the target once.
        private bool _resetSeen;

        // The phase lines the target drives, or NoPhase.
        private uint _phase = NoPhase;

        // The status byte and the message byte that are being sent.
        private byte _statusByte;
        private byte _messageByte;

        /// <summary>
        /// A listener to the commands that come to a target.
        /// </summary>
        /// <param name="cdb">
        /// The store that holds the command bytes, from its first byte. It is the target's own
        /// store: a listener that keeps the bytes copies them.
        /// </param>
        /// <param name="size">
        /// The number of command bytes.
        /// </param>
        public delegate void CommandObserver(byte[] cdb, int size);

        /// <summary>
        /// Raised when a whole command has come, before it is carried out.
        /// </summary>
        public event CommandObserver? OnCommand;

        /// <summary>
        /// Makes a target and puts it on a bus.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="scsiId">
        /// The SCSI ID of the target, 0 to 7.
        /// </param>
        /// <param name="clockSpeed">
        /// The speed of the bus clock in clocks a second, or 0 when it is not known.
        /// </param>
        public SCSIFullDevice(SCSIBus bus, byte scsiId, int clockSpeed = 0)
            : base(bus, scsiId, clockSpeed)
        {
            ClearSense();
            RaiseUnitAttention(SCSIAdditionalSenseCodes.PowerOnResetOrBusDeviceResetOccurred);
            WatchForSelection();
        }

        /// <summary>
        /// The name of the controller this target belongs to, as the storage calls are given it.
        /// </summary>
        public string ControllerId { get; set; } = string.Empty;

        /// <summary>
        /// The number of this target on its controller, as the storage calls are given it.
        /// </summary>
        public int DeviceUnit { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the target checks the parity of what it is
        /// sent.
        /// </summary>
        /// <value>
        /// False, the value at start: parity is a system option (S1 4.6, p.27), and a bus with a
        /// device that does not drive the parity line has none. True: a selection with bad parity
        /// is not answered, a message with bad parity is asked for again, and a command or data
        /// byte with bad parity ends the command. The target drives the parity line with every
        /// byte it sends, whatever this value.
        /// </value>
        public bool ChecksParity { get; set; }

        /// <summary>
        /// Gets or sets the call that reads from the storage behind the target.
        /// </summary>
        public BlockReadDelegate? BlockReadCallback { get; set; }

        /// <summary>
        /// Gets or sets the call that writes to the storage behind the target.
        /// </summary>
        public BlockWriteDelegate? BlockWriteCallback { get; set; }

        /// <summary>
        /// Gets or sets the call that says whether a medium is in.
        /// </summary>
        public IsMountedDelegate? IsMountedCallback { get; set; }

        /// <summary>
        /// Gets or sets the call that describes the storage behind the target.
        /// </summary>
        public DeviceInfoDelegate? DeviceInfoCallback { get; set; }

        private ConnectionState Place => State.Connection & ConnectionState.PlaceMask;

        private ConnectionState Handshake => State.Connection & ConnectionState.HandshakeMask;

        /// <inheritdoc/>
        public override void DeviceStart()
        {
        }

        /// <summary>
        /// Sets the target back to its state at power-on: off the bus, no command, no steps, no
        /// sense data, and unit attention for every initiator when <see cref="UnitAttention"/> is
        /// on.
        /// </summary>
        /// <remarks>
        /// This is the hard reset of S1 5.2.2.1, p.39. A device type that overrides it calls this
        /// one first.
        /// </remarks>
        public override void DeviceReset()
        {
            ReleaseBus();
            ClearSense();
            _allegiance = NoAllegiance;
            RaiseUnitAttention(SCSIAdditionalSenseCodes.PowerOnResetOrBusDeviceResetOccurred);
        }

        /// <inheritdoc/>
        public override void ControlLinesChanged()
        {
            Work();
        }

        /// <summary>
        /// Gives one byte of a store. The target asks for each byte it sends at the moment it puts
        /// the byte on the data lines.
        /// </summary>
        /// <param name="id">
        /// The store.
        /// </param>
        /// <param name="pos">
        /// The position of the byte.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// The store is not one the base holds; the device type must give its bytes.
        /// </exception>
        public virtual byte GetByteToSend(TargetStore id, int pos)
        {
            switch (id)
            {
                case TargetStore.Main:
                    return MainStore[pos];
                case TargetStore.Sense:
                    return SenseStore[pos];
                case TargetStore.SenseAnswer:
                    return _senseAnswer[pos];
                default:
                    throw new InvalidOperationException(
                        DeviceName + ": the base of a SCSI target holds no store " + (int)id + " to send from.");
            }
        }

        /// <summary>
        /// Takes one byte for a store. The target hands over each byte it receives at the moment ACK rises.
        /// </summary>
        /// <param name="id">
        /// The store.
        /// </param>
        /// <param name="pos">
        /// The position of the byte.
        /// </param>
        /// <param name="data">
        /// The byte.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The store is not one the base takes bytes into; the device type must take them.
        /// </exception>
        /// <remarks>
        /// Command bytes come this way into the main store.
        /// </remarks>
        public virtual void TakeReceivedByte(TargetStore id, int pos, byte data)
        {
            switch (id)
            {
                case TargetStore.Main:
                    MainStore[pos] = data;
                    break;
                case TargetStore.Sense:
                    SenseStore[pos] = data;
                    break;
                default:
                    throw new InvalidOperationException(
                        DeviceName + ": the base of a SCSI target holds no store " + (int)id + " to take bytes into.");
            }
        }

        /// <summary>
        /// Called when the target has met a hard reset that came over the bus: RST, or a BUS DEVICE RESET
        /// message (S2 6.6.3, p.56 gives that message the effect of a hard reset).
        /// </summary>
        /// <remarks>
        /// <see cref="DeviceReset"/> has already been made. The base does nothing here.
        /// </remarks>
        internal virtual void BusWasReset()
        {
        }

        /// <inheritdoc/>
        internal override void Clock()
        {
            if (State.WaitClocks > 0 && --State.WaitClocks == 0)
            {
                Work();
            }
        }

        /// <inheritdoc/>
        internal override long ClocksUntilStep()
        {
            return State.WaitClocks > 0 ? State.WaitClocks : long.MaxValue;
        }

        /// <inheritdoc/>
        internal override void SkipClocks(long clocks)
        {
            if (State.WaitClocks > 0)
            {
                State.WaitClocks -= clocks;
            }
        }

        /// <summary>
        /// Lines up the end of a command: the status byte, the COMMAND COMPLETE message and
        /// BUS FREE (S1 5.5.2, p.45: COMMAND COMPLETE follows the status, and the target then
        /// goes to BUS FREE).
        /// </summary>
        /// <param name="status">
        /// The status byte.
        /// </param>
        internal void CompleteWithStatus(SCSIStatus status)
        {
            State.PushStep(StepKind.Status, (int)status, 0);
            State.PushStep(StepKind.MessageIn, (int)SCSIMessages.CommandComplete, 0);
            State.PushStep(StepKind.BusFree, 0, 0);
        }

        /// <summary>
        /// Lines up a DATA IN phase.
        /// </summary>
        /// <param name="buf">
        /// The store the bytes are sent from.
        /// </param>
        /// <param name="size">
        /// The number of bytes. With 0 there is no phase.
        /// </param>
        internal void SendData(TargetStore buf, int size)
        {
            State.PushStep(StepKind.DataIn, (int)buf, size);
        }

        /// <summary>
        /// Lines up a DATA OUT phase.
        /// </summary>
        /// <param name="buf">
        /// The store the bytes go into, as a number of <see cref="TargetStore"/>.
        /// </param>
        /// <param name="size">
        /// The number of bytes. With 0 there is no phase.
        /// </param>
        internal void ReceiveData(int buf, int size)
        {
            State.PushStep(StepKind.DataOut, buf, size);
        }

        /// <summary>
        /// Ends the data phase that is running, before all its bytes have moved: when the
        /// handshake of the present byte is done the target takes the next step of the line.
        /// Outside a data phase nothing happens.
        /// </summary>
        internal void EndDataPhase()
        {
            ConnectionState place = Place;
            if (place == ConnectionState.DataIn || place == ConnectionState.DataOut)
            {
                State.Connection = ConnectionState.TakeNextStep | Handshake;
            }
        }

        /// <summary>
        /// Says whether a medium is in the drive.
        /// </summary>
        /// <returns>
        /// The answer of <see cref="IsMountedCallback"/>; false when there is none.
        /// </returns>
        internal bool HasMedia()
        {
            IsMountedDelegate? isMounted = IsMountedCallback;
            return isMounted != null && isMounted(ControllerId, DeviceUnit);
        }

        /// <summary>
        /// Gives the wait between two bytes of one phase, in bus clocks. No document has this wait: it
        /// stands for the speed of a drive.
        /// </summary>
        /// <returns>
        /// The clocks.
        /// </returns>
        /// <remarks>
        /// The base has none.
        /// </remarks>
        internal virtual int ClocksBetweenBytes()
        {
            return 0;
        }

        /// <summary>
        /// Gives the wait between the last byte of the present command and the first step of its answer, in
        /// bus clocks.
        /// </summary>
        /// <returns>
        /// The clocks.
        /// </returns>
        /// <remarks>
        /// No document has this wait: it stands for the seek time of a drive. The base has none.
        /// </remarks>
        internal virtual int ClocksBeforeAnswer()
        {
            return 0;
        }

        // The three phase lines for a place in the connection (S1 Table 5-1, p.35).
        private static uint PhaseOf(ConnectionState place)
        {
            switch (place)
            {
                case ConnectionState.DataIn:
                    return (uint)SCSIControl.PhaseDataIn;
                case ConnectionState.Command:
                    return (uint)SCSIControl.PhaseCommand;
                case ConnectionState.Status:
                    return (uint)SCSIControl.PhaseStatus;
                case ConnectionState.MessageOut:
                    return (uint)SCSIControl.PhaseMessageOut;
                case ConnectionState.MessageIn:
                    return (uint)SCSIControl.PhaseMessageIn;
                default:
                    return (uint)SCSIControl.PhaseDataOut;
            }
        }

        private void SetPlace(ConnectionState place)
        {
            State.Connection = place;
        }

        private void SetHandshake(ConnectionState step)
        {
            State.Connection = (State.Connection & ConnectionState.PlaceMask) | step;
        }

        // Looks at the lines and does what follows from them, until the target has to wait for a
        // line or a clock.
        private void Work()
        {
            if (_working)
            {
                // The target is inside one of its own line writes and another device has answered
                // at once. The answer is looked at when the write is done.
                _lookAgain = true;
                return;
            }

            _working = true;
            try
            {
                do
                {
                    _lookAgain = false;
                    Step();
                }
                while (_lookAgain);
            }
            finally
            {
                _working = false;
            }
        }

        private void Step()
        {
            uint lines = Bus.ControlRead();

            if ((lines & Reset) != 0)
            {
                // The reset condition: every device lets go of every line but RST, and a hard
                // reset clears what was going on (S1 5.2.2, p.39).
                if (!_resetSeen)
                {
                    _resetSeen = true;
                    DeviceReset();
                    BusWasReset();
                }

                return;
            }

            _resetSeen = false;

            switch (Place)
            {
                case ConnectionState.Idle:
                    if (IsSelected(lines))
                    {
                        // Selected when SEL and the own ID bit are true and BSY and I/O false
                        // for at least a bus settle delay (S1 5.1.3.3, p.33). The target looks
                        // again when the delay is over, and never sooner than the next clock.
                        SetPlace(ConnectionState.SelectionSettle);
                        State.WaitClocks = Math.Max(1, ClocksOf(ScsiBusTimes.BusSettleDelayNs));
                    }

                    break;

                case ConnectionState.SelectionSettle:
                    if (State.WaitClocks == 0)
                    {
                        AnswerSelection(lines);
                    }

                    break;

                case ConnectionState.WaitSelectOff:
                    if ((lines & Select) == 0)
                    {
                        BeginConnection(lines);
                    }

                    break;

                case ConnectionState.CommandDelay:
                    if (State.WaitClocks == 0)
                    {
                        CarryOutCommand();
                    }

                    break;

                default:
                    StepByte(lines);
                    break;
            }
        }

        // True when the lines show a selection of this target.
        private bool IsSelected(uint lines)
        {
            // SEL true, BSY false, and I/O false: with I/O true it is a reselection of an
            // initiator (S1 5.1.3.3, p.33; 5.1.4, p.34).
            if ((lines & (Select | Busy | Input)) != Select)
            {
                return false;
            }

            // With parity in use a selection with bad parity is not answered (S1 5.1.3.3, p.33;
            // S2 6.1.3, p.41).
            if (ChecksParity && !Bus.ParityIsGood())
            {
                return false;
            }

            // The own ID bit, and no more than two ID bits in all: a target does not answer when
            // more than two are on the data lines (S1 5.1.3.3, p.33). One bit alone is the
            // initiator that does not show its own ID (S1 5.1.3.4, p.33).
            byte ids = Bus.DataRead();
            return (ids & (1 << ScsiId)) != 0 && System.Numerics.BitOperations.PopCount(ids) <= 2;
        }

        private void AnswerSelection(uint lines)
        {
            // The selection must still hold when the target answers (S1 5.1.3.5, p.34).
            if (!IsSelected(lines))
            {
                SetPlace(ConnectionState.Idle);
                return;
            }

            // The other bit on the data lines is the initiator.
            int others = Bus.DataRead() & ~(1 << ScsiId);
            State.InitiatorId = others == 0 ? -1 : System.Numerics.BitOperations.Log2((uint)others);

            SetPlace(ConnectionState.WaitSelectOff);
            Bus.ControlWait(BusSlot, SCSIControl.Select | SCSIControl.Acknowledge | SCSIControl.Reset, SCSIControl.All);
            if (ScsiTrace)
            {
                LogMasked(LogMask.Control, $"selected by initiator {State.InitiatorId}");
            }

            Bus.ControlWrite(BusSlot, SCSIControl.Busy, SCSIControl.Busy);
        }

        // The initiator has let go of SEL: the connection stands. S2 6.1.3, p.41 has the target
        // wait for this before it raises REQ.
        private void BeginConnection(uint lines)
        {
            State.IdentifyMessage = 0;
            State.ClearSteps();
            _phase = NoPhase;
            BeginMessages();

            if ((lines & Attention) != 0)
            {
                // ATN at selection: the first phase is MESSAGE OUT (S1 5.5.1, p.43-44).
                _firstMessage = true;
                BeginMessageOut();
            }
            else
            {
                BeginCommand();
            }
        }

        // Lets go of every line and waits for the next selection: the BUS FREE phase
        // (S1 5.1.1, p.31-32).
        private void ReleaseBus()
        {
            SetPlace(ConnectionState.Idle);
            State.WaitClocks = 0;
            State.ClearSteps();
            _phase = NoPhase;
            _inquiryOfMissingUnit = false;

            if (BusSlot < 0)
            {
                return;
            }

            WatchForSelection();
            Bus.DataWrite(BusSlot, 0);
            Bus.ControlWrite(BusSlot, 0, SCSIControl.All);
        }

        private void WatchForSelection()
        {
            if (BusSlot >= 0)
            {
                Bus.ControlWait(BusSlot, SCSIControl.Select | SCSIControl.Busy | SCSIControl.Reset, SCSIControl.All);
            }
        }

        // Starts the handshake of one byte of the phase the place belongs to.
        private void BeginByte()
        {
            uint phase = PhaseOf(Place);
            SetHandshake(ConnectionState.WaitPhaseSettle);

            if (phase != _phase)
            {
                // A new phase. The phase lines must be steady for a bus settle delay before the
                // first REQ (S1 5.1.5, p.36). When the direction turns towards the initiator the
                // target also waits a data release delay before it drives the data lines
                // (S1 5.1.10, p.38).
                bool turnsIn = (phase & Input) != 0 && (_phase == NoPhase || (_phase & Input) == 0);
                long wait = ClocksOf(ScsiBusTimes.BusSettleDelayNs);
                if (turnsIn)
                {
                    wait += ClocksOf(ScsiBusTimes.DataReleaseDelayNs);
                }

                _phase = phase;
                State.WaitClocks = wait;
                Bus.DataWrite(BusSlot, 0);
                Bus.ControlWrite(BusSlot, (SCSIControl)phase, SCSIControl.PhaseMask);
            }
            else
            {
                State.WaitClocks = ClocksBetweenBytes();
            }

            if (State.WaitClocks == 0)
            {
                PutByteOnBus();
            }
        }

        private void PutByteOnBus()
        {
            if ((_phase & Input) != 0)
            {
                // Towards the initiator: the byte goes on the data lines, with odd parity
                // (S1 4.6, p.27), a deskew delay and a cable skew delay before REQ
                // (S1 5.1.5.1, p.36).
                byte data = NextByteToSend();
                Bus.DataWriteWithParity(BusSlot, data, SCSIBus.OddParity(data));

                long skew = ClocksOf(ScsiBusTimes.DeskewDelayNs + ScsiBusTimes.CableSkewDelayNs);
                if (skew > 0)
                {
                    SetHandshake(ConnectionState.SendWaitDeskew);
                    State.WaitClocks = skew;
                    return;
                }
            }

            RaiseRequest();
        }

        private void RaiseRequest()
        {
            SetHandshake((_phase & Input) != 0 ? ConnectionState.SendWaitAcknowledgeOn : ConnectionState.ReceiveWaitAcknowledgeOn);
            Bus.ControlWrite(BusSlot, SCSIControl.Request, SCSIControl.Request);
        }

        private byte NextByteToSend()
        {
            switch (Place)
            {
                case ConnectionState.Status:
                    return _statusByte;

                case ConnectionState.MessageIn:
                    return _messageByte;

                default:
                    int position = State.DataPosition++;
                    byte data = GetByteToSend(State.DataStore, position);
                    if (_inquiryOfMissingUnit && position == 0)
                    {
                        // The INQUIRY data of a unit the target has not: byte 0 says "no device
                        // on this unit" (S2 8.2.5.1, p.97; 7.5.3, p.75). The rest is the device
                        // type's own INQUIRY data.
                        _inquiryOfMissingUnit = false;
                        data = InquiryNoUnit;
                    }

                    return data;
            }
        }

        // One look at the lines while a byte is moving.
        private void StepByte(uint lines)
        {
            switch (Handshake)
            {
                case ConnectionState.WaitPhaseSettle:
                    if (State.WaitClocks == 0)
                    {
                        PutByteOnBus();
                    }

                    break;

                case ConnectionState.SendWaitDeskew:
                    if (State.WaitClocks == 0)
                    {
                        RaiseRequest();
                    }

                    break;

                case ConnectionState.ReceiveWaitAcknowledgeOn:
                    if ((lines & Acknowledge) != 0)
                    {
                        // ACK: the byte on the data lines is good now (S1 5.1.5.1, p.36). It is
                        // handed on first; then REQ goes off, inside the initiator's ACK write.
                        byte data = Bus.DataRead();
                        bool badParity = ChecksParity && !Bus.ParityIsGood();
                        SetHandshake(ConnectionState.ReceiveWaitAcknowledgeOff);
                        ByteCame(data, badParity);
                        Bus.ControlWrite(BusSlot, 0, SCSIControl.Request);
                    }

                    break;

                case ConnectionState.SendWaitAcknowledgeOn:
                    if ((lines & Acknowledge) != 0)
                    {
                        SetHandshake(ConnectionState.SendWaitAcknowledgeOff);
                        Bus.ControlWrite(BusSlot, 0, SCSIControl.Request);
                    }

                    break;

                case ConnectionState.ReceiveWaitAcknowledgeOff:
                case ConnectionState.SendWaitAcknowledgeOff:
                    if ((lines & Acknowledge) == 0)
                    {
                        SetHandshake((ConnectionState)0);
                        ByteDone(lines);
                    }

                    break;
            }
        }

        // A byte from the initiator has come (ACK has risen).
        private void ByteCame(byte data, bool badParity)
        {
            switch (Place)
            {
                case ConnectionState.MessageOut:
                    MessageByteCame(data, badParity);
                    break;

                case ConnectionState.Command:
                    _commandHasBadParity |= badParity;
                    CommandByteCame(data);
                    break;

                case ConnectionState.DataOut:
                    if (badParity)
                    {
                        DataByteHadBadParity();
                    }
                    else
                    {
                        TakeReceivedByte(State.DataStore, State.DataPosition++, data);
                    }

                    break;
            }
        }

        // A byte of a DATA OUT phase came with bad parity. The standard leaves the target the
        // choice between a retry and the end of the command. This target has no retry: the byte
        // is not handed on, the rest of the command is dropped, and the command ends with
        // CHECK CONDITION, ABORTED COMMAND, SCSI parity error (47h 00h, S2 Table 71, p.123).
        private void DataByteHadBadParity()
        {
            State.ClearSteps();
            ReportCheckCondition(SenseKey.AbortedCommand, SCSIAdditionalSenseCodes.ScsiParityError, null);
            State.Connection = ConnectionState.TakeNextStep | Handshake;
        }

        // The handshake of a byte is over (ACK has fallen).
        private void ByteDone(uint lines)
        {
            ConnectionState place = Place;

            if (place == ConnectionState.MessageOut)
            {
                MessageByteDone(lines);
                return;
            }

            if (place == ConnectionState.MessageIn && _rejecting)
            {
                RejectSent(lines);
                return;
            }

            if ((lines & Attention) != 0)
            {
                // The attention condition: the target answers with a MESSAGE OUT phase, and goes
                // on afterwards from where it was (S2 6.2.1, p.47-48; S1 5.2.1, p.39).
                _resume = place;
                BeginMessageOut();
                return;
            }

            GoOn(place);
        }

        // Does what follows a finished byte at a place in the connection.
        private void GoOn(ConnectionState place)
        {
            switch (place)
            {
                case ConnectionState.Command:
                    if (State.CommandPosition < State.CommandLength)
                    {
                        BeginByte();
                    }
                    else
                    {
                        CommandCame();
                    }

                    break;

                case ConnectionState.DataIn:
                case ConnectionState.DataOut:
                    if (State.DataPosition < State.DataLength)
                    {
                        BeginByte();
                    }
                    else
                    {
                        NextStep();
                    }

                    break;

                default:
                    NextStep();
                    break;
            }
        }

        // Takes the next step out of the line and starts it.
        private void NextStep()
        {
            for (; ; )
            {
                TargetStep? step = State.PopStep();
                if (step == null)
                {
                    // A connection with nothing more to do would hold the bus for ever. That is a
                    // fault of the device type, and it is said out loud.
                    throw new InvalidOperationException(
                        DeviceName + ": the answer to command " + MainStore[0].ToString("X2") +
                        "h ends without a status and BUS FREE.");
                }

                switch (step.Kind)
                {
                    case StepKind.DataIn:
                    case StepKind.DataOut:
                        if (step.Length <= 0)
                        {
                            // No bytes, no phase.
                            continue;
                        }

                        State.DataStore = (TargetStore)step.Value;
                        State.DataLength = step.Length;
                        State.DataPosition = 0;
                        SetPlace(step.Kind == StepKind.DataIn ? ConnectionState.DataIn : ConnectionState.DataOut);
                        BeginByte();
                        return;

                    case StepKind.Status:
                        _statusByte = (byte)step.Value;
                        StatusGoesOut(_statusByte);
                        SetPlace(ConnectionState.Status);
                        BeginByte();
                        return;

                    case StepKind.MessageIn:
                        _messageByte = (byte)step.Value;
                        SetPlace(ConnectionState.MessageIn);
                        BeginByte();
                        return;

                    default:
                        if (ScsiTrace)
                        {
                            LogMasked(LogMask.Control, $"bus free");
                        }

                        ReleaseBus();
                        return;
                }
            }
        }

        /// <summary>
        /// Where a target is. The low byte is the place in the connection, the high byte the step
        /// of the REQ/ACK handshake of the byte that is moving.
        /// </summary>
        internal enum ConnectionState : ushort
        {
            /// <summary>
            /// Not connected: the target waits for a selection.
            /// </summary>
            Idle = 0,

            /// <summary>
            /// The target has seen its selection and waits a bus settle delay to look again.
            /// </summary>
            SelectionSettle = 1,

            /// <summary>
            /// The target drives BSY and waits for the initiator to let go of SEL.
            /// </summary>
            WaitSelectOff = 2,

            /// <summary>
            /// When the byte that is moving is done, the next step of the line is taken.
            /// </summary>
            TakeNextStep = 3,

            /// <summary>
            /// MESSAGE OUT phase.
            /// </summary>
            MessageOut = 4,

            /// <summary>
            /// COMMAND phase.
            /// </summary>
            Command = 5,

            /// <summary>
            /// DATA IN phase.
            /// </summary>
            DataIn = 6,

            /// <summary>
            /// DATA OUT phase.
            /// </summary>
            DataOut = 7,

            /// <summary>
            /// The number of bits the handshake step is shifted up by.
            /// </summary>
            HandshakeShift = 8,

            /// <summary>
            /// STATUS phase.
            /// </summary>
            Status = 9,

            /// <summary>
            /// MESSAGE IN phase.
            /// </summary>
            MessageIn = 10,

            /// <summary>
            /// The whole command has come; the target waits the command delay of its device type.
            /// </summary>
            CommandDelay = 11,

            /// <summary>
            /// Receiving: REQ is off again; the target waits for ACK to go false.
            /// </summary>
            ReceiveWaitAcknowledgeOff = 1 << HandshakeShift,

            /// <summary>
            /// Receiving: REQ is on; the target waits for ACK to go true.
            /// </summary>
            ReceiveWaitAcknowledgeOn = 2 << HandshakeShift,

            /// <summary>
            /// Sending: REQ is off again; the target waits for ACK to go false.
            /// </summary>
            SendWaitAcknowledgeOff = 3 << HandshakeShift,

            /// <summary>
            /// Sending: the byte is on the data lines and REQ is on; the target waits for ACK to go
            /// true.
            /// </summary>
            SendWaitAcknowledgeOn = 4 << HandshakeShift,

            /// <summary>
            /// The phase lines are set; the target waits before it starts the byte.
            /// </summary>
            WaitPhaseSettle = 5 << HandshakeShift,

            /// <summary>
            /// Sending: the byte is on the data lines; the target waits before it raises REQ.
            /// </summary>
            SendWaitDeskew = 6 << HandshakeShift,

            /// <summary>
            /// The bits of the place in the connection.
            /// </summary>
            PlaceMask = 0x00FF,

            /// <summary>
            /// The bits of the handshake step.
            /// </summary>
            HandshakeMask = 0xFF00,
        }
    }
}
