//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// The time of day of the 6526: hours, minutes, seconds and tenths, counted from the mains frequency on the TOD
    /// pin.
    /// </summary>
    /// <remarks>
    /// MOS 6526 data sheet, section Time of day; transistor-level study of the 8521R1 (6502.org forum, topic 7418),
    /// sections 5b and 14; the tod programs of the C64 test programs, recorded on real machines.
    /// <code>
    ///   TOD pin  ->  looked at in every fourth clock  ->  divider by 5 or 6  ->  tenths  ->  seconds  ->  ...
    /// </code>
    /// </remarks>
    internal sealed class CiaTimeOfDay : CiaClock
    {
        private const int HoursRegister = (int)TimeOfDayRegister.Hours;
        private const uint OneOClock = 0x01000000;

        // The chip looks at the pin, and compares time and alarm, once in four clocks.
        private const long LookEvery = 4;

        private const int AfterNoon = 0x80;
        private const int Twelve = 0x12;
        private const int DividerStates = 6;

        // A chip that nobody has told a rate counts a tenth of a second in 100 000 clocks, which is right at 1 MHz.
        private const uint DefaultClocksPerTenth = 100_000;

        private int _divider;
        private int _lastDividerState = DividerStates - 1;

        // The pulses on the pin: one in every _clocksPerPulse clocks and _pulseRest / _pulseRate of a clock.
        private uint _pulseRate;
        private uint _clocksPerPulse;
        private uint _pulseRest;
        private uint _restSoFar;

        // Without a pin: the clocks for a tenth, and 0 when there is a pin.
        private uint _clocksPerTenth = DefaultClocksPerTenth;

        private long _nextPulse = Never;
        private long _nextLook = Never;

        /// <summary>
        /// Makes the time of day.
        /// </summary>
        public CiaTimeOfDay()
            : base(HoursRegister, OneOClock)
        {
        }

        /// <summary>
        /// Puts the mains frequency on the pin.
        /// </summary>
        /// <param name="clockRate">
        /// Clocks of the chip in a second.
        /// </param>
        /// <param name="pulseRate">
        /// Pulses on the pin in a second; 0 = none.
        /// </param>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public void SetPinRate(uint clockRate, uint pulseRate, long now)
        {
            _clocksPerTenth = 0;
            _pulseRate = pulseRate;
            _restSoFar = 0;
            _nextPulse = Never;
            if (pulseRate != 0)
            {
                _clocksPerPulse = clockRate / pulseRate;
                _pulseRest = clockRate % pulseRate;
                _nextPulse = now;
                FindNextPulse();
            }
            SetDue();
        }

        /// <summary>
        /// Counts tenths straight from the clock of the chip, without a pin.
        /// </summary>
        /// <param name="clocks">
        /// Clocks for a tenth, at least 1.
        /// </param>
        /// <param name="now">
        /// Number of the clock.
        /// </param>
        public void SetClocksPerTenth(uint clocks, long now)
        {
            _clocksPerTenth = clocks == 0 ? 1 : clocks;
            _nextPulse = IsRunning ? now + _clocksPerTenth : Never;
            SetDue();
        }

        /// <summary>
        /// Says which mains frequency the program has chosen. The divider goes on; only the state it is compared with
        /// changes.
        /// </summary>
        /// <param name="is50Hz">
        /// Bit 7 of control register A: five pulses make a tenth, not six.
        /// </param>
        public void SetMains(bool is50Hz) => _lastDividerState = is50Hz ? 4 : 5;

        /// <inheritdoc/>
        public override bool Clock(long now)
        {
            if (now >= _nextPulse)
            {
                if (_clocksPerTenth != 0)
                {
                    _nextPulse = now + _clocksPerTenth;
                    CountTenth();
                }
                else
                {
                    // Two pulses between two looks are one for the chip.
                    do
                    {
                        FindNextPulse();
                    }
                    while (_nextPulse <= now);
                    CountPulse();
                }
            }
            _nextLook = Never;
            SetDue();
            return CompareWithAlarm();
        }

        /// <inheritdoc/>
        protected override byte WritableBits(int register) => register switch
        {
            0 => 0x0F,
            HoursRegister => 0x9F,
            _ => 0x7F,
        };

        /// <summary>
        /// Writing hour 12 to the time turns AM/PM over (hour-test and ampmtest on a real C64).
        /// </summary>
        /// <param name="register">
        /// Register, counted from register 8.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// The byte that is stored.
        /// </returns>
        protected override byte AsStored(int register, byte value)
        {
            return register == HoursRegister && (value & ~AfterNoon) == Twelve ? (byte)(value ^ AfterNoon) : value;
        }

        /// <inheritdoc/>
        protected override void LookAgain(long now)
        {
            _nextLook = NextLookFrom(now + 1);
            SetDue();
        }

        /// <inheritdoc/>
        protected override void Started(long now)
        {
            if (_clocksPerTenth != 0)
            {
                _nextPulse = now + _clocksPerTenth;
            }
        }

        /// <summary>
        /// While the time stands still the divider is held at 0.
        /// </summary>
        protected override void Stopped()
        {
            _divider = 0;
            if (_clocksPerTenth != 0)
            {
                _nextPulse = Never;
            }
        }

        private static long NextLookFrom(long clock) => (clock + LookEvery - 1) & ~(LookEvery - 1);

        // One digit up. Each digit is compared only with its last value: one that a program has written past it goes on
        // to the end of its bits and then to 0, without a carry.
        private static bool CountDigit(ref int digit, int last, int bits)
        {
            if (digit == last)
            {
                digit = 0;
                return true;
            }
            digit = (digit + 1) & bits;
            return false;
        }

        // Two digits, 00 to 59.
        private static bool CountSixty(ref int value)
        {
            int units = value & 0x0F;
            int tens = value >> 4;
            bool carry = CountDigit(ref units, 9, 0x0F) && CountDigit(ref tens, 5, 0x07);
            value = (tens << 4) | units;
            return carry;
        }

        // 09 goes to 10 and 12 to 01; any other low digit just counts. AM/PM turns over on the way to 12.
        private static int NextHour(int hours)
        {
            int afterNoon = hours & AfterNoon;
            int hour = hours & 0x1F;
            switch (hour)
            {
                case 0x09:
                    return afterNoon | 0x10;
                case Twelve:
                    return afterNoon | 0x01;
                case 0x11:
                    return (afterNoon ^ AfterNoon) | Twelve;
                default:
                    return afterNoon | (hour & 0x10) | ((hour + 1) & 0x0F);
            }
        }

        private void CountPulse()
        {
            if (!IsRunning)
            {
                return;
            }
            if (_divider == _lastDividerState)
            {
                _divider = 0;
                CountTenth();
                return;
            }

            // Past its last state (60 Hz changed to 50 Hz at the wrong moment) the divider goes round without a tenth.
            _divider = (_divider + 1) % DividerStates;
        }

        private void CountTenth()
        {
            uint count = Count;
            int tenths = (int)count & 0x0F;
            int seconds = (int)(count >> 8) & 0x7F;
            int minutes = (int)(count >> 16) & 0x7F;
            int hours = (int)(count >> 24);
            if (CountDigit(ref tenths, 9, 0x0F) && CountSixty(ref seconds) && CountSixty(ref minutes))
            {
                hours = NextHour(hours);
            }
            Count = ((uint)hours << 24) | ((uint)minutes << 16) | ((uint)seconds << 8) | (uint)tenths;
        }

        private void FindNextPulse()
        {
            _nextPulse += _clocksPerPulse;
            _restSoFar += _pulseRest;
            if (_restSoFar >= _pulseRate)
            {
                _restSoFar -= _pulseRate;
                _nextPulse++;
            }
        }

        private void SetDue()
        {
            long pulse = _clocksPerTenth != 0 || _nextPulse == Never ? _nextPulse : NextLookFrom(_nextPulse);
            Due = pulse < _nextLook ? pulse : _nextLook;
        }
    }
}
