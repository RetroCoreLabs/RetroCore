//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5385.cpp
//   license:BSD-3-Clause, copyright-holders:Ryan Holtz
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* This is a port of the C++ class ncr5385.cpp from MAME
 * https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5385.cpp
 * 
 * license:BSD-3-Clause
 * copyright-holders:Ryan Holtz
 */

#define DEBUG_DETAIL //Enable debug logging
using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR5386
{
    public partial class NCR5386SCSI : SCSIDevice
    {

        /// <summary>
        /// Execute a command loaded into the command register
        /// </summary>
        /// <param name="commandLoaded"></param>
        void ExecuteLoadedCommand(bool commandLoaded)
        {
            if (!commandLoaded) return;


#if DEBUG_DETAIL
            LogMasked(LogMask.LOG_COMMAND, $"Executing command: {regs.command_code}");
#endif

            switch (regs.command_code)
            {
                #region Immediate commands (does NOT give interrupt)

                case CommandCode.ChipReset:
                    LogMasked(LogMask.LOG_COMMAND, "Reset");
                    CommandChipReset();
                    return;

                case CommandCode.Disconnect:
                    if ((regs.ChipState == ChipState.Initiator) || (regs.ChipState == ChipState.Target))
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Disconnect");
                        regs.ChipState = ChipState.Disconnected;
                    }
                    else
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");

                    return;

                case CommandCode.Pause:
                    if ((regs.ChipState == ChipState.Disconnected) || (regs.ChipState == ChipState.Target))
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Pause");

                        // The AUX register "Aux_Paused" will be set to true when the interrupting command has been
                        regs.PauseRequested = true;
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.Paused;
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    return;

                case CommandCode.SetATN:

                    if (regs.ChipState == ChipState.Initiator)
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Set ATN");
                        SCSIControl p = SCSIControl.S_ATN;
                        scsi_bus?.ControlWrite(scsi_refid, p, p);
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    return;

                case CommandCode.MessageAccepted:

                    if (regs.ChipState == ChipState.Initiator)
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Message accepted");
                        SCSIControl p = SCSIControl.S_ACK;
                        scsi_bus?.ControlWrite(scsi_refid, 0, p);

                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    return;

                case CommandCode.ChipDisable:
                    LogMasked(LogMask.LOG_COMMAND, "Chip Disabled");
                    regs.ChipState = ChipState.ChipDisabled;
                    return;

                case CommandCode.Reserved6:
                    HandleError(ErrorCode.ReservedCommand, regs.command_code.ToString());
                    return;
                case CommandCode.Reserved7:
                    HandleError(ErrorCode.ReservedCommand, regs.command_code.ToString());
                    return;

                #endregion Immediate commands (does NOT give interrupt)

                #region Interrupting commands
                case CommandCode.SelectWithATN:
                    if (regs.ChipState == ChipState.Disconnected)
                    {
                        LogMasked(LogMask.LOG_COMMAND, $"Select w ATN device={regs.destinationID}");
                        regs.CurrentState = State.ARBITRATE_BUS_FREE;
                        regs.AdjustTimer(0);
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }


                    break;
                case CommandCode.SelectWithoutATN:

                    if (regs.ChipState == ChipState.Disconnected)
                    {
                        LogMasked(LogMask.LOG_COMMAND, $"Select w/o ATN device={regs.destinationID}");
                        regs.CurrentState = State.ARBITRATE_BUS_FREE;
                        regs.AdjustTimer(0);
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    break;
                case CommandCode.Reselect:

                    if (regs.ChipState == ChipState.Disconnected)
                    {
                        //TODO: Try to re-select ?
                        LogMasked(LogMask.LOG_COMMAND, "Reselect");

                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    break;
                case CommandCode.Diagnostic:

                    if (regs.ChipState == ChipState.Disconnected)
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Diagnostic");

                        //regs.Aux_DataRegisterFull = false;
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;
                        regs.CurrentState = State.DIAGNOSTIC;

                        // Expect a DATA Write to finish the Diagnostic state.						
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    break;
                case CommandCode.ReceiveCommand:

                    if (regs.ChipState == ChipState.Target)
                    {
                        // TODO: Implement target code ?
                        LogMasked(LogMask.LOG_COMMAND, "Receive Command");

                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    break;
                case CommandCode.ReceiveData:
                    if (regs.ChipState == ChipState.Target)
                    {

                        LogMasked(LogMask.LOG_COMMAND, "Receive Data");
                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    if (regs.PauseRequested) // cancel the DMA loop? also if ChipState == Disconnected (by reset?)
                    {
                        //regs.Aux_Paused = true;
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.Paused;
                    }
                    break;
                case CommandCode.ReceiveMessageOut:
                    if (regs.ChipState == ChipState.Target)
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Receive MessageOut");

                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
                    break;
                case CommandCode.ReceiveInfoOut:
                    if (regs.ChipState == ChipState.Target)
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Receive InfoOut");

                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    break;
                case CommandCode.SendStatus:
                    if (regs.ChipState == ChipState.Target)
                    {

                        LogMasked(LogMask.LOG_COMMAND, "Send Status");

                        // Clear Data Register Full bit						
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;

                        // Set IO,CD and MSG
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.IO;
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.CD;
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.MSG;

                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();

                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    break;
                case CommandCode.SendData:
                    if (regs.ChipState == ChipState.Target)
                    {

                        LogMasked(LogMask.LOG_COMMAND, "Send Data");

                        // Clear Data Register Full bit
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;


                        // Set IO=1,CD=0 and MSG=0

                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.IO;
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.CD;
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.MSG;

                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();

                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }
;
                    break;
                case CommandCode.SendMessageOut:
                    if (regs.ChipState == ChipState.Target)
                    {

                        LogMasked(LogMask.LOG_COMMAND, "Send MessageOut");

                        // Clear Data Register Full bit						
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;

                        // Set IO=1,CD=1 and MSG=1
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.IO;
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.CD;
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.MSG;

                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();

                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    break;
                case CommandCode.SendInfoIn:
                    if (regs.ChipState == ChipState.Target)
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Send InfoIn");

                        // Clear Data Register Full bit
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;

                        // Set IO=1,CD=0 and MSG=1
                        regs.aux_status_reg |= (AuxilaryStatusRegisterFlags.IO | AuxilaryStatusRegisterFlags.MSG);
                        regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.CD;

                        // TODO: Implement target code ?
                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    break;
                case CommandCode.TransferInfo:
                    if (regs.ChipState == ChipState.Initiator)
                    {
                        string transferMode = (regs.command_reg_flags.HasFlag(CommandRegisterFlags.DMAMode)) ? "dma" : "pio";

                        if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer))
                            LogMasked(LogMask.LOG_COMMAND, $"transfer info ({transferMode}, single byte)");
                        else
                            LogMasked(LogMask.LOG_COMMAND, $"transfer info ({transferMode}, count={regs.TransferCounter})");

                        regs.sbx = regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer);

                        regs.CurrentState = State.XFI_START;
                        regs.AdjustTimer(0);
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    break;
                case CommandCode.TransferPad:
                    if (regs.ChipState == ChipState.Initiator)
                    {
                        string transferMode = (regs.command_reg_flags.HasFlag(CommandRegisterFlags.DMAMode)) ? "dma" : "pio";

                        if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer))
                            LogMasked(LogMask.LOG_COMMAND, $"transfer pad ({transferMode}, single byte)");
                        else
                            LogMasked(LogMask.LOG_COMMAND, $"transfer pad ({transferMode}, count={regs.TransferCounter}");

                        regs.sbx = regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer);

                        regs.CurrentState = State.XFI_START;
                        regs.AdjustTimer(0);
                    }
                    else
                    {
                        HandleError(ErrorCode.CommandReceivedNotValidState, $"State={regs.ChipState}");
                    }

                    break;
                case CommandCode.Reserved16:
                case CommandCode.Reserved17:
                case CommandCode.Reserved18:
                case CommandCode.Reserved19:
                case CommandCode.Reserved1A:
                case CommandCode.Reserved1B:
                case CommandCode.Reserved1C:
                case CommandCode.Reserved1D:
                case CommandCode.Reserved1E:
                case CommandCode.Reserved1F:
                    HandleError(ErrorCode.ReservedCommand, regs.command_code.ToString());
                    return;
                default:
                    break;
                    #endregion Interrupting commands
            }

        }

        private void HandleError(ErrorCode commandReceivedNotValidState, string description)
        {
            regs.int_reg |= InterruptRegisterFlags.InvalidCommand;
            UpdateInt();

            Log($"Error: {description}");
        }


        /// <summary>
        /// Chip reset command
        /// </summary>
        void CommandChipReset()
        {
            regs.command_reg_flags = 0;
            regs.command_code = 0;
            regs.ControlRegisterWritten = false;

            regs.ctrl_reg = 0;
            regs.destinationID = 0;
            regs.aux_status_reg = AuxilaryStatusRegisterFlags.TransferCounterZero;
            regs.int_reg = 0;
            //regs.sourceID = 0;
            //regs.diag_status_reg &= ~(DiagnosticStatusFlags.SelfDiagnosticComplete | DiagnosticStatusFlags.SELF_DIAGNOSTIC_STATUS_MASK);
            regs.diag_status_reg = DiagnosticStatusFlags.SelfDiagnosticComplete;
            regs.TransferCounter = 0;

            regs.CurrentState = State.IDLE;
            regs.ChipState = ChipState.Disconnected;
            regs.sbx = false;

            // No byte is held out or asked for any more. A request left standing would be served
            // before the next command's own first request, and spoil that command.
            set_dreq(false);
        }
    }
}
