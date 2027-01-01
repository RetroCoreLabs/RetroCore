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
    /// Timer 1: a 16-bit counter that always counts, the latch it is loaded from, and the level it
    /// can put on PB7.
    /// </summary>
    /// <remarks>
    /// With N written in clock W the counter shows N in W+1, N-1 in W+2, 0 in W+N+1 and $FFFF in
    /// W+N+2. That is the time-out. In W+N+3 it shows the latch again, in one-shot mode too.
    /// </remarks>
    internal sealed class ViaTimer1
    {
        private ushort _counter = 0xFFFF;
        private ushort _latch = 0xFFFF;
        private Step _next;
        private bool _isArmed;              // the next time-out sets the flag
        private bool _isFreeRunning;        // register 11 bit 6
        private bool _drivesPin;            // register 11 bit 7
        private bool _pinLevel = true;

        /// <summary>
        /// The counter.
        /// </summary>
        public ushort Counter => _counter;

        /// <summary>
        /// The latch.
        /// </summary>
        public ushort Latch => _latch;

        /// <summary>
        /// True when PB7 shows <see cref="PinLevel"/> and not its port bit.
        /// </summary>
        public bool DrivesPin => _drivesPin;

        /// <summary>
        /// The level for PB7. It rests high while the timer does not drive the pin.
        /// </summary>
        public bool PinLevel => _pinLevel;

        /// <summary>
        /// How many of the coming clocks change nothing but the counter.
        /// </summary>
        public long QuietClocks
        {
            get
            {
                if (!_isArmed)
                {
                    return long.MaxValue;
                }

                return _next switch
                {
                    Step.Count => _counter,
                    Step.Hold => _counter + 1L,
                    _ => _latch + 1L,
                };
            }
        }

        /// <summary>
        /// The reset pin: a time-out that was awaited sets no flag. Counter and latch stay as they are.
        /// </summary>
        public void Reset()
        {
            _isArmed = false;
            SetMode(isFreeRunning: false, drivesPin: false);
        }

        /// <summary>
        /// Sets bits 6 and 7 of register 11.
        /// </summary>
        /// <param name="isFreeRunning">
        /// Bit 6. It matters only at a time-out.
        /// </param>
        /// <param name="drivesPin">
        /// Bit 7.
        /// </param>
        public void SetMode(bool isFreeRunning, bool drivesPin)
        {
            _isFreeRunning = isFreeRunning;
            _drivesPin = drivesPin;
            _pinLevel |= !drivesPin;
        }

        /// <summary>
        /// Writes the low byte of the latch.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteLatchLow(byte value)
        {
            _latch = (ushort)((_latch & 0xFF00) | value);
        }

        /// <summary>
        /// Writes the high byte of the latch.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteLatchHigh(byte value)
        {
            _latch = (ushort)((value << 8) | (_latch & 0x00FF));
        }

        /// <summary>
        /// Writes the high byte of the latch and starts the timer: the latch goes to the counter, the
        /// next time-out will set the flag, and PB7 goes low when the timer drives it.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void Start(byte value)
        {
            WriteLatchHigh(value);
            _counter = _latch;
            _next = Step.Hold;
            _isArmed = true;
            _pinLevel = !_drivesPin;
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
            if (_next == Step.Count)
            {
                return _counter-- == 0 && TimeOut();
            }

            if (_next == Step.Reload)
            {
                _counter = _latch;
            }

            _next = Step.Count;
            return false;
        }

        /// <summary>
        /// Lets clocks pass in which the timer only counts.
        /// </summary>
        /// <param name="clocks">
        /// How many: no more than <see cref="QuietClocks"/>.
        /// </param>
        public void Skip(long clocks)
        {
            if (_next == Step.Count && clocks <= _counter)
            {
                _counter -= (ushort)clocks;
                return;
            }

            SkipPastZero(clocks);
        }

        // A timer that awaits nothing goes round and round: latch, ..., 1, 0, $FFFF, latch.
        private void SkipPastZero(long clocks)
        {
            while (clocks > 0 && (_next != Step.Count || clocks > _counter))
            {
                if (_next == Step.Count)
                {
                    clocks -= _counter;
                    _counter = 0;
                }
                else if (_next == Step.Reload)
                {
                    clocks %= _latch + 2L;  // whole rounds end where they began
                    if (clocks == 0)
                    {
                        return;
                    }
                }

                Clock();
                clocks--;
            }

            _counter -= (ushort)clocks;
        }

        // The counter has gone from 0 to $FFFF. In one-shot mode one write of the high byte gives one
        // flag; clearing the flag alone brings no second one.
        private bool TimeOut()
        {
            _next = Step.Reload;
            if (!_isArmed)
            {
                return false;
            }

            _isArmed = _isFreeRunning;
            _pinLevel = !_drivesPin || !_pinLevel;
            return true;
        }

        // What the next clock does to the counter.
        private enum Step
        {
            Count,   // one down
            Hold,    // it was loaded by the processor and shows that value for one clock
            Reload,  // it went past zero: take the latch
        }
    }
}
