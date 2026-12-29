//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The four bit rates ("speed zones") of a 1541/1571 GCR disk: which zone a track uses, how
    /// long one bit cell lasts in each, and how many bytes a track therefore holds.
    /// </summary>
    /// <remarks>
    /// <para><b>Which track uses which zone</b> is read from the drive ROM (1541-II 251968-03,
    /// routine at $F33C-$F35C with the tables at $FED1 and $FED7): the track number is compared
    /// with 18, 25, 31 and 36, and the index left over is both the sectors-per-track lookup
    /// (21, 19, 18, 17) and the two bits written to VIA2 port B bits 5-6. So tracks 1-17 use
    /// zone 3 (21 sectors), 18-24 zone 2 (19), 25-30 zone 1 (18) and 31 and up zone 0 (17).
    /// The test <c>LleDriveWriteTests.BlockWrite_AndBlockRead_WorkInEachOfTheFourSpeedZones</c> checks this against the running ROM.</para>
    ///
    /// <para><b>The bit cell times</b> (3.25, 3.5, 3.75 and 4 microseconds for zones 3 to 0) come
    /// from the 1541 logic drawing: a 16 MHz clock is divided by 13, 14, 15 or 16 (port B bits
    /// 5-6 preset the counter) and one bit cell is four of those periods. The drawing was not
    /// read again for this work; what was measured here is that the drive ROM's own format
    /// routine, which times a whole turn of the disk, accepts every track at these rates.</para>
    ///
    /// <para><b>One turn of the disk</b> is taken as 200 000 microseconds (300 turns a minute,
    /// the speed the drive is built for). The byte counts per track follow from it, rounded down
    /// to whole bytes: 7692, 7142, 6666 and 6250.</para>
    /// </remarks>
    public static class GcrSpeedZone
    {
        /// <summary>Number of speed zones.</summary>
        public const int ZoneCount = 4;

        /// <summary>The time of one turn of the disk in microseconds (300 turns a minute).</summary>
        public const int RotationMicroseconds = 200_000;

        /// <summary>The first track of zone 2 (tracks below it use zone 3).</summary>
        private const int FirstTrackOfZone2 = 18;

        /// <summary>The first track of zone 1.</summary>
        private const int FirstTrackOfZone1 = 25;

        /// <summary>The first track of zone 0.</summary>
        private const int FirstTrackOfZone0 = 31;

        /// <summary>The speed zone (0-3) the drive ROM uses for a track.</summary>
        /// <param name="physicalTrack">The track on its side of the disk, 1-based (1-35, or up to 40).</param>
        /// <returns>3 for tracks 1-17, 2 for 18-24, 1 for 25-30, 0 for 31 and up.</returns>
        public static int OfTrack(int physicalTrack)
        {
            if (physicalTrack < FirstTrackOfZone2)
            {
                return 3;
            }
            if (physicalTrack < FirstTrackOfZone1)
            {
                return 2;
            }
            if (physicalTrack < FirstTrackOfZone0)
            {
                return 1;
            }
            return 0;
        }

        /// <summary>
        /// The length of one bit cell of a zone, in quarters of a microsecond (13, 14, 15 or 16):
        /// whole numbers, so the head position can be kept without rounding.
        /// </summary>
        /// <param name="zone">The speed zone, 0-3 (only the low two bits are used).</param>
        /// <returns>The bit cell length in quarter microseconds.</returns>
        public static int CellQuarterMicroseconds(int zone)
        {
            return 16 - (zone & 3);
        }

        /// <summary>The zone whose bits take a given time, the other way round of <see cref="CellQuarterMicroseconds"/>.</summary>
        /// <param name="cellQuarterMicroseconds">13, 14, 15 or 16.</param>
        /// <returns>The zone, 0-3.</returns>
        public static int OfCell(int cellQuarterMicroseconds) => 16 - cellQuarterMicroseconds;

        /// <summary>The number of whole GCR bytes one turn of the disk holds at a zone's bit rate.</summary>
        /// <param name="zone">The speed zone, 0-3.</param>
        /// <returns>7692, 7142, 6666 or 6250 for zones 3, 2, 1, 0.</returns>
        public static int TrackBytes(int zone)
        {
            return RotationMicroseconds * 4 / CellQuarterMicroseconds(zone) / 8;
        }
    }
}
