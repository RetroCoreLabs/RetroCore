//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Verifies <see cref="RetroCorePaths.GetDeclaredMediaPath"/> resolves a machine's media
    /// folder from its <see cref="MediaDirectoryAttribute"/> declaration (so
    /// <c>[MediaDirectory(HardDisks, "Disks")]</c> maps to <c>Media/Disks</c>, NOT the bare
    /// enum-name <c>Media/HardDisks</c>) — the bug that left Sun-3 SCSI disks unfound.
    /// </summary>
    [TestFixture]
    public class DeclaredMediaPathTests
    {
        [Machine(FolderName = "FakeNic")]
        [MediaDirectory(MachineMediaType.HardDisks, "Disks", "SCSI disks")]
        [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassettes")]
        private sealed class FakeDiskMachine
        {
        }

        [Machine(FolderName = "FakeBare")]
        private sealed class FakeBareMachine
        {
        }

        [Test]
        public void Declared_HonoursMediaDirectorySubPath_NotEnumName()
        {
            string declared = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeDiskMachine), MachineMediaType.HardDisks);

            Assert.That(declared, Does.Contain(System.IO.Path.Combine("Media", "Disks")));
            Assert.That(declared, Does.Not.Contain("HardDisks"));
        }

        [Test]
        public void Declared_WithFileName_AppendsIt()
        {
            string p = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeDiskMachine), MachineMediaType.HardDisks, "HD0.img");
            Assert.That(p, Does.Contain(System.IO.Path.Combine("Media", "Disks", "HD0.img")));
        }

        [Test]
        public void Declared_NoDeclarationForCategory_FallsBackToEnumName()
        {
            // FakeDiskMachine declares HardDisks + Tapes but NOT Disks → enum-name fallback.
            string p = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeDiskMachine), MachineMediaType.Disks);
            Assert.That(p, Does.Contain(System.IO.Path.Combine("Media", "Disks")));
        }

        [Test]
        public void Declared_MachineWithNoMediaDirs_UsesEnumName()
        {
            string p = RetroCorePaths.GetDeclaredMediaPath(typeof(FakeBareMachine), MachineMediaType.HardDisks);
            Assert.That(p, Does.Contain(System.IO.Path.Combine("Media", "HardDisks")));
        }
    }
}
