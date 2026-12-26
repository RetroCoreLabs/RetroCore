//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Pins how the storage registry handles drive models on a slot whose device types have them:
    /// the default when none is named, refusal of a model the type does not list, and what the
    /// mount info and the unit description report afterwards.
    /// </summary>
    [TestFixture]
    public sealed class StorageSlotRegistryDriveModelTests
    {
        private string _folder = string.Empty;
        private string _image = string.Empty;
        private List<string> _typedMounts = null!;

        /// <summary>
        /// Creates a folder with one image file and an empty log of typed mounts.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreRegistryModels", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _image = Path.Combine(_folder, "disk.img");
            File.WriteAllBytes(_image, new byte[1024]);
            _typedMounts = new List<string>();
        }

        /// <summary>
        /// Removes the folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, true);
        }

        /// <summary>
        /// A mount that names no model reaches the machine with the type's default model, and the
        /// mount info records that model.
        /// </summary>
        [Test]
        public void MountWithoutModel_PassesTheDefault()
        {
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.MountFile("scsi0", 0, _image, false, "disk", null), Is.True);

            Assert.That(_typedMounts, Is.EqualTo(new[] { "0:disk:modelA" }));
            MountedMediaInfo? info = registry.GetMountInfo("scsi0", 0);
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Value.DeviceType, Is.EqualTo("disk"));
            Assert.That(info.Value.DriveModel, Is.EqualTo("modelA"));
        }

        /// <summary>
        /// A named model is matched ignoring case and reaches the machine with the spelling the type
        /// lists.
        /// </summary>
        [Test]
        public void MountWithModel_PassesTheListedSpelling()
        {
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.MountFile("scsi0", 1, _image, false, "disk", "MODELB"), Is.True);

            Assert.That(_typedMounts, Is.EqualTo(new[] { "1:disk:modelB" }));
            Assert.That(registry.GetMountInfo("scsi0", 1)!.Value.DriveModel, Is.EqualTo("modelB"));
        }

        /// <summary>
        /// A model the type does not list, and any model for a type without models, are refused
        /// before the machine is called.
        /// </summary>
        [Test]
        public void UnknownModel_IsRefused()
        {
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.MountFile("scsi0", 0, _image, false, "disk", "modelZ"), Is.False);
            Assert.That(registry.MountFile("scsi0", 0, _image, false, "tape", "modelA"), Is.False);

            Assert.That(_typedMounts.Count, Is.EqualTo(0));
            Assert.That(registry.IsMounted("scsi0", 0), Is.False);
        }

        /// <summary>
        /// A type without models mounts with no model.
        /// </summary>
        [Test]
        public void TypeWithoutModels_MountsWithNoModel()
        {
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.MountFile("scsi0", 2, _image, false, "tape", null), Is.True);

            Assert.That(_typedMounts, Is.EqualTo(new[] { "2:tape:" }));
            Assert.That(registry.GetMountInfo("scsi0", 2)!.Value.DriveModel, Is.Null);
        }

        /// <summary>
        /// The unit description comes from the slot's handler; a slot without one has none.
        /// </summary>
        [Test]
        public void DescribeUnit_UsesTheSlotHandler()
        {
            StorageSlotRegistry registry = NewRegistry();

            IReadOnlyList<KeyValuePair<string, string>>? details = registry.DescribeUnit("scsi0", 3);

            Assert.That(details, Is.Not.Null);
            Assert.That(details![0].Key, Is.EqualTo("Target"));
            Assert.That(details[0].Value, Is.EqualTo("3"));
            Assert.That(registry.DescribeUnit("nosuchslot", 0), Is.Null);
        }

        private StorageSlotRegistry NewRegistry()
        {
            StorageDriveModel[] models =
            {
                new StorageDriveModel("modelA", "Model A", "the default drive"),
                new StorageDriveModel("modelB", "Model B", "another drive"),
            };
            StorageDeviceType[] types =
            {
                new StorageDeviceType("disk", "Hard disk", MachineMediaType.HardDisks, new[] { ".img" }, models, "modelA"),
                new StorageDeviceType("tape", "Tape", MachineMediaType.Tapes, new[] { ".tap" }),
            };
            StorageSlotDescriptor descriptor = new StorageSlotDescriptor(
                "scsi0", MachineMediaType.HardDisks, 7, "test SCSI bus", new[] { ".img", ".tap" }, deviceTypes: types);

            StorageSlotRegistry registry = new StorageSlotRegistry();
            registry.RegisterSlot(
                descriptor,
                mountHandler: RefuseStream,
                mountTypedFileHandler: RecordTypedMount,
                describeUnitHandler: DescribeTarget);
            return registry;
        }

        private static bool RefuseStream(int unit, Stream image, string name, bool readOnly)
        {
            return false;
        }

        private bool RecordTypedMount(int unit, string path, bool readOnly, string deviceType, string? driveModel)
        {
            _typedMounts.Add(unit + ":" + deviceType + ":" + driveModel);
            return true;
        }

        private static IReadOnlyList<KeyValuePair<string, string>>? DescribeTarget(int unit)
        {
            return new[] { new KeyValuePair<string, string>("Target", unit.ToString()) };
        }
    }
}
