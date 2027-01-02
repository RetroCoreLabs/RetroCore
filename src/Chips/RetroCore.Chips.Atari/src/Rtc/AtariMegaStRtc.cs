//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Atari.Rtc
{
    /// <summary>
    /// Gives the time of the host computer.
    /// </summary>
    /// <returns>
    /// The local date and time.
    /// </returns>
    public delegate DateTime RtcTimeProvider();

    /// <summary>
    /// The battery clock of the Mega ST: a Ricoh RP5C15 at $FFFC21-$FFFC3F.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Written from two documents, named in the comments by the word in front:
    /// </para>
    ///  - Ricoh: "RP/RF/RJ5C15 Real-Time Clock", data sheet EK-086, pages 6 and 7.
    ///  - Drawing: Atari's circuit drawing of the Mega ST 4, C100166 revision 9, 1987, sheet 3.
    /// <para>
    /// The clock starts with the date and time of the host and keeps step with it. A program can set it (Ricoh page 7:
    /// "BANK0: Setting and reading of time"); it then runs on from what was set. Nothing is stored, so the next start
    /// has the time of the host again.
    /// </para>
    /// <para><b>Where the documents are silent</b></para>
    ///  - What the registers hold when the battery is put in. They start as a clock that is set: 24 hours, timer
    ///    running, bank 0.
    ///  - What the year digits count from. Two digits count the years since 1980 here, the first year of a GEMDOS date.
    ///  - Which weekday is 0. It is Sunday here.
    ///  - How the 12-hour clock writes midnight and noon. Both are 12 here.
    ///  - What digits do that make no date, such as day 39. They stay as written until they make one.
    /// <para>
    /// The alarm registers can be written and read, and that is all: the ALARM pin is not connected on the Mega ST
    /// (Drawing).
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
        private const uint FirstAddress = 0xFFFC21;
        private const uint LastAddress = 0xFFFC3F;

        // The addresses in the chip (Ricoh page 6).
        private const int SecondsUnits = 0x0;
        private const int SecondsTens = 0x1;
        private const int MinutesUnits = 0x2;
        private const int MinutesTens = 0x3;
        private const int HoursUnits = 0x4;
        private const int HoursTens = 0x5;
        private const int Weekday = 0x6;
        private const int DayUnits = 0x7;
        private const int DayTens = 0x8;
        private const int MonthUnits = 0x9;
        private const int MonthTens = 0xA;
        private const int YearUnits = 0xB;
        private const int YearTens = 0xC;
        private const int ModeAddress = 0xD;
        private const int ResetAddress = 0xF;
        private const int BankedAddresses = 0xD;

        // Bank 1.
        private const int Adjust = 0x1;
        private const int FirstAlarm = 0x2;
        private const int LastAlarm = 0x8;
        private const int HourSystem = 0xA;
        private const int LeapYear = 0xB;

        private const int PmBit = 2;                // "Set the 10-hour counter as D1=1 for p.m." (Ricoh page 7)

        // Only D0-D3 are wired (Drawing), and nothing drives the other lines of the bus.
        private const byte UndrivenBits = 0xF0;
        private const byte NothingDriven = 0xFF;

        // The bits each address keeps. The others are "Don't care for Write; always 0 for Read"
        // (Ricoh page 6). ADJ is an order and not a value; it reads as 0 here.
        private static readonly byte[] s_bank0Bits = { 0xF, 0x7, 0xF, 0x7, 0xF, 0x3, 0x7, 0xF, 0x3, 0xF, 0x1, 0xF, 0xF };
        private static readonly byte[] s_bank1Bits = { 0x7, 0x0, 0xF, 0x7, 0xF, 0x3, 0x7, 0xF, 0x3, 0x0, 0x1, 0x3, 0x0 };
        private const byte ModeBitsKept = 0xD;

        private readonly RtcTimeProvider _hostTime;

        // The time digits of bank 0 at the moment _secondStart. _held is the same moment as a date; its year is one of
        // 2000 to 2003 with the phase of the leap year counter, not the year on the digits.
        private readonly byte[] _digits = new byte[BankedAddresses];
        private readonly byte[] _settings = new byte[BankedAddresses];
        private byte _mode;
        private DateTime _held;
        private bool _isDate;

        // The host's time at which the second on the digits began: the state of the dividers below one second.
        private DateTime _secondStart;

        /// <summary>
        /// Makes the clock, set to the time of the host.
        /// </summary>
        /// <param name="timeProvider">
        /// Gives the time. Without one it is the local time of the host computer.
        /// </param>
        /// <param name="name">
        /// The name shown in logs and chip lists.
        /// </param>
        public AtariMegaStRtc(RtcTimeProvider? timeProvider = null, string name = "RP5C15-RTC")
        {
            _hostTime = timeProvider ?? HostClock;
            Name = name;

            _mode = (byte)AtariMegaStRtcModeBits.TimerEnable;
            _settings[HourSystem] = 1;

            DateTime now = _hostTime();
            _secondStart = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, now.Kind);
            _settings[LeapYear] = (byte)(now.Year & 3);
            _digits[Weekday] = (byte)now.DayOfWeek;
            Put(YearUnits, YearTens, (((now.Year - 1980) % 100) + 100) % 100);
            Put(MonthUnits, MonthTens, now.Month);
            Put(DayUnits, DayTens, now.Day);
            PutHour(now.Hour);
            Put(MinutesUnits, MinutesTens, now.Minute);
            Put(SecondsUnits, SecondsTens, now.Second);
            FindDate();
        }

        /// <summary>
        /// Counts the register reads a program has made, so that a test can see that a machine's ROM found the clock.
        /// Reads of the undriven even addresses and <see cref="PeekByte"/> are not counted.
        /// </summary>
        public long RegisterReadCount { get; private set; }

        /// <inheritdoc/>
        public uint StartAddress => FirstAddress;

        /// <inheritdoc/>
        public uint EndAddress => LastAddress;

        /// <inheritdoc/>
        public uint Size => LastAddress - FirstAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        private bool Runs => _isDate && (_mode & (byte)AtariMegaStRtcModeBits.TimerEnable) != 0;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= FirstAddress && address <= LastAddress;

        /// <summary>
        /// The reset of the machine. The clock goes on and keeps all its registers.
        /// </summary>
        /// <remarks>
        /// The chip has no reset pin (Ricoh page 2, pin list). On the Mega ST the reset line only takes the chip select
        /// away while it is low (Drawing).
        /// </remarks>
        public override void Reset()
        {
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            byte value = PeekByte(address);
            if (!IsRegister(address)) return value;

            RegisterReadCount++;
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                Logger.Log($"[{Name}] read ${address:X6} = {value:X2}", Logger.LogLevel.Device);
            return value;
        }

        /// <inheritdoc/>
        public override byte PeekByte(uint address)
        {
            // "Addresses Eh to Fh are applicable only for Write" (Ricoh page 7), and the chip is on the odd addresses.
            if (!IsRegister(address)) return NothingDriven;
            int register = RegisterOf(address);
            if (register > ModeAddress) return NothingDriven;
            if (register == ModeAddress) return (byte)(UndrivenBits | _mode);

            bool bank1 = (_mode & (byte)AtariMegaStRtcModeBits.Bank1) != 0;
            if (bank1 && register != LeapYear) return (byte)(UndrivenBits | _settings[register]);
            return (byte)(UndrivenBits | CountedDigit(bank1, register));
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (!IsRegister(address)) return;
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
                Logger.Log($"[{Name}] write ${address:X6} = {value:X2}", Logger.LogLevel.Device);

            int register = RegisterOf(address);
            if (register == ModeAddress) WriteMode((byte)(value & ModeBitsKept));
            else if (register == ResetAddress) WriteReset((AtariMegaStRtcResetBits)value);
            else if (register > ModeAddress) return;    // the maker's test register
            else if ((_mode & (byte)AtariMegaStRtcModeBits.Bank1) != 0) WriteSetting(register, value);
            else WriteDigit(register, value);
        }

        private static DateTime HostClock() => DateTime.Now;

        private static int RegisterOf(uint address) => (int)((address - FirstAddress) >> 1);

        private bool IsRegister(uint address) => IsMappedAddress(address) && (address & 1) != 0;

        private void WriteDigit(int register, byte value)
        {
            CatchUp();
            _digits[register] = (byte)(value & s_bank0Bits[register]);
            FindDate();
        }

        private void WriteSetting(int register, byte value)
        {
            CatchUp();
            if (register == Adjust)
            {
                if ((value & 1) != 0) RoundToMinute();
                return;
            }

            if (register == HourSystem)
            {
                // The counters hold the same hour in both systems; only the digits differ.
                int hour = _isDate ? _held.Hour : 0;
                _settings[HourSystem] = (byte)(value & 1);
                if (_isDate) PutHour(hour);
            }
            else
            {
                _settings[register] = (byte)(value & s_bank1Bits[register]);
            }

            FindDate();
        }

        /// <summary>
        /// ADJ: seconds from 00 to 29 go back to 00, and seconds from 30 to 59 go on to 00 of the next minute. Both clear the dividers below one second (Ricoh page 7).
        /// </summary>
        private void RoundToMinute()
        {
            _secondStart = _hostTime();
            if (_isDate)
            {
                _held = _held.AddSeconds(_held.Second < 30 ? -_held.Second : 60 - _held.Second);
                PutDigitsOf(_held);
            }
            else
            {
                Put(SecondsUnits, SecondsTens, 0);
                FindDate();
            }
        }

        private void WriteMode(byte value)
        {
            CatchUp();
            bool ran = Runs;
            _mode = value;
            if (ran || !Runs) return;

            // "If any carrying occurs in the lower-order counters than the 1-second counter while the Timer EN is 0,
            // carrying will be held ... until the Timer EN changes from 0 to 1" (Ricoh page 7): one second at most is
            // made up for, however long it stood still.
            long seconds = WholeSecondsSince(_secondStart);
            if (seconds > 1) _secondStart = _secondStart.AddSeconds(seconds - 1);
        }

        private void WriteReset(AtariMegaStRtcResetBits value)
        {
            if ((value & AtariMegaStRtcResetBits.AlarmReset) != 0)
            {
                for (int i = FirstAlarm; i <= LastAlarm; i++) _settings[i] = 0;
            }

            if ((value & AtariMegaStRtcResetBits.TimerReset) != 0)
            {
                CatchUp();
                _secondStart = _hostTime();
            }

            // Bits 2 and 3 choose signals for the ALARM pin, which is not connected.
        }

        /// <summary>
        /// A digit that moves with the time, worked out without changing anything.
        /// </summary>
        private byte CountedDigit(bool bank1, int register)
        {
            if (!Runs) return bank1 ? _settings[register] : _digits[register];

            DateTime now = _held.AddSeconds(WholeSecondsSince(_secondStart));
            if (bank1) return (byte)(now.Year & 3);
            switch (register)
            {
                case SecondsUnits: return (byte)(now.Second % 10);
                case SecondsTens: return (byte)(now.Second / 10);
                case MinutesUnits: return (byte)(now.Minute % 10);
                case MinutesTens: return (byte)(now.Minute / 10);
                case HoursUnits: return (byte)(HourDigits(now.Hour) & 0x0F);
                case HoursTens: return (byte)(HourDigits(now.Hour) >> 4);
                case Weekday: return WeekdayAt(now);
                case DayUnits: return (byte)(now.Day % 10);
                case DayTens: return (byte)(now.Day / 10);
                case MonthUnits: return (byte)(now.Month % 10);
                case MonthTens: return (byte)(now.Month / 10);
                case YearUnits: return (byte)(YearAt(now) % 10);
                default: return (byte)(YearAt(now) / 10);
            }
        }

        /// <summary>
        /// Moves the digits on to the present second, before something is written.
        /// </summary>
        private void CatchUp()
        {
            if (!Runs) return;
            long seconds = WholeSecondsSince(_secondStart);
            if (seconds == 0) return;

            _secondStart = _secondStart.AddSeconds(seconds);
            PutDigitsOf(_held.AddSeconds(seconds));
        }

        private void PutDigitsOf(DateTime time)
        {
            int year = YearAt(time);
            _digits[Weekday] = WeekdayAt(time);
            Put(YearUnits, YearTens, year);
            Put(MonthUnits, MonthTens, time.Month);
            Put(DayUnits, DayTens, time.Day);
            PutHour(time.Hour);
            Put(MinutesUnits, MinutesTens, time.Minute);
            Put(SecondsUnits, SecondsTens, time.Second);
            _settings[LeapYear] = (byte)(time.Year & 3);
            FindDate();
        }

        /// <summary>
        /// Reads the digits as a date. If they are none, the clock stands still until they are.
        /// </summary>
        private void FindDate()
        {
            bool was = _isDate;
            int year = 2000 + _settings[LeapYear];
            int month = Number(MonthUnits, MonthTens);
            int day = Number(DayUnits, DayTens);
            int hour = Hour();
            int minute = Number(MinutesUnits, MinutesTens);
            int second = Number(SecondsUnits, SecondsTens);
            _isDate = Number(YearUnits, YearTens) >= 0
                && month is >= 1 and <= 12
                && day >= 1 && day <= DateTime.DaysInMonth(year, month)
                && hour is >= 0 and <= 23
                && minute is >= 0 and <= 59
                && second is >= 0 and <= 59;
            if (!_isDate) return;

            _held = new DateTime(year, month, day, hour, minute, second);
            if (!was && (_mode & (byte)AtariMegaStRtcModeBits.TimerEnable) != 0)
                _secondStart = _secondStart.AddSeconds(WholeSecondsSince(_secondStart));
        }

        private long WholeSecondsSince(DateTime start)
        {
            // A host clock that is put back gives a negative number, and the clock goes back with it.
            return (long)Math.Floor((_hostTime() - start).TotalSeconds);
        }

        private int YearAt(DateTime time)
        {
            int year = Number(YearUnits, YearTens) + time.Year - _held.Year;
            return ((year % 100) + 100) % 100;
        }

        private byte WeekdayAt(DateTime time)
        {
            int days = (time.Date - _held.Date).Days;
            return days == 0 ? _digits[Weekday] : (byte)((((_digits[Weekday] + days) % 7) + 7) % 7);
        }

        private int Hour()
        {
            if (_settings[HourSystem] != 0) return Number(HoursUnits, HoursTens);

            int tens = _digits[HoursTens];
            int hour = _digits[HoursUnits] > 9 ? -1 : ((tens & 1) * 10) + _digits[HoursUnits];
            if (hour is < 1 or > 12) return -1;
            return (hour % 12) + ((tens & PmBit) != 0 ? 12 : 0);
        }

        // The two hour digits, the tens in bits 4 and 5.
        private int HourDigits(int hour)
        {
            if (_settings[HourSystem] != 0) return ((hour / 10) << 4) | (hour % 10);

            int shown = hour % 12 == 0 ? 12 : hour % 12;
            int tens = (shown / 10) | (hour >= 12 ? PmBit : 0);
            return (tens << 4) | (shown % 10);
        }

        private void PutHour(int hour)
        {
            int digits = HourDigits(hour);
            _digits[HoursUnits] = (byte)(digits & 0x0F);
            _digits[HoursTens] = (byte)(digits >> 4);
        }

        private void Put(int units, int tens, int number)
        {
            _digits[units] = (byte)(number % 10);
            _digits[tens] = (byte)(number / 10);
        }

        // The number two digits make, or -1 when one of them is above 9.
        private int Number(int units, int tens)
        {
            return _digits[units] > 9 || _digits[tens] > 9 ? -1 : (_digits[tens] * 10) + _digits[units];
        }
    }
}
