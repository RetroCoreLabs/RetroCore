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

namespace RetroCore.Chips.MOS.Rtc.RTC72421
{
    /// <summary>
    /// Gives the date and time the clock chip counts from. A test hands in a fixed moment; a
    /// running machine uses the host clock.
    /// </summary>
    /// <returns>The local date and time now.</returns>
    public delegate DateTime Rtc72421TimeSource();

    /// <summary>
    /// Epson RTC-72421 real time clock module: 16 registers of 4 bits on a 4-bit address and a
    /// 4-bit data bus.
    /// </summary>
    /// <remarks>
    /// Source of every fact here: Seiko Epson "Application Manual, Real Time Clock Module
    /// RTC-72421/72423", document MQ162-01, chapters "Registers" (page 9-10) and "Register
    /// description" (page 11-15). Page numbers below are from that document.
    ///
    /// Registers (page 9): 0 S1, 1 S10, 2 MI1, 3 MI10, 4 H1, 5 H10 (bit 2 = PM/AM),
    /// 6 D1, 7 D10, 8 MO1, 9 MO10, A Y1, B Y10, C W (day of week, 0-6),
    /// D control D (bit 3 30-s ADJ, bit 2 IRQ FLAG, bit 1 BUSY, bit 0 HOLD),
    /// E control E (bit 3 t1, bit 2 t0, bit 1 ITRPT/STND, bit 0 MASK),
    /// F control F (bit 3 TEST, bit 2 24/12, bit 1 STOP, bit 0 RESET).
    /// Bits marked "*" in the table do not exist: they read 0 and a write to them does nothing
    /// (page 10).
    ///
    /// How the count is made here: the chip does not count ticks of its own. The time is the
    /// time source plus an offset. A program that sets the clock changes the offset, so the
    /// clock goes on from the value written, as the real counter does.
    ///
    /// What is modelled:
    ///  - HOLD (page 12): while 1 the digits read are those of the moment HOLD was set, so one
    ///    read of all digits is of one moment. With HOLD = 0 a read gives the count now.
    ///  - BUSY (page 12): always 1 while HOLD is 0. With HOLD = 1 it is 1 only during the
    ///    190 microseconds of a count step; that short time is not modelled, it reads 0.
    ///  - 24/12 (page 10 and 15): 1 = 24-hour digits, PM/AM always 0; 0 = 12-hour digits
    ///    12:00-11:59 with PM/AM = 1 for p.m.
    ///  - STOP (page 10): the count stands still while 1 and goes on from there after.
    ///  - RESET (page 10): the part of the count below one second is set to 0.
    ///  - 30-s ADJ (page 13): rounds to the nearest whole minute; the bit reads 0 again at
    ///    once (the real chip takes up to 76.3 ms).
    ///  - Day of week (page 11): a counter 0-6 that steps with the day. Read from the calendar
    ///    with 0 = Sunday, the coding of the manual's example; a value written moves it.
    /// What is NOT modelled: the STD.P output pin with its fixed-period pulse and interrupt
    /// (control E) and the IRQ FLAG bit that follows that pin. Control E is kept as written;
    /// IRQ FLAG reads 0. The TEST bit is kept as written and does nothing.
    /// There is nothing here for a machine to keep in a file: the 16 registers are the time and
    /// three control registers (page 9), and the chip has no RAM for a program's own data.
    /// After power-on the real registers hold no defined values (page 9, note 3). Here the
    /// digits hold the time of the time source and the control registers hold 0, with the
    /// 24/12 bit as given to the constructor.
    /// The year in the chip line below is not from the manual, which carries no date for the
    /// part: it is the year the CMD HD, which has this chip, is said to have gone on sale.
    /// Not checked against a dated source.
    ///
    /// The battery (<see cref="IBatteryBackedMemory"/>): what is saved is not the time but how far the
    /// clock is from the time source, with the control bits. A clock that was set goes on counting
    /// while the machine is off. A stopped clock (STOP) keeps the moment it stopped at.
    /// </remarks>
    [Chip(32_768,
        Name = "RTC-72421",
        Description = "Epson RTC-72421 real time clock module: 16 registers of 4 bits (seconds to year, day of week, control D/E/F).",
        Manufacturer = "Epson",
        PartNumber = "RTC-72421",
        Year = 1990)]
    [ChipIndirectRegisterMap(typeof(RTC72421Register))]
    public sealed class RTC72421 : ChipBase, IBatteryBackedMemory, IIndirectRegisterFile
    {
        // ── Fields ──

