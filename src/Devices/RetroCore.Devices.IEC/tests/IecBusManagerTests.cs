//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Direct unit tests for <see cref="IecBusManager"/> — the address→kind map + attach/detach
    /// driver that every Commodore machine (through <see cref="IecDriveBay"/>) uses. The machine's
    /// hardware apply/detach is faked with recording delegates so the map/persistence logic is tested
    /// in isolation from any real bus wiring.
    /// </summary>
    [TestFixture]
    public class IecBusManagerTests
    {
        // A recording harness: the apply/detach delegates count calls and can be told to reject.
        private sealed class Harness
        {
            public readonly List<string> Applied = new List<string>();
            public readonly List<int> Detached = new List<int>();
            public int ChangedCount;
            public bool RejectAttach;
            public bool RejectDetach;

            public IecBusManager Create()
            {
                return new IecBusManager(
                    (dev, kind, device, info) => { Applied.Add(dev + ":" + kind); return !RejectAttach; },
                    (dev, kind) => { Detached.Add(dev); return !RejectDetach; },
                    () => ChangedCount++);
            }
        }

        [Test]
        public void SeedDefault_RecordsMap_WithoutApplying()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);
            mgr.SeedDefault(9, IecDeviceFactory.Kind1541);

            Assert.Multiple(() =>
            {
                Assert.That(h.Applied, Is.Empty, "seeding does not call apply");
                Assert.That(h.ChangedCount, Is.Zero, "seeding does not fire onChanged");
                Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541));
                Assert.That(mgr.Devices, Has.Count.EqualTo(2));
            });
        }

        [Test]
        public void Attach_ValidKind_UpdatesMap_AndFiresChanged()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Attach(9, IecDeviceFactory.Kind1581, IecDeviceOptions.None), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(mgr.KindAt(9), Is.EqualTo(IecDeviceFactory.Kind1581));
                Assert.That(h.Applied, Does.Contain("9:1581"));
                Assert.That(h.ChangedCount, Is.EqualTo(1));
            });
        }

        [Test]
        public void Attach_UnknownKind_Rejected_WithoutApplying()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            Assert.That(mgr.Attach(9, "nonesuch", IecDeviceOptions.None), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(h.Applied, Is.Empty);
                Assert.That(mgr.KindAt(9), Is.Null);
            });
        }

        [Test]
        public void Attach_DriveAtPrinterAddress_Rejected()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            // A drive kind is only valid at 8..11; address 4 is a printer address.
            Assert.That(mgr.Attach(4, IecDeviceFactory.Kind1541, IecDeviceOptions.None), Is.False);
            Assert.That(h.Applied, Is.Empty, "the address check happens before apply");
        }

        [Test]
        public void Attach_MachineRejects_LeavesMapUnchanged()
        {
            Harness h = new Harness { RejectAttach = true };
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Attach(8, IecDeviceFactory.Kind1581, IecDeviceOptions.None), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(h.Applied, Does.Contain("8:1581"), "apply was invoked");
                Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541), "map unchanged on rejection");
                Assert.That(h.ChangedCount, Is.Zero, "no onChanged on rejection");
            });
        }

        [Test]
        public void Detach_MappedAddress_RemovesEntry_AndFiresChanged()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Detach(8), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(h.Detached, Does.Contain(8));
                Assert.That(mgr.KindAt(8), Is.Null, "removed from the map");
                Assert.That(h.ChangedCount, Is.EqualTo(1));
            });
        }

        [Test]
        public void Detach_UnmappedAddress_ReturnsFalse()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();

            Assert.That(mgr.Detach(10), Is.False);
            Assert.That(h.Detached, Is.Empty);
        }

        [Test]
        public void Detach_MachineRefuses_KeepsEntry()
        {
            Harness h = new Harness { RejectDetach = true };
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);

            Assert.That(mgr.Detach(8), Is.False);
            Assert.That(mgr.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541), "entry kept when the machine refuses");
        }

        [Test]
        public void Devices_AreOrderedAscendingByAddress()
        {
            Harness h = new Harness();
            IecBusManager mgr = h.Create();
            mgr.SeedDefault(11, IecDeviceFactory.Kind1541);
            mgr.SeedDefault(8, IecDeviceFactory.Kind1541);
            mgr.SeedDefault(9, IecDeviceFactory.Kind1541);

            IReadOnlyList<KeyValuePair<int, string>> devices = mgr.Devices;
            Assert.Multiple(() =>
            {
                Assert.That(devices[0].Key, Is.EqualTo(8));
                Assert.That(devices[1].Key, Is.EqualTo(9));
                Assert.That(devices[2].Key, Is.EqualTo(11));
            });
        }

        [Test]
        public void WriteState_ThenReadState_RestoresNonDefault_AndIgnoresNonDeviceKeys()
        {
            Harness src = new Harness();
            IecBusManager source = src.Create();
            source.SeedDefault(8, IecDeviceFactory.Kind1541);
            source.Attach(9, IecDeviceFactory.Kind1581, IecDeviceOptions.None);

            DictionaryMachineState state = new DictionaryMachineState();
            source.WriteState(state);
            // A foreign key that shares the "iec." prefix but is NOT a device number must be ignored.
            state.Write("iec.transport", "bitlevel");

            // A fresh manager seeded with the same default (8 → 1541) restores the saved map.
            Harness dst = new Harness();
            IecBusManager restored = dst.Create();
            restored.SeedDefault(8, IecDeviceFactory.Kind1541);
            restored.ReadState(new DictionaryMachineState(state.Values), null);

            Assert.Multiple(() =>
            {
                Assert.That(restored.KindAt(9), Is.EqualTo(IecDeviceFactory.Kind1581), "1581 re-attached at 9");
                Assert.That(dst.Applied, Does.Contain("9:1581"));
                // 8 matched the seeded default → no re-attach; the transport key parsed to no device → skipped.
                Assert.That(dst.Applied, Does.Not.Contain("8:1541"), "seeded default not re-applied");
                Assert.That(restored.KindAt(8), Is.EqualTo(IecDeviceFactory.Kind1541));
            });
        }
    }
}
