//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Read Track (command 0xE0) byte by byte: every gap, mark, address, checksum and data byte of a
    /// double density track with sectors of 512 bytes, on both sides.
    /// </summary>
    /// <remarks>
    /// Source: Western Digital, WD177X-00 data sheet (1986 Storage Management Products Handbook):
    /// "Read Track", the double density format with 512 bytes a sector, and "CRC Logic" (the polynomial
    /// x^16 + x^12 + x^5 + 1, set to ones first, from the address mark on; the three sync bytes count
    /// too).
    /// </remarks>
    [TestFixture]
    public class WD17XXReadTrackTests
    {
        private const int SectorSize = 512;
        private const int Restore = 0x08;
        private const int Seek = 0x18;
        private const int ReadTrack = 0xE8;
        private const int Busy = 0x01;
        private const int DataRequest = 0x02;

        /// <summary>
        /// A disk image where no two sectors are the same.
        /// </summary>
        private static byte[] Image(int tracks, int sides, int sectors)
        {
            byte[] image = new byte[tracks * sides * sectors * SectorSize];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = (byte)((i * 31) + (i / SectorSize) + (i >> 13));
            }

            return image;
        }

        private static WD17XXFDC Mount(byte[] image, ChipType chip)
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC", chip: chip);
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, image, "disk.st", writeProtected: true);
            return fdc;
        }

        /// <summary>
        /// Goes to a track and side and reads the whole track.
        /// </summary>
        private static byte[] ReadWholeTrack(WD17XXFDC fdc, int track, int side)
        {
            fdc.Write(0, Restore);
            fdc.Read(0);
            fdc.Write(3, (byte)track);
            fdc.Write(0, Seek);
            fdc.Read(0);
            fdc.SetSide(side);
            fdc.Write(0, ReadTrack);
            List<byte> bytes = new List<byte>();
            while ((fdc.Read(0) & DataRequest) != 0)
            {
                Assert.That(fdc.Read(0) & Busy, Is.EqualTo(Busy), "busy at byte " + bytes.Count);
                bytes.Add(fdc.Read(3));
                Assert.That(bytes.Count, Is.LessThan(20000), "the track must end");
            }

            return bytes.ToArray();
        }

        /// <summary>
        /// The checksum of the data sheet over the bytes in order, first bit first.
        /// </summary>
        private static int Checksum(List<byte> bytes, int start)
        {
            int crc = 0xFFFF;
            for (int i = start; i < bytes.Count; i++)
            {
                for (int bit = 7; bit >= 0; bit--)
                {
                    bool isSet = (((crc >> 15) ^ (bytes[i] >> bit)) & 1) != 0;
                    crc = (crc << 1) & 0xFFFF;
                    if (isSet)
                    {
                        crc ^= 0x1021;
                    }
                }
            }

            return crc;
        }

        private static void Add(List<byte> to, int count, int value)
        {
            for (int i = 0; i < count; i++)
            {
                to.Add((byte)value);
            }
        }

        private static void AddChecksum(List<byte> to, int start)
        {
            int crc = Checksum(to, start);
            to.Add((byte)(crc >> 8));
            to.Add((byte)crc);
        }

        /// <summary>
        /// The track as the data sheet lays it out, up to the last gap.
        /// </summary>
        private static List<byte> Format(byte[] image, int track, int side, int sides, int sectors)
        {
            List<byte> bytes = new List<byte>();
            Add(bytes, 60, 0x4E);
            for (int sector = 0; sector < sectors; sector++)
            {
                Add(bytes, 12, 0x00);
                int start = bytes.Count;
                Add(bytes, 3, 0xA1);
                bytes.Add(0xFE);
                bytes.Add((byte)track);
                bytes.Add((byte)side);
                bytes.Add((byte)(sector + 1));
                bytes.Add(0x02);
                AddChecksum(bytes, start);
                Add(bytes, 22, 0x4E);
                Add(bytes, 12, 0x00);
                start = bytes.Count;
                Add(bytes, 3, 0xA1);
                bytes.Add(0xFB);
                int data = ((((track * sides) + side) * sectors) + sector) * SectorSize;
                for (int i = 0; i < SectorSize; i++)
                {
                    bytes.Add(image[data + i]);
                }

                AddChecksum(bytes, start);
                Add(bytes, 40, 0x4E);
            }

            return bytes;
        }

        private static void Expect(byte[] track, List<byte> format)
        {
            Assert.That(track.Length, Is.GreaterThanOrEqualTo(format.Count), "length");
            for (int i = 0; i < format.Count; i++)
            {
                Assert.That(track[i], Is.EqualTo(format[i]), "byte " + i);
            }

            for (int i = format.Count; i < track.Length; i++)
            {
                Assert.That(track[i], Is.EqualTo((byte)0x4E), "last gap, byte " + i);
            }
        }

        /// <summary>
        /// A disk of 80 tracks and two sides with 9 sectors a track: tracks at the start, in the middle and
        /// at the end, both sides.
        /// </summary>
        [Test]
        public void DoubleSided_EveryByte([Values(0, 1, 39, 79)] int track, [Values(0, 1)] int side)
        {
            byte[] image = Image(80, 2, 9);
            WD17XXFDC fdc = Mount(image, ChipType.WD1772);
            Expect(ReadWholeTrack(fdc, track, side), Format(image, track, side, 2, 9));
        }

        /// <summary>
        /// The same with one side.
        /// </summary>
        [Test]
        public void SingleSided_EveryByte([Values(0, 1, 40, 79)] int track)
        {
            byte[] image = Image(80, 1, 9);
            WD17XXFDC fdc = Mount(image, ChipType.WD1772);
            Expect(ReadWholeTrack(fdc, track, 0), Format(image, track, 0, 1, 9));
        }

        /// <summary>
        /// Ten sectors a track, the most this format has room for.
        /// </summary>
        [Test]
        public void TenSectors_EveryByte([Values(0, 41)] int track, [Values(0, 1)] int side)
        {
            byte[] image = Image(80, 2, 10);
            WD17XXFDC fdc = Mount(image, ChipType.WD1772);
            Expect(ReadWholeTrack(fdc, track, side), Format(image, track, side, 2, 10));
        }

        /// <summary>
        /// The command is the same on the other chips of the family with true data lines.
        /// </summary>
        [TestCase(ChipType.WD1770)]
        [TestCase(ChipType.FD1793)]
        [TestCase(ChipType.FD1797)]
        [TestCase(ChipType.WD2793)]
        [TestCase(ChipType.WD2797)]
        public void OtherChips_EveryByte(ChipType chip)
        {
            byte[] image = Image(80, 2, 9);
            WD17XXFDC fdc = Mount(image, chip);
            Expect(ReadWholeTrack(fdc, 3, 0), Format(image, 3, 0, 2, 9));
        }

        /// <summary>
        /// At the end the chip is no longer busy, asks for no more data and raises its interrupt, once; and
        /// the next command works.
        /// </summary>
        [Test]
        public void End_RaisesTheInterrupt()
        {
            byte[] image = Image(80, 2, 9);
            WD17XXFDC fdc = Mount(image, ChipType.WD1772);
            fdc.Write(0, Restore);
            fdc.Read(0);
            int interrupts = 0;
            fdc.OnIrqtRequest += delegate(InterruptType line, bool level)
            {
                if (line == InterruptType.Interrupt && level)
                {
                    interrupts++;
                }
            };

            byte[] first = ReadWholeTrack(fdc, 0, 0);
            Assert.That(fdc.Read(0) & (Busy | DataRequest), Is.EqualTo(0), "status");
            Assert.That(interrupts, Is.EqualTo(3), "one each for restore, seek and read track");
            Assert.That(ReadWholeTrack(fdc, 0, 0), Is.EqualTo(first), "the same track again");
        }
    }
}