        private Rtc72421TimeSource _timeSource;

        // The 13 digit registers as last read from the count or written by the program.
        private readonly byte[] _digits = new byte[DigitRegisterCount];

        // Added to the time source to give the chip's own time.
        private TimeSpan _offset;

        // Added to the calendar day of week (0 = Sunday), 0-6. Changed by a write to W.
        private int _weekdayShift;

        // The chip's time at the moment STOP was set; valid while _stop.
        private DateTime _stoppedAt;

        private bool _hold;
        private bool _stop;
        private bool _resetBit;
        private bool _testBit;
        private bool _hours24;

        // Control register E as written (4 bits).
        private byte _controlE;

        // True when a digit was written since the digits were last taken from the count.
        private bool _digitsWritten;

        // True when a program changed something the battery keeps.
        private bool _batteryDirty;

        // ── Constants ──

        /// <summary>Register number of the 1-second digit.</summary>
        public const int RegS1 = 0x0;

        /// <summary>Register number of the 10-seconds digit.</summary>
        public const int RegS10 = 0x1;

        /// <summary>Register number of the 1-minute digit.</summary>
        public const int RegMi1 = 0x2;

        /// <summary>Register number of the 10-minutes digit.</summary>
        public const int RegMi10 = 0x3;

        /// <summary>Register number of the 1-hour digit.</summary>
        public const int RegH1 = 0x4;

        /// <summary>Register number of the 10-hours digit with the PM/AM bit.</summary>
        public const int RegH10 = 0x5;

        /// <summary>Register number of the 1-day digit.</summary>
        public const int RegD1 = 0x6;

        /// <summary>Register number of the 10-days digit.</summary>
        public const int RegD10 = 0x7;

        /// <summary>Register number of the 1-month digit.</summary>
        public const int RegMo1 = 0x8;

        /// <summary>Register number of the 10-months digit.</summary>
        public const int RegMo10 = 0x9;

        /// <summary>Register number of the 1-year digit.</summary>
        public const int RegY1 = 0xA;

        /// <summary>Register number of the 10-years digit.</summary>
        public const int RegY10 = 0xB;

        /// <summary>Register number of the day-of-week counter.</summary>
        public const int RegW = 0xC;

        /// <summary>Register number of control register D.</summary>
        public const int RegControlD = 0xD;

        /// <summary>Register number of control register E.</summary>
        public const int RegControlE = 0xE;

        /// <summary>Register number of control register F.</summary>
        public const int RegControlF = 0xF;

        /// <summary>Control D bit 0: HOLD.</summary>
        public const byte HoldBit = 0x1;

        /// <summary>Control D bit 1: BUSY (read only).</summary>
        public const byte BusyBit = 0x2;

        /// <summary>Control D bit 2: IRQ FLAG.</summary>
        public const byte IrqFlagBit = 0x4;

        /// <summary>Control D bit 3: 30-seconds adjust.</summary>
        public const byte Adjust30Bit = 0x8;

        /// <summary>Control F bit 0: RESET.</summary>
        public const byte ResetBit = 0x1;

        /// <summary>Control F bit 1: STOP.</summary>
        public const byte StopBit = 0x2;

        /// <summary>Control F bit 2: 24/12 (1 = 24-hour clock).</summary>
        public const byte Hours24Bit = 0x4;

        /// <summary>Control F bit 3: TEST.</summary>
        public const byte TestBit = 0x8;

        /// <summary>H10 bit 2: PM/AM (1 = p.m.), 12-hour clock only.</summary>
        public const byte PmBit = 0x4;

        private const int DigitRegisterCount = 13;

        private const int RegisterMask = 0xF;

        private const int NibbleMask = 0xF;

        // The bits that exist in each digit register (register table, page 9).
        private static readonly byte[] s_digitMasks =
        {
            0xF, 0x7, 0xF, 0x7, 0xF, 0x7, 0xF, 0x3, 0xF, 0x1, 0xF, 0xF, 0x7,
        };

