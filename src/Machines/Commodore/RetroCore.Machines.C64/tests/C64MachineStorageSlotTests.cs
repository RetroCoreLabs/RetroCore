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
using RetroCore.Abstractions.Storage;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The C64 disk drives must answer the same through a <see cref="MachineBase"/> reference as
    /// through <see cref="IStorageMountable"/>. The Avalonia main window holds the running machine as
    /// <see cref="MachineBase"/> and decides from <c>GetStorageSlots()</c> whether to show the Disks
    /// button; while the drive bay answered only through private interface members, that call ran the
    /// base class's own empty slot list, the button never showed, and the five-argument
    /// <c>MountFile</c> the Storage window uses could not reach the drives either.
    /// </summary>
    [TestFixture]
    public sealed class C64MachineStorageSlotTests
    {
        private const string DriveSlot = "drive";

        [Test]
        public void BaseClassReference_SeesTheDriveSlot_SameAsTheInterface()
        {
            C64Machine machine = new C64Machine();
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

        /// <summary>
        /// The reason a drive cannot use a file comes out of the machine, where the windows and the
        /// command line ask for it: the drive of a new C64 has no ROM, and a <c>.g64</c> needs one.
        /// </summary>
        [Test]
        public void ADiskTheDriveCannotUse_IsRefusedWithTheReason()
        {
            string folder = MakeFolder();
            try
            {
                string path = Path.Combine(folder, "disk.g64");
                File.WriteAllBytes(path, new byte[16]);
                C64Machine machine = new C64Machine();
                Assert.That(machine.MountFile(DriveSlot, 0, path, false, null), Is.False);
                Assert.That(machine.MediaProblem(DriveSlot, 0, path), Does.Contain("runs its own ROM"));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void FiveArgumentMountFile_ReachesTheDrives_ThroughBaseAndInterface()
        {
            string folder = MakeFolder();
            try
            {
                C64Machine machine = new C64Machine();
                MachineBase asBase = machine;
                IStorageMountable asInterface = machine;

                // A new C64 has a drive on 8 only (C64Machine.DrivesAtStart).
                Assert.That(asBase.MountFile(DriveSlot, 1, folder, false, null), Is.False, "no drive on 9 yet");
                Assert.That(((IIecBusMachine)machine).AttachIecDevice(9, IecDeviceFactory.Kind1541), Is.True, "a drive on 9");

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
                MachineBase machine = new C64Machine();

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
