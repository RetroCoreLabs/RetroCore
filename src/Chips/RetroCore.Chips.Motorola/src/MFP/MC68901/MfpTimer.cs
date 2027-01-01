//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc68901.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, AJR
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// counter timer state
    /// </summary>
    public class MfpTimer
    {
        /// <summary>Raised when the timer output line toggles (square wave on TAO/TBO/TCO/TDO).</summary>
        public event TimerOutput? OnTimerOutput;

        /// <summary>Raised once per terminal count when the timer reloads from <c>tdr</c> (timer interrupt source).</summary>
        public event TimerElapsed? OnTimerElapsed;

        #region Registers
        /// <summary>
        /// Timer Control Register
        /// </summary>
        internal TCR_STATE tcr { get; set; }

        /// <summary>
        /// Timer Data Register
        /// </summary>
        internal byte tdr { get; set; }

        /// <summary>
        /// Timer Main Counter
        /// </summary>
        internal byte tmc { get; set; }
        /// <summary>
        /// Timer In Latch
        /// </summary>
        internal bool in_latch { get; set; }

        /// <summary>
        /// Timer OUT Latch
        /// </summary>
        internal bool out_latch { get; set; }

        bool isEnabled = false;

        /// <summary>
        /// Prescaler counter - counts clock ticks before decrementing main counter
        /// </summary>
        int prescalerCount;

        /// <summary>
        /// Current prescaler divisor value
        /// </summary>
        int currentDivisor;

        MfpTimerName timerName;

        #endregion Registers

        /// <summary>Construct a timer for the given channel name.</summary>
        /// <param name="name">Timer channel — A, B, C, or D.</param>
        public MfpTimer(MfpTimerName name)
        {
            timerName = name;
        }

        internal void SetEnable(bool enable)
        {
            isEnabled = enable;
        }

        // The clocks up to and including the next one on which the counter runs out; long.MaxValue while
        // the timer does not count on its clock.
        internal long ClocksUntilTimeout()
        {
            if (!isEnabled || currentDivisor <= 0) return long.MaxValue;

            // A counter of 0 counts 256 times (see timer_count).
            int counts = tmc == 0 ? 256 : tmc;
            return Math.Max(1, currentDivisor - prescalerCount) + (long)(counts - 1) * currentDivisor;
        }

        // Takes clocks on which the counter does not run out: fewer than ClocksUntilTimeout.
        internal void SkipClocks(long clocks)
        {
            if (!isEnabled || currentDivisor <= 0) return;
            long prescaled = prescalerCount + clocks;
            tmc -= (byte)(prescaled / currentDivisor);
            prescalerCount = (int)(prescaled % currentDivisor);
        }

        // timers
        //emu_timer* timer[4]{ get; set; }           // counter timers
        internal void Tick()
        {
            if (isEnabled && currentDivisor > 0)
            {
                prescalerCount++;
                if (prescalerCount >= currentDivisor)
                {
                    prescalerCount = 0;
                    timer_count();
                }
            }
        }

        /// <summary>
        /// Direct count for event count mode. Bypasses prescaler and isEnabled check.
        /// Each call = one count decrement. Used by TimerInput() for TCR_TIMER_EVENT mode.
        /// Matches MAME mc68901.cpp: timer_count() called directly on active edge in event mode.
        /// </summary>
        internal void TickEventCount()
        {
            timer_count();
        }


        // Callback from timer to update the output
        // Check for 1 BEFORE the decrement: when the counter stands at 01, the NEXT count pulse reloads it from the
        // data register, makes the time-out (interrupt) and toggles the output pin. MC68901 data sheet, Motorola,
        // January 1984, section 5.1.1, page 5-1. Loaded with 01 it times out on every count pulse, loaded with 00 on
        // every 256th (page 5-2).
        // Counter sequence: N → N-1 → ... → 2 → 1 → (reload+interrupt) → N → ...
        // Data register 0 means 256 (uint8 underflow: 0-1 = 255).
        void timer_count()
        {
            if (tmc == 0x01)
            {
                // Toggle the output
                out_latch = !out_latch;

                // Raise the timer output event
                if (OnTimerOutput != null)
                    OnTimerOutput(timerName, out_latch);

                // Trigger timer elapsed event for interrupt generation
                if (OnTimerElapsed != null)
                    OnTimerElapsed(timerName);

                // Reload counter from data register
                tmc = tdr;

            }
            else
            {
                tmc--;
            }
        }


        /// <summary>Prescaler divisor table indexed by the low 3 bits of the timer control register (mode 0 = stopped).</summary>
        public static readonly int[] PRESCALER = { 0, 4, 10, 16, 50, 64, 100, 200 };

        internal void SetControlRegister(byte value)
        {
            // Only Timer A and B support the reset bit (bit 4) - it's WRITE-ONLY
            // Timer C and D only have 3-bit control registers
            bool hasResetBit = (timerName == MfpTimerName.A || timerName == MfpTimerName.B) &&
                               (value & 0x10) != 0;

            // The reset bit (timers A and B only) forces the output line TAO or TBO low, and nothing more: "Timer's A
            // and B output lines (TAO and TBO) may be forced low at any time by writing a one to the reset location in
            // TACR and TBCR" (MC68901 data sheet, Motorola, January 1984, Figure 5-3, page 5-5). The main counter is not
            // loaded: it is loaded only by a write to the data register of a stopped timer and when it counts
            // through 01 (section 5.2.1, page 5-5), and a stopped timer keeps it ("The contents of the timer's main
            // counter is not affected", page 5-6).
            if (hasResetBit)
            {
                out_latch = false;
                if (OnTimerOutput != null)
                    OnTimerOutput(timerName, false);
            }

            // Store only the readable portion (mask out reset bit - it's write-only)
            // Timer A/B: bits 0-3 are readable (0x0F), bit 4 is write-only
            // Timer C/D: bits 0-2 are readable (0x07)
            byte readableMask = (timerName == MfpTimerName.A || timerName == MfpTimerName.B) ? (byte)0x0F : (byte)0x07;
            tcr = (TCR_STATE)(value & readableMask);

            // Get prescaler mode (bits 0-2 for all timers, bit 3 for Timer A/B pulse modes)
            byte mode = (byte)(value & 0x0F);

            switch (mode)
            {
                case 0x00:  // Stopped
                    SetEnable(false);
                    currentDivisor = 0;
                    break;

                case 0x01:  // Delay mode /4
                case 0x02:  // Delay mode /10
                case 0x03:  // Delay mode /16
                case 0x04:  // Delay mode /50
                case 0x05:  // Delay mode /64
                case 0x06:  // Delay mode /100
                case 0x07:  // Delay mode /200
                    currentDivisor = PRESCALER[mode & 0x07];
                    prescalerCount = 0;
                    SetEnable(true);
                    break;

                case 0x08:  // Event count mode (Timer A/B only)
                    SetEnable(false);
                    currentDivisor = 0;
                    break;

                case 0x09:  // Pulse width /4
                case 0x0A:  // Pulse width /10
                case 0x0B:  // Pulse width /16
                case 0x0C:  // Pulse width /50
                case 0x0D:  // Pulse width /64
                case 0x0E:  // Pulse width /100
                case 0x0F:  // Pulse width /200
                            // Pulse width mode - timer disabled until input matches active edge
                    currentDivisor = PRESCALER[mode & 0x07];
                    prescalerCount = 0;
                    SetEnable(false);
                    break;

                default:
                    break;
            }
        }

        internal void SetDataRegister(byte data)
        {
            tdr = data;
            // "If the timer is stopped, data is loaded simultaneously into both the timer data register and the main
            // counter." Otherwise the counter takes the value when it counts through 01 (MC68901 data sheet, January 1984,
            // section 5.2.1, page 5-5), in the event count mode too. In a pulse width mode the timer is stopped while
            // its input is not active (section 5.1.2, page 5-2), and a program sets the counter for the next pulse then
            // (page 5-3).
            bool pulseWidth = tcr > TCR_STATE.TCR_TIMER_EVENT;
            if (tcr == 0 || (pulseWidth && !isEnabled))
            {
                tmc = tdr;
            }
        }

        // Power-on: the data register and the main counter start at 0 (the data sheet gives no value), the rest as
        // after a reset. The output starts low without an event: before power-on the pin had no level to change from.
        internal void Clear()
        {
            tmc = 0;
            tdr = 0;
            Reset();
            out_latch = false;
        }

        // The RESET pin, first half: the timer is stopped and the control register is cleared. The data register is
        // one of the registers a reset does not clear (MC68901 data sheet, Motorola, January 1984, section 2.2.3,
        // page 2-8), and the main counter, which is what a read of the data register gives (section 5.2.1, page 5-5),
        // is not changed by stopping the timer (page 5-6). The output pin is the second half, DriveOutputLowAtReset:
        // the chip calls it when all its registers have their reset values, so that a listener never sees a chip
        // that is half reset.
        internal void Reset()
        {
            tcr = 0;
            isEnabled = false;
            in_latch = false;
            prescalerCount = 0;
            currentDivisor = 0;
        }

        // The RESET pin, second half: "the timer outputs are driven low" (MC68901 data sheet, Motorola, January 1984,
        // section 2.2.3, page 2-8); "a device reset forces all timer outputs low" (section 2.1.6.3, page 2-4, which
        // names the four pins TAO, TBO, TCO and TDO). An output that was high goes low, and the listeners are told as
        // for every other change of the pin; an output that was already low does not change, so nothing is told.
        internal void DriveOutputLowAtReset()
        {
            if (!out_latch)
            {
                return;
            }

            out_latch = false;
            if (OnTimerOutput != null)
                OnTimerOutput(timerName, false);
        }
    }
}
