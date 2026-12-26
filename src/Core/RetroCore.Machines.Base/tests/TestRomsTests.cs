//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Tests for the shared ROM helper for tests (<see cref="TestRoms"/>, one source file compiled
    /// into every test project that can look a machine's ROMs up).
    /// </summary>
    /// <remarks>
    /// Every folder here is a temporary one. The data folder in use is set with
    /// <see cref="RetroCorePaths.UseFoldersUntilDisposed"/>, and the folder
    /// <see cref="TestRoms.CopyInto(string, Type, string)"/> reads from is given by the test, so
    /// the user's own data folder is neither read nor written.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class TestRomsTests
    {
        /// <summary>The folder name of the marker machine under <c>Machines</c>.</summary>
        private const string MarkerFolder = "TestRomsMarker";

        private string _tempRoot = string.Empty;
        private string _dataRoot = string.Empty;
        private string _romsDir = string.Empty;
        private RetroCorePaths.FoldersScope? _scope;

        /// <summary>
        /// Makes a temporary data folder with an empty ROM folder for the marker machine and puts
        /// it in use.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "RetroCore-TestRoms-Tests-" + Guid.NewGuid().ToString("N"));
            _dataRoot = Path.Combine(_tempRoot, "data");
            _romsDir = Path.Combine(_dataRoot, RetroCorePaths.MachinesSubfolder, MarkerFolder, RetroCorePaths.RomsSubfolder);
            Directory.CreateDirectory(_romsDir);
            _scope = RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot);
        }

        /// <summary>
        /// Puts the earlier data folder back and deletes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _scope?.Dispose();
            _scope = null;
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }

        /// <summary>
        /// With the required ROM missing, <see cref="TestRoms.Require"/> fails the test (it does
        /// not skip it), and the text names the machine, the slot, the file wanted, the folder
        /// searched, and ends with the standard sentence.
        /// </summary>
        [Test]
        public void Require_RequiredRomMissing_FailsWithTheStandardText()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.Require(typeof(MarkerMachine)));

            Assert.That(failure, Is.Not.Null);
            string text = failure!.Message;
            Assert.That(text, Does.Contain("Marker machine (MarkerMachine)"));
            Assert.That(text, Does.Contain("Slot: system"));
            Assert.That(text, Does.Contain("sys.rom"));
            Assert.That(text, Does.Contain(_romsDir));
            Assert.That(text.TrimEnd(), Does.EndWith(TestRoms.ClosingSentence));
        }

        /// <summary>
        /// A missing ROM of a slot the machine does not require is not a reason to fail
        /// <see cref="TestRoms.Require"/>.
        /// </summary>
        [Test]
        public void Require_OnlyAnOptionalRomMissing_DoesNotFail()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            Assert.DoesNotThrow(() => TestRoms.Require(typeof(MarkerMachine)));
            Assert.That(File.Exists(Path.Combine(_romsDir, "font.rom")), Is.False, "the optional ROM is not there in this test");
        }

        /// <summary>
        /// <see cref="TestRoms.Bytes(Type, string)"/> gives the bytes of the file in the ROM folder.
        /// </summary>
        [Test]
        public void Bytes_RomInstalled_GivesTheFileBytes()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            byte[] bytes = TestRoms.Bytes(typeof(MarkerMachine), "system");

            Assert.That(bytes, Is.EqualTo(Seq(16)));
        }

        /// <summary>
        /// <see cref="TestRoms.Bytes(Type, string)"/> fails the test for a missing ROM even when the machine
        /// does not require the slot: the test asked for those bytes.
        /// </summary>
        [Test]
        public void Bytes_OptionalRomMissing_Fails()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.Bytes(typeof(MarkerMachine), "font"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("Slot: font"));
            Assert.That(failure.Message, Does.Contain("font.rom"));
            Assert.That(failure.Message.TrimEnd(), Does.EndWith(TestRoms.ClosingSentence));
        }

        /// <summary>
        /// A file of the wrong size is not a good file: <see cref="TestRoms.Bytes(Type, string)"/> fails and the
        /// text says what is wrong with it.
        /// </summary>
        [Test]
        public void Bytes_RomOfTheWrongSize_Fails()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(15));

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.Bytes(typeof(MarkerMachine), "system"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("15 bytes"));
        }

        /// <summary>
        /// Asking for a slot the machine does not declare fails the test and says so.
        /// </summary>
        [Test]
        public void Bytes_SlotNotDeclared_Fails()
        {
            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.Bytes(typeof(MarkerMachine), "nosuchslot"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("declares no ROM slot named 'nosuchslot'"));
        }

        /// <summary>
        /// A version is found by its checksum in the slot's usual file.
        /// </summary>
        [Test]
        public void VersionBytes_UsualFileIsThatVersion_GivesItsBytes()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            byte[] bytes = TestRoms.VersionBytes(typeof(MarkerMachine), "system", "plain");

            Assert.That(bytes, Is.EqualTo(Seq(16)));
        }

        /// <summary>
        /// A version is found by its checksum in a file of any name beside the usual file.
        /// </summary>
        [Test]
        public void VersionBytes_FileUnderAnotherName_IsFoundByItsChecksum()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));
            File.WriteAllBytes(Path.Combine(_romsDir, "any-name.bin"), OtherVersion());

            byte[] bytes = TestRoms.VersionBytes(typeof(MarkerMachine), "system", "other");

            Assert.That(bytes, Is.EqualTo(OtherVersion()));
        }

        /// <summary>
        /// With no file of that version the test fails, and the text names the machine, the slot,
        /// the version, its checksum and the folder searched, and ends with the standard sentence.
        /// </summary>
        [Test]
        public void VersionBytes_NoFileOfThatVersion_FailsWithTheStandardText()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.VersionBytes(typeof(MarkerMachine), "system", "other"));

            Assert.That(failure, Is.Not.Null);
            string text = failure!.Message;
            Assert.That(text, Does.Contain("Marker machine (MarkerMachine)"));
            Assert.That(text, Does.Contain("Slot: system, version other"));
            Assert.That(text, Does.Contain(OtherVersionSha1));
            Assert.That(text, Does.Contain(_romsDir));
            Assert.That(text.TrimEnd(), Does.EndWith(TestRoms.ClosingSentence));
        }

        /// <summary>
        /// <see cref="TestRoms.Bytes(Type, RomSlotResult)"/> gives the bytes of a lookup result the
        /// caller made itself; here the ROM is found in a second folder, as a ROM shared by two
        /// models is.
        /// </summary>
        [Test]
        public void Bytes_OfALookupResult_FoundInASecondFolder_GivesTheFileBytes()
        {
            string shared = Path.Combine(_tempRoot, "shared-roms");
            Directory.CreateDirectory(shared);
            File.WriteAllBytes(Path.Combine(shared, "font.rom"), Seq(4));
            MachineRomAttribute slot = MachineRomAttribute.Find(typeof(MarkerMachine), "font")!;
            RomSlotResult result = RomManager.ResolveSlot(typeof(MarkerMachine), slot, null, new[] { shared }, searchSubfolders: false);

            byte[] bytes = TestRoms.Bytes(typeof(MarkerMachine), result);

            Assert.That(bytes, Is.EqualTo(Seq(4)));
        }

        /// <summary>
        /// <see cref="TestRoms.Bytes(Type, RomSlotResult)"/> fails the test with the standard text
        /// when the lookup result holds no good file; the text names every folder that lookup
        /// searched, the second one too.
        /// </summary>
        [Test]
        public void Bytes_OfALookupResult_NothingFound_FailsWithTheStandardText()
        {
            string shared = Path.Combine(_tempRoot, "shared-roms");
            Directory.CreateDirectory(shared);
            MachineRomAttribute slot = MachineRomAttribute.Find(typeof(MarkerMachine), "font")!;
            RomSlotResult result = RomManager.ResolveSlot(typeof(MarkerMachine), slot, null, new[] { shared }, searchSubfolders: false);

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.Bytes(typeof(MarkerMachine), result));

            Assert.That(failure, Is.Not.Null);
            string text = failure!.Message;
            Assert.That(text, Does.Contain("Marker machine (MarkerMachine)"));
            Assert.That(text, Does.Contain("Slot: font"));
            Assert.That(text, Does.Contain("font.rom"));
            Assert.That(text, Does.Contain(_romsDir));
            Assert.That(text, Does.Contain(shared));
            Assert.That(text.TrimEnd(), Does.EndWith(TestRoms.ClosingSentence));
        }

        /// <summary>
        /// Asking for a version the machine does not declare fails the test and says so.
        /// </summary>
        [Test]
        public void VersionBytes_VersionNotDeclared_Fails()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.VersionBytes(typeof(MarkerMachine), "system", "nosuchversion"));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("declares no version named 'nosuchversion'"));
        }

        /// <summary>
        /// <see cref="TestRoms.CopyInto(string, Type, string)"/> copies every ROM found, required
        /// or not, into the ROM folder of the machine under the temporary data folder, and leaves
        /// the folder it read from as it was.
        /// </summary>
        [Test]
        public void CopyInto_CopiesEveryRomFound_IntoTheMachinesRomFolder()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));
            File.WriteAllBytes(Path.Combine(_romsDir, "font.rom"), Seq(4));
            string target = Path.Combine(_tempRoot, "copy");

            TestRoms.CopyInto(target, typeof(MarkerMachine), _dataRoot);

            string targetRoms = Path.Combine(target, RetroCorePaths.MachinesSubfolder, MarkerFolder, RetroCorePaths.RomsSubfolder);
            Assert.That(File.ReadAllBytes(Path.Combine(targetRoms, "sys.rom")), Is.EqualTo(Seq(16)));
            Assert.That(File.ReadAllBytes(Path.Combine(targetRoms, "font.rom")), Is.EqualTo(Seq(4)));
            Assert.That(Directory.GetFiles(_romsDir).Length, Is.EqualTo(2), "the folder read from keeps its two files and gets no new one");

            // The lookup, run against the copy, finds the required ROM.
            using (RetroCorePaths.UseFoldersUntilDisposed(target, target))
            {
                Assert.DoesNotThrow(() => TestRoms.Require(typeof(MarkerMachine)));
            }
        }

        /// <summary>
        /// With only the required ROM installed the copy holds that one file and the test goes on.
        /// </summary>
        [Test]
        public void CopyInto_OptionalRomMissing_CopiesTheRequiredOneOnly()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));
            string target = Path.Combine(_tempRoot, "copy");

            TestRoms.CopyInto(target, typeof(MarkerMachine), _dataRoot);

            string targetRoms = Path.Combine(target, RetroCorePaths.MachinesSubfolder, MarkerFolder, RetroCorePaths.RomsSubfolder);
            Assert.That(Directory.GetFiles(targetRoms).Length, Is.EqualTo(1));
            Assert.That(File.Exists(Path.Combine(targetRoms, "sys.rom")), Is.True);
        }

        /// <summary>
        /// With the required ROM missing in the folder read from, the copy fails the test with the
        /// standard text and makes nothing in the temporary data folder.
        /// </summary>
        [Test]
        public void CopyInto_RequiredRomMissing_FailsAndCopiesNothing()
        {
            string target = Path.Combine(_tempRoot, "copy");

            AssertionException? failure = Assert.Throws<AssertionException>(() => TestRoms.CopyInto(target, typeof(MarkerMachine), _dataRoot));

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure!.Message, Does.Contain("Slot: system"));
            Assert.That(failure.Message, Does.Contain(_romsDir));
            Assert.That(failure.Message.TrimEnd(), Does.EndWith(TestRoms.ClosingSentence));
            Assert.That(Directory.Exists(target), Is.False, "nothing was made in the temporary data folder");
        }

        /// <summary>
        /// The copy refuses to write into the data folder it reads from, or into a folder inside
        /// it: for the overload tests use, that is the user's own data folder.
        /// </summary>
        [Test]
        public void CopyInto_TargetIsTheFolderReadFrom_Throws()
        {
            File.WriteAllBytes(Path.Combine(_romsDir, "sys.rom"), Seq(16));

            Assert.Throws<ArgumentException>(() => TestRoms.CopyInto(_dataRoot, typeof(MarkerMachine), _dataRoot));
            Assert.Throws<ArgumentException>(() => TestRoms.CopyInto(Path.Combine(_dataRoot, "inside"), typeof(MarkerMachine), _dataRoot));
            Assert.That(Directory.Exists(Path.Combine(_dataRoot, "inside")), Is.False);
        }

        /// <summary>
        /// The overload tests use reads the user's own data folder of the platform, so a temporary
        /// folder inside that one is refused before anything is written.
        /// </summary>
        [Test]
        public void CopyInto_TargetInsideTheUsersOwnDataFolder_Throws()
        {
            string inside = Path.Combine(RetroCorePaths.GetPlatformRoot(), "TestRomsTests-never-made");

            Assert.Throws<ArgumentException>(() => TestRoms.CopyInto(inside, typeof(MarkerMachine)));
            Assert.That(Directory.Exists(inside), Is.False);
        }

        /// <summary>
        /// Gives the bytes 0, 1, 2 and so on.
        /// </summary>
        /// <param name="count">How many bytes.</param>
        /// <returns>The bytes.</returns>
        private static byte[] Seq(int count)
        {
            byte[] bytes = new byte[count];
            for (int i = 0; i < count; i++)
            {
                bytes[i] = (byte)i;
            }
            return bytes;
        }

        /// <summary>
        /// Gives the 16 bytes of the marker machine's second ROM version: 0x80, then 1 to 15.
        /// </summary>
        /// <returns>The bytes.</returns>
        private static byte[] OtherVersion()
        {
            byte[] bytes = Seq(16);
            bytes[0] = 0x80;
            return bytes;
        }

        /// <summary>SHA-1 of the bytes 0 to 15.</summary>
        private const string PlainVersionSha1 = "56178b86a57fac22899a9964185c2cc96e7da589";

        /// <summary>SHA-1 of <see cref="OtherVersion"/>.</summary>
        private const string OtherVersionSha1 = "02778669ac012248ec5c6706fab8d5faf7225dd0";

        // A marker machine, only ever reflected over: one required and one optional ROM slot, and
        // two known versions of the required one.
        [Machine(FolderName = MarkerFolder, Id = "testroms-marker", DisplayName = "Marker machine")]
        [MediaDirectory(MachineMediaType.Firmware, "ROMs", "test ROMs folder")]
        [MachineRom("system", Required = true, Files = new[] { "sys.rom" }, Sizes = new[] { 16 },
            Description = "required 16-byte system ROM")]
        [MachineRom("font", Required = false, Files = new[] { "font.rom" }, Sizes = new[] { 4 },
            Description = "optional 4-byte ROM")]
        [MachineRomVariant("system", "plain", Label = "Plain", Sha1 = PlainVersionSha1)]
        [MachineRomVariant("system", "other", Label = "Other", Sha1 = OtherVersionSha1)]
        private sealed class MarkerMachine : MachineBaseTests.LoaderMarkerMachine { }
    }
}
