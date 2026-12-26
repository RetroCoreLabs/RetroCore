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
using RetroCore.Machines.Base.Storage;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// Pins how the storage registry creates a new, empty disk image: at exactly one of the sizes the
    /// drive offers, raw or as a fixed VHD, never over an existing file, and never in the wrong folder.
    /// </summary>
    [TestFixture]
    public sealed class StorageSlotRegistryNewImageTests
    {
        private static readonly StorageImageSize Type1 = new StorageImageSize("1", "Type 1, 10 MB", 306, 4, 17);
        private static readonly StorageImageSize Type17 = new StorageImageSize("17", "Type 17, 40 MB", 977, 5, 17);

        private string _root = string.Empty;

        /// <summary>
        /// Creates a temporary machine folder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "RetroCoreNewImage", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        /// <summary>
        /// Removes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, true);
        }

        /// <summary>
        /// The registry hands out the sizes the machine lists for a unit.
        /// </summary>
        [Test]
        public void GetImageSizes_ReturnsTheMachinesList()
        {
            StorageSlotRegistry registry = NewRegistry();

            IReadOnlyList<StorageImageSize> sizes = registry.GetImageSizes("hdd", 0);

            Assert.That(sizes.Count, Is.EqualTo(2));
            Assert.That(sizes[1].Id, Is.EqualTo("17"));
            Assert.That(registry.GetImageSizes("floppy", 0), Is.Empty, "a slot that lists nothing offers nothing");
        }

        /// <summary>
        /// A raw image is exactly cylinders times heads times sectors times 512 bytes.
        /// </summary>
        [Test]
        public void Raw_IsExactlyTheDriveSize()
        {
            string path = Path.Combine(_root, "Media", "HardDisks", "c.img");
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.CreateImage("hdd", 0, "17", path, false, out string? problem), Is.True, problem);

            Assert.That(new FileInfo(path).Length, Is.EqualTo(977L * 5 * 17 * 512));
        }

        /// <summary>
        /// A fixed VHD is the same bytes plus the 512-byte trailer, and reads back with the geometry.
        /// </summary>
        [Test]
        public void Vhd_IsTheDriveSizePlusTheTrailer()
        {
            string path = Path.Combine(_root, "Media", "HardDisks", "c.vhd");
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.CreateImage("hdd", 0, "1", path, true, out string? problem), Is.True, problem);

            Assert.That(new FileInfo(path).Length, Is.EqualTo(306L * 4 * 17 * 512 + 512));
            using FileStream fs = File.OpenRead(path);
            Assert.That(FixedVhd.Probe(fs, out FixedVhdFooter footer, out _), Is.EqualTo(VhdProbeResult.Fixed));
            Assert.That((footer.Cylinders, footer.Heads, footer.SectorsPerTrack), Is.EqualTo((306, 4, 17)));
        }

        /// <summary>
        /// An existing file is never overwritten, and keeps its size.
        /// </summary>
        [Test]
        public void ExistingFile_IsNeverOverwritten()
        {
            string path = Path.Combine(_root, "Media", "HardDisks", "c.img");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[1234]);
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.CreateImage("hdd", 0, "17", path, false, out string? problem), Is.False);

            Assert.That(problem, Does.Contain("never overwritten"));
            Assert.That(new FileInfo(path).Length, Is.EqualTo(1234));
        }

        /// <summary>
        /// A new hard disk is not created in the floppy folder.
        /// </summary>
        [Test]
        public void HardDiskInTheFloppyFolder_IsNotCreated()
        {
            string path = Path.Combine(_root, "Media", "Disks", "c.img");
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.CreateImage("hdd", 0, "17", path, false, out string? problem), Is.False);

            Assert.That(problem, Does.Contain("holds floppy disks"));
            Assert.That(File.Exists(path), Is.False);
        }

        /// <summary>
        /// A size the drive does not list is refused.
        /// </summary>
        [Test]
        public void UnknownSize_IsRefused()
        {
            string path = Path.Combine(_root, "Media", "HardDisks", "c.img");
            StorageSlotRegistry registry = NewRegistry();

            Assert.That(registry.CreateImage("hdd", 0, "99", path, false, out string? problem), Is.False);

            Assert.That(problem, Does.Contain("99"));
            Assert.That(File.Exists(path), Is.False);
        }

        private static StorageSlotRegistry NewRegistry()
        {
            StorageSlotRegistry registry = new StorageSlotRegistry();
            registry.RegisterSlot(
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 2, "the floppy drive", new[] { ".img" }),
                mountHandler: RefuseStream);
            registry.RegisterSlot(
                new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2, "the hard-disk drive", new[] { ".img", ".vhd" }),
                mountHandler: RefuseStream);
            registry.SetImageSizes("hdd", unit => new[] { Type1, Type17 });
            return registry;
        }

        private static bool RefuseStream(int unit, Stream image, string name, bool readOnly)
        {
            return false;
        }
    }
}
