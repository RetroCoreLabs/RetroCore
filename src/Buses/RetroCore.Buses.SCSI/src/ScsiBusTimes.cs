//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The times of the SCSI standard, and the one switch that turns them to zero.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The bus times of the standard in nanoseconds, and the switch that turns them to zero.
    /// </summary>
    /// <remarks>
    /// The values are those of S2 5.7, Table 7, p.35. S1 4.7, p.30-31 has the same values but for
    /// the arbitration delay, which is 2.2 microseconds there.
    /// <para>
    /// Devices wait these times, in bus clocks at their own clock speed; a device that was given
    /// no clock speed cannot count a time and waits none. <see cref="ZeroWaits"/> is the one
    /// place that turns all of them to zero: every bus takes its value when the bus is made
    /// (<see cref="SCSIBus.ZeroWaits"/>). With zero waits a device goes on at once where the
    /// standard has it wait, and only a wait that must end in a later look at the bus still
    /// takes one clock.
    /// </para>
    /// </remarks>
    public static class ScsiBusTimes
    {
        /// <summary>
        /// Arbitration delay: from driving BSY until the data lines may be looked at.
        /// </summary>
        public const long ArbitrationDelayNs = 2400;

        /// <summary>
        /// Assertion period: the shortest REQ or ACK pulse of a synchronous transfer.
        /// </summary>
        public const long AssertionPeriodNs = 90;

        /// <summary>
        /// Bus clear delay: the longest time a device may take to let go of all signals.
        /// </summary>
        public const long BusClearDelayNs = 800;

        /// <summary>
        /// Bus free delay: from seeing BUS FREE to driving BSY for arbitration.
        /// </summary>
        public const long BusFreeDelayNs = 800;

        /// <summary>
        /// Bus set delay: the longest time from seeing BUS FREE to driving BSY and the ID bit.
        /// </summary>
        public const long BusSetDelayNs = 1800;

        /// <summary>
        /// Bus settle delay: the wait for the bus to settle after certain signal changes.
        /// </summary>
        public const long BusSettleDelayNs = 400;

        /// <summary>
        /// Cable skew delay: the largest difference in travel time between two signals.
        /// </summary>
        public const long CableSkewDelayNs = 10;

        /// <summary>
        /// Data release delay: the longest time an initiator may take to let go of the data lines
        /// after I/O went true.
        /// </summary>
        public const long DataReleaseDelayNs = 400;

        /// <summary>
        /// Deskew delay.
        /// </summary>
        public const long DeskewDelayNs = 45;

        /// <summary>
        /// Disconnection delay: the wait after a disconnect the initiator asked for, before the
        /// target arbitrates again. S2 only.
        /// </summary>
        public const long DisconnectionDelayNs = 200_000;

        /// <summary>
        /// Hold time of a synchronous transfer.
        /// </summary>
        public const long HoldTimeNs = 45;

        /// <summary>
        /// Negation period of a synchronous transfer.
        /// </summary>
        public const long NegationPeriodNs = 90;

        /// <summary>
        /// Reset hold time: the shortest time RST is true.
        /// </summary>
        public const long ResetHoldTimeNs = 25_000;

        /// <summary>
        /// Selection abort time: the longest time from a target's last sight of its selection to
        /// its BSY.
        /// </summary>
        public const long SelectionAbortTimeNs = 200_000;

        /// <summary>
        /// Selection time-out delay: how long an initiator waits for BSY. The standard recommends
        /// this value and does not demand it.
        /// </summary>
        public const long SelectionTimeoutDelayNs = 250_000_000;

        /// <summary>
        /// Gets or sets a value indicating whether the devices of a bus that is made from now on
        /// wait no time at all.
        /// </summary>
        /// <value>
        /// False, the value at start: a time is as many bus clocks as it lasts at the clock speed
        /// of the device that waits it. True: every time is zero clocks.
        /// </value>
        public static bool ZeroWaits { get; set; }

        /// <summary>
        /// Turns a time into bus clocks.
        /// </summary>
        /// <param name="nanoseconds">
        /// The time.
        /// </param>
        /// <param name="clockHz">
        /// The speed of the bus clock in clocks a second.
        /// </param>
        /// <returns>
        /// The smallest number of clocks that last at least the time; 0 when no clock speed is
        /// known.
        /// </returns>
        public static long ToClocks(long nanoseconds, int clockHz)
        {
            if (clockHz <= 0 || nanoseconds <= 0)
            {
                return 0;
            }

            // Rounded up: a wait of the standard is a shortest time, so a part of a clock counts
            // as a whole one. A 128-bit product, because 250 ms at 40 MHz already needs 54 bits.
            UInt128 product = (UInt128)(ulong)nanoseconds * (ulong)clockHz;
            UInt128 clocks = (product + 999_999_999) / 1_000_000_000;
            return clocks > long.MaxValue ? long.MaxValue : (long)clocks;
        }
    }
}
