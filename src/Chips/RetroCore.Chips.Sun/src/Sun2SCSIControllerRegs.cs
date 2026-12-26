//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Internal state-machine register file owned by <see cref="Sun2SCSIController"/>.
    /// </summary>
    /// <remarks>
    /// Ported verbatim from the legacy
    /// <c>Emulated.HW.Sun.SCSI.Sun2.ControllerRegs</c> helper. Tracks the
    /// initiator-side handshake bookkeeping: REQ/ACK gating, current bus
    /// state, the selected target ID, the byte-packing/word-mode flags and
    /// the soft "tick countdown" timer used to step the SELECTION /
    /// COMMAND / DATA / STATUS state machine.
    /// </remarks>
    internal sealed class Sun2SCSIControllerRegs
    {
        #region variables
        //internal Timer state_timer;
        public bool timerEnabled;
        public int timerTicks;


        public byte m_dat;

        public byte controllerID = 7; // SCSI controleller ID



        public Sun2SCSIState busState { get; set; }
        public Sun2SCSIState future_phase { get; set; }

        // Id of selected SCSI device
        public int id_selected { get; set; }

        public int command_out { get; set; }
        public int status_in { get; set; }

        public int data_write { get; set; }
        public int data_read { get; set; }

        public bool REQ_ASSERTED { get; internal set; }
        public bool ACK_APPROVED { get; internal set; }
        public bool DMAEnabled { get; internal set; }
        public bool WordMode { get; internal set; }
        public int BytesReceived { get; internal set; }

        #endregion variables

        /// <summary>
        /// Enable timer ticks to trigger State Machine Handling.
        /// </summary>
        /// <param name="cpu_ticks">Tick countdown until the next state-machine step.</param>
        public void AdjustTimer(int cpu_ticks)
        {
            // set number of ticks to nsdelay
            timerEnabled = true;
            timerTicks = cpu_ticks;
        }

        internal void DisableTimer()
        {
            timerEnabled = false;
        }


        private void Log(string message)
        {
#if DEBUG_DETAIL
            RetroCore.Common.Logger.Log($"SCSI-Regs: {message}", RetroCore.Common.Logger.LogLevel.Device);
#endif
        }

        public void SetState(Sun2SCSIState phase)
        {
#if DEBUG_DETAIL
            Log($"Set Phase {phase} in 0ms");
#endif
            busState = phase;
        }

        internal void DeviceReset()
        {
            command_out = 0;
            data_write = 0;
            data_read = 0;
            id_selected = -1;
            busState = Sun2SCSIState.IDLE;
        }


        /// <summary>
        /// Clear the REQ flag.
        /// </summary>
        internal void ClearReqAndAck()
        {
            /* The software does not need to watch the REQ signal go away and
				    return, since the Sun host adapter has a bit in the control register which is only true if a
				    new unacknowledged request is pending.As soon as a REQuest is ACKnowledged, this
				    bit goes false and does not go true again until the SCSI REQ line goes false and then true
				    again.
				*/
            REQ_ASSERTED = false;
            ACK_APPROVED = false;
        }

        /// <summary>
        /// Request the host to READ or WWRITE.
        /// </summary>
        internal void SetRequestFlag()
        {
            REQ_ASSERTED = true;
            ACK_APPROVED = false;
        }
        /// <summary>
        /// Acknowlegde that the HOST has read or written.
        /// Also, clear the REQ flag.
        /// </summary>
        internal void SetAckApproved()
        {
            REQ_ASSERTED = false;
            ACK_APPROVED = true;
        }
    }


    /// <summary>
    /// Host-facing register file for the Sun-2 SCSI host adapter (programmer-visible registers).
    /// </summary>
    /// <remarks>
    /// Ported verbatim from the legacy <c>Emulated.HW.Sun.SCSI.Sun2.Registers</c> helper.
    /// Holds the 16-bit Interface Control Register (ICR), the 32-bit DMA address
    /// (Multibus only uses the low 20 bits, single-board uses the low 24), the
    /// 16-bit DMA byte counter, and the host-side IRQ/DRQ shadow flags.
    /// </remarks>
    internal sealed class Sun2SCSIHostRegisters
    {
        // Legacy preserved verbatim: the 16-bit Data Register lived here as a
        // commented-out property; the host adapter routes all data accesses
        // through the controller's WriteSCSIData/ReadSCSIData helpers so
        // there is nothing to keep on the host-side register file.
        //public ushort DataRegister { get; set; }



        /// <summary>
        /// Interface Control Register
        /// 16 bits (read/write).
        /// </summary>
        public Sun2SCSICommandStatus icr { get; set; }

        /// <summary>
        /// DMA Address
        /// 32 bits (read/write)
        /// Since the Multibus addressing is only 20 bits, only the lower 20 bits of this register are actually used for the Multibus version.
        /// Similarly, the single-board version, with 24-bit addressing, uses 24 bits.
        /// </summary>
        public uint DmaAddress { get; set; }

        /// <summary>
        /// DMA Count
        /// 16 bits (read/write).
        /// </summary>
        public ushort DmaCount { get; internal set; }


        /// <summary>
        /// Status of the controller IRQ request.
        /// </summary>
        public bool IRQStatus { get; internal set; }


        /// <summary>
        /// Status of the controller DRQ request (Data request).
        /// </summary>
        public bool DRQStatus { get; internal set; }


        public Sun2SCSIHostRegisters()
        {
            Clear();
        }

        internal void Clear()
        {
            icr = 0;
            DmaAddress = 0;
            DmaCount = 0xFFFF;

            IRQStatus = false;
            DRQStatus = false;
        }

        internal void SetIcrHi(Sun2SCSICommandStatus newIcrHi)
        {
            // Clear the allowed write bits (in the high 8 bits)
            icr &= ~Sun2SCSICommandStatus.MASK_WRITE_ALLOWED_HI;

            // or in the status of the allowed write bits
            icr |= newIcrHi;
        }


        internal void SetIcrLo(Sun2SCSICommandStatus newIcrLo)
        {
            // Clear the allowed write bits (in the lo 8 bits)
            icr &= ~Sun2SCSICommandStatus.MASK_WRITE_ALLOWED_LO;

            // or in the status of the allowed write bits
            icr |= newIcrLo;
        }
    }
}
