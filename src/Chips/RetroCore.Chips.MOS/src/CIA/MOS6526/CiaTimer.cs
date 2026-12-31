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
    /// One of the two interval timers of the CIA: a 16-bit latch, a 16-bit counter that counts down
    /// from it, and the control register.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// What the registers and the control bits do is in the MOS 6526 data sheet, "Interval Timers",
    /// and for the 8520 in the Amiga Hardware Reference Manual, appendix F. The data sheet gives no
    /// clocks. Those are the ones the timer programs of the C64 test collection ask for (cia-timer,
    /// reload0, pb6pb7, CIA-AcountsB), whose tables were recorded on real machines.
    /// <para><b>How a count gets to the counter</b></para>
    /// A count is asked for in one clock and changes the counter two clocks later. The counts on their
    /// way stand in a small shift register, one bit for each clock. The chip looks for a zero in the
    /// counter one step before the counter: when the counter is zero and one more count is about to
    /// reach it, the timer has run out. The latch then goes into the counter in that same clock, and
    /// the count that was about to come is used up by that. So the zero itself is never seen while the
    /// timer runs, the latch value stays for two clocks, and the period is the latch plus one.
    /// With a zero in the latch the timer runs out in every clock.
    /// <para><b>The latch is open while the counter loads</b></para>
    /// In the clock of a load the latch is joined to the counter, so a byte the CPU writes to the latch in that
    /// clock gets into the counter as well (cia1ta, reload0).
    /// </remarks>
    internal sealed class CiaTimer
    {
        /// <summary>Control bit 0: the timer runs.</summary>
        internal const byte Start = 0x01;

        /// <summary>Control bit 1: the output is on a port B pin.</summary>
        internal const byte PortBOn = 0x02;

        /// <summary>Control bit 2: the output changes at each underflow; when clear it is high for one clock.</summary>
        internal const byte Toggle = 0x04;

        /// <summary>Control bit 3: the timer stops when it has run out once.</summary>
        internal const byte OneShot = 0x08;

        /// <summary>Control bit 4: load the counter from the latch now. It is not stored and reads as 0.</summary>
        internal const byte ForceLoad = 0x10;

        // Where a count stands after the clock's shift: asked for in this clock, about to reach the
        // counter in the next one, at the counter now.
        private const int CountAsked = 1;
        private const int CountNext = 2;
        private const int CountNow = 4;
        private const int AllCounts = CountAsked | CountNext | CountNow;

        // Whether the timer ran in one-shot mode in this clock and in the one before it.
        private const int OneShotSeen = 3;

        // A forced load moves up one bit with each clock: asked for in bit 0, done when it gets to bit 2.
        private const int LoadDue = 4;

        /// <summary>The value the counter starts from.</summary>
        internal ushort Latch = 0xFFFF;

        /// <summary>The counter, as a read of the timer registers shows it.</summary>
        internal ushort Counter = 0xFFFF;

        /// <summary>True when the timer ran out in the last clock.</summary>
        internal bool Underflow;

        /// <summary>The flip-flop that turns over at each underflow, whether or not it is on a pin.</summary>
        internal bool ToggleLevel;

        /// <summary>
        /// True on the 8520: writing the high latch byte in one-shot mode loads the counter and starts
        /// the timer (Amiga Hardware Reference Manual, appendix F).
        /// </summary>
        internal bool HighByteStartsOneShot;

        private byte _control;
        private bool _countClocks;
        private int _feed;            // CountAsked while the timer runs and counts clocks, else 0
        private int _counts;          // the counts on their way
        private int _loads;           // a forced load on its way
        private bool _loading;        // the counter took the latch in this clock, and still follows it
        private int _oneShots;        // one-shot mode in the last clocks, the newest in bit 0

        /// <summary>The control register as it reads: without the load bit.</summary>
        internal byte Control => _control;

        /// <summary>The level of the timer output.</summary>
        internal bool Output => (_control & Toggle) != 0 ? ToggleLevel : Underflow;

        /// <summary>True when the output takes the place of a port B bit.</summary>
        internal bool DrivesPortB => (_control & PortBOn) != 0;

        /// <summary>True while the start bit is on.</summary>
        internal bool Running => (_control & Start) != 0;

        private bool RunsOnce => (_control & (OneShot | Start)) == (OneShot | Start);

        /// <summary>
        /// Writes the control register.
        /// </summary>
        /// <param name="value">The byte written.</param>
        /// <param name="countClocks">
        /// True when the input bits choose the system clock, false when each count comes from outside
        /// (<see cref="Step"/>).
        /// </param>
        internal void WriteControl(byte value, bool countClocks)
        {
            if ((value & Start) != 0 && !Running)
            {
                ToggleLevel = true;   // data sheet: the toggle output is set high when the timer is started
            }
            if ((value & ForceLoad) != 0)
            {
                _loads |= 1;
            }
            _control = (byte)(value & ~ForceLoad);
            _countClocks = countClocks;
            _feed = Running && countClocks ? CountAsked : 0;
        }

        /// <summary>
        /// Writes the low byte of the latch.
        /// </summary>
        /// <param name="value">The byte written.</param>
        internal void WriteLow(byte value)
        {
            Latch = (ushort)((Latch & 0xFF00) | value);
            if (_loading)
            {
                Counter = Latch;
            }
        }

        /// <summary>
        /// Writes the high byte of the latch, which also loads the counter of a stopped timer.
        /// </summary>
        /// <remarks>
        /// The load is done at once. If it takes a clock or two on the chip, no program can see that:
        /// the CPU needs longer to its next access.
        /// </remarks>
        /// <param name="value">The byte written.</param>
        internal void WriteHigh(byte value)
        {
            Latch = (ushort)((value << 8) | (Latch & 0xFF));
            bool starts = HighByteStartsOneShot && (_control & OneShot) != 0;
            if (!Running || starts)
            {
                Load();
            }
            else if (_loading)
            {
                Counter = Latch;
            }
            if (starts)
            {
                WriteControl((byte)(_control | Start), _countClocks);
            }
        }

        /// <summary>
        /// Asks for one count, for an event outside: an edge of the CNT pin, or timer A running out
        /// for timer B. A stopped timer takes no notice.
        /// </summary>
        internal void Step()
        {
            if (Running)
            {
                _counts |= CountAsked;
            }
        }

        /// <summary>
        /// Says how many of the next clocks only count, or change nothing at all.
        /// </summary>
        /// <returns>
        /// The clocks before the one in which the timer runs out; 0 while a change is on its way;
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/> when nothing makes it count.
        /// </returns>
        internal long ClocksUntilWork()
        {
            // The shift registers have to be steady: a clock then shifts in what it shifts out.
            int steadyCounts = _feed != 0 ? AllCounts : 0;
            int steadyOneShots = RunsOnce ? OneShotSeen : 0;
            if (_counts != steadyCounts || _loads != 0 || _loading || _oneShots != steadyOneShots)
            {
                return 0;
            }
            if (_feed == 0)
            {
                return IWakeableDevice.NoWorkUntilWoken;
            }
            return Counter == 0 ? 0 : Counter - 1;
        }

        /// <summary>
        /// Does what <see cref="Clock"/> would do in this many clocks, all at once.
        /// </summary>
        /// <param name="clocks">The clocks, at most what <see cref="ClocksUntilWork"/> gave.</param>
        internal void Skip(long clocks)
        {
            Underflow = false;
            _loading = false;
            if (_feed != 0)
            {
                Counter -= (ushort)clocks;
            }
        }

        /// <summary>
        /// Runs one clock.
        /// </summary>
        internal void Clock()
        {
            _counts = ((_counts << 1) & AllCounts) | _feed;
            _oneShots = ((_oneShots << 1) & OneShotSeen) | (RunsOnce ? 1 : 0);
            Underflow = false;
            _loading = false;

            if ((_counts & CountNow) != 0 && Counter != 0)
            {
                Counter--;
            }
            if (Counter == 0 && (_counts & CountNext) != 0)
            {
                RunOut();
            }
            if (_loads != 0)
            {
                _loads <<= 1;
                if ((_loads & LoadDue) != 0)
                {
                    _loads &= ~LoadDue;
                    Load();
                }
            }
        }

        // The timer has run out: tell so, start again from the latch, and stop in one-shot mode. The
        // mode is still felt in the first clock after its bit was cleared, not in the second (flipos).
        private void RunOut()
        {
            Underflow = true;
            ToggleLevel = !ToggleLevel;
            Load();
            if (_oneShots != 0)
            {
                _control = (byte)(_control & ~Start);
                _feed = 0;
                _counts = 0;
            }
        }

        // The latch goes into the counter. The count that would reach the counter next is used up by it.
        private void Load()
        {
            Counter = Latch;
            _loading = true;
            _counts &= ~CountNext;
        }
    }
}
