//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// Raised when the device takes on a status the program has not asked for: Attention after
    /// an operator Enter, PF, PA or Clear, or the asynchronous Device End of an immediate
    /// command (GA23-0061-2 Figure 3-6, page 3-9).
    /// </summary>
    /// <param name="device">The device.</param>
    /// <param name="status">The status bits just added to <see cref="Ibm3270Display.PendingStatus"/>.</param>
    public delegate void Ibm3270StatusRaisedHandler(Ibm3270Display device, S370UnitStatus status);

    /// <summary>
    /// Raised when something the device cannot carry out happens on the station side: a key the
    /// display refuses, a client record that makes no sense, a protocol error in the model.
    /// </summary>
    /// <param name="message">What happened, in plain words.</param>
    public delegate void Ibm3270ProblemHandler(string message);

    /// <summary>
    /// One IBM 3278 display station on a locally attached (channel, non-SNA) 3274 D unit, as an
    /// S/370 channel device. The screen buffer, fields, orders, reads and AID keys are the shared
    /// RetroIO <see cref="ScreenModel"/> model; this class adds what the channel attachment does
    /// differently from a TN3270 session: the channel command codes, sense, the immediate
    /// commands, and the Data Pending read states of a local attachment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The operator sits at a TN3270 client (<see cref="Tn3270Server"/>), and the client holds the
    /// screen the operator works on. Every write the program sends (Write, Erase/Write, Erase/Write
    /// Alternate, Erase All Unprotected, Write Structured Field with a Read Partition Query in it)
    /// is passed on to the client unchanged except for the command code. When the operator presses
    /// an AID key the client sends its inbound record (AID, cursor, modified fields); that record
    /// is the enter data, kept as it came, and the device goes into Data Pending Enter with
    /// Attention (GA23-0061-2 page 1-60). The program's next read command gets the record
    /// unchanged. Only a read command with no enter data or query reply waiting (a Read Buffer, a
    /// Read Modified in Normal state, also right after a Select RM) asks the client: the device
    /// sends it the same read command and the operation ends when the client's record comes. The
    /// reference local 3270 works the same way. A Select RM itself sends the client nothing. The client's query reply comes as an inbound record too; the
    /// device keeps it as the query reply and raises Attention (page 1-35).
    /// </para>
    /// <para>
    /// The device also applies every write to a screen model of its own (<see cref="Screen"/>):
    /// it checks the program's stream there (a refused stream is Operation Check), and it uses it
    /// to send the client the screen again after the client lost it (a TN3270E negative response,
    /// 3270 mode coming back). That model holds what the program wrote; what the operator typed
    /// and has not sent stays at the client and is not in it.
    /// </para>
    /// <para>
    /// Threads: the channel calls and <see cref="Clock"/> come on the machine thread. The station
    /// methods (<see cref="StationConnected"/>, <see cref="StationRecord"/>,
    /// <see cref="StationDisconnected"/>) may come from any thread: they only queue the event,
    /// and <see cref="Clock"/> handles it on the machine thread. The model never sees a second
    /// thread.
    /// </para>
    /// </remarks>
    public sealed partial class Ibm3270Display : IS370Device, IS370SignalingDevice, IS370ChainAwareDevice, IS370CommandChainingDevice, IWakeableDevice, IStationDevice
    {
        private readonly Ibm3270Settings _settings;
        private ScreenModel _model;

        // The model (2 to 5) the display runs at: the client's while one is connected and its link
        // names one, otherwise the model it was set up with. It sets the alternate screen size.
        // A local 3270 on the reference mainframe emulator takes its model from the client the
        // same way, so any 3278 model can use any display.
        private int _displayModel;

        // The scheduler's wake and this device's scheduler clock (null and 0 until registered).
        private DeviceWake? _wake;

        // The scheduler's host wake: rung by any thread after it queued a station event.
        private DeviceWake? _hostWake;
        private double _clockHz;

        private readonly ConcurrentQueue<StationEvent> _events = new ConcurrentQueue<StationEvent>();

        // The last record the model raised through InboundRecord, copied (the span it gives is
        // only valid during the call).
        private byte[] _capture = new byte[4096];
        private int _captureLength;

        // The last protocol error the model raised while processing one record.
        private string? _modelError;

        // The channel's way to take status the device raises on its own (null until attached).
        private IS370DeviceSignals? _signals;

        // The sense byte (GA23-0061-2 page 1-73).
        private byte _sense;

        // Status held for the program (Attention, asynchronous Device End).
        private S370UnitStatus _pending;

        // An immediate command (EAU, Select) or the buffer transfer after a write's Channel End
        // is running until _busyUntil; then Device End, plus _endExtra (unit check for an error
        // found in the write, Figure 3-6 part 2, page 3-10).
        private bool _busy;
        private long _busyUntil;
        private S370UnitStatus _endExtra;
        private long _now;

        // A write ended with Channel End and the channel has not taken it yet: the buffer
        // transfer, and so the Device End, starts when it does (page 3-7: Device End is sent
        // "when the control-unit-to-device buffer transfer is completed", after Channel End).
        private bool _transferWaitsForChannelEnd;

        // The command that just ended was a Write Structured Field, or a write whose WCC has
        // Start Print: no command may be chained after it (Figure 3-6 part 2, page 3-10: "A Write,
        // Erase/Write, Write Structured Field, or Erase/Write Alternate command containing a WCC
        // with a Start Print bit is chained to a subsequent command, or a WSF command was chained
        // to a subsequent command" gives DE, UC with sense OC). The channel says at the write's
        // Channel End whether it chains (IS370CommandChainingDevice.StatusTaken), before the
        // write's own Device End, which then carries the unit check.
        private bool _chainForbidden;

        // The read state of a local attachment (GA23-0061-2 Figure 1-16 part B, page 1-60) and
        // the enter data: sent by the next read command in Data Pending Enter, sent again by Read
        // Modified in Retry Enter. The device keeps this state itself: it is the 3274's local
        // attachment behaviour, which differs from the SNA/TN3270 states of the screen model.
        private ReadState _readState;
        private byte[] _enterData = Array.Empty<byte>();

        // Select RM (page 1-71): the read-modified stream prepared for a chained Read Modified.
        private bool _preparedValid;
        private byte[] _prepared = Array.Empty<byte>();

        // The query reply a Read Partition Query made, sent by the next read command (Data Pending
        // Read or Data Pending Stacked Enter) and again by Read Modified in Retry Read or Retry
        // Stacked Enter (GA23-0061-2 Figure 1-16 part B, page 1-60; pages 1-65, 1-66).
        private byte[] _queryReply = Array.Empty<byte>();

        // What a Select RB, RMP, RBP or WRT needs as the next command (pages 1-71, 1-72), and the
        // buffer address the four-byte Write after Select RMP or RBP set.
        private Ibm3274SelectExpect _selectExpect;
        private int _readPosition;

        // The client's query reply has come: Attention follows the WSF's Device End (page 1-35).
        private bool _attentionDue;

        // A Read Partition Query went to the client and its reply has not come yet; the read
        // state the reply puts the device in (Figure 1-16 part B, decided when the WSF came).
        private bool _queryOutstanding;
        private ReadState _queryNext;

        // The station (TN3270 client).
        private IDisplayStationLink? _link;

        // A read command sent to the client whose record has not come yet: for a channel Read
        // Buffer or Read Modified (the operation ends when it comes, through _solicitPath).
        // _solicitFrom is the Select RMP or RBP rule that applies to the reply, with its address
        // _solicitPosition.
        private SolicitKind _solicit;
        private IS370DataPath? _solicitPath;
        private Ibm3274SelectExpect _solicitFrom;
        private int _solicitPosition;

        /// <summary>
        /// Create the display station with its settings.
        /// </summary>
        /// <param name="settings">The settings; validated here.</param>
        public Ibm3270Display(Ibm3270Settings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            settings.Validate();
            _settings = settings;
            _displayModel = settings.Model;
            _model = NewScreen();
        }

        /// <summary>Raised when Attention or an asynchronous Device End is added to the pending status.</summary>
        public event Ibm3270StatusRaisedHandler? StatusRaised;

        /// <summary>Raised when the station side does something the device cannot carry out.</summary>
        public event Ibm3270ProblemHandler? Problem;

        /// <summary>
        /// Gets the device type for configuration lists. The display is a 3278; the control unit
        /// (what Sense ID reports) is a 3274.
        /// </summary>
        public ushort DeviceType => 0x3278;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending;

        /// <inheritdoc/>
        public bool Busy => _busy;

        /// <summary>
        /// Gets the screen model (buffer, fields, cursor) as the program wrote it, for tests and a
        /// debugger view. What the operator typed and has not sent is at the client, not here.
        /// </summary>
        public ScreenModel Screen => _model;

        /// <summary>
        /// Gets or sets the greeting screen a client is shown when it connects (2026-12-07), or null
        /// for none: then, as with a greeting that is switched off, the client gets an empty screen.
        /// The machine sets it; the device only reads it, on the machine thread, when a client comes.
        /// </summary>
        public Ibm3270Greeting? Greeting { get; set; }

        /// <summary>Gets the current sense byte.</summary>
        public byte SenseByte => _sense;

        /// <summary>Gets a value indicating whether enter data waits for a read command (Data Pending Enter).</summary>
        public bool DataPending => _readState == ReadState.DataPendingEnter;

        /// <summary>Gets a value indicating whether sent enter data waits for its acknowledgment (Retry Enter).</summary>
        public bool RetryPending => _readState == ReadState.RetryEnter;

        /// <summary>Gets a value indicating whether a TN3270 client is attached.</summary>
        public bool StationAttached => _link != null;

        /// <summary>
        /// Gets a value indicating whether a query reply waits for a read command (Data Pending
        /// Read, or Data Pending Stacked Enter with enter data stacked behind it).
        /// </summary>
        public bool QueryPending => _readState == ReadState.DataPendingRead || _readState == ReadState.DataPendingStackedEnter;

        /// <summary>Gets a value indicating whether a Read Partition Query went to the client and its reply has not come yet.</summary>
        public bool QueryOutstanding => _queryOutstanding;

        /// <summary>Gets a value indicating whether a read command went to the client and its record has not come yet.</summary>
        public bool AwaitingClient => _solicit != SolicitKind.None;

        /// <summary>Gets a value indicating whether enter data is stacked behind a query (page 1-66).</summary>
        public bool EnterStacked => _readState == ReadState.DataPendingStackedEnter || _readState == ReadState.RetryStackedEnter;

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals = signals;
        }

        /// <inheritdoc/>
        public void ClearPendingStatus() => _pending = S370UnitStatus.None;

        /// <summary>
        /// The channel program has ended. A Select that is still waiting for its chained command
        /// has none (the rule of pages 1-71 and 1-72 is about the chained command).
        /// </summary>
        public void ChainEnded() => _selectExpect = Ibm3274SelectExpect.None;

        /// <summary>
        /// A command is about to be offered: whatever the last command left for the chaining
        /// check belongs to an operation that is over.
        /// </summary>
        /// <param name="command">The command code.</param>
        /// <param name="commandChaining">Whether its CCW chains commands; the chaining that counts is the one given with its Channel End.</param>
        public void CommandStarting(byte command, bool commandChaining) => _chainForbidden = false;

        /// <summary>
        /// The channel took status. At the Channel End of a Write Structured Field, or of a write
        /// whose WCC has Start Print, command chaining means a command is chained after it:
        /// sense Operation Check, and its Device End carries Unit Check (Figure 3-6 part 2, page
        /// 3-10), which ends the chain.
        /// </summary>
        /// <param name="status">The status taken.</param>
        /// <param name="commandChaining">True when the channel goes on to the next command.</param>
        public void StatusTaken(S370UnitStatus status, bool commandChaining)
        {
            _wake?.Invoke();
            if ((status & S370UnitStatus.ChannelEnd) == 0)
            {
                return;
            }

            if (_transferWaitsForChannelEnd)
            {
                _transferWaitsForChannelEnd = false;
                _busyUntil = _now + _settings.TransferNanoseconds;
            }

            if (!_chainForbidden)
            {
                return;
            }

            _chainForbidden = false;
            if (commandChaining)
            {
                _sense = Ibm3274Sense.OperationCheck;
                _endExtra |= S370UnitStatus.UnitCheck;
            }
        }

        /// <summary>The command at initial selection; <see cref="Select"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <returns>The initial status.</returns>
        private S370UnitStatus SelectCore(byte command)
        {
            _wake?.Invoke();
            // Pending status: "the pending status byte, with the Busy bit set, is sent in response
            // to any command (not to a Test I/O instruction), and that command is not accepted"
            // (GA23-0061-2 page 3-6). START I/O checks this before it gets here; a chained command
            // does not, so the device does it.
            if (_pending != S370UnitStatus.None)
            {
                S370UnitStatus stacked = S370UnitStatus.Busy | _pending;
                _pending = S370UnitStatus.None;
                return stacked;
            }

            // Busy finishing an immediate command: B (Figure 3-4, page 3-6).
            if (_busy)
            {
                return S370UnitStatus.Busy;
            }

            // "All other commands to the same address, except a No Operation or a Test I/O ...
            // reset the sense register immediately when the command is issued" (page 1-73).
            if (command != Ibm3274Command.NoOperation && command != Ibm3274Command.Sense)
            {
                _sense = 0;
            }

            if (_selectExpect != Ibm3274SelectExpect.None && !Ibm3274Streams.Fits(_selectExpect, command))
            {
                // "If the sequence is other than as described, the command will not be accepted,
                // and CE, DE, UC, OC will be sent to the host" (pages 1-71, 1-72; Figure 3-5,
                // page 3-8, "An incorrect Select command chain sequence was received").
                _selectExpect = Ibm3274SelectExpect.None;
                _preparedValid = false;
                _sense = Ibm3274Sense.OperationCheck;
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            // A stream prepared by Select RM is used only by the command right after it, and only
            // when that is a Read Modified (page 1-71).
            if (command != Ibm3274Command.ReadModified)
            {
                _preparedValid = false;
            }

            // "Set if a command, other than Sense, was addressed to a device that is unavailable"
            // (GA23-0061-2 Figure 1-19 bit 1; Figure 3-4, page 3-6: UC with IR as initial status).
            // A station without a TN3270 client is a display with its power off.
            if (_link == null && command != Ibm3274Command.Sense)
            {
                _selectExpect = Ibm3274SelectExpect.None;
                _preparedValid = false;
                _sense = Ibm3274Sense.InterventionRequired;
                return S370UnitStatus.UnitCheck;
            }

            switch (command)
            {
                case Ibm3274Command.Write:
                case Ibm3274Command.EraseWrite:
                case Ibm3274Command.EraseWriteAlternate:
                case Ibm3274Command.ReadBuffer:
                case Ibm3274Command.ReadModified:
                case Ibm3274Command.Sense:
                case Ibm3274Command.SenseId:
                    // Accepted: initial status all zeros, "normal status for any command other than
                    // No Operation, Select, or Erase All Unprotected" (Figure 3-4).
                    return S370UnitStatus.None;

                case Ibm3274Command.NoOperation:
                    // "Channel End and Device End normally will be presented as initial status"
                    // (page 1-73; Figure 3-4: CE, DE "normal status for a No Operation command").
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case Ibm3274Command.EraseAllUnprotected:
                    EraseAllUnprotected();
                    return StartImmediate();

                case Ibm3274Command.SelectReadModified:
                    return PrepareReadModified();

                case Ibm3274Command.SelectReadBuffer:
                    // "Preparing for a read-buffer operation ... When the data stream is completed,
                    // Device End is sent" (page 1-71). The chained Read Buffer reads the buffer,
                    // so nothing is kept from here.
                    _selectExpect = Ibm3274SelectExpect.ReadBuffer;
                    return StartImmediate();

                case Ibm3274Command.SelectReadModifiedFromPosition:
                    // "Executed by recording the read-modified condition and returning Device End"
                    // (page 1-71); a four-byte Write and a Read Modified must follow.
                    _selectExpect = Ibm3274SelectExpect.PositionWriteThenReadModified;
                    return StartImmediate();

                case Ibm3274Command.SelectReadBufferFromPosition:
                    // The same with a Read Buffer at the end (page 1-72).
                    _selectExpect = Ibm3274SelectExpect.PositionWriteThenReadBuffer;
                    return StartImmediate();

                case Ibm3274Command.SelectWrite:
                    // "Executed by returning Device End"; a Write or WSF must follow (page 1-72).
                    _selectExpect = Ibm3274SelectExpect.WriteOrStructuredField;
                    return StartImmediate();

                case Ibm3274Command.WriteStructuredField:
                    _selectExpect = Ibm3274SelectExpect.None;
                    return S370UnitStatus.None;

                default:
                    // "An invalid command was issued to control unit": UC with sense CR
                    // (Figure 3-4; Figure 1-19 bit 0). Read Modified All is one of them: Figure 1-8
                    // gives it no code for the 3274 B and D units.
                    _sense = Ibm3274Sense.CommandReject;
                    return S370UnitStatus.UnitCheck;
            }
        }

        /// <summary>The command after selection; <see cref="Execute"/> logs around it.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="data">The data path.</param>
        /// <param name="nanoseconds">The time the operation takes.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus ExecuteCore(byte command, IS370DataPath data, out long nanoseconds)
        {
            _wake?.Invoke();
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = _settings.CommandNanoseconds;
            switch (command)
            {
                case Ibm3274Command.Write:
                    if (_selectExpect == Ibm3274SelectExpect.PositionWriteThenReadModified || _selectExpect == Ibm3274SelectExpect.PositionWriteThenReadBuffer)
                    {
                        return PositionWrite(data);
                    }

                    _selectExpect = Ibm3274SelectExpect.None;
                    return WriteCommand(Command3270.Write, data);

                case Ibm3274Command.EraseWrite:
                    return WriteCommand(Command3270.EraseWrite, data);

                case Ibm3274Command.EraseWriteAlternate:
                    return WriteCommand(Command3270.EraseWriteAlternate, data);

                case Ibm3274Command.ReadBuffer:
                    return ReadCommand(Command3270.ReadBuffer, data, ref nanoseconds);

                case Ibm3274Command.ReadModified:
                    return ReadCommand(Command3270.ReadModified, data, ref nanoseconds);

                case Ibm3274Command.WriteStructuredField:
                    return StructuredFieldCommand(data);

                case Ibm3274Command.Sense:
                    // One byte; "resets the sense register when the Device End (DE) for the
                    // command is accepted by the channel" (page 1-73). Device End goes with this
                    // ending status, so it is reset here.
                    data.TryPutByte(_sense);
                    _sense = 0;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                case Ibm3274Command.SenseId:
                    // FF, 3274, 1D for a D unit (page 1-73).
                    if (data.TryPutByte(0xFF) && data.TryPutByte(0x32) && data.TryPutByte(0x74))
                    {
                        data.TryPutByte(0x1D);
                    }

                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;

                default:
                    throw new InvalidOperationException("3274 command X'" + command.ToString("X2") + "' was not accepted by Select and cannot be executed.");
            }
        }

        /// <summary>
        /// Scheduler tick on the machine thread: the asynchronous Device End of an immediate
        /// command when its time is up, then every queued station event.
        /// </summary>
        /// <param name="tick">The tick, carrying the machine time.</param>
        public void Clock(in SchedulerTick tick)
        {
            _now = tick.EmulatedNanoseconds;

            // The query's Attention comes after the WSF's Device End ("returns a status of DE and
            // terminates the operation ... Following acceptance ... generates an asynchronous
            // status of attention", page 1-35): at the first tick after the device end.
            if (_attentionDue && !_busy)
            {
                _attentionDue = false;
                Raise(S370UnitStatus.Attention);
            }

            if (_busy && _now >= _busyUntil)
            {
                // "Upon successful completion of this command, the control unit sends Device End
                // status asynchronously to the channel and then goes not busy" (page 1-73); for a
                // write, when the buffer transfer is over (page 3-7), with unit check when the
                // write found an error (Figure 3-6 part 2).
                _busy = false;
                S370UnitStatus extra = _endExtra;
                _endExtra = S370UnitStatus.None;
                Raise(S370UnitStatus.DeviceEnd | extra);
            }

            while (_events.TryDequeue(out StationEvent? e))
            {
                switch (e.Kind)
                {
                    case StationEventKind.Connected:
                        OnStationConnected(e.Link!);
                        break;
                    case StationEventKind.Record:
                        OnStationRecord(e.Record!);
                        break;
                    case StationEventKind.Disconnected:
                        OnStationDisconnected(e.Link!);
                        break;
                    case StationEventKind.NegativeResponse:
                        OnNegativeResponse(e.Status);
                        break;
                    case StationEventKind.ErrorCleared:
                        // "A non-SNA server should set the corresponding bits in the Ending Status
                        // and Sense Condition bytes" (RFC 2355 section 10.4.1): the device is ready
                        // again, which a 3274 shows with Device End (Figure 3-6 part 1, page 3-9,
                        // "not ready to ready").
                        Raise(S370UnitStatus.DeviceEnd);
                        break;
                }
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// Ticks with nothing to do: until the busy time ends. Station events come on a host
        /// thread, which must not touch the scheduler: it queues the event and rings the host
        /// wake (<see cref="PostEvent"/>), and the machine thread wakes the device at its next tick.
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            if ((_attentionDue && !_busy) || !_events.IsEmpty) return 0;
            if (!_busy) return IWakeableDevice.NoWorkUntilWoken;
            return WakeClocks.Until(_now, _busyUntil, _clockHz);
        }

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake)
        {
            _hostWake = hostWake;
        }

        /// <summary>
        /// Queue a station event for the machine thread and ring the host wake. Any thread.
        /// </summary>
        /// <param name="e">The event.</param>
        private void PostEvent(StationEvent e)
        {
            _events.Enqueue(e);
            _hostWake?.Invoke();
        }

        /// <summary>
        /// A TN3270 client has finished its negotiation and is in 3270 mode. Any thread.
        /// </summary>
        /// <param name="link">The way to the client.</param>
        public void StationConnected(IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            PostEvent(new StationEvent(StationEventKind.Connected, link, null));
        }

        /// <summary>
        /// The client sent one inbound record (TN3270 framing already removed). Any thread.
        /// </summary>
        /// <param name="record">The record; copied.</param>
        public void StationRecord(ReadOnlySpan<byte> record) =>
            PostEvent(new StationEvent(StationEventKind.Record, null, record.ToArray()));

        /// <summary>The client has gone. Any thread.</summary>
        /// <param name="link">The link that went.</param>
        public void StationDisconnected(IDisplayStationLink link)
        {
            ArgumentNullException.ThrowIfNull(link);
            PostEvent(new StationEvent(StationEventKind.Disconnected, link, null));
        }

        /// <inheritdoc/>
        public void StationResponse(bool positive, byte status)
        {
            // The session asks only for ERROR-RESPONSE, so a positive one carries nothing to do.
            if (!positive)
            {
                PostEvent(new StationEvent(StationEventKind.NegativeResponse, null, null, status));
            }
        }

        /// <inheritdoc/>
        public void StationErrorCleared() => PostEvent(new StationEvent(StationEventKind.ErrorCleared, null, null));

        /// <summary>
        /// An immediate command with Channel End as initial status and Device End later
        /// (Figure 3-4 and page 3-6: "For Select and Erase All Unprotected ... Channel End is set
        /// ... When command execution is completed, ending status is presented asynchronously").
        /// </summary>
        /// <returns>The initial status, Channel End.</returns>
        private S370UnitStatus StartImmediate()
        {
            _busy = true;
            _busyUntil = _now + _settings.ImmediateCommandNanoseconds;
            _endExtra = S370UnitStatus.None;
            _transferWaitsForChannelEnd = false;
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>
        /// The ending of a write-type command: "Normal ending status for a Write, Erase/Write, or
        /// Erase/Write Alternate command is Channel End alone. When the control-unit-to-device
        /// buffer transfer is completed ... Device End status is sent to the channel as
        /// asynchronous status" (page 3-7; Figure 3-5 gives CE alone for Write Structured Field
        /// as well). An error found in the stream is "DE, UC" asynchronous status with sense OC
        /// on a 3274 D unit (Figure 3-6 part 2, page 3-10).
        /// </summary>
        /// <param name="extra">Unit check for an error, else none.</param>
        /// <returns>The ending status, Channel End.</returns>
        private S370UnitStatus EndWithTransfer(S370UnitStatus extra)
        {
            // The transfer time runs from the moment the channel takes this Channel End
            // (StatusTaken); until then the device is busy with no end set.
            _busy = true;
            _busyUntil = long.MaxValue;
            _transferWaitsForChannelEnd = true;
            _endExtra = extra;
            return S370UnitStatus.ChannelEnd;
        }

        /// <summary>Add status to the pending status and tell whoever listens.</summary>
        /// <param name="status">The status bits.</param>
        private void Raise(S370UnitStatus status)
        {
            _pending |= status;

            // The channel makes it an I/O interruption once the subchannel is available
            // (GA22-7000-4 page 229).
            _signals?.StatusPending();
            StatusRaised?.Invoke(this, status);
        }

        /// <summary>
        /// Erase All Unprotected (GA23-0061-2 page 1-72): done by the model, passed to the client.
        /// It is a host acknowledgment of enter data (page 1-62), so Data Pending Enter ends.
        /// </summary>
        private void EraseAllUnprotected()
        {
            HostAcknowledges(true, true);
            Span<byte> record = stackalloc byte[1];
            record[0] = Command3270.EraseAllUnprotected;
            ApplyAndForward(record);
        }

        /// <summary>
        /// Select RM (page 1-71): build the read-modified stream now, for a Read Modified chained
        /// right after. In Data Pending Enter that stream is the pending enter data, which a read
        /// command sends (Figure 1-16 part B). In Normal state the stream would come from the
        /// buffer, and the buffer is at the client: nothing is sent to it here, Device End comes
        /// after the immediate command time, and a Read Modified chained right after asks the
        /// client (the Normal state read in <see cref="ReadCommand"/>). Any other next command
        /// drops the stream unused (page 1-71), so the client is not asked for it at all.
        /// </summary>
        /// <remarks>
        /// Why the client is not asked at Select time: TK5's VTAM chains Select RM in front of
        /// plain writes (CCW 0B with command chaining, then 01 Write, channel log 2026-12-07).
        /// A real 3274 builds that stream inside the control unit, with nothing on the screen; the
        /// reference local 3270 ends Select RM with CE+DE and sends nothing. Asking the client sent
        /// it a Read Modified before every such write and held the chain until the reply came.
        /// The one difference from a real 3274: the stream a chained Read Modified gets is the
        /// client's buffer when that Read Modified runs, not when the Select ran; a key the
        /// operator presses in between is in it. The buffer lives at the client, so it cannot be
        /// read at any earlier moment without asking it.
        /// </remarks>
        /// <returns>The initial status, Channel End.</returns>
        private S370UnitStatus PrepareReadModified()
        {
            if (_readState == ReadState.DataPendingEnter)
            {
                _prepared = _enterData;
                _readState = ReadState.RetryEnter;
            }
            else if (_readState == ReadState.RetryEnter)
            {
                // Read Modified in Retry Enter retries the last inbound transmission (page 1-61).
                _prepared = _enterData;
            }
            else if (_readState != ReadState.Normal)
            {
                // A query reply is pending or was sent: the Read Modified sends it (page 1-61).
                _prepared = _queryReply;
                _readState = QueryReadState(_readState);
            }
            else
            {
                // Normal state: the stream is the client's buffer, read by a chained Read Modified
                // when (and only if) one comes (see remarks).
                return StartImmediate();
            }

            _preparedValid = true;
            return StartImmediate();
        }

        /// <summary>A Write, Erase/Write or Erase/Write Alternate from the channel.</summary>
        /// <param name="snaCommand">The same command in the TN3270 code.</param>
        /// <param name="data">The channel data path.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus WriteCommand(byte snaCommand, IS370DataPath data)
        {
            // Collect the whole write: the command code, then every byte the channel gives.
            byte[] record = new byte[256];
            int length = 0;
            record[length++] = snaCommand;
            while (data.TryTakeByte(out byte value))
            {
                if (length == record.Length)
                {
                    Array.Resize(ref record, record.Length * 2);
                }

                record[length++] = value;
            }

            // Host acknowledgments of enter data (page 1-62): a Write, Erase/Write or Erase/Write
            // Alternate whose WCC has keyboard restore; and, in a local attachment, "any write
            // transmission when the device is in Data Pending Enter read state".
            bool restore = length > 1 && (record[1] & Wcc.KeyboardRestore) != 0;
            HostAcknowledges(restore, true);

            if (ApplyAndForward(record.AsSpan(0, length)))
            {
                // A WCC with Start Print forbids a chained command (Figure 3-6 part 2).
                _chainForbidden = length > 1 && (record[1] & Wcc.StartPrinter) != 0;
                return EndWithTransfer(S370UnitStatus.None);
            }

            // The model refused the stream: Operation Check, "a valid command or order that they
            // cannot execute" (Figure 1-19 bit 7); on a 3274 D unit "received an invalid buffer
            // address in data stream of Write-type command, or data stream ended before providing
            // all characters required" is DE, UC asynchronous status (Figure 3-6 part 2, footnote
            // 3: the D unit updates the buffer as it goes). The model may have applied part of it,
            // so the client gets the whole screen again to stay the same as the device.
            _sense = Ibm3274Sense.OperationCheck;
            SendWholeScreen();
            return EndWithTransfer(S370UnitStatus.UnitCheck);
        }

        /// <summary>A Read Buffer or Read Modified from the channel.</summary>
        /// <param name="snaCommand">The same command in the TN3270 code.</param>
        /// <param name="data">The channel data path.</param>
        /// <param name="nanoseconds">
        /// The operation time; set to <see cref="IS370SignalingDevice.NoEndYet"/> when the data must
        /// come from the client first.
        /// </param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus ReadCommand(byte snaCommand, IS370DataPath data, ref long nanoseconds)
        {
            ReadOnlySpan<byte> reply;
            if (snaCommand == Command3270.ReadModified && _preparedValid)
            {
                // The stream Select RM prepared (page 1-71).
                reply = _prepared;
                _preparedValid = false;
            }
            else if (_readState == ReadState.DataPendingEnter)
            {
                // "A ... read command (Local Attachment) received while the device is in a data
                // pending state causes the data to be transmitted and the device to be placed in
                // the corresponding Retry state" (page 1-61; Figure 1-16 part B, Data Pending Enter
                // to Retry Enter for the read command of a local attachment, any read command).
                reply = _enterData;
                _readState = ReadState.RetryEnter;
            }
            else if (_readState == ReadState.RetryEnter && snaCommand == Command3270.ReadModified)
            {
                // "While in a retry state, the last inbound transmission can be retried by means
                // of a Read Modified command" (page 1-61).
                reply = _enterData;
            }
            else if (_readState != ReadState.Normal && _readState != ReadState.RetryEnter)
            {
                // A query is pending or its reply was sent. Figure 1-16 part B, "Read Command
                // Local Attachment": Data Pending Read to Retry Read, Data Pending Stacked Enter
                // to Retry Stacked Enter, the retry states stay. Read Modified sends the query
                // reply; Read Buffer sends the buffer (GA23-0059-4 page 10-7: "If the command is
                // Read Buffer, then data is transmitted as defined by ... The command"). The
                // buffer is at the client, so a Read Buffer asks it.
                _readState = QueryReadState(_readState);
                if (snaCommand != Command3270.ReadModified)
                {
                    _selectExpect = Ibm3274SelectExpect.None;
                    SolicitClient(SolicitKind.Read, snaCommand, data, Ibm3274SelectExpect.None);
                    nanoseconds = IS370SignalingDevice.NoEndYet;
                    return S370UnitStatus.None;
                }

                reply = _queryReply;
            }
            else
            {
                // "A host-initiated read operation causes the data to be transmitted with no state
                // transitions occurring" (page 1-60): Normal stays Normal, and Read Buffer in Retry
                // Enter stays in Retry Enter (Figure 1-16 part B). The buffer is at the client:
                // the device sends it the same read command and the operation ends when its record
                // comes (as the reference local 3270 does for a Read Buffer, and for a Read
                // Modified with nothing waiting). A Select RBP or RMP before it applies to that
                // record (pages 1-71, 1-72).
                Ibm3274SelectExpect from = _selectExpect;
                _selectExpect = Ibm3274SelectExpect.None;
                SolicitClient(SolicitKind.Read, snaCommand, data, from);
                nanoseconds = IS370SignalingDevice.NoEndYet;
                return S370UnitStatus.None;
            }

            _selectExpect = Ibm3274SelectExpect.None;

            for (int i = 0; i < reply.Length; i++)
            {
                if (!data.TryPutByte(reply[i]))
                {
                    break;
                }
            }

            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>
        /// A write-type command arrived: is it a host acknowledgment of enter data (page 1-62),
        /// and what does that do to the read state (Figure 1-16 part B: Data Pending Enter and
        /// Retry Enter go back to Normal)?
        /// </summary>
        /// <param name="restoreOrErase">
        /// True for a write with keyboard restore in its WCC, or Erase All Unprotected: an
        /// acknowledgment in every state. Any other write acknowledges only Data Pending Enter.
        /// </param>
        /// <param name="write">
        /// True for a Write, Erase/Write, Erase/Write Alternate or Erase All Unprotected; false
        /// for a Write Structured Field, which acknowledges a query reply only (page 1-62).
        /// </param>
        private void HostAcknowledges(bool restoreOrErase, bool write)
        {
            if (_readState == ReadState.DataPendingRead || _readState == ReadState.RetryRead)
            {
                // "For inbound Query Reply transmissions, the acknowledgment is: Any valid
                // outbound data stream transmission other than a read command ... The reception
                // of a Write Structured Field command is also an acknowledgment" (page 1-62);
                // Figure 1-16 part B: back to Normal.
                _readState = ReadState.Normal;
            }
            else if (_readState == ReadState.DataPendingStackedEnter || _readState == ReadState.RetryStackedEnter)
            {
                // Figure 1-16 part B: the acknowledgment of the query goes back to Data Pending
                // Enter, with the stacked enter data waiting for a read command again. The figure
                // names no new Attention for it, so none is raised.
                _readState = ReadState.DataPendingEnter;
            }
            else if (restoreOrErase || (write && _readState == ReadState.DataPendingEnter))
            {
                _readState = ReadState.Normal;
            }
        }

        /// <summary>Apply an outbound record to the model and, when it was taken, send it to the client.</summary>
        /// <param name="record">The record, TN3270 command code first.</param>
        /// <returns>False when the model refused it.</returns>
        private bool ApplyAndForward(ReadOnlySpan<byte> record)
        {
            _modelError = null;
            if (!_model.ProcessOutbound(record))
            {
                Problem?.Invoke("The program's 3270 data stream was refused: " + _modelError);
                return false;
            }

            _link?.SendRecord(record);
            return true;
        }

        /// <summary>
        /// Send the client a read command (Read Buffer or Read Modified, one byte) and wait for its
        /// record: the reference local 3270 asks the client this way when the program reads and no
        /// inbound record waits. The record ends the wait in <see cref="CompleteSolicit"/>.
        /// </summary>
        /// <param name="kind">What waits for the record.</param>
        /// <param name="snaCommand">The read command, TN3270 code.</param>
        /// <param name="data">The channel data path of the channel read.</param>
        /// <param name="from">The Select RMP or RBP rule for the reply, or none.</param>
        private void SolicitClient(SolicitKind kind, byte snaCommand, IS370DataPath? data, Ibm3274SelectExpect from)
        {
            _solicit = kind;
            _solicitPath = data;
            _solicitFrom = from;
            _solicitPosition = _readPosition;
            Span<byte> command = stackalloc byte[1];
            command[0] = snaCommand;
            _link!.SendRecord(command);
        }

        /// <summary>
        /// The client's record for a read command the device sent it: a channel read gets it
        /// unchanged (or from the Select RBP/RMP address) and ends.
        /// </summary>
        /// <param name="record">The client's record.</param>
        private void CompleteSolicit(byte[] record)
        {
            _solicit = SolicitKind.None;
            IS370DataPath data = _solicitPath!;
            _solicitPath = null;
            ReadOnlySpan<byte> reply = record;
            if (_solicitFrom == Ibm3274SelectExpect.ReadBufferFromPosition)
            {
                // Select RBP: the read starts at the address its Write set (page 1-72).
                reply = Ibm3274Streams.ReadBufferFrom(reply, _solicitPosition);
            }
            else if (_solicitFrom == Ibm3274SelectExpect.ReadModifiedFromPosition)
            {
                // Select RMP: the search for modified fields starts there (page 1-71).
                reply = Ibm3274Streams.ReadModifiedFrom(reply, _solicitPosition);
            }

            for (int i = 0; i < reply.Length; i++)
            {
                if (!data.TryPutByte(reply[i]))
                {
                    break;
                }
            }

            EndSolicitedRead(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd);
        }

        /// <summary>
        /// The client went while the device waited for its record. The reference local 3270 ends
        /// the waiting read with unit check and sense Data Check.
        /// </summary>
        private void AbandonSolicit()
        {
            _solicit = SolicitKind.None;
            _solicitPath = null;
            _sense = Ibm3274Sense.DataCheck;
            EndSolicitedRead(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck);
        }

        /// <summary>End the channel read that waited for the client.</summary>
        /// <param name="ending">The ending status.</param>
        private void EndSolicitedRead(S370UnitStatus ending)
        {
            if (_signals == null)
            {
                throw new InvalidOperationException("The 3270 display ended a read that waited for its client, but no channel is connected to take the ending.");
            }

            _signals.EndOperation(ending);
        }

        /// <summary>Run a read command on the model and return what it sends.</summary>
        /// <param name="snaCommand">Read Buffer or Read Modified, TN3270 code.</param>
        /// <returns>The reply; valid until the model sends again.</returns>
        private ReadOnlySpan<byte> ReadFromModel(byte snaCommand)
        {
            Span<byte> command = stackalloc byte[1];
            command[0] = snaCommand;
            _captureLength = 0;
            _modelError = null;
            if (!_model.ProcessOutbound(command))
            {
                throw new InvalidOperationException("The 3270 model refused a read command: " + _modelError);
            }

            return _capture.AsSpan(0, _captureLength);
        }

        /// <summary>
        /// Send the device's whole screen to the client as one Erase/Write (or Erase/Write
        /// Alternate when the alternate size is in use): SBA 0, the buffer as Read Buffer gives it
        /// (field attributes as SF or SFE, every position, nulls included, GA23-0059-4 page 3-11),
        /// then SBA and IC at the cursor. Keyboard restore is set when the device keyboard is not
        /// locked.
        /// </summary>
        private void SendWholeScreen()
        {
            if (_link == null)
            {
                return;
            }

            ReadOnlySpan<byte> buffer = ReadFromModel(Command3270.ReadBuffer);
            bool alternate = _model.Rows != _settings.DefaultRows || _model.Columns != _settings.DefaultColumns;
            byte wcc = _model.Lock == KeyboardLock.None ? Wcc.KeyboardRestore : (byte)0;
            byte[] record = BuildFullWrite(alternate ? Command3270.EraseWriteAlternate : Command3270.EraseWrite, wcc, buffer, _model.Size);
            _link.SendRecord(record);
        }

        /// <summary>
        /// Turn a Read Buffer reply (AID, two cursor address bytes, then the buffer from address 0)
        /// into an outbound write that puts the same buffer and cursor back: command, WCC, SBA 0,
        /// the buffer bytes, SBA to the cursor, IC.
        /// </summary>
        /// <param name="command">The TN3270 write command.</param>
        /// <param name="wcc">The WCC.</param>
        /// <param name="readBuffer">The Read Buffer reply.</param>
        /// <param name="bufferSize">The buffer size, which picks 12- or 14-bit addresses.</param>
        /// <returns>The write record.</returns>
        private static byte[] BuildFullWrite(byte command, byte wcc, ReadOnlySpan<byte> readBuffer, int bufferSize)
            => Ibm3270Records.FullWrite(command, wcc, readBuffer, bufferSize);

        /// <summary>
        /// A client is in 3270 mode: the display is switched on. The client gets the whole (empty)
        /// screen with the keyboard unlocked, or the greeting screen when <see cref="Greeting"/> is
        /// on (2026-12-07), and the program gets Device End, "a device changes from 'not available'
        /// to 'available'" (GA23-0061-2 Figure 3-6 part 1, page 3-9).
        /// </summary>
        /// <param name="link">The link.</param>
        private void OnStationConnected(IDisplayStationLink link)
        {
            if (_link != null)
            {
                // The client before went without its Disconnected coming first.
                PowerOff();
            }

            _link = link;

            // The display takes the client's model: a new, empty screen of its size (power was
            // off before the client came, so nothing is lost).
            int clientModel = link is IDisplayStationPeer peer ? peer.Model : 0;
            if (clientModel >= 2 && clientModel <= 5 && clientModel != _displayModel)
            {
                _displayModel = clientModel;
                _model.InboundRecord -= OnModelInbound;
                _model.ProtocolError -= OnModelError;
                _model = NewScreen();
            }

            Ibm3270Greeting? greeting = Greeting;
            if (greeting != null && greeting.Enabled)
            {
                // The greeting goes to the client only: the device's own screen stays empty, so
                // what the program sees (the status, a Read Buffer of the model) is as before.
                SendGreeting(greeting, link);
            }
            else
            {
                SendWholeScreen();
            }

            Raise(S370UnitStatus.DeviceEnd);
        }

        /// <summary>
        /// Send the greeting screen to a client that has just connected. Problems met while building
        /// it (a greeting file that cannot be read, variables it asks for that have no value here)
        /// are told through <see cref="Problem"/>; the screen is sent whatever was found.
        /// </summary>
        /// <param name="greeting">The greeting.</param>
        /// <param name="link">The client's link.</param>
        private void SendGreeting(Ibm3270Greeting greeting, IDisplayStationLink link)
        {
            Ibm3270GreetingScreen screen = greeting.Build(_settings.DeviceName, _displayModel, link);
            for (int i = 0; i < screen.Problems.Count; i++)
            {
                Problem?.Invoke(screen.Problems[i]);
            }

            if (screen.Unfilled.Count > 0)
            {
                string names = string.Empty;
                for (int i = 0; i < screen.Unfilled.Count; i++)
                {
                    names += (i > 0 ? ", " : string.Empty) + "$(" + screen.Unfilled[i] + ")";
                }

                Problem?.Invoke("The greeting file asks for " + names + ", which this machine has no value for; shown by name.");
            }

            link.SendRecord(screen.ToRecord());
        }

        /// <summary>The client went: the display is switched off; an enter waiting for its buffer is lost.</summary>
        /// <param name="link">The link that went.</param>
        private void OnStationDisconnected(IDisplayStationLink link)
        {
            if (!ReferenceEquals(_link, link))
            {
                return;
            }

            if (_solicit != SolicitKind.None)
            {
                Problem?.Invoke("The TN3270 client went before it answered the device's read command; the read ends with unit check.");
                AbandonSolicit();
            }

            PowerOff();
        }

        /// <summary>
        /// The display's power goes off: nothing of the screen is kept, "the device buffer is
        /// cleared to all nulls when the operator turns power on" (GA23-0061-2, Read Modified
        /// Operation), and "a device is in Normal read state when powered on" (page 1-60). Status
        /// the control unit already holds stays with it. The 3274 raises no status of its own for
        /// a display switched off: the program learns it from unit check on its next command, or
        /// from the Device End when power comes back.
        /// </summary>
        private void PowerOff()
        {
            _link = null;
            _displayModel = _settings.Model;
            _solicit = SolicitKind.None;
            _solicitPath = null;
            _queryOutstanding = false;
            _model.InboundRecord -= OnModelInbound;
            _model.ProtocolError -= OnModelError;
            _model = NewScreen();
            _readState = ReadState.Normal;
            _enterData = Array.Empty<byte>();
            _queryReply = Array.Empty<byte>();
            _attentionDue = false;
            _preparedValid = false;
            _selectExpect = Ibm3274SelectExpect.None;
            _readPosition = 0;
        }

        /// <summary>A display's screen at power on: default size, all nulls, keyboard unlocked.</summary>
        /// <returns>The screen model, with this device's handlers.</returns>
        private ScreenModel NewScreen()
        {
            ScreenModel model = new ScreenModel(_settings.DefaultRows, _settings.DefaultColumns, Ibm3270Settings.AlternateRowsOf(_displayModel), Ibm3270Settings.AlternateColumnsOf(_displayModel));
            model.InboundRecord += OnModelInbound;
            model.ProtocolError += OnModelError;
            return model;
        }

        /// <summary>One inbound record from the client.</summary>
        /// <param name="record">The record.</param>
        private void OnStationRecord(byte[] record)
        {
            if (_link == null || record.Length == 0)
            {
                return;
            }

            if (_solicit != SolicitKind.None)
            {
                // The answer to the read command the device sent: the reference takes the next
                // record the client sends, whatever came before it.
                CompleteSolicit(record);
                return;
            }

            // SYS REQ at a non-SNA client: it sends the test-request read heading, SOH % / STX,
            // and the modified fields (GA23-0061-2 page 1-48); on a local D unit the SYS REQ key
            // does the test-request function (page C-8). The record is the Test Request Read.
            bool testRequest = record.Length >= 4 && record[0] == 0x01 && record[1] == 0x6C && record[2] == 0x61 && record[3] == 0x02;
            byte aid = testRequest ? Aid.SysReq : record[0];

            if (aid == Aid.StructuredField && _queryOutstanding)
            {
                QueryReplyArrived(record);
                return;
            }

            // The device's read state decides whether an enter action is possible: Figure 1-16
            // part B rejects an "enter" action in every Data Pending and Retry state. The keyboard
            // itself (locked after an AID, System Lock, RESET) is the client's.
            if (_readState != ReadState.Normal)
            {
                Problem?.Invoke("The TN3270 client sent AID X'" + aid.ToString("X2") + "' while enter data is not yet acknowledged; the key is refused.");
                return;
            }

            if (aid == Aid.StructuredField || aid == Aid.ReadPartition || aid == Aid.None || (aid == Aid.SysReq && !testRequest))
            {
                Problem?.Invoke("The TN3270 client sent a record with AID X'" + aid.ToString("X2") + "', which is not an operator key; nothing asked for it.");
                return;
            }

            EnterAction(aid, record);
        }

        /// <summary>
        /// The client's reply to the Read Partition Query the device passed on: it is the query
        /// reply, the read state is the one Figure 1-16 part B gave for the WSF, and Attention
        /// follows the WSF's Device End ("Following acceptance of the Read Partition-Query
        /// structured field, a 3274 D unit generates an asynchronous status of attention", page
        /// 1-35).
        /// </summary>
        /// <param name="record">The reply, AID X'88' first.</param>
        private void QueryReplyArrived(byte[] record)
        {
            _queryOutstanding = false;
            _queryReply = record;
            if (_readState == ReadState.DataPendingRead || _readState == ReadState.DataPendingStackedEnter)
            {
                // Figure 1-16 part B: a query in a data-pending query state takes no action; the
                // new reply replaces the one waiting, and no second Attention is raised.
                return;
            }

            _readState = _queryNext;
            _attentionDue = true;
        }

        /// <summary>
        /// The enter action: the client's record is the enter data, kept unchanged, then Data
        /// Pending Enter and Attention (GA23-0061-2 page 1-60, Figure 1-16 part B: Normal to Data
        /// Pending Enter; Figure 3-6: A, "an attention-generating action ... was performed by the
        /// operator"). Clear also clears the device's copy of the screen and puts it back in the
        /// default size, as it does at the client (GA23-0059-4 page 3-12).
        /// </summary>
        /// <param name="aid">The AID.</param>
        /// <param name="record">The client's record.</param>
        private void EnterAction(byte aid, byte[] record)
        {
            if (aid == Aid.Clear)
            {
                Span<byte> erase = stackalloc byte[2];
                erase[0] = Command3270.EraseWrite;
                erase[1] = 0;
                _modelError = null;
                if (!_model.ProcessOutbound(erase))
                {
                    throw new InvalidOperationException("The 3270 model refused the Erase/Write for the Clear key: " + _modelError);
                }
            }

            _enterData = record;
            _readState = ReadState.DataPendingEnter;
            Raise(S370UnitStatus.Attention);
        }

        /// <summary>
        /// The state after a read command in a query state (Figure 1-16 part B, "Read Command
        /// Local Attachment"): Data Pending Read to Retry Read, Data Pending Stacked Enter to
        /// Retry Stacked Enter; a retry state stays.
        /// </summary>
        /// <param name="state">The state now.</param>
        /// <returns>The next state.</returns>
        private static ReadState QueryReadState(ReadState state)
        {
            if (state == ReadState.DataPendingRead)
            {
                return ReadState.RetryRead;
            }

            if (state == ReadState.DataPendingStackedEnter)
            {
                return ReadState.RetryStackedEnter;
            }

            return state;
        }

        /// <summary>
        /// The Write after Select RMP or RBP: exactly four bytes, WCC SBA xx, "to set the buffer
        /// address" (pages 1-71, 1-72). Anything else is the wrong sequence: CE, DE, UC, OC.
        /// </summary>
        /// <param name="data">The channel data path.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus PositionWrite(IS370DataPath data)
        {
            byte[] write = new byte[5];
            int length = 1;
            write[0] = Command3270.Write;
            while (data.TryTakeByte(out byte value))
            {
                if (length < write.Length)
                {
                    write[length] = value;
                }

                length++;
            }

            Ibm3274SelectExpect next = _selectExpect == Ibm3274SelectExpect.PositionWriteThenReadModified
                ? Ibm3274SelectExpect.ReadModifiedFromPosition
                : Ibm3274SelectExpect.ReadBufferFromPosition;
            _selectExpect = Ibm3274SelectExpect.None;
            if (length != 5 || write[2] != Order3270.SetBufferAddress
                || !BufferAddress.TryDecode(write[3], write[4], out int address) || address >= _model.Size)
            {
                _sense = Ibm3274Sense.OperationCheck;
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            HostAcknowledges((write[1] & Wcc.KeyboardRestore) != 0, true);
            if (!ApplyAndForward(write))
            {
                _sense = Ibm3274Sense.OperationCheck;
                SendWholeScreen();
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }

            _selectExpect = next;
            _readPosition = address;

            // "Upon receipt of the Write command, the 3274 D units will perform the read modified
            // [or read buffer] from position preparation, and return Device End to the host when
            // the data stream is completed" (pages 1-71, 1-72): Channel End first.
            return EndWithTransfer(S370UnitStatus.None);
        }

        /// <summary>
        /// Write Structured Field from the channel (3274 D units). On a local D unit the length
        /// field of the first structured field is the first data byte (page 1-24). A Read Partition
        /// Query must be the last field, exactly X'01' X'FF' X'02' after the length (page 1-35).
        /// The fields go to the screen model (which checks them) and, all of them, the query
        /// included, on to the TN3270 client, as the reference local 3270 does. The client's query
        /// reply comes back as an inbound record (<see cref="QueryReplyArrived"/>): it then waits
        /// for a read command, and Attention asks the program for one (pages 1-35, 1-65).
        /// </summary>
        /// <param name="data">The channel data path.</param>
        /// <returns>The ending status.</returns>
        private S370UnitStatus StructuredFieldCommand(IS370DataPath data)
        {
            byte[] fields = new byte[256];
            int length = 0;
            while (data.TryTakeByte(out byte value))
            {
                if (length == fields.Length)
                {
                    Array.Resize(ref fields, fields.Length * 2);
                }

                fields[length++] = value;
            }

            ReadOnlySpan<byte> stream = fields.AsSpan(0, length);

            // "If Read Partition-Query is not the last structured field in the WSF transmission,
            // or, if there is an error in the WSF data, a 3274 D unit terminates the operation with
            // status of DE, UC and sets the operation check bit" (page 1-35). A read operation in
            // Read Partition is not one the 3274 takes (page 1-35 gives only the query, X'02').
            if (length == 0 || !Ibm3274Streams.Scan(stream, out bool query, out bool readOperation, out _)
                || readOperation || (query && !Ibm3274Streams.QueryIsLastAndExact(stream)))
            {
                _sense = Ibm3274Sense.OperationCheck;
                return EndWithTransfer(S370UnitStatus.UnitCheck);
            }

            ReadState before = _readState;
            HostAcknowledges(false, false);

            // The fields go to the model as one TN3270 WSF record (command X'F3', then the fields).
            byte[] record = new byte[length + 1];
            record[0] = Command3270.WriteStructuredField;
            stream.CopyTo(record.AsSpan(1));
            _captureLength = 0;
            _modelError = null;
            if (!_model.ProcessOutbound(record))
            {
                Problem?.Invoke("The program's structured fields were refused: " + _modelError);
                _sense = Ibm3274Sense.OperationCheck;
                SendWholeScreen();
                return EndWithTransfer(S370UnitStatus.UnitCheck);
            }

            // The whole WSF goes to the client, the query included: the client builds the query
            // reply from what it really is (its model, size, colours, character sets).
            _link?.SendRecord(record);

            // "Command chaining involving the WSF command is not allowed, except after a Select
            // Write" (page 1-24): the channel's chaining at this Channel End decides.
            _chainForbidden = true;
            if (!query)
            {
                return EndWithTransfer(S370UnitStatus.None);
            }

            // Figure 1-16 part B, "Read Partition-Query": Normal and Retry Read to Data Pending
            // Read; Data Pending Enter, Retry Enter and Retry Stacked Enter to Data Pending Stacked
            // Enter; the two data-pending query states take no action. The acknowledgment above
            // has already moved a query state on, so the state before this WSF decides. The new
            // state is taken when the client's reply comes (QueryReplyArrived).
            ReadState next;
            switch (before)
            {
                case ReadState.Normal:
                case ReadState.RetryRead:
                    next = ReadState.DataPendingRead;
                    break;
                case ReadState.DataPendingRead:
                case ReadState.DataPendingStackedEnter:
                    _readState = before;
                    _queryNext = before;
                    _queryOutstanding = true;
                    return EndWithTransfer(S370UnitStatus.None);
                default:
                    next = ReadState.DataPendingStackedEnter;
                    break;
            }

            _queryNext = next;
            _queryOutstanding = true;

            // "Following acceptance of the Read Partition-Query structured field, a 3274 D unit
            // generates an asynchronous status of attention" (page 1-35); it is raised when the
            // client's reply has come, and not before the WSF's Device End. A command chained
            // after this WSF puts unit check on that Device End (Figure 3-6 part 2); the query
            // field itself was valid and accepted, and no page says the unit check takes the
            // query back, so the Attention still follows.
            return EndWithTransfer(S370UnitStatus.None);
        }

        /// <summary>
        /// A TN3270E NEGATIVE-RESPONSE: "reflect a NEGATIVE-RESPONSE from the client by setting the
        /// Unit Check Status Bit on, and setting either the Command Reject, Intervention Required,
        /// or Operation Check Sense bit on" (RFC 2355 section 10.4.1). The status byte picks the
        /// bit: 0 Command Reject, 1 Intervention Required, 2 Operation Check; 3 Component
        /// Disconnected has no 3274 bit of its own and is given Intervention Required, "the
        /// device is unavailable" (Figure 1-19 bit 1). The client's screen may no longer match the
        /// device's, so it gets the whole screen again.
        /// </summary>
        /// <param name="status">The status byte.</param>
        private void OnNegativeResponse(byte status)
        {
            _sense = status == 0 ? Ibm3274Sense.CommandReject : status == 2 ? Ibm3274Sense.OperationCheck : Ibm3274Sense.InterventionRequired;
            Raise(S370UnitStatus.UnitCheck);
            SendWholeScreen();
        }

        /// <summary>The model sent an inbound record: keep a copy.</summary>
        /// <param name="record">The record.</param>
        private void OnModelInbound(ReadOnlySpan<byte> record)
        {
            if (record.Length > _capture.Length)
            {
                _capture = new byte[record.Length * 2];
            }

            record.CopyTo(_capture);
            _captureLength = record.Length;
        }

        /// <summary>The model raised a protocol error: keep it for the caller.</summary>
        /// <param name="message">The message.</param>
        private void OnModelError(string message) => _modelError = message;

        /// <summary>
        /// The read states of a local attachment (GA23-0061-2 Figure 1-16 part B, page 1-60). The
        /// RESET key row is not built: the RESET key is acted on inside the TN3270 client and never
        /// sent, so the device does not see it, and the cells Data Pending Enter and Retry Enter to
        /// Normal cannot happen. A key sent in those states is refused with a notice.
        /// </summary>
        private enum ReadState
        {
            /// <summary>State 1, Normal.</summary>
            Normal,

            /// <summary>State 2, Data Pending Enter: an enter action waits for a read command.</summary>
            DataPendingEnter,

            /// <summary>State 5, Retry Enter: the enter data was sent and is not yet acknowledged.</summary>
            RetryEnter,

            /// <summary>State 3, Data Pending Read: a query reply waits for a read command.</summary>
            DataPendingRead,

            /// <summary>State 4, Data Pending Stacked Enter: a query reply waits, enter data is stacked behind it.</summary>
            DataPendingStackedEnter,

            /// <summary>State 6, Retry Read: the query reply was sent and is not yet acknowledged.</summary>
            RetryRead,

            /// <summary>State 7, Retry Stacked Enter: the query reply was sent, enter data is stacked behind it.</summary>
            RetryStackedEnter,
        }

        /// <summary>What waits for a record from the client after the device sent it a read command.</summary>
        private enum SolicitKind
        {
            /// <summary>Nothing.</summary>
            None,

            /// <summary>A channel Read Buffer or Read Modified, ended when the record comes.</summary>
            Read,
        }

        /// <summary>What a station event is.</summary>
        private enum StationEventKind
        {
            /// <summary>A client reached 3270 mode.</summary>
            Connected,

            /// <summary>The client sent a record.</summary>
            Record,

            /// <summary>The client went.</summary>
            Disconnected,

            /// <summary>A TN3270E NEGATIVE-RESPONSE arrived.</summary>
            NegativeResponse,

            /// <summary>A TN3270E ERR-COND-CLEARED arrived.</summary>
            ErrorCleared,
        }

        /// <summary>One queued station event.</summary>
        private sealed class StationEvent
        {
            /// <summary>Create the event.</summary>
            /// <param name="kind">What it is.</param>
            /// <param name="link">The link, for Connected and Disconnected.</param>
            /// <param name="record">The record, for Record.</param>
            /// <param name="status">The response status byte, for NegativeResponse.</param>
            public StationEvent(StationEventKind kind, IDisplayStationLink? link, byte[]? record, byte status = 0)
            {
                Kind = kind;
                Link = link;
                Record = record;
                Status = status;
            }

            /// <summary>Gets the response status byte.</summary>
            public byte Status { get; }

            /// <summary>Gets what it is.</summary>
            public StationEventKind Kind { get; }

            /// <summary>Gets the link.</summary>
            public IDisplayStationLink? Link { get; }

            /// <summary>Gets the record.</summary>
            public byte[]? Record { get; }
        }
    }
}
