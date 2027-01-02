//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 5380-53C80 SCSI Interface Chip Design Manual (NCR Microelectronics, SP-1051, 3/86),
//   page 18 (bus free filter), pages 19 and 22 (bus settle delay), page 21 (bus clear delay),
//   timing tables 11.3 to 11.6 (pages 27 to 30) and 11.10 (page 33)
//

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// The waits of the chip, in clocks of the SCSI bus it sits on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The real chip has no clock: its waits are gate delays (design manual, page 18). Here every
    /// wait of the manual is a count of bus clocks. A wait of 0 clocks is done in the same call
    /// that made its condition true; a wait of N clocks is done in the Nth clock call after it.
    /// </para>
    /// <para>
    /// <see cref="ForChip"/> is the one place that says which waits a chip gets: the times of
    /// the manual (<see cref="FromManual"/>). <see cref="ZeroWaits"/> is the one switch that
    /// turns every wait of every new chip to 0; it is off as built.
    /// </para>
    /// <para>
    /// Times that start at the same edge are one wait here. In an initiator receive ACK and DRQ
    /// both follow REQ (table 11.6); as a target REQ false and DRQ both follow ACK (tables 11.3
    /// and 11.5). They are some ten nanoseconds apart in the tables, less than any bus clock.
    /// </para>
    /// <para>
    /// The numbers of the tables 11.3 to 11.6 were read from a scan in which the number columns
    /// have slid against the name column. They are paired here in the order in which both are
    /// printed. Where the table gives a typical time that one is used, else the largest.
    /// </para>
    /// </remarks>
    public sealed class Ncr5380Timing
    {
        /// <summary>
        /// BSY false for this long makes the bus free (page 18), 400 ns. The same time is the bus
        /// settle delay of the selection interrupt (page 19) and of the loss of BSY (page 22).
        /// </summary>
        public const int BusSettleNs = 400;

        /// <summary>
        /// From BSY false to the chip driving BSY and its ID in arbitration: 1200 ns at least,
        /// 2200 ns at most (table 11.10, page 33). The largest is used.
        /// </summary>
        public const int ArbitrationStartNs = 2200;

        /// <summary>
        /// From SEL true to the chip off the bus after a lost arbitration, 600 ns at most
        /// (table 11.10, page 33).
        /// </summary>
        public const int BusClearFromSelNs = 600;

        /// <summary>
        /// From RST true to the chip off the bus, 800 ns at most (page 21).
        /// </summary>
        public const int BusClearFromRstNs = 800;

        /// <summary>
        /// Initiator: REQ true to ACK true. 150 ns typical in send (table 11.4, page 28) and in
        /// receive (table 11.6, page 30).
        /// </summary>
        public const int RequestToAcknowledgeNs = 150;

        /// <summary>
        /// Initiator: the last of REQ false and the end of the DMA cycle to ACK false. 140 ns
        /// typical (tables 11.4 and 11.6).
        /// </summary>
        public const int AcknowledgeReleaseNs = 140;

        /// <summary>
        /// Initiator send: REQ false to DRQ true for the next byte. 100 ns typical (table 11.4).
        /// </summary>
        public const int SendDataRequestNs = 100;

        /// <summary>
        /// Target: the last of ACK false and the end of the DMA cycle to REQ true. 140 ns typical
        /// (tables 11.3 and 11.5, pages 27 and 29).
        /// </summary>
        public const int RequestAssertNs = 140;

        /// <summary>
        /// Target: ACK true to REQ false. 110 ns typical (tables 11.3 and 11.5).
        /// </summary>
        public const int RequestReleaseNs = 110;

        /// <summary>
        /// Every wait is 0 clocks.
        /// </summary>
        public static readonly Ncr5380Timing None = new Ncr5380Timing(0);

        /// <summary>
        /// Clocks of the bus free filter and of the bus settle delay.
        /// </summary>
        public readonly int BusSettle;

        /// <summary>
        /// Clocks from a free bus to the start of arbitration.
        /// </summary>
        public readonly int ArbitrationStart;

        /// <summary>
        /// Clocks from SEL true to the release of the bus after a lost arbitration.
        /// </summary>
        public readonly int BusClearFromSel;

        /// <summary>
        /// Clocks from RST true to the release of the bus.
        /// </summary>
        public readonly int BusClearFromRst;

        /// <summary>
        /// Clocks from REQ true to ACK true.
        /// </summary>
        public readonly int RequestToAcknowledge;

        /// <summary>
        /// Clocks to ACK false.
        /// </summary>
        public readonly int AcknowledgeRelease;

        /// <summary>
        /// Clocks from REQ false to DRQ true in an initiator send.
        /// </summary>
        public readonly int SendDataRequest;

        /// <summary>
        /// Clocks to REQ true (target).
        /// </summary>
        public readonly int RequestAssert;

        /// <summary>
        /// Clocks to REQ false (target).
        /// </summary>
        public readonly int RequestRelease;

        private Ncr5380Timing(int clockHz)
        {
            BusSettle = Clocks(BusSettleNs, clockHz);
            ArbitrationStart = Clocks(ArbitrationStartNs, clockHz);
            BusClearFromSel = Clocks(BusClearFromSelNs, clockHz);
            BusClearFromRst = Clocks(BusClearFromRstNs, clockHz);
            RequestToAcknowledge = Clocks(RequestToAcknowledgeNs, clockHz);
            AcknowledgeRelease = Clocks(AcknowledgeReleaseNs, clockHz);
            SendDataRequest = Clocks(SendDataRequestNs, clockHz);
            RequestAssert = Clocks(RequestAssertNs, clockHz);
            RequestRelease = Clocks(RequestReleaseNs, clockHz);
        }

        /// <summary>
        /// Gets or sets the one switch for the waits. False, as built: a new chip waits the times of the
        /// manual.
        /// </summary>
        /// <remarks>
        /// <para>
        /// True: a new chip waits nowhere (every wait is 0 clocks).
        /// </para>
        /// <para>
        /// The switch is read when a chip is made. A chip that exists keeps its waits; one chip can be
        /// changed through its own timing property.
        /// </para>
        /// </remarks>
        public static bool ZeroWaits { get; set; }

        /// <summary>
        /// The one place that says which waits a new chip runs with.
        /// </summary>
        /// <param name="clockHz">
        /// Clocks per second of the SCSI bus the chip sits on. A chip that is given no rate
        /// (0) cannot count time and waits nowhere.
        /// </param>
        /// <returns>
        /// The times of the manual for that clock, or <see cref="None"/> while
        /// <see cref="ZeroWaits"/> is on.
        /// </returns>
        public static Ncr5380Timing ForChip(int clockHz)
        {
            return ZeroWaits ? None : FromManual(clockHz);
        }

        /// <summary>
        /// Gives the times of the manual as clocks of a bus.
        /// </summary>
        /// <param name="clockHz">
        /// Clocks per second of the SCSI bus. With 0 or less no time can be counted, and every
        /// wait is 0 clocks.
        /// </param>
        /// <returns>
        /// The waits, each rounded up to whole clocks.
        /// </returns>
        public static Ncr5380Timing FromManual(int clockHz)
        {
            return new Ncr5380Timing(clockHz);
        }

        // Nanoseconds to whole clocks, rounded up: a wait is never shorter than the manual's time.
        private static int Clocks(int nanoseconds, int clockHz)
        {
            if (clockHz <= 0) return 0;
            long clocks = ((long)nanoseconds * clockHz + 999_999_999L) / 1_000_000_000L;
            return (int)clocks;
        }
    }
}
