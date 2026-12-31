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

#define DEBUG_DETAIL_STATE

using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    public partial class NCR53C90 : SCSIDevice
    {
        /// <summary>
        /// Main state machine step function.
        /// Called on timeout (timer expiry) or SCSI bus change.
        /// Maps to MAME step(bool timeout).
        /// </summary>
        private void Step(bool timeout)
        {
            if (scsi_bus is null) return;

            uint ctrl = (uint)scsi_bus.ControlRead();
            uint data = (uint)scsi_bus.DataRead();
            byte c = (byte)(_regs.command[0] & 0x7F);

#if DEBUG_DETAIL_STATE
            LogMasked(LogMask.LOG_CONTROL,
                $"state={_regs.state & Registers.STATE_MASK}.{(_regs.state & Registers.SUB_MASK) >> Registers.SUB_SHIFT} {(timeout ? "timeout" : "change")}");
#endif

            _regs.stepping++;

            // Initiator mode disconnect detection
            if (_regs.mode == ChipMode.Initiator && (ctrl & (uint)SCSIControl.S_BSY) == 0)
            {
                _regs.state = (int)MainState.IDLE;
                _regs.istatus |= (byte)InterruptFlags.Disconnect;
                ResetDisconnect();
                CheckIrq();
            }

            int activeState = _regs.GetActiveState();

            switch (activeState)
            {
                case (int)MainState.IDLE:
                    break;

                #region Bus Reset

                case (int)MainState.BUSRESET_WAIT_INT:
                    _regs.state = (int)MainState.IDLE;
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_RST);
                    ResetDisconnect();

                    if ((_regs.config & 0x40) == 0) // ResetInterruptDisable not set
                    {
                        Log("SCSI reset interrupt");
                        _regs.istatus |= (byte)InterruptFlags.SCSIReset;
                        CheckIrq();
                    }
                    break;

                #endregion Bus Reset

                #region Arbitration Sub-States

                case (int)SubState.ARB_COMPLETE << Registers.SUB_SHIFT:
                    {
                        if (!timeout)
                            break;

                        int win;
                        for (win = 7; win >= 0 && ((data & (1u << win)) == 0); win--) { }
                        if (win != scsi_id)
                        {
                            scsi_bus.DataWrite(scsi_refid, 0);
                            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);
                            Log("Arbitration: need to wait for bus free");
                            break;
                        }
                        _regs.SetSubState(SubState.ARB_ASSERT_SEL);
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_SEL, SCSIControl.S_SEL);
                        Delay(6);
                        break;
                    }

                case (int)SubState.ARB_ASSERT_SEL << Registers.SUB_SHIFT:
                    if (!timeout)
                        break;

                    scsi_bus.DataWrite(scsi_refid, (byte)((1 << scsi_id) | (1 << _regs.bus_id)));
                    _regs.SetSubState(SubState.ARB_SET_DEST);
                    DelayCycles(4);
                    break;

                case (int)SubState.ARB_SET_DEST << Registers.SUB_SHIFT:
                    if (!timeout)
                        break;

                    _regs.SetSubState(SubState.ARB_RELEASE_BUSY);
                    {
                        bool assertAtn = (c == (byte)CommandCode.SelectWithATN || c == (byte)CommandCode.SelectWithATNAndStop);
                        SCSIControl atnBit = assertAtn ? SCSIControl.S_ATN : 0;
                        scsi_bus.ControlWrite(scsi_refid, atnBit, SCSIControl.S_ATN | SCSIControl.S_BSY);
                    }
                    Delay(2);
                    break;

                case (int)SubState.ARB_RELEASE_BUSY << Registers.SUB_SHIFT:
                    if (!timeout)
                        break;

                    if ((ctrl & (uint)SCSIControl.S_BSY) != 0)
                    {
                        _regs.SetSubState(SubState.ARB_DESKEW_WAIT);
                        if (c == (byte)CommandCode.Reselect)
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);
                        DelayCycles(2);
                    }
                    else
                    {
                        _regs.SetSubState(SubState.ARB_TIMEOUT_BUSY);
                        // The selection timeout: 8192 x STIMREG input clocks, times CCF in Delay
                        // (NCR53C90 data sheet, Select/Reselect Timeout register).
                        Delay(8192 * _regs.select_timeout);
                    }
                    break;

                case (int)SubState.ARB_DESKEW_WAIT << Registers.SUB_SHIFT:
                    if (!timeout)
                        break;

                    scsi_bus.DataWrite(scsi_refid, 0);
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_SEL);

                    if (c == (byte)CommandCode.Reselect)
                    {
                        Log("Mode switch to Target");
                        _regs.mode = ChipMode.Target;
                    }
                    else
                    {
                        Log("Mode switch to Initiator");
                        _regs.mode = ChipMode.Initiator;
                    }
                    _regs.ClearSubState();
                    Step(true);
                    break;

                case (int)SubState.ARB_TIMEOUT_BUSY << Registers.SUB_SHIFT:
                    if (timeout)
                    {
                        scsi_bus.DataWrite(scsi_refid, 0);
                        Log("Select timeout");
                        _regs.SetSubState(SubState.ARB_TIMEOUT_ABORT);
                        Delay(1000);
                    }
                    else if ((ctrl & (uint)SCSIControl.S_BSY) != 0)
                    {
                        _regs.SetSubState(SubState.ARB_DESKEW_WAIT);
                        if (c == (byte)CommandCode.Reselect)
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);
                        DelayCycles(2);
                    }
                    break;

                case (int)SubState.ARB_TIMEOUT_ABORT << Registers.SUB_SHIFT:
                    if (!timeout)
                        break;

                    if ((ctrl & (uint)SCSIControl.S_BSY) != 0)
                    {
                        _regs.SetSubState(SubState.ARB_DESKEW_WAIT);
                        if (c == (byte)CommandCode.Reselect)
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);
                        DelayCycles(2);
                    }
                    else
                    {
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);
                        _regs.state = (int)MainState.IDLE;
                        _regs.istatus |= (byte)InterruptFlags.Disconnect;
                        ResetDisconnect();
                        CheckIrq();
                    }
                    break;

                #endregion Arbitration Sub-States

                #region Send/Receive Byte Sub-States

                case (int)SubState.SEND_WAIT_SETTLE << Registers.SUB_SHIFT:
                    if (!timeout)
                        break;
                    _regs.SetSubState(SubState.SEND_WAIT_REQ_0);
                    Step(false);
                    break;

                case (int)SubState.SEND_WAIT_REQ_0 << Registers.SUB_SHIFT:
                    if ((ctrl & (uint)SCSIControl.S_REQ) != 0)
                        break;
                    _regs.ClearSubState();
                    scsi_bus.DataWrite(scsi_refid, 0);
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                    Step(false);
                    break;

                case (int)SubState.RECV_WAIT_REQ_1 << Registers.SUB_SHIFT:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;
                    _regs.SetSubState(SubState.RECV_WAIT_SETTLE);
                    DelayCycles(_regs.sync_period);
                    break;

                case (int)SubState.RECV_WAIT_SETTLE << Registers.SUB_SHIFT:
                    {
                        if (!timeout)
                            break;

                        MainState mainState = _regs.GetMainState();
                        if (mainState != MainState.INIT_XFR_RECV_PAD)
                        {
                            _regs.FifoPush((byte)scsi_bus.DataRead());
                            // In async mode data in phase in initiator mode, tcount is decremented on ACKO
                            if (_regs.mode == ChipMode.Initiator && _regs.sync_offset == 0 &&
                                ((ctrl & (uint)SCSIControl.S_PHASE_MASK) == (uint)SCSIControl.S_PHASE_DATA_IN))
                            {
                                DecrementTransferCounter();
                                CheckDrq();
                            }
                        }
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
                        _regs.SetSubState(SubState.RECV_WAIT_REQ_0);
                        Step(false);
                        break;
                    }

                case (int)SubState.RECV_WAIT_REQ_0 << Registers.SUB_SHIFT:
                    if ((ctrl & (uint)SCSIControl.S_REQ) != 0)
                        break;
                    _regs.ClearSubState();
                    Step(false);
                    break;

                #endregion Send/Receive Byte Sub-States

                #region Disconnected Selection States

                case (int)MainState.DISC_SEL_ARBITRATION_INIT:
                    if (!timeout)
                        break;
                    _regs.state = (int)MainState.DISC_SEL_ARBITRATION;
                    Step(false);
                    break;

                case (int)MainState.DISC_SEL_ARBITRATION:
                    // Wait until a command byte is in the FIFO
                    if (_regs.fifo_pos == 0)
                    {
                        _regs.seq = 1;
                        CheckDrq();
                        break;
                    }

                    if (c == (byte)CommandCode.SelectWithoutATN)
                        _regs.state = (int)MainState.DISC_SEL_WAIT_REQ;
                    else
                        _regs.state = (int)MainState.DISC_SEL_ATN_WAIT_REQ;

                    scsi_bus.ControlWait(scsi_refid, SCSIControl.S_REQ, SCSIControl.S_REQ);
                    Step(false);
                    break;

                case (int)MainState.DISC_SEL_ATN_WAIT_REQ:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;
                    if ((ctrl & (uint)SCSIControl.S_PHASE_MASK) != (uint)SCSIControl.S_PHASE_MSG_OUT)
                    {
                        FunctionComplete();
                        break;
                    }
                    if (c == (byte)CommandCode.SelectWithATN)
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ATN);
                    _regs.state = (int)MainState.DISC_SEL_ATN_SEND_BYTE;
                    SendByte();
                    break;

                case (int)MainState.DISC_SEL_ATN_SEND_BYTE:
                    if (c == (byte)CommandCode.SelectWithATNAndStop)
                    {
                        _regs.seq = 2;
                        FunctionBusComplete();
                    }
                    else
                    {
                        _regs.state = (int)MainState.DISC_SEL_WAIT_REQ;
                        Step(false);
                    }
                    break;

                case (int)MainState.DISC_SEL_WAIT_REQ:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;
                    if ((ctrl & (uint)SCSIControl.S_PHASE_MASK) != (uint)SCSIControl.S_PHASE_COMMAND)
                    {
                        if ((!_regs.dma_command || (_regs.status & (byte)StatusFlags.TransferCountZero) != 0) && _regs.fifo_pos == 0)
                            _regs.seq = 4;
                        else
                            _regs.seq = 2;
                        scsi_bus.ControlWait(scsi_refid, 0, SCSIControl.S_REQ);
                        FunctionBusComplete();
                        break;
                    }
                    if (_regs.fifo_pos == 0)
                        break;
                    if (_regs.seq < 3)
                        _regs.seq = 3;
                    _regs.state = (int)MainState.DISC_SEL_SEND_BYTE;
                    SendByte();
                    break;

                case (int)MainState.DISC_SEL_SEND_BYTE:
                    if ((!_regs.dma_command || (_regs.status & (byte)StatusFlags.TransferCountZero) != 0) && _regs.fifo_pos == 0)
                        _regs.seq = 4;
                    _regs.state = (int)MainState.DISC_SEL_WAIT_REQ;
                    Step(false);
                    break;

                #endregion Disconnected Selection States

                #region Initiator Command Complete States

                case (int)MainState.INIT_CPT_RECV_BYTE_ACK:
                    _regs.state = (int)MainState.INIT_CPT_RECV_WAIT_REQ;
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                    Step(false);
                    break;

                case (int)MainState.INIT_CPT_RECV_WAIT_REQ:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;
                    if ((ctrl & (uint)SCSIControl.S_PHASE_MASK) != (uint)SCSIControl.S_PHASE_MSG_IN)
                    {
                        _regs.command_pos = 0;
                        BusComplete();
                    }
                    else
                    {
                        _regs.state = (int)MainState.INIT_CPT_RECV_BYTE_NACK;
                        RecvByte();
                    }
                    break;

                case (int)MainState.INIT_CPT_RECV_BYTE_NACK:
                    FunctionComplete();
                    break;

                #endregion Initiator Command Complete States

                #region Initiator Message Wait

                case (int)MainState.INIT_MSG_WAIT_REQ:
                    if ((ctrl & ((uint)SCSIControl.S_REQ | (uint)SCSIControl.S_BSY)) == (uint)SCSIControl.S_BSY)
                        break;
                    BusComplete();
                    break;

                #endregion Initiator Message Wait

                #region Transfer Info States

                case (int)MainState.INIT_XFR:
                    StepTransferInfo(ctrl, c);
                    break;

                case (int)MainState.INIT_XFR_WAIT_REQ:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;

                    // Check for command complete
                    if ((_regs.dma_command && (_regs.status & (byte)StatusFlags.TransferCountZero) != 0 &&
                         (_regs.dma_dir == DmaDirection.In || _regs.fifo_pos == 0))
                        || (!_regs.dma_command && (_regs.xfr_phase & (int)SCSIControl.S_INP) == 0 && _regs.fifo_pos == 0)
                        || (!_regs.dma_command && (_regs.xfr_phase & (int)SCSIControl.S_INP) == (int)SCSIControl.S_INP && _regs.fifo_pos == 1))
                    {
                        _regs.state = (int)MainState.INIT_XFR_BUS_COMPLETE;
                    }
                    else if ((ctrl & (uint)SCSIControl.S_PHASE_MASK) != (uint)_regs.xfr_phase)
                    {
                        _regs.command_pos = 0;
                        _regs.state = (int)MainState.INIT_XFR_BUS_COMPLETE;
                    }
                    else
                    {
                        _regs.state = (int)MainState.INIT_XFR;
                    }
                    Step(false);
                    break;

                case (int)MainState.INIT_XFR_SEND_BYTE:
                    _regs.state = (int)MainState.INIT_XFR_WAIT_REQ;
                    Step(false);
                    break;

                case (int)MainState.INIT_XFR_RECV_BYTE_ACK:
                    _regs.state = (int)MainState.INIT_XFR_WAIT_REQ;
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                    Step(false);
                    break;

                case (int)MainState.INIT_XFR_RECV_BYTE_NACK:
                    _regs.state = (int)MainState.INIT_XFR_FUNCTION_COMPLETE;
                    Step(false);
                    break;

                case (int)MainState.INIT_XFR_FUNCTION_COMPLETE:
                    // Wait for DMA transfer to complete and FIFO to drain
                    if (_regs.dma_command && ((_regs.status & (byte)StatusFlags.TransferCountZero) == 0 || _regs.fifo_pos > 0))
                        break;
                    FunctionComplete();
                    break;

                case (int)MainState.INIT_XFR_BUS_COMPLETE:
                    // Wait for DMA transfer to complete and FIFO to drain
                    if (_regs.dma_command && _regs.drq)
                        break;
                    BusComplete();
                    break;

                #endregion Transfer Info States

                #region Transfer Pad States

                case (int)MainState.INIT_XFR_SEND_PAD_WAIT_REQ:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;
                    if ((ctrl & (uint)SCSIControl.S_PHASE_MASK) != (uint)_regs.xfr_phase)
                    {
                        _regs.command_pos = 0;
                        BusComplete();
                    }
                    else
                    {
                        _regs.state = (int)MainState.INIT_XFR_SEND_PAD;
                        SendByte();
                    }
                    break;

                case (int)MainState.INIT_XFR_SEND_PAD:
                    DecrementTransferCounter();
                    if ((_regs.status & (byte)StatusFlags.TransferCountZero) == 0)
                    {
                        _regs.state = (int)MainState.INIT_XFR_SEND_PAD_WAIT_REQ;
                        Step(false);
                    }
                    else
                    {
                        FunctionComplete();
                    }
                    break;

                case (int)MainState.INIT_XFR_RECV_PAD_WAIT_REQ:
                    if ((ctrl & (uint)SCSIControl.S_REQ) == 0)
                        break;
                    if ((ctrl & (uint)SCSIControl.S_PHASE_MASK) != (uint)_regs.xfr_phase)
                    {
                        _regs.command_pos = 0;
                        BusComplete();
                    }
                    else
                    {
                        _regs.state = (int)MainState.INIT_XFR_RECV_PAD;
                        RecvByte();
                    }
                    break;

                case (int)MainState.INIT_XFR_RECV_PAD:
                    DecrementTransferCounter();
                    if ((_regs.status & (byte)StatusFlags.TransferCountZero) == 0)
                    {
                        _regs.state = (int)MainState.INIT_XFR_RECV_PAD_WAIT_REQ;
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                        Step(false);
                    }
                    else
                    {
                        FunctionComplete();
                    }
                    break;

                #endregion Transfer Pad States

                default:
                    Log($"Step: unexpected state {_regs.state & Registers.STATE_MASK}.{(_regs.state & Registers.SUB_MASK) >> Registers.SUB_SHIFT}");
                    break;
            }

            _regs.stepping--;
        }

        /// <summary>
        /// Handle the INIT_XFR state — dispatch based on transfer phase direction
        /// </summary>
        private void StepTransferInfo(uint ctrl, byte c)
        {
            int phase = _regs.xfr_phase;

            switch (phase)
            {
                case (int)SCSIControl.S_PHASE_DATA_OUT:
                case (int)SCSIControl.S_PHASE_COMMAND:
                case (int)SCSIControl.S_PHASE_MSG_OUT:
                    {
                        _regs.state = (int)MainState.INIT_XFR_SEND_BYTE;

                        // Can't send if the FIFO is empty
                        if (_regs.fifo_pos == 0)
                            break;

                        // Determine remaining bytes to transfer
                        int remainingBytes = _regs.fifo_pos + (_regs.dma_command ? (int)_regs.tcounter : 0);

                        // If last message byte, deassert ATN before sending
                        if (phase == (int)SCSIControl.S_PHASE_MSG_OUT && remainingBytes == 1)
                            scsi_bus!.ControlWrite(scsi_refid, 0, SCSIControl.S_ATN);

                        SendByte();
                        break;
                    }

                case (int)SCSIControl.S_PHASE_DATA_IN:
                case (int)SCSIControl.S_PHASE_STATUS:
                case (int)SCSIControl.S_PHASE_MSG_IN:
                    {
                        // Can't receive if the FIFO is full
                        if (_regs.fifo_pos == 16)
                            break;

                        // If last message byte, ACK remains asserted — terminate with function_complete
                        if (phase == (int)SCSIControl.S_PHASE_MSG_IN && (!_regs.dma_command || _regs.tcounter == 1))
                            _regs.state = (int)MainState.INIT_XFR_RECV_BYTE_NACK;
                        else
                            _regs.state = (int)MainState.INIT_XFR_RECV_BYTE_ACK;

                        RecvByte();
                        break;
                    }

                default:
                    Log($"Transfer on unexpected phase {scsi_bus!.ControlRead() & (int)SCSIControl.S_PHASE_MASK}");
                    FunctionComplete();
                    break;
            }
        }
    }
}
