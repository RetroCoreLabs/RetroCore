//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Persistence;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.MOS.Rtc.RP5C01A
{
    /// <summary>
    /// Gives the date and time the clock chip counts from.
    /// </summary>
    /// <returns>
    /// The local date and time now.
    /// </returns>
    public delegate DateTime Rp5c01aTimeSource();

    /// <summary>
    /// Ricoh RP5C01A clock chip: 16 registers of 4 bits, with an alarm and 26 memory cells of 4 bits.
    /// </summary>
    /// <remarks>
    /// Source: Ricoh, "RP/RF5C01A Real-Time Clock" data sheet, EK-086-9804.
    ///
    /// Registers 0 to C show one of four pages, chosen by bits 1 and 0 of the MODE register D:
    ///  - 00: seconds, minutes, hours, day of the week, day, month, year.
    ///  - 01: alarm, the choice of 12 or 24 hours (A) and the leap year counter (B).
    ///  - 10 and 11: 13 memory cells each.
    /// E (TEST) and F (RESET) can only be written.
    ///
    /// The chip does not count ticks of its own here: its time is the time source and an offset, which a program changes when
    /// it sets the clock. With Timer EN at 0 the time stands still. One carry out of the divider below the
    /// second is kept then, so a stop shorter than a second loses nothing.
    ///
    /// Not modelled: the alarm pin with its pulses (the alarm registers are kept), and the leap year counter's work on
    /// the calendar. The counter is kept and steps with the year, but February follows the real calendar.
    /// </remarks>
    [Chip(32_768,
        Name = "RP5C01A",
        Description = "Ricoh RP5C01A real time clock: 16 registers of 4 bits in four pages, alarm, 26 memory cells of 4 bits.",
        Manufacturer = "Ricoh",
        PartNumber = "RP5C01A")]
    [ChipIndirectRegisterMap(typeof(RP5C01ARegister))]
    public sealed class RP5C01A : ChipBase, IBatteryBackedMemory, IIndirectRegisterFile
    {
        // The bits that exist in each register of the time page and of the alarm page.
        private static readonly byte[] s_timeBits = { 0xF, 0x7, 0xF, 0x7, 0xF, 0x3, 0x7, 0xF, 0x3, 0xF, 0x1, 0xF, 0xF };
        private static readonly byte[] s_alarmBits = { 0x0, 0x0, 0xF, 0x7, 0xF, 0x3, 0x7, 0xF, 0x3, 0x0, 0x0, 0x0, 0x0 };

        private readonly byte[] _digits = new byte[PageRegisters];
        private readonly byte[] _alarm = new byte[PageRegisters];
        private readonly byte[] _memory = new byte[2 * PageRegisters];

        private Rp5c01aTimeSource _timeSource;
        private TimeSpan _offset;

        // The chip's time and that of the source when Timer EN went to 0.
        private DateTime _stoppedAt;
        private DateTime _sourceAtStop;

        private byte _mode;
        private bool _hours24;

        // Added to the day of the week and to the year, as the program wrote them.
        private int _weekdayShift;
        private int _leapShift;

        private bool _digitsWritten;
        private bool _batteryDirty;

        /// <summary>
        /// Register number of the MODE register.
        /// </summary>
        public const int RegMode = 0xD;

        /// <summary>
        /// Register number of the RESET register.
        /// </summary>
        public const int RegReset = 0xF;

        /// <summary>
        /// MODE bit 3, Timer EN: 1 = the clock counts.
        /// </summary>
        public const byte TimerEnable = 0x8;

        private const int PageRegisters = 13;
        private const int Nibble = 0xF;
        private const int PageBits = 0x3;
        private const int PagesOfRegisters = 4;
        private const int TimePage = 0;
        private const int AlarmPage = 1;
        private const int RegHours24 = 0xA;
        private const int RegLeapYear = 0xB;
        private const int RegWeekday = 6;
        private const byte PmBit = 0x2;
        private const byte ResetAlarm = 0x1;
        private const byte ResetDivider = 0x2;

        // The chip keeps two digits of the year: 80 to 99 are taken as 1980 to 1999. Our choice.
        private const int CenturySplit = 80;

        // The saved image: offset and moment of the stop, 64 bits each with the low byte first, then single bytes.
        private const int StoppedAtPlace = 8;
        private const int ModePlace = 16;
        private const int HoursPlace = 17;
        private const int WeekdayPlace = 18;
        private const int LeapPlace = 19;
        private const int AlarmPlace = 20;
        private const int MemoryPlace = AlarmPlace + PageRegisters;
        private const int ImageBytes = MemoryPlace + (2 * PageRegisters);

        /// <summary>
        /// Makes the chip, counting, with the time of the source and 24 hours.
        /// </summary>
        /// <param name="timeSource">
        /// Where the time comes from.
        /// </param>
        /// <param name="name">
        /// Name for logs.
        /// </param>
        public RP5C01A(Rp5c01aTimeSource timeSource, string name = "RP5C01A")
        {
            Name = name;
            _timeSource = timeSource ?? throw new ArgumentNullException(nameof(timeSource));
            Reset();
        }

        /// <summary>
        /// The chip's own date and time.
        /// </summary>
        public DateTime Now => IsCounting ? _timeSource() + _offset : _stoppedAt;

        /// <inheritdoc/>
        public string NvramId => "rtc";

        /// <inheritdoc/>
        public int NvramSize => ImageBytes;

        /// <inheritdoc/>
        public bool NvramDirty => _batteryDirty;

        private bool IsCounting => (_mode & TimerEnable) != 0;

        /// <summary>
        /// Puts another time source in place.
        /// </summary>
        /// <param name="timeSource">
        /// The new time source.
        /// </param>
        public void SetTimeSource(Rp5c01aTimeSource timeSource) => _timeSource = timeSource ?? throw new ArgumentNullException(nameof(timeSource));

        /// <summary>
        /// The state of a new chip. The real one has no reset pin, and its battery keeps everything.
        /// </summary>
        public override void Reset()
        {
            _offset = TimeSpan.Zero;
            _mode = TimerEnable;
            _hours24 = true;
            _weekdayShift = 0;
            _leapShift = 0;
            _digitsWritten = false;
            Array.Clear(_alarm);
            Array.Clear(_memory);
        }

        /// <summary>
        /// Reads one register.
        /// </summary>
        /// <param name="address">
        /// Register number; only the low 4 bits are used.
        /// </param>
        /// <returns>
        /// The 4 data bits.
        /// </returns>
        public byte Read(int address)
        {
            int register = address & Nibble;
            if (register == RegMode) return _mode;
            if (register > RegMode) return 0;
            int page = _mode & PageBits;
            if (page == TimePage)
            {
                if (!_digitsWritten) LoadDigits(_digits);
                return _digits[register];
            }
            return ReadHeld(page, register);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The number is the page times 16 plus the register, so every page is seen whatever page the program has chosen.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex >= PagesOfRegisters * (Nibble + 1)) return 0;
            int page = registerIndex >> 4;
            int register = registerIndex & Nibble;
            if (register == RegMode) return _mode;
            if (register > RegMode) return 0;
            if (page != TimePage) return ReadHeld(page, register);
            if (_digitsWritten) return _digits[register];
            Span<byte> now = stackalloc byte[PageRegisters];
            LoadDigits(now);
            return now[register];
        }

        // A register of the alarm page or of the memory pages.
        private byte ReadHeld(int page, int register)
        {
            if (page != AlarmPage) return _memory[MemoryCell(page, register)];
            if (register == RegHours24) return (byte)(_hours24 ? 1 : 0);
            return register == RegLeapYear ? (byte)((Now.Year + _leapShift) & 3) : _alarm[register];
        }

        /// <summary>
        /// Writes one register.
        /// </summary>
        /// <param name="address">
        /// Register number; only the low 4 bits are used.
        /// </param>
        /// <param name="value">
        /// The data; only the low 4 bits are used.
        /// </param>
        public void Write(int address, byte value)
        {
            int register = address & Nibble;
            value &= Nibble;
            if (register == RegMode) WriteMode(value);
            else if (register == RegReset) WriteReset(value);
            else if (register < PageRegisters) WritePage(register, value);
        }

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot()
        {
            byte[] image = new byte[ImageBytes];
            BinaryPrimitives.WriteInt64LittleEndian(image, _offset.Ticks);
            BinaryPrimitives.WriteInt64LittleEndian(image.AsSpan(StoppedAtPlace), IsCounting ? 0 : _stoppedAt.Ticks);
            image[ModePlace] = _mode;
            image[HoursPlace] = (byte)(_hours24 ? 1 : 0);
            image[WeekdayPlace] = (byte)_weekdayShift;
            image[LeapPlace] = (byte)_leapShift;
            _alarm.CopyTo(image, AlarmPlace);
            _memory.CopyTo(image, MemoryPlace);
            return image;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// An image of another length, or one that holds no possible date, is not taken.
        /// </remarks>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            if (data.Length != ImageBytes) return;
            long offset = BinaryPrimitives.ReadInt64LittleEndian(data);
            long stoppedAt = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(StoppedAtPlace));
            // The chip counts a hundred years.
            const long Limit = TimeSpan.TicksPerDay * 36525;
            if (offset < -Limit || offset > Limit || stoppedAt < 0 || stoppedAt > DateTime.MaxValue.Ticks || data[WeekdayPlace] > 6) return;

            _offset = new TimeSpan(offset);
            _stoppedAt = new DateTime(stoppedAt);
            _sourceAtStop = _timeSource();
            _mode = (byte)(data[ModePlace] & Nibble);
            _hours24 = data[HoursPlace] != 0;
            _weekdayShift = data[WeekdayPlace];
            _leapShift = data[LeapPlace] & 3;
            for (int i = 0; i < PageRegisters; i++) _alarm[i] = (byte)(data[AlarmPlace + i] & s_alarmBits[i]);
            for (int i = 0; i < _memory.Length; i++) _memory[i] = (byte)(data[MemoryPlace + i] & Nibble);
            _digitsWritten = false;
        }

        /// <inheritdoc/>
        public void ClearNvramDirty() => _batteryDirty = false;

        /// <inheritdoc/>
        public void ClearClockBits(Span<byte> image)
        {
            if (image.Length == ImageBytes) image.Slice(0, ModePlace).Clear();
        }

        private static int MemoryCell(int page, int register) => ((page & 1) * PageRegisters) + register;

        private void WriteMode(byte value)
        {
            bool counts = (value & TimerEnable) != 0;
            // The page changes with nearly every use of the chip. Only the timer bit is worth saving for.
            if (counts != IsCounting)
            {
                _batteryDirty = true;
                if (counts) StartCounting();
                else StopCounting();
            }
            _mode = value;
        }

        private void StopCounting()
        {
            _sourceAtStop = _timeSource();
            _stoppedAt = _sourceAtStop + _offset;
        }

        private void StartCounting()
        {
            StoreDigits();
            DateTime source = _timeSource();
            long belowSecond = _stoppedAt.Ticks % TimeSpan.TicksPerSecond;
            long divider = belowSecond + (source - _sourceAtStop).Ticks;
            // The divider went on. However often it came round, only one carry is kept.
            if (divider >= TimeSpan.TicksPerSecond) divider = TimeSpan.TicksPerSecond + (divider % TimeSpan.TicksPerSecond);
            _offset = _stoppedAt.AddTicks(divider - belowSecond) - source;
        }

        private void WriteReset(byte value)
        {
            if ((value & ResetAlarm) != 0)
            {
                Array.Clear(_alarm);
                _batteryDirty = true;
            }
            if ((value & ResetDivider) == 0) return;
            StoreDigits();
            DateTime now = Now;
            _sourceAtStop = _timeSource();
            SetTime(now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond)));
        }

        private void WritePage(int register, byte value)
        {
            int page = _mode & PageBits;
            if (page == TimePage)
            {
                if (!_digitsWritten) LoadDigits(_digits);
                _digits[register] = (byte)(value & s_timeBits[register]);
                _digitsWritten = true;
                // A counting chip goes on from the new digit at once. A stopped one waits for the rest of them.
                if (IsCounting) StoreDigits();
                return;
            }
            _batteryDirty = true;
            if (page != AlarmPage) _memory[MemoryCell(page, register)] = value;
            else if (register == RegHours24)
            {
                StoreDigits();
                _hours24 = (value & 1) != 0;
            }
            else if (register == RegLeapYear) _leapShift = (value - Now.Year) & 3;
            else _alarm[register] = (byte)(value & s_alarmBits[register]);
        }

        private void SetTime(DateTime moment)
        {
            _batteryDirty = true;
            if (IsCounting) _offset = moment - _timeSource();
            else _stoppedAt = moment;
        }

        private void LoadDigits(Span<byte> digits)
        {
            DateTime now = Now;
            int hour = now.Hour;
            int pm = 0;
            if (!_hours24)
            {
                pm = hour >= 12 ? PmBit : 0;
                hour %= 12;
                if (hour == 0) hour = 12;
            }
            SetDigits(digits, 0, now.Second);
            SetDigits(digits, 2, now.Minute);
            SetDigits(digits, 4, hour);
            digits[5] |= (byte)pm;
            digits[RegWeekday] = (byte)(((int)now.DayOfWeek + _weekdayShift) % 7);
            SetDigits(digits, 7, now.Day);
            SetDigits(digits, 9, now.Month);
            SetDigits(digits, 11, now.Year % 100);
        }

        private static void SetDigits(Span<byte> digits, int register, int value)
        {
            digits[register] = (byte)(value % 10);
            digits[register + 1] = (byte)(value / 10);
        }

        private int Digits(int register) => (_digits[register + 1] * 10) + _digits[register];

        // Digits that give no date or time are not taken: the clock goes on from where it was. (Our choice; what the real
        // counters do with them is not known.)
        private void StoreDigits()
        {
            if (!_digitsWritten) return;
            _digitsWritten = false;
            int year = Digits(11);
            year += year >= CenturySplit ? 1900 : 2000;
            int month = Digits(9);
            int day = Digits(7);
            int hour = Digits(4);
            if (!_hours24)
            {
                hour = ((_digits[5] & 1) * 10) + _digits[4];
                if (hour < 1 || hour > 12) return;
                hour = (hour % 12) + ((_digits[5] & PmBit) != 0 ? 12 : 0);
            }
            if (Digits(0) > 59 || Digits(2) > 59 || hour > 23 || month < 1 || month > 12
                || day < 1 || day > DateTime.DaysInMonth(year, month) || _digits[RegWeekday] > 6) return;

            int leapYear = Now.Year + _leapShift;
            DateTime moment = new DateTime(year, month, day, hour, Digits(2), Digits(0));
            SetTime(moment.AddTicks(Now.Ticks % TimeSpan.TicksPerSecond));
            _weekdayShift = (_digits[RegWeekday] - (int)moment.DayOfWeek + 7) % 7;
            // A new year in the digits does not touch the leap year counter.
            _leapShift = (leapYear - year) & 3;
        }
    }
}
