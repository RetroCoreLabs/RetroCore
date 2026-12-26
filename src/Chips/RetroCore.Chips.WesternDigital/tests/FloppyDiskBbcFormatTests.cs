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
    /// Tests for the BBC Micro disc-format auto-detection added to
    /// <see cref="FloppyDisk.AutoidentifyConfig"/>: DFS (.ssd/.dsd, 256x10, 0-based
    /// sectors) and ADFS (.adf/.adl, 256x16), with the extension taking priority
    /// over the generic CP/M size table.
    /// </summary>
    [TestFixture]
    public class FloppyDiskBbcFormatTests
    {
        [Test]
        public void Dfs_Ssd_80Track_SingleSided_ZeroBasedSectors()
        {
            FloppyDisk d = new FloppyDisk { extensionName = ".SSD", fileSize = 80 * 10 * 256 };   // 204800
            Assert.That(d.AutoidentifyConfig(), Is.True);
            Assert.That(d.actualSectors, Is.EqualTo(10));
            Assert.That(d.actualSectorSize, Is.EqualTo(256));
            Assert.That(d.actualSides, Is.EqualTo(0), "single-sided");
            Assert.That(d.firstSectorId, Is.EqualTo(0), "BBC sectors are 0-based");
        }

        [Test]
        public void Dfs_Ssd_ExtensionWinsOverCpmSizeTable()
        {
            // 204800 also matches the generic 40-track/512-byte CP/M entry; the .ssd
            // extension must win so the geometry is DFS (256-byte sectors), not 512.
            FloppyDisk d = new FloppyDisk { extensionName = ".SSD", fileSize = 204800 };
            Assert.That(d.AutoidentifyConfig(), Is.True);
            Assert.That(d.actualSectorSize, Is.EqualTo(256), "must be DFS 256-byte sectors, not CP/M 512");
            Assert.That(d.firstSectorId, Is.EqualTo(0));
        }

        [Test]
        public void Dfs_Dsd_IsDoubleSided()
        {
            FloppyDisk d = new FloppyDisk { extensionName = ".DSD", fileSize = 80 * 2 * 10 * 256 };
            Assert.That(d.AutoidentifyConfig(), Is.True);
            Assert.That(d.actualSides, Is.EqualTo(1), "double-sided");
            Assert.That(d.actualSectors, Is.EqualTo(10));
        }

        [Test]
        public void Adfs_Adf_16SectorsPerTrack_ZeroBased()
        {
            FloppyDisk d = new FloppyDisk { extensionName = ".ADF", fileSize = 80 * 16 * 256 };
            Assert.That(d.AutoidentifyConfig(), Is.True);
            Assert.That(d.actualSectors, Is.EqualTo(16));
            Assert.That(d.actualSectorSize, Is.EqualTo(256));
            Assert.That(d.firstSectorId, Is.EqualTo(0));
        }

        [Test]
        public void NonBbc_ExtensionStillUsesOneBasedSectors()
        {
            // A Dragon .dsk must keep the default 1-based sector numbering.
            FloppyDisk d = new FloppyDisk { extensionName = ".DSK", fileSize = 40 * 18 * 256 };
            d.AutoidentifyConfig();
            Assert.That(d.firstSectorId, Is.EqualTo(1), "non-BBC formats stay 1-based");
        }
    }
}
