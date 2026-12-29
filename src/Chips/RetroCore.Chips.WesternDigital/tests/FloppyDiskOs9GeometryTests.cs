//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// A headerless <c>.dsk</c> (JVC) image carries no side count, so the JVC default of one
    /// side applies. An OS-9 disk records its real geometry in its identification sector
    /// (LSN 0): DD.TKS / DD.SPT sectors per track and DD.FMT bit 0 for two sides. These
    /// tests check that such an image is read with the geometry the disk itself states,
    /// by seeking to a track and reading a sector through the controller.
    /// </summary>
    /// <remarks>
    /// The case that found this: the NitrOS-9 CoCo 3 boot floppies (<c>_40d_1.dsk</c>,
    /// 368,640 bytes = 40 tracks x 2 sides x 18 sectors x 256 bytes) were read as 80 tracks
    /// on one side, so Disk BASIC's DOS command read track 34 side 0 from the wrong part of
    /// the image, found no "OS" kernel mark there and returned to the OK prompt.
    /// </remarks>
    [TestFixture]
    public class FloppyDiskOs9GeometryTests
    {
        private const int SectorsPerTrack = 18;
        private const int SectorBytes = 256;

        /// <summary>
        /// Builds a headerless image of <paramref name="totalSectors"/> sectors in which
        /// bytes 254-255 of every sector hold that sector's LSN, so a read shows which
        /// sector the controller fetched. With <paramref name="os9Format"/> set, LSN 0 is an
        /// OS-9 identification sector with that DD.FMT byte.
        /// </summary>
        internal static byte[] MakeImage(int totalSectors, int? os9Format)
        {
            byte[] image = new byte[totalSectors * SectorBytes];
            for (int lsn = 0; lsn < totalSectors; lsn++)
            {
                image[lsn * SectorBytes + 254] = (byte)(lsn >> 8);
                image[lsn * SectorBytes + 255] = (byte)lsn;
            }
            if (os9Format.HasValue)
            {
                image[0] = (byte)(totalSectors >> 16);   // DD.TOT
                image[1] = (byte)(totalSectors >> 8);
                image[2] = (byte)totalSectors;
                image[3] = SectorsPerTrack;               // DD.TKS
                image[16] = (byte)os9Format.Value;        // DD.FMT
                image[17] = 0;                            // DD.SPT
                image[18] = SectorsPerTrack;
            }
            return image;
        }

        /// <summary>Seeks to <paramref name="track"/>, reads sector 1 on side 0, and returns the LSN stamped in it.</summary>
        internal static int ReadLsnAt(byte[] image, int track, string name = "nitros9.dsk")
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, image, name, writeProtected: true);

            fdc.Write(0, 0x08);              // Restore
            fdc.Write(3, (byte)track);       // data register = target track
            fdc.Write(0, 0x10);              // Seek
            Assert.That(fdc.Read(1), Is.EqualTo((byte)track), "the track register should hold the target track after the seek");

            fdc.Write(2, 1);                 // sector register = 1
            fdc.Write(0, 0x80);              // Read Sector
            List<byte> data = new List<byte>(SectorBytes);
            for (int i = 0; i < SectorBytes && (fdc.Read(0) & 0x02) != 0; i++)
                data.Add(fdc.Read(3));
            Assert.That(data.Count, Is.EqualTo(SectorBytes), "a whole sector should be delivered");
            return (data[254] << 8) | data[255];
        }

        [Test]
        public void Os9DoubleSided40Track_Track34Side0_IsLsn1224()
        {
            // 40 tracks x 2 sides: track 34 side 0 starts at LSN 34 x 2 x 18 = 1224.
            byte[] image = MakeImage(40 * 2 * SectorsPerTrack, os9Format: 0x03);
            Assert.That(ReadLsnAt(image, 34), Is.EqualTo(1224));
        }

        [Test]
        public void Os9DoubleSided80Track_Track79Side0_IsLsn2844()
        {
            // 80 tracks x 2 sides (737,280 bytes): track 79 side 0 starts at LSN 79 x 36 = 2844.
            byte[] image = MakeImage(80 * 2 * SectorsPerTrack, os9Format: 0x03);
            Assert.That(ReadLsnAt(image, 79), Is.EqualTo(2844));
        }

        [Test]
        public void Os9SingleSided_KeepsOneSide()
        {
            // DD.FMT bit 0 clear: one side, so track 34 starts at LSN 34 x 18 = 612.
            byte[] image = MakeImage(80 * SectorsPerTrack, os9Format: 0x02);
            Assert.That(ReadLsnAt(image, 34), Is.EqualTo(612));
        }

        /// <summary>
        /// The NitrOS-9 CoCo boot module writes READ SECTOR and only then sets the side
        /// line (DSKREG bit 6). The chip reads the data field after it has found the ID
        /// field, so the side selected when the data arrives is the one that counts.
        /// </summary>
        [Test]
        public void Accurate_BoardSideSetAfterTheReadCommand_ReadsThatSide()
        {
            byte[] image = MakeImage(40 * 2 * SectorsPerTrack, os9Format: 0x03);
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            fdc.UseBoardSideSelect();
            fdc.SetSide(0);
            FloppyTestHarness.WireInMemory(fdc, image, "nitros9.dsk", writeProtected: true);
            fdc.TimingMode = FdcTimingMode.Accurate;
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);

            fdc.Write(2, 1);         // sector 1, track 0
            fdc.Write(0, 0x80);      // Read Sector, side line still 0
            fdc.SetSide(1);          // the board selects side 1 right after the command

            List<byte> data = new List<byte>(SectorBytes);
            long byteNs = FloppyTiming.ByteTransferNs(doubleDensity: true);
            for (int i = 0; i < 4 * SectorBytes && data.Count < SectorBytes; i++)
            {
                h.AdvanceNs(byteNs);
                if (h.LastLevel(InterruptType.DataRequest) == true)
                    data.Add(fdc.Read(3));
            }
            Assert.That(data.Count, Is.EqualTo(SectorBytes), "a whole sector should be delivered");
            Assert.That((data[254] << 8) | data[255], Is.EqualTo(18), "track 0 side 1 sector 1 is LSN 18");
        }

        [Test]
        public void NoOs9IdentificationSector_KeepsTheJvcDefaultOfOneSide()
        {
            // LSN 0 is not an OS-9 identification sector (DD.TOT = 0), so nothing says the
            // disk has two sides: the JVC default of one side stands.
            byte[] image = MakeImage(40 * 2 * SectorsPerTrack, os9Format: null);
            Assert.That(ReadLsnAt(image, 34), Is.EqualTo(612));
        }
    }
}
