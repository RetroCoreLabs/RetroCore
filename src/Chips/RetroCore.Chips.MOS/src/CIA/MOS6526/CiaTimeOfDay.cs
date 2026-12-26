//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

//  Implementation of the TimeOfDay part of the CIA.
//
//  Reference behaviour (validated against the MOS 6526 datasheet and the
//  schepers/MJK CIA notes):
//   - The TOD is a BCD up-counter: tenths (0..9), seconds/minutes (BCD 00..59),
//     hours (BCD 1..12 with bit 7 = PM). On real silicon it is clocked by the
//     external TOD pin fed at 50/60 Hz; here it is derived from the φ2 tick at a
//     fixed ten tenths per second (settable via SetCyclesPerTenth), which yields
//     the same observable register behaviour.
//   - Writing the HOURS register stops the clock; it restarts only when the
//     TENTHS register is written (datasheet).
//   - Reading the HOURS register latches all four registers; the latch is
//     released only when the TENTHS register is read. Reads of seconds/minutes
//     while latched return the latched value.
//   - With CRB bit 7 set, TOD register writes target the ALARM registers; an
//     alarm match raises ICR bit 2.
//
// See also http://www.unusedino.de/ec64/technical/project64/mapping_c64.html
namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// Selects which of the four time-of-day clock registers a read/write targets.
    /// </summary>
    public enum TimeOfDayRegister
    {
        /// <summary>Tenths-of-seconds register (TOD10TH, $08).</summary>
        Tenths,

        /// <summary>Seconds register (TODSEC, $09).</summary>
        Seconds,

        /// <summary>Minutes register (TODMIN, $0A).</summary>
        Minutes,

        /// <summary>Hours register with AM/PM flag (TODHR, $0B).</summary>
        Hours
    }

    /// <summary>
    /// One snapshot of the BCD time-of-day registers (used for both the live clock,
    /// the read-latch, and the alarm).
    /// </summary>
    internal struct TodRegs
    {
        public byte tenths;   // 0..9
        public byte seconds;  // BCD 00..59
        public byte minutes;  // BCD 00..59
        public byte hours;    // BCD 1..12 (low bits), bit 7 = PM
    }

    internal class TimeOfDay
    {
        // φ2 cycles per tenth-of-a-second. Default assumes a 1 MHz CIA clock
        // (1_000_000 / 10). A machine may override via SetCyclesPerTenth.
        uint cyclesPerTenth = 100000;
        uint divider;

        bool stopped;        // clock halted (set by writing HOURS, cleared by writing TENTHS)
        bool latched;        // read-latch armed (set by reading HOURS, cleared by reading TENTHS)
        bool pendingIrq;     // alarm match pending (ICR bit 2)

        TodRegs tod;
        TodRegs latch;
        TodRegs alarm;

        public TimeOfDay()
        {
            Reset();
        }

        internal void Reset()
        {
            divider = 0;
            stopped = true;     // TOD is halted at power-on until TENTHS is written
            latched = false;
            pendingIrq = false;

            // Power-on time is 1:00.0 AM, matching the legacy "1 hr at reset".
            tod = new TodRegs { tenths = 0, seconds = 0x00, minutes = 0x00, hours = 0x01 };
            latch = tod;
            alarm = new TodRegs { tenths = 0, seconds = 0x00, minutes = 0x00, hours = 0x01 };
        }

        /// <summary>
        /// Set the number of φ2 cycles that make up one tenth of a second
        /// (typically the CIA clock in Hz divided by ten).
        /// </summary>
        /// <param name="cycles">φ2 cycles per tenth-of-a-second (must be &gt; 0).</param>
        internal void SetCyclesPerTenth(uint cycles)
        {
            if (cycles > 0) cyclesPerTenth = cycles;
        }

        internal void SetTod(byte value, bool setAlarm, TimeOfDayRegister register)
        {
            // CRB bit 7 routes register writes to the ALARM set instead of the clock.
            if (setAlarm)
            {
                switch (register)
                {
                    case TimeOfDayRegister.Tenths: alarm.tenths = (byte)(value & 0x0F); break;
                    case TimeOfDayRegister.Seconds: alarm.seconds = (byte)(value & 0x7F); break;
                    case TimeOfDayRegister.Minutes: alarm.minutes = (byte)(value & 0x7F); break;
                    case TimeOfDayRegister.Hours: alarm.hours = (byte)(value & 0x9F); break;
                }
                return;
            }

            switch (register)
            {
                case TimeOfDayRegister.Tenths:
                    tod.tenths = (byte)(value & 0x0F);
                    // The clock does not start again until the tenths register is written.
                    stopped = false;
                    break;
                case TimeOfDayRegister.Seconds:
                    tod.seconds = (byte)(value & 0x7F);
                    break;
                case TimeOfDayRegister.Minutes:
                    tod.minutes = (byte)(value & 0x7F);
                    break;
                case TimeOfDayRegister.Hours:
                    tod.hours = (byte)(value & 0x9F);
                    // Writing the hours register stops the clock.
                    stopped = true;
                    break;
            }
        }

        internal byte ReadTod(TimeOfDayRegister register)
        {
            switch (register)
            {
                case TimeOfDayRegister.Tenths:
                    if (latched)
                    {
                        // Reading the tenths register releases the read-latch.
                        latched = false;
                        return latch.tenths;
                    }
                    return tod.tenths;

                case TimeOfDayRegister.Seconds:
                    return latched ? latch.seconds : tod.seconds;

                case TimeOfDayRegister.Minutes:
                    return latched ? latch.minutes : tod.minutes;

                case TimeOfDayRegister.Hours:
                    // Reading the hours register latches the whole time until the
                    // tenths register is read.
                    latch = tod;
                    latched = true;
                    return latch.hours;

                default:
                    return 0x00; // should never happen
            }
        }

        // IRQ flags
        internal bool IrqRequest()
        {
            return pendingIrq;
        }

        internal void ClearIrqRequest()
        {
            pendingIrq = false;
        }

        /// <summary>
        /// Advance the TOD by one φ2 cycle. Every <c>cyclesPerTenth</c> cycles the
        /// tenths register increments with full BCD carry into seconds, minutes and
        /// hours, and an alarm match raises the pending interrupt.
        /// </summary>
        internal void tick_timer()
        {
            if (stopped) return;

            divider++;
            if (divider < cyclesPerTenth) return;
            divider = 0;

            IncrementBcd();

            // Alarm compare: every TOD tick, when the running time equals the alarm
            // registers, raise the alarm interrupt (ICR bit 2).
            if (tod.tenths == alarm.tenths &&
                tod.seconds == alarm.seconds &&
                tod.minutes == alarm.minutes &&
                tod.hours == alarm.hours)
            {
                pendingIrq = true;
            }
        }

        /// <summary>
        /// BCD increment of the running time-of-day with carry chain
        /// tenths → seconds → minutes → hours.
        /// </summary>
        private void IncrementBcd()
        {
            // Tenths: plain 0..9 decimal (not BCD-packed — single nibble).
            tod.tenths++;
            if (tod.tenths < 10) return;
            tod.tenths = 0;

            tod.seconds = BcdInc60(tod.seconds, out bool secCarry);
            if (!secCarry) return;

            tod.minutes = BcdInc60(tod.minutes, out bool minCarry);
            if (!minCarry) return;

            IncrementHours();
        }

        /// <summary>
        /// BCD increment of a 00..59 register. Sets <paramref name="carry"/> when it
        /// wraps from 59 back to 00.
        /// </summary>
        private static byte BcdInc60(byte value, out bool carry)
        {
            byte lo = (byte)(value & 0x0F);
            byte hi = (byte)((value >> 4) & 0x0F);

            lo++;
            if (lo > 9)
            {
                lo = 0;
                hi++;
            }
            if (hi > 5)
            {
                hi = 0;
                lo = 0;
                carry = true;
            }
            else
            {
                carry = false;
            }
            return (byte)((hi << 4) | lo);
        }

        /// <summary>
        /// Increment the hours register (BCD 1..12, bit 7 = PM). The AM/PM flag
        /// toggles on the 11→12 transition; 12 wraps back to 1.
        /// </summary>
        private void IncrementHours()
        {
            byte ampm = (byte)(tod.hours & 0x80);
            byte hr = (byte)(tod.hours & 0x1F);

            if (hr == 0x11)
            {
                // 11 -> 12: toggle the AM/PM flag.
                ampm ^= 0x80;
                hr = 0x12;
            }
            else if (hr == 0x12)
            {
                // 12 -> 1.
                hr = 0x01;
            }
            else
            {
                // BCD increment of the 1..9 / 10..11 range.
                byte lo = (byte)(hr & 0x0F);
                byte hi = (byte)((hr >> 4) & 0x0F);
                lo++;
                if (lo > 9)
                {
                    lo = 0;
                    hi++;
                }
                hr = (byte)((hi << 4) | lo);
            }

            tod.hours = (byte)(ampm | hr);
        }

        /// <summary>
        /// Records the CRA bit 7 TOD input-frequency selection (0 = 60 Hz, 1 = 50 Hz).
        /// The tenths rate is derived from φ2 here, so the selection does not change
        /// the divisor; it is kept for completeness should a machine later drive a
        /// real 50/60 Hz TOD pin.
        /// </summary>
        /// <param name="timerA_control_register">Current CRA value.</param>
        internal void SetClockRate(byte timerA_control_register)
        {
            // Bit 7: Real Time Clock, 0 = 60 Hz, 1 = 50 Hz.
            // No divisor change in the φ2-derived model (see remarks above).
        }
    }
}
