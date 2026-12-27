//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.WesternDigital.SCSI.WD33C93
{
    // The commands and the work on the SCSI bus. Section numbers are those of the data sheet.
    public sealed partial class WD33C93A
    {
        // What the chip does when its counter runs out or the thing it waits for happens.
        private enum Work
        {
            Idle,
            Answer,
            WaitBusFree,
            TakeBus,
            RaiseSelect,
            PutAddresses,
            ReleaseBusy,
            LookForTarget,
            WaitForTarget,
            GiveUpTarget,
            WaitRequest,
            HoldAcknowledge,
            WaitTargetGone
        }

        // The part of a Select-and-Transfer whose byte is under way.
        private enum Part
        {
            None,
            Identify,
            Command,
            Data,
            Status,
            Message
        }

        // Command phase register values, section 7.6.1.
        private const byte PhaseNone = 0x00;
        private const byte PhaseSelected = 0x10;
        private const byte PhaseIdentified = 0x20;
        private const byte PhaseCommand = 0x30;
        private const byte PhaseSavedPointer = 0x41;
        private const byte PhaseDisconnecting = 0x42;
        private const byte PhaseDisconnected = 0x43;
        private const byte PhaseReselected = 0x44;
        private const byte PhaseDataDone = 0x46;
        private const byte PhaseStatus = 0x47;
        private const byte PhaseStatusDone = 0x50;
        private const byte PhaseComplete = 0x60;

        // The three phase lines as a number, MSG C/D I/O: section 6.2.19, table of the MCI field.
        private const int DataOut = 0;
        private const int DataIn = 1;
        private const int CommandOut = 2;
        private const int StatusIn = 3;
        private const int MessageOut = 6;
        private const int MessageIn = 7;

        private const long NoCount = -1;

        private Work _work;
        private Part _part;
        private long _wait = NoCount;      // clocks to the next step, or NoCount while waiting
        private WD33C93Status _answer;
        private int _command;              // the running level II command, 0 when none
        private bool _connected;
        private bool _acknowledgeHeld;
        private bool _requestSeen;         // the host has been told of the REQ that is up now
        private bool _abort;
        private bool _dataPhase;
        private bool _dataIn;
        private byte _message;             // the message of a Select-and-Transfer
        private bool _refuseMessage;
        private int _phase;                // the phase of a Transfer Info, or -1 before its first byte
        private int _bytesLeft;            // still to move on the SCSI bus
        private int _hostBytes;            // still to come from the host

        /// <summary>
        /// The bus tells of a change of BSY or REQ.
        /// </summary>
        public override void scsi_ctrl_changed()
        {
            SCSIControl lines = (SCSIControl)_bus.ControlRead();
            if ((lines & SCSIControl.S_REQ) == 0) _requestSeen = false;
            // The answer to a selection ends the timeout that is being counted.
            if (_work == Work.WaitForTarget && (lines & SCSIControl.S_BSY) != 0) _wait = 1;
            else Wake();
        }

        internal override long ClocksUntilStep() => _wait == NoCount ? long.MaxValue : _wait;

        internal override void SkipClocks(long clocks)
        {
            if (_wait != NoCount) _wait -= clocks;
        }

        internal override void Clock()
        {
            if (_wait == NoCount || --_wait > 0) return;
            _wait = NoCount;
            Step();
            UpdateDmaRequest();
        }

        // Something happened that the chip may wait for. A count that runs goes on.
        private void Wake()
        {
            if (_wait == NoCount) _wait = 1;
        }

        private void Next(Work work, long clocks)
        {
            _work = work;
            _wait = clocks;
        }

        private long Nanoseconds(long time) => Math.Max(1, (time * _clockHz + 999_999_999) / 1_000_000_000);

        // ── Commands ────────────────────────────────────────────────────────

        private void WriteCommand(byte value)
        {
            WD33C93Command command = (WD33C93Command)(value & 0x7F);
            // The target has left and the host is not told yet: that interrupt comes with the command.
            if (_connected && _work == Work.Idle && !TargetAnswered() && command != WD33C93Command.Reset) LookAtBus();
            // Section 6.2.1, LCI. Reset is let through: "may be executed in any state" (7.4.1).
            if (_interrupt && command != WD33C93Command.Reset)
            {
                _commandIgnored = true;
                return;
            }
            _commandIgnored = false;
            _registers[(int)WD33C93Register.Command] = value;

            switch (command)
            {
                case WD33C93Command.Reset:
                    SoftwareReset();
                    break;
                case WD33C93Command.Abort:
                    Abort();
                    break;
                case WD33C93Command.AssertAtn:
                    if (_connected) SetLines(SCSIControl.S_ATN, SCSIControl.S_ATN);
                    break;
                case WD33C93Command.NegateAck:
                    ReleaseAcknowledge();
                    Wake();
                    break;
                case WD33C93Command.Disconnect:
                    StopAll();
                    break;
                case WD33C93Command.SetIntermediateDisconnect:
                    _registers[(int)WD33C93Register.Control] |= IntermediateDisconnect;
                    break;
                default:
                    StartLevelTwo(command);
                    break;
            }
            UpdateDmaRequest();
        }

        private void StartLevelTwo(WD33C93Command command)
        {
            // Section 7.2: what a second one does is not defined; here the first goes on.
            if (_command != 0) return;
            switch (command)
            {
                case WD33C93Command.SelectWithAtn:
                case WD33C93Command.Select:
                    if (_connected) break;
                    Begin(command);
                    Next(Work.WaitBusFree, 1);
                    return;
                case WD33C93Command.SelectWithAtnAndTransfer:
                case WD33C93Command.SelectAndTransfer:
                    Begin(command);
                    if (_connected) ResumeTransfer();
                    else
                    {
                        CommandPhase = PhaseNone;
                        Next(Work.WaitBusFree, 1);
                    }
                    return;
                case WD33C93Command.TransferInfo:
                    if (!_connected) break;
                    Begin(command);
                    // SBT, or a count of 0: exactly one byte (sections 6.2.16 and 6.2.20).
                    if (_bytesLeft == 0 || (_registers[(int)WD33C93Register.Command] & 0x80) != 0) _bytesLeft = 1;
                    ReleaseAcknowledge();
                    Next(Work.WaitRequest, 1);
                    return;
            }
            Answer(WD33C93Status.InvalidCommand);
        }

        private void Begin(WD33C93Command command)
        {
            _command = (int)command;
            _abort = false;
            _part = Part.None;
            _phase = -1;
            _dataPhase = false;
            _dataIn = false;
            EmptyBuffer();
            _bytesLeft = _registers[(int)WD33C93Register.CountHigh] << 16
                | _registers[(int)WD33C93Register.CountMiddle] << 8
                | _registers[(int)WD33C93Register.CountLow];
        }

        // Section 6.3.2.
        private void SoftwareReset()
        {
            StopAll();
            TakeOwnId();
            Array.Clear(_registers, 1, 0x18);
            SetInterrupt(false);
            Answer(_advanced ? WD33C93Status.ResetAdvanced : WD33C93Status.Reset);
        }

        // Section 7.4.2. With no command running there is nothing to stop; the data sheet does not say
        // that an interrupt comes then.
        private void Abort()
        {
            if (_command == 0) return;
            switch (_work)
            {
                case Work.WaitBusFree:
                case Work.TakeBus:
                    Finish(WD33C93Status.SelectAborted);
                    break;
                case Work.RaiseSelect:
                case Work.PutAddresses:
                case Work.ReleaseBusy:
                case Work.LookForTarget:
                case Work.WaitForTarget:
                    _abort = true;
                    WithdrawSelection();
                    break;
                default:
                    _abort = true;
                    Wake();
                    break;
            }
        }

        // Everything the chip drives is let go and no command runs.
        private void StopAll()
        {
            _command = 0;
            _connected = false;
            _acknowledgeHeld = false;
            _abort = false;
            _dataPhase = false;
            _dataIn = false;
            _part = Part.None;
            _work = Work.Idle;
            _wait = NoCount;
            EmptyBuffer();
            UpdateDmaRequest();
            _bus.DataWrite(scsi_refid, 0);
            SetLines(0, OwnLines);
        }

        private void Answer(WD33C93Status status)
        {
            _answer = status;
            Next(Work.Answer, 1);
        }

        private void Tell(int status)
        {
            _registers[(int)WD33C93Register.ScsiStatus] = (byte)status;
            SetInterrupt(true);
        }

        // The end of a level II command. The count register then holds the bytes not moved (6.2.16).
        private void Finish(WD33C93Status status, int phase = 0)
        {
            _registers[(int)WD33C93Register.CountHigh] = (byte)(_bytesLeft >> 16);
            _registers[(int)WD33C93Register.CountMiddle] = (byte)(_bytesLeft >> 8);
            _registers[(int)WD33C93Register.CountLow] = (byte)_bytesLeft;
            _command = 0;
            _abort = false;
            _hostBytes = 0;
            if (!_dataIn) EmptyBuffer();
            _requestSeen = (Lines & SCSIControl.S_REQ) != 0;
            _work = Work.Idle;
            _wait = NoCount;
            Tell((int)status + phase);
        }

        // ── Bus ─────────────────────────────────────────────────────────────

        private SCSIControl Lines => (SCSIControl)_bus.ControlRead();

        private byte CommandPhase
        {
            get => _registers[(int)WD33C93Register.CommandPhase];
            set => _registers[(int)WD33C93Register.CommandPhase] = value;
        }

        private void SetLines(SCSIControl value, SCSIControl mask) => _bus.ControlWrite(scsi_refid, value, mask);

        private void ReleaseAcknowledge()
        {
            if (!_acknowledgeHeld) return;
            _acknowledgeHeld = false;
            SetLines(0, SCSIControl.S_ACK);
        }

        private bool IsRunning(WD33C93Command command) => _command == (int)command;

        private void Step()
        {
            switch (_work)
            {
                case Work.Idle: LookAtBus(); break;
                case Work.Answer:
                    _work = Work.Idle;
                    Tell((int)_answer);
                    break;
                case Work.WaitBusFree:
                    // "BSY, SEL high to BSY low": 12 to 16 clocks (9.2.1).
                    if ((Lines & (SCSIControl.S_BSY | SCSIControl.S_SEL)) == 0) Next(Work.TakeBus, 12);
                    break;
                case Work.TakeBus: TakeBus(); break;
                case Work.RaiseSelect: RaiseSelect(); break;
                case Work.PutAddresses: PutAddresses(); break;
                case Work.ReleaseBusy:
                    // The target may answer 400 ns after BSY went away (9.2.2).
                    Next(Work.LookForTarget, Nanoseconds(400));
                    SetLines(0, SCSIControl.S_BSY);
                    break;
                case Work.LookForTarget: LookForTarget(); break;
                case Work.WaitForTarget:
                    if (TargetAnswered()) EndSelection();
                    else WithdrawSelection();
                    break;
                case Work.GiveUpTarget: GiveUpTarget(); break;
                case Work.WaitRequest: LookAtRequest(); break;
                case Work.HoldAcknowledge: EndByte(); break;
                case Work.WaitTargetGone: LookForBusFree(); break;
            }
        }

        // No command runs: the chip tells of the target's requests and of its leaving (6.2.19, 8x).
        private void LookAtBus()
        {
            if (!_connected || _interrupt) return;
            SCSIControl lines = Lines;
            if ((lines & SCSIControl.S_BSY) == 0)
            {
                _connected = false;
                _acknowledgeHeld = false;
                SetLines(0, OwnLines);
                Tell((int)WD33C93Status.Disconnected);
                return;
            }
            if ((lines & SCSIControl.S_REQ) == 0 || _requestSeen || _acknowledgeHeld) return;
            _requestSeen = true;
            Tell((int)WD33C93Status.ServiceRequired + PhaseOf(lines));
        }

        private static int PhaseOf(SCSIControl lines) => (int)(lines & SCSIControl.S_PHASE_MASK);

        // ── Selection, sections 7.5.1, 9.2.1 and 9.2.2 ──────────────────────

        private void TakeBus()
        {
            if ((Lines & (SCSIControl.S_BSY | SCSIControl.S_SEL)) != 0)
            {
                _work = Work.WaitBusFree;
                return;
            }
            _bus.DataWrite(scsi_refid, (byte)(1 << scsi_id));
            SetLines(SCSIControl.S_BSY, SCSIControl.S_BSY);
            Next(Work.RaiseSelect, Nanoseconds(2200));
        }

        private void RaiseSelect()
        {
            // The highest address wins the arbitration.
            if (_bus.DataRead() >> (scsi_id + 1) != 0)
            {
                _bus.DataWrite(scsi_refid, 0);
                SetLines(0, SCSIControl.S_BSY);
                Next(Work.WaitBusFree, 1);
                return;
            }
            SetLines(SCSIControl.S_SEL, SCSIControl.S_SEL);
            Next(Work.PutAddresses, Nanoseconds(1200));
        }

        private void PutAddresses()
        {
            int target = _registers[(int)WD33C93Register.DestinationId] & 7;
            _bus.DataWrite(scsi_refid, (byte)(1 << scsi_id | 1 << target));
            if (IsRunning(WD33C93Command.SelectWithAtn) || IsRunning(WD33C93Command.SelectWithAtnAndTransfer))
                SetLines(SCSIControl.S_ATN, SCSIControl.S_ATN);
            Next(Work.ReleaseBusy, Nanoseconds(200));
        }

        private bool TargetAnswered() => (Lines & SCSIControl.S_BSY) != 0;

        private void LookForTarget()
        {
            if (TargetAnswered())
            {
                EndSelection();
                return;
            }
            // Register = milliseconds x MHz / 80 (6.2.5), so one step is 80,000 clocks. 0: no timeout.
            int timeout = _registers[(int)WD33C93Register.Timeout];
            _work = Work.WaitForTarget;
            _wait = timeout == 0 ? NoCount : timeout * 80_000L;
        }

        // Section 7.4.2: the addresses go away while SEL stays, and the target has 200 us more.
        private void WithdrawSelection()
        {
            _bus.DataWrite(scsi_refid, 0);
            SetLines(0, SCSIControl.S_BSY);
            Next(Work.GiveUpTarget, Nanoseconds(200_000));
        }

        private void GiveUpTarget()
        {
            if (TargetAnswered())
            {
                EndSelection();
                return;
            }
            SetLines(0, OwnLines);
            Finish(_abort ? WD33C93Status.SelectAborted : WD33C93Status.SelectTimeout);
        }

        private void EndSelection()
        {
            _connected = true;
            _requestSeen = false;
            _bus.DataWrite(scsi_refid, 0);
            SetLines(0, SCSIControl.S_SEL);
            if (IsRunning(WD33C93Command.SelectWithAtn) || IsRunning(WD33C93Command.Select))
            {
                Finish(WD33C93Status.Selected);
                // The first REQ after the selection is told on its own.
                _requestSeen = false;
                return;
            }
            CommandPhase = PhaseSelected;
            Next(Work.WaitRequest, 1);
        }

        // ── Bytes ───────────────────────────────────────────────────────────

        // The shortest time from one byte to the next, in input clocks: 2 to 8 cycles of half the
        // divided clock (6.2.15). It counts for asynchronous transfers too.
        private long BytePeriod()
        {
            int cycles = (_registers[(int)WD33C93Register.Synchronous] >> 4) & 7;
            if (cycles < 2) cycles = 8;
            return (cycles * _divisor + 1) / 2;
        }

        private void LookAtRequest()
        {
            SCSIControl lines = Lines;
            bool gone = (lines & SCSIControl.S_BSY) == 0;
            bool request = (lines & SCSIControl.S_REQ) != 0;
            int phase = PhaseOf(lines);
            bool transferInfo = IsRunning(WD33C93Command.TransferInfo);
            bool ends = gone || _abort || _bytesLeft == 0 || (request && phase != (transferInfo ? _phase : DataIn));

            // No interrupt before the host has taken every byte, in any phase that brings bytes in. Seen
            // in boot ROM 6.0 of the A590: it gives up when the interrupt is there before its status or
            // message byte. For the data phase section 6.2.21 says the same.
            if (_dataIn && ends && _bufferCount > 0) return;
            if (transferInfo && _phase == MessageIn && _bytesLeft == 0)
            {
                // ACK stays up so that the host can look at the message and refuse it.
                Finish(WD33C93Status.MessageInPaused);
                return;
            }
            if (gone)
            {
                _connected = false;
                SetLines(0, OwnLines);
                Finish(WD33C93Status.UnexpectedDisconnect);
                return;
            }
            if (_abort)
            {
                Finish(WD33C93Status.TransferAborted, phase);
                return;
            }
            if (!request) return;
            if (transferInfo) ContinueTransferInfo(phase);
            else ContinueSelectAndTransfer(phase);
        }

        // Opens a phase whose bytes go through the buffer.
        private void OpenBuffer(int phase)
        {
            EmptyBuffer();
            _dataPhase = phase == DataOut || phase == DataIn;
            _dataIn = (phase & 1) != 0;
            _hostBytes = _dataIn ? 0 : _bytesLeft;
            UpdateDmaRequest();
        }

        private void MoveBufferByte()
        {
            if (_dataIn)
            {
                if (_bufferCount == BufferBytes) return;
                Append(_bus.DataRead());
                Acknowledge();
                return;
            }
            if (_bufferCount == 0) return;
            byte value = _buffer[_bufferStart];
            _bufferStart = (_bufferStart + 1) % BufferBytes;
            _bufferCount--;
            Send(value);
        }

        private void Send(byte value)
        {
            _bus.DataWrite(scsi_refid, value);
            Acknowledge();
        }

        private void Acknowledge()
        {
            Next(Work.HoldAcknowledge, Math.Max(1, BytePeriod() / 2));
            _acknowledgeHeld = true;
            SetLines(SCSIControl.S_ACK, SCSIControl.S_ACK);
        }

        private void EndByte()
        {
            if ((Lines & SCSIControl.S_REQ) != 0) return;
            _bus.DataWrite(scsi_refid, 0);
            long period = BytePeriod();
            Next(Work.WaitRequest, Math.Max(1, period - period / 2));
            if (IsRunning(WD33C93Command.TransferInfo)) EndTransferInfoByte();
            else EndSelectAndTransferByte();
        }

        // ── Transfer Info, section 7.5.6 ────────────────────────────────────

        private void ContinueTransferInfo(int phase)
        {
            if (_bytesLeft == 0)
            {
                Finish(WD33C93Status.TransferDone, phase);
                return;
            }
            if (_phase < 0)
            {
                _phase = phase;
                OpenBuffer(phase);
            }
            else if (phase != _phase)
            {
                Finish(WD33C93Status.UnexpectedPhase, phase);
                return;
            }
            // ATN goes away before the last byte of a message (7.4.4).
            if (phase == MessageOut && _bytesLeft == 1 && _bufferCount > 0) SetLines(0, SCSIControl.S_ATN);
            MoveBufferByte();
        }

        private void EndTransferInfoByte()
        {
            _bytesLeft--;
            if (_phase != MessageIn || _bytesLeft != 0) ReleaseAcknowledge();
        }

        // ── Select-and-Transfer, section 7.6.1 ──────────────────────────────

        // Where the command goes on is in the command phase register. ACK is let go of except at the
        // values whose line in the table of resume values does not name it.
        private void ResumeTransfer()
        {
            byte phase = CommandPhase;
            if (phase != PhaseSelected && phase != PhaseCommand && phase != PhaseReselected && phase != PhaseDataDone)
                ReleaseAcknowledge();
            if (phase == PhaseDisconnecting) Next(Work.WaitTargetGone, 1);
            else if (phase == PhaseComplete) CommandCompleted();
            else Next(Work.WaitRequest, 1);
        }

        // Groups 0, 1 and 5 are known; for others the host gives the length in the own ID register when
        // the advanced features are on, else it is 6 (7.3.2).
        private int CommandLength()
        {
            switch (_registers[(int)WD33C93Register.CommandBlock] >> 5)
            {
                case 0: return 6;
                case 1: return 10;
                case 5: return 12;
                default: return _advanced ? Math.Min(12, _registers[(int)WD33C93Register.OwnId] & 0x0F) : 6;
            }
        }

        private void ContinueSelectAndTransfer(int phase)
        {
            byte done = CommandPhase;
            if (done == PhaseSelected && IsRunning(WD33C93Command.SelectWithAtnAndTransfer))
            {
                if (phase == MessageOut) SendIdentify();
                else Finish(WD33C93Status.UnexpectedPhase, phase);
                return;
            }
            if (done < PhaseCommand + CommandLength())
            {
                if (phase == CommandOut) SendCommandByte();
                else Finish(WD33C93Status.UnexpectedPhase, phase);
                return;
            }
            switch (phase)
            {
                case DataOut:
                case DataIn:
                    if (DataIsExpected(done, phase))
                    {
                        if (_part != Part.Data)
                        {
                            _part = Part.Data;
                            OpenBuffer(phase);
                        }
                        MoveBufferByte();
                        return;
                    }
                    break;
                case StatusIn:
                    // With bytes left the target ended the data early, and the host is told.
                    if (done >= PhaseStatusDone || (_bytesLeft > 0 && done != PhaseDataDone)) break;
                    CommandPhase = PhaseStatus;
                    _part = Part.Status;
                    _registers[(int)WD33C93Register.TargetLun] = _bus.DataRead();
                    Acknowledge();
                    return;
                case MessageIn:
                    ReceiveMessage(done);
                    return;
            }
            Finish(WD33C93Status.UnexpectedPhase, phase);
        }

        private bool DataIsExpected(byte done, int phase)
        {
            if (_bytesLeft == 0 || done >= PhaseDataDone) return false;
            if (_part == Part.Data && _dataIn != (phase == DataIn)) return false;
            // Only the advanced features compare the direction (7.3.3).
            return !_advanced || ((_registers[(int)WD33C93Register.DestinationId] & DirectionIn) != 0) == (phase == DataIn);
        }

        private void SendIdentify()
        {
            byte message = (byte)(0x80 | _registers[(int)WD33C93Register.TargetLun] & 7);
            if ((_registers[(int)WD33C93Register.SourceId] & EnableReselection) != 0) message |= 0x40;
            _part = Part.Identify;
            SetLines(0, SCSIControl.S_ATN);
            Send(message);
        }

        private void SendCommandByte()
        {
            if (CommandPhase < PhaseCommand) CommandPhase = PhaseCommand;
            _part = Part.Command;
            Send(_registers[(int)WD33C93Register.CommandBlock + CommandPhase - PhaseCommand]);
        }

        // A message the command does not know is left in the data register with ACK held.
        private void ReceiveMessage(byte done)
        {
            _message = _bus.DataRead();
            bool known = done == PhaseStatusDone
                ? _message == (byte)SCSIMessages.SM_COMMAND_COMPLETE
                : _message == (byte)SCSIMessages.SM_SAVE_DATA_POINTER || _message == (byte)SCSIMessages.SM_DISCONNECT;
            _part = Part.Message;
            _refuseMessage = !known;
            Acknowledge();
        }

        private void EndSelectAndTransferByte()
        {
            switch (_part)
            {
                case Part.Identify:
                    CommandPhase = PhaseIdentified;
                    break;
                case Part.Command:
                    CommandPhase++;
                    break;
                case Part.Data:
                    if (--_bytesLeft == 0) CommandPhase = PhaseDataDone;
                    break;
                case Part.Status:
                    CommandPhase = PhaseStatusDone;
                    break;
                case Part.Message:
                    EndMessage();
                    return;
            }
            ReleaseAcknowledge();
        }

        private void EndMessage()
        {
            if (_refuseMessage)
            {
                OpenBuffer(MessageIn);
                Append(_message);
                Finish(WD33C93Status.UnexpectedPhase, MessageIn);
                return;
            }
            if (_message == (byte)SCSIMessages.SM_SAVE_DATA_POINTER)
            {
                CommandPhase = PhaseSavedPointer;
                Finish(WD33C93Status.SaveDataPointer);
                return;
            }
            if (_message == (byte)SCSIMessages.SM_DISCONNECT)
            {
                CommandPhase = PhaseDisconnecting;
                Next(Work.WaitTargetGone, 1);
                ReleaseAcknowledge();
                return;
            }
            CommandPhase = PhaseComplete;
            ReleaseAcknowledge();
            CommandCompleted();
        }

        private void CommandCompleted()
        {
            if ((_registers[(int)WD33C93Register.Control] & EndingDisconnect) != 0) Next(Work.WaitTargetGone, 1);
            else Finish(WD33C93Status.SelectAndTransferDone);
        }

        private void LookForBusFree()
        {
            if ((Lines & SCSIControl.S_BSY) != 0)
            {
                if (_abort) Finish(WD33C93Status.TransferAborted, PhaseOf(Lines));
                return;
            }
            _connected = false;
            if (CommandPhase == PhaseComplete)
            {
                Finish(WD33C93Status.SelectAndTransferDone);
                return;
            }
            if (_abort)
            {
                Finish(WD33C93Status.SelectAborted);
                return;
            }
            CommandPhase = PhaseDisconnected;
            // Without IDI the chip waits here for the target to come back.
            if ((_registers[(int)WD33C93Register.Control] & IntermediateDisconnect) != 0) Finish(WD33C93Status.Disconnected);
        }
    }
}
