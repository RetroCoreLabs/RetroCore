//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// MachineBase controller-registry tests. The legacy
    /// <c>Emulated.HW.MachineBase.AddController(id, chip)</c> surface is
    /// mirrored in NuGet so dynamic-controller machines (the ND-100 port
    /// scans its bus and emits smd0/floppy0/winchester0/scsi0/hawk0/...
    /// — variable count) can land their wiring 1:1. Auto-mirroring from
    /// storage-slot Controller back-refs keeps the two surfaces in sync.
    /// </summary>
    [TestFixture]
    public class MachineBaseControllerRegistryTests
    {
        private sealed class FakeController { public string Tag = "fake"; }

        private static MachineBaseTests.ToyMachine NewMachine()
        {
            MachineBaseTests.NullBus bus = new MachineBaseTests.NullBus();
            MachineBaseTests.CountingCpu cpu = new MachineBaseTests.CountingCpu(bus);
            return new MachineBaseTests.ToyMachine(bus, cpu);
        }

        [Test]
        public void AddController_RegistersChipUnderId()
        {
            var m = NewMachine();
            FakeController ctrl = new FakeController();

            Assert.That(m.AddController("smd0", ctrl), Is.True);
            Assert.That(m.HasController("smd0"), Is.True);
            Assert.That(ReferenceEquals(m.GetController("smd0"), ctrl), Is.True);
        }

        [Test]
        public void AddController_DuplicateId_ReturnsFalse_AndLeavesExistingEntry()
        {
            var m = NewMachine();
            FakeController a = new FakeController();
            FakeController b = new FakeController();
            Assume.That(m.AddController("scsi0", a), Is.True);

            bool second = m.AddController("scsi0", b);
            Assert.That(second, Is.False);
            Assert.That(ReferenceEquals(m.GetController("scsi0"), a), Is.True,
                "duplicate-id AddController must not overwrite — matches legacy MachineBase.AddController behaviour");
        }

        [Test]
        public void AddController_RejectsNullOrEmptyArgs()
        {
            var m = NewMachine();
            Assert.Throws<ArgumentNullException>(() => m.AddController(null!, new FakeController()));
            Assert.Throws<ArgumentNullException>(() => m.AddController("", new FakeController()));
            Assert.Throws<ArgumentNullException>(() => m.AddController("ctrl0", null!));
        }

        [Test]
        public void GetController_UnknownId_ReturnsNull()
        {
            var m = NewMachine();
            Assert.That(m.GetController("does-not-exist"), Is.Null);
            Assert.That(m.HasController("does-not-exist"), Is.False);
        }

        [Test]
        public void RemoveController_RemovesExplicitEntry()
        {
            var m = NewMachine();
            FakeController ctrl = new FakeController();
            m.AddController("floppy0", ctrl);

            Assert.That(m.RemoveController("floppy0"), Is.True);
            Assert.That(m.HasController("floppy0"), Is.False);
            Assert.That(m.GetController("floppy0"), Is.Null);
            Assert.That(m.RemoveController("floppy0"), Is.False, "idempotent");
        }

        [Test]
        public void GetControllerIds_UnionsStorageSlot_AndExplicitRegistry()
        {
            var m = NewMachine();

            FakeController scsiChip = new FakeController();
            m.Storage.RegisterSlot(
                new StorageSlotDescriptor("scsi0", MachineMediaType.HardDisks, 7, "fake SCSI", new[] { ".img" }, controller: scsiChip),
                mountHandler: (_, _, _, _) => true);

            FakeController netChip = new FakeController();
            m.AddController("ethernet0", netChip);

            var ids = m.GetControllerIds();
            Assert.That(ids, Does.Contain("scsi0"), "storage-slot Controller back-ref must surface in GetControllerIds");
            Assert.That(ids, Does.Contain("ethernet0"), "explicit AddController entry must surface in GetControllerIds");
            Assert.That(ids.Count, Is.EqualTo(2));

            Assert.That(ReferenceEquals(m.GetController("scsi0"), scsiChip), Is.True);
            Assert.That(ReferenceEquals(m.GetController("ethernet0"), netChip), Is.True);
        }

        [Test]
        public void RemoveController_DoesNotTouchStorageSlot_ControllerBackRef()
        {
            var m = NewMachine();
            FakeController scsiChip = new FakeController();
            m.Storage.RegisterSlot(
                new StorageSlotDescriptor("scsi0", MachineMediaType.HardDisks, 7, "fake", new[] { ".img" }, controller: scsiChip),
                mountHandler: (_, _, _, _) => true);

            Assert.That(m.RemoveController("scsi0"), Is.False,
                "RemoveController must not collapse storage-slot Controller back-refs");
            Assert.That(m.GetController("scsi0"), Is.Not.Null,
                "the slot's chip back-ref must still be reachable after RemoveController");
        }

        [Test]
        public void DynamicControllerCount_VariableScanPattern_LegacyParity()
        {
            // Mirror Emulated.Machines/ND/ND100/ND100Machine.RegisterDiskControllers
            // (lines 184-251): scan and emit smd0/smd1/floppy0/winchester0/...
            var m = NewMachine();
            string[] dynamicallyDiscoveredIds = { "smd0", "smd1", "floppy0", "winchester0", "scsi0", "hawk0", "papertape0", "term0", "hdlc0", "ethernet0" };
            object[] chips = new object[dynamicallyDiscoveredIds.Length];
            for (int i = 0; i < dynamicallyDiscoveredIds.Length; i++)
            {
                chips[i] = new FakeController();
                Assert.That(m.AddController(dynamicallyDiscoveredIds[i], chips[i]), Is.True);
            }

            var ids = m.GetControllerIds();
            Assert.That(ids.Count, Is.EqualTo(dynamicallyDiscoveredIds.Length));
            for (int i = 0; i < dynamicallyDiscoveredIds.Length; i++)
                Assert.That(ReferenceEquals(m.GetController(dynamicallyDiscoveredIds[i]), chips[i]), Is.True);
        }
    }
}
