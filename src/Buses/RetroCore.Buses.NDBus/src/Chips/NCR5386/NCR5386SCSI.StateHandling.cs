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
#define DEBUG_DETAIL // Enable debug log
#define DEBUG_DETAIL_STATE // Log State changes


using System.Runtime.Intrinsics.X86;
using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR5386
{
    public partial class NCR5386SCSI : SCSIDevice
    {


        /// <summary>
        /// Step to next state ?
        /// </summary>
        /// <returns>Returns number of clock ticks until next time it should be called</returns>
        int StepState()
        {
            if (scsi_bus is null) return -1;
            int delay = 0;

            byte oid = (byte)(1 << (byte)(regs.sourceID & SourceIDFlags.SOURCE_ID_MASK));
            byte tid = (byte)(1 << regs.destinationID);

            SCSIControl ctrl = (SCSIControl)scsi_bus.ControlRead();


            // Execute loaded command ?
            if (regs.CommandCodeLoaded)
            {
                ExecuteLoadedCommand(regs.CommandCodeLoaded);
                regs.CommandCodeLoaded = false; // Command executed

                if (regs.int_reg != 0)
                {
                    GenerateInterrupt(1);
                }
                return 2; // 
            }

            LogMasked(LogMask.LOG_CONTROL, $"Stepping current-state: {regs.CurrentState}");

            switch (regs.CurrentState)
            {
                case State.IDLE:
                    break;

                case State.DIAGNOSTIC:
                    // Wait for Data to be written
                    break;

                #region Arbitraton Phase
                case State.ARBITRATE_BUS_FREE:
                    LogMasked(LogMask.LOG_CONTROL, "arbitration: waiting for bus free");
                    if (!(ctrl.HasFlag(SCSIControl.S_SEL | SCSIControl.S_BSY | SCSIControl.S_RST)))
                    {
                        regs.CurrentState = State.ARBITRATE_STARTED;
                        delay = SCSI_BUS_FREE;
                    }
                    break;
                case State.ARBITRATE_STARTED:

                    LogMasked(LogMask.LOG_CONTROL, "arbitration: started");

                    regs.CurrentState = State.ARBITRATE_EVALUATE;
                    delay = SCSI_ARB_DELAY;

                    // assert own ID and BSY
                    scsi_bus.DataWrite(scsi_refid, oid);
                    scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);

                    break;
                case State.ARBITRATE_EVALUATE:
                    // check if SEL asserted, or if there's a higher ID on the bus
                    byte bus_id = scsi_bus.DataRead();
                    byte id_mask = (byte)~((oid - 1) | oid);
                    if ((ctrl.HasFlag(SCSIControl.S_SEL) || (bus_id & id_mask) != 0))
                    {
                        LogMasked(LogMask.LOG_CONTROL, "arbitration: lost");

                        regs.CurrentState = State.ARBITRATE_BUS_FREE;

                        // clear data and BSY
                        scsi_bus.DataWrite(scsi_refid, 0);
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_BSY);
                    }
                    else
                    {
                        LogMasked(LogMask.LOG_CONTROL, "arbitration: won");
                        regs.CurrentState = State.SELECTION_START;
                        delay = SCSI_BUS_CLEAR + SCSI_BUS_SETTLE;
                    }

                    //RH 2003 - seems there should be no interrupt for arbitrate won or lost
                    //regs.int_reg |= InterruptRegisterFlags.FunctionComplete;
                    //UpdateInt();

                    break;
                #endregion Arbitraton Phase

                #region Selection Phase
                case State.SELECTION_START:
                    LogMasked(LogMask.LOG_CONTROL, "selection: SEL asserted");
                    regs.CurrentState = State.SELECTION_DELAY;
                    delay = SCSI_BUS_SKEW * 2;

                    // assert own and target ID and SEL
                    scsi_bus.DataWrite(scsi_refid, (byte)(oid | tid));
                    scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_SEL, SCSIControl.S_SEL);
                    break;

                case State.SELECTION_DELAY:
                    LogMasked(LogMask.LOG_CONTROL, "selection: BSY cleared");
                    regs.CurrentState = State.SELECTION_WAIT_BSY;
                    //delay = SCSI_SEL_TIMEOUT;
                    delay = 400;

                    // clear BSY, optionally assert ATN
                    //if (!BIT(m_cmd, 0))
                    if (((byte)regs.command_code & 0x01) == 0)
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ATN, SCSIControl.S_BSY | SCSIControl.S_ATN);
                    else
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_BSY);
                    break;

                case State.SELECTION_WAIT_BSY:
                    if (ctrl.HasFlag(SCSIControl.S_BSY))
                    {
                        LogMasked(LogMask.LOG_CONTROL, "selection: BSY asserted by target");
                        regs.CurrentState = State.SELECTION_COMPLETE;
                        delay = SCSI_BUS_SKEW * 2;
                    }
                    else
                    {
                        LogMasked(LogMask.LOG_CONTROL, "selection: timed out");

                        regs.CurrentState = State.IDLE;

                        // Clear ATN and SEL on the initiator
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ATN | SCSIControl.S_SEL);

                        regs.int_reg |= InterruptRegisterFlags.Disconnected;
                        UpdateInt();
                    }
                    break;

                case State.SELECTION_COMPLETE:
                    LogMasked(LogMask.LOG_CONTROL, "selection: complete");

                    regs.ChipState = ChipState.Initiator;
                    regs.CurrentState = State.SELECTION_WAIT_REQ;
                    delay = -1;


                    // clear data bus
                    scsi_bus.DataWrite(scsi_refid, 0);

                    // Clear SEL on the initiator
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_SEL);

                    regs.int_reg |= InterruptRegisterFlags.FunctionComplete;
                    UpdateInt();
                    break;

                #endregion Selection Phase
                #region Message Out Phase
                case State.SELECTION_WAIT_REQ:

                    //Since we followed the SCSI spec, and raised ATN while SEL was true but before BSY was false during selection,
                    //the information transfer phase should be a MESSAGE OUT phase so that we can send the IDENTIFY message.
                    //Wait for start of REQ/ACK handshake
                    // Ref: https://github.com/halferty/arduino-NCR5380/blob/master/ncr5380.cpp

                    // don't generate bus service interrupt until the function complete is cleared


                    // Wait for REQ
                    // if ((ctrl & S_REQ) && !m_int_state)
                    if ((ctrl.HasFlag(SCSIControl.S_REQ)) && (!m_int_state))
                    //if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        Log("selection: REQ asserted by target");
                        regs.int_reg |= InterruptRegisterFlags.BusService;
                        regs.CurrentState = State.IDLE;

                        //regs.CurrentState = State.MESSAGE_OUT_START;
                        UpdateInt();
                    }
                    else
                        delay = -1;
                    break;
                case State.MESSAGE_OUT_START:
                    Log("Started to send message to device");
                    delay = -1;
                    break;

                #endregion Message Out Phase

                #region Transfer Info
                case State.XFI_START:
                    regs.phase = ctrl & SCSIControl.S_PHASE_MASK;
                    regs.CurrentState = (ctrl.HasFlag(SCSIControl.S_INP)) ? State.XFI_IN_REQ : State.XFI_OUT_REQ;
                    break;

                case State.XFI_IN_REQ:
                    // TODO: disconnect
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        if (remaining() && (ctrl & SCSIControl.S_PHASE_MASK) == regs.phase)
                        {
                            regs.CurrentState = State.XFI_IN_DRQ;

                            // transfer pad in doesn't transfer any data
                            if (((byte)regs.command_code & 0x01) == 0)
                            {
                                regs.aux_status_reg |= AuxilaryStatusRegisterFlags.DataRegisterFull;
                                //m_aux_status |= AUX_STATUS_DATA_FULL;
                                regs.m_dat = scsi_bus.DataRead();

                                if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.DMAMode))
                                    set_dreq(true);

                                delay = -1;
                            }
                        }
                        else
                        {
                            LogMasked(LogMask.LOG_CONTROL, $"xfi_in: {(remaining() ? "phase change" : "transfer complete")}");

                            regs.int_reg |= InterruptRegisterFlags.BusService;
                            regs.CurrentState = State.IDLE;
                            UpdateInt();
                        }
                    }
                    else
                        delay = -1;
                    break;
                case State.XFI_IN_DRQ:
                    regs.CurrentState = State.XFI_IN_ACK;

                    LogMasked(LogMask.LOG_CONTROL, $"xfi_in: data 0x{regs.m_dat:X2}");

                    // assert ACK
                    scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
                    break;
                case State.XFI_IN_ACK:
                    if (!(ctrl.HasFlag(SCSIControl.S_REQ)))
                    {
                        regs.CurrentState = State.XFI_IN_REQ;

                        if (!(regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer)))
                        {
                            regs.TransferCounter--;

                            LogMasked(LogMask.LOG_CONTROL, $"xfi_in: {regs.TransferCounter} remaining");

                            if (regs.TransferCounter == 0)
                                regs.aux_status_reg |= AuxilaryStatusRegisterFlags.TransferCounterZero;
                        }
                        else
                            regs.sbx = false;

                        // clear ACK except after last byte of message input phase
                        if (!remaining() && (ctrl & SCSIControl.S_PHASE_MASK) == SCSIControl.S_PHASE_MSG_IN)
                        {
                            regs.int_reg |= InterruptRegisterFlags.FunctionComplete;
                            regs.CurrentState = State.IDLE;
                            UpdateInt();
                        }
                        else
                            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                    }
                    else
                        delay = -1;
                    break;

                case State.XFI_OUT_REQ:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        // TODO: disconnect
                        if (remaining() && (ctrl & SCSIControl.S_PHASE_MASK) == regs.phase)
                        {
                            regs.CurrentState = State.XFI_OUT_DRQ;

                            // FIXME: only one byte dma for transfer pad
                            if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.DMAMode))
                                set_dreq(true);

                            if (!(regs.aux_status_reg.HasFlag(AuxilaryStatusRegisterFlags.DataRegisterFull)))
                                delay = -1;
                        }
                        else
                        {
                            LogMasked(LogMask.LOG_CONTROL, $"xfi_out: {(remaining() ? "phase change" : "transfer complete")}");
                            regs.int_reg |= InterruptRegisterFlags.BusService;
                            regs.CurrentState = State.IDLE;
                            UpdateInt();
                        }
                    }
                    else
                        delay = -1;
                    break;
                case State.XFI_OUT_DRQ:
                    regs.CurrentState = State.XFI_OUT_ACK;
                    regs.aux_status_reg &= ~AuxilaryStatusRegisterFlags.DataRegisterFull;


                    LogMasked(LogMask.LOG_DATA, $"xfi_out: data 0x{regs.m_dat:X2}");

                    // assert data and ACK
                    scsi_bus.DataWrite(scsi_refid, regs.m_dat);
                    if (remaining(1) && (ctrl & SCSIControl.S_PHASE_MASK) == SCSIControl.S_PHASE_MSG_OUT)
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK | SCSIControl.S_ATN);
                    else
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
                    break;
                case State.XFI_OUT_ACK:
                    if (!(ctrl.HasFlag(SCSIControl.S_REQ)))
                    {
                        if (((byte)regs.command_code & 0x01) != 0)
                            regs.CurrentState = State.XFI_OUT_PAD;
                        else
                            regs.CurrentState = State.XFI_OUT_REQ;

                        if (!regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer))
                        {
                            regs.TransferCounter--;

                            LogMasked(LogMask.LOG_CONTROL, $"xfi_out: {regs.TransferCounter} remaining");

                            if (regs.TransferCounter == 0)
                                regs.aux_status_reg |= AuxilaryStatusRegisterFlags.TransferCounterZero;
                        }
                        else
                            regs.sbx = false;

                        // clear data and ACK
                        scsi_bus.DataWrite(scsi_refid, 0);
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                    }
                    else
                        delay = -1;
                    break;
                case State.XFI_OUT_PAD:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        // TODO: disconnect
                        if (remaining() && (ctrl & SCSIControl.S_PHASE_MASK) == regs.phase)
                            regs.CurrentState = State.XFI_OUT_DRQ;
                        else
                        {
                            LogMasked(LogMask.LOG_CONTROL, $"xfi_out: {(remaining() ? "phase change" : "transfer complete")}");

                            regs.int_reg |= InterruptRegisterFlags.BusService;
                            regs.CurrentState = State.IDLE;
                            UpdateInt();
                        }
                    }
                    break;

                #endregion

                default:
                    break;
            }


            return delay;
        }


        /*
 * 
 *
 */

        /// <summary>
        /// Returns a boolean indicating whether any data remains to be transferred:
        ///
        ///  *  - for single byte transfer commands, m_sbx indicates data remaining
        ///  *  - alternatively, return if there's a specific amount of data to transfer
        ///  *  - otherwise, check if there's any data to transfer
        /// </summary>
        /// <param name="count"></param>
        /// <returns></returns>
        bool remaining(long count = -1)
        {
            if (regs.command_reg_flags.HasFlag(CommandRegisterFlags.SingleByteTransfer))
                return regs.sbx;


            if (count != -1)
                return regs.TransferCounter == count;
            else
                return regs.TransferCounter != 0;
        }

        /// <summary>
        /// Set DREQ
        /// </summary>
        /// <param name="dreq">True when the chip asks for a data transfer.</param>
        private void set_dreq(bool dreq)
        {
            if (m_dreq_state != dreq)
            {
                LogMasked(LogMask.LOG_IRQ, $"set_dreq {dreq}");

                m_dreq_state = dreq;
                GenerateDataRequest(m_dreq_state);
            }
        }

        /// <summary>
        /// Update interrupt
        /// Generate chip interrupt 
        /// </summary>
        void UpdateInt()
        {
            if (scsi_bus is null) return;

            bool int_state = (regs.int_reg & InterruptRegisterFlags.MASK_VALID_INT) != 0;

            if (m_int_state != int_state)
            {
                LogMasked(LogMask.LOG_IRQ, $"update_int {int_state}");

                regs.aux_status_reg &= ~(AuxilaryStatusRegisterFlags.MSG | AuxilaryStatusRegisterFlags.CD | AuxilaryStatusRegisterFlags.IO);

                if (int_state)
                {
                    regs.command_reg_flags = 0;

                    // latch current phase
                    SCSIControl ctrl = (SCSIControl)scsi_bus.ControlRead();

                    if (ctrl.HasFlag(SCSIControl.S_MSG))
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.MSG;
                    if (ctrl.HasFlag(SCSIControl.S_CTL))
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.CD;
                    if (ctrl.HasFlag(SCSIControl.S_INP))
                        regs.aux_status_reg |= AuxilaryStatusRegisterFlags.IO;
                }

                m_int_state = int_state;
                if (m_int_state)
                    GenerateInterrupt(1);
                else
                    GenerateInterrupt(0); // Turn off  interrupt
            }
        }

    }
}
