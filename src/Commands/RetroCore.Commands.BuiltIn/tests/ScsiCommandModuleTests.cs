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
using RetroCore.Buses.SCSI;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Devices.SCSI;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Tests the <c>machine.scsi.*</c> commands on a machine with one SCSI slot: a hard disk on address 0
    /// and a CD-ROM on address 6.
    /// </summary>
    [TestFixture]
    public sealed class ScsiCommandModuleTests
    {
        /// <summary>
        /// The list has every ready-made drive; with a kind it has only the drives of that kind.
        /// </summary>
        [Test]
        public void Models_ListsTheReadyMadeDrives()
        {
            Harness h = new Harness(null);
            h.Run("machine.scsi.models");
            ITableModel all = h.Ctx.Sink.Tables[0];
            Assert.That(all.RowCount, Is.EqualTo(SCSIDevicePresets.GetPresetNames().Length));

            int row = RowOf(all, "Micropolis1375");
            SCSIDeviceConfig micropolis = SCSIDevicePresets.Micropolis1375;
            Assert.That(all.Cell(row, 1), Is.EqualTo("disk"));
            Assert.That(all.Cell(row, 2), Is.EqualTo(micropolis.Vendor.TrimEnd()));
            Assert.That(all.Cell(row, 4), Is.EqualTo(micropolis.Cylinders.ToString()));

            h.Run("machine.scsi.models tape");
            ITableModel tapes = h.Ctx.Sink.Tables[1];
            Assert.That(tapes.RowCount, Is.GreaterThan(0).And.LessThan(all.RowCount));
            for (int i = 0; i < tapes.RowCount; i++) Assert.That(tapes.Cell(i, 1), Is.EqualTo("tape"));

            h.Run("machine.scsi.models drum");
            Assert.That(h.Ctx.Sink.Errors, Is.EqualTo(new[] { "There is no SCSI drive kind 'drum'. Use disk, tape, cdrom or optical." }));
        }

        /// <summary>
        /// Without a unit the drives of the bus are listed; an empty address is not.
        /// </summary>
        [Test]
        public void Setup_Alone_ListsTheDrivesOnTheBus()
        {
            Harness h = new Harness(new FakeScsiMachine());
            h.Run("machine.scsi.setup");

            ITableModel table = h.Ctx.Sink.Tables[0];
            Assert.That(table.RowCount, Is.EqualTo(2));
            Assert.That(table.Cell(0, 0) + " " + table.Cell(0, 1) + " " + table.Cell(0, 2), Is.EqualTo("scsi 0 disk"));
            Assert.That(table.Cell(1, 0) + " " + table.Cell(1, 1) + " " + table.Cell(1, 2), Is.EqualTo("scsi 6 cdrom"));
            Assert.That(table.Cell(1, 5), Is.Empty, "a CD-ROM has no cylinders");
        }

        /// <summary>
        /// Settings are changed in the drive, in any case of the name, and a value may have spaces in it.
        /// </summary>
        [Test]
        public void Setup_WithSettings_ChangesTheDrive()
        {
            FakeScsiMachine machine = new FakeScsiMachine();
            Harness h = new Harness(machine);
            h.Run("machine.scsi.setup scsi 0 vendor=ACME Product=BIG DISK 9 Cylinders=1000");

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            SCSIDeviceConfig config = ((ISCSIConfigurable)machine.Adapter.GetSCSIDevice(0)!).Config;
            Assert.That(config.Vendor, Is.EqualTo("ACME"));
            Assert.That(config.Product, Is.EqualTo("BIG DISK 9"));
            Assert.That(config.Cylinders, Is.EqualTo(1000));
            ITableModel shown = h.Ctx.Sink.Tables[0];
            Assert.That(shown.Cell(RowOf(shown, "Product"), 1), Is.EqualTo("BIG DISK 9"));
        }

        /// <summary>
        /// One wrong setting changes none of them, and the answer says what is wrong.
        /// </summary>
        /// <param name="settings">
        /// The settings typed.
        /// </param>
        /// <param name="answer">
        /// A part of the answer.
        /// </param>
        [TestCase("Vendor=ACME Cylinders=many", "'many' is not a value for Cylinders")]
        [TestCase("Vendor=ACME Colour=red", "There is no setting 'Colour'")]
        [TestCase("Vendor=ACME DeviceType=Tape", "The kind of drive is chosen with machine.mount --type")]
        [TestCase("ACME", "'ACME' is not KEY=VALUE")]
        public void Setup_WithAWrongSetting_ChangesNothing(string settings, string answer)
        {
            FakeScsiMachine machine = new FakeScsiMachine();
            string before = ((ISCSIConfigurable)machine.Adapter.GetSCSIDevice(0)!).Config.ToSummaryString();
            Harness h = new Harness(machine);
            h.Run("machine.scsi.setup scsi 0 " + settings);

            Assert.That(h.Ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain(answer).And.Contain("Nothing was changed."));
            Assert.That(((ISCSIConfigurable)machine.Adapter.GetSCSIDevice(0)!).Config.ToSummaryString(), Is.EqualTo(before));
        }

        /// <summary>
        /// An empty address, one outside the bus, another slot and a machine without SCSI are each said in words.
        /// </summary>
        [Test]
        public void Setup_WithNoSuchDrive_SaysSo()
        {
            Harness h = new Harness(new FakeScsiMachine());
            h.Run("machine.scsi.setup scsi 3");
            h.Run("machine.scsi.setup scsi 7");
            h.Run("machine.scsi.setup floppy 0");
            Assert.That(h.Ctx.Sink.Errors, Is.EqualTo(new[]
            {
                "Nothing is on address 3 of slot 'scsi'. Put a drive there with machine.mount.",
                "'7' is not a SCSI address of slot 'scsi' (0 to 6).",
                "Slot 'floppy' is not a SCSI slot whose drives can be set up (machine.slots lists the slots).",
            }));

            Harness plain = new Harness(new object());
            plain.Run("machine.scsi.setup");
            Assert.That(plain.Ctx.Sink.Errors, Is.EqualTo(new[] { "This machine has no SCSI slot whose drives can be set up." }));

            Harness none = new Harness(null);
            none.Run("machine.scsi.setup");
            Assert.That(none.Ctx.Sink.Errors, Is.EqualTo(new[] { "No machine attached." }));
        }

        private static int RowOf(ITableModel table, string first)
        {
            for (int i = 0; i < table.RowCount; i++)
            {
                if (table.Cell(i, 0) == first) return i;
            }
            Assert.Fail("no row '" + first + "'");
            return -1;
        }

        // The dispatcher with the module, on a machine or (null) on none.
        private sealed class Harness
        {
            private readonly CommandDispatcher _dispatcher;

            public Harness(object? machine)
            {
                FakeSession session = new FakeSession { MachineToAttach = machine };
                if (machine != null) session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
                CommandRegistry registry = new CommandRegistry();
                registry.AddModule(new ScsiCommandModule(session));
                _dispatcher = new CommandDispatcher(registry);
                registry.BindContext(Ctx);
            }

            public RecordingContext Ctx { get; } = new RecordingContext();

            public void Run(string line) => _dispatcher.InvokeText(line, Ctx);
        }

        // A bus of seven addresses with real drives on it.
        private sealed class FakeAdapter : ISCSIHostAdapter
        {
            private readonly SCSIFullDevice?[] _devices = new SCSIFullDevice?[7];

            public FakeAdapter()
            {
                SCSIBus bus = new SCSIBus();
                _devices[0] = new SCSIConfigurableHDD(bus, 0, 0, SCSIDevicePresets.Sun3Disk);
                _devices[6] = new SCSICDROM(bus, 6, 0, SCSIDevicePresets.GenericCDROM);
            }

            public int MaxSCSIDevices => _devices.Length;

            public SCSIFullDevice? GetSCSIDevice(int scsiId) => _devices[scsiId];

            public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config) => throw new NotSupportedException();

            public void RemoveSCSIDevice(int scsiId) => throw new NotSupportedException();
        }

        // A machine with a SCSI slot and a floppy slot.
        private sealed class FakeScsiMachine : IStorageMountable
        {
            public FakeAdapter Adapter { get; } = new FakeAdapter();

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
            {
                return new[]
                {
                    new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 1, "Floppy", new[] { ".img" }),
                    new StorageSlotDescriptor("scsi", MachineMediaType.HardDisks, 7, "SCSI", new[] { ".img" }, controller: Adapter),
                };
            }

            public object? GetController(string slotId) => slotId == "scsi" ? Adapter : null;

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => false;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;
        }
    }
}
