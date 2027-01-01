//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Read Track on tracks with other gaps than the usual ones, and the numbers of one turn of the disk.
    /// </summary>
    /// <remarks>
    /// Sources: WD177x data sheet (250000 bits a second in double density, "Read Track"); TEAC FD-35HFN specification
    /// (300 turns a minute, index pulse 1 to 5.5 ms); J.-L. Guérin, "Floppy disk software", tables of the gaps for 9,
    /// 10 and 11 sectors.
    /// </remarks>
    [TestFixture]
    public class FloppyRawTrackTests
    {
        private static byte[] ReadTrack(int sectors, int tracks)
        {
            byte[] image = new byte[tracks * 2 * sectors * 512];
            for (int i = 0; i < image.Length; i++) image[i] = (byte)(i / 512 + 1);
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "WD1772", chip: ChipType.WD1772);
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, image, "disk.st", writeProtected: true);
            fdc.Write(0, 0x08);
            fdc.Read(0);
            fdc.Write(0, 0xE0);
            byte[] track = new byte[30000];
            int count = 0;
            while ((fdc.Read(0) & 0x02) != 0) track[count++] = fdc.Read(3);
            return track.AsSpan(0, count).ToArray();
        }

        /// <summary>
        /// 300 turns a minute at 250000 bits a second are 6250 bytes; the pulse is within the drive's limits.
        /// </summary>
        [Test]
        public void OneTurn()
        {
            Assert.That(FloppyTiming.TrackBytesStandardDD, Is.EqualTo(250_000 / 8 * 60 / 300));
            Assert.That(FloppyTiming.IndexPulseWidthNs, Is.InRange(1_000_000L, 5_500_000L));
        }

        /// <summary>
        /// The gaps by number of sectors, and that all fit in one turn: 60, 12 and 40 bytes for 9 and 10 sectors, 10,
        /// 3 and 1 for 11, and always 22 bytes 4Eh and 12 zeros between the address and its data.
        /// </summary>
        [TestCase(9, 60, 12, 40)]
        [TestCase(10, 60, 12, 40)]
        [TestCase(11, 10, 3, 1)]
        public void Gaps(int sectors, int first, int zeros, int behindData)
        {
            byte[] track = ReadTrack(sectors, 80);
            Assert.That(track.Length, Is.EqualTo(6250));
            int at = 0;
            Expect(track, ref at, 0x4E, first);
            for (int i = 1; i <= sectors; i++)
            {
                Expect(track, ref at, 0x00, zeros);
                Expect(track, ref at, 0xA1, 3);
                Expect(track, ref at, 0xFE, 1);
                Expect(track, ref at, 0x00, 2);
                Expect(track, ref at, (byte)i, 1);
                Expect(track, ref at, 0x02, 1);
                at += 2;
                Expect(track, ref at, 0x4E, 22);
                Expect(track, ref at, 0x00, 12);
                Expect(track, ref at, 0xA1, 3);
                Expect(track, ref at, 0xFB, 1);
                Expect(track, ref at, (byte)i, 512);
                at += 2;
                Expect(track, ref at, 0x4E, behindData);
            }
            Expect(track, ref at, 0x4E, track.Length - at);
        }

        /// <summary>
        /// 18 sectors of 512 bytes are written at twice the speed: 12500 bytes in one turn.
        /// </summary>
        [Test]
        public void HighDensity_IsTwiceAsLong()
        {
            Assert.That(ReadTrack(18, 80).Length, Is.EqualTo(12500));
        }

        private static void Expect(byte[] track, ref int at, byte value, int count)
        {
            for (int i = 0; i < count; i++, at++) Assert.That(track[at], Is.EqualTo(value), "byte " + at);
        }
    }
}
