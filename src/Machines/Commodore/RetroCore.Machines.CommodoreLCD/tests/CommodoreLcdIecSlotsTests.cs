//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// The Commodore LCD's IEC device-slot / printer / storage surface, now served through the shared
    /// <c>IecDriveBay</c>. Deterministic (embedded ROMs, no run needed): confirms the CLCD exposes four
    /// HLE drives at 8-11, excludes the burst-only lle1571, attaches a printer + a 1581, and round-trips
    /// a disk mount — i.e. the machine really wires the bay's surface, not just the bit-level load path.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdIecSlotsTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        private static string MakeFolderWithFile(string fileName, byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "clcd_slots_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, fileName), data);
            return dir;
        }

        [Test]
        public void IecDevices_DefaultsToFour1541sAt8To11()
        {
            IIecBusMachine iec = new CommodoreLcdMachine();
            IReadOnlyList<IecDeviceSlotInfo> devices = iec.IecDevices;

            Assert.Multiple(() =>
            {
                Assert.That(devices, Has.Count.EqualTo(4));
                Assert.That(devices[0].DeviceNumber, Is.EqualTo(8));
                Assert.That(devices[3].DeviceNumber, Is.EqualTo(11));
                Assert.That(devices[0].KindId, Is.EqualTo(IecDeviceFactory.Kind1541));
            });
        }

        [Test]
        public void AvailableIecKinds_ExcludeTheBurstOnlyLle1571()
        {
            IIecBusMachine iec = new CommodoreLcdMachine();
            IReadOnlyList<IecDeviceKindInfo> kinds = iec.AvailableIecKinds;

            bool hasLle = false;
            bool has1541 = false;
            for (int i = 0; i < kinds.Count; i++)
            {
                if (kinds[i].KindId == IecDeviceFactory.KindLle1571) hasLle = true;
                if (kinds[i].KindId == IecDeviceFactory.Kind1541) has1541 = true;
            }

            Assert.Multiple(() =>
            {
                Assert.That(hasLle, Is.False, "the CLCD is not a burst machine — no genuine 1571");
                Assert.That(has1541, Is.True);
            });
        }

        [Test]
        public void AttachPrinter_ExposesItThroughIPrinterMachine_ThenDetach()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            IIecBusMachine iec = machine;
            IPrinterMachine printers = machine;

            Assert.That(iec.AttachIecDevice(4, IecDeviceFactory.KindPrinterMps803), Is.True);
            Assert.That(printers.Printers, Has.Count.EqualTo(1), "printer visible after attach");

            Assert.That(iec.DetachIecDevice(4), Is.True);
            Assert.That(printers.Printers, Is.Empty, "printer gone after detach");
        }

        [Test]
        public void AttachDifferentDriveModel_UpdatesTheSlot()
        {
            IIecBusMachine iec = new CommodoreLcdMachine();

            Assert.That(iec.AttachIecDevice(9, IecDeviceFactory.Kind1581), Is.True);

            IReadOnlyList<IecDeviceSlotInfo> devices = iec.IecDevices;
            string? at9 = null;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].DeviceNumber == 9) at9 = devices[i].KindId;
            }
            Assert.That(at9, Is.EqualTo(IecDeviceFactory.Kind1581));
        }

        [Test]
        public void Transport_IsBitLevelOnly_AndFastIsANoOp()
        {
            IIecTransportMachine transport = new CommodoreLcdMachine();

            Assert.Multiple(() =>
            {
                Assert.That(transport.SupportsFastKernalTrap, Is.False, "the CLCD has no KERNAL LOAD trap");
                Assert.That(transport.IecTransportMode, Is.EqualTo(IecTransportMode.BitLevel));
            });

            // Requesting the fast trap has no effect — the CLCD stays on the bit-level bus.
            transport.IecTransportMode = IecTransportMode.FastKernalTrap;
            Assert.That(transport.IecTransportMode, Is.EqualTo(IecTransportMode.BitLevel), "still bit-level");
        }

        [Test]
        public void StorageSlot_MountAndUnmount_RoundTrips()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            IStorageMountable storage = machine;

            Assert.Multiple(() =>
            {
                IReadOnlyList<StorageSlotDescriptor> slots = storage.GetStorageSlots();
                Assert.That(slots, Has.Count.EqualTo(1));
                Assert.That(slots[0].MaxUnits, Is.EqualTo(4), "drives 8-11");
            });

            string folder = MakeFolderWithFile("HELLO.PRG", new byte[] { 0x01, 0x10, 0xAA });
            try
            {
                Assert.That(storage.MountFile("drive", 0, folder, false), Is.True);
                Assert.That(storage.IsMounted("drive", 0), Is.True);
                Assert.That(storage.Unmount("drive", 0), Is.True);
                Assert.That(storage.IsMounted("drive", 0), Is.False);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