        // The chip keeps two year digits. They are read as a year in this hundred-year span:
        // 80-99 are 1980-1999 and 00-79 are 2000-2079. Our choice: the manual says only "the
        // last two digits of the year" (page 11).
        private const int CenturySplitYear = 80;

        private const int FirstYear = 1900;

        // The saved image: the offset and the stopped moment as 64-bit tick counts, low byte first, then
        // the day-of-week shift, control register F and control register E.
        private const int OffsetAt = 0;
        private const int StoppedAt = 8;
        private const int WeekdayAt = 16;
        private const int ControlFAt = 17;
        private const int ControlEAt = 18;
        private const int BatteryImageSize = 19;

        // ── Constructors ──

        /// <summary>Makes the chip.</summary>
        /// <param name="timeSource">Where the time comes from; null = the host clock.</param>
        /// <param name="name">Name for logs.</param>
        public RTC72421(Rtc72421TimeSource? timeSource = null, string name = "RTC-72421")
        {
            Name = name;
            _timeSource = timeSource ?? HostClock;
            Reset();
        }

        // ── Properties ──

        /// <summary>The chip's own date and time now: the time source plus what was set.</summary>
        public DateTime Now => _stop ? _stoppedAt : _timeSource() + _offset;

        /// <summary>
        /// Gets or sets whether the year digits are the year minus 1900, with a tens digit that goes past
        /// 9: 2026 is tens 12, ones 6. Off, they are the last two digits of the year.
        /// </summary>
        /// <remarks>
        /// The tens register has four bits and the chip gives back what is written in it. The Amiga's
        /// programs use it so: SetClock of Workbench 1.3 takes two plain digits below 78 for 1978.
        /// </remarks>
        public bool YearFrom1900 { get; set; }

        /// <inheritdoc/>
        public string NvramId => "rtc";

        /// <inheritdoc/>
        public int NvramSize => BatteryImageSize;

        /// <inheritdoc/>
        public bool NvramDirty => _batteryDirty;

        // ── Public methods ──

        /// <summary>Puts another time source in place. What a program had set is kept.</summary>
        /// <param name="timeSource">The new time source.</param>
        public void SetTimeSource(Rtc72421TimeSource timeSource)
        {
            _timeSource = timeSource ?? throw new ArgumentNullException(nameof(timeSource));
            if (!_hold)
            {
                LoadDigits();
            }
        }

        /// <summary>
        /// Puts the control bits back to 0 and forgets a time that was set, so the digits are
        /// those of the time source again. This is not a pin of the real chip (it has no
        /// reset pin, and a battery keeps its time): it is the state a new board starts from.
        /// </summary>
        public override void Reset()
        {
            _offset = TimeSpan.Zero;
            _weekdayShift = 0;
            _hold = false;
            _stop = false;
            _resetBit = false;
            _testBit = false;
            _hours24 = false;
            _controlE = 0;
            _digitsWritten = false;
            LoadDigits();
        }

        /// <summary>Reads one register.</summary>
        /// <param name="address">Register number; only the low 4 bits are used.</param>
        /// <returns>The 4 data bits.</returns>
        public byte Read(int address)
        {
            int register = address & RegisterMask;
            if (register < DigitRegisterCount)
            {
                // With HOLD off the count is read as it runs; with HOLD on, or after a digit
                // was written, the digits stand as they are.
                if (!_hold && !_digitsWritten)
                {
                    LoadDigits();
                }
            }
            return ReadHeld(register);
        }

        // A register as it stands: the digits last taken from the count or written, and the control registers.
        private byte ReadHeld(int register)
        {
            if (register < DigitRegisterCount) return _digits[register];

            switch (register)
            {
                case RegControlD:
                    // BUSY is always 1 while HOLD is 0 (page 12). 30-s ADJ is done at once
                    // and IRQ FLAG is not modelled: both read 0.
                    return (byte)(_hold ? HoldBit : BusyBit);
                case RegControlE:
                    return _controlE;
                default:
                    return ControlF();
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < 0 || registerIndex > RegisterMask) return 0;
            if (registerIndex >= DigitRegisterCount || _hold || _digitsWritten) return ReadHeld(registerIndex);
            Span<byte> now = stackalloc byte[DigitRegisterCount];
            LoadDigits(now);
            return now[registerIndex];
        }

