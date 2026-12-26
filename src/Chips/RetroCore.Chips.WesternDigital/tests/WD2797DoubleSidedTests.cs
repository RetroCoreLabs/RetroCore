//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Double-sided reads through a WD2797 from a headerless Dragon disk image that holds an OS-9 file system.
    /// </summary>
    /// <remarks>
    /// Two faults stopped the NitrOS-9 boot disk NITR09.DSK (40 tracks, 2 sides) from booting on the Dragon 64:
    ///
    /// The WD2797 never selected side 1. On the WD2795 and WD2797, bit 1 of a Type II or Type III command is the U flag, which
    /// sets the side select output (SSO) before the command runs, the same as on the FD1795 and FD1797; the WD2791 and WD2793
    /// use bits 1 and 3 as the side compare flags instead, like the FD1791 and FD1793 (WD279X data sheet, command
    /// summary). The driver only did this for the FD1795 and FD1797, so every WD2797 read came from side 0.
    ///
    /// A headerless 368640-byte .dsk was taken as 80 tracks on one side. A JVC image without a header carries no side count,
    /// so the size alone cannot tell 40 double-sided tracks from 80 single-sided ones. When sector 0 holds an OS-9 file
    /// system, its identification sector says which: DD.TOT (offset 0, 3 bytes) is the number of sectors, DD.TKS (offset 3)
    /// and DD.SPT (offset $11, 2 bytes) the sectors per track, and bit 0 of DD.FMT (offset $10) is set for a double-sided
    /// disk (NitrOS-9 defs/rbf.d). Those fields are trusted when DD.TOT covers the whole file and DD.TKS equals DD.SPT.
    ///
    /// A third fault sat in the same code: the JVC header length was worked out from the size of a 4 KB read buffer, which is
    /// always a multiple of 256, so the header of a JVC image was never read and its sector data was read one header length
    /// too early.
    /// </remarks>
    [TestFixture]
    public class WD2797DoubleSidedTests
    {
        private const int SectorSize = 256;
        private const int SectorsPerTrack = 18;
        private const int Tracks = 40;
        private const int Sides = 2;

        /// <summary>
        /// Builds a headerless 40-track double-sided image with an OS-9 identification sector and a marker in sector 1 of
        /// each track and side.
        /// </summary>
        /// <returns>
        /// The image bytes.
        /// </returns>
        private static byte[] BuildOs9DoubleSidedImage()
        {
            byte[] image = new byte[Tracks * Sides * SectorsPerTrack * SectorSize];
            int totalSectors = Tracks * Sides * SectorsPerTrack;
            image[0] = (byte)(totalSectors >> 16);
            image[1] = (byte)(totalSectors >> 8);
            image[2] = (byte)totalSectors;
            image[3] = SectorsPerTrack;      // DD.TKS
            image[0x10] = 0x03;              // DD.FMT: double sided, double density
            image[0x11] = 0;                 // DD.SPT high
            image[0x12] = SectorsPerTrack;   // DD.SPT low

            for (int track = 0; track < Tracks; track++)
            {
                for (int side = 0; side < Sides; side++)
                {
                    // Sector 1 of each track and side, except track 0 side 0 which holds the identification sector.
                    if (track == 0 && side == 0)
                    {
                        continue;
                    }

                    int offset = (track * Sides + side) * SectorsPerTrack * SectorSize;
                    image[offset] = (byte)track;
                    image[offset + 1] = (byte)side;
                    image[offset + 2] = 0x5A;
                }
            }

            return image;
        }

        private static WD17XXFDC MountOnWd2797(byte[] image, string name)
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC", chip: ChipType.WD2797);
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, image, name, writeProtected: true);
            return fdc;
        }

        /// <summary>
        /// Seeks to the track and reads the first three bytes of sector 1 with the given Type II read command.
        /// </summary>
        private static byte[] ReadSectorOneStart(WD17XXFDC fdc, byte track, byte command)
        {
            fdc.Write(3, track);     // data register = target track
            fdc.Write(0, 0x10);      // Seek
            fdc.Read(0);             // status, clears INTRQ
            fdc.Write(2, 0x01);      // sector register = 1
            fdc.Write(0, command);   // Read Sector
            byte status = fdc.Read(0);
            Assert.That(status & 0x10, Is.EqualTo(0), "Read Sector reported RECORD NOT FOUND");
            byte[] start = new byte[3];
            for (int i = 0; i < 3; i++)
            {
                start[i] = fdc.Read(3);
            }

            for (int i = 3; i < SectorSize; i++)
            {
                fdc.Read(3);
            }

            return start;
        }

        [Test]
        public void HeaderlessOs9Image_IsDetectedAsFortyTracksTwoSides()
        {
            byte[] image = BuildOs9DoubleSidedImage();
            WD17XXFDC fdc = MountOnWd2797(image, "os9-40ds.dsk");

            // Track 39 exists only when the image is read as 40 tracks of two sides; as 80 tracks of one side, track 39 side 1
            // would not exist and track 39 side 0 would hold what is really track 19 side 1.
            byte[] start = ReadSectorOneStart(fdc, 39, 0x82);
            Assert.That(start[0], Is.EqualTo(39), "track byte of track 39 side 1");
            Assert.That(start[1], Is.EqualTo(1), "side byte of track 39 side 1");
            Assert.That(start[2], Is.EqualTo(0x5A), "marker byte of track 39 side 1");
        }

        [Test]
        public void Wd2797_ReadSector_UFlagSelectsSide()
        {
            byte[] image = BuildOs9DoubleSidedImage();
            WD17XXFDC fdc = MountOnWd2797(image, "os9-40ds.dsk");

            // $80 = Read Sector with U clear (side 0); $82 = Read Sector with U set (side 1).
            byte[] side0 = ReadSectorOneStart(fdc, 5, 0x80);
            Assert.That(side0[0], Is.EqualTo(5));
            Assert.That(side0[1], Is.EqualTo(0), "U clear must read side 0");

            byte[] side1 = ReadSectorOneStart(fdc, 5, 0x82);
            Assert.That(side1[0], Is.EqualTo(5));
            Assert.That(side1[1], Is.EqualTo(1), "U set must read side 1");
        }

        [Test]
        public void Wd2797_ReadAddress_UFlagSelectsSide()
        {
            byte[] image = BuildOs9DoubleSidedImage();
            WD17XXFDC fdc = MountOnWd2797(image, "os9-40ds.dsk");

            // $C2 = Read Address with U set. The second byte of the ID field is the side number.
            fdc.Write(0, 0xC2);
            fdc.Read(0);
            fdc.Read(3);
            byte side = fdc.Read(3);
            Assert.That(side, Is.EqualTo(1), "Read Address with U set must report side 1");
        }

        [Test]
        public void HeaderlessImage_WithoutOs9Sector_KeepsOneSide()
        {
            // No OS-9 identification sector: nothing says the disk has two sides, so the size gives 80 tracks of one side,
            // as before (a 360K DragonDOS disk image with no header).
            byte[] image = new byte[Tracks * Sides * SectorsPerTrack * SectorSize];
            WD17XXFDC fdc = MountOnWd2797(image, "plain.dsk");

            fdc.Write(3, 79);        // seek to track 79, which exists only as 80 single-sided tracks
            fdc.Write(0, 0x10);
            fdc.Read(0);
            fdc.Write(2, 0x01);
            fdc.Write(0, 0x80);
            byte status = fdc.Read(0);
            Assert.That(status & 0x10, Is.EqualTo(0), "track 79 side 0 must exist on an 80-track single-sided image");
        }

        [Test]
        public void JvcHeader_SidesFieldGivesTwoSides()
        {
            // A JVC header is the remainder of the file size divided by 256: byte 0 sectors per track, byte 1 sides.
            byte[] body = BuildOs9DoubleSidedImage();
            // Wipe the OS-9 sector so only the header can say there are two sides.
            for (int i = 0; i < SectorSize; i++)
            {
                body[i] = 0;
            }

            byte[] image = new byte[2 + body.Length];
            image[0] = SectorsPerTrack;
            image[1] = Sides;
            System.Array.Copy(body, 0, image, 2, body.Length);

            WD17XXFDC fdc = MountOnWd2797(image, "header.dsk");
            byte[] start = ReadSectorOneStart(fdc, 39, 0x82);
            Assert.That(start[0], Is.EqualTo(39), "track byte of track 39 side 1");
            Assert.That(start[1], Is.EqualTo(1), "side byte of track 39 side 1");
        }
    }
}
