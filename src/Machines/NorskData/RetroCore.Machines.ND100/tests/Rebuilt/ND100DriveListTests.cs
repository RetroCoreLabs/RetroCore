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
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.NDBus;
using RetroCore.Commands.Abstractions;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The drives of the ND-100 in the commands every machine has: <c>machine.slots</c>,
    /// <c>machine.mount</c> and <c>machine.unmount</c>, beside the ND-100's own
    /// <c>device.attach</c> and <c>device.boot</c>.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100DriveListTests
    {
        private const ushort JumpToSelf = 0xA800;   // JMP *0 (octal 124000)
        private const int BootBlockBytes = 4096;
        private const uint MarkWord = 5;            // a word of the boot block that names its disk

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;
        private string _folder = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
            _folder = Path.Combine(Path.GetTempPath(), "nd100-drives-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            _machine.ReleaseMedia();
            Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void AMachineWithoutDriveCards_HasNoSlots()
        {
            Assert.That(_machine.GetStorageSlots(), Is.Empty);
        }

        [TestCase("SMD 0", "smd0", MachineMediaType.HardDisks, 4, "BD0", "BD3")]
        [TestCase("HD 0", "winchester0", MachineMediaType.HardDisks, 2, "HD0", "HD1")]
        [TestCase("FX 0", "floppy0", MachineMediaType.Disks, 4, "FD0", "FD3")]
        [TestCase("SCSI 0", "scsi0", MachineMediaType.HardDisks, 7, "SI0", "SI6")]
        public void ACardPutIn_BringsItsDrives(string card, string id, MachineMediaType media, int drives, string first, string last)
        {
            _run.RunText("device.add " + card);

            IReadOnlyList<StorageSlotDescriptor> slots = _machine.GetStorageSlots();
            Assert.That(_run.Errors, Is.Empty);
            Assert.That(slots, Has.Count.EqualTo(1));
            Assert.That(slots[0].SlotId, Is.EqualTo(id));
            Assert.That(slots[0].MediaCategory, Is.EqualTo(media));
            Assert.That(slots[0].MaxUnits, Is.EqualTo(drives));
            Assert.That(slots[0].LabelForUnit(0), Is.EqualTo(first));
            Assert.That(slots[0].LabelForUnit(drives - 1), Is.EqualTo(last));
        }

        // device.attach and device.boot reach the first card of a kind only.
        [Test]
        public void TheDrivesOfASecondCard_HaveNoNdName()
        {
            _run.RunText("device.add SMD 0");
            _run.RunText("device.add SMD 1");

            IReadOnlyList<StorageSlotDescriptor> slots = _machine.GetStorageSlots();
            Assert.That(slots, Has.Count.EqualTo(2));
            Assert.That(slots[0].LabelForUnit(1), Is.EqualTo("BD1"));
            Assert.That(slots[1].SlotId, Is.EqualTo("smd1"));
            Assert.That(slots[1].LabelForUnit(1), Is.EqualTo("unit 1"));
        }

        [Test]
        public void MachineMount_ThenDeviceBoot_StartsTheProgramOfTheFile()
        {
            _run.RunText("device.add SMD 0");
            string file = BootImage("disk.img", 0x4444);

            _run.RunText("machine.mount smd0 \"" + file + "\"");
            _run.RunText("device.boot BD0");

            Assert.That(_run.Errors, Is.Empty);
            Registers regs = _machine.Dbg_Cpu.regs;
            for (int i = 0; i < 200 && regs.runState != Registers.STATE.RUN; i++) _machine.Run(100_000);
            Assert.That(regs.runState, Is.EqualTo(Registers.STATE.RUN));
            Assert.That(_machine.mem.ReadMemoryW(MarkWord << 1), Is.EqualTo((ushort)0x4444));
        }

        [Test]
        public void AFilePutInByDeviceAttach_IsInMachineSlots_AndMachineUnmountTakesItOut()
        {
            _run.RunText("device.add SMD 0");
            string file = BootImage("disk.img", 0x1111);
            _run.RunText("device.attach BD1 " + file);
            _run.Clear();

            _run.RunText("machine.slots");

            Assert.That(_run.Errors, Is.Empty);
            ITableModel table = _run.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(4));
            Assert.That(Row(table, 0), Does.StartWith("smd0|").And.Contains("|0|HardDisks|empty|").And.EndsWith("|BD0|"));
            Assert.That(Row(table, 1), Does.Contain("|1|HardDisks|mounted (rw)|disk.img|4,096 B|").And.EndsWith("|BD1|"));

            _run.RunText("machine.unmount smd0 --unit=1");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.StorageManager.IsMounted("smd0", 1), Is.False);
            File.Delete(file); // no longer held open
        }

        // The old "controller show <name>" and "mount show <name>".
        [Test]
        public void MachineControllers_WithAName_ShowsThatOneOnly()
        {
            _run.RunText("device.add SMD 0");
            _run.RunText("device.add FX 0");
            _run.Clear();

            _run.RunText("machine.controllers SMD0");

            Assert.That(_run.Errors, Is.Empty);
            ITableModel table = _run.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(4), "the four units of the one card");
            Assert.That(table.Cell(0, 0), Is.EqualTo("smd0"));

            _run.RunText("machine.controllers smd7");
            Assert.That(string.Join("\n", _run.Errors), Does.Contain("smd7").And.Contains("floppy0"), "a wrong name is told, with the names there are");
        }

        [Test]
        public void AReadOnlyMount_IsReadOnlyInTheDrive()
        {
            _run.RunText("device.add SMD 0");

            _run.RunText("machine.mount smd0 \"" + BootImage("disk.img", 1) + "\" --readonly=true");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.StorageManager.GetDeviceInfo("smd0", 0)!.IsReadOnly, Is.True);
            Assert.That(_machine.GetMountInfo("smd0", 0)!.Value.IsReadOnly, Is.True);
        }

        [TestCase("a.img", "", NDBusDiscControllerSCSI.ScsiUnitType.Hdd, "hdd")]
        [TestCase("a.tap", "", NDBusDiscControllerSCSI.ScsiUnitType.Tape, "tape")]
        [TestCase("a.img", " --type=tape", NDBusDiscControllerSCSI.ScsiUnitType.Tape, "tape")]
        public void AScsiUnit_GetsTheTypeOfItsFile_OrTheOneAskedFor(string name, string option, NDBusDiscControllerSCSI.ScsiUnitType type, string shown)
        {
            _run.RunText("device.add SCSI 0");

            _run.RunText("machine.mount scsi0 \"" + BootImage(name, 1) + "\" --unit=2" + option);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(((NDBusDiscControllerSCSI)_machine.GetController("scsi0")!).GetUnitType(2), Is.EqualTo(type));
            Assert.That(_machine.GetMountInfo("scsi0", 2)!.Value.DeviceType, Is.EqualTo(shown));
        }

        [Test]
        public void AScsiUnit_KeepsItsType_AndTheMountSaysSo()
        {
            _run.RunText("device.add SCSI 0");
            _run.RunText("machine.mount scsi0 \"" + BootImage("a.img", 1) + "\"");

            _run.RunText("machine.mount scsi0 \"" + BootImage("b.tap", 1) + "\"");

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.Contain("SCSI unit 0 is already a 'hdd'"));
            Assert.That(_machine.GetMountInfo("scsi0", 0)!.Value.Name, Is.EqualTo("a.img"));
        }

        // A rebuild (a new CPU or memory setting) makes every card anew; the slot must reach the new card.
        [Test]
        public void AfterARebuild_TheNewCardIsConnected_AndACardThatIsGoneHasNoSlot()
        {
            _run.RunText("device.add SMD 0");
            object before = _machine.GetController("smd0")!;
            Assert.That(before, Is.Not.Null);

            Assert.That(_machine.SetCpuConfigValue("memory", "2048"), Is.True);
            Assert.That(_machine.ApplyCpuConfig(), Is.True);
            Assert.That(_machine.GetStorageSlots(), Is.Empty);

            _run.RunText("device.add SMD 0");
            _run.RunText("machine.mount smd0 \"" + BootImage("disk.img", 1) + "\"");
            Assert.That(_run.Errors, Is.Empty);
            NDBusDiscControllerSMD card = (NDBusDiscControllerSMD)_machine.GetController("smd0")!;
            Assert.That(card, Is.Not.SameAs(before));
            Assert.That(card.IsMountedCallback, Is.Not.Null);
        }

        [Test]
        public void AControllerPutInByItsCommand_HasASlot_UntilItIsTakenOut()
        {
            _run.RunText("device.controller.add smd smd9");
            Assert.That(_machine.GetStorageSlots(), Has.Count.EqualTo(1));
            Assert.That(_machine.GetStorageSlots()[0].SlotId, Is.EqualTo("smd9"));

            _run.RunText("device.controller.remove smd9");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.GetStorageSlots(), Is.Empty);
        }

        [Test]
        public void AStreamMount_PutsItsBytesInTheDrive()
        {
            _run.RunText("device.add FX 0");
            byte[] image = new byte[BootBlockBytes];
            image[7] = 0x5A;

            using (MemoryStream stream = new MemoryStream(image))
            {
                Assert.That(_machine.Mount("floppy0", 1, stream, "from-memory.img", readOnly: false), Is.True);
            }

            Assert.That(_machine.StorageManager.ReadBlock("floppy0", 1, 0, 8)[7], Is.EqualTo(0x5A));
            Assert.That(_machine.GetMountInfo("floppy0", 1)!.Value.Name, Is.EqualTo("from-memory.img"));
        }

        private string BootImage(string name, ushort mark)
        {
            byte[] image = new byte[BootBlockBytes];
            image[0] = JumpToSelf >> 8;
            image[1] = JumpToSelf & 0xFF;
            image[MarkWord * 2] = (byte)(mark >> 8);
            image[(MarkWord * 2) + 1] = (byte)mark;
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, image);
            return path;
        }

        private static string Row(ITableModel table, int row)
        {
            string text = string.Empty;
            for (int i = 0; i < table.Columns.Count; i++) text += table.Cell(row, i) + "|";
            return text;
        }
    }
}
