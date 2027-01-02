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

        /// <summary>
        /// Without a kind the command lists the kinds of the slot, the formatted ones first, each with
        /// its id, its name and its size.
        /// </summary>
        [Test]
        public void WithoutKind_ListsTheKinds_FormattedFirst()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();

            d.InvokeText("machine.newdisk floppy", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(ctx.Sink.Lines, Is.EqualTo(new[]
            {
                "Kinds of new disk for floppy:0 (pick one with --kind <id>):",
                "  720k  720 KB disk, formatted  (737280 bytes)",
                "  720k-raw  720 KB disk, unformatted  (737280 bytes)",
            }));
        }

        /// <summary>
        /// A formatted kind is made by the layout maker the command hands in: the file has the
        /// declared size and holds a boot sector, not zeros.
        /// </summary>
        [Test]
        public void Kind_CreatesAFormattedDisk()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(FloppyFolder, "new.img");

            d.InvokeText("machine.newdisk floppy \"" + path + "\" --kind 720k", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.EqualTo(737280));
            Assert.That((bytes[510], bytes[511]), Is.EqualTo(((byte)0x55, (byte)0xAA)), "the mark at the end of a PC boot sector");
            Assert.That(ctx.Sink.Lines[ctx.Sink.Lines.Count - 1], Is.EqualTo("machine.newdisk: created " + path + " (737280 bytes). Mount it with machine.mount."));
        }

        /// <summary>
        /// The unformatted kind of the same disk is zeros of the same size; --size names a kind too.
        /// </summary>
        [Test]
        public void Size_NamesAKindToo_AndTheUnformattedKindIsZeros()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(FloppyFolder, "raw.img");

            d.InvokeText("machine.newdisk floppy \"" + path + "\" --size 720k-raw", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.EqualTo(737280));
            Assert.That(Array.FindIndex(bytes, b => b != 0), Is.EqualTo(-1));
        }

        /// <summary>
        /// --kind picks one of today's hard disk sizes as --size does.
        /// </summary>
        [Test]
        public void Kind_PicksAHardDiskSize()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(_folder, "k.img");

            d.InvokeText("machine.newdisk hdd \"" + path + "\" --kind 17", ctx);

            Assert.That(ctx.Sink.Errors, Is.Empty);
            Assert.That(new FileInfo(path).Length, Is.EqualTo(977L * 5 * 17 * 512));
        }

        [Test]
        public void KindAndSize_ThatNameTwoDisks_AreRefused()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(_folder, "two.img");

            d.InvokeText("machine.newdisk hdd \"" + path + "\" --kind 17 --size 1", ctx);

            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "machine.newdisk: --kind '17' and --size '1' name two different disks. Give one of them." }));
            Assert.That(File.Exists(path), Is.False);
        }

        [Test]
        public void AnUnknownKind_IsRefused()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();
            string path = Path.Combine(FloppyFolder, "none.img");

            d.InvokeText("machine.newdisk floppy \"" + path + "\" --kind 1440k", ctx);

            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "machine.newdisk: nothing created: the floppy drive has no disk size '1440k'." }));
            Assert.That(File.Exists(path), Is.False);
        }

        /// <summary>
        /// A slot that offers nothing says so, as before.
        /// </summary>
        [Test]
        public void ASlotWithoutKinds_SaysSo()
        {
            (CommandDispatcher d, RecordingContext ctx) = Setup();

            d.InvokeText("machine.newdisk tape", ctx);

            Assert.That(ctx.Sink.Errors, Is.EqualTo(new[] { "machine.newdisk: slot 'tape' unit 0 offers no sizes for a new disk." }));
        }

        // The floppy folder beside the hard disk folder of the test.
        private string FloppyFolder => Path.Combine(Path.GetDirectoryName(_folder)!, "Disks");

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
                _storage.RegisterSlot(
                    new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 1, "the floppy drive", new[] { ".img" }),
                    mountHandler: (unit, image, name, readOnly) => false);
                // Declared unformatted first on purpose: the list a user sees has the formatted kind first.
                _storage.SetImageSizes("floppy", unit => new[]
                {
                    StorageImageSize.Unformatted("720k-raw", "720 KB disk, unformatted", 737280, ".img"),
                    StorageImageSize.FromLayout("720k", "720 KB disk, formatted", 737280, ".img", "pc-720k"),
                });
                _storage.RegisterSlot(
                    new StorageSlotDescriptor("tape", MachineMediaType.Tapes, 1, "the tape recorder", new[] { ".cas" }),
                    mountHandler: (unit, image, name, readOnly) => false);
            }

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots() => _storage.GetSlots();

            public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit) => _storage.GetImageSizes(slotId, unit);

            public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, out string? problem)
                => _storage.CreateImage(slotId, unit, sizeId, path, vhd, out problem);

            public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, IStorageImageMaker? maker, out string? problem)
                => _storage.CreateImage(slotId, unit, sizeId, path, vhd, maker, out problem);

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => false;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit) => null;

            public int AutoMount(string mediaDirectory) => 0;
        }
    }
}
