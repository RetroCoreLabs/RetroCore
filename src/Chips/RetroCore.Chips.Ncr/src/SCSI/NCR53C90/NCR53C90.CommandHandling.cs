//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr53c90.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* NCR 53C90 / 53C90A (ESP100/ESP100A) SCSI Controller
 *
 * Ported from MAME src/devices/machine/ncr53c90.cpp
 * https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr53c90.cpp
 *
 * license:BSD-3-Clause
 * copyright-holders:Olivier Galibert
 */

#define DEBUG_DETAIL

using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    public partial class NCR53C90 : SCSIDevice
    {
        /// <summary>
        /// Start executing the command at command[0].
        /// Maps to MAME start_command().
        /// </summary>
        private void StartCommand()
        {
            byte c = (byte)(_regs.command[0] & 0x7F);

            if (!CheckValidCommand(c))
            {
                Log($"Invalid command 0x{_regs.command[0]:X2}");
                _regs.istatus |= (byte)InterruptFlags.IllegalCommand;
                CheckIrq();
                return;
            }

            // For DMA commands, reload transfer counter
            _regs.dma_command = (_regs.command[0] & 0x80) != 0;
            if (_regs.dma_command)
            {
                LoadTransferCounter();
            }
            else
            {
                _regs.tcounter = 0;
            }

            switch ((CommandCode)c)
            {
                case CommandCode.NOP:
                    LogMasked(LogMask.LOG_COMMAND, "NOP");
                    CommandPopAndChain();
                    break;

                case CommandCode.FlushFIFO:
                    LogMasked(LogMask.LOG_COMMAND, "Flush FIFO");
                    _regs.fifo_pos = 0;
                    CommandPopAndChain();
                    break;

                case CommandCode.ResetChip:
                    LogMasked(LogMask.LOG_COMMAND, "Reset chip");
                    DeviceReset();
                    break;

                case CommandCode.ResetSCSIBus:
                    LogMasked(LogMask.LOG_COMMAND, "Reset SCSI bus");
                    _regs.state = (int)MainState.BUSRESET_WAIT_INT;
                    scsi_bus!.ControlWrite(scsi_refid, SCSIControl.S_RST, SCSIControl.S_RST);
                    Delay(130);
                    break;

                case CommandCode.Reselect:
                    LogMasked(LogMask.LOG_COMMAND, "Reselect sequence");
                    _regs.state = (int)MainState.DISC_REC_ARBITRATION;
                    Arbitrate();
                    break;

                case CommandCode.SelectWithoutATN:
                case CommandCode.SelectWithATN:
                case CommandCode.SelectWithATNAndStop:
                    {
                        string desc = c == (byte)CommandCode.SelectWithoutATN ? "Select without ATN" :
                            c == (byte)CommandCode.SelectWithATN ? "Select with ATN" :
                            "Select with ATN and stop";
                        LogMasked(LogMask.LOG_COMMAND, $"{desc} sequence");
                        _regs.seq = 0;
                        _regs.state = (int)MainState.DISC_SEL_ARBITRATION_INIT;
                        DmaSet(_regs.dma_command ? DmaDirection.Out : DmaDirection.None);
                        Arbitrate();
                        break;
                    }

                case CommandCode.EnableSelectionReselection:
                    LogMasked(LogMask.LOG_COMMAND, "Enable selection/reselection");
                    CommandPopAndChain();
                    break;

                case CommandCode.DisableSelectionReselection:
                    LogMasked(LogMask.LOG_COMMAND, "Disable selection/reselection");
                    FunctionComplete();
                    CommandPopAndChain();
                    break;

                case CommandCode.TransferInfo:
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Transfer information");
                        _regs.state = (int)MainState.INIT_XFR;
                        _regs.xfr_phase = (int)(scsi_bus!.ControlRead() & (uint)SCSIControl.S_PHASE_MASK);
                        DmaSet(_regs.dma_command
                            ? ((_regs.xfr_phase & (int)SCSIControl.S_INP) != 0 ? DmaDirection.In : DmaDirection.Out)
                            : DmaDirection.None);
                        CheckDrq();
                        Step(false);
                        break;
                    }

                case CommandCode.InitiatorCommandComplete:
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Initiator command complete sequence");
                        _regs.state = (int)MainState.INIT_CPT_RECV_BYTE_ACK;
                        DmaSet(_regs.dma_command ? DmaDirection.In : DmaDirection.None);
                        RecvByte();
                        break;
                    }

                case CommandCode.MessageAccepted:
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Message accepted");
                        _regs.state = (int)MainState.INIT_MSG_WAIT_REQ;
                        // InterPro boot code expects non-zero sequence step after message accept
                        _regs.seq = 2;
                        scsi_bus!.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                        Step(false);
                        break;
                    }

                case CommandCode.TransferPad:
                    {
                        LogMasked(LogMask.LOG_COMMAND, "Transfer pad");
                        _regs.xfr_phase = (int)(scsi_bus!.ControlRead() & (uint)SCSIControl.S_PHASE_MASK);
                        if ((_regs.xfr_phase & (int)SCSIControl.S_INP) != 0)
                            _regs.state = (int)MainState.INIT_XFR_RECV_PAD_WAIT_REQ;
                        else
                            _regs.state = (int)MainState.INIT_XFR_SEND_PAD_WAIT_REQ;
                        scsi_bus!.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                        Step(false);
                        break;
                    }

                case CommandCode.SetATN:
                    LogMasked(LogMask.LOG_COMMAND, "Set ATN");
                    scsi_bus!.ControlWrite(scsi_refid, SCSIControl.S_ATN, SCSIControl.S_ATN);
                    CommandPopAndChain();
                    break;

                case CommandCode.ResetATN:
                    LogMasked(LogMask.LOG_COMMAND, "Reset ATN");
                    scsi_bus!.ControlWrite(scsi_refid, 0, SCSIControl.S_ATN);
                    CommandPopAndChain();
                    break;

                default:
                    Log($"start_command: unimplemented command 0x{c:X2}");
                    break;
            }
        }

        /// <summary>
        /// Begin arbitration — assert own ID on bus with BSY
        /// </summary>
        private void Arbitrate()
        {
            _regs.SetSubState(SubState.ARB_COMPLETE);
            scsi_bus!.DataWrite(scsi_refid, (byte)(1 << scsi_id));
            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);
            Delay(11);
        }

        /// <summary>
        /// Send a byte from FIFO to SCSI bus (initiates send sub-sequence)
        /// </summary>
        private void SendByte()
        {
            _regs.SetSubState(SubState.SEND_WAIT_SETTLE);

            if (_regs.GetMainState() != MainState.INIT_XFR_SEND_PAD)
            {
                if (_regs.fifo_pos == 0)
                {
                    Log("ERROR: send_byte with empty FIFO");
                    return;
                }
                scsi_bus!.DataWrite(scsi_refid, _regs.FifoPop());
            }
            else
            {
                scsi_bus!.DataWrite(scsi_refid, 0);
            }

            scsi_bus!.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
            scsi_bus.ControlWait(scsi_refid, SCSIControl.S_REQ, SCSIControl.S_REQ);
            DelayCycles(_regs.sync_period);

            // Taking a byte out of the FIFO makes room in it. For a memory to device transfer the
            // DMA request is held while the FIFO has room and the transfer counter is not zero,
            // so it must be re-evaluated here; otherwise the DMA engine stops after the first
            // FIFO-full of bytes (16) and the rest of the data phase never leaves memory.
            CheckDrq();
        }

        /// <summary>
        /// Begin receiving a byte from SCSI bus (initiates receive sub-sequence)
        /// </summary>
        private void RecvByte()
        {
            scsi_bus!.ControlWait(scsi_refid, SCSIControl.S_REQ, SCSIControl.S_REQ);
            _regs.SetSubState(SubState.RECV_WAIT_REQ_1);
            Step(false);
        }

        #region Completion Methods

        /// <summary>
        /// Function and bus service complete (I_FUNCTION | I_BUS)
        /// </summary>
        private void FunctionBusComplete()
        {
            Log("function_bus_complete");
            _regs.state = (int)MainState.IDLE;
            _regs.istatus |= (byte)(InterruptFlags.FunctionComplete | InterruptFlags.BusService);
            DmaSet(DmaDirection.None);
            CheckDrq();
            CheckIrq();
        }

        /// <summary>
        /// Function complete (I_FUNCTION)
        /// </summary>
        private void FunctionComplete()
        {
            Log("function_complete");
            _regs.state = (int)MainState.IDLE;
            _regs.istatus |= (byte)InterruptFlags.FunctionComplete;
            DmaSet(DmaDirection.None);
            CheckDrq();
            CheckIrq();
        }

        /// <summary>
        /// Bus service complete (I_BUS)
        /// </summary>
        private void BusComplete()
        {
            Log("bus_complete");
            _regs.state = (int)MainState.IDLE;
            _regs.istatus |= (byte)InterruptFlags.BusService;
            DmaSet(DmaDirection.None);
            CheckDrq();
            CheckIrq();
        }

        #endregion Completion Methods
    }
}
