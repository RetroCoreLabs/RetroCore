//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The Dragon and Color Computer disk files that are not plain <c>.dsk</c>: <c>.vdk</c>, which
    /// has a header before the sectors, and <c>.jvc</c>, which is a <c>.dsk</c> by another name.
    /// </summary>
    [TestFixture]
    public class FloppyDiskDragonHeaderTests
    {
        private const int Sectors = 40 * 18;

        /// <summary>
        /// The sectors of a <c>.vdk</c> file start after its header, whose length is in the header.
        /// </summary>
        /// <param name="headerLength">
        /// 12 bytes without a disk name; a longer header has more before the first sector.
        /// </param>
        [TestCase(12)]
        [TestCase(256)]
        public void Vdk_TheSectorsStartAfterTheHeader(int headerLength)
        {
            byte[] sectors = FloppyDiskOs9GeometryTests.MakeImage(Sectors, os9Format: null);
            byte[] file = new byte[headerLength + sectors.Length];
            // "dk", header length (low byte first), version 1.0 twice, who made it, its version, 40 tracks, 1 side.
            byte[] header = { 0x64, 0x6B, (byte)headerLength, (byte)(headerLength >> 8), 0x10, 0x10, 0x50, 0x26, 40, 1, 0, 0 };
            header.CopyTo(file, 0);
            sectors.CopyTo(file, headerLength);

            Assert.That(FloppyDiskOs9GeometryTests.ReadLsnAt(file, 0, "disk.vdk"), Is.Zero);
            Assert.That(FloppyDiskOs9GeometryTests.ReadLsnAt(file, 20, "disk.vdk"), Is.EqualTo(20 * 18));
        }

        /// <summary>
        /// A <c>.jvc</c> file is read like a <c>.dsk</c>.
        /// </summary>
        [Test]
        public void Jvc_IsReadLikeADsk()
        {
            byte[] file = FloppyDiskOs9GeometryTests.MakeImage(Sectors, os9Format: null);

            Assert.That(FloppyDiskOs9GeometryTests.ReadLsnAt(file, 20, "disk.jvc"), Is.EqualTo(20 * 18));
        }
    }
}
