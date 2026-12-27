//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The C128 disk drives must answer the same through a <see cref="MachineBase"/> reference as
    /// through <see cref="IStorageMountable"/>. The Avalonia main window holds the running machine as
    /// <see cref="MachineBase"/> and decides from <c>GetStorageSlots()</c> whether to show the Disks
    /// button; while the drive bay answered only through private interface members, that call ran the
    /// base class's own empty slot list, the button never showed, and the five-argument
    /// <c>MountFile</c> the Storage window uses could not reach the drives either.
    /// </summary>
    [TestFixture]
    public sealed class C128MachineStorageSlotTests
    {
        private const string DriveSlot = "drive";

        [Test]
        public void BaseClassReference_SeesTheDriveSlot_SameAsTheInterface()
        {
            C128Machine machine = new C128Machine();
            MachineBase asBase = machine;
            IStorageMountable asInterface = machine;

            IReadOnlyList<StorageSlotDescriptor> fromBase = asBase.GetStorageSlots();
            IReadOnlyList<StorageSlotDescriptor> fromInterface = asInterface.GetStorageSlots();

            Assert.That(fromBase.Count, Is.EqualTo(1), "the main window's Disks button counts these");
            Assert.That(fromBase[0].SlotId, Is.EqualTo(DriveSlot));
            Assert.That(fromBase[0].MaxUnits, Is.EqualTo(4), "devices 8 to 11");
            Assert.That(fromInterface.Count, Is.EqualTo(fromBase.Count));
            Assert.That(fromInterface[0].SlotId, Is.EqualTo(fromBase[0].SlotId));
        }

        [Test]
        public void FiveArgumentMountFile_ReachesTheDrives_ThroughBaseAndInterface()
        {
            string folder = MakeFolder();
            try
            {
                C128Machine machine = new C128Machine();
                MachineBase asBase = machine;
                IStorageMountable asInterface = machine;

                // A new C128 has a drive on device 8 only: nothing mounts on unit 1 (device 9)
                // until a drive is attached there.
                Assert.That(asBase.MountFile(DriveSlot, 1, folder, false, null), Is.False, "unit 1 holds no drive yet");
                Assert.That(((RetroCore.Abstractions.Iec.IIecBusMachine)machine).AttachIecDevice(9, RetroCore.Devices.IEC.IecDeviceFactory.Kind1541), Is.True, "a drive attaches on device 9");

                // The Storage window's Mount button calls this overload with the row's device kind,
                // null when the slot has none.
                Assert.That(asInterface.MountFile(DriveSlot, 0, folder, false, null), Is.True, "unit 0 through the interface");
                Assert.That(asBase.IsMounted(DriveSlot, 0), Is.True);
                Assert.That(asBase.MountFile(DriveSlot, 1, folder, false, null), Is.True, "unit 1 through the base class");
                Assert.That(asInterface.IsMounted(DriveSlot, 1), Is.True);
                Assert.That(asBase.GetMountInfo(DriveSlot, 1), Is.Not.Null);

                Assert.That(asBase.Unmount(DriveSlot, 1), Is.True);
                Assert.That(asInterface.IsMounted(DriveSlot, 1), Is.False);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void NamedDeviceType_IsRefused_TheDriveSlotHasNone()
        {
            string folder = MakeFolder();
            try
            {
                MachineBase machine = new C128Machine();

                Assert.That(machine.GetStorageSlots()[0].HasDeviceTypes, Is.False, "the drive slot declares no device kinds");
                Assert.That(machine.MountFile(DriveSlot, 0, folder, false, "1541"), Is.False);
                Assert.That(machine.IsMounted(DriveSlot, 0), Is.False);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static string MakeFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreStorageSlotTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "TEST.PRG"), new byte[] { 0x01, 0x08, 0x00, 0x00 });
            return folder;
        }
    }
}
