//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.h
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* This is a port of the SCSIFullDevice
 * 
 * See also https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.cpp
 */

using System;
using System.Diagnostics;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;

// 

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Registers for SCSI Full Device
    /// </summary>
    public class Registers
    {
        internal int scsi_cmdsize;
        internal byte scsi_identify;



        //		emu_timer* scsi_timer;

        internal SCSIFullDevice.STATE scsi_state, scsi_substate;
        internal int scsi_initiator_id;
        internal SBUF data_buffer_id;
        internal int data_buffer_size, data_buffer_pos;

        internal Control[] buf_control = new Control[32];
        internal int buf_control_rpos;
        internal int buf_control_wpos;

        /// <summary>
        /// Initialises the register block, pre-allocating the buffered-control
        /// queue entries so the FSM can reuse them without per-step allocation.
        /// </summary>
        public Registers()
        {
            for (int i = 0; i < buf_control.Length; i++)
            {
                buf_control[i] = new Control();
            }
        }


        internal bool timerEnabled = false;
        internal int timerTicks = 0;
        internal bool timerParam = false;


        /// <summary>
        /// Arms the internal delay timer with the given tick count and flag,
        /// used by the FSM to schedule a deferred state transition.
        /// </summary>
        /// <param name="ticks">
        /// The number of clock ticks to wait before the timer fires.
        /// </param>
        /// <param name="param">
        /// A device-specific boolean carried with the timer event.
        /// </param>
        public void AdjustTimer(int ticks, bool param)
        {
            timerEnabled = true;
            timerTicks = ticks;

            timerParam = param;
            //Logger.Log($"Adjusting Timer to {ticks}", Logger.LogLevel.Device);
        }
    }


    /// <summary>
    /// Full SCSI target device implementation. Drives the target-side finite
    /// state machine (selection, message/command/data/status phases) on top of
    /// <see cref="SCSIDevice"/> and is subclassed by concrete peripherals.
    /// </summary>
    public class SCSIFullDevice : SCSIDevice
    {

        /// <summary>
        /// SCSI registers - is public so parent devices can read it
        /// </summary>
        internal Registers regs = new Registers();

        /// <summary>
        /// Called with the command descriptor block of every command the target receives, before it
        /// is run. A diagnostic hook: nothing is allocated when no one is subscribed.
        /// </summary>
        /// <param name="cdb">
        /// The command bytes; <paramref name="size"/> of them are valid.
        /// </param>
        /// <param name="size">
        /// The number of command bytes received.
        /// </param>
        public delegate void CommandObserver(byte[] cdb, int size);

        /// <summary>
        /// Raised for every command the target receives.
        /// </summary>
        public event CommandObserver? OnCommand;

        internal Buffer scsi_cmdbuf = new(4096);
        internal Buffer scsi_sense_buffer = new(18);

        // The sense data a REQUEST SENSE is sending (SBUF_SENSE_REPLY).
        private readonly Buffer _senseReply = new(18);

        // REQUEST SENSE has been answered, so the report in the buffer is used up.
        private bool _isSenseFetched;


        #region Internal Enums

        internal enum STATE : ushort
        {
            IDLE = 0,

            TARGET_SELECT_WAIT_BUS_SETTLE = 1,
            TARGET_SELECT_WAIT_SEL_0,

            TARGET_NEXT_CONTROL,
            TARGET_WAIT_MSG_BYTE,
            TARGET_WAIT_CMD_BYTE,
            TARGET_WAIT_DATA_IN_BYTE,
            TARGET_WAIT_DATA_OUT_BYTE,


            // helper
            SUB_SHIFT = 8,

            // Subtarget
            RECV_BYTE_T_WAIT_ACK_0 = 1 << SUB_SHIFT,
            RECV_BYTE_T_WAIT_ACK_1 = 2 << SUB_SHIFT,
            SEND_BYTE_T_WAIT_ACK_0 = 3 << SUB_SHIFT,
            SEND_BYTE_T_WAIT_ACK_1 = 4 << SUB_SHIFT,

            // mask
            STATE_MASK = 0x00ff,
            SUB_MASK = 0xff00
        };

        // BC enum lifted into SCSISupport.cs so the `Control` class (the
        // FSM's queue entry) can be defined alongside Buffer / sense_data
        // without a circular dependency on this file. Definition preserved
        // verbatim there; consume the top-level BC from this namespace.
        #endregion Internal Enums

        /// <summary>
        /// Initialises the full SCSI device and attaches it to the given bus.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus this target attaches to.
        /// </param>
        /// <param name="scsi_id">
        /// The SCSI target id assigned to this device.
        /// </param>
        /// <param name="clockspeed">
        /// The device clock speed in Hz used for timing calculations.
        /// </param>
        public SCSIFullDevice(SCSIBus bus, byte scsi_id, int clockspeed = 0) : base(bus, scsi_id, clockspeed)
        {
        }

        internal override void Clock()
        {
            // check ticks?
            //step(param);

            if (regs.timerEnabled)
            {
                if (regs.timerTicks-- <= 0)
                {
                    regs.timerEnabled = false;
                    step(regs.timerParam);

                }
            }
        }

        // The timer steps on the clock that finds it at 0 or below, timerTicks + 1 clocks from
        // now; until then a clock only counts it down.
        internal override long ClocksUntilStep()
        {
            if (!regs.timerEnabled) return long.MaxValue;
            return regs.timerTicks <= 0 ? 1 : (long)regs.timerTicks + 1;
        }

        internal override void SkipClocks(long clocks)
        {
            if (regs.timerEnabled) regs.timerTicks -= (int)clocks;
        }

        /// <summary>
        /// Resets the target FSM and bus lines to their idle power-on state and
        /// clears the pending sense condition.
        /// </summary>
        public override void DeviceReset()
        {

            regs.scsi_state = regs.scsi_substate = STATE.IDLE;
            regs.buf_control_rpos = regs.buf_control_wpos = 0;
            regs.scsi_identify = 0;
            regs.data_buffer_size = 0;
            regs.data_buffer_pos = 0;

            regs.timerEnabled = false;
            regs.timerTicks = 0;

            if (scsi_bus is null) return;

            scsi_bus.DataWrite(scsi_refid, 0);
            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);
            scsi_bus.ControlWait(scsi_refid, SCSIControl.S_SEL | SCSIControl.S_BSY | SCSIControl.S_RST, SCSIControl.S_ALL);
            sense(false, SCSI_SK.SK_NO_SENSE);
        }

        /// <summary>
        /// Performs target-specific start-up. No work is required for the base
        /// full device; concrete peripherals may override.
        /// </summary>
        public override void DeviceStart()
        {
            //base.DeviceStart();
            //scsi_timer = timer_alloc(FUNC(update_tick), this);
        }

        /// <summary>
        /// Handles a bus control-signal change by advancing the target FSM one
        /// step.
        /// </summary>
        public override void scsi_ctrl_changed()
        {
            step(false);
        }




        void step(bool timeout)
        {
            if (scsi_bus is null) return;
            int delay = 0;

            SCSIControl ctrl = (SCSIControl)scsi_bus.ControlRead();
            byte data = scsi_bus.DataRead();

            if (ctrl.HasFlag(SCSIControl.S_RST))
            {
                Log("scsi bus reset");
                DeviceReset();
                // After the base state is reset, let the concrete target post its
                // own reset behaviour (UNIT ATTENTION, tape position). Same order
                // as nd100x scsi_device.c: scsi_device_device_reset, then the
                // target's scsi_bus_reset hook.
                scsi_bus_reset();
                return;
            }

            //scsi_state & STATE_MASK, (scsi_state & SUB_MASK) >> SUB_SHIFT,

            STATE s1 = regs.scsi_state & STATE.STATE_MASK;
            STATE s2 = regs.scsi_state & STATE.SUB_MASK;

            string t = timeout ? "timeout" : "change";



            //switch (regs.scsi_state & SUB_MASK ? scsi_state & SUB_MASK : scsi_state & STATE_MASK)
            STATE state = regs.scsi_state & STATE.SUB_MASK;
            if (state == 0)
                state = regs.scsi_state & STATE.STATE_MASK;


            LogMasked(LogMask.LOG_CONTROL, $"State={state} [{s1} / {s2}] {t}");

            switch (state)
            {
                case STATE.IDLE:
                    // Check if we are being selected!					
                    if (((ctrl & (SCSIControl.S_SEL | SCSIControl.S_BSY)) == SCSIControl.S_SEL) && (scsi_id != -1) && ((data & (1 << scsi_id)) != 0))
                    {
                        /*
						for (regs.scsi_initiator_id = 0;
							regs.scsi_initiator_id != 16 && ((regs.scsi_initiator_id == scsi_id) || ((data & (byte)(1 << regs.scsi_initiator_id))) != 0);
							regs.scsi_initiator_id++) { };

						if (regs.scsi_initiator_id == 16)
							regs.scsi_initiator_id = -1;
						*/
                        regs.scsi_state = STATE.TARGET_SELECT_WAIT_BUS_SETTLE;

                        //scsi_timer->adjust(, true);
                        regs.AdjustTimer(scsi_bus_settle_delay(), true); //400ns						
                    }
                    break;

                case STATE.TARGET_SELECT_WAIT_BUS_SETTLE:
                    // Wait for Initiator to drop BSY signal
                    //
                    // The target, upon detecting that it has been selected (recognizing its ID on the data bus and seeing the SEL signal asserted without the BSY signal),
                    // will then assert the BSY signal on its own to indicate that it has accepted the selection and is now in control of the SCSI bus.
                    if ((ctrl & (SCSIControl.S_SEL | SCSIControl.S_BSY)) == SCSIControl.S_SEL)
                    {
                        regs.scsi_state = STATE.TARGET_SELECT_WAIT_SEL_0;

                        // Initiator has dropped its BSY signal
                        // We have been selected, assert our own BUSY signal
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);



                    }
                    else
                        regs.scsi_state = STATE.IDLE;
                    break;

                case STATE.TARGET_SELECT_WAIT_SEL_0:
                    // Wait for initiator to drop SEL signal
                    if (ctrl.HasFlag(SCSIControl.S_SEL))
                        break;

                    Control c = buf_control_push();
                    c.action = BC.BC_MSG_OR_COMMAND;
                    regs.scsi_state = STATE.TARGET_NEXT_CONTROL;
                    step(false);
                    break;

                case STATE.RECV_BYTE_T_WAIT_ACK_1:
                    if (ctrl.HasFlag(SCSIControl.S_ACK))
                    {
                        scsi_put_data(regs.data_buffer_id, regs.data_buffer_pos++, scsi_bus.DataRead());
                        regs.scsi_state = (regs.scsi_state & STATE.STATE_MASK | STATE.RECV_BYTE_T_WAIT_ACK_0);
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_REQ);
                    }
                    break;

                case STATE.RECV_BYTE_T_WAIT_ACK_0:
                    if (!(ctrl.HasFlag(SCSIControl.S_ACK)))
                    {
                        regs.scsi_state &= STATE.STATE_MASK;
                        scsi_bus.ControlWait(scsi_refid, 0, SCSIControl.S_ACK);

                        // SCSI protocol: at end of a byte transfer (ACK falling
                        // edge) the target MUST check ATN. If asserted, the
                        // initiator wants to enter MSG OUT phase (typically to
                        // send MESSAGE REJECT after an unsupported MSG IN). The
                        // target must transition to MSG OUT BEFORE any other
                        // phase change. Without this, SunOS multi-user hangs
                        // polling BAS=0x02 (ATN-only) forever -- see
                        // task #22 (2026-05-23).
                        if (ctrl.HasFlag(SCSIControl.S_ATN))
                        {
                            regs.data_buffer_id = SBUF.SBUF_MAIN;
                            regs.data_buffer_pos = 0;
                            regs.scsi_state = STATE.TARGET_WAIT_MSG_BYTE;
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_MSG_OUT, SCSIControl.S_PHASE_MASK);
                            target_recv_byte();
                            break;
                        }

                        delay = scsi_data_byte_period();
                        if (delay == 0)
                        {
                            step(false);
                        }
                        else
                        {
                            regs.AdjustTimer(delay, false);
                        }
                    }
                    break;

                case STATE.SEND_BYTE_T_WAIT_ACK_1:
                    if (ctrl.HasFlag(SCSIControl.S_ACK))
                    {
                        regs.scsi_state = regs.scsi_state & STATE.STATE_MASK | STATE.SEND_BYTE_T_WAIT_ACK_0;
                        scsi_bus.DataWrite(scsi_refid, 0);
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_REQ);
                    }
                    break;

                case STATE.SEND_BYTE_T_WAIT_ACK_0:
                    if (!(ctrl.HasFlag(SCSIControl.S_ACK)))
                    {
                        regs.scsi_state &= STATE.STATE_MASK;
                        scsi_bus.ControlWait(scsi_refid, 0, SCSIControl.S_ACK);

                        // SCSI protocol: at end of a byte transfer (ACK falling
                        // edge) the target MUST check ATN. If asserted, the
                        // initiator wants to enter MSG OUT phase (typically to
                        // send MESSAGE REJECT after an unsupported MSG IN). The
                        // target must transition to MSG OUT BEFORE any other
                        // phase change. Without this, SunOS multi-user hangs
                        // polling BAS=0x02 (ATN-only) forever -- see
                        // task #22 (2026-05-23).
                        if (ctrl.HasFlag(SCSIControl.S_ATN))
                        {
                            regs.data_buffer_id = SBUF.SBUF_MAIN;
                            regs.data_buffer_pos = 0;
                            regs.scsi_state = STATE.TARGET_WAIT_MSG_BYTE;
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_MSG_OUT, SCSIControl.S_PHASE_MASK);
                            target_recv_byte();
                            break;
                        }

                        delay = scsi_data_byte_period();
                        if (delay == 0)
                        {
                            step(false);
                        }
                        else
                        {
                            regs.AdjustTimer(delay, false);
                        }
                    }
                    break;

                case STATE.TARGET_NEXT_CONTROL:
                {
                    Control ctl = buf_control_pop();
                    // Diagnostic: log every control action to trace queue corruption
                    if (ctl.action == BC.BC_STATUS || ctl.action == BC.BC_DATA_IN || ctl.action == BC.BC_DATA_OUT)
                        Log($"TARGET_NEXT_CONTROL: action={ctl.action} rpos={regs.buf_control_rpos} wpos={regs.buf_control_wpos}");
                    switch (ctl.action)
                    {
                        case BC.BC_MSG_OR_COMMAND:
                            regs.data_buffer_id = SBUF.SBUF_MAIN;
                            regs.data_buffer_pos = 0;
                            if (ctrl.HasFlag(SCSIControl.S_ATN))
                            {
                                regs.scsi_state = STATE.TARGET_WAIT_MSG_BYTE;
                                scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_MSG_OUT, SCSIControl.S_PHASE_MASK);
                            }
                            else
                            {
                                regs.scsi_state = STATE.TARGET_WAIT_CMD_BYTE;
                                scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_COMMAND, SCSIControl.S_PHASE_MASK);
                            }
                            target_recv_byte();
                            break;

                        case BC.BC_STATUS:
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_STATUS, SCSIControl.S_PHASE_MASK);
                            target_send_byte((byte)ctl.param1);
                            break;

                        case BC.BC_DATA_IN:
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_DATA_IN, SCSIControl.S_PHASE_MASK);
                            regs.data_buffer_id = (SBUF)ctl.param1;
                            regs.data_buffer_size = ctl.param2;
                            regs.data_buffer_pos = 0;
                            if (regs.data_buffer_size > 0)
                            {
                                regs.scsi_state = STATE.TARGET_WAIT_DATA_IN_BYTE;
                            }
                            else
                            {
                                regs.scsi_state = STATE.TARGET_NEXT_CONTROL;
                            }
                            step(false);
                            break;

                        case BC.BC_DATA_OUT:
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_DATA_OUT, SCSIControl.S_PHASE_MASK);
                            regs.data_buffer_id = (SBUF)ctl.param1;
                            regs.data_buffer_size = ctl.param2;
                            regs.data_buffer_pos = 0;
                            if (regs.data_buffer_size > 0)
                            {
                                regs.scsi_state = STATE.TARGET_WAIT_DATA_OUT_BYTE;
                            }
                            else
                            {
                                regs.scsi_state = STATE.TARGET_NEXT_CONTROL;
                            }
                            step(false);
                            break;

                        case BC.BC_MESSAGE_1:
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_MSG_IN, SCSIControl.S_PHASE_MASK);
                            target_send_byte((byte)ctl.param1);
                            break;

                        case BC.BC_BUS_FREE:
                            scsi_bus.DataWrite(scsi_refid, 0);
                            scsi_bus.ControlWait(scsi_refid, SCSIControl.S_BSY | SCSIControl.S_SEL | SCSIControl.S_RST, SCSIControl.S_ALL);
                            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);
                            regs.scsi_state = STATE.IDLE;
                            break;
                    }
                    ;
                    break;
                }

                case STATE.TARGET_WAIT_DATA_IN_BYTE:
                    if (regs.data_buffer_pos == regs.data_buffer_size - 1)
                        regs.scsi_state = STATE.TARGET_NEXT_CONTROL;
                    target_send_buffer_byte();
                    break;

                case STATE.TARGET_WAIT_DATA_OUT_BYTE:
                    if (regs.data_buffer_pos == regs.data_buffer_size - 1)
                        regs.scsi_state = STATE.TARGET_NEXT_CONTROL;
                    target_recv_byte();
                    break;

                case STATE.TARGET_WAIT_MSG_BYTE:
                    if (ctrl.HasFlag(SCSIControl.S_SEL))
                        return;

                    if (!(ctrl.HasFlag(SCSIControl.S_ATN)))
                    {
                        regs.scsi_cmdsize = regs.data_buffer_pos;
                        scsi_message();
                        regs.data_buffer_id = SBUF.SBUF_MAIN;
                        regs.data_buffer_pos = 0;
                        regs.scsi_state = STATE.TARGET_WAIT_CMD_BYTE;
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_PHASE_COMMAND, SCSIControl.S_PHASE_MASK);
                    }
                    target_recv_byte();
                    break;

                case STATE.TARGET_WAIT_CMD_BYTE:
                    if (ctrl.HasFlag(SCSIControl.S_SEL))
                        return;

                    if (ctrl.HasFlag(SCSIControl.S_ATN))
                    {
                        Log("Parity error? Say what?");
                        regs.scsi_state = STATE.IDLE;
                        break;
                    }

                    if (scsi_command_done(scsi_cmdbuf[0], regs.data_buffer_pos))
                    {
                        regs.scsi_cmdsize = regs.data_buffer_pos;
                        scsi_bus.ControlWait(scsi_refid, 0, SCSIControl.S_ACK);
                        if (OnCommand != null)
                        {
                            byte[] cdb = new byte[regs.scsi_cmdsize];
                            for (int ci = 0; ci < cdb.Length; ci++)
                            {
                                cdb[ci] = scsi_cmdbuf[ci];
                            }
                            OnCommand(cdb, cdb.Length);
                        }
                        scsi_command();
                        regs.scsi_state = STATE.TARGET_NEXT_CONTROL;

                        // average seek time of NEC D5126A hard disk = 85
                        delay = scsi_data_command_delay();

                        if (delay == 0)
                        {
                            step(false);
                        }
                        else
                        {
                            regs.AdjustTimer(delay, false);
                        }
                    }
                    else
                        target_recv_byte();
                    break;

                default:
                    Log($"step() unexpected state {regs.scsi_state}");
                    //scsi_state & STATE_MASK, (scsi_state & SUB_MASK) >> SUB_SHIFT);
                    //exit(0);
                    break;
            }
        }


        private void target_recv_byte()
        {
            if (scsi_bus is null) return;

            scsi_bus.ControlWait(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
            regs.scsi_state = (regs.scsi_state & STATE.STATE_MASK) | (STATE.RECV_BYTE_T_WAIT_ACK_1);
            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_REQ, SCSIControl.S_REQ);
            step(false);

        }

        private void target_send_byte(byte val)
        {
            if (scsi_bus is null) return;
            scsi_bus.ControlWait(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
            regs.scsi_state = (regs.scsi_state & STATE.STATE_MASK) | (STATE.SEND_BYTE_T_WAIT_ACK_1);
            scsi_bus.DataWrite(scsi_refid, val);
            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_REQ, SCSIControl.S_REQ);
            step(false);

        }

        /// <summary>
        /// Returns the next data byte to send to the initiator from the
        /// selected internal buffer. Concrete devices override to source bytes
        /// from media.
        /// </summary>
        /// <param name="id">
        /// The internal buffer to read from.
        /// </param>
        /// <param name="pos">
        /// The byte offset within the selected buffer.
        /// </param>
        /// <returns>
        /// The data byte at <paramref name="pos"/> in buffer <paramref name="id"/>.
        /// </returns>
        public virtual byte scsi_get_data(SBUF id, int pos)
        {
            byte data = 0;
            switch (id)
            {
                case SBUF.SBUF_MAIN:
                    data = scsi_cmdbuf[pos];
                    char c = ' ';
                    if ((data >= 0x20) && data < 0x7f) c = (char)data;
                    LogMasked(LogMask.LOG_DATA, $"scsi_get_data MAIN, id:{id} pos:{pos} data:0x{data:X2} {c}");
                    return scsi_cmdbuf[pos];
                case SBUF.SBUF_SENSE:
                    return scsi_sense_buffer[pos];
                case SBUF.SBUF_SENSE_REPLY:
                    return _senseReply[pos];
                default:
                    Log($"FATALERROR: scsi_get_data - unknown id {id}");
                    Debug.Assert(false);
                    break;

            }

            return data;
        }

        /// <summary>
        /// Stores a data byte received from the initiator into the selected
        /// internal buffer. Concrete devices override to write bytes to media.
        /// </summary>
        /// <param name="id">
        /// The internal buffer to write to.
        /// </param>
        /// <param name="pos">
        /// The byte offset within the selected buffer.
        /// </param>
        /// <param name="data">
        /// The data byte to store.
        /// </param>
        public virtual void scsi_put_data(SBUF id, int pos, byte data)
        {
            switch (id)
            {
                case SBUF.SBUF_MAIN:
                    char c = ' ';
                    if ((data >= 0x20) && data < 0x7f) c = (char)data;
                    LogMasked(LogMask.LOG_DATA, $"scsi_put_data MAIN, id:{id} pos:{pos} data:0x{data:X2} {c}");
                    scsi_cmdbuf[pos] = data;
                    break;
                case SBUF.SBUF_SENSE:
                    scsi_sense_buffer[pos] = data;
                    break;
                default:
                    Log($"FATALERROR: scsi_full_device::scsi_put_data - unknown id {id}");
                    Debug.Assert(false);
                    break;

            }
        }

        private void target_send_buffer_byte()
        {
            target_send_byte(scsi_get_data(regs.data_buffer_id, regs.data_buffer_pos++));
        }


        /// <summary>
        /// Returns TRUE if the command is done.
        /// SCSI standard is pretty defined, so the message size is constant
        /// </summary>
        /// <param name="command"></param>
        /// <param name="length"></param>
        /// <returns></returns>
        private bool scsi_command_done(byte command, int length)
        {
            if (length == 0)
                return false;

            /* Changes:
			* 
			* Groups 0, 3, 6, and 7 are expected to have 6 - byte commands. This aligns with the SCSI Standard.
			* Groups 3, 6, and 7 are reserved or vendor-specific, often defaulting to 6 bytes in practice.
			* Groups 1 and 2 commands are identified as 10 bytes long, which matches standard SCSI commands like READ CAPACITY(10).
			* Group 4 commands are identified as 16 bytes, which is correct for the extended command set that includes commands like SERVICE ACTION IN(16) and SERVICE ACTION OUT(16).
			* Group 5 commands are identified as 12 bytes long, matching the SCSI standard for certain extended commands.
			* */


            // Check for each command group

            byte commandGroup = (byte)(command >> 5);
            switch (commandGroup)
            {
                case 0: return length == 6;
                case 1: return length == 10;
                case 2: return length == 10;
                case 3: return length == 6; // 6
                case 4: return length == 16; //16
                case 5: return length == 12;
                case 6: return length == 6; //6
                case 7: return length == 6; //6
            }
            return true;
        }


        private Control buf_control_push()
        {
            if (regs.buf_control_wpos == regs.buf_control.Length)
            {
                Debug.Assert(false);

                //throw emu_fatalerror("%s: buf_control overflow", tag());
                throw new Exception("Fatal error in buf_control_push() - overflow");
            }


            Control c = regs.buf_control[regs.buf_control_wpos];
            c.clear();


            regs.buf_control_wpos++;
            return c;


        }
        private Control buf_control_pop()
        {
            if (regs.buf_control_rpos == regs.buf_control_wpos)
            {
                Debug.Assert(false);

                //throw emu_fatalerror("%s: buf_control underflow", tag());
                throw new Exception("Fatal error in buf_control_push() - underflow");
            }

            Control c = regs.buf_control[regs.buf_control_rpos];
            regs.buf_control_rpos++;
            if (regs.buf_control_rpos == regs.buf_control_wpos)
                regs.buf_control_rpos = regs.buf_control_wpos = 0;
            return c;
        }
        internal void scsi_status_complete(SCSIStatus st)
        {
            Log($"scsi_status_complete: status={st} rpos={regs.buf_control_rpos} wpos={regs.buf_control_wpos}");
            Control c = buf_control_push();
            c.action = BC.BC_STATUS;
            c.param1 = (byte)st;

            c = buf_control_push();
            c.action = BC.BC_MESSAGE_1;
            c.param1 = (byte)SCSIMessages.SM_COMMAND_COMPLETE;

            c = buf_control_push();
            c.action = BC.BC_BUS_FREE;
        }



        internal void scsi_data_in(SBUF buf, int size)
        {
            //if ((VERBOSE & LOG_DATA_SENT) && buf == 0)
            {
                string dt = "";
                int sz = size;
                if (sz > 50)
                    sz = 50;
                for (int i = 0; i < sz; i++)
                    dt += $" {scsi_cmdbuf[i]:X2}";
                if (size > sz)
                    dt += " ...";
                LogMasked(LogMask.LOG_DATA, $"Sending data ({size}){dt}");
            }

            Control c = buf_control_push();
            c.action = BC.BC_DATA_IN;
            c.param1 = (byte)buf;
            c.param2 = size;
            Log($"scsi_data_in: queued BC_DATA_IN size={size} buf={buf} wpos={regs.buf_control_wpos}");
        }

        internal void scsi_data_out(int buf, int size)
        {
            Control c = buf_control_push();
            c.action = BC.BC_DATA_OUT;
            c.param1 = buf;
            c.param2 = size;
        }


        /// <summary>
        /// End the DATA IN or DATA OUT phase now in progress after the byte being
        /// moved, before the queued size is reached (nd100x scsi_device_end_data_phase).
        /// </summary>
        /// <remarks>
        /// A target calls this from its <see cref="scsi_get_data"/> /
        /// <see cref="scsi_put_data"/> override when the transfer has to stop early -
        /// a tape read that meets a filemark, a tape write that reaches the end of the
        /// tape. The target then moves to the next queued phase, which the override
        /// queues itself (normally STATUS). The initiator sees the phase change and
        /// stops the transfer, as on a real bus.
        /// <para>
        /// The byte-handshake substate is kept: the byte now on the bus finishes its
        /// REQ/ACK, and then the state machine pops the next queued phase instead of
        /// asking for another data byte. Outside a data phase this does nothing.
        /// </para>
        /// </remarks>
        internal void scsi_end_data_phase()
        {
            STATE main = regs.scsi_state & STATE.STATE_MASK;
            if (main != STATE.TARGET_WAIT_DATA_IN_BYTE && main != STATE.TARGET_WAIT_DATA_OUT_BYTE)
                return;

            regs.scsi_state = (regs.scsi_state & STATE.SUB_MASK) | STATE.TARGET_NEXT_CONTROL;
            Log($"data phase ended early at byte {regs.data_buffer_pos} of {regs.data_buffer_size}");
        }

        /// <summary>
        /// Called from the bus state machine after <see cref="DeviceReset"/> when the
        /// SCSI bus shows RST (nd100x scsi_device.h scsi_bus_reset hook), so a concrete
        /// target can post its own reset behaviour (UNIT ATTENTION, tape position,
        /// saved mode parameters). The base does nothing.
        /// </summary>
        /// <remarks>
        /// <see cref="DeviceReset"/> is not used for this because the targets also call
        /// it from their constructors; this hook runs only on a bus reset.
        /// </remarks>
        internal virtual void scsi_bus_reset()
        {
        }

        // *** SENSE **
        #region SENSE 
        private unsafe void set_sense_data(SCSI_SK sense_key, SCSIAdditionalSenseCodes sense_key_code, sense_data? data)
        {
            Debug.Assert(scsi_sense_buffer.Length >= 18);
            Debug.Assert((byte)sense_key <= 0x0f);

            // A new condition replaces the old one whole: every byte is cleared, so the old sense
            // key is not mixed into the new one below.
            for (int i = 0; i < 18; i++)
            {
                scsi_sense_buffer[i] = 0;
            }

            if (data is not null)
            {
                scsi_sense_buffer[0] = (byte)
                (
                    (data.invalid ? 0 : 0x80) // even though SCSI-2 section 8.2.14 implies valid bit should always be set, other sections such as 10.2.12 disagree!
                  | (data.deferred ? 0x71 : 0x70)
                );
                scsi_sense_buffer[2] = (byte)
                (
                      (data.filemark ? 0x80 : 0)
                    | (data.eom ? 0x40 : 0)
                    | (data.bad_len ? 0x20 : 0) // "incorrect length indicator"
                );

                //put_s32be(scsi_sense_buffer[3], data.info);
                // All four bytes: a block number does not fit in two, and a length that was
                // too long is a negative number (SCSI-2 10.2.4, two's complement).
                scsi_sense_buffer.put_s32be(3, data.info);
            }
            else
                scsi_sense_buffer[0] = 0xf0;

            scsi_sense_buffer[2] |= (byte)sense_key;
            scsi_sense_buffer[7] = 10; // additional sense length

            //put_u16be(&scsi_sense_buffer[12], sense_key_code);
            scsi_sense_buffer.put_u16be(12, (ushort)sense_key_code);
        }




        //private void sense(bool deferred, SCSI_SK key, SCSIAdditionalSenseCodes asc = 0, SCSI_sense_qualifiers ascq = 0)
        internal void sense(bool deferred, SCSI_SK key, int asc = 0, int ascq = 0)
        {
            sense_data s = new sense_data();
            s.deferred = deferred;
            SCSIAdditionalSenseCodes code = (SCSIAdditionalSenseCodes)(((int)asc << 8) | ascq);
            //set_sense_data(key, (asc << 8) | ascq, s);
            set_sense_data(key, code, s);
        }

        /// <summary>
        /// Sets the sense data for a condition that has nothing to say in the information bytes, so
        /// the valid bit (byte 0 bit 7) is 0. A real NDMICROP 1375 sends 70h for the reset condition,
        /// not F0h.
        /// </summary>
        /// <param name="key">The sense key.</param>
        /// <param name="code">The additional sense code and its qualifier.</param>
        internal void sense_without_information(SCSI_SK key, SCSIAdditionalSenseCodes code)
        {
            sense_data s = new sense_data();
            s.invalid = true;
            set_sense_data(key, code, s);
        }

        /// <summary>
        /// Answers a REQUEST SENSE: sends the first <paramref name="size"/> bytes of the sense data
        /// with status GOOD. The sense is used up by that (SCSI-2 8.2.14), so the next REQUEST SENSE
        /// has nothing to report.
        /// </summary>
        /// <remarks>
        /// The bytes go over the bus after this returns, one at a time. They are therefore copied to
        /// a buffer of their own first: clearing the sense buffer at once would send zeros.
        /// </remarks>
        /// <param name="size">How many bytes to send, at most 18.</param>
        internal void send_sense_and_clear(int size)
        {
            scsi_sense_buffer.CopyData(0, 18, _senseReply, 0);
            scsi_data_in(SBUF.SBUF_SENSE_REPLY, size);
            scsi_status_complete(SCSIStatus.SS_GOOD);
            sense_without_information(SCSI_SK.SK_NO_SENSE, SCSIAdditionalSenseCodes.SKC_NO_ADDITIONAL_SENSE_INFORMATION);
        }

        /// <summary>
        /// Takes away the report of the last error when the command that starts now ends its life. A device calls
        /// this at the start of each command.
        /// </summary>
        /// <remarks>
        /// SCSI-2, section 8.2.14: the report is kept until REQUEST SENSE has fetched it or until another command
        /// comes; INQUIRY does not count. It cannot be cleared by REQUEST SENSE itself, because the bytes are taken
        /// from the buffer while they go over the bus.
        /// </remarks>
        internal void ForgetOldSense()
        {
            SCSICommands command = (SCSICommands)scsi_cmdbuf[0];
            if (command == SCSICommands.SC_INQUIRY) return;
            bool isRequestSense = command == SCSICommands.SC_REQUEST_SENSE;
            if (!isRequestSense || _isSenseFetched) sense(false, SCSI_SK.SK_NO_SENSE);
            _isSenseFetched = isRequestSense;
        }

        internal void report_condition(SCSI_SK sense_key, SCSIAdditionalSenseCodes sense_key_code, sense_data? data = null)
        {
            set_sense_data(sense_key, sense_key_code, data);
            scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
        }

        internal void report_bad_lun(SCSICommands cmd, byte lun)
        {
            byte c = (byte)cmd;
            Log($"{cmd} (0x{c:X2}) lun={lun}    *** BAD LUN");

            report_condition(SCSI_SK.SK_ILLEGAL_REQUEST, SCSIAdditionalSenseCodes.SKC_LOGICAL_UNIT_NOT_SUPPORTED);
        }

        internal void report_bad_cmd(SCSICommands cmd)
        {
            byte c = (byte)cmd;
            Log($"{cmd} (0x{c:X2})    *** BAD COMMAND");

            report_condition(SCSI_SK.SK_ILLEGAL_REQUEST, SCSIAdditionalSenseCodes.SKC_INVALID_COMMAND_OPERATION_CODE);
        }

        internal void report_filemark(int info, bool eom)
        {
            Log($"    *** FILEMARK info={info}");
            sense_data s = new sense_data();
            s.filemark = true;
            s.eom = eom;
            s.info = info;
            report_condition(SCSI_SK.SK_NO_SENSE, SCSIAdditionalSenseCodes.SKC_FILEMARK_DETECTED, s);
        }

        internal void report_bom(int info)
        {
            Log($"    *** BOM info={info}");
            sense_data s = new sense_data();
            s.eom = true;
            s.info = info;
            report_condition(SCSI_SK.SK_NO_SENSE, SCSIAdditionalSenseCodes.SKC_BEGINNING_OF_PARTITION_MEDIUM_DETECTED, s);
        }

        internal void report_ew(int info)
        {
            Log($"    EW info={info}");
            sense_data s = new sense_data();
            s.eom = true;
            s.info = info;
            report_condition(SCSI_SK.SK_NO_SENSE, SCSIAdditionalSenseCodes.SKC_END_OF_PARTITION_MEDIUM_DETECTED, s);
        }

        internal void report_eod(int info, bool eom)
        {
            Log($"    *** EOD info={info}");
            sense_data s = new sense_data();
            s.eom = eom;
            s.info = info;
            report_condition(SCSI_SK.SK_BLANK_CHECK, SCSIAdditionalSenseCodes.SKC_END_OF_DATA_DETECTED, s);
        }

        internal void report_eom(bool write, int info = 0, bool invalid = false)
        {
            Log($"    *** EOM info={info} invalid={invalid}");
            sense_data s = new sense_data();
            s.invalid = invalid;
            s.eom = true;
            s.info = info;
            report_condition(write ? SCSI_SK.SK_VOLUME_OVERFLOW : SCSI_SK.SK_MEDIUM_ERROR, SCSIAdditionalSenseCodes.SKC_END_OF_PARTITION_MEDIUM_DETECTED, s);
        }

        internal void report_bad_len(bool over, int info)
        {
            string overtxt = over ? "OVER" : "UNDER";

            Log($"    *** {overtxt}LENGTH BLOCK info={info}");
            sense_data s = new sense_data();
            s.bad_len = true;
            s.info = info;
            // SCSI-2 spec 10.2.4: ILI (Incorrect Length Indicator) uses sense key NO_SENSE
            // for both underlength and overlength. The data IS transferred — the record was
            // just a different size than requested. SK_ILLEGAL_REQUEST was wrong and caused
            // hosts (Sun-3 PROM) to treat the read as a fatal error.
            report_condition(SCSI_SK.SK_NO_SENSE, SCSIAdditionalSenseCodes.SKC_NO_ADDITIONAL_SENSE_INFORMATION, s);
        }

        internal void report_bad_cdb_field()
        {
            Log("    *** BAD CDB FIELD");
            report_condition(SCSI_SK.SK_ILLEGAL_REQUEST, SCSIAdditionalSenseCodes.SKC_INVALID_FIELD_IN_CDB);
        }

        internal void report_bad_pl_field()
        {
            Log("    *** BAD PARAMETER LIST FIELD");
            report_condition(SCSI_SK.SK_ILLEGAL_REQUEST, SCSIAdditionalSenseCodes.SKC_INVALID_FIELD_IN_PARAMETER_LIST);
        }

        internal void report_bad_pl_len()
        {
            Log("    *** BAD PARAMETER LIST LENGTH");
            report_condition(SCSI_SK.SK_ILLEGAL_REQUEST, SCSIAdditionalSenseCodes.SKC_PARAMETER_LIST_LENGTH_ERROR);
        }

        internal void report_no_saving_params()
        {
            Log("    *** NO SAVING PARAMETERS");
            report_condition(SCSI_SK.SK_ILLEGAL_REQUEST, SCSIAdditionalSenseCodes.SKC_SAVING_PARAMETERS_NOT_SUPPORTED);
        }

        internal void report_no_medium()
        {
            Log("    *** NO MEDIUM");
            report_condition(SCSI_SK.SK_NOT_READY, SCSIAdditionalSenseCodes.SKC_MEDIUM_NOT_PRESENT);
        }

        internal void report_medium_changed()
        {
            Log("    MEDIUM CHANGED");
            report_condition(SCSI_SK.SK_UNIT_ATTENTION, SCSIAdditionalSenseCodes.SKC_NOT_READY_TO_READY_TRANSITION_MEDIUM_MAY_HAVE_CHANGED);
        }

        internal void report_read_only()
        {
            Log("    *** READ ONLY");
            report_condition(SCSI_SK.SK_DATA_PROTECT, SCSIAdditionalSenseCodes.SKC_WRITE_PROTECTED);
        }

        internal void report_read_failure()
        {
            Log("    *** READ FAILURE");
            report_condition(SCSI_SK.SK_MEDIUM_ERROR, SCSIAdditionalSenseCodes.SKC_UNRECOVERED_READ_ERROR);
        }

        internal void report_write_failure()
        {
            Log("    *** WRITE FAILURE");
            report_condition(SCSI_SK.SK_MEDIUM_ERROR, SCSIAdditionalSenseCodes.SKC_WRITE_ERROR);
        }

        internal void report_erase_failure()
        {
            Log("    *** ERASE FAILURE");
            report_condition(SCSI_SK.SK_MEDIUM_ERROR, SCSIAdditionalSenseCodes.SKC_ERASE_FAILURE);
        }


        #endregion SENSE 


        /***************/


        internal void scsi_unknown_command()
        {
            SCSICommands command = (SCSICommands)scsi_cmdbuf[0];
            string txt = $"Unhandled command {command} {regs.scsi_cmdsize}";

            for (int i = 0; i != regs.scsi_cmdsize; i++)
                txt += $" {scsi_cmdbuf[i]:X2}";

            Log(txt);

            scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
            sense(false, SCSI_SK.SK_ILLEGAL_REQUEST);
        }



        /// <summary>
        /// Decodes and executes the SCSI command currently held in the command
        /// buffer. Concrete devices override to implement device-specific
        /// commands and fall back to this base behaviour for the common set.
        /// </summary>
        public virtual void scsi_command()
        {
            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];
            int lun = get_lun(scsi_cmdbuf[1] >> 5); // LUN may be overridden by IDENTIFY, per SCSI-2 section 7.2.2
            switch (cmd)
            {
                case SCSICommands.SC_TEST_UNIT_READY:
                    Log("command TEST UNIT READY");
                    if (HasMedia())
                    {
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                    }
                    else
                    {
                        // No media mounted — return CHECK CONDITION with NOT READY sense
                        Log("TEST UNIT READY: no media, returning CHECK CONDITION");
                        sense(false, SCSI_SK.SK_NOT_READY, 0x3A); // ASC 0x3A = MEDIUM NOT PRESENT
                        scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                    }
                    break;

                case SCSICommands.SC_REZERO_UNIT:
                    Log("command REZERO UNIT");
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;
                case SCSICommands.SC_REQUEST_SENSE:
                    handle_request_sense((byte)lun);
                    break;
                default:
                    scsi_unknown_command();
                    break;
            }
        }


        internal void handle_request_sense(byte lun) // mandatory; SCSI-2 section 8.2.14
        {
            byte alloc_len = scsi_cmdbuf[4]; // allocation length
            Log($"command REQUEST SENSE lun={lun} alloc_len={alloc_len}");
            if (
                ((scsi_cmdbuf[1] & 0x1f) != 0) ||
                (scsi_cmdbuf[2] != 0) ||
                (scsi_cmdbuf[3] != 0)
                ) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            //assert(sizeof(scsi_sense_buffer) >= 18);

            scsi_data_in(SBUF.SBUF_SENSE, Math.Min((byte)18, alloc_len));
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }



        private void scsi_message()
        {
            if ((scsi_cmdbuf[0] & 0x80) != 0)
            {
                regs.scsi_identify = scsi_cmdbuf[0];
                return;
            }

            string txt = "Unknown message";
            for (int i = 0; i != regs.scsi_cmdsize; i++)
                txt += $" {scsi_cmdbuf[i]:X2}";
            Log(txt);
        }

        internal int get_lun(int def)
        {
            if ((regs.scsi_identify & 0x80) != 0)
                // lower 3 bits contain LUNTRN
                return regs.scsi_identify & 0x07;
            return def;
        }

        internal void bad_lun()
        {
            scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
            sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSI_sense_qualifiers.SK_ASC_LOGICAL_UNIT_NOT_SUPPORTED);
        }

        #region Delay functions that can be overriden

        // Returns number of clock ticks before timeout. Converted from nanoseconds or useconds


        // Arbitration delay(2.4us)
        internal virtual int scsi_arbitation_delay()
        {
            return CalcTimeToTicks(2400, TimeScale.NanoSecond);
        }

        // Assertion period (90ns)
        internal virtual int scsi_assertion_period()
        {
            return CalcTimeToTicks(90, TimeScale.NanoSecond);
        }

        // Bus clear delay (800ns)
        internal virtual int scsi_bus_clear_delay()
        {
            return CalcTimeToTicks(800, TimeScale.NanoSecond);
        }

        // Bus free delay (800ns)
        internal virtual int scsi_bus_free_delay()
        {
            return CalcTimeToTicks(800, TimeScale.NanoSecond);
        }

        // Bus set delay (1.8us)
        internal virtual int scsi_bus_set_delay()
        {
            return CalcTimeToTicks(1800, TimeScale.NanoSecond);
        }

        // Bus settle delay (400ns)
        internal virtual int scsi_bus_settle_delay()
        {
            return CalcTimeToTicks(400, TimeScale.NanoSecond);
        }

        // Cable skew delay (10ns)
        internal virtual int scsi_cable_skew_delay()
        {
            return CalcTimeToTicks(10, TimeScale.NanoSecond);
        }

        // Data release delay (400ns)
        internal virtual int scsi_data_release_delay()
        {
            return CalcTimeToTicks(40, TimeScale.NanoSecond);
        }

        // Deskew delay (45ns)
        internal virtual int scsi_deskew_delay()
        {
            return CalcTimeToTicks(45, TimeScale.NanoSecond);
        }

        // Disconnection delay (200us)
        internal virtual int scsi_disconnection_delay()
        {
            return CalcTimeToTicks(200, TimeScale.MicroSecond);
        }

        // Hold time (45ns)
        internal virtual int scsi_hold_time()
        {
            return CalcTimeToTicks(45, TimeScale.NanoSecond);
        }

        // Negation period (90ns)
        internal virtual int scsi_negation_period()
        {
            return CalcTimeToTicks(90, TimeScale.NanoSecond);
        }

        // Reset hold time (25us)
        internal virtual int scsi_reset_hold_time()
        {
            return CalcTimeToTicks(25, TimeScale.MicroSecond);
        }

        // Selection abort time (200us)
        internal virtual int scsi_selection_abort_time()
        {
            return CalcTimeToTicks(200, TimeScale.MicroSecond);
        }

        // Selection timeout delay (250ms)
        internal virtual int scsi_selection_timeout_delay()
        {
            return CalcTimeToTicks(250, TimeScale.MilliSecond);
        }

        // Fast assertion period (30ns)
        internal virtual int scsi_fast_assertion_period()
        {
            return CalcTimeToTicks(30, TimeScale.NanoSecond);
        }

        // Fast cable skew delay (5ns)
        internal virtual int scsi_fast_cable_skew_delay()
        {
            return CalcTimeToTicks(5, TimeScale.NanoSecond);
        }

        // Fast deskew delay (20ns)
        internal virtual int scsi_fast_deskew_delay()
        {
            return CalcTimeToTicks(20, TimeScale.NanoSecond);
        }

        // Fast hold time (10ns)
        internal virtual int scsi_fast_hold_time()
        {
            return CalcTimeToTicks(10, TimeScale.NanoSecond);
        }

        // Fast negation period (30ns)
        internal virtual int scsi_fast_negation_period()
        {
            return CalcTimeToTicks(30, TimeScale.NanoSecond);
        }

        // Byte transfer rate (immediate)
        internal virtual int scsi_data_byte_period()
        {
            return 0;
        }

        // Command execution delay (immediate)
        internal virtual int scsi_data_command_delay()
        {
            return 0;
        }

        #endregion Delay functions that can be overriden 


        #region Storage I/O — standard block-device callbacks

        // The SCSI target is a block device on the standard storage contract:
        // the host adapter (registered via MachineBase.AddController) wires these
        // callbacks from MachineStorageManager and distributes them to each target.
        // There is no SCSI-specific storage backend.

        /// <summary>Block read callback (controllerId, deviceNum, offset, count) → bytes.</summary>
        public BlockReadDelegate? BlockReadCallback { get; set; }

        /// <summary>Block write callback (controllerId, deviceNum, offset, data).</summary>
        public BlockWriteDelegate? BlockWriteCallback { get; set; }

        /// <summary>Mount-state query (controllerId, deviceNum) → bool.</summary>
        public IsMountedDelegate? IsMountedCallback { get; set; }

        /// <summary>Device-info query (controllerId, deviceNum) → <see cref="DeviceInfo"/>.</summary>
        public DeviceInfoDelegate? DeviceInfoCallback { get; set; }

        /// <summary>
        /// Controller ID used for callback routing.
        /// </summary>
        public string ControllerId = string.Empty;

        /// <summary>
        /// Device unit number for callback routing.
        /// </summary>
        public int DeviceUnit;

        /// <summary>
        /// Check if this SCSI device has storage available via the wired
        /// mount-state callback.
        /// </summary>
        internal bool HasMedia()
        {
            return IsMountedCallback != null
                && IsMountedCallback(ControllerId, DeviceUnit);
        }

        #endregion Storage I/O — standard block-device callbacks


        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * BC enum was lifted into SCSISupport.cs (top-level internal)
        //   so the `Control` class can be defined alongside Buffer and
        //   sense_data without a file-ordering circular reference. The
        //   FSM uses the top-level BC; semantics are identical.
        // * The legacy IODevice fallback path and IDisposable surface
        //   (SetIODevice / ClearIODevice / Dispose) were dropped at
        //   port time per Blocker 4. Storage now flows exclusively
        //   through ISCSIStorageBackend.
        // * The Registers class still exposes `regs` as internal and
        //   keeps the public AdjustTimer entry point — preserved
        //   verbatim because Phase 2 device subclasses peek into
        //   regs.scsi_state / regs.data_buffer_pos directly.
    }
}

