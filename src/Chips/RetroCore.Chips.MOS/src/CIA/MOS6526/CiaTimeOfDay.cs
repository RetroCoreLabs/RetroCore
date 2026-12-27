//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;

//  Implementation of the TimeOfDay part of the CIA.
//
//  Reference behaviour (validated against the MOS 6526 datasheet and the
//  schepers/MJK CIA notes):
//   - The TOD is a BCD up-counter: tenths (0..9), seconds/minutes (BCD 00..59),
//     hours (BCD 1..12 with bit 7 = PM). It is clocked by the TOD pin, fed with
//     the 50 or 60 Hz of the mains (SetPinRate). CRA bit 7 says whether five or
//     six of those pulses make a tenth: with the wrong setting the clock runs
//     slow or fast. A machine that does not give a pin rate gets a tenth every
//     fixed number of φ2 clocks (SetCyclesPerTenth), whatever CRA bit 7 says.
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

        // The TOD pin: φ2 clocks a second and pulses a second; 0 pulses = no pin rate given.
        uint pinClockRate;
        uint pinRate;
        uint pinPhase;
        int pulses;          // pulses counted towards the next tenth
        bool fiftyHertz;     // CRA bit 7

        readonly CiaInterrupt interrupts;

        bool stopped;        // clock halted (set by writing HOURS, cleared by writing TENTHS)
        bool latched;        // read-latch armed (set by reading HOURS, cleared by reading TENTHS)

        TodRegs tod;
        TodRegs latch;
        TodRegs alarm;

        /// <summary>Creates the clock.</summary>
        /// <param name="interrupts">Where the alarm interrupt goes.</param>
        public TimeOfDay(CiaInterrupt interrupts)
        {
            this.interrupts = interrupts;
            Reset();
        }

        internal void Reset()
        {
            divider = 0;
            pinPhase = 0;
            pulses = 0;
            stopped = true;     // TOD is halted at power-on until TENTHS is written
            latched = false;

            // Power-on time is 1:00.0 AM, matching the legacy "1 hr at reset".
            tod = new TodRegs { tenths = 0, seconds = 0x00, minutes = 0x00, hours = 0x01 };
            latch = tod;
            // The alarm is all zeros, a time the clock never shows by itself (the hammerfist0 and
            // powerup programs of the C64 test programs check this).
            alarm = new TodRegs { tenths = 0, seconds = 0x00, minutes = 0x00, hours = 0x00 };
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

        /// <summary>
        /// Set how the TOD pin is fed.
        /// </summary>
        /// <param name="clockRate">φ2 clocks a second.</param>
        /// <param name="pulseRate">Pulses a second on the TOD pin, 50 or 60.</param>
        internal void SetPinRate(uint clockRate, uint pulseRate)
        {
            pinClockRate = clockRate;
            pinRate = pulseRate;
        }

        /// <summary>
        /// Writes a register of the clock or of the alarm. The two are compared all the time, so a
        /// write that makes them equal raises the alarm interrupt at once.
        /// </summary>
        /// <param name="value">Value written.</param>
        /// <param name="setAlarm">True to write the alarm (CRB bit 7).</param>
        /// <param name="register">Register written.</param>
        internal void SetTod(byte value, bool setAlarm, TimeOfDayRegister register)
        {
            TodRegs oldTime = tod;
            TodRegs oldAlarm = alarm;
            WriteTod(value, setAlarm, register);
            if (!SameTime(oldTime, tod) || !SameTime(oldAlarm, alarm))
            {
                CompareAlarm();
            }
        }

        private static bool SameTime(in TodRegs a, in TodRegs b)
        {
            return a.tenths == b.tenths && a.seconds == b.seconds && a.minutes == b.minutes && a.hours == b.hours;
        }

        private void CompareAlarm()
        {
            if (SameTime(tod, alarm))
            {
                interrupts.Request(CiaInterruptSource.Alarm);
            }
        }

        private void WriteTod(byte value, bool setAlarm, TimeOfDayRegister register)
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
                    // The clock does not start again until the tenths register is written. The
                    // pulse counter stands at zero while it is stopped.
                    if (stopped)
                    {
                        pulses = 0;
                        stopped = false;
                    }
                    break;
                case TimeOfDayRegister.Seconds:
                    tod.seconds = (byte)(value & 0x7F);
                    break;
                case TimeOfDayRegister.Minutes:
                    tod.minutes = (byte)(value & 0x7F);
                    break;
                case TimeOfDayRegister.Hours:
                    tod.hours = (byte)(value & 0x9F);
                    // Writing 12 to the clock, not to the alarm, turns the AM/PM flag over. Not in
                    // the datasheet; the ampmtest program of the C64 test collection checks it.
                    if ((value & 0x1F) == 0x12)
                    {
                        tod.hours ^= 0x80;
                    }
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
                    if (!latched)
                    {
                        latch = tod;
                        latched = true;
                    }
                    return latch.hours;

                default:
                    return 0x00; // should never happen
            }
        }

        /// <summary>The value a read would give, without latching or releasing anything.</summary>
        /// <param name="register">Register to look at.</param>
        /// <returns>The register value.</returns>
        internal byte PeekTod(TimeOfDayRegister register)
        {
            TodRegs shown = latched ? latch : tod;
            return register switch
            {
                TimeOfDayRegister.Tenths => shown.tenths,
                TimeOfDayRegister.Seconds => shown.seconds,
                TimeOfDayRegister.Minutes => shown.minutes,
                _ => shown.hours
            };
        }

        /// <summary>
        /// How many of the next clocks only count towards the next pulse or tenth.
        /// </summary>
        /// <returns>The clocks <see cref="Skip"/> can take the place of.</returns>
        internal long ClocksUntilWork()
        {
            if (pinRate != 0)
            {
                return pinPhase >= pinClockRate ? 0 : (pinClockRate - pinPhase - 1) / pinRate;
            }
            return stopped ? IWakeableDevice.NoWorkUntilWoken : divider >= cyclesPerTenth ? 0 : cyclesPerTenth - divider - 1;
        }

        /// <summary>Does what so many clocks do, no more than <see cref="ClocksUntilWork"/> says.</summary>
        /// <param name="clocks">The number of clocks.</param>
        internal void Skip(long clocks)
        {
            if (pinRate != 0)
            {
                pinPhase += (uint)(clocks * pinRate);
            }
            else if (!stopped)
            {
                divider += (uint)clocks;
            }
        }

        /// <summary>
        /// Advance the TOD by one φ2 cycle. Every tenth of a second the time moves on, with BCD
        /// carry into seconds, minutes and hours, and is compared with the alarm.
        /// </summary>
        internal void tick_timer()
        {
            if (pinRate != 0)
            {
                pinPhase += pinRate;
                if (pinPhase < pinClockRate)
                {
                    return;
                }
                pinPhase -= pinClockRate;
                if (stopped)
                {
                    return;
                }
                if (pulses != (fiftyHertz ? 4 : 5))
                {
                    // The counter has six states, so it finds its way back when CRA bit 7 changes.
                    pulses = pulses == 5 ? 0 : pulses + 1;
                    return;
                }
                pulses = 0;
            }
            else
            {
                if (stopped)
                {
                    return;
                }
                divider++;
                if (divider < cyclesPerTenth)
                {
                    return;
                }
                divider = 0;
            }

            IncrementBcd();
            CompareAlarm();
        }

        /// <summary>
        /// BCD increment of the running time-of-day with carry chain
        /// tenths → seconds → minutes → hours.
        /// </summary>
        private void IncrementBcd()
        {
            // Each digit is a counter of its own that is only compared with its last value: one that
            // was written with a value past it counts on until it wraps.
            tod.tenths = (byte)((tod.tenths + 1) & 0x0F);
            if (tod.tenths != 10)
            {
                return;
            }
            tod.tenths = 0;

            tod.seconds = BcdInc60(tod.seconds, out bool secCarry);
            if (!secCarry)
            {
                return;
            }

            tod.minutes = BcdInc60(tod.minutes, out bool minCarry);
            if (minCarry)
            {
                IncrementHours();
            }
        }

        /// <summary>
        /// BCD increment of a 00..59 register. Sets <paramref name="carry"/> when it
        /// wraps from 59 back to 00.
        /// </summary>
        private static byte BcdInc60(byte value, out bool carry)
        {
            int low = ((value & 0x0F) + 1) & 0x0F;
            int high = (value >> 4) & 0x07;
            carry = false;
            if (low == 10)
            {
                low = 0;
                high = (high + 1) & 0x07;
                if (high == 6)
                {
                    high = 0;
                    carry = true;
                }
            }
            return (byte)((high << 4) | low);
        }

        /// <summary>
        /// Increment the hours register (BCD 1..12, bit 7 = PM). The AM/PM flag
        /// toggles on the 11→12 transition; 12 wraps back to 1.
        /// </summary>
        private void IncrementHours()
        {
            int flag = tod.hours & 0x80;
            int high = (tod.hours >> 4) & 0x01;
            int low = tod.hours & 0x0F;
            if ((high == 1 && low == 2) || (high == 0 && low == 9))
            {
                // 12 -> 01 and 09 -> 10.
                low = high;
                high ^= 1;
            }
            else
            {
                low = (low + 1) & 0x0F;
                if (high == 1 && low == 2)
                {
                    flag ^= 0x80;
                }
            }
            tod.hours = (byte)(flag | (high << 4) | low);
        }

        /// <summary>
        /// Takes the CRA bit 7 TOD input-frequency selection (0 = 60 Hz, 1 = 50 Hz).
        /// </summary>
        /// <param name="timerA_control_register">Current CRA value.</param>
        internal void SetClockRate(byte timerA_control_register)
        {
            fiftyHertz = (timerA_control_register & 0x80) != 0;
        }
    }
}
