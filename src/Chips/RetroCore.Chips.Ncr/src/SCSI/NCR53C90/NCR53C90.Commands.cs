//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29 to 31, 34, 36 and 39 to 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 12, 14, 24 to 31
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 15 and 28 to 35
//

using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The command register side of the chip: which command is taken and how it starts.
    /// </summary>
    public partial class NCR53C90
    {
        private byte _command;
        private bool _commandDma;

        /// <summary>
        /// The host writes the command register.
        /// </summary>
        /// <param name="value">
        /// The command byte.
        /// </param>
        private void WriteCommand(byte value)
        {
            byte code = (byte)(value & (byte)CommandFlags.CommandMask);

            // 53C90 data sheet page 31: "the RESET chip and RESET SCSI Bus commands execute as
            // soon as they are loaded into the top of the Command Register."
            if (code == (byte)CommandCode.ResetChip)
            {
                HardReset();
                _commands.LoadImmediate(value);

                // 53C90 data sheet page 44: "The Reset Chip command will remain in the top of the
                // Command Register (locking the ESP and its registers in a reset state) until a
                // new command is loaded. The new command must be a NOP command. This command
                // might not be readable or executable." Here the next command ends the reset
                // state and is carried out. The two later manuals ask for the NOP too (53C90A
                // manual page 25, 53C94 data sheet page 29) without saying how the chip is
                // held; the same is done for them, which is in no document.
                _heldInReset = true;
                return;
            }

            // 53C90 data sheet page 38: "While a Bus Initiated Sequence is in progress, the
            // command register is held reset. If a command is issued while a Bus Initiated
            // sequence is in progress, the command will be ignored."
            if (_busInitiated || _writeLock)
            {
                return;
            }

            _heldInReset = false;

            if (code == (byte)CommandCode.ResetSCSIBus)
            {
                if ((value & (byte)CommandFlags.DMA) != 0)
                {
                    _counter.Load();
                }

                _commands.LoadImmediate(value);
                StartResetBus();
                return;
            }

            // 53C94 data sheet page 14: "Reset chip, reset SCSI bus and target stop DMA execute
            // immediately, all others wait for the previous command to complete."
            if (code == (byte)CommandCode.TargetAbortDMA && _traits.HasTargetAbortDma)
            {
                if (!IsLegalCommand(code))
                {
                    IllegalCommand();
                    return;
                }

                // 53C94 data sheet page 29: "the ASC will reset the DMA interface (release DREQ)
                // then terminate the current command." An asynchronous send or receive then
                // "completes immediately": at the end of the byte that is on the bus.
                _abortDma = true;
                _dmaEnabled = false;
                _busEvent = true;
                UpdateDmaRequest();
                return;
            }

            bool starts = !_commands.BottomBusy && !_commands.TopValid;
            if (!_commands.Write(value))
            {
                // "The top of the command register has been overwritten" (53C94 data sheet page 15).
                _interrupts.SetStatus(StatusFlags.GrossError);
            }

            if (starts)
            {
                StartCommand();
            }
        }

        /// <summary>
        /// Tells whether a command code exists on this model and fits the state of the chip.
        /// </summary>
        /// <param name="code">
        /// The command code without the DMA bit.
        /// </param>
        /// <returns>
        /// True when the chip takes the command.
        /// </returns>
        /// <remarks>
        /// 53C90 data sheet page 31: "An illegal interrupt is generated if the ESP is not
        /// currently in the mode specified by bits 6-4, or if bits 3-0 specify an unsupported
        /// command." The test register can force a mode (53C90 data sheet page 34).
        /// </remarks>
        private bool IsLegalCommand(byte code)
        {
            bool testMode = (_configuration1 & (byte)Config1Flags.ChipTestEnable) != 0;
            bool asInitiator = _mode == ChipMode.Initiator || (testMode && (_testRegister & 0x02) != 0);
            bool asTarget = _mode == ChipMode.Target || (testMode && (_testRegister & 0x01) != 0);

            switch (code >> 4)
            {
                case 0:
                    if (code <= (byte)CommandCode.ResetSCSIBus)
                    {
                        return true;
                    }

                    if (code == (byte)CommandCode.TargetAbortDMA)
                    {
                        return _traits.HasTargetAbortDma && asTarget;
                    }

                    return code == 0x07 && _traits.CommandSevenIsNotIllegal;

                case 1:
                    if (!asInitiator)
                    {
                        return false;
                    }

                    switch ((CommandCode)code)
                    {
                        case CommandCode.TransferInfo:
                        case CommandCode.InitiatorCommandComplete:
                        case CommandCode.TransferPad:
                            return !(_ackHeld && _traits.IllegalWhileAckAsserted);
                        case CommandCode.MessageAccepted:
                        case CommandCode.SetATN:
                            return true;
                        case CommandCode.ResetATN:
                            return _traits.HasResetAtn;
                        default:
                            return false;
                    }

                case 2:
                    return asTarget && code <= (byte)CommandCode.ReceiveCommandSequence && code != 0x26;

                case 4:
                    if (_mode != ChipMode.Disconnected)
                    {
                        return false;
                    }

                    return code <= (byte)CommandCode.DisableSelectionReselection
                        || (code == (byte)CommandCode.SelectWithATN3 && _traits.HasSelectWithAtn3);

                default:
                    return false;
            }
        }

        /// <summary>
        /// "SET ILLEGAL CMD INT", "Clear Cmds" (53C90 data sheet page 52).
        /// </summary>
        private void IllegalCommand()
        {
            _commands.Clear();
            RaiseInterrupt(InterruptFlags.IllegalCommand);
        }

        /// <summary>
        /// The bottom command ended: a waiting command falls down and starts.
        /// </summary>
        private void CommandDone()
        {
            if (_commands.CompleteBottom())
            {
                StartCommand();
            }
        }

        /// <summary>
        /// Starts the command in the bottom place of the command register.
        /// </summary>
        private void StartCommand()
        {
            byte raw = _commands.Bottom;
            byte code = (byte)(raw & (byte)CommandFlags.CommandMask);
            if (!IsLegalCommand(code))
            {
                IllegalCommand();
                return;
            }

            if ((raw & (byte)CommandFlags.DMA) != 0
                && _traits.IllegalSelectWithDmaAfterEnableWithDma
                && _selectionEnabled
                && _selectionDma
                && (code >> 4) == 4
                && code <= (byte)CommandCode.SelectWithATNAndStop)
            {
                IllegalCommand();
                return;
            }

            _command = code;
            _commandDma = (raw & (byte)CommandFlags.DMA) != 0;
            _abortDma = false;
            if (_dmaEnabled)
            {
                DmaOff();
            }

            // 53C94 data sheet page 13: "Any DMA command will load count into the counter. A DMA
            // NOP (80 hex) will load the counter while the non-DMA NOP (00) will not."
            if (_commandDma)
            {
                _counter.Load();
            }

            switch ((CommandCode)code)
            {
                case CommandCode.FlushFIFO:
                    _fifo.Flush();
                    UpdateDmaRequest();
                    CommandDone();
                    break;

                case CommandCode.TransferInfo:
                    StartTransfer(false);
                    break;

                case CommandCode.TransferPad:
                    StartTransfer(true);
                    break;

                case CommandCode.InitiatorCommandComplete:
                    if (_commandDma)
                    {
                        EnableDma(DmaDirection.In, false, false);
                    }

                    _step = Ncr53C90Step.CommandCompleteStatus;
                    _busEvent = true;
                    break;

                case CommandCode.MessageAccepted:
                    // 53C90 data sheet page 43: "releases the ACK signal. Upon completion of this
                    // command, the chip waits for the target to assert REQ and then generates a
                    // bus service interrupt."
                    Drive(0, Ack);
                    _ackHeld = false;
                    _step = Ncr53C90Step.MessageAcceptedWaitForReq;
                    break;

                case CommandCode.SetATN:
                    Drive(Atn, Atn);
                    CommandDone();
                    break;

                case CommandCode.ResetATN:
                    Drive(0, Atn);
                    CommandDone();
                    break;

                case CommandCode.Reselect:
                case CommandCode.SelectWithoutATN:
                case CommandCode.SelectWithATN:
                case CommandCode.SelectWithATNAndStop:
                case CommandCode.SelectWithATN3:
                    StartSelect((CommandCode)code);
                    break;

                case CommandCode.EnableSelectionReselection:
                    // 53C90 data sheet page 40: with the DMA bit "the ESP will DMA the received
                    // data to buffer memory".
                    _selectionEnabled = true;
                    _selectionDma = _commandDma;
                    _busEvent = true;
                    CommandDone();
                    break;

                case CommandCode.DisableSelectionReselection:
                    // 53C90 data sheet page 40: "resets the internal mode bits ... then generates
                    // a function complete interrupt".
                    _selectionEnabled = false;
                    RaiseInterrupt(InterruptFlags.FunctionComplete);
                    CommandDone();
                    break;

                case CommandCode.SendMessage:
                    StartTargetTransfer(PhaseMessageIn, true);
                    break;

                case CommandCode.SendStatus:
                    StartTargetTransfer(PhaseStatus, true);
                    break;

                case CommandCode.SendData:
                    StartTargetTransfer(PhaseDataIn, true);
                    break;

                case CommandCode.ReceiveMessage:
                    StartTargetTransfer(PhaseMessageOut, false);
                    break;

                case CommandCode.ReceiveCommand:
                    StartTargetTransfer(PhaseCommand, false);
                    break;

                case CommandCode.ReceiveData:
                    StartTargetTransfer(PhaseDataOut, false);
                    break;

                case CommandCode.DisconnectSequence:
                    StartTargetTransfer(PhaseMessageIn, true);
                    break;

                case CommandCode.TerminateSequence:
                case CommandCode.TargetCommandComplete:
                    StartTargetTransfer(PhaseStatus, true);
                    break;

                case CommandCode.Disconnect:
                    // 53C90 data sheet page 41: "releases all SCSI bus signals except RSTO and
                    // returns the ESP to a disconnected state ... No interrupt is generated".
                    DisconnectReset();
                    break;

                case CommandCode.ReceiveCommandSequence:
                    if (_commandDma)
                    {
                        EnableDma(DmaDirection.In, false, false);
                    }

                    BeginCommandSequence(false, 0);
                    break;

                default:
                    // NOP, and code 07 on the 53C90A.
                    CommandDone();
                    break;
            }
        }

        /// <summary>
        /// Switches the DMA interface on for the running command.
        /// </summary>
        /// <param name="direction">
        /// Which way the bytes go.
        /// </param>
        /// <param name="oneAtATime">
        /// True when only one byte may be asked for at a time.
        /// </param>
        /// <param name="dataPhase">
        /// True in a data phase, where the 53C94 can wait for eight bytes.
        /// </param>
        private void EnableDma(DmaDirection direction, bool oneAtATime, bool dataPhase)
        {
            _dmaEnabled = true;
            _dmaDirection = direction;
            _dmaOneAtATime = oneAtATime;
            _dmaDataPhase = dataPhase;
            UpdateDmaRequest();
        }

        /// <summary>
        /// Ends the running command with an interrupt.
        /// </summary>
        /// <param name="bits">
        /// The bits of the interrupt register to set.
        /// </param>
        /// <param name="clearCommands">
        /// True when a waiting command is thrown away ("Clear Cmds" in the flow charts).
        /// </param>
        private void EndCommand(InterruptFlags bits, bool clearCommands)
        {
            _step = Ncr53C90Step.Idle;
            _delay = 0;

            // After a command that received by DMA the host may still fetch the bytes left in
            // the FIFO (53C94 data sheet page 27: DMA read, "DREQ is true when the transfer
            // counter is zero, or after any phase change"). A command that sent stops asking.
            if (_dmaDirection != DmaDirection.In)
            {
                DmaOff();
            }

            if (clearCommands)
            {
                _commands.Clear();
            }

            RaiseInterrupt(bits);
            UpdateDmaRequest();
            if (!clearCommands)
            {
                CommandDone();
            }
        }

        /// <summary>
        /// The reset SCSI bus command.
        /// </summary>
        /// <remarks>
        /// 53C90 data sheet page 44: "asserts the SCSI RSTO pin for 25 microseconds ... The chip
        /// is returned to a disconnected state. No interrupt is generated on completion of this
        /// command. Since the RSTI pin will be externally connected to the RSTO pin, an SCSI
        /// reset interrupt will be generated if it is not disabled". The length of the pulse is
        /// 130 conversion clocks (53C94 data sheet page 29).
        /// </remarks>
        private void StartResetBus()
        {
            SoftReset();
            _resetPulse = Ncr53C90Timing.ResetPulseUnits * _factor;
            Drive(Rst, Rst);
        }

        private void StartSelect(CommandCode code)
        {
            _reselect = code == CommandCode.Reselect;
            _selectAtn = code != CommandCode.SelectWithoutATN && !_reselect;
            _selectStop = code == CommandCode.SelectWithATNAndStop;
            _messageBytesLeft = code == CommandCode.SelectWithATN3 ? 3 : _selectAtn ? 1 : 0;
            _messageBytesSent = 0;
            _commandBytesSent = 0;
            _selectPadding = false;
            _sequenceStep = 0;
            if (_commandDma && Ncr53C90Timing.SelectAsksForDmaBytesAtOnce)
            {
                // The bytes of the message and the command block come by DMA (53C94 data sheet
                // pages 30 and 31). When they are asked for is in no document; see
                // Ncr53C90Timing.SelectAsksForDmaBytesAtOnce. The other place is BusySeen.
                EnableDma(DmaDirection.Out, false, false);
            }

            _step = Ncr53C90Step.BusFreeWait;
            _delay = 0;
            _busEvent = true;
        }

        private void StartTransfer(bool pad)
        {
            _transferPad = pad;
            _transferPhaseKnown = false;
            _transferComplete = false;
            _step = Ncr53C90Step.TransferWaitForReq;
            _busEvent = true;
        }

        private void StartTargetTransfer(int phase, bool send)
        {
            _stage = 0;
            _sequenceStep = 0;
            if (_commandDma)
            {
                EnableDma(send ? DmaDirection.Out : DmaDirection.In, false, phase == PhaseDataIn || phase == PhaseDataOut);
            }

            SetTargetPhase(phase, Ncr53C90Step.TargetNext);
        }
    }
}
