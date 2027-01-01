//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.VIA.MOS6522
{
    /// <summary>
    /// Timer 2: a 16-bit counter that counts clocks or low pulses on PB6. Its low byte can also make
    /// the clock of the shift register.
    /// </summary>
    /// <remarks>
    /// Only the low byte has a latch. The counter is not loaded again when it runs out, except that
    /// in the shift modes 1, 4 and 5 the low byte goes 0, $FF, latch, and the high byte goes one down
    /// each time the low byte passes zero.
    /// </remarks>
    internal sealed class ViaTimer2
    {
        private ushort _counter = 0xFFFF;
        private byte _latchLow = 0xFF;
        private bool _isArmed;          // the next time-out sets the flag
        private bool _countNext = true; // whether the next clock counts was settled in this one
        private bool _countsPulses;     // register 11 bit 5
        private bool _pin = true;       // PB6
        private bool _pinSeen = true;   // PB6 as it was looked at in the last clock
        private bool _clocksShift;      // shift mode 1, 4 or 5
        private bool _reloadLow;        // the low byte went past zero: the next clock takes the latch
        private bool _onlyCounts = true; // no stage below is busy: the next clock counts one down

        /// <summary>
        /// The counter.
        /// </summary>
        public ushort Counter => _counter;

        /// <summary>
        /// True in the clock in which the low byte shows the latch again. In that clock the shift
        /// register's clock changes its level.
        /// </summary>
        public bool ClocksShiftNow { get; private set; }

        /// <summary>
        /// The reset pin: a time-out that was awaited sets no flag. Counter and latch stay as they are.
        /// </summary>
        public void Reset()
        {
            _isArmed = false;
            SetMode(countsPulses: false, clocksShift: false);
        }

        /// <summary>
        /// Sets what is counted and what the low byte does.
        /// </summary>
        /// <remarks>
        /// Whether the next clock counts is settled already, so a new choice is seen one clock later.
        /// </remarks>
        /// <param name="countsPulses">
        /// Register 11 bit 5: PB6 and not the clock.
        /// </param>
        /// <param name="clocksShift">
        /// True in shift modes 1, 4 and 5.
        /// </param>
        public void SetMode(bool countsPulses, bool clocksShift)
        {
            if (countsPulses && !_countsPulses)
            {
                _pinSeen = _pin;
            }

            _countsPulses = countsPulses;
            _clocksShift = clocksShift;
            FindStages();
        }

        /// <summary>
        /// True while PB6 is counted and not the clock.
        /// </summary>
        public bool CountsPulses => _countsPulses;

        /// <summary>
        /// Gives the level on PB6, whoever drives it.
        /// </summary>
        /// <param name="level">
        /// The level.
        /// </param>
        public void SetPin(bool level)
        {
            _pin = level;
        }

        /// <summary>
        /// Writes the low latch.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteLatchLow(byte value)
        {
            _latchLow = value;
        }

        /// <summary>
        /// Writes the high byte and starts the timer: the low latch goes to the counter with it, and
        /// the next time-out will set the flag.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Start(byte value)
        {
            _counter = (ushort)((value << 8) | _latchLow);
            _countNext = false;     // the loaded value is there for one clock
            _reloadLow = false;
            _isArmed = true;
            FindStages();
        }

        /// <summary>
        /// One whole low pulse on PB6, for a board that only knows that a pulse came. It counts at once.
        /// </summary>
        /// <returns>
        /// True when the timer ran out and sets its flag.
        /// </returns>
        public bool CountPulse()
        {
            return _countsPulses && CountDown();
        }

        /// <summary>
        /// One clock.
        /// </summary>
        /// <returns>
        /// True when the timer ran out and sets its flag.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Clock()
        {
            if (_onlyCounts && (!_clocksShift || (byte)_counter != 0))
            {
                return _counter-- == 0 && TimeOut();
            }

            return ClockWithStages();
        }

        /// <summary>
        /// How many of the coming clocks change nothing but the counter.
        /// </summary>
        /// <param name="shiftWaits">
        /// True when the shift register waits for the clock this timer makes.
        /// </param>
        /// <returns>
        /// The number of clocks.
        /// </returns>
        public long QuietClocks(bool shiftWaits)
        {
            if (_reloadLow)
            {
                return 0;
            }

            if (_countsPulses)
            {
                return _countNext || _pin != _pinSeen ? 0 : long.MaxValue;
            }

            long notCounted = _countNext ? 0 : 1;
            if (_clocksShift)
            {
                long low = (byte)_counter;
                if (shiftWaits)
                {
                    return low + notCounted;
                }

                return _isArmed ? low + ((_counter >> 8) * LowRound) + notCounted : long.MaxValue;
            }

            return _isArmed ? _counter + notCounted : long.MaxValue;
        }

        /// <summary>
        /// Lets clocks pass in which the timer only counts.
        /// </summary>
        /// <param name="clocks">
        /// How many: no more than <see cref="QuietClocks"/>.
        /// </param>
        public void Skip(long clocks)
        {
            if (_countsPulses || clocks == 0)
            {
                return;
            }

            if (!_countNext)
            {
                _countNext = true;
                clocks--;
                FindStages();
            }

            if (_clocksShift)
            {
                SkipLowRounds(clocks);
            }
            else
            {
                _counter -= (ushort)clocks;
            }
        }

        // The low byte alone goes latch, ..., 1, 0, $FF, latch.
        private long LowRound => _latchLow + 2L;

        // The low byte goes round and round, and every round takes one from the high byte.
        private void SkipLowRounds(long clocks)
        {
            while (clocks > 0)
            {
                if (_reloadLow)
                {
                    long rounds = clocks / LowRound;
                    _counter -= (ushort)(rounds << 8);
                    clocks -= rounds * LowRound;
                    if (clocks == 0)
                    {
                        return;
                    }
                }
                else if (clocks <= (byte)_counter)
                {
                    _counter -= (ushort)clocks;
                    return;
                }
                else
                {
                    clocks -= (byte)_counter;
                    _counter &= 0xFF00;
                }

                ClockWithStages();
                clocks--;
            }
        }

        private void FindStages()
        {
            _onlyCounts = _countNext && !_countsPulses && !_reloadLow && !ClocksShiftNow;
        }

        private bool ClockWithStages()
        {
            bool setsFlag = MoveStages();
            FindStages();
            return setsFlag;
        }

        private bool MoveStages()
        {
            // PB6 is looked at now; what was found is counted in the next clock.
            bool countNow = _countNext;
            _countNext = !_countsPulses || (_pinSeen && !_pin);
            _pinSeen = _pin;

            ClocksShiftNow = _reloadLow;
            if (_reloadLow)
            {
                _reloadLow = false;
                _counter = (ushort)((_counter & 0xFF00) | _latchLow);
                return false;
            }

            return countNow && CountDown();
        }

        private bool CountDown()
        {
            _counter--;
            _reloadLow = _clocksShift && (byte)_counter == 0xFF;
            return _counter == 0xFFFF && TimeOut();
        }

        // The counter has gone from 0 to $FFFF. One write of the high byte gives one flag.
        private bool TimeOut()
        {
            bool setsFlag = _isArmed;
            _isArmed = false;
            return setsFlag;
        }
    }
}
