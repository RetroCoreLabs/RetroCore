//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x
{
    // The timer TMR0, the watchdog, the prescaler they share, and sleep.
    public partial class Pic16C5xCpu
    {
        // The watchdog runs out after 18 ms, typical; 9 to 30 ms are allowed (DS30453D, Table 12-3, page 77).
        // It has an oscillator of its own. The CPU does not know how fast it is clocked, so the time is given in
        // instruction cycles, right for the 4 MHz of the data sheet's example, where a cycle is 1 us (page 49).
        private const int WatchdogPeriodCycles = 18000;

        // The write itself and the two cycles after it (DS30453D, Figure 8-3, page 38).
        private const int TimerHoldAfterWrite = 3;

        /// <summary>
        /// Sets the level of the clock pin of the timer: T0CKI on the CMOS parts, RTCC on the NMOS ones.
        /// </summary>
        /// <remarks>
        /// The timer counts the edges at the end of the next instruction. How short a pulse may be is not
        /// checked. An NMOS part can be ordered with a timer that counts instruction cycles instead (DS33013A,
        /// page 4-37); that is not modelled.
        /// </remarks>
        /// <param name="level">
        /// 0 for low, anything else for high.
        /// </param>
        public void SetT0CKI(int level)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            bool high = level != 0;
            if (high == s.ClockPinHigh) return;
            s.ClockPinHigh = high;
            // The timer takes the pin in at Q2 and Q4 (DS30453D, 8.1.1, page 39), and there is no Q in sleep.
            if (s.stopMode != StopMode.NONE || (s.OPTION & OptionBits.T0CS) == 0) return;
            bool countsFalling = (s.OPTION & OptionBits.T0SE) != 0;
            if (high != countsFalling) s.ClockPinEdges++;
        }

        /// <summary>
        /// CLRWDT and the first half of SLEEP: clears the watchdog, and the prescaler if the watchdog has it
        /// (DS30453D, pages 53 and 58).
        /// </summary>
        internal void ClearWatchdog()
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            s.WatchdogCycles = 0;
            if ((s.OPTION & OptionBits.PSA) != 0) s.Prescaler = 0;
        }

        private static void WriteTimer(ref CpuStatePic16C5x s, byte value)
        {
            s.TMR0 = value;
            // An edge that comes together with the write is lost (DS33013A, page 4-38).
            s.ClockPinEdges = 0;
            s.TimerHoldCycles = TimerHoldAfterWrite;
            // DS30453D, 8.2, page 40.
            if ((s.OPTION & OptionBits.PSA) == 0) s.Prescaler = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RunTimers(ref CpuStatePic16C5x s, int cycles)
        {
            int clocks;
            if ((s.OPTION & OptionBits.T0CS) != 0)
            {
                // Whether an edge in the two cycles after a write is lost is not documented. Here it counts.
                clocks = s.ClockPinEdges;
                s.ClockPinEdges = 0;
                s.TimerHoldCycles = 0;
            }
            else
            {
                int held = s.TimerHoldCycles < cycles ? s.TimerHoldCycles : cycles;
                s.TimerHoldCycles -= held;
                clocks = cycles - held;
            }
            if (clocks != 0) CountTimer(ref s, clocks);
            if ((s.CONFIG & ConfigBits.WDTE) != 0) RunWatchdog(ref s, cycles);
        }

        private static void CountTimer(ref CpuStatePic16C5x s, int clocks)
        {
            if ((s.OPTION & OptionBits.PSA) != 0)
            {
                s.TMR0 = (byte)(s.TMR0 + clocks);
                return;
            }
            // PS chooses one bit of the 8-bit counter, and the timer counts each time that bit falls: every 2
            // clocks for bit 0, every 256 for bit 7 (DS30453D, Figure 8-6, page 41, and page 30).
            int shift = (int)(s.OPTION & OptionBits.PS) + 1;
            int count = s.Prescaler + clocks;
            s.TMR0 = (byte)(s.TMR0 + (count >> shift) - (s.Prescaler >> shift));
            s.Prescaler = (byte)count;
        }

        private void RunWatchdog(ref CpuStatePic16C5x s, int cycles)
        {
            s.WatchdogCycles += cycles;
            if (s.WatchdogCycles < WatchdogPeriodCycles) return;
            s.WatchdogCycles -= WatchdogPeriodCycles;
            if ((s.OPTION & OptionBits.PSA) != 0)
            {
                // The same bit as for the timer, but here its rise counts: after 1 period for bit 0, after 128
                // for bit 7 (DS30453D, Figure 9-1, page 46, and page 30).
                s.Prescaler++;
                if (((s.Prescaler >> (int)(s.OPTION & OptionBits.PS)) & 1) == 0) return;
            }
            _regs.SetWatchdogResetState();
            // The program starts anew, so the calls it was in are gone.
            CallStack?.Clear();
            TellAllPinsAreInputs();
        }

        // The oscillator stands still and the timer with it; only the watchdog runs on, and ends the sleep with a
        // reset (DS30453D, 9.3, page 47).
        private int SleepOneCycle(ref CpuStatePic16C5x s)
        {
            if ((s.CONFIG & ConfigBits.WDTE) != 0) RunWatchdog(ref s, 1);
            AccountCycles(1);
            return 1;
        }
    }
}
