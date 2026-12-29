//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Buses.SCSI;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Initiator-side state machine for the Sun-2 SCSI host adapter.
    /// </summary>
    /// <remarks>
    /// Ported verbatim from the legacy
    /// <c>Emulated.HW.Sun.SCSI.Sun2.SunSCSIController</c> class. Acts as a
    /// <see cref="SCSIDevice"/> on a <see cref="SCSIBus"/> (the initiator
    /// is just another device on the bus from the bus's point of view) and
    /// drives the SELECTION / COMMAND / DATA / STATUS / MESSAGE handshake
    /// in response to host CPU register accesses and target REQ/ACK signals.
    /// </remarks>
    internal sealed class Sun2SCSIController : SCSIDevice
    {

        public delegate void InterruptEvent(bool state);
        public event InterruptEvent? OnInterrupt;

        public delegate void MessageInfoEvent(int bytesReceived);
        public event MessageInfoEvent? OnLastMessage;

        public delegate void DataInterruptEvent(bool receive);
        public event DataInterruptEvent? OnDataRequest;

        // Legacy preserved verbatim: keeps a strongly-typed local field for the bus even though
        // SCSIDevice.scsi_bus already provides it. Marked `new` to opt in to the shadowing.
        private new SCSIBus scsi_bus;



        private int controllerID;
        private int clockSpeed;


        Sun2SCSIControllerRegs regs = new Sun2SCSIControllerRegs();
        SCSIControl ctrl;

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="bus">SCSI bus the initiator joins.</param>
        /// <param name="controller_id">Host adapter SCSI ID (typically 7).</param>
        /// <param name="clockspeed">Clock-speed in Hz (used by the soft timer to convert nanoseconds to ticks).</param>
        public Sun2SCSIController(SCSIBus bus, byte controller_id, int clockspeed) : base(bus, controller_id, clockspeed)
        {
            this.scsi_bus = bus;
            this.controllerID = controller_id;
            this.clockSpeed = clockspeed;
            base.device_name = $"SUN-SCSI";

            DeviceReset();

            SetLogFilter(LogMask.LOG_COMMAND);
        }



        // The timer steps on the clock that finds it at 0 or below, timerTicks + 1 clocks from
        // now; until then a clock only counts it down. With no timer running the controller has
        // no work until a register access or a bus line starts one.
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
        /// Clock the device.
        /// </summary>
        internal override void Clock()
        {

            if (regs.timerEnabled)
            {
                if (regs.timerTicks <= 0)
                {
                    regs.DisableTimer();
                    // step state machine
                    int delay = StepStatemachine(true);

                    // check for data stall
                    if (delay < 0)
                    {
                        return;
                    }

                    // Convert NanoSecond's to Clock ticks
                    delay = CalcTimeToTicks(delay, TimeScale.NanoSecond);

                    // repeat until idle
                    if (regs.busState != Sun2SCSIState.IDLE)
                        regs.AdjustTimer(delay);
                }
                else
                    regs.timerTicks--;
            }
        }


        /// <summary>
        /// Base class override to inform me that SCSI control lines has changed.
        /// </summary>
        public override void scsi_ctrl_changed()
        {
            if (scsi_bus is null) return;

            //SCSIControl ctrl = (SCSIControl)(scsi_bus.ControlRead());
            ctrl = (SCSIControl)(scsi_bus.ControlRead());

            // We must filter away RST signal from the BUS
            if (ctrl.HasFlag(SCSIControl.S_RST))
            {
                ctrl &= ~SCSIControl.S_RST;
            }

            if ((ctrl.HasFlag(SCSIControl.S_BSY)) && !(ctrl.HasFlag(SCSIControl.S_SEL)))
            {

#if DEBUG_DETAIL_STATE
                string busflags = "";
                if (ctrl.HasFlag(SCSIControl.S_REQ))
                    busflags += " REQ";

                if (ctrl.HasFlag(SCSIControl.S_ACK))
                    busflags += " ACK";


                LogMasked(LogMask.LOG_CONTROL, $"scsi_ctrl_changed [{ctrl}] phase {base.ScsiPhaseDescription[(byte)(ctrl & SCSIControl.S_PHASE_MASK)]}{busflags}");
#endif

                if (regs.busState != Sun2SCSIState.IDLE)
                    regs.AdjustTimer(0);
            }
            else if (ctrl.HasFlag(SCSIControl.S_BSY))
            {
                //if (regs._phase != BusPhase.BUS_FREE)
                regs.AdjustTimer(0);

#if DEBUG_DETAIL_STATE
                LogMasked(LogMask.LOG_CONTROL, $"scsi_ctrl_changed [{ctrl}] arbitration/selection");
#endif
            }
            else
            {
#if DEBUG_DETAIL_STATE
                LogMasked(LogMask.LOG_CONTROL, $"scsi_ctrl_changed [{ctrl}] BUS FREE");
#endif

            }

            //StepAndSetTimeout(false);
        }

        /// <summary>
        /// Update SCSI control lines when the HOST has written to the controller.
        /// Also called duing ICR read to refresh the state.
        /// </summary>
        /// <param name="icr">Current Interface Control Register snapshot from the host adapter.</param>
        /// <param name="isWrite">True when this call is driven by a host write to the ICR; false on read refresh.</param>
        /// <returns>Latest SCSI control-line bus snapshot with REQ overlaid from the soft handshake state.</returns>
        public SCSIControl UpdateSCSIControl(Sun2SCSICommandStatus icr, bool isWrite)
        {
            regs.DMAEnabled = icr.HasFlag(Sun2SCSICommandStatus.DmaEnable);
            regs.WordMode = icr.HasFlag(Sun2SCSICommandStatus.WordMode);
            if (regs.DMAEnabled) StartWaitingDma();

            if (isWrite)
            {

                Log($"UpdateSCSI => ICR={icr & Sun2SCSICommandStatus.MASK_WRITE_ALLOWED}");


                // Bus reset
                if (icr.HasFlag(Sun2SCSICommandStatus.RST))
                {
                    Log($"Resetting SCSI bus");
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL); // clear all
                    scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_RST, SCSIControl.S_RST);
                    scsi_bus.DataWrite(scsi_refid, 0);

                    SetState(Sun2SCSIState.IDLE);
                }
                else
                {
                    // Release RST when the host clears the ICR bit. This must look at the bus
                    // line itself: the cached `ctrl` never holds S_RST, because
                    // scsi_ctrl_changed filters it out, so testing `ctrl` here never released
                    // the reset. The bus then stayed in RST for good, every later ICR write saw
                    // the RST bit read back and reset the bus again - including the write of the
                    // target ID just before SELECT, so the selection went out with no ID bit and
                    // no target answered. That is how the SunOS 2.0 kernel's sc driver, which
                    // resets with MOVE.W #RST then CLR.W on the ICR, got "sd0: not online".
                    if (((SCSIControl)scsi_bus.ControlRead()).HasFlag(SCSIControl.S_RST))
                    {
                        // Clear RST
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_RST);
                        SetState(Sun2SCSIState.IDLE);
                    }
                }

                // SELECT device ?
                if ((icr.HasFlag(Sun2SCSICommandStatus.SEL)) && (!ctrl.HasFlag(SCSIControl.S_SEL)))
                {
                    // Enabling SEL (which wasn't Enabled)


                    // make sure there is no REQ
                    regs.ClearReqAndAck();


                    //if (regs.busState == State.IDLE)
                    {
                        //if (!bus_ctl.HasFlag(SCSIControl.S_SEL))
                        {
                            Log($"Initiator Select device: 0x{regs.data_write:X2}");
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_SEL, SCSIControl.S_ALL);
                        }
                        //if (regs.busState == State.IDLE)
                        SetState(Sun2SCSIState.SELECTION);

                    }

                    if (regs.data_write == 2)
                    {
                        Debug.WriteLine("Dev 2");
                    }
                }


                // Clear SEL signal
                if ((!icr.HasFlag(Sun2SCSICommandStatus.SEL)) && (ctrl.HasFlag(SCSIControl.S_SEL)))
                {


                    // Clear SELECT
                    Log($"Clearing SCSI SEL signal");
                    // Clear SEL
                    scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_SEL);
                }
            }

            regs.AdjustTimer(0);

            //StepAndSetTimeout(false);

            // Sample the bus lines AFTER the host's write has been applied. Sampling them before
            // returned the lines as they were, so a write that released RST still read back RST,
            // the board copied it into the ICR, and the next ICR write reset the bus again.
            return SampleSCSIControl();
        }

        /// <summary>
        /// Sample the SCSI control lines as the host adapter reports them, with REQ overlaid
        /// from the soft handshake state. Changes no state.
        /// </summary>
        /// <returns>
        /// The control-line snapshot <see cref="UpdateSCSIControl"/> returns, computed from the
        /// current bus lines and handshake state.
        /// </returns>
        /// <remarks>
        /// Split out of <see cref="UpdateSCSIControl"/> so the board's debug peek of the
        /// Interface Control Register sees the same lines a live read would, without the
        /// refresh's timer and mode updates. On a read refresh (isWrite false) nothing that
        /// runs before this sample changes the bus lines or REQ_ASSERTED, so the two agree.
        /// </remarks>
        internal SCSIControl SampleSCSIControl()
        {
            SCSIControl bus_ctl = (SCSIControl)scsi_bus.ControlRead();

            // Report REQ asserted if the HOST has not read the data yet
            if (regs.REQ_ASSERTED)
            {
                // REQ_ASSERTED will be cleared when the HOST has read data or status byte (or DMA has occured)
                bus_ctl |= SCSIControl.S_REQ;
            }
            else
                bus_ctl &= ~SCSIControl.S_REQ;

            return bus_ctl;
        }


        /// <summary>
        /// Change state-machine state.
        /// </summary>
        /// <param name="phase">Next state-machine phase.</param>
        private void SetState(Sun2SCSIState phase)
        {
            regs.SetState(phase);
        }

        /// <summary>
        /// Map bus phase to phase-name.
        /// </summary>
        /// <param name="c">SCSI control-line snapshot.</param>
        /// <returns>Friendly phase name (e.g. "DATA OUT", "STATUS").</returns>
        private string GetScsiPhaseName(SCSIControl c)
        {
            string phase = "UNKNOWN";
            SCSIControl ph = c & SCSIControl.S_PHASE_MASK;
            switch (ph)
            {
                case SCSIControl.S_PHASE_DATA_OUT:
                    phase = "DATA OUT";
                    break;
                case SCSIControl.S_PHASE_DATA_IN:
                    phase = "DATA IN";
                    break;
                case SCSIControl.S_PHASE_COMMAND:
                    phase = "COMMAND";
                    break;
                case SCSIControl.S_PHASE_STATUS:
                    phase = "STATUS";
                    break;
                case SCSIControl.S_PHASE_MSG_OUT:
                    phase = "MSG OUT";
                    break;
                case SCSIControl.S_PHASE_MSG_IN:
                    phase = "MSG IN";
                    break;
                default:
                    break;

            }
            return phase;
        }

