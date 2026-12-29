//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Amd;

namespace RetroCore.Buses.NDBus.Network
{
    /// <summary>
    /// Gives the network chip of an Ethernet II card its 10 MHz clock out of the slower clock the
    /// card is called at.
    /// </summary>
    /// <remarks>
    /// The chip counts its clocks for two things: a frame passes on the cable at one bit a clock
    /// (10 megabits per second), and the transmit ring is looked at every 16,000 clocks (1.6 ms).
    /// The card's clock comes <c>NDBusRTC.TicksPer20Ms</c> times in 20 ms, about 20 chip clocks apart.
    /// </remarks>
    public sealed class LanceClock
    {
        /// <summary>The chip's clock: one bit of a 10 megabit per second cable in each clock.</summary>
        public const int ChipHz = 10_000_000;

        private const int CardHz = NDBusRTC.TicksPer20Ms * 50;

        private readonly Am7990Lance _lance;

        // The part of a chip clock left over from the calls before, in 1 / CardHz of a clock.
        private int _rest;

        /// <summary>
        /// Takes over the clock of a chip.
        /// </summary>
        /// <param name="lance">The card's network chip.</param>
        public LanceClock(Am7990Lance lance)
        {
            _lance = lance ?? throw new ArgumentNullException(nameof(lance));
            // The chip is asked for work on every call here, so a frame from the host needs no wake.
            // With one attached the chip can say how long nothing happens while its receiver is on.
            _lance.AttachHostWake(static () => { });
        }

        /// <summary>
        /// Moves the chip on by one clock of the card.
        /// </summary>
        public void Clock()
        {
            _rest += ChipHz;
            long clocks = _rest / CardHz;
            _rest %= CardHz;

            // One call may stand for several clocks, but never for clocks past the one with work.
            while (clocks > 0)
            {
                long idle = _lance.ClocksUntilWork();
                long step = idle < clocks ? idle + 1 : clocks;
                _lance.Clock(new SchedulerTick(0, 0, step));
                clocks -= step;
            }
        }
    }
}
