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
    /// MOS 6522 VIA Timer (Timer 1 or Timer 2).
    /// Decrements the 16-bit counter on each clock cycle.
    /// Sets the IFR flag on underflow (counter transitions 0x0000 → 0xFFFF).
    /// </summary>
    internal class Timer
    {
        // ── 16-bit counter (T1CH:T1CL or T2CH:T2CL) ──
        int _counter;

        // ── 16-bit latch (T1LH:T1LL — Timer 2 only uses low latch) ──
        int _latch;

        // ── State ──
        bool _running;
        bool _underflowed; // Set on underflow, cleared when IFR is read/acknowledged
        bool _freeRunning; // True = free-running mode (Timer 1 with ACR bit 6)

        /// <summary>
        /// True when the timer has underflowed since the last acknowledgment.
        /// Used by the VIA to set the IFR Timer1/Timer2 bit.
        /// </summary>
        public bool HasUnderflowed => _underflowed;

        /// <summary>
        /// True if the timer is currently counting down.
        /// </summary>
        public bool IsRunning => _running;

        /// <summary>
        /// Read the low byte of the counter. On real hardware, this clears
        /// the timer's IFR flag.
        /// </summary>
        public byte ReadCounterLow()
        {
            _underflowed = false;
            return (byte)(_counter & 0xFF);
        }

        /// <summary>
        /// Debug-safe read of the counter low byte. Returns the same value as
        /// <see cref="ReadCounterLow"/> but does NOT clear the underflow flag,
        /// so the Cli chip browser can inspect the timer without disturbing it.
        /// </summary>
        /// <returns>Low byte of the current counter.</returns>
        public byte PeekCounterLow() => (byte)(_counter & 0xFF);

        /// <summary>
        /// Read the high byte of the counter.
        /// </summary>
        public byte ReadCounterHigh()
        {
            return (byte)((_counter >> 8) & 0xFF);
        }

        /// <summary>
        /// Write the low byte of the latch. Does NOT start the timer.
        /// (Timer 1: T1L-L write, Timer 2: T2C-L write stores latch)
        /// </summary>
        public void WriteLatchLow(byte value)
        {
            _latch = (_latch & 0xFF00) | value;
        }

        /// <summary>
        /// Write the high byte of the latch. Does NOT start the timer.
        /// (Timer 1: T1L-H write)
        /// </summary>
        public void WriteLatchHigh(byte value)
        {
            _latch = (_latch & 0x00FF) | (value << 8);
        }

        /// <summary>
        /// Write the high byte of the counter. This STARTS the timer:
        /// loads the counter from the latches and clears the underflow flag.
        /// (Timer 1: T1C-H write, Timer 2: T2C-H write)
        /// </summary>
        /// <param name="value">High byte value.</param>
        /// <param name="freeRunning">True for free-running mode (Timer 1 with ACR bit 6).</param>
        public void WriteCounterHigh(byte value, bool freeRunning)
        {
            _latch = (_latch & 0x00FF) | (value << 8);
            _counter = _latch;
            _running = true;
            _underflowed = false;
            _freeRunning = freeRunning;
        }

        /// <summary>
        /// Write the low byte directly to the counter (used for T1C-L write
        /// which loads the low latch on real hardware).
        /// </summary>
        public void WriteCounterLow(byte value)
        {
            _latch = (_latch & 0xFF00) | value;
        }

        /// <summary>
        /// Set the one-shot / free-running (continuous) mode LIVE, as ACR bit 6 selects.
        /// </summary>
        /// <remarks>
        /// On the real 6522 the reload-vs-stop decision at underflow reads ACR bit 6 at
        /// that instant, not the value latched when the timer was armed. So writing the
        /// ACR must update this immediately — otherwise a timer armed in continuous mode
        /// keeps auto-reloading after the program switches ACR to one-shot (this was the
        /// BBC Exile raster-split roll: the OS armed T1 continuous, the game switched ACR
        /// to one-shot without re-arming, and the timer must then stop at the next
        /// underflow instead of free-running at 100 Hz).
        /// </remarks>
        /// <param name="freeRunning">True = continuous (ACR bit 6 set); false = one-shot.</param>
        public void SetFreeRunning(bool freeRunning)
        {
            _freeRunning = freeRunning;
        }

        /// <summary>
        /// Advance the timer by one clock cycle.
        /// Returns true if the timer underflowed on this cycle.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Clock()
        {
            if (!_running)
                return false;

            _counter--;

            if (_counter < 0)
            {
                // Underflow: counter went from 0x0000 to 0xFFFF (or below)
                _underflowed = true;

                if (_freeRunning)
                {
                    // Free-running: reload from latches and keep running
                    _counter = _latch;
                }
                else
                {
                    // One-shot: let counter continue free-running (wraps to 0xFFFF)
                    // but don't generate another interrupt until restarted
                    _counter = 0xFFFF;
                    _running = false;
                }

                return true; // Underflow occurred
            }

            return false;
        }

        /// <summary>
        /// How many of the next clocks only count down.
        /// </summary>
        /// <returns>
        /// The clocks before the one that underflows; <see cref="long.MaxValue"/> for a timer that stands
        /// still.
        /// </returns>
        public long QuietClocks()
        {
            return _running ? _counter : long.MaxValue;
        }

        /// <summary>
        /// Counts down by several clocks at once.
        /// </summary>
        /// <param name="clocks">Not more than <see cref="QuietClocks"/>.</param>
        public void Skip(long clocks)
        {
            if (_running) _counter -= (int)clocks;
        }

        /// <summary>
        /// Decrement the timer counter by one external pulse (used by Timer 2
        /// in PB6 pulse-counting mode, ACR bit 5 = 1). Does not require the
        /// timer to be in the running state — the counter decrements on every
        /// external pulse regardless.
        /// </summary>
        /// <returns>True if the timer underflowed on this pulse.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ExternalPulse()
        {
            _counter--;
            if (_counter < 0)
            {
                _underflowed = true;
                _counter = 0xFFFF;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Reset the timer to initial state.
        /// </summary>
        public void Reset()
        {
            _counter = 0;
            _latch = 0;
            _running = false;
            _underflowed = false;
            _freeRunning = false;
        }

        /// <summary>
        /// Stop the timer without clearing counter/latch values.
        /// Per Rockwell spec: reset preserves timer values but stops counting.
        /// </summary>
        public void Stop()
        {
            _running = false;
            _underflowed = false;
            _freeRunning = false;
        }

        /// <summary>
        /// Clear the underflow flag (called when IFR is acknowledged).
        /// </summary>
        public void ClearUnderflow()
        {
            _underflowed = false;
        }
    }
}