#if DEBUG_DETAIL_STATE
        string busState = "";
#endif
        /// <summary>
        /// Step the state machine.
        /// </summary>
        /// <param name="timeOut">Set to True if this is from a Clock timer timeout.</param>
        /// <returns>Delay in nanoseconds until the next step; -1 means "stall waiting for bus change".</returns>
        int StepStatemachine(bool timeOut)
        {
            int delay = 0;

            ctrl = (SCSIControl)scsi_bus.ControlRead();


#if DEBUG_DETAIL_STATE
            string newBusState = $"UpdateBusState State[{regs.busState}] Phase[{GetScsiPhaseName(ctrl)}]";
            if (string.Compare(busState, newBusState) != 0)
            {
                Log(newBusState);
                busState = newBusState;
            }
#endif


            switch (regs.busState)
            {
                case Sun2SCSIState.IDLE:
                    if (regs.id_selected >= 0)
                        regs.id_selected = -1;
                    break;

                // Sun SCSI Programmers’ Manual, page 1
                // Arbitration is not supported, so there can only be one INITIATOR (the Sun host adapter).
                case Sun2SCSIState.SELECTION:
                    if (ctrl.HasFlag(SCSIControl.S_BSY))
                    {
                        regs.id_selected = -1;
                        byte busdata = scsi_bus.DataRead();
                        bool found = false;
                        for (int x = 0; x < 8; x++)
                        {
                            if ((busdata & (1 << x)) != 0)
                            {
                                regs.id_selected = x;
                                found = true;
#if DEBUG_DETAIL
                                if (regs.id_selected >= 0)
                                    Log($"Target selected[{regs.id_selected}]");
#endif
                                break;
                            }
                        }

                        // Clear data
                        scsi_bus.DataWrite(scsi_refid, 0);

                        if (found)
                            SetState(Sun2SCSIState.COMMAND);
                        else
                        {
                            SetState(Sun2SCSIState.IDLE);
                        }

                    }
                    else
                    {
                        // Legacy preserved verbatim: the selection-timeout branch is intentionally
                        // gated off (the original developer left `if (false)` in place of
                        // `if (timeOut)` to keep the Sun-2 PROM happy). Pragma suppresses the
                        // unreachable-code warning on the else-branch's `delay = 4000`.
#pragma warning disable CS0162 // Unreachable code detected
                        if (false)
                        //if (timeOut)
                        {
                            Log("Selection timeout");
                            // Clear SEL
                            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_SEL);
                            SetState(Sun2SCSIState.IDLE);
                        }
                        else
                            delay = 4000;
#pragma warning restore CS0162
                    }
                    break;

                case Sun2SCSIState.RESELECTION:
                    // The SUN SCSI controller does not support reselection
                    //DeviceReset();
                    SetState(Sun2SCSIState.IDLE);
                    break;

                case Sun2SCSIState.DETECT_PHASE:
                    if (!ctrl.HasFlag(SCSIControl.S_BSY))
                    {
                        SetState(Sun2SCSIState.IDLE);
                        delay = -1;
                    }
                    else if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        SCSIControl nextp = ctrl & SCSIControl.S_PHASE_MASK;
                        switch (nextp)
                        {
                            case SCSIControl.S_PHASE_DATA_OUT:
                                SetState(Sun2SCSIState.DATA_OUT);
                                break;
                            case SCSIControl.S_PHASE_DATA_IN:
                                SetState(Sun2SCSIState.DATA_IN);
                                break;
                            case SCSIControl.S_PHASE_COMMAND:
                                SetState(Sun2SCSIState.COMMAND_SEND_WAIT_REQ);
                                break;
                            case SCSIControl.S_PHASE_STATUS:
                                SetState(Sun2SCSIState.STATUS);
                                break;
                            case SCSIControl.S_PHASE_MSG_OUT:
                                SetState(Sun2SCSIState.MESSAGE_OUT);
                                break;
                            case SCSIControl.S_PHASE_MSG_IN:
                                SetState(Sun2SCSIState.MESSAGE_IN);
                                break;
                            default:
                                delay = -1;
                                break;
                        }
                    }
                    else
                        delay = -1;

                    break;

                #region SEND COMMAND
                case Sun2SCSIState.COMMAND:
                    SetIrq(false);
                    regs.BytesReceived = 0;

                    if (regs.id_selected < 0)
                    {
                        SetState(Sun2SCSIState.IDLE);
                        break;
                    }

                    SetState(Sun2SCSIState.COMMAND_SEND_WAIT_REQ);
                    break;

                case Sun2SCSIState.COMMAND_SEND_WAIT_REQ:
                    // The target asserts the REQ (Request) signal when it is ready to receive a
                    // byte of the command.
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        regs.SetRequestFlag();
                        SetState(Sun2SCSIState.COMMAND_SEND_DATA_PHASE);
                    }
                    else
                        delay = -1; // Wait for bus change


                    break;
                case Sun2SCSIState.COMMAND_SEND_DATA_PHASE:
                    if (regs.ACK_APPROVED)
                    {
                        regs.ClearReqAndAck();
#if DEBUG_DETAIL_DATA
                        Log($"Writing COMMAND DATA [0x{regs.command_out:X2}] Phase[{GetScsiPhaseName(ctrl)}]");
#endif
                        // Send Command byte
                        // ROnny, removed!
                        //scsi_bus.DataWrite(scsi_refid, (byte)regs.command_out);

                        // Assert ACK signal and wait for REQ to be de-asserted by Target
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);

                        SetState(Sun2SCSIState.COMMAND_SEND_WAIT_NO_REQ);
                    }
                    else
                        delay = -1; // wait for bus change/or foreced timout after data write
                    break;

                case Sun2SCSIState.COMMAND_SEND_WAIT_NO_REQ:
                    if (!ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        // Clear data
                        scsi_bus.DataWrite(scsi_refid, 0);


                        //Clear ACK
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);

                        // All data sent, detect what the next phase should be
                        SetState(Sun2SCSIState.DETECT_PHASE);
                        delay = 2200;
                    }
                    break;
                #endregion SEND COMMAND

                #region DATA OUT
                case Sun2SCSIState.DATA_OUT:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        regs.SetRequestFlag();
                        // DMA ??
                        if (regs.DMAEnabled)
                        {
                            OnDataRequest?.Invoke(false);
                        }
                        else
                            SetIrq(true);

                        SetState(Sun2SCSIState.DATA_OUT_WRITE_BYTE);
                    }
                    else
                        delay = -1;

                    break;
                case Sun2SCSIState.DATA_OUT_WRITE_BYTE:
                    // Wait for data to be written by host machine before sending the byte
                    if (regs.ACK_APPROVED)
                    {
                        // Clear REQ and ACK flags
                        regs.ClearReqAndAck();

#if DEBUG_DETAIL
                        Log($"DATA_OUT 0x{regs.data_write:X2}");
#endif
                        // ronny removed
                        //scsi_bus.DataWrite(scsi_refid, (byte)regs.data_write);

                        // SET Bus ACK signal to tell DEVICE that data is ready
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);


                        SetState(Sun2SCSIState.DATA_OUT_WAIT_NO_REQ);
                    }
                    else
                        delay = -1;
                    break;
                case Sun2SCSIState.DATA_OUT_WAIT_NO_REQ:
                    // Wait until TARGET removes REQ signal before moving to next phase
                    if (!ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        // Clear data
                        scsi_bus.DataWrite(scsi_refid, 0);


                        // Clear ACK
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);

                        // Move to the next phase detection
                        SetState(Sun2SCSIState.DETECT_PHASE);
                    }


                    break;
                #endregion DATA OUT

                #region DATA IN
                case Sun2SCSIState.DATA_IN:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        regs.SetRequestFlag();

                        // Read the data byte
                        regs.data_read = scsi_bus.DataRead();
                        regs.BytesReceived++;
