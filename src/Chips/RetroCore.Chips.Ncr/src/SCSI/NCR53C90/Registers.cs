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

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Register state for the NCR 53C90 SCSI controller.
    /// </summary>
    /// <remarks>
    /// Variable names match MAME ncr53c90_device members for easy cross-reference.
    /// </remarks>
    public class Registers
    {
        // Timer state (replaces MAME emu_timer *tm)

        /// <summary>True when the chip timer is armed.</summary>
        public bool TimerEnabled;

        /// <summary>Remaining timer ticks before the next state-machine step.</summary>
        public int TimerTicks;

        /// <summary>
        /// Enable timer ticks to trigger state machine handling
        /// </summary>
        /// <param name="ticks">Number of ticks to wait before firing.</param>
        public void AdjustTimer(int ticks)
        {
            TimerEnabled = true;
            TimerTicks = ticks;
        }

        #region Two-deep command buffer (MAME: command[2], command_pos)

        /// <summary>
        /// Two-deep command buffer — commands can be queued
        /// </summary>
        internal byte[] command = new byte[2];

        /// <summary>
        /// Number of commands in the buffer
        /// </summary>
        internal int command_pos;

        #endregion Command buffer

        #region Config registers

        /// <summary>
        /// Configuration 1 register (MAME: config)
        /// </summary>
        public byte config;

        /// <summary>
        /// Configuration 2 register — 53C90A and later (MAME: config2)
        /// </summary>
        public byte config2;

        /// <summary>
        /// Configuration 3 register — 53C94 and later (MAME: config3)
        /// </summary>
        public byte config3;

        #endregion Config registers

        #region Status and interrupt

        /// <summary>
        /// Status register (MAME: status)
        /// </summary>
        public byte status;

        /// <summary>
        /// Interrupt status register (MAME: istatus)
        /// </summary>
        public byte istatus;

        #endregion Status and interrupt

        #region Transfer count

        /// <summary>
        /// Transfer count latch — written by software (MAME: tcount)
        /// </summary>
        public uint tcount;

        /// <summary>
        /// Transfer counter — active decrementing counter (MAME: tcounter)
        /// </summary>
        public uint tcounter;

        /// <summary>
        /// Transfer counter mask — 0xFFFF for 53C90/90A, 0xFFFFFF for 53CF94 with S2FE (MAME: tcounter_mask)
        /// </summary>
        public uint tcounter_mask;

        #endregion Transfer count

        #region Clock and sync

        /// <summary>
        /// Clock conversion factor (MAME: clock_conv)
        /// </summary>
        public byte clock_conv;

        /// <summary>
        /// Synchronous transfer offset (MAME: sync_offset)
        /// </summary>
        public byte sync_offset;

        /// <summary>
        /// Synchronous transfer period (MAME: sync_period)
        /// </summary>
        public byte sync_period;

        #endregion Clock and sync

        #region Bus ID and timeout

        /// <summary>
        /// Destination bus ID for selection (MAME: bus_id)
        /// </summary>
        public byte bus_id;

        /// <summary>
        /// Select/Reselect timeout value (MAME: select_timeout)
        /// </summary>
        public byte select_timeout;

        #endregion Bus ID and timeout

        #region Sequence step

        /// <summary>
        /// Sequence step counter (MAME: seq)
        /// </summary>
        public byte seq;

        #endregion Sequence step

        #region FIFO (MAME: fifo[16], fifo_pos)

        /// <summary>
        /// 16-byte FIFO buffer
        /// </summary>
        internal byte[] fifo = new byte[16];

        /// <summary>
        /// Current FIFO position (count of bytes in FIFO)
        /// </summary>
        internal int fifo_pos;

        /// <summary>
        /// Push a byte onto the FIFO. Does nothing if FIFO is full.
        /// </summary>
        internal void FifoPush(byte val)
        {
            if (fifo_pos != 16)
                fifo[fifo_pos++] = val;
        }

        /// <summary>
        /// Pop a byte from the FIFO front. Returns 0 if empty.
        /// Uses memmove-style shift like MAME.
        /// </summary>
        internal byte FifoPop()
        {
            byte r = fifo[0];
            if (fifo_pos > 0)
            {
                fifo_pos--;
                // Shift remaining bytes forward (memmove equivalent)
                for (int i = 0; i < fifo_pos; i++)
                    fifo[i] = fifo[i + 1];
            }
            return r;
        }

        #endregion FIFO

        #region State machine (MAME: mode, state, xfr_phase)

        /// <summary>
        /// Current chip mode (MAME: mode — MODE_D/MODE_T/MODE_I)
        /// </summary>
        internal ChipMode mode;

        /// <summary>
        /// Combined state: lower 8 bits = MainState, upper 8 bits = SubState shifted by SUB_SHIFT.
        /// Matches MAME's int state encoding.
        /// </summary>
        internal int state;

        /// <summary>
        /// Transfer phase — latched SCSI phase for transfer commands (MAME: xfr_phase)
        /// </summary>
        internal int xfr_phase;

        #endregion State machine

        #region DMA state (MAME: dma_dir, dma_command)

        /// <summary>
        /// Current DMA direction (MAME: dma_dir)
        /// </summary>
        internal DmaDirection dma_dir;

        /// <summary>
        /// True when current command has DMA bit set (MAME: dma_command)
        /// </summary>
        internal bool dma_command;

        #endregion DMA state

        #region Interrupt/DRQ output state

        /// <summary>
        /// Current IRQ output state (MAME: irq)
        /// </summary>
        internal bool irq;

        /// <summary>
        /// Current DRQ output state (MAME: drq)
        /// </summary>
        internal bool drq;

        #endregion Interrupt/DRQ output state

        #region Misc

        /// <summary>
        /// Test mode flag — can only be cleared by reset (MAME: test_mode)
        /// </summary>
        internal bool test_mode;

        /// <summary>
        /// Recursion guard for step() (MAME: stepping)
        /// </summary>
        internal int stepping;

        #endregion Misc

        #region State encoding helpers

        /// <summary>Mask for the main-state portion of the combined state value.</summary>
        public const int STATE_MASK = 0x00FF;

        /// <summary>Bit shift applied to the sub-state when packed into the combined state value.</summary>
        public const int SUB_SHIFT = 8;

        /// <summary>Mask for the sub-state portion of the combined state value.</summary>
        public const int SUB_MASK = 0xFF00;

        /// <summary>
        /// Get the main state from the combined state value
        /// </summary>
        public MainState GetMainState()
        {
            return (MainState)(state & STATE_MASK);
        }

        /// <summary>
        /// Get the sub-state from the combined state value
        /// </summary>
        public SubState GetSubState()
        {
            return (SubState)((state & SUB_MASK) >> SUB_SHIFT);
        }

        /// <summary>
        /// Set combined state from main + sub parts
        /// </summary>
        public void SetState(MainState main, SubState sub = SubState.NONE)
        {
            state = (int)main | ((int)sub << SUB_SHIFT);
        }

        /// <summary>
        /// Set sub-state, preserving the main state
        /// </summary>
        public void SetSubState(SubState sub)
        {
            state = (state & STATE_MASK) | ((int)sub << SUB_SHIFT);
        }

        /// <summary>
        /// Clear sub-state, preserving main state
        /// </summary>
        public void ClearSubState()
        {
            state = state & STATE_MASK;
        }

        /// <summary>
        /// Get the active state for switch dispatch (sub-state takes priority if set).
        /// </summary>
        /// <remarks>
        /// Matches MAME: state AND SUB_MASK ? state AND SUB_MASK : state AND STATE_MASK
        /// </remarks>
        public int GetActiveState()
        {
            int sub = state & SUB_MASK;
            return sub != 0 ? sub : (state & STATE_MASK);
        }

        #endregion State encoding helpers
    }
}
