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
    /// The store's install map (<c>install-map.json</c>): reading it, and copying the files it
    /// names (drive ROMs, test data files, symbol files) into a data folder. The store and the
    /// data folder are both made up in a temporary folder: the user's own data folder is never
    /// touched.
    /// </summary>
    [TestFixture]
    public sealed class StoreInstallMapTests
    {
        private string _root = string.Empty;
        private string _store = string.Empty;
        private string _data = string.Empty;
        private List<string> _lines = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreStoreInstallMapTests", Guid.NewGuid().ToString("N"));
            _store = Path.Combine(_root, "store");
            _data = Path.Combine(_root, "home");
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

        // ── Reading the file ────────────────────────────────────────────────

        [Test]
        public void AStoreWithoutAnInstallMap_GivesNone()
        {
            Assert.That(StoreInstallMap.Read(_store), Is.Null);
        }

        [Test]
        public void TheEntriesAreReadInTheOrderOfTheFile()
        {
            WriteMap("{ \"entries\": [ "
                + "{ \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" }, "
                + "{ \"from\": \"Apple/test-data/symbols/MacintoshIIci.symmap\", \"to\": \"Machines/Macintosh/Symbols\" } ] }");

            StoreInstallMap? map = StoreInstallMap.Read(_store);

            Assert.That(map, Is.Not.Null);
            Assert.That(map!.Path, Is.EqualTo(Path.Combine(_store, "install-map.json")));
            Assert.That(map.Entries.Count, Is.EqualTo(2));
            Assert.That(map.Entries[0].From, Is.EqualTo("Generic/software/cpm-cpu-tests/*"));
            Assert.That(map.Entries[0].To, Is.EqualTo("TestData/CpmPrograms/"));
            Assert.That(map.Entries[1].From, Is.EqualTo("Apple/test-data/symbols/MacintoshIIci.symmap"));
            Assert.That(map.Entries[1].To, Is.EqualTo("Machines/Macintosh/Symbols"));
        }

        [Test]
        public void AFileThatIsNotJson_IsRefused_NamingTheFile()
        {
            WriteMap("{ \"entries\": [ ");

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => StoreInstallMap.Read(_store));

            Assert.That(ex!.Message, Does.Contain(Path.Combine(_store, "install-map.json")));
        }

        [Test]
        public void AFileWithoutTheEntriesList_IsRefused()
        {
            WriteMap("[ { \"from\": \"a/b\", \"to\": \"c\" } ]");

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => StoreInstallMap.Read(_store));

            Assert.That(ex!.Message, Does.Contain("entries"));
        }

        // An entry that could read outside the store or write outside the data folder, or that is
        // written in a way the tool does not follow, makes the whole file refused; the text says
        // which entry.
        [TestCase("../outside/*", "TestData/X", "..")]
        [TestCase("/abs/file", "TestData/X", "leading /")]
        [TestCase("C:/abs/file", "TestData/X", "drive letter")]
        [TestCase("a\\b\\file", "TestData/X", "not \\")]
        [TestCase("a/*/file", "TestData/X", "only in its last part")]
        [TestCase("a/folder/", "TestData/X", "file name or a pattern")]
        [TestCase("", "TestData/X", "empty")]
        [TestCase("a/file", "../X", "..")]
        [TestCase("a/file", "/X", "leading /")]
        [TestCase("a/file", "D:/X", "drive letter")]
        [TestCase("a/file", "TestData/*", "may not hold")]
        [TestCase("a/file", "", "empty")]
        public void AnEntryThatBreaksARule_IsRefused_NamingTheEntry(string from, string to, string expected)
        {
            WriteMap("{ \"entries\": [ { \"from\": \"ok/file\", \"to\": \"TestData/Ok\" }, { \"from\": "
                + System.Text.Json.JsonSerializer.Serialize(from) + ", \"to\": " + System.Text.Json.JsonSerializer.Serialize(to) + " } ] }");

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => StoreInstallMap.Read(_store));

            Assert.That(ex!.Message, Does.Contain("entry 2"));
            Assert.That(ex.Message, Does.Contain(expected));
        }

        [Test]
        public void AnEntryWithoutFromOrTo_IsRefused()
        {
            WriteMap("{ \"entries\": [ { \"form\": \"a/b\", \"to\": \"c\" } ] }");

            InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => StoreInstallMap.Read(_store));

            Assert.That(ex!.Message, Does.Contain("entry 1").And.Contain("\"from\""));
        }

        // ── The pattern of file names ───────────────────────────────────────

        [TestCase("*", "anything.bin", true)]
        [TestCase("win311-*", "win311-epson9-fx80-write.prn", true)]
        [TestCase("win311-*", "gs-epson-3page.prn", false)]
        [TestCase("bg-*.hex.txt", "bg-ex01-ex02-gifrun.hex.txt", true)]
        [TestCase("bg-*.hex.txt", "notis-bg-ex01-ex02.bin", false)]
        [TestCase("sun2-*.nm", "sun2-sunos3.2.nm", true)]
        [TestCase("sun2-*.nm", "sun3-sunos4.1.1.nm", false)]
        [TestCase("[0-9]*", "01", true)]
        [TestCase("[0-9]*", "10", true)]
        [TestCase("[0-9]*", "README.md", false)]
        [TestCase("[!0-9]*", "README.md", true)]
        [TestCase("[!0-9]*", "01", false)]
        [TestCase("0?", "01", true)]
        [TestCase("0?", "010", false)]
        [TestCase("MacintoshIIci.symmap", "MacintoshIIci.symmap", true)]
        [TestCase("MacintoshIIci.symmap", "macintoshiici.symmap", false)]
        [TestCase("a*b*c", "a-b-b-c", true)]
        [TestCase("a*b*c", "a-b-b", false)]
        [TestCase("[abc].rom", "b.rom", true)]
        [TestCase("[abc].rom", "d.rom", false)]
        public void NameMatches_FollowsStarQuestionMarkAndSets(string pattern, string name, bool expected)
        {
            Assert.That(StoreInstallMap.NameMatches(pattern, name), Is.EqualTo(expected));
        }

        // ── Copying what the map names ──────────────────────────────────────

        [Test]
        public void TheFilesAnEntryNames_LandInItsFolderUnderTheDataFolder()
        {
            Put("Generic/software/cpm-cpu-tests/zexall.com", 1);
            Put("Generic/software/cpm-cpu-tests/CPUTEST.COM", 2);
            Put("Apple/test-data/macintosh-iici-rom-symbols/MacintoshIIci.symmap", 3);
            Put("Commodore/drives/1571/working-set/1571-rom.310654-05.bin", 4);
            WriteMap("{ \"entries\": [ "
                + "{ \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" }, "
                + "{ \"from\": \"Apple/test-data/macintosh-iici-rom-symbols/MacintoshIIci.symmap\", \"to\": \"Machines/Macintosh/Symbols/\" }, "
                + "{ \"from\": \"Commodore/drives/1571/working-set/*\", \"to\": \"Drives/1571/ROMs/\" } ] }");

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(clean, Is.True, string.Join("\n", _lines));
            Assert.That(installer.Copied, Is.EqualTo(4));
            Assert.That(installer.MapProblems, Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(Path.Combine(_data, "TestData", "CpmPrograms", "zexall.com")), Is.EqualTo(Bytes(1)));
            Assert.That(File.ReadAllBytes(Path.Combine(_data, "TestData", "CpmPrograms", "CPUTEST.COM")), Is.EqualTo(Bytes(2)));
            Assert.That(File.ReadAllBytes(Path.Combine(_data, "Machines", "Macintosh", "Symbols", "MacintoshIIci.symmap")), Is.EqualTo(Bytes(3)));
            Assert.That(File.ReadAllBytes(Path.Combine(_data, "Drives", "1571", "ROMs", "1571-rom.310654-05.bin")), Is.EqualTo(Bytes(4)));
        }

        [Test]
        public void OnlyTheFilesThatFitThePattern_AreCopied_AndFoldersBelowAreNotRead()
        {
            Put("Sun/software/sunos-tape-1/01", 1);
            Put("Sun/software/sunos-tape-1/10", 2);
            Put("Sun/software/sunos-tape-1/notes.txt", 3);
            Put("Sun/software/sunos-tape-1/deeper/05", 4);
            WriteMap("{ \"entries\": [ { \"from\": \"Sun/software/sunos-tape-1/[0-9]*\", \"to\": \"TestData/SunTape/\" } ] }");

            RomStoreInstaller installer = New(dryRun: false);
            installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            string[] copied = Directory.GetFiles(Path.Combine(_data, "TestData", "SunTape"), "*", SearchOption.AllDirectories);
            Array.Sort(copied, StringComparer.Ordinal);
            Assert.That(copied, Is.EqualTo(new[]
            {
                Path.Combine(_data, "TestData", "SunTape", "01"),
                Path.Combine(_data, "TestData", "SunTape", "10"),
            }));
        }

        [Test]
        public void ReadmeAndSourceNotes_AreNeverCopied_EvenWhenThePatternFitsThem()
        {
            Put("Generic/software/cpm-cpu-tests/zexall.com", 1);
            Put("Generic/software/cpm-cpu-tests/README.md", 2);
            Put("Generic/software/cpm-cpu-tests/SOURCE-NOTES.md", 3);
            WriteMap("{ \"entries\": [ { \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" } ] }");

            RomStoreInstaller installer = New(dryRun: false);
            installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(installer.Copied, Is.EqualTo(1));
            Assert.That(Directory.GetFiles(Path.Combine(_data, "TestData", "CpmPrograms")), Has.Length.EqualTo(1));
        }

        [Test]
        public void AFileThatIsThereWithOtherBytes_IsLeftAlone_AndReportedAsAClash()
        {
            Put("Sun/test-data/sunos-kernel-symbols/sun2-sunos2.0.nm", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Sun/test-data/sunos-kernel-symbols/sun2-*.nm\", \"to\": \"TestData/SunKernelSymbols/\" } ] }");
            string mine = Path.Combine(_data, "TestData", "SunKernelSymbols", "sun2-sunos2.0.nm");
            Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
            File.WriteAllBytes(mine, Bytes(7));

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(clean, Is.False);
            Assert.That(installer.Clashes, Is.EqualTo(1));
            Assert.That(installer.Copied, Is.EqualTo(0));
            Assert.That(File.ReadAllBytes(mine), Is.EqualTo(Bytes(7)), "the user's own file is never overwritten");
        }

        [Test]
        public void AFileThatIsThereWithTheSameBytes_IsCountedAsPresent_SoASecondRunCopiesNothing()
        {
            Put("Sun/test-data/sunos-kernel-symbols/sun2-sunos2.0.nm", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Sun/test-data/sunos-kernel-symbols/sun2-*.nm\", \"to\": \"TestData/SunKernelSymbols/\" } ] }");
            StoreInstallMap map = StoreInstallMap.Read(_store)!;

            Assert.That(New(dryRun: false).InstallMap(map, _data), Is.True);
            RomStoreInstaller second = New(dryRun: false);
            bool clean = second.InstallMap(map, _data);

            Assert.That(clean, Is.True);
            Assert.That(second.Copied, Is.EqualTo(0));
            Assert.That(second.AlreadyThere, Is.EqualTo(1));
        }

        [Test]
        public void ADryRun_CopiesNothing_ButSaysAndCountsWhatItWouldCopy()
        {
            Put("Generic/test-data/printer-captures/win311-epson9-fx80-write.prn", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Generic/test-data/printer-captures/win311-*\", \"to\": \"TestData/Win311Printer/\" } ] }");

            RomStoreInstaller installer = New(dryRun: true);
            installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(installer.Copied, Is.EqualTo(1));
            Assert.That(Directory.Exists(_data), Is.False, "a dry run makes no folder");
            Assert.That(string.Join("\n", _lines), Does.Contain("would copy").And.Contain("win311-epson9-fx80-write.prn"));
        }

        // A line of the map that copies nothing is a mistake in the map or a hole in the store.
        // It is counted and said; it is never passed over as if all was well.
        [Test]
        public void AnEntryThatFitsNoFile_IsAProblem_NotASilentNothing()
        {
            Put("Generic/test-data/printer-captures/gs-epson-3page.prn", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Generic/test-data/printer-captures/win311-*\", \"to\": \"TestData/Win311Printer/\" } ] }");

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(clean, Is.False);
            Assert.That(installer.MapProblems, Is.EqualTo(1));
            Assert.That(string.Join("\n", _lines), Does.Contain("Generic/test-data/printer-captures/win311-*"));
        }

        [Test]
        public void AnEntryWhoseFolderIsNotInTheStore_IsAProblem()
        {
            WriteMap("{ \"entries\": [ { \"from\": \"Nowhere/files/*\", \"to\": \"TestData/X/\" } ] }");

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(clean, Is.False);
            Assert.That(installer.MapProblems, Is.EqualTo(1));
            Assert.That(Directory.Exists(_data), Is.False);
        }

        [Test]
        public void ATargetFolderSpelledAnotherWay_IsUsedAsItIs()
        {
            Put("Commodore/drives/1571/working-set/1571-rom.310654-05.bin", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Commodore/drives/1571/working-set/*\", \"to\": \"Drives/1571/ROMs/\" } ] }");
            string existing = Path.Combine(_data, "Drives", "1571", "Roms");
            Directory.CreateDirectory(existing);

            New(dryRun: false).InstallMap(StoreInstallMap.Read(_store)!, _data);

            string[] folders = Directory.GetDirectories(Path.Combine(_data, "Drives", "1571"));
            Assert.That(folders.Length, Is.EqualTo(1), "no second ROMs folder beside the one that was there");
            Assert.That(Path.GetFileName(folders[0]), Is.EqualTo("Roms"));
            Assert.That(File.Exists(Path.Combine(folders[0], "1571-rom.310654-05.bin")), Is.True);
        }

        // ── The test data folder somewhere else (RETROCORE_TESTDATA) ────────

        // With a test data folder of its own, a target that starts with TestData/ goes into that
        // folder (the folder takes the place of "TestData", it is not put under it), and every
        // other target goes under the data folder as before.
        [Test]
        public void WithATestDataFolderOfItsOwn_TestDataTargetsGoThere_AndTheOthersUnderTheDataFolder()
        {
            Put("Generic/software/cpm-cpu-tests/zexall.com", 1);
            Put("Apple/test-data/macintosh-iici-rom-symbols/MacintoshIIci.symmap", 3);
            Put("Commodore/drives/1571/working-set/1571-rom.310654-05.bin", 4);
            WriteMap("{ \"entries\": [ "
                + "{ \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" }, "
                + "{ \"from\": \"Apple/test-data/macintosh-iici-rom-symbols/MacintoshIIci.symmap\", \"to\": \"Machines/Macintosh/Symbols/\" }, "
                + "{ \"from\": \"Commodore/drives/1571/working-set/*\", \"to\": \"Drives/1571/ROMs/\" } ] }");
            string testData = Path.Combine(_root, "own-test-data");

            RomStoreInstaller installer = New(dryRun: false);
            bool clean = installer.InstallMap(StoreInstallMap.Read(_store)!, _data, testData);

            Assert.That(clean, Is.True, string.Join("\n", _lines));
            Assert.That(installer.Copied, Is.EqualTo(3));
            Assert.That(File.ReadAllBytes(Path.Combine(testData, "CpmPrograms", "zexall.com")), Is.EqualTo(Bytes(1)));
            Assert.That(Directory.Exists(Path.Combine(testData, "TestData")), Is.False, "no TestData folder inside the test data folder");
            Assert.That(Directory.Exists(Path.Combine(_data, "TestData")), Is.False, "nothing of the test data went under the data folder");
            Assert.That(File.ReadAllBytes(Path.Combine(_data, "Machines", "Macintosh", "Symbols", "MacintoshIIci.symmap")), Is.EqualTo(Bytes(3)));
            Assert.That(File.ReadAllBytes(Path.Combine(_data, "Drives", "1571", "ROMs", "1571-rom.310654-05.bin")), Is.EqualTo(Bytes(4)));
            Assert.That(Directory.Exists(Path.Combine(testData, "Machines")), Is.False);
            Assert.That(Directory.Exists(Path.Combine(testData, "Drives")), Is.False);
        }

        // Without one (null), the three-argument call does what the two-argument call does.
        [Test]
        public void WithNoTestDataFolderOfItsOwn_TestDataTargetsGoUnderTheDataFolder()
        {
            Put("Generic/software/cpm-cpu-tests/zexall.com", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" } ] }");

            New(dryRun: false).InstallMap(StoreInstallMap.Read(_store)!, _data, null);

            Assert.That(File.Exists(Path.Combine(_data, "TestData", "CpmPrograms", "zexall.com")), Is.True);
        }

        // Only a first part that IS TestData counts: a folder whose name starts the same way, and
        // a TestData further down, stay under the data folder.
        [Test]
        public void OnlyAFirstPartThatIsTestData_GoesToTheTestDataFolder()
        {
            Put("a/one.bin", 1);
            Put("b/two.bin", 2);
            WriteMap("{ \"entries\": [ "
                + "{ \"from\": \"a/*\", \"to\": \"TestDataOther/X/\" }, "
                + "{ \"from\": \"b/*\", \"to\": \"Machines/TestData/\" } ] }");
            string testData = Path.Combine(_root, "own-test-data");

            New(dryRun: false).InstallMap(StoreInstallMap.Read(_store)!, _data, testData);

            Assert.That(File.Exists(Path.Combine(_data, "TestDataOther", "X", "one.bin")), Is.True);
            Assert.That(File.Exists(Path.Combine(_data, "Machines", "TestData", "two.bin")), Is.True);
            Assert.That(Directory.Exists(testData), Is.False);
        }

        // A dry run says the folder the file would go to, and makes nothing there.
        [Test]
        public void WithATestDataFolderOfItsOwn_ADryRunNamesIt_AndMakesNothing()
        {
            Put("Generic/software/cpm-cpu-tests/zexall.com", 1);
            WriteMap("{ \"entries\": [ { \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" } ] }");
            string testData = Path.Combine(_root, "own-test-data");

            RomStoreInstaller installer = New(dryRun: true);
            installer.InstallMap(StoreInstallMap.Read(_store)!, _data, testData);

            Assert.That(installer.Copied, Is.EqualTo(1));
            Assert.That(string.Join("\n", _lines), Does.Contain("-> " + Path.Combine(testData, "CpmPrograms", "zexall.com")));
            Assert.That(Directory.Exists(testData), Is.False, "a dry run makes no folder");
        }

        [Test]
        public void ATestDataFolderThatIsNotAFullPath_IsRefused()
        {
            WriteMap("{ \"entries\": [ ] }");

            Assert.Throws<ArgumentException>(() => New(dryRun: false).InstallMap(StoreInstallMap.Read(_store)!, _data, "relative"));
        }

        // The ROM sets and the install map are counted together in one installer.
        [Test]
        public void TheRomSetsAndTheMap_AreCountedInTheSameNumbers()
        {
            Put("Tiki/roms/Tiki100/v2.03w/kontiki.rom", 1);
            Put("Generic/software/cpm-cpu-tests/zexall.com", 2);
            WriteMap("{ \"entries\": [ { \"from\": \"Generic/software/cpm-cpu-tests/*\", \"to\": \"TestData/CpmPrograms/\" } ] }");

            RomStoreInstaller installer = New(dryRun: false);
            bool roms = installer.Run();
            bool map = installer.InstallMap(StoreInstallMap.Read(_store)!, _data);

            Assert.That(roms && map, Is.True);
            Assert.That(installer.Copied, Is.EqualTo(2));
            Assert.That(File.Exists(Path.Combine(_data, "Machines", "Tiki100", "ROMs", "kontiki.rom")), Is.True);
            Assert.That(File.Exists(Path.Combine(_data, "Machines", "Tiki100", "ROMs", "install-map.json")), Is.False);
        }

        private RomStoreInstaller New(bool dryRun)
        {
            return new RomStoreInstaller(_store, Path.Combine(_data, "Machines"), "ROMs", dryRun, _lines.Add);
        }

        private void WriteMap(string json)
        {
            File.WriteAllText(Path.Combine(_store, StoreInstallMap.FileName), json);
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