#if DEBUG_DETAIL_DATA
                        Log($"DATA_IN [0x{regs.data_read:X2}] OFFSET[{regs.BytesReceived}] MODE[{(regs.DMAEnabled ? "DMA" : "PIO")}] WORDMODE[{(regs.WordMode ? "WORD" : "BYTE")}]");
#endif

                        // DMA enabled?
                        if (regs.DMAEnabled)
                        {
                            OnDataRequest?.Invoke(true);
                        }
                        else
                            SetIrq(true);

                        SetState(Sun2SCSIState.DATA_IN_READ_BYTE);
                    }
                    else
                        delay = -1;
                    break;
                case Sun2SCSIState.DATA_IN_READ_BYTE:
                    // Wait for data to be read by host machine before ACKing the transfer back to the TARGET
                    if (regs.ACK_APPROVED)
                    {
                        regs.ClearReqAndAck();

                        // Acknowledge the received data byte
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);

                        SetState(Sun2SCSIState.DATA_IN_WAIT_NO_REQ);
                    }
                    break;

                case Sun2SCSIState.DATA_IN_WAIT_NO_REQ:
                    if (!ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                        SetState(Sun2SCSIState.DETECT_PHASE);
                    }
                    else
                        delay = -1;

                    break;
                #endregion DATA IN

                #region STATUS
                case Sun2SCSIState.STATUS:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        // Read the status byte
                        regs.status_in = scsi_bus.DataRead();
                        if (regs.status_in != 0)
                            Debug.Write("YoBad");

