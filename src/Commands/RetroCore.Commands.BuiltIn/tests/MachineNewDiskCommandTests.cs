//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// <c>machine.newdisk</c>: lists the sizes a drive offers, and creates a new, empty image at
    /// exactly one of them, never over an existing file.
    /// </summary>
    [TestFixture]
    public sealed class MachineNewDiskCommandTests
    {
        private string _folder = string.Empty;

        /// <summary>
        /// Creates a temporary hard-disk folder.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreNewDiskCmd", Guid.NewGuid().ToString("N"), "Media", "HardDisks");
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Removes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(_folder)!)!, true);
        }

        /// <summary>
        /// Without --size the command lists the drive's sizes with their geometry.
        /// </summary>
        [Test]
        public void WithoutSize_ListsTheSizes()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();

            d.InvokeText("machine.newdisk hdd", ctx);

            string text = string.Join('\n', ctx.Sink.Lines);
            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(text, Does.Contain("Type 17"));
            Assert.That(text, Does.Contain("977 cylinders, 5 heads, 17 sectors per track, 42519040 bytes"));
            Assert.That(text, Does.Contain("CMD HD-20  (20000256 bytes)"), "a size that is only a number of sectors");
        }

        /// <summary>
        /// With --size the file is created at exactly that size.
        /// </summary>
        [Test]
        public void WithSize_CreatesTheExactSize()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(_folder, "c.img");

            d.InvokeText("machine.newdisk hdd \"" + path + "\" --size 17", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(new FileInfo(path).Length, Is.EqualTo(977L * 5 * 17 * 512));
        }

        /// <summary>
        /// --vhd true adds the 512-byte trailer.
        /// </summary>
        [Test]
        public void Vhd_AddsTheTrailer()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(_folder, "c.vhd");

            d.InvokeText("machine.newdisk hdd \"" + path + "\" --size 1 --vhd true", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(new FileInfo(path).Length, Is.EqualTo(306L * 4 * 17 * 512 + 512));
        }

        /// <summary>
        /// An existing file is left alone and the command says why.
        /// </summary>
        [Test]
        public void ExistingFile_IsLeftAlone()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(_folder, "keep.img");
            File.WriteAllBytes(path, new byte[100]);

            d.InvokeText("machine.newdisk hdd \"" + path + "\" --size 17", ctx);

            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("never overwritten"));
            Assert.That(new FileInfo(path).Length, Is.EqualTo(100));
        }

        private static (CommandDispatcher, RecordingContext) Setup()
        {
            FakeSession session = new FakeSession { MachineToAttach = new DiskMachine() };
            session.Attach(new MachineCatalogueEntry
            {
                Id = "disks",
                DisplayName = "disks",
                AssemblyPath = "fake.dll",
                MachineTypeFullName = "Fake.Disks",
                FilesPresent = true,
            });
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, new FakeCatalogue()));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return (dispatcher, ctx);
        }

        /// <summary>A machine with one hard-disk slot that offers two drive types.</summary>
        private sealed class DiskMachine : IStorageMountable
        {
            private readonly StorageSlotRegistry _storage = new StorageSlotRegistry();

            public DiskMachine()
            {
                _storage.RegisterSlot(
                    new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2, "the hard-disk drive", new[] { ".img", ".vhd" }),
                    mountHandler: (unit, image, name, readOnly) => false);
                _storage.SetImageSizes("hdd", unit => new[]
                {
                    new StorageImageSize("1", "Type 1, 10 MB", 306, 4, 17),
                    new StorageImageSize("17", "Type 17, 40 MB", 977, 5, 17),
                    new StorageImageSize("HD-20", "CMD HD-20", 39063, ".dhd"),
                });
            }

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _storage.GetSlots();

            public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit) => _storage.GetImageSizes(slotId, unit);

            public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, out string? problem)
                => _storage.CreateImage(slotId, unit, sizeId, path, vhd, out problem);

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => false;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;
        }
    }
}
