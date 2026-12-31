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
using NUnit.Framework;
using RetroIO.Storage.Formats;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>disk.*</c> commands typed through the real dispatcher, on a hard-disk image with one
    /// FAT16 partition made in a temporary folder: the partition table, put, dir, get, mkdir, del,
    /// and the refusals (a disk the attached machine has mounted, a bad partition number).
    /// </summary>
    [TestFixture]
    public sealed class DiskFilesCommandModuleTests
    {
        private string _folder = string.Empty;
        private string _disk = string.Empty;

        /// <summary>
        /// Makes the temporary folder and a blank 20 MB disk in it.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-diskcmd-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _disk = Path.Combine(_folder, "hd.img");
            PcImageFactory.CreateBlankHardDiskFile(PcHddPreset.At20MB, _disk);
        }

        /// <summary>
        /// Deletes the temporary folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// disk.parts shows the one FAT16 entry of the table.
        /// </summary>
        [Test]
        public void Parts_ShowTheTable()
        {
            Harness h = Setup(new FakeSession());
            h.Run("disk.parts " + Quote(_disk));
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Tables[0].RowCount, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("0"));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 1), Does.Contain("06h"));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 5), Is.EqualTo("yes"));
        }

        /// <summary>
        /// The files of a Norsk Data floppy are listed under its user and copied off, by the name
        /// SINTRAN gives them; a change is refused.
        /// </summary>
        [Test]
        public void NorskDataDisk_IsListed_AndAFileIsCopiedOff()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", "Nd-210523I01-XX-01D.img");
            string copy = Path.Combine(_folder, "tpe-mon.bpun");
            Harness h = Setup(new FakeSession());

            h.Run("disk.dir " + Quote(image));
            h.Run("disk.dir " + Quote(image) + " FLOPPY-USER");
            h.Run("disk.get " + Quote(image) + " (FLOPPY-USER)TPE-MON-100-B01:BPUN " + Quote(copy));

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("FLOPPY-USER"));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 1), Is.EqualTo("<folder>"));
            Assert.That(h.Ctx.Sink.Tables[1].Cell(0, 0), Is.EqualTo("TPE-MON-100-B01:BPUN"));
            Assert.That(h.Ctx.Sink.Tables[1].Cell(0, 1), Is.EqualTo("56182"));
            Assert.That(new FileInfo(copy).Length, Is.EqualTo(56182));

            h.Run("disk.del " + Quote(image) + " (FLOPPY-USER)TPE-MON-100-B01:BPUN");
            Assert.That(h.Ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("not changed"));
        }

        /// <summary>A Norsk Data image that may only be read is still listed.</summary>
        [Test]
        public void NorskDataDisk_ThatMayOnlyBeRead_IsStillListed()
        {
            string image = Path.Combine(_folder, "READ-ONLY.IMG");
            File.Copy(RetroCore.Testing.TestDataFiles.Require("NdFloppies", "Nd-210523I01-XX-01D.img"), image);
            Harness h = Setup(new FakeSession());
            File.SetAttributes(image, FileAttributes.ReadOnly);
            try
            {
                h.Run("disk.dir " + Quote(image));
            }
            finally
            {
                File.SetAttributes(image, FileAttributes.Normal);
            }

            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("FLOPPY-USER"));
        }

        /// <summary>A file that is not on the Norsk Data image is an error, and no host file is made.</summary>
        [Test]
        public void NorskDataDisk_AFileThatIsNotThere_IsAnError_AndWritesNoFile()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", "Nd-210523I01-XX-01D.img");
            string copy = Path.Combine(_folder, "nothing.bin");
            Harness h = Setup(new FakeSession());

            h.Run("disk.get " + Quote(image) + " (FLOPPY-USER)NO-SUCH-FILE:BPUN " + Quote(copy));

            Assert.That(h.Ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("NO-SUCH-FILE"));
            Assert.That(File.Exists(copy), Is.False);
        }

        /// <summary>
        /// A host file put into a new folder is listed there and comes back off the image with the
        /// same bytes; then it is deleted.
        /// </summary>
        [Test]
        public void Put_Dir_Get_Del_RoundTrip()
        {
            string host = Path.Combine(_folder, "readme.txt");
            byte[] content = new byte[3000];
            for (int i = 0; i < content.Length; i++)
            {
                content[i] = (byte)(i * 7);
            }
            File.WriteAllBytes(host, content);
            Harness h = Setup(new FakeSession());

            h.Run("disk.mkdir " + Quote(_disk) + " \\DOCS --part=0");
            h.Run("disk.put " + Quote(_disk) + " " + Quote(host) + " \\DOCS");
            h.Run("disk.dir " + Quote(_disk) + " \\DOCS");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables[0].RowCount, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("README.TXT"));
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 1), Is.EqualTo("3000"));

            string back = Path.Combine(_folder, "back.txt");
            h.Run("disk.get " + Quote(_disk) + " \\DOCS\\README.TXT " + Quote(back));
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(File.ReadAllBytes(back), Is.EqualTo(content));

            h.Run("disk.del " + Quote(_disk) + " \\DOCS\\README.TXT");
            h.Run("disk.dir " + Quote(_disk) + " \\DOCS");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables[1].RowCount, Is.EqualTo(0));
        }

        /// <summary>
        /// A change to a disk the attached machine has mounted is refused and names the slot; the
        /// image is not changed. Reading it still works.
        /// </summary>
        [Test]
        public void Put_ToADiskTheMachineHasMounted_IsRefused()
        {
            string host = Path.Combine(_folder, "a.txt");
            File.WriteAllBytes(host, new byte[] { 1, 2, 3 });
            byte[] before = File.ReadAllBytes(_disk);
            FakeSession session = new FakeSession { MachineToAttach = new MountedDiskMachine("hd.img") };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            Harness h = Setup(session);

            h.Run("disk.put " + Quote(_disk) + " " + Quote(host));
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("mounted in slot hdd unit 0"));
            Assert.That(File.ReadAllBytes(_disk), Is.EqualTo(before), "nothing was written");

            h.Run("disk.dir " + Quote(_disk));
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(1), "listing a mounted disk is allowed");

            // Converting a disk the running machine has mounted is refused too: the copy could
            // catch the disk half way through a write.
            h.Run("disk.convert " + Quote(_disk) + " " + Quote(Path.Combine(_folder, "copy.vhd")) + " --chs=615/4/17");
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(2));
            Assert.That(h.Ctx.Sink.Errors[1], Does.Contain("disk.convert: nothing changed"));
            Assert.That(File.Exists(Path.Combine(_folder, "copy.vhd")), Is.False);
        }

        /// <summary>
        /// A partition number outside 0-3, and an empty table entry, are refused with a message.
        /// </summary>
        [Test]
        public void BadPartition_IsRefused()
        {
            Harness h = Setup(new FakeSession());
            h.Run("disk.dir " + Quote(_disk) + " --part=7");
            h.Run("disk.dir " + Quote(_disk) + " --part=2");
            Assert.That(h.Ctx.Sink.Errors.Count, Is.EqualTo(2));
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("--part must be 0, 1, 2 or 3"));
            Assert.That(h.Ctx.Sink.Errors[1], Does.Contain("no partition 2"));
        }

        /// <summary>
        /// The disk.* commands on a fixed VHD made the way RetroCore's PC/AT drive makes one
        /// (Machines.Base FixedVhd's footer after the disk bytes): put, dir, get, del work, and the
        /// footer is byte for byte the same afterwards.
        /// </summary>
        [Test]
        public void FixedVhd_PutDirGetDel_FooterUnchanged()
        {
            string vhd = MakeRetroCoreVhd();
            byte[] footer = Tail(vhd);
            string host = Path.Combine(_folder, "data.bin");
            byte[] content = new byte[5000];
            for (int i = 0; i < content.Length; i++)
            {
                content[i] = (byte)(i * 13);
            }
            File.WriteAllBytes(host, content);
            Harness h = Setup(new FakeSession());

            h.Run("disk.put " + Quote(vhd) + " " + Quote(host));
            h.Run("disk.dir " + Quote(vhd));
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(h.Ctx.Sink.Tables[0].Cell(0, 0), Is.EqualTo("DATA.BIN"));
            string back = Path.Combine(_folder, "back.bin");
            h.Run("disk.get " + Quote(vhd) + " \\DATA.BIN " + Quote(back));
            h.Run("disk.del " + Quote(vhd) + " \\DATA.BIN");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(File.ReadAllBytes(back), Is.EqualTo(content));
            Assert.That(Tail(vhd), Is.EqualTo(footer));
            using FileStream s = OpenRead(vhd);
            Assert.That(RetroCore.Machines.Base.Storage.FixedVhd.Probe(s, out _, out string? problem),
                Is.EqualTo(RetroCore.Machines.Base.Storage.VhdProbeResult.Fixed), problem);
        }

        /// <summary>
        /// disk.convert raw to VHD and back gives the same bytes; a file put on before converting
        /// reads back from the VHD; and the VHD it writes is one RetroCore's PC/AT drive accepts,
        /// with the shape of the partition table (615/4/17 for the 20 MB disk).
        /// </summary>
        [Test]
        public void Convert_RawToVhdToRaw_SameBytes_AndFilesKept()
        {
            WriteRealChs(_disk);
            string host = Path.Combine(_folder, "keep.txt");
            File.WriteAllBytes(host, new byte[] { 5, 6, 7, 8 });
            Harness h = Setup(new FakeSession());
            h.Run("disk.put " + Quote(_disk) + " " + Quote(host));

            string vhd = Path.Combine(_folder, "hd.vhd");
            string raw = Path.Combine(_folder, "again.hdd");
            h.Run("disk.convert " + Quote(_disk) + " " + Quote(vhd));
            h.Run("disk.convert " + Quote(vhd) + " " + Quote(raw));
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(File.ReadAllBytes(raw), Is.EqualTo(File.ReadAllBytes(_disk)));

            string back = Path.Combine(_folder, "keep-back.txt");
            h.Run("disk.get " + Quote(vhd) + " \\KEEP.TXT " + Quote(back));
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            Assert.That(File.ReadAllBytes(back), Is.EqualTo(new byte[] { 5, 6, 7, 8 }));

            using FileStream s = OpenRead(vhd);
            Assert.That(RetroCore.Machines.Base.Storage.FixedVhd.Probe(s, out RetroCore.Machines.Base.Storage.FixedVhdFooter f, out string? problem),
                Is.EqualTo(RetroCore.Machines.Base.Storage.VhdProbeResult.Fixed), problem);
            Assert.That(f.Cylinders + "/" + f.Heads + "/" + f.SectorsPerTrack, Is.EqualTo("615/4/17"));
        }

        /// <summary>
        /// disk.convert with --chs writes that shape; a bad --chs, an existing new file and a damaged
        /// VHD are refused by name and nothing is written.
        /// </summary>
        [Test]
        public void Convert_ChsGiven_AndRefusals()
        {
            Harness h = Setup(new FakeSession());
            string vhd = Path.Combine(_folder, "shaped.vhd");
            h.Run("disk.convert " + Quote(_disk) + " " + Quote(vhd) + " --chs=600/4/17");
            Assert.That(h.Ctx.Sink.Errors, Is.Empty);
            using (FileStream s = OpenRead(vhd))
            {
                RetroCore.Machines.Base.Storage.FixedVhd.Probe(s, out RetroCore.Machines.Base.Storage.FixedVhdFooter f, out _);
                Assert.That(f.Cylinders, Is.EqualTo(600));
            }

            h.Run("disk.convert " + Quote(_disk) + " " + Quote(Path.Combine(_folder, "x.vhd")) + " --chs=1/2");
            Assert.That(h.Ctx.Sink.Errors[0], Does.Contain("--chs must be"));
            Assert.That(File.Exists(Path.Combine(_folder, "x.vhd")), Is.False);

            h.Run("disk.convert " + Quote(_disk) + " " + Quote(vhd));
            Assert.That(h.Ctx.Sink.Errors[1], Does.Contain("already exists"));

            byte[] bad = File.ReadAllBytes(vhd);
            bad[bad.Length - 100] ^= 0xFF;
            string damaged = Path.Combine(_folder, "damaged.vhd");
            File.WriteAllBytes(damaged, bad);
            h.Run("disk.convert " + Quote(damaged) + " " + Quote(Path.Combine(_folder, "y.img")));
            Assert.That(h.Ctx.Sink.Errors[2], Does.Contain("checksum"));
            Assert.That(File.Exists(Path.Combine(_folder, "y.img")), Is.False);
            h.Run("disk.dir " + Quote(damaged));
            Assert.That(h.Ctx.Sink.Errors[3], Does.Contain("checksum"));

            // The test disk's partition table holds only the "use LBA" filler. Since RetroIO
            // 0.1.0-alpha.12 the partition's boot sector holds sectors per track and heads (offsets
            // 24 and 26); an older disk has zeros there, and so has this one from here on. Then the
            // shape is not known without --chs and the user is asked for it.
            ClearBootSectorShape(_disk);
            h.Run("disk.convert " + Quote(_disk) + " " + Quote(Path.Combine(_folder, "z.vhd")));
            Assert.That(h.Ctx.Sink.Errors[4], Does.Contain("cylinders, heads and sectors"));
            Assert.That(File.Exists(Path.Combine(_folder, "z.vhd")), Is.False);
        }

        // The test disk factory writes the "use LBA" filler (FE FF FF) as the partition's start and
        // end positions. Real disks carry the real ones; these are for 615/4/17 (end cylinder 614 =
        // 0x266, head 3, sector 17), written in place.
        private static void WriteRealChs(string disk)
        {
            using FileStream fs = new FileStream(disk, FileMode.Open, FileAccess.ReadWrite);
            fs.Position = 446 + 1;
            fs.Write(new byte[] { 1, 1, 0 }, 0, 3);
            fs.Position = 446 + 5;
            fs.Write(new byte[] { 3, 0x91, 0x66 }, 0, 3);
        }

        // Clears sectors per track and heads in the boot sector of the first partition, whose first
        // sector number is at offset 8 of its partition table entry.
        private static void ClearBootSectorShape(string disk)
        {
            using FileStream fs = new FileStream(disk, FileMode.Open, FileAccess.ReadWrite);
            byte[] start = new byte[4];
            fs.Position = 446 + 8;
            fs.ReadExactly(start, 0, start.Length);
            fs.Position = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(start) * 512L + 24;
            fs.Write(new byte[4], 0, 4);
        }

        // The 20 MB test disk with RetroCore's own VHD footer after it (615/4/17).
        private string MakeRetroCoreVhd()
        {
            string vhd = Path.Combine(_folder, "rc.vhd");
            byte[] footer = RetroCore.Machines.Base.Storage.FixedVhd.BuildFooter(615, 4, 17, Guid.NewGuid(), DateTime.UtcNow);
            using FileStream fs = new FileStream(vhd, FileMode.CreateNew, FileAccess.Write);
            byte[] disk = File.ReadAllBytes(_disk);
            fs.Write(disk, 0, disk.Length);
            fs.Write(footer, 0, footer.Length);
            return vhd;
        }

        private static byte[] Tail(string path)
        {
            byte[] all = File.ReadAllBytes(path);
            byte[] t = new byte[512];
            Array.Copy(all, all.Length - 512, t, 0, 512);
            return t;
        }

        private static FileStream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        private static string Quote(string path) => "\"" + path + "\"";

        private static Harness Setup(FakeSession session)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new DiskFilesCommandModule(session));
            CommandDispatcher dispatcher = new CommandDispatcher(registry);
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            return new Harness(dispatcher, ctx);
        }

        // The dispatcher and its context.
        private sealed class Harness
        {
            public Harness(CommandDispatcher dispatcher, RecordingContext ctx)
            {
                Dispatcher = dispatcher;
                Ctx = ctx;
            }

            public CommandDispatcher Dispatcher { get; }

            public RecordingContext Ctx { get; }

            public void Run(string line) => Dispatcher.InvokeText(line, Ctx);
        }

        // A machine with one hard-disk slot whose unit 0 holds a disk of the given file name.
        private sealed class MountedDiskMachine : IStorageMountable
        {
            private readonly string _name;

            public MountedDiskMachine(string name)
            {
                _name = name;
            }

            public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
                => new[] { new StorageSlotDescriptor("hdd", MachineMediaType.HardDisks, 2, "the hard-disk drive", new[] { ".img" }) };

            public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly) => false;

            public bool MountFile(string slotId, int unit, string path, bool readOnly) => false;

            public bool Unmount(string slotId, int unit) => false;

            public bool IsMounted(string slotId, int unit) => unit == 0;

            public MountedMediaInfo? GetMountInfo(string slotId, int unit)
                => unit == 0 ? new MountedMediaInfo(slotId, unit, _name, 0, false) : null;

            public int AutoMount(string mediaDirectory) => 0;
        }
    }
}
