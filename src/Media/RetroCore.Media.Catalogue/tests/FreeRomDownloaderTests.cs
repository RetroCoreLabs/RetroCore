//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Media;
using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue.Tests.Fakes;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// Tests what <see cref="FreeRomDownloader"/> stores and what it refuses. No site is asked.
    /// </summary>
    [TestFixture]
    public sealed class FreeRomDownloaderTests
    {
        private const string FileUrl = "https://example.org/v1/free.rom";

        private const string ZipUrl = "https://example.org/v1/free.zip";

        // The bytes 1, 2, 3, 4 and their SHA-256.
        private const string Sha1234 = "9f64a747e1b97f131fabb6b447296c9b6f0201e79fb3c5356e6c77e89b6a806a";

        private static readonly byte[] s_good = { 1, 2, 3, 4 };

        private string _home = string.Empty;

        private FakeTransport _transport = new FakeTransport();

        [SetUp]
        public void SetUp()
        {
            _home = Path.Combine(Path.GetTempPath(), "RetroCoreFreeRoms", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_home);
            _transport = new FakeTransport();
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_home, recursive: true);
        }

        [Test]
        public void TheFileIsStored_AndTheMachineFindsIt()
        {
            _transport.OnGet(FileUrl, s_good);
            IReadOnlyList<MachineFreeRomAttribute> missing = FreeRoms.ForMissing(typeof(OneSlot), RomManager.Resolve(typeof(OneSlot), null, _home));
            Assert.That(missing.Count, Is.EqualTo(1), "precondition: the slot is empty and a free file is known");

            IReadOnlyList<string> paths = Download(typeof(OneSlot));

            Assert.That(paths[0], Is.EqualTo(RomPath("free.rom")));
            Assert.That(File.ReadAllBytes(paths[0]), Is.EqualTo(s_good));
            Assert.That(RomManager.Resolve(typeof(OneSlot), null, _home)[0].ResolvedPath, Is.EqualTo(paths[0]));
            Assert.That(File.Exists(Path.Combine(_home, "roms.override.json")), Is.False, "nothing to override");
        }

        [Test]
        public void AFileFromAZip_IsTakenOutOfIt()
        {
            using MemoryStream body = new MemoryStream();
            using (ZipArchive zip = new ZipArchive(body, ZipArchiveMode.Create, leaveOpen: true))
            {
                using Stream entry = zip.CreateEntry("free-1/free.rom").Open();
                entry.Write(s_good);
            }
            _transport.OnGet(ZipUrl, body.ToArray());

            IReadOnlyList<string> paths = Download(typeof(Zipped));

            Assert.That(File.ReadAllBytes(paths[0]), Is.EqualTo(s_good));
            Assert.That(Directory.GetFiles(RomFolder()).Length, Is.EqualTo(1), "only the ROM, not the zip");
        }

        [TestCase(new byte[] { 1, 2, 3, 5 })]
        [TestCase(new byte[] { 1, 2, 3 })]
        public void OtherBytes_AreRefused_AndNothingIsStored(byte[] other)
        {
            _transport.OnGet(FileUrl, other);

            Assert.That(() => Download(typeof(OneSlot)), Throws.TypeOf<InvalidDataException>());

            Assert.That(Directory.Exists(RomFolder()) ? Directory.GetFiles(RomFolder()) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void AnotherFileWithTheName_IsNeverOverwritten()
        {
            _transport.OnGet(FileUrl, s_good);
            Directory.CreateDirectory(RomFolder());
            File.WriteAllBytes(RomPath("free.rom"), new byte[] { 9 });

            Assert.That(() => Download(typeof(OneSlot)), Throws.InstanceOf<IOException>().With.Message.Contains("free.rom"));

            Assert.That(File.ReadAllBytes(RomPath("free.rom")), Is.EqualTo(new byte[] { 9 }));
            Assert.That(_transport.FetchedUrls, Is.Empty, "the site is not asked for a file that cannot be stored");
        }

        [Test]
        public void TheRightFileAlreadyThere_IsNotFetchedAgain()
        {
            Directory.CreateDirectory(RomFolder());
            File.WriteAllBytes(RomPath("free.rom"), s_good);

            Download(typeof(OneSlot));

            Assert.That(_transport.FetchedUrls, Is.Empty);
        }

        [Test]
        public void AnEarlierFileInTheSlot_GivesWayToTheFetchedOne()
        {
            _transport.OnGet(FileUrl, s_good);
            Directory.CreateDirectory(RomFolder());
            File.WriteAllBytes(RomPath("first.rom"), new byte[] { 5, 6, 7, 8 });
            Assert.That(RomManager.Resolve(typeof(OneSlot), null, _home)[0].ResolvedPath, Does.EndWith("first.rom"), "precondition");

            IReadOnlyList<string> paths = Download(typeof(OneSlot));

            Assert.That(RomManager.Resolve(typeof(OneSlot), null, _home)[0].ResolvedPath, Is.EqualTo(paths[0]));
            Assert.That(File.Exists(RomPath("first.rom")), Is.True, "the user's file stays");
        }

        [Test]
        public void OneRefusedFile_StoresNoneOfThem()
        {
            _transport.OnGet(FileUrl, s_good);
            _transport.OnGet(FileUrl + "2", new byte[] { 0 });

            Assert.That(() => Download(typeof(TwoSlots)), Throws.TypeOf<InvalidDataException>());

            Assert.That(Directory.Exists(RomFolder()) ? Directory.GetFiles(RomFolder()) : Array.Empty<string>(), Is.Empty);
        }

        [Test]
        public void NothingIsOffered_WhenARequiredRomHasNoFreeFile()
        {
            Assert.That(FreeRoms.ForMissing(typeof(HalfKnown), RomManager.Resolve(typeof(HalfKnown), null, _home)), Is.Empty);
        }

        [Test]
        public void NothingIsOffered_WhenOnlyAnOptionalRomIsMissing()
        {
            Assert.That(FreeRoms.ForMissing(typeof(OptionalOnly), RomManager.Resolve(typeof(OptionalOnly), null, _home)), Is.Empty);
        }

        [Test]
        public void OneSlotOfASet_BringsTheWholeSet()
        {
            Assert.That(FreeRoms.ForSlot(typeof(TwoSlots), "VIDEO").Count, Is.EqualTo(2));
            Assert.That(FreeRoms.ForSlot(typeof(HalfKnown), "video"), Is.Empty);
        }

        [Test]
        public void OneProjectForTwoSlots_IsNamedOnce()
        {
            Assert.That(FreeRoms.Describe(MachineFreeRomAttribute.ForMachine(typeof(TwoSlots))), Is.EqualTo("Free (MIT)"));
        }

        private IReadOnlyList<string> Download(Type machine)
        {
            return new FreeRomDownloader(_transport).Download(machine, MachineFreeRomAttribute.ForMachine(machine), null, _home);
        }

        private string RomFolder()
        {
            return Path.Combine(_home, "ROMs");
        }

        private string RomPath(string name)
        {
            return Path.Combine(RomFolder(), name);
        }

        // The tests only read the attributes; no machine is built.
        private abstract class NeverBuilt : MachineBase
        {
            protected NeverBuilt() : base(null!, null!) { }
        }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "first.rom", "free.rom" }, Sizes = new[] { 4 })]
        [MachineFreeRom("system", "Free", License = "MIT", Url = FileUrl, FileName = "free.rom", Size = 4, Sha256 = Sha1234)]
        private abstract class OneSlot : NeverBuilt { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "free.rom" })]
        [MachineFreeRom("system", "Free", License = "MIT", Url = ZipUrl, ArchiveMember = "free-1/free.rom", FileName = "free.rom", Size = 4, Sha256 = Sha1234)]
        private abstract class Zipped : NeverBuilt { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "free.rom" })]
        [MachineRom("video", Required = true, Files = new[] { "free2.rom" })]
        [MachineFreeRom("system", "Free", License = "MIT", Url = FileUrl, FileName = "free.rom", Size = 4, Sha256 = Sha1234)]
        [MachineFreeRom("video", "Free", License = "MIT", Url = FileUrl + "2", FileName = "free2.rom", Size = 4, Sha256 = Sha1234)]
        private abstract class TwoSlots : NeverBuilt { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = true, Files = new[] { "free.rom" })]
        [MachineRom("video", Required = true, Files = new[] { "own.rom" })]
        [MachineFreeRom("system", "Free", License = "MIT", Url = FileUrl, FileName = "free.rom", Size = 4, Sha256 = Sha1234)]
        private abstract class HalfKnown : NeverBuilt { }

        [MediaDirectory(MachineMediaType.Firmware, "ROMs")]
        [MachineRom("system", Required = false, Files = new[] { "free.rom" })]
        [MachineFreeRom("system", "Free", License = "MIT", Url = FileUrl, FileName = "free.rom", Size = 4, Sha256 = Sha1234)]
        private abstract class OptionalOnly : NeverBuilt { }
    }
}
