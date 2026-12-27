//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// One of the two 16-bit interval timers of the CIA, run one clock at a time.
    /// </summary>
    /// <remarks>
    /// A change of the control register passes through a few clocks before it is felt: counting
    /// starts and stops two clocks later, a forced load happens two clocks later, and one-shot mode
    /// counts for two clocks after it is switched off. The data sheet does not give these delays;
    /// other implementations agree on them, and the cia-timer, reload0 and dd0dtest programs of the
    /// C64 test collection check them.
    /// </remarks>
    internal sealed class CiaTimer
    {
        internal const byte Start = 0x01;
        internal const byte PortBOn = 0x02;
        internal const byte Toggle = 0x04;
        internal const byte OneShot = 0x08;
        internal const byte ForceLoad = 0x10;

        /// <summary>The value the counter is loaded with.</summary>
        internal ushort Latch = 0xFFFF;

        /// <summary>The value the CPU reads: $FFFF after a reset.</summary>
        internal ushort Counter = 0xFFFF;

        /// <summary>High for the one clock in which the counter ran out.</summary>
        internal bool Underflow;

        /// <summary>Changes with every underflow; the toggle form of the port B output.</summary>
        internal bool ToggleLevel;

        /// <summary>
        /// True on the 8520: in one-shot mode a write to the high byte loads and starts the timer
        /// (Amiga Hardware Reference Manual, appendix F, "One-Shot/Continuous").
        /// </summary>
        internal bool HighByteStartsOneShot;

        private byte _control;
        private bool _countClocks = true;
        private bool _running;          // the start bit; one-shot mode clears it
        private bool _step;             // one count asked for from outside, for the next clock
        private bool _countNext, _countNow;
        private bool _loadAsked, _loadNext, _loadNow;
        private bool _oneShotNext, _oneShotNow;

        /// <summary>The control register as the CPU reads it: the load bit is always 0.</summary>
        internal byte Control => (byte)((_control & ~(Start | ForceLoad)) | (_running ? Start : 0));

        /// <summary>The level this timer puts on its port B pin.</summary>
        internal bool Output => (_control & Toggle) != 0 ? ToggleLevel : Underflow;

        /// <summary>True when the timer drives its port B pin.</summary>
        internal bool DrivesPortB => (_control & PortBOn) != 0;

        /// <summary>True while the start bit is set.</summary>
        internal bool Running => _running;

        /// <summary>Writes the control register.</summary>
        /// <param name="value">Value written.</param>
        /// <param name="countClocks">True when the register selects the clock as what is counted.</param>
        internal void WriteControl(byte value, bool countClocks)
        {
            // The toggle output goes high when the timer is started.
            if ((value & Start) != 0 && (_control & Start) == 0)
            {
                ToggleLevel = true;
            }
            _control = value;
            _countClocks = countClocks;
            _running = (value & Start) != 0;
            _loadAsked = (value & ForceLoad) != 0;
        }

        /// <summary>Writes the low byte of the latch.</summary>
        /// <param name="value">Value written.</param>
        internal void WriteLow(byte value)
        {
            Latch = (ushort)((Latch & 0xFF00) | value);
            if (_loadNow)
            {
                Counter = (ushort)((Counter & 0xFF00) | value);
            }
        }

        /// <summary>Writes the high byte of the latch. A stopped timer is loaded with it.</summary>
        /// <param name="value">Value written.</param>
        internal void WriteHigh(byte value)
        {
            Latch = (ushort)((Latch & 0x00FF) | (value << 8));
            if (_loadNow || !_running)
            {
                Counter = Latch;
            }
            if (HighByteStartsOneShot && (_control & OneShot) != 0)
            {
                Counter = Latch;
                if (!_running) ToggleLevel = true;   // as for a start through the control register
                _running = true;
            }
        }

        /// <summary>Asks for one count on the next clock, when the timer counts something else than clocks.</summary>
        internal void Step()
        {
            _step = _running;
        }

        /// <summary>
        /// How many of the next clocks only count, or change nothing at all: see
        /// <see cref="IWakeableDevice.ClocksUntilWork"/>.
        /// </summary>
        /// <returns>The clocks <see cref="Skip"/> can take the place of.</returns>
        internal long ClocksUntilWork()
        {
            // A change of one-shot mode need not be waited for: the clock that ends the sleep moves it on
            // before it looks at it.
            if (Underflow || _loadAsked || _loadNext || _loadNow || _step)
            {
                return 0;
            }
            bool counts = _running && _countClocks;
            if (_countNow != counts || _countNext != counts)
            {
                return 0;
            }
            // The clock that takes the counter to 0 is work; the one that takes it to 1 is not.
            return !counts ? IWakeableDevice.NoWorkUntilWoken : Counter > 1 ? Counter - 1 : 0;
        }

        /// <summary>Does what so many clocks do, no more than <see cref="ClocksUntilWork"/> says.</summary>
        /// <param name="clocks">The number of clocks.</param>
        internal void Skip(long clocks)
        {
            if (_countNow)
            {
                Counter -= (ushort)clocks;
            }
        }

        /// <summary>Runs one clock.</summary>
        internal void Clock()
        {
            // The common case: running freely, nothing under way.
            if (_countNow && _countNext && _running && Counter > 1 && !_loadAsked && !_loadNext && !_loadNow
                && !_step && _countClocks)
            {
                Counter--;
                Underflow = false;
                _oneShotNow = _oneShotNext;
                _oneShotNext = (_control & OneShot) != 0;
                return;
            }

            if (_countNow && Counter != 0)
            {
                Counter--;
            }

            _countNow = _countNext || (_step && _running);
            _countNext = _running && _countClocks;
            _loadNow = _loadNext;
            _loadNext = _loadAsked;
            _oneShotNow = _oneShotNext;
            _oneShotNext = (_control & OneShot) != 0;
            _step = false;
            _loadAsked = false;

            Underflow = Counter == 0 && _countNow;
            if (Underflow)
            {
                ToggleLevel = !ToggleLevel;
                _loadNow = true;
                if (_oneShotNow || _oneShotNext)
                {
                    _running = false;
                    _countNext = false;
                }
            }
            if (_loadNow)
            {
                Counter = Latch;
                _countNow = false;
            }
        }
    }
}
