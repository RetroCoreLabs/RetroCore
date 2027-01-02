//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   page 18: "The NCR 5380 is a clockless device. Delays ... are implemented using gate delays."
//

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The count of bus clocks the chip has lived through, and the clock at which the soonest of
    /// its running waits is over. All waits of one chip share one of these.
    /// </summary>
    internal sealed class Ncr5380Clock
    {
        /// <summary>
        /// Means that no wait is running.
        /// </summary>
        public const long Never = long.MaxValue;

        // Fields and not properties from here on: the chip looks at them on every clock.

        /// <summary>
        /// Bus clocks counted so far.
        /// </summary>
        public long Now;

        /// <summary>
        /// The clock count at which the soonest running wait is over, or <see cref="Never"/>.
        /// The chip sets it to <see cref="Never"/> before it looks at its conditions; every wait
        /// that is asked and still runs puts its own end in.
        /// </summary>
        public long NextDue = Never;
    }

    /// <summary>
    /// One gate delay of the chip, counted in bus clocks: the time between a condition coming
    /// true and the chip acting on it.
    /// </summary>
    /// <remarks>
    /// The wait runs only while its condition holds. When the condition goes false before the
    /// time is over, the wait is dropped and starts from the beginning the next time, as a chain
    /// of gates does when its input goes back. A wait keeps the clock count at which it is over,
    /// so a clock in which nothing ends costs the chip nothing.
    /// </remarks>
    internal struct Ncr5380Wait
    {
        /// <summary>
        /// The condition holds and the time is being counted, or is over.
        /// </summary>
        public bool Running;

        /// <summary>
        /// The clock count at which the wait is over. Only meaningful while
        /// <see cref="Running"/>.
        /// </summary>
        public long DueAt;

        /// <summary>
        /// Tells whether the chip may act now.
        /// </summary>
        /// <param name="condition">
        /// The condition the wait belongs to, as it is now.
        /// </param>
        /// <param name="clocks">
        /// Length of the wait in clocks. With 0 the answer is the condition itself.
        /// </param>
        /// <param name="clock">
        /// The clock of the chip.
        /// </param>
        /// <returns>
        /// True when the condition holds and has held for the whole wait.
        /// </returns>
        public bool Due(bool condition, int clocks, Ncr5380Clock clock)
        {
            if (!condition)
            {
                Running = false;
                return false;
            }
            if (clocks <= 0) return true;
            if (!Running)
            {
                Running = true;
                DueAt = clock.Now + clocks;
            }
            if (clock.Now >= DueAt) return true;
            if (DueAt < clock.NextDue) clock.NextDue = DueAt;
            return false;
        }
    }
}