        /// <summary>Writes one register.</summary>
        /// <param name="address">Register number; only the low 4 bits are used.</param>
        /// <param name="value">The data; only the low 4 bits are used.</param>
        public void Write(int address, byte value)
        {
            int register = address & RegisterMask;
            value = (byte)(value & NibbleMask);

            if (register < DigitRegisterCount)
            {
                if (!_hold && !_digitsWritten)
                {
                    // The other digits must be those of now before one of them is changed.
                    LoadDigits();
                }
                _digits[register] = (byte)(value & s_digitMasks[register]);
                _digitsWritten = true;
                if (!_hold)
                {
                    StoreDigits();
                }
                return;
            }

            switch (register)
            {
                case RegControlD:
                    WriteControlD(value);
                    break;
                case RegControlE:
                    _batteryDirty |= value != _controlE;
                    _controlE = value;
                    break;
                default:
                    WriteControlF(value);
                    break;
            }
        }

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot()
        {
            byte[] image = new byte[BatteryImageSize];
            BinaryPrimitives.WriteInt64LittleEndian(image.AsSpan(OffsetAt), _offset.Ticks);
            BinaryPrimitives.WriteInt64LittleEndian(image.AsSpan(StoppedAt), _stoppedAt.Ticks);
            image[WeekdayAt] = (byte)_weekdayShift;
            image[ControlFAt] = ControlF();
            image[ControlEAt] = _controlE;
            return image;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// An image of another length, or one that holds no possible date, is not taken.
        /// </remarks>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            if (data.Length != BatteryImageSize || data[WeekdayAt] > 6)
            {
                return;
            }
            long offset = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(OffsetAt));
            long stoppedAt = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(StoppedAt));
            // The chip counts a hundred years, so a true offset is never larger than that.
            long limit = TimeSpan.TicksPerDay * 36525;
            if (offset < -limit || offset > limit
                || stoppedAt < DateTime.MinValue.Ticks || stoppedAt > DateTime.MaxValue.Ticks)
            {
                return;
            }

