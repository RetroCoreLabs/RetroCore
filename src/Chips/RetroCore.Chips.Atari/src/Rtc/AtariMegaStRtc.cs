//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Rtc
{
    /// <summary>Supplies the wall-clock time the RTC reports — injectable so tests can pin a fixed instant.</summary>
    /// <returns>The current local date and time.</returns>
    public delegate DateTime RtcTimeProvider();

    /// <summary>
    /// Ricoh RP5C15 real-time clock as fitted to the Atari Mega ST (and Mega STE).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Memory-mapped at <c>$FFFC21–$FFFC3F</c> on the odd bytes only — each
    /// register is a single 4-bit BCD digit on D0-D3 (the chip has no D4-D7), so
    /// consecutive digits sit two bytes apart and the even bytes in the window are
    /// not the RTC (they read open-bus <c>$FF</c>). TOS / EmuTOS read these digits
    /// at boot to seed the GEMDOS date and time.
    /// </para>
    /// <para>
    /// <b>Registers</b> (Ricoh RP/RF/RJ5C15 data sheet EK-086-9908, "Address mapping"). The chip has 16
    /// addresses. D, E and F are the mode, test and reset registers; 0 to C are two banks, chosen by
    /// bit 0 of the mode register. Bank 0 is the clock and calendar. Bank 1 has the clock output
    /// select, the adjust bit, the alarm (minute, hour, weekday, day), the 12/24-hour choice and the
    /// leap year counter. A bit that is not there reads 0. The test and reset registers are for writing
    /// only.
    /// </para>
    /// <para>
    /// <b>The time</b> is the host's. A write to a clock or calendar register is ignored, and so are the
    /// adjust bit, the timer enable bit (it is kept and read back, but the clock does not stop) and the
    /// two bits of the reset register that work on the dividers and the 1 Hz and 16 Hz pulses. The
    /// two-digit year counts from 1980, as TOS sets it. The leap year counter goes on with the host's
    /// year from the value written to it; 0 is a leap year. In the 12-hour system bit 1 of the 10-hour
    /// digit is 1 for p.m.; the data sheet does not say how that system counts the hours from noon and
    /// from midnight, and here both are 12.
    /// </para>
    /// <para>
    /// <b>Not connected here:</b> the alarm and clock output pins. The alarm registers and the alarm
    /// enable bit keep what is written, but no alarm goes off.
    /// </para>
    /// <para>
    /// <b>The upper four data lines.</b> The chip has D0-D3 only. Here the clock and calendar digits
    /// read with 0 on the other four, and all other registers with 1. What a Mega ST puts there is not
    /// settled. TOS 2.06 masks them off, in its test for the chip and when it reads the time.
    /// </para>
    /// <para>
    /// The machine keeps no file for this chip. Its register table (Ricoh data sheet EK-086-9908,
    /// "Address mapping") has the time, the alarm, the clock output, the 12/24-hour choice and the
    /// leap-year counter, and no RAM a program could keep settings in. The time is the host's; the
    /// other registers start as TOS leaves them each time the machine is made.
    /// </para>
    /// </remarks>
    [Chip(32_768,
        Name = "RP5C15 RTC",
        Manufacturer = "Ricoh",
        Description = "Mega ST real-time clock — 4-bit BCD date/time registers at $FFFC21-$FFFC3F (odd bytes).",
        PartNumber = "RP5C15",
        Year = 1985)]
    [ChipRegisterMap(typeof(AtariMegaStRtcRegister))]
    public sealed class AtariMegaStRtc : ChipBase, IMemoryDevice
    {
        private const uint Base = 0xFFFC21;
        private const uint End = 0xFFFC3F;

        private readonly RtcTimeProvider _timeProvider;

        // Register numbers: (address - $FFFC21) / 2.
        private const int AlarmFirst = 0x2;           // bank 1: alarm registers 2 to 8
        private const int AlarmLast = 0x8;
        private const int HourSystem = 0xA;           // bank 1: 1 = 24-hour, 0 = 12-hour
        private const int LeapYear = 0xB;             // bank 1
        private const int ModeRegister = 0xD;         // both banks
        private const int TestRegister = 0xE;
        private const int ResetRegister = 0xF;

        // Mode register: D3 timer enable, D2 alarm enable, D0 bank; there is no D1.
        private const byte ModeBits = 0x0D;
        private const byte ModeTimerEnable = 0x08;
        private const byte ModeBankOne = 0x01;

        // The bits each bank 1 register has (data sheet, "Address mapping", BANK 1): clock output select,
        // adjust, alarm minutes 1 and 10, hours 1 and 10, weekday, days 1 and 10, none, 12/24-hour, leap
        // year, none. The adjust bit starts an action; the sheet does not say what it reads as, and it
        // reads 0 here. The leap year counter is worked out from the year, see _leapYearOffset.
        private static ReadOnlySpan<byte> BankOneBits =>
        [
            0x7, 0x0, 0xF, 0x7, 0xF, 0x3, 0x7, 0xF, 0x3, 0x0, 0x1, 0x0, 0x0,
        ];

        // Bank 1. The state at the first power-on is not in the data sheet; the chip is on a battery, so
        // it starts here as TOS leaves it: 24-hour system, timer running, bank 0.
        private readonly byte[] _bankOne = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0];
        private byte _mode = ModeTimerEnable;

        // What to add to the host's year to get the leap year counter, 0 to 3.
        private int _leapYearOffset;

        private ushort _memoryType;

        /// <summary>Diagnostic count of register reads (odd-address) — proves the firmware actually reads the clock.</summary>
        public long RegisterReadCount { get; private set; }

        /// <summary>Construct the Mega ST RP5C15 RTC mapped at <c>$FFFC21–$FFFC3F</c>.</summary>
        /// <param name="timeProvider">Wall-clock source; defaults to <see cref="DateTime.Now"/> when null.</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariMegaStRtc(RtcTimeProvider? timeProvider = null, string name = "RP5C15-RTC")
        {
            Name = name;
            _timeProvider = timeProvider ?? (() => DateTime.Now);
        }

        /// <inheritdoc/>
        public uint StartAddress => Base;

        /// <inheritdoc/>
        public uint EndAddress => End;

        /// <inheritdoc/>
        public uint Size => End - Base + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= Base && address <= End;

        /// <inheritdoc/>
        public override void Reset()
        {
            // The chip has no reset pin and runs on a battery (data sheet, "Pin configuration"), so a
            // machine reset leaves its registers as they are.
            RegisterReadCount = 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <inheritdoc/>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Only odd bytes are RTC registers; even bytes in the window are not wired.
            if ((address & 1) == 0) return;

            int register = (int)((address - Base) >> 1);
            int digit = value & 0x0F;   // the chip has D0-D3 only

            switch (register)
            {
                case ModeRegister:
                    _mode = (byte)(digit & ModeBits);
                    return;

                case TestRegister:
                    // For the maker's tests; 0 in use.
                    return;

                case ResetRegister:
                    // D0 = 1 resets all alarm registers. D1 resets the dividers below one second, D2 and
                    // D3 switch the 16 Hz and 1 Hz pulses on the alarm pin: neither is modelled.
                    if ((digit & 0x01) != 0)
                    {
                        Array.Clear(_bankOne, AlarmFirst, AlarmLast - AlarmFirst + 1);
                    }
                    return;
            }

            if ((_mode & ModeBankOne) == 0)
            {
                // Clock and calendar: the time is the host's and cannot be set.
                return;
            }

            if (register == LeapYear)
            {
                _leapYearOffset = (digit - _timeProvider().Year) & 0x03;
                return;
            }

            _bankOne[register] = (byte)(digit & BankOneBits[register]);
        }

        // Reads one byte. A peek is the same but does not count as a read of the clock.
        private byte ReadImpl(uint address, bool peek)
        {
            // Only odd bytes are RTC registers; nothing drives the bus for the even ones.
            if ((address & 1) == 0) return 0xFF;

            if (!peek) RegisterReadCount++;

            int register = (int)((address - Base) >> 1);
            if (register == ModeRegister) return (byte)(0xF0 | _mode);

            // The test and reset registers are for writing only, so the chip does not drive the bus.
            if (register > ModeRegister) return 0xFF;

            DateTime now = _timeProvider();
            if ((_mode & ModeBankOne) == 0) return ReadClockDigit(register, now);
            if (register == LeapYear) return (byte)(0xF0 | ((now.Year + _leapYearOffset) & 0x03));
            return (byte)(0xF0 | _bankOne[register]);
        }

        // Bank 0: one BCD digit of the time or the date.
        private byte ReadClockDigit(int register, DateTime now)
        {
            int digit;
            switch (register)
            {
                case 0x0: digit = now.Second % 10; break;
                case 0x1: digit = now.Second / 10; break;
                case 0x2: digit = now.Minute % 10; break;
                case 0x3: digit = now.Minute / 10; break;
                case 0x4: digit = HourDigits(now.Hour) & 0x0F; break;
                case 0x5: digit = HourDigits(now.Hour) >> 4; break;
                case 0x6: digit = (int)now.DayOfWeek; break;       // 0 = Sunday
                case 0x7: digit = now.Day % 10; break;
                case 0x8: digit = now.Day / 10; break;
                case 0x9: digit = now.Month % 10; break;
                case 0xA: digit = now.Month / 10; break;
                case 0xB: digit = (now.Year + 20) % 10; break;     // years since 1980, two digits
                default: digit = (now.Year + 20) / 10 % 10; break;
            }
            return (byte)digit;
        }

        // The hour as two BCD digits in the chosen system. In the 12-hour system bit 1 of the upper
        // digit is 1 for p.m. (data sheet, "12-hour/24-hour select").
        private int HourDigits(int hour)
        {
            if (_bankOne[HourSystem] != 0) return ((hour / 10) << 4) | (hour % 10);

            int half = hour % 12;
            if (half == 0) half = 12;
            int digits = ((half / 10) << 4) | (half % 10);
            return hour >= 12 ? digits | 0x20 : digits;
        }
    }
}
