//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 35 to 57
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 8, 9, 13 and 16 to 19
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13, 14, 26 and 32 to 35
//

using System.Numerics;
using System.Runtime.CompilerServices;
using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The sequencer: every step the chip makes on the SCSI bus.
    /// </summary>
    public partial class NCR53C90
    {
        private ChipMode _mode;
        private Ncr53C90Step _step;
        private Ncr53C90Step _resume;
        private long _delay;
        private long _resetPulse;
        private bool _busEvent;
        private bool _resetSeen;
        private uint _driven;
        private byte _sequenceStep;

        private bool _selectionEnabled;
        private bool _selectionDma;
        private bool _busInitiated;
        private bool _atnSeen;
        private bool _ackHeld;
        private bool _leaveAck;
        private byte _received;

        private bool _reselect;
        private bool _selectAtn;
        private bool _selectStop;
        private bool _selectPadding;
        private int _messageBytesLeft;
        private int _messageBytesSent;
        private int _commandBytesSent;

        private int _transferPhase;
        private bool _transferPhaseKnown;
        private bool _transferComplete;
        private bool _transferPad;

        private int _stage;
        private int _drivenPhase;
        private int _sequenceBase;
        private int _messageCount;
        private bool _abortDma;
        private bool _commandSequenceFromBus;
        private InterruptFlags _selectedBits;

        private const uint Inp = (uint)SCSIControl.Input;
        private const uint Ctl = (uint)SCSIControl.Control;
        private const uint Msg = (uint)SCSIControl.Message;
        private const uint Bsy = (uint)SCSIControl.Busy;
        private const uint Sel = (uint)SCSIControl.Select;
        private const uint Req = (uint)SCSIControl.Request;
        private const uint Ack = (uint)SCSIControl.Acknowledge;
        private const uint Atn = (uint)SCSIControl.Attention;
        private const uint Rst = (uint)SCSIControl.Reset;
        private const uint PhaseLines = Inp | Ctl | Msg;

        private const int PhaseDataOut = 0;
        private const int PhaseDataIn = 1;
        private const int PhaseCommand = 2;
        private const int PhaseStatus = 3;
        private const int PhaseMessageOut = 6;
        private const int PhaseMessageIn = 7;

        private byte OwnIdBit => (byte)(1 << (_configuration1 & (byte)Config1Flags.BusIdMask));

        private bool DmaDataPending => _commandDma && _dmaEnabled && !_counter.TerminalCount;

        private long DataSetup => (_configuration1 & (byte)Config1Flags.SlowCableMode) != 0
            ? Ncr53C90Timing.DataSetupClocksSlowCable
            : Ncr53C90Timing.DataSetupClocks;

        /// <inheritdoc/>
        void IScsiBusChip.Clock() => Clock();

        /// <inheritdoc/>
        long IScsiBusChip.ClocksUntilStep() => ClocksUntilStep();

        /// <inheritdoc/>
        void IScsiBusChip.SkipClocks(long clocks) => SkipClocks(clocks);

        /// <summary>
        /// One input clock.
        /// </summary>
        private void Clock()
        {
            bool timer = false;
            if (_resetPulse != 0 && --_resetPulse == 0)
            {
                // The end of the RST pulse of the reset SCSI bus command.
                Drive(0, Rst);
            }

            if (_delay != 0 && --_delay == 0)
            {
                timer = true;
            }

            if (timer || _busEvent)
            {
                _busEvent = false;
                RunSequencer(timer);
            }
        }

        /// <summary>
        /// Number of clock calls, counting the one that does the work, until the chip does
        /// something by itself.
        /// </summary>
        /// <returns>
        /// 1 when the next clock has work; the clocks left of the running waits; the largest
        /// value when the chip waits for a bus line or a register write only.
        /// </returns>
        private long ClocksUntilStep()
        {
            if (_busEvent)
            {
                return 1;
            }

            long clocks = long.MaxValue;
            if (_delay != 0)
            {
                clocks = _delay;
            }

            if (_resetPulse != 0 && _resetPulse < clocks)
            {
                clocks = _resetPulse;
            }

            return clocks;
        }

        /// <summary>
        /// Lets a number of clocks go by in which the chip has nothing to do.
        /// </summary>
        /// <param name="clocks">
        /// The number of clocks, less than <see cref="ClocksUntilStep"/> gave.
        /// </param>
        private void SkipClocks(long clocks)
        {
            if (_delay != 0)
            {
                _delay -= clocks;
            }

            if (_resetPulse != 0)
            {
                _resetPulse -= clocks;
            }
        }

        /// <summary>
        /// Drives or releases own control lines.
        /// </summary>
        /// <param name="values">
        /// The new values of the lines named in <paramref name="mask"/>.
        /// </param>
        /// <param name="mask">
        /// The lines to change.
        /// </param>
        /// <remarks>
        /// The bus does not tell a device of its own change, so the chip notes here that the
        /// lines must be looked at again at the next clock. This is how it sees its own RST.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Drive(uint values, uint mask)
        {
            _driven = (_driven & ~mask) | (values & mask);
            _busEvent = true;
            _bus.ControlWrite((SCSIControl)values, (SCSIControl)mask);
        }

        /// <summary>
        /// The sequencer state a hard reset leaves.
        /// </summary>
        private void ResetSequencer()
        {
            _mode = ChipMode.Disconnected;
            _step = Ncr53C90Step.Idle;
            _delay = 0;
            _busEvent = false;
            _sequenceStep = 0;
            _busInitiated = false;
            _atnSeen = false;
            _ackHeld = false;
            _abortDma = false;
            _drivenPhase = 0;
            _dmaEnabled = false;
            _dmaDirection = DmaDirection.None;
        }

        /// <summary>
        /// Reset level D of the 53C90 data sheet, page 37: "applied when the soft reset is active
        /// or a disconnect occurs".
        /// </summary>
        private void DisconnectReset()
        {
            // "Release all SCSI signals" (RSTO is released by a hard reset only), mode bits
            // target and initiator = 0, "Initialize command register FIFO to empty", "Reset
            // disconnect, initiator, and target command modules".
            Drive(0, (uint)SCSIControl.All & ~Rst);
            _bus.DataWrite(0);
            _mode = ChipMode.Disconnected;
            _step = Ncr53C90Step.Idle;
            _delay = 0;
            _busInitiated = false;
            _atnSeen = false;
            _ackHeld = false;
            _drivenPhase = 0;
            _commands.Clear();
            DmaOff();
        }

        /// <summary>
        /// Reset level R of the 53C90 data sheet, page 37: "applied when HRST or SCSI bus reset
        /// is active".
        /// </summary>
        private void SoftReset()
        {
            // "Reset DMA interface", "Reset bus-initiated selection/reselection module", "Reset
            // command sequence module", "Reset sequence step", "Enable sel/resel = 0".
            DisconnectReset();
            _selectionEnabled = false;
            _sequenceStep = 0;
            if (_traits.BusResetClearsTerminalCount)
            {
                _counter.ClearTerminalCount();
            }
        }

        /// <summary>
        /// Reports a SCSI bus reset to the host.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 38: "If the SCSI reset interrupt has not been disabled in the
        /// configuration register, the ESP will set the interrupt bit and generate an interrupt".
        /// </remarks>
        private void ReportBusReset()
        {
            if ((_configuration1 & (byte)Config1Flags.ResetInterruptDisable) == 0)
            {
                RaiseInterrupt(InterruptFlags.SCSIReset);
            }
            else if (_traits.ResetBitSetWhenReportingDisabled)
            {
                _interrupts.SetWithoutInterrupt(InterruptFlags.SCSIReset);
            }
        }

        /// <summary>
        /// Looks at the bus and makes the next step.
        /// </summary>
        /// <param name="timer">
        /// True when the running wait ended on this clock.
        /// </param>
        private void RunSequencer(bool timer)
        {
            uint ctrl = _bus.ControlRead();

            // SCSI bus reset, from this chip or another device (53C90 data sheet page 50).
            if ((ctrl & Rst) != 0)
            {
                if (!_resetSeen)
                {
                    _resetSeen = true;
                    SoftReset();
                    ReportBusReset();
                }

                return;
            }

            _resetSeen = false;

            if (_mode == ChipMode.Initiator)
            {
                // Phase monitor, 53C90 data sheet page 35: as initiator, BSY and SEL both
                // released is a disconnect; the sequencer is halted.
                if ((ctrl & (Bsy | Sel)) == 0 && _step != Ncr53C90Step.DisconnectDetect)
                {
                    _step = Ncr53C90Step.DisconnectDetect;
                    _delay = Ncr53C90Timing.DisconnectDetectClocks;
                    return;
                }
            }
            else if (_mode == ChipMode.Target)
            {
                // 53C90 data sheet page 40: "If ATN is asserted when the ESP is idle, a bus
                // service interrupt is generated without the function complete bit set and the
                // Command Register will be cleared."
                if ((ctrl & Atn) == 0)
                {
                    _atnSeen = false;
                }
                else if (_step == Ncr53C90Step.Idle && !_atnSeen)
                {
                    _atnSeen = true;
                    _commands.Clear();
                    RaiseInterrupt(InterruptFlags.BusService);
                    return;
                }
            }
            else if (_selectionEnabled
                && (_step == Ncr53C90Step.Idle || _step == Ncr53C90Step.BusFreeWait)
                && (ctrl & (Sel | Bsy)) == Sel
                && (_bus.DataRead() & OwnIdBit) != 0)
            {
                // 53C90 data sheet page 49: "SEL/RESEL enabled and ID match and SEL = 1 and
                // BSY = 0". Page 38: a select or reselect command that was executing aborts.
                _commands.Clear();
                DmaOff();
                _busInitiated = true;
                _writeLock = _traits.BusInitiatedLocksWritesUntilRead;
                _step = Ncr53C90Step.BusSettleDelay;
                _delay = Ncr53C90Timing.BusSettleUnits * _factor;
                return;
            }

            for (; ; )
            {
                switch (_step)
                {
                    case Ncr53C90Step.Idle:
                        return;

                    // ── Arbitration, 53C90 data sheet page 53 ──

                    case Ncr53C90Step.BusFreeWait:
                        if ((ctrl & (Bsy | Sel)) != 0)
                        {
                            // "Bus not free for 1200 ns": the count starts again when the bus is free.
                            _delay = 0;
                            return;
                        }

                        if (!timer)
                        {
                            if (_delay == 0)
                            {
                                _delay = Ncr53C90Timing.BusFreeUnits * _factor;
                            }

                            return;
                        }

                        _bus.DataWrite(OwnIdBit);
                        Drive(Bsy, Bsy);
                        _step = Ncr53C90Step.ArbitrationDelay;
                        _delay = Ncr53C90Timing.ArbitrationUnits * _factor;
                        return;

                    case Ncr53C90Step.ArbitrationDelay:
                        if ((ctrl & Sel) != 0 || (timer && (_bus.DataRead() & ~((OwnIdBit << 1) - 1)) != 0))
                        {
                            // "SEL = 1 or more than 2200 ns and lost": back to the bus free wait.
                            // The chip "will keep trying indefinitely until it wins" (53C94 data
                            // sheet page 17).
                            _bus.DataWrite(0);
                            Drive(0, Bsy);
                            _step = Ncr53C90Step.BusFreeWait;
                            _delay = 0;
                            return;
                        }

                        if (!timer)
                        {
                            return;
                        }

                        // Won. 53C90A manual page 8: the command "will clear enable
                        // selection/reselection after arbitration has been won".
                        _selectionEnabled = false;
                        Drive(Sel, Sel);
                        _step = Ncr53C90Step.AssertSel;
                        _delay = Ncr53C90Timing.AssertSelUnits * _factor;
                        return;

                    // ── Select and reselect, 53C90 data sheet page 54 ──

                    case Ncr53C90Step.AssertSel:
                        if (!timer)
                        {
                            return;
                        }

                        // 53C90 data sheet page 36: "The destination ID is the OR of the
                        // arbitration ID and the decoded destination ID."
                        _bus.DataWrite((byte)(OwnIdBit | (1 << _destinationId)));
                        if (_selectAtn)
                        {
                            Drive(Atn, Atn);
                        }
                        else if (_reselect)
                        {
                            Drive(Inp, Inp);
                        }

                        _step = Ncr53C90Step.SetDestinationId;
                        _delay = Ncr53C90Timing.DestinationIdClocks;
                        return;

                    case Ncr53C90Step.SetDestinationId:
                        if (!timer)
                        {
                            return;
                        }

                        Drive(0, Bsy);
                        _step = Ncr53C90Step.ReleaseBusy;
                        _delay = Ncr53C90Timing.ReleaseBusyUnits * _factor;
                        return;

                    case Ncr53C90Step.ReleaseBusy:
                        if (!timer)
                        {
                            return;
                        }

                        // "Timeout using timeout register": value x 8192 x factor clocks. A value
                        // of zero is in no document; here it is no wait at all.
                        _step = Ncr53C90Step.TimeoutBusy;
                        _delay = _selectTimeout * Ncr53C90Timing.SelectionTimeoutUnit * _factor;
                        ctrl = _bus.ControlRead();
                        timer = _delay == 0;
                        continue;

                    case Ncr53C90Step.TimeoutBusy:
                        if ((ctrl & Bsy) != 0)
                        {
                            BusySeen();
                            return;
                        }

                        if (!timer)
                        {
                            return;
                        }

                        // "BSY = 0 and timeout": the IDs are taken off the data lines and the
                        // chip waits the selection abort time with SEL still driven.
                        _bus.DataWrite(0);
                        _step = Ncr53C90Step.TimeoutAbort;
                        _delay = Ncr53C90Timing.SelectionAbortUnits * _factor;
                        return;

                    case Ncr53C90Step.TimeoutAbort:
                        if ((ctrl & Bsy) != 0)
                        {
                            // "BSY = 1 and less than 200 microseconds": the selection still counts.
                            BusySeen();
                            return;
                        }

                        if (!timer)
                        {
                            return;
                        }

                        // "Reset SEL", "Set Disc Int", "Clear Cmds", disconnected. The sequence
                        // step stays 0 (53C90 data sheet page 46).
                        DisconnectReset();
                        RaiseInterrupt(InterruptFlags.Disconnect);
                        return;

                    case Ncr53C90Step.DeskewWait:
                        if (!timer)
                        {
                            return;
                        }

                        // "RELEASE SEL and DATA".
                        _bus.DataWrite(0);
                        Drive(0, Sel);
                        if (_reselect)
                        {
                            // "RESEL CMPLT (Target)", then "CHG TO MSG IN PHASE" (page 51).
                            _mode = ChipMode.Target;
                            SetTargetPhase(PhaseMessageIn, Ncr53C90Step.ReselectMessageIn);
                            return;
                        }

                        // "SEL CMPLT (Initiator)".
                        _mode = ChipMode.Initiator;
                        _step = _selectAtn ? Ncr53C90Step.SelectMessageOut : Ncr53C90Step.SelectCommand;
                        return;

                    // ── Select sequences after the selection, 53C90 data sheet page 51 ──

                    case Ncr53C90Step.SelectMessageOut:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        if ((ctrl & PhaseLines) != PhaseMessageOut)
                        {
                            // "Not Msgout and REQ (SEQ = 0)": ATN stays driven. After one or two
                            // bytes of a select with ATN3 the step is 2 (53C90A manual page 17).
                            _sequenceStep = _messageBytesSent == 0 ? (byte)0 : (byte)2;
                            EndSelect();
                            return;
                        }

                        if (_fifo.IsEmpty && DmaDataPending)
                        {
                            return;
                        }

                        if (_messageBytesLeft == 1 && !_selectStop)
                        {
                            // "Remove ATN" before the last message byte.
                            Drive(0, Atn);
                        }

                        _messageBytesLeft--;
                        _messageBytesSent++;
                        _sequenceStep = 1;
                        InitiatorSend(
                            PopFifo(),
                            _selectStop ? Ncr53C90Step.SelectStopWaitForReq
                                : _messageBytesLeft > 0 ? Ncr53C90Step.SelectMessageOut
                                : Ncr53C90Step.SelectCommand);
                        return;

                    case Ncr53C90Step.SelectStopWaitForReq:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        // "SEL w/ATN stop and REQ (SEQ = 1)": one message byte sent, ATN still on.
                        EndSelect();
                        return;

                    case Ncr53C90Step.SelectCommand:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        if ((ctrl & PhaseLines) != PhaseCommand)
                        {
                            if (!_selectPadding)
                            {
                                if (_commandBytesSent == 0)
                                {
                                    // "Not Cmd Phase and REQ (SEQ = 2)".
                                    _sequenceStep = 2;
                                }
                                else if (_fifo.IsEmpty && !DmaDataPending)
                                {
                                    // "Cmp (SEQ = 4)".
                                    _sequenceStep = 4;
                                }
                            }

                            EndSelect();
                            return;
                        }

                        if (!_fifo.IsEmpty)
                        {
                            // "Cmd phase and REQ and not cmp (SEQ = 3)": send byte.
                            _sequenceStep = 3;
                            _commandBytesSent++;
                            InitiatorSend(PopFifo(), Ncr53C90Step.SelectCommand);
                            return;
                        }

                        if (DmaDataPending)
                        {
                            return;
                        }

                        // "Cmd Phase and REQ and Cmp": the target wants more command bytes than
                        // the host gave; "SEND PAD" until it leaves the command phase.
                        if (!_selectPadding)
                        {
                            _selectPadding = true;
                            _sequenceStep = _commandBytesSent == 0 ? (byte)3 : (byte)4;
                        }

                        InitiatorSend(0, Ncr53C90Step.SelectCommand);
                        return;

                    case Ncr53C90Step.ReselectMessageIn:
                        if (_fifo.IsEmpty && DmaDataPending)
                        {
                            return;
                        }

                        TargetSend(PopFifo(), Ncr53C90Step.ReselectDone);
                        return;

                    case Ncr53C90Step.ReselectDone:
                        {
                            // "Set Func Comp Int", and "ATN = 1: Set Bus Serv Int" (page 51).
                            bool atn = (ctrl & Atn) != 0;
                            _atnSeen = atn;
                            EndCommand(atn ? InterruptFlags.FunctionComplete | InterruptFlags.BusService : InterruptFlags.FunctionComplete, atn);
                            return;
                        }

                    // ── One byte as initiator ──

                    case Ncr53C90Step.InitiatorSendSetup:
                        if (!timer)
                        {
                            return;
                        }

                        Drive(Ack, Ack);
                        _step = Ncr53C90Step.InitiatorSendAck;
                        return;

                    case Ncr53C90Step.InitiatorSendAck:
                        if ((ctrl & Req) != 0)
                        {
                            return;
                        }

                        _bus.DataWrite(0);
                        Drive(0, Ack);
                        _step = _resume;
                        return;

                    case Ncr53C90Step.InitiatorReceiveAck:
                        if ((ctrl & Req) != 0)
                        {
                            return;
                        }

                        if (_leaveAck)
                        {
                            // "NACK = ACK remains asserted until Message Accepted issued" (page 57).
                            _ackHeld = true;
                            _step = _resume;
                            timer = false;
                            continue;
                        }

                        Drive(0, Ack);
                        _step = _resume;
                        return;

                    // ── Initiator commands, 53C90 data sheet page 57 ──

                    case Ncr53C90Step.TransferWaitForReq:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        StepTransfer((int)(ctrl & PhaseLines));
                        return;

                    case Ncr53C90Step.TransferMessageDone:
                        // "Set Func Comp Int": the last byte of a message in phase is in the
                        // FIFO and ACK is still driven.
                        EndCommand(InterruptFlags.FunctionComplete, false);
                        return;

                    case Ncr53C90Step.CommandCompleteStatus:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        if ((ctrl & Inp) == 0)
                        {
                            // The target asks for a byte from the chip, which this command cannot
                            // give. No document says what happens; it ends here as an early end.
                            EndCommand(InterruptFlags.BusService, true);
                            return;
                        }

                        if (_fifo.IsFull || (_commandDma && !_fifo.IsEmpty))
                        {
                            return;
                        }

                        InitiatorReceive(false, Ncr53C90Step.CommandCompleteMessage);
                        return;

                    case Ncr53C90Step.CommandCompleteMessage:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        if ((ctrl & PhaseLines) != PhaseMessageIn)
                        {
                            // "Not Msg in": "Clear Cmds", "Set Bus Serv Int".
                            EndCommand(InterruptFlags.BusService, true);
                            return;
                        }

                        if (_fifo.IsFull || (_commandDma && !_fifo.IsEmpty))
                        {
                            return;
                        }

                        InitiatorReceive(true, Ncr53C90Step.TransferMessageDone);
                        return;

                    case Ncr53C90Step.MessageAcceptedWaitForReq:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        EndCommand(InterruptFlags.BusService, false);
                        return;

                    case Ncr53C90Step.DisconnectDetect:
                        if (!timer)
                        {
                            return;
                        }

                        // 53C90 data sheet page 42: the target released BSY, "which generates a
                        // disconnect interrupt and a disconnect reset".
                        DisconnectReset();
                        RaiseInterrupt(InterruptFlags.Disconnect);
                        return;

                    // ── Selected or reselected by another device, 53C90 data sheet page 49 ──

                    case Ncr53C90Step.BusSettleDelay:
                        StepBusSettle(ctrl, timer);
                        return;

                    case Ncr53C90Step.SelectedAssertBus:
                        if ((ctrl & Sel) != 0)
                        {
                            return;
                        }

                        _mode = ChipMode.Target;
                        _messageCount = 0;
                        if ((ctrl & Atn) == 0)
                        {
                            // "SEL = 0 and ATN = 0": "Set Sel Int", "NULL MSG BYTE", command sequence.
                            _selectedBits = InterruptFlags.Selected;
                            PushFifo(0);
                            BeginCommandSequence(true, 0);
                            return;
                        }

                        // "SEL = 0 and ATN = 1": "Set Sel w/ATN Int", "MSG OUT PHASE".
                        _selectedBits = InterruptFlags.SelectedWithATN;
                        SetTargetPhase(PhaseMessageOut, Ncr53C90Step.SelectedMessageSettle);
                        return;

                    case Ncr53C90Step.SelectedMessageSettle:
                        TargetRequest(Ncr53C90Step.SelectedMessageByte);
                        return;

                    case Ncr53C90Step.SelectedMessageByte:
                        StepSelectedMessage((ctrl & Atn) != 0);
                        return;

                    case Ncr53C90Step.ReselectedAssertBus:
                        if ((ctrl & Sel) != 0)
                        {
                            return;
                        }

                        // "Set Resel Int", "Release Busy".
                        Drive(0, Bsy);
                        _mode = ChipMode.Initiator;
                        _step = Ncr53C90Step.ReselectedWaitForReq;
                        return;

                    case Ncr53C90Step.ReselectedWaitForReq:
                        if ((ctrl & Req) == 0)
                        {
                            return;
                        }

                        if ((ctrl & PhaseLines) != PhaseMessageIn)
                        {
                            // "REQ and Not MSG in": "Set Bus Serv Int".
                            _busInitiated = false;
                            EndCommand(InterruptFlags.Reselected | InterruptFlags.BusService, true);
                            return;
                        }

                        InitiatorReceive(true, Ncr53C90Step.ReselectedDone);
                        return;

                    case Ncr53C90Step.ReselectedDone:
                        // "Set Func Comp Int": the message byte is in the FIFO, ACK still driven.
                        _busInitiated = false;
                        EndCommand(InterruptFlags.Reselected | InterruptFlags.FunctionComplete, true);
                        return;

                    // ── Command sequence, 53C90 data sheet page 55 ──

                    case Ncr53C90Step.CommandSequenceFirst:
                        {
                            PushFifo(_received);
                            int length = CommandLength(_received, out bool known);
                            if (known)
                            {
                                // "Cmd not 2, 3, 4: Set Xfr Comp Stat".
                                _interrupts.SetStatus(StatusFlags.TransferComplete);
                            }
                            else
                            {
                                _interrupts.ClearStatus(StatusFlags.TransferComplete);
                            }

                            _counter.LoadValue(length - 1);
                            _stage = 1;
                            _step = Ncr53C90Step.CommandSequenceMore;
                            timer = false;
                            continue;
                        }

                    case Ncr53C90Step.CommandSequenceByte:
                        PushFifo(_received);
                        _counter.Decrement();
                        _step = Ncr53C90Step.CommandSequenceMore;
                        timer = false;
                        continue;

                    case Ncr53C90Step.CommandSequenceMore:
                        if (_stage != 0 && _counter.TerminalCount)
                        {
                            EndCommandSequence((ctrl & Atn) != 0);
                            return;
                        }

                        if (_fifo.IsFull)
                        {
                            return;
                        }

                        TargetRequest(_stage == 0 ? Ncr53C90Step.CommandSequenceFirst : Ncr53C90Step.CommandSequenceByte);
                        return;

                    // ── Target commands, 53C90 data sheet page 56 ──

                    case Ncr53C90Step.TargetPhaseSettle:
                        if (!timer)
                        {
                            return;
                        }

                        _step = _resume;
                        timer = false;
                        continue;

                    case Ncr53C90Step.TargetByteTaken:
                        PushFifo(_received);
                        _stage++;
                        _step = Ncr53C90Step.TargetNext;
                        timer = false;
                        continue;

                    case Ncr53C90Step.TargetNext:
                        StepTarget((ctrl & Atn) != 0);
                        return;

                    // ── One byte as target ──

                    case Ncr53C90Step.TargetSendSetup:
                        if (!timer)
                        {
                            return;
                        }

                        Drive(Req, Req);
                        _step = Ncr53C90Step.TargetSendReq;
                        return;

                    case Ncr53C90Step.TargetSendReq:
                        if ((ctrl & Ack) == 0)
                        {
                            return;
                        }

                        Drive(0, Req);
                        _step = Ncr53C90Step.TargetSendAck;
                        return;

                    case Ncr53C90Step.TargetSendAck:
                    case Ncr53C90Step.TargetReceiveAck:
                        if ((ctrl & Ack) != 0)
                        {
                            return;
                        }

                        _bus.DataWrite(0);
                        _step = _resume;
                        timer = false;
                        continue;

                    case Ncr53C90Step.TargetReceiveReq:
                        if ((ctrl & Ack) == 0)
                        {
                            return;
                        }

                        _received = _bus.DataRead();
                        Drive(0, Req);
                        _step = Ncr53C90Step.TargetReceiveAck;
                        return;

                    default:
                        return;
                }
            }
        }

        /// <summary>
        /// The other device answered a selection or reselection with BSY.
        /// </summary>
        private void BusySeen()
        {
            if (_reselect)
            {
                // "RESEL Cmd and BSY = 1": "Assert Bsy".
                Drive(Bsy, Bsy);
            }

            if (_commandDma && !_dmaEnabled)
            {
                // The other device has answered: the bytes of the message and the command
                // block are asked for from here on (53C94 data sheet pages 30 and 31; when, is
                // in no document, see Ncr53C90Timing.SelectAsksForDmaBytesAtOnce).
                EnableDma(DmaDirection.Out, false, false);
            }

            _step = Ncr53C90Step.DeskewWait;
            _delay = Ncr53C90Timing.DeskewClocks;
        }

        /// <summary>
        /// The end of a select command: "Set Func Comp Int", "Set Bus Serv Int" (page 51).
        /// </summary>
        private void EndSelect()
        {
            // 53C90 data sheet page 31: "completion of a select command" clears the command register.
            EndCommand(InterruptFlags.FunctionComplete | InterruptFlags.BusService, true);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte PopFifo()
        {
            byte value = _fifo.Pop();
            UpdateDmaRequest();
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void PushFifo(byte value)
        {
            if (!_fifo.Push(value))
            {
                _interrupts.SetStatus(StatusFlags.GrossError);
            }

            UpdateDmaRequest();
        }

        /// <summary>
        /// Starts sending one byte as initiator: data lines now, ACK after the setup time.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="resume">
        /// The step that follows when the target has let go of REQ and ACK is released.
        /// </param>
        private void InitiatorSend(byte value, Ncr53C90Step resume)
        {
            _bus.DataWrite(value);
            _resume = resume;
            _step = Ncr53C90Step.InitiatorSendSetup;
            _delay = DataSetup;
        }

        /// <summary>
        /// Takes the byte the target offers into the FIFO and drives ACK.
        /// </summary>
        /// <param name="leaveAck">
        /// True when ACK stays driven after the byte (the last byte of a message).
        /// </param>
        /// <param name="resume">
        /// The step that follows when the target has let go of REQ.
        /// </param>
        private void InitiatorReceive(bool leaveAck, Ncr53C90Step resume)
        {
            PushFifo(_bus.DataRead());
            _leaveAck = leaveAck;
            _resume = resume;
            _step = Ncr53C90Step.InitiatorReceiveAck;
            Drive(Ack, Ack);
        }

        /// <summary>
        /// Starts sending one byte as target: data lines now, REQ after the setup time.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="resume">
        /// The step that follows when the initiator has let go of ACK.
        /// </param>
        private void TargetSend(byte value, Ncr53C90Step resume)
        {
            _bus.DataWrite(value);
            _resume = resume;
            _step = Ncr53C90Step.TargetSendSetup;
            _delay = DataSetup;
        }

        /// <summary>
        /// Asks the initiator for one byte: drives REQ.
        /// </summary>
        /// <param name="resume">
        /// The step that follows when the byte is taken and the initiator has let go of ACK.
        /// </param>
        private void TargetRequest(Ncr53C90Step resume)
        {
            _resume = resume;
            _step = Ncr53C90Step.TargetReceiveReq;
            Drive(Req, Req);
        }

        /// <summary>
        /// Changes the phase lines as target and waits until they have settled.
        /// </summary>
        /// <param name="phase">
        /// The new phase.
        /// </param>
        /// <param name="resume">
        /// The step that follows the wait.
        /// </param>
        /// <remarks>
        /// 53C90 data sheet page 56: "If direction chg from out to in wait 800 ns else wait 400 ns".
        /// </remarks>
        private void SetTargetPhase(int phase, Ncr53C90Step resume)
        {
            bool turn = (_drivenPhase & (int)Inp) == 0 && (phase & (int)Inp) != 0;
            _drivenPhase = phase;
            _resume = resume;
            _step = Ncr53C90Step.TargetPhaseSettle;
            _delay = (turn ? Ncr53C90Timing.PhaseTurnUnits : Ncr53C90Timing.PhaseSettleUnits) * _factor;
            Drive((uint)phase, PhaseLines);
        }

        /// <summary>
        /// One step of transfer information or transfer pad with REQ driven by the target.
        /// </summary>
        /// <param name="phase">
        /// The phase the target shows.
        /// </param>
        private void StepTransfer(int phase)
        {
            if (!_transferPhaseKnown)
            {
                _transferPhaseKnown = true;
                _transferPhase = phase;
                if (_commandDma && !_transferPad)
                {
                    // 53C90 data sheet page 43: in the message out and command phases "the DMA
                    // interface only issues one DMA request at a time".
                    bool input = (phase & (int)Inp) != 0;
                    EnableDma(
                        input ? DmaDirection.In : DmaDirection.Out,
                        phase == PhaseMessageOut || phase == PhaseCommand,
                        phase == PhaseDataIn || phase == PhaseDataOut);
                }
            }

            bool sending = (_transferPhase & (int)Inp) == 0;
            bool complete = _transferPad
                ? (sending ? !_commandDma || _counter.TerminalCount : _transferComplete)
                : sending
                    ? _fifo.IsEmpty && !DmaDataPending
                    : _commandDma ? _counter.TerminalCount && _fifo.IsEmpty : _transferComplete;

            if (complete)
            {
                // "Cmp and Req": "Set Bus Serv Int" (page 57).
                EndCommand(InterruptFlags.BusService, false);
                return;
            }

            if (phase != _transferPhase)
            {
                // "Chk Phase: Chg": "Clear Cmds", "Set Bus Serv Int".
                EndCommand(InterruptFlags.BusService, true);
                return;
            }

            if (sending)
            {
                if (_transferPad)
                {
                    // 53C94 data sheet page 33: "No DMA requests are actually made, but the ASC
                    // uses the transfer counter to end the transfer."
                    _counter.Decrement();
                    InitiatorSend(0, Ncr53C90Step.TransferWaitForReq);
                    return;
                }

                if (_fifo.IsEmpty)
                {
                    // The DMA controller still owes the next byte.
                    return;
                }

                if (phase == PhaseMessageOut && _fifo.Count == 1 && !DmaDataPending)
                {
                    // 53C90 data sheet page 42: "the chip removes ATN prior to asserting ACK for
                    // the last byte of the message".
                    Drive(0, Atn);
                }

                InitiatorSend(PopFifo(), Ncr53C90Step.TransferWaitForReq);
                return;
            }

            if (_transferPad)
            {
                // 53C90 data sheet page 43: the byte goes "into the top of the FIFO" and is
                // discarded "from the bottom"; nothing stays. ACK is not left driven.
                if (_commandDma)
                {
                    _counter.Decrement();
                    _transferComplete = _counter.TerminalCount;
                }
                else
                {
                    _transferComplete = true;
                }

                _leaveAck = false;
                _resume = Ncr53C90Step.TransferWaitForReq;
                _step = Ncr53C90Step.InitiatorReceiveAck;
                Drive(Ack, Ack);
                return;
            }

            if (_commandDma && _counter.TerminalCount)
            {
                // The counter is at zero and the host has not yet taken the last bytes out of
                // the FIFO: no further byte is acknowledged.
                return;
            }

            bool oneAtATime = phase == PhaseMessageIn || phase == PhaseStatus;
            if (_fifo.IsFull || (oneAtATime && _commandDma && !_fifo.IsEmpty))
            {
                // 53C90 data sheet page 43: "the next byte will not be received until the
                // current byte has been written to buffer memory and the FIFO is empty."
                return;
            }

            bool last = true;
            if (_commandDma)
            {
                // "Asynchronous data in ... ACK" (53C94 data sheet page 13): the counter counts
                // the byte as the chip acknowledges it.
                _counter.Decrement();
                last = _counter.TerminalCount;
            }
            else
            {
                // 53C94 data sheet page 33: without DMA "transfer is complete after one byte is
                // received".
                _transferComplete = true;
            }

            if (phase == PhaseMessageIn && last)
            {
                // "For non-DMA every byte is assumed to be the last byte. For DMA, the transfer
                // counter signals the last byte. The ASC leaves ACK asserted and generates a
                // function complete interrupt."
                InitiatorReceive(true, Ncr53C90Step.TransferMessageDone);
                return;
            }

            InitiatorReceive(false, Ncr53C90Step.TransferWaitForReq);
        }

        /// <summary>
        /// "BUS SETTLE DELAY" of the bus-initiated sequences (page 49).
        /// </summary>
        /// <param name="ctrl">
        /// The control lines.
        /// </param>
        /// <param name="timer">
        /// True when the 400 ns are over.
        /// </param>
        private void StepBusSettle(uint ctrl, bool timer)
        {
            byte data = _bus.DataRead();
            bool reselection = (ctrl & Inp) != 0;
            bool standing = (ctrl & (Sel | Bsy)) == Sel && (data & OwnIdBit) != 0;
            int idBits = BitOperations.PopCount(data);
            if (standing && !timer)
            {
                return;
            }

            // "Signals not stable for 400 ns", or "not 1 or 2 ID bits set" for a selection and
            // "not 2 ID bits set" for a reselection: back to bus free.
            if (!standing || (reselection ? idBits != 2 : idBits > 2))
            {
                _busInitiated = false;
                _writeLock = false;
                _step = Ncr53C90Step.Idle;
                _delay = 0;
                return;
            }

            // The FIFO takes the bytes of the sequence from its bottom place on (53C94 data
            // sheet page 14). First the bus ID byte: "an un-encoded version of the state of the
            // bus during selection phase" (53C90A manual page 9).
            _fifo.Flush();
            PushFifo(data);
            _sequenceStep = 0;
            if (_selectionDma)
            {
                _commandDma = true;
                EnableDma(DmaDirection.In, false, false);
            }
            else
            {
                _commandDma = false;
            }

            _step = reselection ? Ncr53C90Step.ReselectedAssertBus : Ncr53C90Step.SelectedAssertBus;
            Drive(Bsy, Bsy);
        }

        /// <summary>
        /// "EXAMINE BYTE" of a selection with ATN (page 49; 53C90A manual pages 9 and 18).
        /// </summary>
        /// <param name="atn">
        /// True when the initiator still drives ATN.
        /// </param>
        private void StepSelectedMessage(bool atn)
        {
            PushFifo(_received);
            _messageCount++;
            bool scsi2 = (_configuration2 & (byte)Config2Flags.SCSI2FeaturesEnable) != 0;
            if (_messageCount == 1)
            {
                bool identify = (_received & 0x80) != 0;
                if (identify && !atn)
                {
                    BeginCommandSequence(true, 0);
                    return;
                }

                if (identify && scsi2)
                {
                    // 53C90A manual page 9: with the SCSI-2 bit and ATN still true the chip
                    // asks for two more message bytes.
                    TargetRequest(Ncr53C90Step.SelectedMessageByte);
                    return;
                }

                // "Not Identify MSG or bad parity or ATN = 1": "INTRPT AND STOP", step 0.
                EndBusInitiated(atn);
                return;
            }

            if (_messageCount == 2)
            {
                TargetRequest(Ncr53C90Step.SelectedMessageByte);
                return;
            }

            if (atn)
            {
                // 53C90A manual page 18, table 13: step 4, "ATN true after third" message byte.
                _sequenceStep = 4;
                EndBusInitiated(true);
                return;
            }

            BeginCommandSequence(true, 4);
        }

        private void EndBusInitiated(bool atn)
        {
            _busInitiated = false;
            _atnSeen = atn;
            EndCommand(atn ? _selectedBits | InterruptFlags.BusService : _selectedBits, true);
        }

        /// <summary>
        /// Starts the command sequence (page 55): command phase, length from the first byte.
        /// </summary>
        /// <param name="fromBus">
        /// True after a selection by an initiator, false for the receive command sequence command.
        /// </param>
        /// <param name="sequenceBase">
        /// What is added to the sequence steps 1 and 2: 4 after three message bytes (53C90A
        /// manual page 18, table 13), else 0.
        /// </param>
        private void BeginCommandSequence(bool fromBus, int sequenceBase)
        {
            _commandSequenceFromBus = fromBus;
            _sequenceBase = sequenceBase;
            _sequenceStep = (byte)(sequenceBase + 1);
            _stage = 0;
            SetTargetPhase(PhaseCommand, Ncr53C90Step.CommandSequenceMore);
        }

        private void EndCommandSequence(bool atn)
        {
            // "Seq = 2", then "ATN = 1: Set Bus Serv Int, Clear Cmds".
            _sequenceStep = (byte)(_sequenceBase + 2);
            if (_commandSequenceFromBus)
            {
                EndBusInitiated(atn);
                return;
            }

            _atnSeen = atn;
            EndCommand(atn ? InterruptFlags.FunctionComplete | InterruptFlags.BusService : InterruptFlags.FunctionComplete, atn);
        }

        /// <summary>
        /// Gives the length of a command block from its first byte.
        /// </summary>
        /// <param name="first">
        /// The first byte of the command block.
        /// </param>
        /// <param name="known">
        /// True when the group is not a reserved one.
        /// </param>
        /// <returns>
        /// 6, 10 or 12.
        /// </returns>
        /// <remarks>
        /// 53C90 data sheet page 36: group 0 six bytes, 1 ten, 2 to 4 reserved and six, 5
        /// twelve, 6 six, 7 ten. 53C90A manual page 13: with the SCSI-2 bit group 2 is ten bytes
        /// and known.
        /// </remarks>
        private int CommandLength(byte first, out bool known)
        {
            known = true;
            switch (first >> 5)
            {
                case 0:
                case 6:
                    return 6;
                case 1:
                case 7:
                    return 10;
                case 5:
                    return 12;
                case 2:
                    if ((_configuration2 & (byte)Config2Flags.SCSI2FeaturesEnable) != 0)
                    {
                        return 10;
                    }

                    known = false;
                    return 6;
                default:
                    known = false;
                    return 6;
            }
        }

        /// <summary>
        /// Decides the next byte or the end of a target command (page 56).
        /// </summary>
        /// <param name="atn">
        /// True when the initiator drives ATN.
        /// </param>
        private void StepTarget(bool atn)
        {
            const InterruptFlags Complete = InterruptFlags.FunctionComplete;
            const InterruptFlags CompleteAndService = InterruptFlags.FunctionComplete | InterruptFlags.BusService;

            switch ((CommandCode)_command)
            {
                case CommandCode.SendMessage:
                case CommandCode.SendStatus:
                case CommandCode.SendData:
                    if (_stage != 0 && atn)
                    {
                        // "ATN = 1": "Set Bus Serv Int", "Clear Cmds"; the command ends early.
                        _atnSeen = true;
                        EndCommand(CompleteAndService, true);
                        return;
                    }

                    if (_fifo.IsEmpty)
                    {
                        if (DmaDataPending && !_abortDma)
                        {
                            return;
                        }

                        EndCommand(Complete, false);
                        return;
                    }

                    if (_abortDma)
                    {
                        EndCommand(Complete, false);
                        return;
                    }

                    _stage = 1;
                    TargetSend(PopFifo(), Ncr53C90Step.TargetNext);
                    return;

                case CommandCode.ReceiveCommand:
                case CommandCode.ReceiveData:
                    if (_stage != 0)
                    {
                        if (atn)
                        {
                            _atnSeen = true;
                            EndCommand(CompleteAndService, true);
                            return;
                        }

                        // 53C90 data sheet page 40: "If DMA is not enabled, only one byte will be
                        // received into the FIFO."
                        if (!_commandDma || _counter.TerminalCount || _abortDma)
                        {
                            EndCommand(Complete, false);
                            return;
                        }
                    }

                    RequestTargetByte();
                    return;

                case CommandCode.ReceiveMessage:
                    if (_stage != 0)
                    {
                        if (!_commandDma || _counter.TerminalCount)
                        {
                            // "Good Parity and Cmp": with "ATN = 1" the bus service bit as well.
                            _atnSeen = atn;
                            EndCommand(atn ? CompleteAndService : Complete, atn);
                            return;
                        }

                        if (!atn)
                        {
                            // "Good Parity and Not Cmp and ATN = 0": "Clear Cmds", function complete.
                            EndCommand(Complete, true);
                            return;
                        }
                    }

                    RequestTargetByte();
                    return;

                case CommandCode.DisconnectSequence:
                case CommandCode.TerminateSequence:
                case CommandCode.TargetCommandComplete:
                    StepTargetSequence(atn);
                    return;

                default:
                    EndCommand(Complete, false);
                    return;
            }
        }

        private void RequestTargetByte()
        {
            if (_fifo.IsFull)
            {
                return;
            }

            if (_commandDma)
            {
                // "Data out phase ... REQ" (53C94 data sheet page 13): as target the counter
                // counts a received byte when the chip asks for it.
                _counter.Decrement();
            }

            TargetRequest(Ncr53C90Step.TargetByteTaken);
        }

        /// <summary>
        /// The three two-byte target sequences: disconnect, terminate and command complete.
        /// </summary>
        /// <param name="atn">
        /// True when the initiator drives ATN.
        /// </param>
        /// <remarks>
        /// 53C90 data sheet page 48 (sequence steps) and page 56 (flow chart).
        /// </remarks>
        private void StepTargetSequence(bool atn)
        {
            switch (_stage)
            {
                case 0:
                    _stage = 1;
                    TargetSend(PopFifo(), Ncr53C90Step.TargetNext);
                    return;

                case 1:
                    if (atn)
                    {
                        // Step 0: one byte sent, "ATN on".
                        _atnSeen = true;
                        EndCommand(InterruptFlags.FunctionComplete | InterruptFlags.BusService, true);
                        return;
                    }

                    _sequenceStep = 1;
                    _stage = 2;
                    SetTargetPhase(PhaseMessageIn, Ncr53C90Step.TargetNext);
                    return;

                case 2:
                    _stage = 3;
                    TargetSend(PopFifo(), Ncr53C90Step.TargetNext);
                    return;

                default:
                    if (atn)
                    {
                        // Step 1: second byte sent, "ATN on".
                        _atnSeen = true;
                        EndCommand(InterruptFlags.FunctionComplete | InterruptFlags.BusService, true);
                        return;
                    }

                    _sequenceStep = 2;
                    if ((CommandCode)_command == CommandCode.TargetCommandComplete)
                    {
                        EndCommand(InterruptFlags.FunctionComplete, false);
                        return;
                    }

                    // "DISCONN", "Set Disc Int", "Set Func Comp Int", "Clear Cmds".
                    DisconnectReset();
                    RaiseInterrupt(InterruptFlags.Disconnect | InterruptFlags.FunctionComplete);
                    return;
            }
        }
    }
}
