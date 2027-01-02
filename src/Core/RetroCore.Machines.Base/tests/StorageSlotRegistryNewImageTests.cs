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

        /// <summary>
        /// The list a user sees has the formatted kinds first and the unformatted ones after them,
        /// each group in the order the machine gave, however the machine ordered the whole list.
        /// </summary>
        [Test]
        public void GetImageSizes_PutsTheFormattedKindsFirst()
        {
            StorageSlotRegistry registry = NewFloppyRegistry(out _);

            IReadOnlyList<StorageImageSize> kinds = registry.GetImageSizes("floppy", 0);

            string[] ids = new string[kinds.Count];
            for (int i = 0; i < kinds.Count; i++) ids[i] = kinds[i].Id;
            Assert.That(ids, Is.EqualTo(new[] { "720k", "360k", "720k-raw", "container", "360k-raw" }));
        }

        /// <summary>
        /// An unformatted floppy is zeros of exactly the declared size, and the drive takes it.
        /// </summary>
        [Test]
        public void UnformattedFloppy_IsZerosOfTheDeclaredSize_AndMounts()
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.img");
            StorageSlotRegistry registry = NewFloppyRegistry(out _);

            Assert.That(registry.CreateImage("floppy", 0, "720k-raw", path, false, out string? problem), Is.True, problem);

            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.EqualTo(737280));
            Assert.That(Array.FindIndex(bytes, b => b != 0), Is.EqualTo(-1));
            Assert.That(registry.MountFile("floppy", 0, path, false), Is.True);
            Assert.That(registry.IsMounted("floppy", 0), Is.True);
            registry.Unmount("floppy", 0);
        }

        /// <summary>
        /// An unformatted <c>.dsk</c> disk is made by this class itself, with no maker from the host: the
        /// file is byte for byte what <see cref="CpcDiskImage.NewUnformatted"/> gives for the numbers
        /// of the kind, 40 tracks with room for 9 sectors of 512 bytes and no sector listed, and the
        /// drive takes it. It cannot be a VHD.
        /// </summary>
        [Test]
        public void UnformattedDskContainer_IsMadeHere_WithoutAHostMaker()
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.dsk");
            StorageSlotRegistry registry = NewDskRegistry(CpcDiskImage.UnformattedKind("dsk", "Disk, unformatted", 40, 1, 9, 2), out List<string> mounted);

            IReadOnlyList<StorageImageSize> kinds = registry.GetImageSizes("floppy", 0);
            Assert.That(kinds[0].Maker, Is.EqualTo(StorageImageSize.DskContainerMaker));
            Assert.That(kinds[0].MakerOption, Is.EqualTo("40,1,9,2"));
            Assert.That(kinds[0].Bytes, Is.EqualTo(194816), "256 bytes, then 40 tracks of 256 + 9 x 512 bytes");
            Assert.That(kinds[0].IsFormatted, Is.False);
            Assert.That(kinds[0].FileExtension, Is.EqualTo(".dsk"));

            Assert.That(registry.CreateImage("floppy", 0, "dsk", Path.Combine(_root, "Media", "Disks", "no.dsk"), true, out string? vhd), Is.False);
            Assert.That(vhd, Is.EqualTo("this drive takes no VHD file"));
            Assert.That(registry.CreateImage("floppy", 0, "dsk", path, false, out string? problem), Is.True, problem);

            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes, Is.EqualTo(CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended: false)));
            CpcDiskImage? disk = CpcDiskImage.TryOpen(bytes, true, null);
            Assert.That(disk, Is.Not.Null);
            Assert.That(disk!.Cylinders, Is.EqualTo(40));
            Assert.That(disk.Sides, Is.EqualTo(1));
            Assert.That(disk.SectorCount(0, 0), Is.Zero, "a track that was never formatted lists no sector");
            Assert.That(disk.SectorCount(39, 0), Is.Zero);
            Assert.That(registry.MountFile("floppy", 0, path, false), Is.True);
            Assert.That(mounted, Has.Count.EqualTo(1));
            registry.Unmount("floppy", 0);

            Assert.That(registry.CreateImage("floppy", 0, "dsk", path, false, out string? again), Is.False);
            Assert.That(again, Does.Contain("already exists"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
        }

        /// <summary>
        /// A <c>.dsk</c> kind that is declared wrong is refused and leaves no file: numbers that are
        /// not four, a number outside its range, and a size that is not the size of the file.
        /// </summary>
        /// <param name="option">
        /// The maker option of the kind.
        /// </param>
        /// <param name="bytes">
        /// The size the kind declares.
        /// </param>
        [TestCase("40,1,9", 194816)]
        [TestCase("40,1,nine,2", 194816)]
        [TestCase("40,3,9,2", 194816)]
        [TestCase("40,1,9,2", 194817)]
        [TestCase(null, 194816)]
        public void UnformattedDskContainer_DeclaredWrong_IsRefused(string? option, long bytes)
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.dsk");
            StorageImageSize kind = new StorageImageSize("dsk", "Disk, unformatted", bytes, ".dsk", false, StorageImageSize.DskContainerMaker, option);
            StorageSlotRegistry registry = NewDskRegistry(kind, out _);

            Assert.That(registry.CreateImage("floppy", 0, "dsk", path, false, new FillMaker(), out string? problem), Is.False);

            Assert.That(problem, Is.EqualTo("this program cannot make 'Disk, unformatted' (maker 'dsk', '" + option + "')"));
            Assert.That(Directory.Exists(Path.Combine(_root, "Media", "Disks")), Is.False, "nothing was created, not even the folder");
        }

        /// <summary>
        /// A formatted kind is written by the maker the host hands in, into a file this class made:
        /// it has the declared size, holds what the maker wrote, and the drive takes it.
        /// </summary>
        [Test]
        public void FormattedKind_IsWrittenByTheHostsMaker_AndMounts()
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.img");
            StorageSlotRegistry registry = NewFloppyRegistry(out _);
            FillMaker maker = new FillMaker();

            Assert.That(registry.CreateImage("floppy", 0, "720K", path, false, maker, out string? problem), Is.True, problem);

            byte[] bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.EqualTo(737280));
            Assert.That(Array.FindIndex(bytes, b => b != 0xE5), Is.EqualTo(-1), "the maker's bytes, not zeros");
            Assert.That(maker.LastOption, Is.EqualTo("layout-720"));
            Assert.That(registry.MountFile("floppy", 0, path, false), Is.True);
            Assert.That(registry.IsMounted("floppy", 0), Is.True);
            registry.Unmount("floppy", 0);
        }

        /// <summary>
        /// A kind of a maker this class does not have is refused when the host hands in no maker, or
        /// one that does not know the kind. No file is left.
        /// </summary>
        [Test]
        public void FormattedKind_WithoutAMakerThatKnowsIt_IsRefused()
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.img");
            StorageSlotRegistry registry = NewFloppyRegistry(out _);

            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, out string? none), Is.False);
            Assert.That(none, Is.EqualTo("this program cannot make '720 KB, formatted' (maker 'layout', 'layout-720')"));
            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, new FillMaker { KnowsNothing = true }, out string? unknown), Is.False);
            Assert.That(unknown, Is.EqualTo(none));
            Assert.That(registry.CreateImage("floppy", 0, "container", Path.Combine(_root, "Media", "Disks", "c.dsk"), false, new FillMaker { KnowsNothing = true }, out string? other), Is.False);
            Assert.That(other, Is.EqualTo("this program cannot make 'Container, unformatted' (maker 'container-maker', '')"));

            Assert.That(Directory.Exists(Path.Combine(_root, "Media", "Disks")), Is.False, "nothing was created, not even the folder");
        }

        /// <summary>
        /// A maker that gives up, or that writes another size than the kind declares, leaves no file.
        /// </summary>
        [Test]
        public void AMakerThatFailsOrWritesTheWrongSize_LeavesNoFile()
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.img");
            StorageSlotRegistry registry = NewFloppyRegistry(out _);

            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, new FillMaker { Fails = true }, out string? failed), Is.False);
            Assert.That(failed, Is.EqualTo("the layout is broken"));
            Assert.That(File.Exists(path), Is.False);

            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, new FillMaker { BytesShort = 512 }, out string? wrongSize), Is.False);
            Assert.That(wrongSize, Is.EqualTo("the maker wrote 736768 bytes for '720 KB, formatted', which is declared as 737280 bytes"));
            Assert.That(File.Exists(path), Is.False);
        }

        /// <summary>
        /// An existing file is never overwritten by a formatted kind either: the maker is not even asked.
        /// </summary>
        [Test]
        public void FormattedKind_NeverOverwritesAnExistingFile()
        {
            string path = Path.Combine(_root, "Media", "Disks", "keep.img");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[1234]);
            StorageSlotRegistry registry = NewFloppyRegistry(out _);
            FillMaker maker = new FillMaker();

            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, maker, out string? problem), Is.False);

            Assert.That(problem, Does.Contain("never overwritten"));
            Assert.That(new FileInfo(path).Length, Is.EqualTo(1234));
            Assert.That(maker.Calls, Is.Zero);
        }

        /// <summary>
        /// The folder rule holds for every maker: a floppy is not created in the hard disk folder.
        /// </summary>
        [Test]
        public void FormattedFloppyInTheHardDiskFolder_IsNotCreated()
        {
            string path = Path.Combine(_root, "Media", "HardDisks", "new.img");
            StorageSlotRegistry registry = NewFloppyRegistry(out _);
            FillMaker maker = new FillMaker();

            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, maker, out string? problem), Is.False);

            Assert.That(problem, Does.Contain("holds hard disks"));
            Assert.That(File.Exists(path), Is.False);
            Assert.That(maker.Calls, Is.Zero);
        }

        /// <summary>
        /// Only a kind of zeros with cylinders, heads and sectors can be a VHD; a floppy and a
        /// formatted kind are refused with the words a drive without VHD always had.
        /// </summary>
        [Test]
        public void Vhd_IsOnlyForAKindOfZerosWithGeometry()
        {
            StorageSlotRegistry registry = NewFloppyRegistry(out _);
            string folder = Path.Combine(_root, "Media", "Disks");

            Assert.That(registry.CreateImage("floppy", 0, "720k", Path.Combine(folder, "a.img"), true, new FillMaker(), out string? formatted), Is.False);
            Assert.That(formatted, Is.EqualTo("this drive takes no VHD file"));
            Assert.That(registry.CreateImage("floppy", 0, "720k-raw", Path.Combine(folder, "b.img"), true, out string? unformatted), Is.False);
            Assert.That(unformatted, Is.EqualTo("this drive takes no VHD file"));
        }

        /// <summary>
        /// A kind with a fixed ending is refused under another name, whoever makes it.
        /// </summary>
        [Test]
        public void AKindWithAFixedEnding_IsRefusedUnderAnotherEnding()
        {
            string path = Path.Combine(_root, "Media", "Disks", "new.dsk");
            StorageSlotRegistry registry = NewFloppyRegistry(out _);
            FillMaker maker = new FillMaker();

            Assert.That(registry.CreateImage("floppy", 0, "720k", path, false, maker, out string? problem), Is.False);

            Assert.That(problem, Is.EqualTo("the name of a new disk for this drive must end in .img"));
            Assert.That(maker.Calls, Is.Zero);
        }

        // A floppy slot that offers, on purpose not in the order a user sees: an unformatted kind, two
        // formatted ones, a kind of a maker only the host could have, and one more unformatted kind.
        private static StorageSlotRegistry NewFloppyRegistry(out List<string> mounted)
        {
            List<string> files = new List<string>();
            mounted = files;
            StorageSlotRegistry registry = new StorageSlotRegistry();
            registry.RegisterSlot(
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 2, "the floppy drive", new[] { ".img", ".dsk" }),
                mountHandler: (unit, image, name, readOnly) => { files.Add(name); return true; });
            registry.SetImageSizes("floppy", unit => new[]
            {
                StorageImageSize.Unformatted("720k-raw", "720 KB, unformatted", 737280, ".img"),
                StorageImageSize.FromLayout("720k", "720 KB, formatted", 737280, ".img", "layout-720"),
                new StorageImageSize("container", "Container, unformatted", 194816, ".dsk", false, "container-maker", null),
                StorageImageSize.FromLayout("360k", "360 KB, formatted", 368640, ".img", "layout-360"),
                StorageImageSize.Unformatted("360k-raw", "360 KB, unformatted", 368640, ".img"),
            });
            return registry;
        }

        // A floppy slot for .dsk files that offers one kind.
        private static StorageSlotRegistry NewDskRegistry(StorageImageSize kind, out List<string> mounted)
        {
            List<string> files = new List<string>();
            mounted = files;
            StorageSlotRegistry registry = new StorageSlotRegistry();
            registry.RegisterSlot(
                new StorageSlotDescriptor("floppy", MachineMediaType.Disks, 1, "the disk drive", new[] { ".dsk" }),
                mountHandler: (unit, image, name, readOnly) => { files.Add(name); return true; });
            registry.SetImageSizes("floppy", unit => new[] { kind });
            return registry;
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

        // A host's maker for the test: fills the file with E5h to the declared size, or fails as told.
        private sealed class FillMaker : IStorageImageMaker
        {
            public bool KnowsNothing;
            public bool Fails;
            public int BytesShort;
            public int Calls;
            public string? LastOption;

            public bool Knows(in StorageImageSize kind)
            {
                return !KnowsNothing && kind.Maker == StorageImageSize.LayoutMaker;
            }

            public bool Make(in StorageImageSize kind, Stream output, out string? problem)
            {
                Calls++;
                LastOption = kind.MakerOption;
                if (Fails)
                {
                    // Something was already written when the maker gave up.
                    output.Write(new byte[100], 0, 100);
                    problem = "the layout is broken";
                    return false;
                }
                byte[] bytes = new byte[kind.Bytes - BytesShort];
                Array.Fill(bytes, (byte)0xE5);
                output.Write(bytes, 0, bytes.Length);
                problem = null;
                return true;
            }
        }
    }
}
