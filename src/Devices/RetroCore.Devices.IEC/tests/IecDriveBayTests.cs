//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Direct unit tests for <see cref="IecDriveBay"/>, the reusable IEC drive-bay shared by the
    /// C64 / C128 / Commodore LCD machines. Fully deterministic (no ROMs): they exercise the drive
    /// creation, mount / unmount, storage-slot surface, device-slot attach/detach, printer handling,
    /// the machine-special hooks and the persisted-map round-trip.
    /// </summary>
    [TestFixture]
    public class IecDriveBayTests
    {
        private const int FirstDevice = 8;
        private const int DriveCount = 4;
        private const string SlotId = "drive";
        private static readonly string[] Extensions = { ".d64", ".d71", ".d81" };

        // Build a bay on a fresh bus. onChanged / onPrintersChanged increment the supplied counters
        // (via the out delegates) so a test can assert they fired.
        private static IecDriveBay NewBay(out IECBus bus, IReadOnlyList<IecDeviceKindInfo>? kinds = null,
            IecDriveBay.SpecialHooks? hooks = null)
        {
            bus = new IECBus();
            IReadOnlyList<IecDeviceKindInfo> available = kinds ?? IecDeviceFactory.Catalogue;
            return new IecDriveBay(bus, FirstDevice, DriveCount, SlotId, "Drives",
                Extensions, () => available, () => { }, () => { }, hooks);
        }

        // The C64/CLCD-style kind list (everything except the burst-only lle1571).
        private static IReadOnlyList<IecDeviceKindInfo> WithoutLle()
        {
            IReadOnlyList<IecDeviceKindInfo> all = IecDeviceFactory.Catalogue;
            List<IecDeviceKindInfo> list = new List<IecDeviceKindInfo>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].KindId != IecDeviceFactory.KindLle1571)
                {
                    list.Add(all[i]);
                }
            }
            return list;
        }

        private static string MakeFolderWithFile(string fileName, byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "baytest_" + Path.GetRandomFileName());
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, fileName), data);
            return dir;
        }

        // ── Default state ──

        [Test]
        public void Default_SeedsFourDrivesAtDevices8To11()
        {
            IecDriveBay bay = NewBay(out IECBus _);

            Assert.Multiple(() =>
            {
                Assert.That(bay.DriveCount, Is.EqualTo(4));
                for (int unit = 0; unit < 4; unit++)
                {
                    Assert.That(bay.DeviceNumberForUnit(unit), Is.EqualTo(8 + unit), $"unit {unit}");
                    Assert.That(bay.GetDrive(unit), Is.Not.Null, $"drive {unit} exists");
                    Assert.That(bay.IsValidUnit(unit), Is.True);
                }
                // The default map lists four HLE 1541s at 8..11.
                IReadOnlyList<IecDeviceSlotInfo> devices = bay.IecDevices;
                Assert.That(devices, Has.Count.EqualTo(4));
                Assert.That(devices[0].DeviceNumber, Is.EqualTo(8));
                Assert.That(devices[0].KindId, Is.EqualTo(IecDeviceFactory.Kind1541));
            });
        }

        [Test]
        public void OutOfRangeUnit_IsRejected()
        {
            IecDriveBay bay = NewBay(out IECBus _);

            Assert.Multiple(() =>
            {
                Assert.That(bay.IsValidUnit(-1), Is.False);
                Assert.That(bay.IsValidUnit(4), Is.False);
                Assert.That(bay.DeviceNumberForUnit(4), Is.EqualTo(-1));
                Assert.That(bay.GetDrive(4), Is.Null);
            });
        }

        // ── Mount / unmount ──

        [Test]
        public void MountFolder_ThenUnmount_RoundTrips()
        {
            IecDriveBay bay = NewBay(out IECBus _);
            string folder = MakeFolderWithFile("DEMO.PRG", new byte[] { 0x01, 0x08, 0xAA });
            try
            {
                Assert.That(bay.MountDrive(0, folder), Is.True, "mount succeeds");
                Assert.That(bay.IsMounted(SlotId, 0), Is.True);

                MountedMediaInfo? info = bay.GetMountInfo(SlotId, 0);
                Assert.That(info, Is.Not.Null);
                Assert.That(info!.Value.Name, Is.Not.Empty);

                Assert.That(bay.Unmount(SlotId, 0), Is.True, "unmount succeeds");
                Assert.That(bay.IsMounted(SlotId, 0), Is.False);
                Assert.That(bay.GetMountInfo(SlotId, 0), Is.Null);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void MountStream_ParsesImageIntoDrive()
        {
            IecDriveBay bay = NewBay(out IECBus _);
            // A fully-formed 35-track .d64 so CbmDiskImage parses it cleanly.
            byte[] img = SyntheticD64.Build(out byte _, out byte _);
            using MemoryStream ms = new MemoryStream(img);

            bool ok = bay.MountStream(SlotId, 1, ms, "GAME.D64");

            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.True);
                Assert.That(bay.IsMounted(SlotId, 1), Is.True);
                Assert.That(bay.GetMountInfo(SlotId, 1)!.Value.Name, Is.EqualTo("GAME.D64"));
            });
        }

        [Test]
        public void Mount_WrongSlotOrUnit_Rejected()
        {
            IecDriveBay bay = NewBay(out IECBus _);
            string folder = MakeFolderWithFile("X.PRG", new byte[] { 0x01, 0x08 });
            try
            {
                Assert.Multiple(() =>
                {
                    Assert.That(bay.MountFile("wrong", 0, folder), Is.False, "wrong slot id");
                    Assert.That(bay.MountDrive(9, folder), Is.False, "out-of-range unit");
                    Assert.That(bay.Unmount("wrong", 0), Is.False);
                    Assert.That(bay.Unmount(SlotId, 0), Is.False, "nothing mounted → false");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // ── Storage slots ──

        [Test]
        public void GetStorageSlots_DescribesFourDeviceBays()
        {
            IecDriveBay bay = NewBay(out IECBus _);
            IReadOnlyList<StorageSlotDescriptor> slots = bay.GetStorageSlots();

            Assert.Multiple(() =>
            {
                Assert.That(slots, Has.Count.EqualTo(1));
                Assert.That(slots[0].SlotId, Is.EqualTo(SlotId));
                Assert.That(slots[0].MaxUnits, Is.EqualTo(4));
                Assert.That(slots[0].UnitLabels, Is.Not.Null);
                Assert.That(slots[0].UnitLabels![0], Is.EqualTo("Device 8"));
                Assert.That(slots[0].UnitLabels![3], Is.EqualTo("Device 11"));
            });
        }

        // ── Attach / detach ──

        [Test]
        public void AttachDrive_SwapsModel_ThenDetachRestoresDefault()
        {
            int changed = 0;
            IECBus bus = new IECBus();
            IecDriveBay bay = new IecDriveBay(bus, FirstDevice, DriveCount, SlotId, "Drives",
                Extensions, () => IecDeviceFactory.Catalogue, () => changed++, () => { });

            Assert.That(bay.AttachIecDevice(9, IecDeviceFactory.Kind1581), Is.True);
            Assert.That(changed, Is.EqualTo(1), "onChanged fired on attach");
            Assert.That(KindAt(bay, 9), Is.EqualTo(IecDeviceFactory.Kind1581));

            Assert.That(bay.DetachIecDevice(9), Is.True);
            Assert.That(changed, Is.EqualTo(2), "onChanged fired on detach");
            // Detach drops the explicit map entry (the address reverts to the implicit default) and
            // puts a fresh HLE 1541 back on the bus at that unit.
            Assert.That(KindAt(bay, 9), Is.Null, "device 9 no longer explicitly mapped after detach");
            Assert.That(bay.GetDrive(1), Is.Not.Null, "a default drive is back on unit 1 (device 9)");
        }

        [Test]
        public void AttachPrinter_AppearsInPrinters_AndFiresPrintersChanged()
        {
            int printersChanged = 0;
            IECBus bus = new IECBus();
            IecDriveBay bay = new IecDriveBay(bus, FirstDevice, DriveCount, SlotId, "Drives",
                Extensions, () => IecDeviceFactory.Catalogue, () => { }, () => printersChanged++);

            Assert.That(bay.AttachIecDevice(4, IecDeviceFactory.KindPrinterMps803), Is.True);

            Assert.Multiple(() =>
            {
                Assert.That(printersChanged, Is.GreaterThanOrEqualTo(1), "PrintersChanged fired");
                IReadOnlyList<IPrinterDevice> printers = bay.Printers;
                Assert.That(printers, Has.Count.EqualTo(1));
            });

            Assert.That(bay.DetachIecDevice(4), Is.True);
            Assert.That(bay.Printers, Is.Empty, "printer removed on detach");
        }

        [Test]
        public void AvailableKinds_HonoursTheSuppliedCatalogue()
        {
            IecDriveBay full = NewBay(out IECBus _);
            IecDriveBay hleOnly = NewBay(out IECBus _, WithoutLle());

            Assert.Multiple(() =>
            {
                Assert.That(ContainsKind(full.AvailableIecKinds, IecDeviceFactory.KindLle1571), Is.True,
                    "full catalogue offers the genuine 1571");
                Assert.That(ContainsKind(hleOnly.AvailableIecKinds, IecDeviceFactory.KindLle1571), Is.False,
                    "HLE-only machine excludes the burst 1571");
                Assert.That(ContainsKind(hleOnly.AvailableIecKinds, IecDeviceFactory.Kind1541), Is.True);
            });
        }

        [Test]
        public void AttachUnknownKind_OrBadAddress_Rejected()
        {
            IecDriveBay bay = NewBay(out IECBus _);

            Assert.Multiple(() =>
            {
                Assert.That(bay.AttachIecDevice(9, "nonesuch"), Is.False, "unknown kind");
                Assert.That(bay.AttachIecDevice(99, IecDeviceFactory.Kind1581), Is.False, "address out of range");
                Assert.That(bay.DetachIecDevice(5), Is.False, "detach of an unmapped address yields false");
            });
        }

        // ── Special hooks (the C128 LLE compose-in path, exercised with fakes) ──

        [Test]
        public void SpecialHooks_RouteMountAndAttachAndDetach()
        {
            List<string> log = new List<string>();
            bool unit1Special = false;
            IecDriveBay.SpecialHooks hooks = new IecDriveBay.SpecialHooks
            {
                // Unit 1 is "special" once the flag flips (mirrors C128 _lleAtUnit[unit] != null).
                IsSpecialUnit = unit => unit == 1 && unit1Special,
                OnAttachSpecial = (dev, device, info, unit) =>
                {
                    log.Add($"attach:{dev}:{info.KindId}:{unit}");
                    if (unit == 1)
                    {
                        unit1Special = true;
                        return true;   // "wired" a special device
                    }
                    return false;      // plain HLE — let the bay handle it
                },
                OnDetachUnit = (dev, unit) => { log.Add($"detach:{dev}:{unit}"); if (unit == 1) unit1Special = false; },
                MountSpecialUnit = (unit, path) => { log.Add($"mountpath:{unit}"); return true; },
                MountSpecialStream = (unit, bytes, name) => { log.Add($"mountstream:{unit}:{name}"); return true; },
                UnmountSpecialUnit = unit => { log.Add($"unmount:{unit}"); return true; },
            };
            IECBus bus = new IECBus();
            IecDriveBay bay = new IecDriveBay(bus, FirstDevice, DriveCount, SlotId, "Drives",
                Extensions, () => IecDeviceFactory.Catalogue, () => { }, () => { }, hooks);

            // (1) OnAttachSpecial fires for every drive attach; a plain 1581 at 8 falls through to HLE.
            Assert.That(bay.AttachIecDevice(8, IecDeviceFactory.Kind1581), Is.True);
            Assert.That(log, Does.Contain("attach:8:1581:0"));
            Assert.That(unit1Special, Is.False);

            // (2) Attaching at device 9 (unit 1) makes the hook claim it as special.
            Assert.That(bay.AttachIecDevice(9, IecDeviceFactory.Kind1581), Is.True);
            Assert.That(unit1Special, Is.True, "hook claimed unit 1 as special");

            // (3) Mount now routes through MountSpecialUnit + the bay records the metadata.
            string folder = MakeFolderWithFile("Y.PRG", new byte[] { 0x01, 0x08 });
            try
            {
                Assert.That(bay.MountDrive(1, folder), Is.True);
                Assert.That(log, Does.Contain("mountpath:1"));
                Assert.That(bay.IsMounted(SlotId, 1), Is.True, "bay recorded the special mount");

                // (4) A stream mount of a special unit routes through MountSpecialStream.
                using MemoryStream ms = new MemoryStream(new byte[174848]);
                Assert.That(bay.MountStream(SlotId, 1, ms, "Z.D64"), Is.True);
                Assert.That(log, Does.Contain("mountstream:1:Z.D64"));

                // (5) Unmount routes through UnmountSpecialUnit.
                Assert.That(bay.Unmount(SlotId, 1), Is.True);
                Assert.That(log, Does.Contain("unmount:1"));
                Assert.That(bay.IsMounted(SlotId, 1), Is.False);
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            // (6) Detaching unit 1 unwinds the special state through OnDetachUnit.
            Assert.That(bay.DetachIecDevice(9), Is.True);
            Assert.That(log, Does.Contain("detach:9:1"));
            Assert.That(unit1Special, Is.False);
        }

        // ── Persistence round-trip ──

        [Test]
        public void WriteState_ThenReadState_RestoresNonDefaultMap()
        {
            IecDriveBay source = NewBay(out IECBus _);
            Assert.That(source.AttachIecDevice(9, IecDeviceFactory.Kind1581), Is.True);
            Assert.That(source.AttachIecDevice(4, IecDeviceFactory.KindPrinterMps803), Is.True);

            DictionaryMachineState state = new DictionaryMachineState();
            source.WriteState(state);

            // A fresh bay (default four 1541s) restores the saved map: 9 → 1581, 4 → printer.
            IecDriveBay restored = NewBay(out IECBus _);
            restored.ReadState(new DictionaryMachineState(state.Values));

            Assert.Multiple(() =>
            {
                Assert.That(KindAt(restored, 9), Is.EqualTo(IecDeviceFactory.Kind1581), "1581 restored at 9");
                Assert.That(KindAt(restored, 4), Is.EqualTo(IecDeviceFactory.KindPrinterMps803), "printer restored at 4");
                Assert.That(KindAt(restored, 8), Is.EqualTo(IecDeviceFactory.Kind1541), "default 8 unchanged");
            });
        }

        // ── helpers ──

        private static string? KindAt(IecDriveBay bay, int device)
        {
            IReadOnlyList<IecDeviceSlotInfo> devices = bay.IecDevices;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].DeviceNumber == device)
                {
                    return devices[i].KindId;
                }
            }
            return null;
        }

        private static bool ContainsKind(IReadOnlyList<IecDeviceKindInfo> kinds, string kindId)
        {
            for (int i = 0; i < kinds.Count; i++)
            {
                if (kinds[i].KindId == kindId)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