#if DEBUG_DETAIL
                        Log($"STATUS 0x{regs.status_in:X2}"); // 00 = Good, 02 = Check Condition (sense data available, send REQUEST SENSE command)
                                                              // Acknowledge the status byte
#endif
                        regs.SetRequestFlag();

                        // The documentation states: "When the _status_ and message comes back an interrupt is triggered."
                        SetIrq(true);

                        SetState(Sun2SCSIState.STATUS_READ_BYTE);
                    }
                    else
                        delay = -1;
                    break;
                case Sun2SCSIState.STATUS_READ_BYTE:
                    // Wait for host to read the status byte before finishing the transaction by clearing ACK
                    if (regs.ACK_APPROVED)
                    {
                        regs.ClearReqAndAck();
                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK); // TARGET writes to bus when we ACK
                        SetState(Sun2SCSIState.STATUS_WAIT_NO_REQ);
                    }
                    else
                        delay = -1;

                    break;
                case Sun2SCSIState.STATUS_WAIT_NO_REQ:
                    // Wait for REQ to be de-asserted by the Target
                    if (!ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        // Clear ACK after REQ is de-asserted
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);

                        // Move to the next phase detection
                        SetState(Sun2SCSIState.DETECT_PHASE);

                        // Clear status buffer
                        regs.status_in = 0;
                    }
                    else
                        delay = -1;
                    break;
                #endregion STATUS

                #region MESSAGE_OUT
                case Sun2SCSIState.MESSAGE_OUT:
