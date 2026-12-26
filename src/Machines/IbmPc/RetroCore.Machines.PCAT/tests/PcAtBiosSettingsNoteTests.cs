//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The note a PC/AT gives after a mount when its saved BIOS settings name another hard disk
    /// type or floppy size than the disk in the drive (decided by Ronny 2026-11-18): it says so
    /// plainly, says how to fix it in the BIOS setup, and changes nothing in the settings.
    /// </summary>
    [TestFixture]
    public class PcAtBiosSettingsNoteTests
    {
        private const ushort CmosIndex = 0x70;
        private const ushort CmosData = 0x71;

        // hd10.img's size: drive type 1, 306 x 4 x 17 sectors.
        private const int Type1Bytes = 306 * 4 * 17 * 512;

        // A 360 KB diskette image.
        private const int Bytes360 = 368640;

        private string _dir = "";

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "pcat-cmosnote-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        /// <summary>
        /// The case that was seen: saved settings C: type 32, A: 1.44 MB; hd10-sized disk and a
        /// 360 KB diskette. Both notes name what the settings say, what the disk is, and how to
        /// open the AMI setup; the settings stay as they were.
        /// </summary>
        [Test]
        public void SavedType32And144_WithType1DiskAnd360Diskette_BothDrivesSaySoAndHowToFix()
        {
            SaveCmos(cmos12: 0xF0, cmos19: 32, cmos10: 0x40);
            PcAt486Cs4031Machine machine = BoardWithSavedCmos();

            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountFloppy(0, new byte[Bytes360], "pcdos330.img"), Is.True);

            string? hardDisk = machine.MountNote("hdd", 0);
            TestContext.Progress.WriteLine(hardDisk);
            Assert.That(hardDisk, Is.Not.Null);
            Assert.That(hardDisk, Does.Contain("hard disk C: is type 32 (1024 cylinders, 15 heads, 17 sectors"));
            Assert.That(hardDisk, Does.Contain("'hd10.img' is type 1 (306 cylinders, 4 heads, 17 sectors, 10.2 MB)"));
            Assert.That(hardDisk, Does.Contain("press Del while the machine starts"));
            Assert.That(hardDisk, Does.Contain("set Hard Disk C: to type 1"));

            string? floppy = machine.MountNote("floppy", 0);
            TestContext.Progress.WriteLine(floppy);
            Assert.That(floppy, Is.Not.Null);
            Assert.That(floppy, Does.Contain("floppy drive A: is a 1.44 MB drive, but 'pcdos330.img' is a 360 KB diskette"));
            Assert.That(floppy, Does.Contain("set Floppy Drive A: to 360 KB"));

            Assert.That(machine.Rtc.ReadRegisterDirect(0x12), Is.EqualTo(0xF0), "the settings are not changed");
            Assert.That(machine.Rtc.ReadRegisterDirect(0x19), Is.EqualTo(32), "the settings are not changed");
            Assert.That(machine.Rtc.ReadRegisterDirect(0x10), Is.EqualTo(0x40), "the settings are not changed");
        }

        /// <summary>
        /// Saved settings that match the disks give no note. Type 23 of the AMI table has the
        /// same 306 x 4 x 17 as type 1, so it is the same drive to the BIOS.
        /// </summary>
        /// <param name="savedType">
        /// The hard disk type in the saved settings.
        /// </param>
        [TestCase(1)]
        [TestCase(23)]
        public void SavedSettingsThatMatch_GiveNoNote(int savedType)
        {
            SaveCmos(cmos12: savedType >= 16 ? (byte)0xF0 : (byte)(savedType << 4), cmos19: savedType >= 16 ? (byte)savedType : (byte)0, cmos10: 0x10);
            PcAt486Cs4031Machine machine = BoardWithSavedCmos();

            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountFloppy(0, new byte[Bytes360], "pcdos330.img"), Is.True);

            Assert.That(machine.MountNote("hdd", 0), Is.Null);
            Assert.That(machine.MountNote("floppy", 0), Is.Null);
        }

        /// <summary>
        /// Saved settings with no hard disk and no floppy drive: the note says the BIOS has none.
        /// </summary>
        [Test]
        public void SavedSettingsWithNoDrives_SayTheBiosHasNone()
        {
            SaveCmos(cmos12: 0x00, cmos19: 0, cmos10: 0x00);
            PcAt486Cs4031Machine machine = BoardWithSavedCmos();

            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountFloppy(0, new byte[Bytes360], "pcdos330.img"), Is.True);

            Assert.That(machine.MountNote("hdd", 0), Does.Contain("there is no hard disk C:"));
            Assert.That(machine.MountNote("floppy", 0), Does.Contain("there is no floppy drive A:"));
        }

        /// <summary>
        /// A change made in the BIOS setup is seen at once: the note is worked out each time it
        /// is asked for, from the CMOS as it is now.
        /// </summary>
        [Test]
        public void FixingTheSettings_RemovesTheNote()
        {
            SaveCmos(cmos12: 0xF0, cmos19: 32, cmos10: 0x40);
            PcAt486Cs4031Machine machine = BoardWithSavedCmos();
            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountNote("hdd", 0), Is.Not.Null);

            // What the BIOS setup writes for type 1.
            WriteCmos(machine, 0x12, 0x10);
            WriteCmos(machine, 0x19, 0x00);

            Assert.That(machine.MountNote("hdd", 0), Is.Null);
        }

        /// <summary>
        /// A machine whose settings are still its own (no saved file) writes the disk's type at
        /// the mount, so there is never a note.
        /// </summary>
        [Test]
        public void NoSavedSettings_NoNote()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            Assert.That(machine.MountHardDisk(0, new byte[Type1Bytes], "hd10.img"), Is.True);
            Assert.That(machine.MountFloppy(0, new byte[Bytes360], "pcdos330.img"), Is.True);

            Assert.That(machine.MountNote("hdd", 0), Is.Null);
            Assert.That(machine.MountNote("floppy", 0), Is.Null);
        }

        // Saves a CMOS file in the test folder with the given drive bytes, the way the BIOS setup
        // would leave them (through the CMOS ports, so the file is written at stop).
        private void SaveCmos(byte cmos12, byte cmos19, byte cmos10)
        {
            PcAt486Cs4031Machine first = AmiCs4031Setup.NewBoard();
            first.NvramDirectoryOverride = _dir;
            WriteCmos(first, 0x12, cmos12);
            WriteCmos(first, 0x19, cmos19);
            WriteCmos(first, 0x10, cmos10);
            first.Stop();
            Assert.That(File.Exists(Path.Combine(_dir, "cmos-pcat486-cs4031.bin")), Is.True, "the saved CMOS file");
        }

        // A CS4031 board with the AMI BIOS whose CMOS came back from the test folder's file.
        private PcAt486Cs4031Machine BoardWithSavedCmos()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            machine.NvramDirectoryOverride = _dir;
            Assert.That(machine.LoadNonVolatileMemory(), Is.GreaterThan(0), "the saved CMOS comes back");
            return machine;
        }

        private static void WriteCmos(PcAtMachineBase machine, byte index, byte value)
        {
            machine.Bus.WriteIO(CmosIndex, index);
            machine.Bus.WriteIO(CmosData, value);
        }
    }
}
