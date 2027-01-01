//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.MOS.CIA.MOS6526
{
    /// <summary>
    /// What a timer counts: bits 5 and 6 of its control register.
    /// </summary>
    internal enum CiaTimerSource
    {
        /// <summary>
        /// The clock of the chip.
        /// </summary>
        Clock = 0,

        /// <summary>
        /// Rising edges of the CNT pin.
        /// </summary>
        CountPin = 1,

        /// <summary>
        /// Underflows of timer A.
        /// </summary>
        TimerA = 2,

        /// <summary>
        /// Underflows of timer A while the CNT pin is high.
        /// </summary>
        TimerAWhileCountHigh = 3,
    }

    /// <summary>
    /// One timer: a 16-bit latch, and a counter that goes down from it to 0 and starts again.
    /// </summary>
    /// <remarks>
    /// <para>
    /// MOS 6526 data sheet, section Interval timers. The delays are not in it. They are what the programs cia1ta,
    /// cia1tb123, cia1tab, oneshot, flipos and reload0 of the C64 test programs have recorded on real machines.
    /// </para>
    /// Two short chains make all the delays:
    /// <code>
    ///   counts:  source and run bit  ->  _countAfterNext  ->  _countNext  ->  counter
    ///   load:    bit 4 written       ->  _loadWritten     ->  _loadNext   ->  counter
    /// </code>
    /// A load takes the place of the count behind it. That is why the latch value shows for two clocks.
    /// </remarks>
    internal sealed class CiaTimer
    {
        private const int RunBit = (int)CraFlags.START;
        private const int OnPinBit = (int)CraFlags.PBON;
        private const int ToggleBit = (int)CraFlags.OUTMODE;
        private const int OneShotBit = (int)CraFlags.RUNMODE;
        private const int LoadBit = (int)CraFlags.LOAD;

        private readonly bool _highByteStartsOneShot;
        private readonly byte _controlBits;

        private byte _control;              // as stored, without the run bit and the load bit
        private ushort _latch;
        private ushort _counter;

        private bool _running;
        private bool _countAfterNext;
        private bool _countNext;

        private bool _loadWritten;
        private bool _loadNext;
        private bool _loading;              // the counter takes the latch in this clock

        private bool _oneShot;
        private bool _oneShotBefore;        // the mode bit as it was one clock earlier
        private bool _toggle;

        private bool _isSettled;            // nothing is on its way in the chains: the timer counts or stands still

        /// <summary>
        /// Makes a timer.
        /// </summary>
        /// <param name="highByteStartsOneShot">
        /// Writing the high byte in one-shot mode starts the timer (8520).
        /// </param>
        /// <param name="controlBits">
        /// The bits of the control register that exist.
        /// </param>
        public CiaTimer(bool highByteStartsOneShot, byte controlBits)
        {
            _highByteStartsOneShot = highByteStartsOneShot;
            _controlBits = (byte)(controlBits & ~(RunBit | LoadBit));
            Reset();
        }

        /// <summary>
        /// The counter ran out in this clock.
        /// </summary>
        public bool Underflow { get; private set; }

        /// <summary>
        /// What the timer counts.
        /// </summary>
        public CiaTimerSource Source { get; private set; }

        /// <summary>
        /// The count as the program reads it.
        /// </summary>
        public ushort Counter => _counter;

        /// <summary>
        /// The control register as the program reads it. The load bit is not stored.
        /// </summary>
        public byte Control => (byte)(_control | (_running ? RunBit : 0));

        /// <summary>
        /// The timer is on its pin of port B.
        /// </summary>
        public bool IsOnPin => (_control & OnPinBit) != 0;

        /// <summary>
        /// The level of that pin: the stored one, or high in the clock of an underflow only.
        /// </summary>
        public bool PinLevel => (_control & ToggleBit) != 0 ? _toggle : Underflow;

        /// <summary>
        /// A pulse is on the pin; it ends with the next clock.
        /// </summary>
        public bool PulseIsOnPin => Underflow && (_control & (OnPinBit | ToggleBit)) == OnPinBit;

        /// <summary>
        /// Stops the timer and sets latch and counter to $FFFF.
        /// </summary>
        public void Reset()
        {
            _control = 0;
            Source = CiaTimerSource.Clock;
            _latch = 0xFFFF;
            _counter = 0xFFFF;
            _running = false;
            _countAfterNext = false;
            _countNext = false;
            _loadWritten = false;
            _loadNext = false;
            _loading = false;
            _oneShot = false;
            _oneShotBefore = false;
            _toggle = false;
            _isSettled = true;
            Underflow = false;
        }

        /// <summary>
        /// One clock.
        /// </summary>
        /// <param name="pulse">
        /// A pulse has come from the CNT pin or timer A, whichever the timer counts.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Clock(bool pulse)
        {
            // Most clocks: one count, or none.
            if (_isSettled && !pulse)
            {
                if (!_countNext)
                {
                    return;
                }
                if (_counter > 1)
                {
                    _counter--;
                    return;
                }
            }
            MoveChains(pulse);
        }

        // One clock, all of it.
        private void MoveChains(bool pulse)
        {
            // The count at the end of its chain reaches the counter, and the chain moves on.
            if (_countNext)
            {
                _counter--;
            }
            _countNext = _countAfterNext;
            _countAfterNext = _running && (Source == CiaTimerSource.Clock || pulse);

            // A counter at 0 runs out as soon as one more count is on its way. When the clock is counted there
            // always is one, and the 0 is never seen.
            bool underflow = _counter == 0 && _countNext;
            bool load = _loadNext || underflow;
            _loadNext = _loadWritten;
            _loadWritten = false;
            Underflow = underflow;
            _loading = load;
            if (underflow)
            {
                RunOut();
            }
            if (load)
            {
                _counter = _latch;
                _countNext = false;
            }
            _isSettled = !load && !_loadNext && _countNext == _countAfterNext && _countNext == CountsClock
                && _oneShotBefore == _oneShot;
            _oneShotBefore = _oneShot;
        }

        /// <summary>
        /// Clocks in which the timer does nothing but count.
        /// </summary>
        /// <returns>
        /// How many; <see cref="IWakeableDevice.NoWorkUntilWoken"/> when it stands still.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!_isSettled)
            {
                return 0;
            }
            if (!_countNext)
            {
                return IWakeableDevice.NoWorkUntilWoken;
            }

            // The clock after them brings the underflow.
            return _counter > 1 ? _counter - 1 : 0;
        }

        /// <summary>
        /// Lets clocks go by, no more than <see cref="ClocksUntilWork"/> has said.
        /// </summary>
        /// <param name="clocks">
        /// How many, at least 1.
        /// </param>
        public void Skip(long clocks)
        {
            if (_countNext)
            {
                _counter -= (ushort)clocks;
            }
        }

        /// <summary>
        /// Writes the low byte of the latch.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteLow(byte value) => WriteLatch((ushort)((_latch & 0xFF00) | value));

        /// <summary>
        /// Writes the high byte of the latch. A stopped timer takes the whole latch into its counter.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteHigh(byte value)
        {
            WriteLatch((ushort)((_latch & 0x00FF) | (value << 8)));
            if (_highByteStartsOneShot && _oneShot)
            {
                // 8520 specification 1.5.7: as if load and start were written to the control register.
                Start();
                _loadWritten = true;
                _isSettled = false;
            }
            else if (!_running)
            {
                // In the chip the load goes through its chain and shows two clocks later. No processor can read the
                // counter or start the timer sooner than that, so it is done here at once.
                _counter = _latch;
                _countNext = false;
                _countAfterNext = false;
            }
        }

        /// <summary>
        /// Writes the control register.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <param name="source">
        /// What the timer counts from now on.
        /// </param>
        public void WriteControl(byte value, CiaTimerSource source)
        {
            _control = (byte)(value & _controlBits);
            Source = source;
            _oneShot = (value & OneShotBit) != 0;

            // Of two writes in two clocks in a row, the load bit of the second one counts.
            _loadNext = false;
            _loadWritten = (value & LoadBit) != 0;
            _isSettled = false;

            if ((value & RunBit) == 0)
            {
                _running = false;
            }
            else
            {
                Start();
            }
        }

        private bool CountsClock => _running && Source == CiaTimerSource.Clock;

        // The stored level of the pin goes high when the run bit goes from 0 to 1.
        private void Start()
        {
            _toggle |= !_running;
            _running = true;
        }

        // The latch is open into the counter in the clock in which the counter takes it.
        private void WriteLatch(ushort value)
        {
            _latch = value;
            if (_loading)
            {
                _counter = value;
            }
        }

        // One-shot mode stops the timer. The bit is felt with the one of the clock before, so clearing it one clock
        // before the underflow is too late.
        private void RunOut()
        {
            _toggle = !_toggle;
            if (_oneShot || _oneShotBefore)
            {
                _running = false;
                _countAfterNext = false;
            }
        }
    }
}
