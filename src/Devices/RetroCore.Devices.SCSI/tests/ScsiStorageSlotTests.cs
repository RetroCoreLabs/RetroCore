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
using RetroCore.Buses.SCSI;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Pins the shared SCSI storage slot: which device types and drive models it offers, which
    /// preset a mount puts on the bus, and when a mount is refused.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class ScsiStorageSlotTests
    {
        private const string ControllerId = "scsi0";

        private RecordingAdapter _adapter = null!;
        private List<string> _mountCalls = null!;
        private string _imagePath = null!;

        /// <summary>
        /// Creates a fresh adapter, mount log and a small image file for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _adapter = new RecordingAdapter();
            _mountCalls = new List<string>();
            _imagePath = Path.Combine(Path.GetTempPath(), "scsi-slot-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(_imagePath, new byte[4096]);
        }

        /// <summary>
        /// Removes the image file.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (File.Exists(_imagePath))
            {
                File.Delete(_imagePath);
            }
        }

        /// <summary>
        /// A slot built with only a disk default offers only the hard disk type, its models are
        /// exactly the hard disk presets, and the default is the one asked for.
        /// </summary>
        [Test]
        public void DiskOnlySlot_OffersHardDiskPresetsWithDefault()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);

            Assert.That(slot.DeviceTypes.Length, Is.EqualTo(1));
            StorageDeviceType disk = slot.DeviceTypes[0];
            Assert.That(disk.Id, Is.EqualTo(ScsiStorageSlot.DiskType));
            Assert.That(disk.DefaultModelId, Is.EqualTo("Sun3Disk"));
            Assert.That(disk.HasModels, Is.True);

            StorageDriveModel[] models = disk.Models!;
            for (int i = 0; i < models.Length; i++)
            {
                SCSIDeviceConfig? preset = SCSIDevicePresets.GetPreset(models[i].Id);
                Assert.That(preset, Is.Not.Null, models[i].Id);
                Assert.That(preset!.DeviceType, Is.EqualTo(SCSIDeviceType.HardDisk), models[i].Id);
            }

            Assert.That(disk.TryGetModel("Micropolis1375", out _), Is.True);
            Assert.That(disk.TryGetModel("GenericCDROM", out _), Is.False);
        }

        /// <summary>
        /// A slot with tape and CD-ROM defaults offers all three types, each with its own presets.
        /// </summary>
        [Test]
        public void FullSlot_OffersDiskTapeAndCdrom()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", "EmulexMT02", "GenericCDROM");

            Assert.That(slot.DeviceTypes.Length, Is.EqualTo(3));
            Assert.That(slot.DeviceTypes[1].Id, Is.EqualTo(ScsiStorageSlot.TapeType));
            Assert.That(slot.DeviceTypes[1].DefaultModelId, Is.EqualTo("EmulexMT02"));
            Assert.That(slot.DeviceTypes[1].TryGetModel("Sun3Disk", out _), Is.False);
            Assert.That(slot.DeviceTypes[2].Id, Is.EqualTo(ScsiStorageSlot.CdromType));
            Assert.That(slot.DeviceTypes[2].DefaultModelId, Is.EqualTo("GenericCDROM"));
        }

        /// <summary>
        /// A default that is not a preset of its device type is a construction error, not a slot that
        /// fails later on the first mount.
        /// </summary>
        [Test]
        public void DefaultModelOfWrongType_Throws()
        {
            Assert.Throws<ArgumentException>(() => NewSlot("GenericCDROM", null, null));
            Assert.Throws<ArgumentException>(() => NewSlot("NoSuchDrive", null, null));
        }

        /// <summary>
        /// A mount that names no model puts the type's default preset on the target.
        /// </summary>
        [Test]
        public void MountWithoutModel_CreatesDefaultPreset()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);

            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.True);

            Assert.That(_adapter.Created.Count, Is.EqualTo(1));
            Assert.That(_adapter.Created[0].Id, Is.EqualTo(0));
            Assert.That(_adapter.Created[0].Config.Product, Is.EqualTo(SCSIDevicePresets.Sun3Disk.Product));
            Assert.That(slot.TargetDeviceType(0), Is.EqualTo(ScsiStorageSlot.DiskType));
            Assert.That(slot.TargetDriveModel(0), Is.EqualTo("Sun3Disk"));
            Assert.That(slot.IsMounted(0), Is.True);
            Assert.That(_mountCalls, Is.EqualTo(new[] { ControllerId + ":0:" + _imagePath }));
        }

        /// <summary>
        /// After an eject, a mount of another model replaces the device on the target: the old one
        /// is removed and the new preset is created.
        /// </summary>
        [Test]
        public void MountOtherModelAfterEject_ReplacesDevice()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);
            Assert.That(slot.MountFile(1, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.True);
            Assert.That(slot.Unmount(1), Is.True);

            Assert.That(slot.MountFile(1, _imagePath, false, ScsiStorageSlot.DiskType, "Micropolis1375"), Is.True);

            Assert.That(_adapter.Created.Count, Is.EqualTo(2));
            Assert.That(_adapter.Created[1].Config.Product, Is.EqualTo(SCSIDevicePresets.Micropolis1375.Product));
            Assert.That(_adapter.Removed, Does.Contain(1));
            Assert.That(slot.TargetDriveModel(1), Is.EqualTo("Micropolis1375"));
        }

        /// <summary>
        /// Ejecting a hard disk takes the drive off the bus, since its medium cannot come out; the
        /// target then holds no device and describes as empty.
        /// </summary>
        [Test]
        public void EjectDisk_RemovesTheDrive()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);
            Assert.That(slot.MountFile(2, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.True);

            Assert.That(slot.Unmount(2), Is.True);

            Assert.That(_adapter.Removed, Does.Contain(2));
            Assert.That(slot.TargetDeviceType(2), Is.Null);
            Assert.That(slot.Describe(2), Is.Null);
        }

        /// <summary>
        /// Ejecting a tape keeps the drive on the bus, as a real drive with no medium still answers
        /// selection; remounting the same model then creates nothing new.
        /// </summary>
        [Test]
        public void EjectTape_KeepsTheDrive()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", "EmulexMT02", null);
            Assert.That(slot.MountFile(3, _imagePath, false, ScsiStorageSlot.TapeType, null), Is.True);
            int removedBefore = _adapter.Removed.Count;

            Assert.That(slot.Unmount(3), Is.True);
            Assert.That(_adapter.Removed.Count, Is.EqualTo(removedBefore));
            Assert.That(slot.TargetDeviceType(3), Is.EqualTo(ScsiStorageSlot.TapeType));

            Assert.That(slot.MountFile(3, _imagePath, false, ScsiStorageSlot.TapeType, "EmulexMT02"), Is.True);
            Assert.That(_adapter.Created.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// A target with media refuses a second mount, also of the same model, and the device on the
        /// bus is not touched.
        /// </summary>
        [Test]
        public void MountOnMountedTarget_IsRefused()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);
            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.True);

            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.False);
            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, "Micropolis1375"), Is.False);

            Assert.That(_adapter.Created.Count, Is.EqualTo(1));
            Assert.That(slot.TargetDriveModel(0), Is.EqualTo("Sun3Disk"));
        }

        /// <summary>
        /// A model that belongs to another device type, an unknown type, the host adapter's own ID and
        /// an ID past the bus are all refused before any device is created.
        /// </summary>
        [Test]
        public void BadMounts_AreRefusedWithoutCreatingDevices()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null, hostId: 7);

            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, "GenericCDROM"), Is.False);
            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.TapeType, null), Is.False);
            Assert.That(slot.MountFile(7, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.False);
            Assert.That(slot.MountFile(8, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.False);

            Assert.That(_adapter.Created.Count, Is.EqualTo(0));
            Assert.That(_mountCalls.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// The per-machine change runs on a copy of the preset before the device is created, and never
        /// changes the shared preset table.
        /// </summary>
        [Test]
        public void Adjust_ChangesTheCreatedConfigOnly()
        {
            ScsiStorageSlot slot = NewSlot("Micropolis1375", null, null, adjust: MakeCapacityFollowImage);

            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, null), Is.True);

            Assert.That(_adapter.Created[0].Config.CapacityFromImage, Is.True);
            Assert.That(SCSIDevicePresets.Micropolis1375.CapacityFromImage, Is.False);
        }

        /// <summary>
        /// The description names the device type and model of a target, and a target with no device
        /// has no description.
        /// </summary>
        [Test]
        public void Describe_NamesTypeAndModel()
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);
            Assert.That(slot.Describe(0), Is.Null);

            Assert.That(slot.MountFile(0, _imagePath, false, ScsiStorageSlot.DiskType, "SeagateST225N"), Is.True);

            IReadOnlyList<KeyValuePair<string, string>>? details = slot.Describe(0);
            Assert.That(details, Is.Not.Null);
            Assert.That(details![0].Value, Is.EqualTo(ScsiStorageSlot.DiskType));
            Assert.That(details[1].Value, Is.EqualTo("SeagateST225N"));
        }

        /// <summary>
        /// The suggested type follows the extension, then a tape header, and falls back to a disk;
        /// a type the slot does not offer is never suggested.
        /// </summary>
        [Test]
        public void SuggestDeviceType_ByExtensionThenHeader()
        {
            ScsiStorageSlot full = NewSlot("Sun3Disk", "EmulexMT02", "GenericCDROM");
            ScsiStorageSlot diskOnly = NewSlot("Sun3Disk", null, null);

            Assert.That(full.SuggestDeviceType("x.iso"), Is.EqualTo(ScsiStorageSlot.CdromType));
            Assert.That(full.SuggestDeviceType("x.tap"), Is.EqualTo(ScsiStorageSlot.TapeType));
            Assert.That(full.SuggestDeviceType("index.tape"), Is.EqualTo(ScsiStorageSlot.TapeType));
            Assert.That(full.SuggestDeviceType(_imagePath), Is.EqualTo(ScsiStorageSlot.DiskType));
            Assert.That(diskOnly.SuggestDeviceType("x.iso"), Is.EqualTo(ScsiStorageSlot.DiskType));

            string tapeWithOddName = Path.ChangeExtension(_imagePath, ".bin");
            try
            {
                File.WriteAllBytes(tapeWithOddName, new byte[] { (byte)'C', (byte)'P', (byte)'T', (byte)'P', (byte)':', 0 });
                Assert.That(full.SuggestDeviceType(tapeWithOddName), Is.EqualTo(ScsiStorageSlot.TapeType));
            }
            finally
            {
                File.Delete(tapeWithOddName);
            }
        }

        /// <summary>
        /// Every machine's slot takes the raw disk images of the common endings; .hdf is what Amiga
        /// users call theirs.
        /// </summary>
        /// <param name="extension">
        /// The file ending.
        /// </param>
        [TestCase(".img")]
        [TestCase(".hda")]
        [TestCase(".hdf")]
        public void HardDisk_TakesRawImages(string extension)
        {
            ScsiStorageSlot slot = NewSlot("Sun3Disk", null, null);

            Assert.That(slot.DeviceTypes[0].FileExtensions, Does.Contain(extension));
            Assert.That(slot.AllExtensions, Does.Contain(extension));
            Assert.That(slot.SuggestDeviceType("x" + extension), Is.EqualTo(ScsiStorageSlot.DiskType));
        }

        private static void MakeCapacityFollowImage(string deviceType, SCSIDeviceConfig config)
        {
            config.CapacityFromImage = true;
        }

        private ScsiStorageSlot NewSlot(string disk, string? tape, string? cdrom, int hostId = -1, ScsiStorageSlot.ConfigAdjust? adjust = null)
        {
            return new ScsiStorageSlot(
                _adapter,
                ControllerId,
                8,
                hostId,
                "test",
                RecordFileMount,
                RecordDataMount,
                RecordUnmount,
                disk,
                tape,
                cdrom,
                adjust);
        }

        private bool RecordFileMount(string controllerId, int unit, string path, bool readOnly)
        {
            _mountCalls.Add(controllerId + ":" + unit + ":" + path);
            return true;
        }

        private bool RecordDataMount(string controllerId, int unit, string name, byte[] data, bool readOnly)
        {
            _mountCalls.Add(controllerId + ":" + unit + ":" + name);
            return true;
        }

        private bool RecordUnmount(string controllerId, int unit)
        {
            return true;
        }

        /// <summary>
        /// A host adapter that only records what it is asked to create and remove.
        /// </summary>
        private sealed class RecordingAdapter : ISCSIHostAdapter
        {
            /// <summary>
            /// Each create, in order: the target ID and the config it got.
            /// </summary>
            public readonly List<(int Id, SCSIDeviceConfig Config)> Created = new List<(int Id, SCSIDeviceConfig Config)>();

            /// <summary>
            /// Each removed target ID, in order.
            /// </summary>
            public readonly List<int> Removed = new List<int>();

            /// <summary>
            /// Gets the number of target IDs on the bus.
            /// </summary>
            public int MaxSCSIDevices => 8;

            /// <summary>
            /// Returns no device; the slot then describes only type and model.
            /// </summary>
            /// <param name="scsiId">
            /// The target ID.
            /// </param>
            /// <returns>
            /// Always <c>null</c>.
            /// </returns>
            public SCSIFullDevice? GetSCSIDevice(int scsiId)
            {
                return null;
            }

            /// <summary>
            /// Records a create.
            /// </summary>
            /// <param name="scsiId">
            /// The target ID.
            /// </param>
            /// <param name="config">
            /// The device config.
            /// </param>
            public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config)
            {
                Created.Add((scsiId, config));
            }

            /// <summary>
            /// Records a remove.
            /// </summary>
            /// <param name="scsiId">
            /// The target ID.
            /// </param>
            public void RemoveSCSIDevice(int scsiId)
            {
                Removed.Add(scsiId);
            }
        }
    }
}
