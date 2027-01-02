//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Storage;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.ZXSpectrum.Rom;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The new disks of the ZX Spectrum +3: the two kinds its drives offer, and with the ROMs what +3DOS does with a
    /// file of each kind that the command <c>machine.newdisk</c> made.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumPlus3NewDiskTests
    {
        // The SHA-256 of the two new files, as measured. The test of the Storage window holds the same two numbers, so
        // what the ROMs prove here about the files of the command holds for the files the window makes.
        private const string FormattedSha256 = "6F3F86F0F32E0C998550BBF8176C732A7731B5CED6E8C9B6B64EAC55FF737E3E";
        private const string UnformattedSha256 = "68894661ECC31425B1821CCCFC51989EE987402E7ED1B5F5CBCC57A9B2497F92";

        private string _folder = string.Empty;

        /// <summary>
        /// Makes the temp folder the disk images of a test live in.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-plus3-newdisk-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Removes the temp folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                // The folder is in the temp folder of the computer; a file still held is left there.
            }
        }

        /// <summary>
        /// Each drive of the +3 offers two kinds of new disk, the formatted one first, both a <c>.dsk</c> file of
        /// 194816 bytes: 256 bytes, then 40 tracks of 256 + 9 x 512 bytes. With the second drive plugged in, B:
        /// offers the same two.
        /// </summary>
        /// <param name="secondDrive">
        /// Whether drive B: is plugged in.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void EachDrive_OffersAFormattedAndAnUnformattedDisk(bool secondDrive)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            m.SetSecondDrive(secondDrive);

            for (int unit = 0; unit < (secondDrive ? 2 : 1); unit++)
            {
                IReadOnlyList<StorageImageSize> kinds = m.GetImageSizes(ZXSpectrumMachine.DiskSlotId, unit);
                Assert.That(kinds, Has.Count.EqualTo(2), "drive " + unit);

                Assert.That(kinds[0].Id, Is.EqualTo("formatted"));
                Assert.That(kinds[0].DisplayName, Is.EqualTo("Spectrum +3 disk, formatted"));
                Assert.That(kinds[0].IsFormatted, Is.True);
                Assert.That(kinds[0].Maker, Is.EqualTo(StorageImageSize.LayoutMaker));
                Assert.That(kinds[0].MakerOption, Is.EqualTo("amstrad-pcw-180k"));
                Assert.That(kinds[0].Bytes, Is.EqualTo(194816));
                Assert.That(kinds[0].FileExtension, Is.EqualTo(".dsk"));

                Assert.That(kinds[1].Id, Is.EqualTo("unformatted"));
                Assert.That(kinds[1].DisplayName, Is.EqualTo("Spectrum +3 disk, unformatted"));
                Assert.That(kinds[1].IsFormatted, Is.False);
                Assert.That(kinds[1].Maker, Is.EqualTo(StorageImageSize.DskContainerMaker));
                Assert.That(kinds[1].MakerOption, Is.EqualTo("40,1,9,2"));
                Assert.That(kinds[1].Bytes, Is.EqualTo(194816));
                Assert.That(kinds[1].FileExtension, Is.EqualTo(".dsk"));
            }
            if (!secondDrive) Assert.That(m.GetImageSizes(ZXSpectrumMachine.DiskSlotId, 1), Is.Empty, "there is no drive B:");
        }

        /// <summary>
        /// The command lists the two kinds, and makes each in either drive. The unformatted file is what
        /// <see cref="CpcDiskImage.NewUnformatted"/> gives; the formatted file has 9 sectors on each of its 40 tracks,
        /// every data byte E5h. Each goes into the drive it was made for.
        /// </summary>
        [Test]
        public void TheCommand_MakesBothKinds_ForBothDrives()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            m.SetSecondDrive(true);
            CommandDispatcher commands = NewCommands(m, out ZXSpectrumCommandModuleTests.RecordingContext context);

            commands.InvokeText("machine.newdisk disk", context);
            string list = string.Join("\n", context.Sink.Lines);
            Assert.That(context.Sink.Errors, Is.Empty);
            Assert.That(list.IndexOf("Spectrum +3 disk, formatted", StringComparison.Ordinal), Is.GreaterThan(0), list);
            Assert.That(list.IndexOf("Spectrum +3 disk, unformatted", StringComparison.Ordinal), Is.GreaterThan(list.IndexOf("Spectrum +3 disk, formatted", StringComparison.Ordinal)), "the formatted kind is first:\n" + list);

            for (int unit = 0; unit < 2; unit++)
            {
                string formatted = Path.Combine(_folder, "formatted" + unit + ".dsk");
                string unformatted = Path.Combine(_folder, "unformatted" + unit + ".dsk");
                commands.InvokeText("machine.newdisk disk \"" + formatted + "\" --unit " + unit + " --kind formatted", context);
                commands.InvokeText("machine.newdisk disk \"" + unformatted + "\" --unit " + unit + " --kind unformatted", context);
                Assert.That(context.Sink.Errors, Is.Empty);

                Assert.That(File.ReadAllBytes(unformatted), Is.EqualTo(CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended: false)));
                byte[] file = File.ReadAllBytes(formatted);
                Assert.That(file.Length, Is.EqualTo(194816));
                CpcDiskImage disk = CpcDiskImage.TryOpen(file, true, null)!;
                byte[] sector = new byte[512];
                for (int c = 0; c < 40; c++)
                {
                    Assert.That(disk.SectorCount(c, 0), Is.EqualTo(9), "track " + c);
                    for (int s = 0; s < 9; s++)
                    {
                        Assert.That(disk.ReadSector(c, 0, s, sector), Is.EqualTo(512));
                        Assert.That(Array.FindIndex(sector, NotE5), Is.EqualTo(-1), "track " + c + " sector " + s);
                    }
                }

                Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, unit, formatted, false), Is.True);
                Assert.That(m.IsDiskIn(unit), Is.True);
                Assert.That(m.Unmount(ZXSpectrumMachine.DiskSlotId, unit), Is.True);
                Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, unit, unformatted, false), Is.True);
                Assert.That(m.IsDiskIn(unit), Is.True);
                Assert.That(m.Unmount(ZXSpectrumMachine.DiskSlotId, unit), Is.True);
            }
        }

        /// <summary>
        /// With the ROMs, the formatted new disk, which has E5h in every byte and no disk specification in its first
        /// sector: +3DOS takes it as a disk of 173K. CAT says "No files found" and "173K free"; SAVE ends with
        /// "0 OK"; CAT then lists the file with 1K and says "172K free" (read from the screen with the ROMs in this
        /// machine). +3DOS leaves the first sector as it is.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void WithItsRoms_TheFormattedNewDisk_IsUsedByPlus3Dos()
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(ZXSpectrumPlus3DiskTests.NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            string path = MakeAndPutIn(m, "formatted");

            ZXSpectrumPlus3DiskTests.GoToPlus3Basic(m);
            Plus3TestKeys.TypeLine(m, "cat \"a:\"");
            Assert.That(ZXSpectrumPlus3DiskTests.WaitForScreen(m, "0 OK"), Is.True, "CAT ends with 0 OK:\n" + ZXSpectrumPlus3DiskTests.Screen(m));
            string empty = ZXSpectrumPlus3DiskTests.Screen(m);
            TestContext.Out.WriteLine(empty);
            Assert.That(empty, Does.Contain("No files found"));
            Assert.That(empty, Does.Contain("173K free"));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            SaveAndList(m);

            m.EjectDisk(0);
            byte[] written = File.ReadAllBytes(path);
            Assert.That(written.Length, Is.EqualTo(194816), "the file has the size it had");
            Assert.That(ZXSpectrumPlus3DiskTests.IndexOf(written, "PLUS3DOS"), Is.GreaterThan(0), "the header +3DOS puts before a file");
            Assert.That(FirstSectorIsAllE5(written), Is.True, "+3DOS writes no disk specification");
        }

        /// <summary>
        /// With the ROMs, the unformatted new disk: FORMAT of +3 BASIC formats it, then SAVE and CAT work as on the
        /// formatted new disk. The first sector of the disk the ROM formatted holds E5h in every byte: the ROM writes
        /// no disk specification either, which is why +3DOS takes the formatted new disk.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void WithItsRoms_TheUnformattedNewDisk_IsFormattedAndUsedByPlus3Dos()
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(ZXSpectrumPlus3DiskTests.NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            string path = MakeAndPutIn(m, "unformatted");

            ZXSpectrumPlus3DiskTests.GoToPlus3Basic(m);
            Plus3TestKeys.TypeLine(m, "format \"a:\"");
            Assert.That(ZXSpectrumPlus3DiskTests.WaitForScreen(m, "0 OK"), Is.True, "FORMAT ends with 0 OK:\n" + ZXSpectrumPlus3DiskTests.Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            byte[] formatted = File.ReadAllBytes(path);
            CpcDiskImage disk = CpcDiskImage.TryOpen((byte[])formatted.Clone(), true, null)!;
            for (int c = 0; c < 40; c++) Assert.That(disk.SectorCount(c, 0), Is.EqualTo(9), "track " + c);
            Assert.That(disk.SectorId(0, 0, 0).Sector, Is.EqualTo(1), "the first sector of the track in the file is sector 1");
            Assert.That(FirstSectorIsAllE5(formatted), Is.True, "FORMAT of the ROM writes no disk specification");

            SaveAndList(m);
        }

        // ── Private methods ──────────────────────────────────────────────────────

        // Makes a new disk of a kind with the command, as a user does, and puts it in drive A: through the storage slot.
        private string MakeAndPutIn(ZXSpectrumMachine m, string kind)
        {
            CommandDispatcher commands = NewCommands(m, out ZXSpectrumCommandModuleTests.RecordingContext context);
            string path = Path.Combine(_folder, "new.dsk");
            commands.InvokeText("machine.newdisk disk \"" + path + "\" --kind " + kind, context);
            Assert.That(context.Sink.Errors, Is.Empty);
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            TestContext.Out.WriteLine("SHA-256 of the new file: " + hash);
            Assert.That(hash, Is.EqualTo(kind == "formatted" ? FormattedSha256 : UnformattedSha256), "the file these tests prove with the ROMs is this one, byte for byte");
            Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, 0, path, false), Is.True);
            return path;
        }

        // In the editor of +3 BASIC: saves a program of one line as "T" on the disk in A: and lists the disk.
        private static void SaveAndList(ZXSpectrumMachine m)
        {
            Plus3TestKeys.TypeLine(m, "10 rem hello");
            Plus3TestKeys.TypeLine(m, "save \"a:t\"");
            Assert.That(ZXSpectrumPlus3DiskTests.WaitForScreen(m, "0 OK"), Is.True, "SAVE ends with 0 OK:\n" + ZXSpectrumPlus3DiskTests.Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            Plus3TestKeys.TypeLine(m, "cat \"a:\"");
            Assert.That(ZXSpectrumPlus3DiskTests.WaitForScreen(m, "0 OK"), Is.True, "CAT ends with 0 OK:\n" + ZXSpectrumPlus3DiskTests.Screen(m));
            string catalogue = ZXSpectrumPlus3DiskTests.Screen(m);
            TestContext.Out.WriteLine(catalogue);
            Assert.That(catalogue, Does.Contain("T       .      1K"));
            Assert.That(catalogue, Does.Contain("172K free"));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
        }

        // Whether the first sector of track 0 in a .dsk file of 9 sectors of 512 bytes a track, the 512 bytes after
        // the disk information block and the track information block, holds E5h in every byte. Only for a file whose
        // first sector in the file is sector 1, as in both files of these tests.
        private static bool FirstSectorIsAllE5(byte[] file)
        {
            for (int i = 0; i < 512; i++)
            {
                if (file[512 + i] != 0xE5) return false;
            }
            return true;
        }

        private static bool NotE5(byte b) => b != 0xE5;

        // The commands of the program for a machine, as a host has them, and a context that keeps what is written.
        private static CommandDispatcher NewCommands(ZXSpectrumMachine m, out ZXSpectrumCommandModuleTests.RecordingContext context)
        {
            ZXSpectrumCommandModuleTests.FakeSession session = new ZXSpectrumCommandModuleTests.FakeSession();
            session.AttachForTest(m);
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, new NoCatalogue()));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            context = new ZXSpectrumCommandModuleTests.RecordingContext(session);
            registry.BindContext(context);
            return dispatcher;
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        // A list of machines with nothing in it: machine.newdisk works on the machine that is running.
        private sealed class NoCatalogue : IMachineCatalogue
        {
            public event CatalogueChanged? OnChanged;

            public IReadOnlyList<MachineCatalogueEntry> Entries { get; } = new List<MachineCatalogueEntry>();

            public void Rescan()
            {
                _ = OnChanged;
            }

            public MachineCatalogueEntry? FindById(string id) => null;

            public MachineCatalogueEntry? FindByDisplayName(string name) => null;
        }
    }
}
