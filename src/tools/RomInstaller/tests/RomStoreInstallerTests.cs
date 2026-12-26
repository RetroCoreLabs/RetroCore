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

namespace RetroCore.Tools.RomInstaller.Tests
{
    /// <summary>
    /// The ROM store installer on a made-up store and a made-up Machines folder, both in a
    /// temporary folder: the user's own data folder is never touched.
    /// </summary>
    [TestFixture]
    public sealed class RomStoreInstallerTests
    {
        private string _root = string.Empty;
        private string _store = string.Empty;
        private string _machines = string.Empty;
        private List<string> _lines = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreRomInstallerTests", Guid.NewGuid().ToString("N"));
            _store = Path.Combine(_root, "store");
            _machines = Path.Combine(_root, "home", "Machines");
            Directory.CreateDirectory(_store);
            _lines = new List<string>();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        [Test]
        public void EverySetOfAMachine_LandsInThatMachinesRomsFolder_AndTheReadmeDoesNot()
        {
            Put("Tiki/roms/Tiki100/v2.03w/kontiki.rom", 1);
            Put("Tiki/roms/Tiki100/v2.03w/README.md", 9);
            Put("Tiki/roms/Tiki100/v1.35/kontiki-v1.35.rom", 2);
            Put("NorskData/roms/TDV2215/standard/961125.82S129.u27", 3);

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.Run();

            Assert.That(clean, Is.True);
            Assert.That(installer.Copied, Is.EqualTo(3));
            Assert.That(installer.Machines, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(Path.Combine(_machines, "Tiki100", "ROMs", "kontiki.rom")), Is.EqualTo(Bytes(1)));
            Assert.That(File.ReadAllBytes(Path.Combine(_machines, "Tiki100", "ROMs", "kontiki-v1.35.rom")), Is.EqualTo(Bytes(2)));
            Assert.That(File.ReadAllBytes(Path.Combine(_machines, "TDV2215", "ROMs", "961125.82S129.u27")), Is.EqualTo(Bytes(3)));
            Assert.That(File.Exists(Path.Combine(_machines, "Tiki100", "ROMs", "README.md")), Is.False, "the set's description is not a ROM");
        }

        // SOURCE-NOTES.md says where the files beside it came from. Like README.md it is about the
        // ROM files, not one of them, wherever in the set it sits.
        [Test]
        public void SourceNotesAndAReadmeDeeperInASet_AreNotCopiedEither()
        {
            Put("Tiki/roms/Tiki100/v2.03w/kontiki.rom", 1);
            Put("Tiki/roms/Tiki100/v2.03w/SOURCE-NOTES.md", 8);
            Put("Tiki/roms/Tiki100/v2.03w/extra/font.rom", 2);
            Put("Tiki/roms/Tiki100/v2.03w/extra/README.md", 9);

            RomStoreInstaller installer = New(dryRun: false);
            installer.Run();

            Assert.That(installer.Copied, Is.EqualTo(2));
            string roms = Path.Combine(_machines, "Tiki100", "ROMs");
            Assert.That(File.Exists(Path.Combine(roms, "kontiki.rom")), Is.True);
            Assert.That(File.Exists(Path.Combine(roms, "extra", "font.rom")), Is.True);
            Assert.That(File.Exists(Path.Combine(roms, "SOURCE-NOTES.md")), Is.False);
            Assert.That(File.Exists(Path.Combine(roms, "extra", "README.md")), Is.False);
        }

        [Test]
        public void AFileThatIsThereWithOtherBytes_IsLeftAlone_AndReportedAsAClash()
        {
            Put("Apple/roms/AppleI/basic/apple1.rom", 1);
            string mine = Path.Combine(_machines, "AppleI", "ROMs", "apple1.rom");
            Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
            File.WriteAllBytes(mine, Bytes(7));

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.Run();

            Assert.That(clean, Is.False);
            Assert.That(installer.Clashes, Is.EqualTo(1));
            Assert.That(installer.Copied, Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(mine), Is.EqualTo(Bytes(7)), "the user's own file is never overwritten");
        }

        [Test]
        public void AFileThatIsThereWithTheSameBytes_IsCountedAsPresent_SoASecondRunCopiesNothing()
        {
            Put("Apple/roms/AppleI/basic/apple1.rom", 1);

            Assert.That(New(dryRun: false).Run(), Is.True);
            RomStoreInstaller second = New(dryRun: false);
            bool clean = second.Run();

            Assert.That(clean, Is.True);
            Assert.That(second.Copied, Is.EqualTo(0));
            Assert.That(second.AlreadyThere, Is.EqualTo(1));
        }

        [Test]
        public void ADryRun_CopiesNothing_ButCountsWhatItWouldCopy()
        {
            Put("Apple/roms/AppleI/basic/apple1.rom", 1);

            RomStoreInstaller installer = New(dryRun: true);
            installer.Run();

            Assert.That(installer.Copied, Is.EqualTo(1));
            Assert.That(Directory.Exists(_machines), Is.False, "a dry run makes no folder");
        }

        [Test]
        public void OnlyTheRomsFolderOfAFamilyIsRead_LibraryAndSoftwareAreLeftOut()
        {
            Put("Commodore/library/C64/kernal.rom", 1);
            Put("Sun/software/sunos-tape-1/01", 2);
            Put("Commodore/roms/CommodoreLCD/13apr/kizapr-u102.bin", 3);

            RomStoreInstaller installer = New(dryRun: false);
            installer.Run();

            Assert.That(installer.Copied, Is.EqualTo(1));
            Assert.That(Directory.Exists(Path.Combine(_machines, "C64")), Is.False);
        }

        [Test]
        public void ARomsFolderSpelledAnotherWay_IsUsedAsItIs()
        {
            Put("Sun/roms/Sun3/3-60/sun3_60_v3.0.1.bin", 1);
            string existing = Path.Combine(_machines, "Sun3", "Roms");
            Directory.CreateDirectory(existing);

            New(dryRun: false).Run();

            string[] folders = Directory.GetDirectories(Path.Combine(_machines, "Sun3"));
            Assert.That(folders.Length, Is.EqualTo(1), "no second ROMs folder beside the one that was there");
            Assert.That(Path.GetFileName(folders[0]), Is.EqualTo("Roms"));
            Assert.That(File.Exists(Path.Combine(folders[0], "sun3_60_v3.0.1.bin")), Is.True);
        }

        [Test]
        public void AStoreFolderThatDoesNotExist_IsAnError_NotAnEmptyResult()
        {
            RomStoreInstaller installer = new RomStoreInstaller(Path.Combine(_root, "nowhere"), _machines, "ROMs", false, _lines.Add);

            Assert.That(() => installer.Run(), Throws.TypeOf<DirectoryNotFoundException>());
        }

        private RomStoreInstaller New(bool dryRun)
        {
            return new RomStoreInstaller(_store, _machines, "ROMs", dryRun, _lines.Add);
        }

        private void Put(string relative, byte seed)
        {
            string path = Path.Combine(_store, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, Bytes(seed));
        }

        // More than one read buffer long, so the byte compare is tried across a buffer edge.
        private static byte[] Bytes(byte seed)
        {
            byte[] data = new byte[5000];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(seed + i);
            }
            return data;
        }
    }
}