            _offset = new TimeSpan(offset);
            _stoppedAt = new DateTime(stoppedAt);
            _weekdayShift = data[WeekdayAt];
            _controlE = (byte)(data[ControlEAt] & NibbleMask);
            byte controlF = data[ControlFAt];
            _testBit = (controlF & TestBit) != 0;
            _hours24 = (controlF & Hours24Bit) != 0;
            _stop = (controlF & StopBit) != 0;
            // HOLD and RESET fall when the power goes: OKI data sheet of the MSM6242B, which has the same
            // registers, pin CS1.
            _hold = false;
            _resetBit = false;
            LoadDigits();
        }

        /// <inheritdoc/>
        public void ClearNvramDirty()
        {
            _batteryDirty = false;
        }

        /// <inheritdoc/>
        public void ClearClockBits(Span<byte> image)
        {
            if (image.Length == BatteryImageSize)
            {
                image.Slice(OffsetAt, ControlFAt - OffsetAt).Clear();
            }
        }

        // ── Private methods ──

        private byte ControlF()
        {
            return (byte)((_testBit ? TestBit : 0)
                | (_hours24 ? Hours24Bit : 0)
                | (_stop ? StopBit : 0)
                | (_resetBit ? ResetBit : 0));
        }

        private static DateTime HostClock()
        {
            return DateTime.Now;
        }

        private void WriteControlD(byte value)
        {
            bool hold = (value & HoldBit) != 0;
            if (hold && !_hold)
            {
                // The digits read under HOLD are those of this moment.
                if (!_digitsWritten)
                {
                    LoadDigits();
                }
            }
            else if (!hold && _hold)
            {
                // The count goes on from the digits written under HOLD.
                StoreDigits();
            }
            _hold = hold;

            if ((value & Adjust30Bit) != 0)
            {
                Adjust30Seconds();
            }
        }

        private void WriteControlF(byte value)
        {
            bool hours24 = (value & Hours24Bit) != 0;
            bool stop = (value & StopBit) != 0;
            bool reset = (value & ResetBit) != 0;
            _batteryDirty |= value != ControlF();

            if (stop && !_stop)
            {
                _stoppedAt = _timeSource() + _offset;
                _stop = true;
            }
            else if (!stop && _stop)
            {
                _stop = false;
                SetTime(_stoppedAt);
            }

            if (reset && !_resetBit)
            {
                // The part below one second goes to 0.
                DateTime now = Now;
                SetTime(new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second));
            }
            _resetBit = reset;
            _testBit = (value & TestBit) != 0;

            if (hours24 != _hours24)
            {
                _hours24 = hours24;
                // The hour digits are shown in the other form from now on.
                if (!_digitsWritten)
                {
                    LoadDigits();
                }
            }
        }

        // Rounds the chip's time to the nearest whole minute (page 13).
        private void Adjust30Seconds()
        {
            DateTime now = Now;
            DateTime minute = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
            if (now.Second >= 30)
            {
                minute = minute.AddMinutes(1);
            }
            SetTime(minute);
            if (!_hold)
            {
                LoadDigits();
            }
        }

        // Makes the chip's time the given moment from now on.
        private void SetTime(DateTime moment)
        {
            _batteryDirty = true;
            if (_stop)
            {
                _stoppedAt = moment;
            }
            else
            {
                _offset = moment - _timeSource();
            }
        }

        // Fills the digit registers from the chip's time.
        private void LoadDigits()
        {
            LoadDigits(_digits);
            _digitsWritten = false;
        }

        // The digits of the chip's time now, without a change to the chip.
        private void LoadDigits(Span<byte> digits)
        {
            DateTime now = Now;
            int hour = now.Hour;
            int pm = 0;
            if (!_hours24)
            {
                // 12-hour clock: 12:00 to 11:59, a.m. and p.m. (page 11).
                pm = hour >= 12 ? PmBit : 0;
                hour %= 12;
                if (hour == 0)
                {
                    hour = 12;
                }
            }
            int year = YearFrom1900 ? now.Year - FirstYear : now.Year % 100;

            digits[RegS1] = (byte)(now.Second % 10);
            digits[RegS10] = (byte)(now.Second / 10);
            digits[RegMi1] = (byte)(now.Minute % 10);
            digits[RegMi10] = (byte)(now.Minute / 10);
            digits[RegH1] = (byte)(hour % 10);
            digits[RegH10] = (byte)((hour / 10) | pm);
            digits[RegD1] = (byte)(now.Day % 10);
            digits[RegD10] = (byte)(now.Day / 10);
            digits[RegMo1] = (byte)(now.Month % 10);
            digits[RegMo10] = (byte)(now.Month / 10);
            digits[RegY1] = (byte)(year % 10);
            digits[RegY10] = (byte)((year / 10) & NibbleMask);
            digits[RegW] = (byte)(((int)now.DayOfWeek + _weekdayShift) % 7);
        }

        // Takes the digit registers as the chip's time. Digits that give no real date or time
        // are not taken (the manual calls the effect unpredictable, page 9 note 2): the count
        // then goes on from where it was.
        private void StoreDigits()
        {
            if (!_digitsWritten)
            {
                return;
            }
            _digitsWritten = false;

            int second = _digits[RegS10] * 10 + _digits[RegS1];
            int minute = _digits[RegMi10] * 10 + _digits[RegMi1];
            int day = _digits[RegD10] * 10 + _digits[RegD1];
            int month = _digits[RegMo10] * 10 + _digits[RegMo1];
            int year = _digits[RegY10] * 10 + _digits[RegY1];
            int hour;
            if (_hours24)
            {
                hour = (_digits[RegH10] & 0x3) * 10 + _digits[RegH1];
            }
            else
            {
                hour = (_digits[RegH10] & 0x1) * 10 + _digits[RegH1];
                bool pm = (_digits[RegH10] & PmBit) != 0;
                if (hour < 1 || hour > 12)
                {
                    return;
                }
                hour %= 12;
                if (pm)
                {
                    hour += 12;
                }
            }
            year += year >= CenturySplitYear ? FirstYear : 2000;

            if (second > 59 || minute > 59 || hour > 23 || month < 1 || month > 12
                || day < 1 || day > DateTime.DaysInMonth(year, month) || _digits[RegW] > 6)
            {
                return;
            }

            DateTime moment = new DateTime(year, month, day, hour, minute, second);
            SetTime(moment);
            _weekdayShift = (_digits[RegW] - (int)moment.DayOfWeek + 7) % 7;
        }
    }
}