#if DEBUG_DETAIL
                    Log("Message out??");
#endif
                    //TODO: Is the SUN controller supporting MESSAGE OUT ?
                    SetState(Sun2SCSIState.DETECT_PHASE);
                    delay = -1;
                    break;
                #endregion MESSAGE_OUT

                #region MESSAGE_IN
                case Sun2SCSIState.MESSAGE_IN:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {

                        // Read the message byte
                        regs.status_in = scsi_bus.DataRead();

                        if (regs.status_in != 0)
                            Debug.Write("YoBad");

                        Log($"Received DATA bytes={regs.BytesReceived}");
                        OnLastMessage?.Invoke(regs.BytesReceived);



#if DEBUG_DETAIL
                        Log($"MESSAGE_IN 0x{regs.status_in:X2}");
#endif

                        regs.SetRequestFlag();

                        // The documentation states: "When the status and _message_ comes back an interrupt is triggered."
                        //SetIrq(true);

                        SetState(Sun2SCSIState.MESSAGE_IN_READ_BYTE);
                        delay = 1000;
                    }
                    else
                        delay = -1;
                    break;

                case Sun2SCSIState.MESSAGE_IN_READ_BYTE:
                    // Wait for data to be read by host machine before ACKing the transfer
                    if (regs.ACK_APPROVED)
                    {
                        regs.ClearReqAndAck();

                        scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
                        SetState(Sun2SCSIState.MESSAGE_IN_WAIT_NO_REQ);
                    }
                    else
                        delay = -1;
                    break;

                case Sun2SCSIState.MESSAGE_IN_WAIT_NO_REQ:
                    if (!ctrl.HasFlag(SCSIControl.S_REQ))
                    {

                        // Clear data
                        scsi_bus.DataWrite(scsi_refid, 0);

                        // Clear ACK after REQ is de-asserted and data has been read by host
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);

                        // Move to the next phase detection
                        SetState(Sun2SCSIState.DETECT_PHASE);
                    }
                    else
                        delay = -1;
                    break;
                #endregion MESSAGE_IN

                default:
                    break;
            }

            return delay;
        }


        public override void DeviceStart()
        {
#if DEBUG_DETAIL
            Log($"Device Restart");
#endif
        }

        /// <summary>
        /// Reset the device.
        /// </summary>
        public override void DeviceReset()
        {
#if DEBUG_DETAIL
            Log($"Device Reset");
#endif

            regs.DeviceReset();
            scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);
            scsi_bus.ControlWait(scsi_refid, SCSIControl.S_ALL, SCSIControl.S_ALL);
        }


        /// <summary>
        /// Send CMD byte to SCSI bus (and to the TARGET) in the COMMAND phase.
        /// </summary>
        /// <param name="cmd">Command byte being transferred to the target.</param>
        internal void WriteCommandByte(byte cmd)
        {

            scsi_bus.DataWrite(scsi_refid, (byte)cmd);

#if DEBUG_DETAIL_DATA
            Log($"CommandWrite 0x{cmd:X2}");
#endif
            regs.SetAckApproved();
            regs.command_out = cmd;
            regs.AdjustTimer(0);
        }

        /// <summary>
        /// Read the STATUS byte that has been set during STATUS phase.
        /// </summary>
        /// <param name="peek">True for a debug read: the REQ/ACK handshake and the timer kick are skipped.</param>
        /// <returns>The latched STATUS byte from the previous STATUS handshake.</returns>
        internal byte ReadStatusByte(bool peek = false)
        {
            byte result = (byte)regs.status_in;
            if (!peek)
            {
                regs.SetAckApproved();
                regs.AdjustTimer(0);
            }
            return result;
        }

        /// <summary>
        /// Read the DATA (8 bits) from the SCSI bus.
        /// </summary>
        /// <param name="peek">True for a debug read: the REQ/ACK handshake and the timer kick are skipped.</param>
        /// <returns>The most recent byte latched in the host adapter's data register.</returns>
        internal byte ReadSCSIData(bool peek = false)
        {
            byte retval = (byte)regs.data_read;

            if (!peek)
            {
                //if (
                //	(regs.busState == State.DATA_IN || regs.busState == State.DATA_IN_READ_BYTE)
                //	||
                //	(regs.busState == State.MESSAGE_IN || regs.busState == State.MESSAGE_IN_READ_BYTE)
                //	)
                regs.SetAckApproved();


                regs.AdjustTimer(0);
            }

            return retval;
        }

        /// <summary>
        /// Write DATA (8 bits) to the SCSI bus.
        /// </summary>
        /// <param name="data">Data byte to transfer to the selected target.</param>
        internal void WriteSCSIData(byte data)
        {
            //if (regs.busState == State.DATA_OUT)
            {
                regs.SetAckApproved();
            }

            regs.data_write = data;
            scsi_bus.DataWrite(scsi_refid, data);

#if DEBUG_DETAIL_DATA
            Log($"DataWrite 0x{data:X2}");
#endif

            regs.AdjustTimer(0);
        }

        // DMA enabled while the target already waits with a data byte. With DMA off the card asks for
        // an interrupt "when the controller is ready for data" (Sun 2 SCSI Interface Architectural
        // Specification, "Interrupts"); DMA takes that request back and moves the byte.
        private void StartWaitingDma()
        {
            if (regs.ACK_APPROVED) return;
            bool receive = regs.busState == Sun2SCSIState.DATA_IN_READ_BYTE;
            if (!receive && regs.busState != Sun2SCSIState.DATA_OUT_WRITE_BYTE) return;
            SetIrq(false);
            OnDataRequest?.Invoke(receive);
        }

        /// <summary>
        /// Trigger irq event.
        /// </summary>
        /// <param name="irq_state">True to assert the host IRQ line, false to release it.</param>
        void SetIrq(bool irq_state)
        {
#if DEBUG_DETAIL
            LogRW($"Set IRQ {irq_state}");
#endif

            if (OnInterrupt != null)
                OnInterrupt(irq_state);

        }

    }
}
