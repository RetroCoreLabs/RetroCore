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
    /// A 16-bit counter of the 6522: timer 1 or timer 2.
    /// </summary>
    /// <remarks>
    /// <para>The counter never stops. It is loaded with N by a write, still shows N in the clock after it, then
    /// counts down, and times out in the clock in which it goes from $0000 to $FFFF: N+2 clocks after the write
    /// (R6522 data sheet, Figures 15 and 18: N + 1.5 clocks to the interrupt line).</para>
    /// <para>After that timer 1 takes the value of its latch and timer 2 counts on from $FFFF. Timer 1 does this
    /// in one-shot mode too: the via1 and via2 programs of the C64 test collection read it from real 1541
    /// drives, over and over 1, 0, $FF for a latch of 1. What ends in one-shot mode is the time-out being
    /// reported, until the next write that starts the timer.</para>
    /// <para>While timer 2 is the clock of the shift register, its low byte works like timer 1: it goes from $00
    /// to $FF and then takes its latch, and the high byte goes down by one each time. The time-out is the
    /// moment both are through (via20 and via21 programs, read from real drives).</para>
    /// </remarks>
    internal sealed class Timer
    {
        private readonly bool _reloads;

        // What counter and latch hold at power-on; a reset does not touch them (data sheet, RES). The low byte
        // $FF was read from a real 1541C (timera program of the C64 test collection, which starts timer 1
        // before it writes that latch). The high byte is not known and is taken to be the same.
        private const int PowerOnValue = 0xFFFF;

        private int _counter = PowerOnValue;
        private int _latch = PowerOnValue;

        // The next clock does not count: the counter was loaded by a write.
        private bool _hold;

        // The next count takes the latch over into the counter.
        private bool _reload;

        // The next time-out is reported in one-shot mode.
        private bool _armed;

        private bool _repeats;

        /// <summary>Makes a timer.</summary>
        /// <param name="reloads">True for timer 1, which goes on from its latch after a time-out.</param>
        public Timer(bool reloads)
        {
            _reloads = reloads;
        }

        /// <summary>
        /// Gets or sets a value indicating whether timer 2 is the clock of the shift register, so that its low
        /// byte goes on from the latch by itself.
        /// </summary>
        public bool LowByteReloads { get; set; }

        /// <summary>Gets the low byte of the counter.</summary>
        public byte CounterLow => (byte)_counter;

        /// <summary>Gets the high byte of the counter.</summary>
        public byte CounterHigh => (byte)(_counter >> 8);

        /// <summary>Gets or sets the low byte of the latch.</summary>
        public byte LatchLow
        {
            get => (byte)_latch;
            set => _latch = (_latch & 0xFF00) | value;
        }

        /// <summary>Gets or sets the high byte of the latch. Timer 2 has none.</summary>
        public byte LatchHigh
        {
            get => (byte)(_latch >> 8);
            set => _latch = (_latch & 0x00FF) | (value << 8);
        }

        /// <summary>
        /// Loads the counter and starts it.
        /// </summary>
        /// <param name="high">The high byte; the low byte comes from the latch.</param>
        public void Start(byte high)
        {
            _counter = (high << 8) | (_latch & 0xFF);
            _hold = true;
            _reload = false;
            _armed = true;
        }

        /// <summary>
        /// Chooses between one time-out for each start and one for each turn of the counter. A timer that was not
        /// started since its last single time-out stays quiet in both (via3a program of the C64 test collection).
        /// </summary>
        /// <remarks>
        /// The chip looks at this when the timer times out, so a change works on a timer that is already
        /// counting. The BBC game Exile needs that: the operating system starts timer 1 repeating, and the game
        /// goes over to one-shot without starting it again.
        /// </remarks>
        /// <param name="repeats">True to report every time-out.</param>
        public void SetRepeats(bool repeats)
        {
            _repeats = repeats;
        }

        /// <summary>
        /// Counts one clock.
        /// </summary>
        /// <param name="counts">False while timer 2 counts pulses and leaves the clocks alone.</param>
        /// <returns>True for a time-out that is reported.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Clock(bool counts)
        {
            if (_hold)
            {
                _hold = false;
                return false;
            }
            return counts && Count();
        }

        /// <summary>
        /// Counts one clock, or one pulse on PB6 for timer 2.
        /// </summary>
        /// <returns>True for a time-out that is reported.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Count()
        {
            if (_reload)
            {
                _reload = false;
                _counter = LowByteReloads ? (_counter & 0xFF00) | (_latch & 0xFF) : _latch;
                return false;
            }
            if (_counter > 0)
            {
                _reload = LowByteReloads && (_counter & 0xFF) == 0;
                _counter--;
                return false;
            }
            _counter = 0xFFFF;
            _reload = _reloads || LowByteReloads;
            bool reported = _armed;
            _armed = _repeats && _armed;
            return reported;
        }

        /// <summary>
        /// How many of the next clocks can be counted in one step with <see cref="Skip"/>, with no time-out to
        /// report.
        /// </summary>
        /// <returns>The clocks; <see cref="long.MaxValue"/> when no time-out will be reported.</returns>
        public long QuietClocks()
        {
            if (LowByteReloads) return _hold || _reload ? 0 : _counter & 0xFF;
            if (!_armed) return long.MaxValue;
            return (_hold ? 1 : 0) + (_reload ? 1 + _latch : _counter);
        }

        /// <summary>
        /// Counts several clocks at once.
        /// </summary>
        /// <param name="clocks">Not more than <see cref="QuietClocks"/>.</param>
        /// <param name="counts">False while timer 2 counts pulses and leaves the clocks alone.</param>
        public void Skip(long clocks, bool counts)
        {
            if (clocks > 0 && _hold)
            {
                _hold = false;
                clocks--;
            }
            if (!counts) return;
            if (clocks > 0 && _reload)
            {
                _reload = false;
                _counter = _latch;
                clocks--;
            }
            if (clocks <= _counter)
            {
                _counter -= (int)clocks;
                return;
            }

            // Round the end, with nothing to report. "left" is counted from the clock that shows $FFFF.
            long left = clocks - _counter - 1;
            if (_reloads)
            {
                left %= _latch + 2;             // $FFFF, then the latch down to 0
                _reload = left == 0;
                _counter = left == 0 ? 0xFFFF : _latch - (int)(left - 1);
            }
            else
            {
                _counter = 0xFFFF - (int)(left & 0xFFFF);
            }
        }

        /// <summary>
        /// The reset pin: the counter and the latch keep what they have (data sheet, RES), and no time-out is
        /// reported until the timer is started.
        /// </summary>
        public void Reset()
        {
            _armed = false;
            _repeats = false;
            LowByteReloads = false;
        }
    }
}
