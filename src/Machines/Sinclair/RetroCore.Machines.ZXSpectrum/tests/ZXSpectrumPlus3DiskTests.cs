//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.Machines.ZXSpectrum.Snapshot;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The disk drives of the ZX Spectrum +3: the controller at its two ports, <c>.dsk</c> files of both forms made by
    /// the tests, the storage slot, and with the ROMs +3 BASIC formatting a disk, saving a program on it and loading
    /// it again after a reset.
    /// </summary>
    [TestFixture]
    public sealed class ZXSpectrumPlus3DiskTests
    {
        internal const string NoRoms = "The four ROM files of the +3 (plus3-41-0.rom to plus3-41-3.rom, or plus3-40-0.rom to plus3-40-3.rom) are not in the ROM folder of the ZX Spectrum.";

        private const ushort StatusPort = 0x2FFD;
        private const ushort DataPort = 0x3FFD;

        private string _folder = string.Empty;

        /// <summary>
        /// Makes the temp folder the disk images of a test live in.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-plus3-disk-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Removes the temp folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                // The folder is in the temp folder of the computer; a file still held is left there.
            }
        }

        /// <summary>
        /// The +3 has the disk controller at its two ports: <c>$2FFD</c> reads the main status register and
        /// <c>$3FFD</c> is the data register ("ZX Spectrum +3" manual, chapter 8, part 23). A write to
        /// <c>$2FFD</c> does nothing. An empty drive A: shows "write protected" and not "ready".
        /// </summary>
        [Test]
        public void ThePlus3_HasTheControllerAtItsTwoPorts()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");

            Assert.That(m.DiskController, Is.Not.Null);
            Assert.That(m.Bus.ReadIO(StatusPort), Is.EqualTo(0x80), "idle: ready for a command");
            m.Bus.WriteIO(StatusPort, 0x04);
            Assert.That(m.Bus.ReadIO(StatusPort), Is.EqualTo(0x80), "a write to the status port is not a command");

            m.Bus.WriteIO(DataPort, 0x04);   // SENSE DRIVE STATUS
            Assert.That(m.Bus.ReadIO(StatusPort), Is.EqualTo(0x90), "busy, and waiting for the second byte");
            m.Bus.WriteIO(DataPort, 0x00);
            Assert.That(m.Bus.ReadIO(StatusPort), Is.EqualTo(0xD0), "the result is ready to be read");
            Assert.That(m.Bus.ReadIO(DataPort) & 0x60, Is.EqualTo(0x40), "drive A: is empty");
            Assert.That(m.Bus.ReadIO(StatusPort), Is.EqualTo(0x80));
        }

        /// <summary>
        /// The other models have no disk controller and no disk drive in the list of the program; only the +3 has a
        /// folder for disks.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        [TestCase("48k")]
        [TestCase("128k")]
        [TestCase("+2")]
        [TestCase("+2a")]
        public void TheOtherModels_HaveNoDiskDrive(string model)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(model);

            Assert.That(m.DiskController, Is.Null);
            Assert.That(SlotOf(m, ZXSpectrumMachine.DiskSlotId), Is.Null);
            Assert.That(m.MountDiskFile(0, Path.Combine(_folder, "none.dsk")), Is.False);
            Assert.That(HasDiskFolder(typeof(ZXSpectrumPlus2AMachine)), Is.False);
            Assert.That(HasDiskFolder(typeof(ZXSpectrumPlus3Machine)), Is.True);
        }

        /// <summary>
        /// The motor of the drives is bit 3 of port <c>$1FFD</c> ("ZX Spectrum +3" manual, chapter 8, part 24). It
        /// still follows the port when the paging is locked, and a reset stops it.
        /// </summary>
        [Test]
        public void TheMotor_IsBit3OfPort1FFD()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(m.IsDiskMotorOn, Is.False);

            m.Bus.WriteIO(0x1FFD, 0x08);
            Assert.That(m.IsDiskMotorOn, Is.True);
            m.Bus.WriteIO(0x1FFD, 0x04);
            Assert.That(m.IsDiskMotorOn, Is.False);

            m.Bus.WriteIO(0x7FFD, 0x20);   // bit 5 locks the paging
            m.Bus.WriteIO(0x1FFD, 0x0C);
            Assert.That(m.IsDiskMotorOn, Is.True, "the lock is for the paging bits");

            m.Reset();
            Assert.That(m.IsDiskMotorOn, Is.False);
        }

        /// <summary>
        /// A <c>.dsk</c> file of either form, made by the test with a sector that has a data error, a sector with the
        /// deleted data mark and a track that was never formatted, gives the program the answers of the controller:
        /// the data of a good sector, DE and DD for the bad one, CM for the deleted one and MA for the empty track.
        /// </summary>
        /// <param name="extended">
        /// <c>true</c> for "EXTENDED CPC DSK", <c>false</c> for "MV - CPC".
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void ADskFile_GivesTheControllerItsSectorsErrorsAndEmptyTracks(bool extended)
        {
            string path = Path.Combine(_folder, "made.dsk");
            File.WriteAllBytes(path, Plus3TestDisks.WithAnErrorAndAnEmptyTrack(extended));
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(m.MountDiskFile(0, path), Is.True);
            Plus3Fdc.Start(m);

            // Track 0, sector 2: good.
            Plus3Fdc.Answer good = Plus3Fdc.Command(m, null, 0x46, 0x00, 0, 0, 2, 2, 2, 0x2A, 0xFF);
            Assert.That(good.Data.Count, Is.EqualTo(512));
            for (int i = 0; i < 512; i++) Assert.That(good.Data[i], Is.EqualTo((byte)(0x02 + i)), "byte " + i);
            Assert.That(good.Result[1], Is.EqualTo(0x80), "ST1: EN alone, the end of a read without a Terminal Count");
            Assert.That(good.Result[2], Is.EqualTo(0x00), "ST2");

            // Track 0, sector 3: the image says its data has a checksum error.
            Plus3Fdc.Answer bad = Plus3Fdc.Command(m, null, 0x46, 0x00, 0, 0, 3, 2, 3, 0x2A, 0xFF);
            Assert.That(bad.Data.Count, Is.EqualTo(512), "the data is handed over all the same");
            Assert.That(bad.Result[0] & 0xC0, Is.EqualTo(0x40), "ST0: abnormal termination");
            Assert.That(bad.Result[1], Is.EqualTo(0x20), "ST1: DE");
            Assert.That(bad.Result[2], Is.EqualTo(0x20), "ST2: DD");

            // Track 0, sector 4: the deleted data mark.
            Plus3Fdc.Answer deleted = Plus3Fdc.Command(m, null, 0x46, 0x00, 0, 0, 4, 2, 4, 0x2A, 0xFF);
            Assert.That(deleted.Data.Count, Is.EqualTo(512));
            Assert.That(deleted.Result[2], Is.EqualTo(0x40), "ST2: CM");

            // Track 1 was never formatted.
            Plus3Fdc.Seek(m, 1);
            Plus3Fdc.Answer empty = Plus3Fdc.Command(m, null, 0x46, 0x00, 1, 0, 1, 2, 1, 0x2A, 0xFF);
            Assert.That(empty.Data.Count, Is.EqualTo(0));
            Assert.That(empty.Result[0] & 0xC0, Is.EqualTo(0x40));
            Assert.That(empty.Result[1], Is.EqualTo(0x01), "ST1: MA");
            Plus3Fdc.Answer noId = Plus3Fdc.Command(m, null, 0x4A, 0x00);
            Assert.That(noId.Result[1], Is.EqualTo(0x01), "READ ID: MA");

            // Track 2 is formatted again.
            Plus3Fdc.Seek(m, 2);
            Plus3Fdc.Answer id = Plus3Fdc.Command(m, null, 0x4A, 0x00);
            Assert.That(id.Result[0] & 0xC0, Is.EqualTo(0x00));
            Assert.That(id.Result[3], Is.EqualTo(2), "C");
            Assert.That(id.Result[6], Is.EqualTo(2), "N");
        }

        /// <summary>
        /// What the program writes goes into the <c>.dsk</c> file at once, at the place of that sector and nowhere
        /// else; the file read back is the old file with the new sector in it, byte for byte.
        /// </summary>
        /// <param name="extended">
        /// <c>true</c> for "EXTENDED CPC DSK", <c>false</c> for "MV - CPC".
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void AWrittenSector_GoesIntoTheFileAtOnce(bool extended)
        {
            string path = Path.Combine(_folder, "write.dsk");
            byte[] before = Plus3TestDisks.WithAnErrorAndAnEmptyTrack(extended);
            File.WriteAllBytes(path, before);
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(m.MountDiskFile(0, path), Is.True);
            Plus3Fdc.Start(m);
            byte[] data = new byte[512];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(0xA0 ^ i);

            // Sector 3 of track 0 is the one with the data error: a write makes it good.
            Plus3Fdc.Answer write = Plus3Fdc.Command(m, data, 0x45, 0x00, 0, 0, 3, 2, 3, 0x2A, 0xFF);
            Assert.That(write.Written, Is.EqualTo(512));
            Assert.That(write.Result[1], Is.EqualTo(0x80), "ST1: EN alone");

            // The disk is still in the drive: the file already has the sector.
            byte[] expected = (byte[])before.Clone();
            CpcDiskImage model = CpcDiskImage.TryOpen(expected, false, null)!;
            Assert.That(model.WriteSector(0, 0, 2, data, 512, false), Is.True);
            Assert.That(ReadShared(path), Is.EqualTo(expected));
            Assert.That(expected, Is.Not.EqualTo(before));

            Plus3Fdc.Answer read = Plus3Fdc.Command(m, null, 0x46, 0x00, 0, 0, 3, 2, 3, 0x2A, 0xFF);
            Assert.That(read.Data.ToArray(), Is.EqualTo(data));
            Assert.That(read.Result[1], Is.EqualTo(0x80), "no DE any more");

            m.EjectDisk(0);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(expected));
        }

        /// <summary>
        /// A disk put in write-protected takes no write and no format: the controller answers NW, the drive status
        /// shows "write protected", and the file stays as it was.
        /// </summary>
        [Test]
        public void AWriteProtectedDisk_IsNotChanged()
        {
            string path = Path.Combine(_folder, "protected.dsk");
            byte[] before = Plus3TestDisks.WithAnErrorAndAnEmptyTrack(extended: false);
            File.WriteAllBytes(path, before);
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(m.MountDiskFile(0, path, writeProtected: true), Is.True);
            Plus3Fdc.Start(m);

            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x00).Result[0] & 0x60, Is.EqualTo(0x60), "ready and write-protected");
            Plus3Fdc.Answer write = Plus3Fdc.Command(m, new byte[512], 0x45, 0x00, 0, 0, 2, 2, 2, 0x2A, 0xFF);
            Assert.That(write.Written, Is.EqualTo(0));
            Assert.That(write.Result[1], Is.EqualTo(0x02), "ST1: NW");
            Plus3Fdc.Answer format = Plus3Fdc.Command(m, new byte[36], 0x4D, 0x00, 2, 9, 0x52, 0xE5);
            Assert.That(format.Result[1], Is.EqualTo(0x02), "ST1: NW");

            m.EjectDisk(0);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        /// <summary>
        /// The drives are a storage slot of the machine, so the Storage window, a dropped file and the command
        /// <c>machine.mount</c> reach them: disks, files ending in <c>.dsk</c>, one unit for drive A: and a second one
        /// for drive B: only with the setting <c>drive-b</c>. A file that is not a <c>.dsk</c> image of the two forms
        /// is named as a problem and is not taken.
        /// </summary>
        [Test]
        public void TheDrives_AreAStorageSlot()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            StorageSlotDescriptor? found = SlotOf(m, ZXSpectrumMachine.DiskSlotId);
            Assert.That(found, Is.Not.Null);
            StorageSlotDescriptor slot = found!.Value;
            Assert.That(slot.MediaCategory, Is.EqualTo(MachineMediaType.Disks));
            Assert.That(slot.MaxUnits, Is.EqualTo(1), "a +3 out of its box has drive A: alone");
            Assert.That(slot.FileExtensions, Is.EqualTo(new[] { ".dsk" }));
            Assert.That(slot.LabelForUnit(0), Does.Contain("A:"));

            ZXSpectrumMachine two = new ZXSpectrumMachine("+3");
            two.ConfigureFromArgs(new[] { "--drive-b=true" });
            StorageSlotDescriptor both = SlotOf(two, ZXSpectrumMachine.DiskSlotId)!.Value;
            Assert.That(both.MaxUnits, Is.EqualTo(2));
            Assert.That(both.LabelForUnit(0), Does.Contain("A:"));
            Assert.That(both.LabelForUnit(1), Does.Contain("B:"));

            string good = Path.Combine(_folder, "good.dsk");
            File.WriteAllBytes(good, CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended: false));
            string other = Path.Combine(_folder, "other.dsk");
            File.WriteAllBytes(other, new byte[174848]);

            Assert.That(m.MediaProblem(ZXSpectrumMachine.DiskSlotId, 0, good), Is.Null);
            Assert.That(m.MediaProblem(ZXSpectrumMachine.DiskSlotId, 0, other), Does.Contain("MV - CPC"));
            Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, 0, other, false), Is.False);
            Assert.That(m.IsMounted(ZXSpectrumMachine.DiskSlotId, 0), Is.False);
            File.Delete(other);   // the refused file is not held open

            Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, 0, good, false), Is.True);
            Assert.That(m.IsMounted(ZXSpectrumMachine.DiskSlotId, 0), Is.True);
            Assert.That(m.IsDiskIn(0), Is.True);
            Assert.That(m.Unmount(ZXSpectrumMachine.DiskSlotId, 0), Is.True);
            Assert.That(m.IsMounted(ZXSpectrumMachine.DiskSlotId, 0), Is.False);
            File.Delete(good);   // the file is let go

            // An image that comes as bytes (a download, a file inside an archive) stays in memory.
            using (MemoryStream image = new MemoryStream(CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended: true)))
            {
                Assert.That(m.Mount(ZXSpectrumMachine.DiskSlotId, 0, image, "memory.dsk", false), Is.True);
            }
            Assert.That(m.IsMounted(ZXSpectrumMachine.DiskSlotId, 0), Is.True);
            Plus3Fdc.Start(m);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x00).Result[0] & 0x60, Is.EqualTo(0x20), "ready, not protected");
        }

        /// <summary>
        /// Drive B: is the second drive on the socket at the back, and it is there only with the setting
        /// <c>drive-b</c>. Without it the controller sees no drive on unit 1 (neither "ready" nor "write protected")
        /// and no disk goes in. With it the empty drive shows "write protected", which is how the ROM finds it, and a
        /// disk put in is ready at once. The setting taken back takes the drive away with its disk.
        /// </summary>
        [Test]
        public void TheSecondDrive_IsThereWithTheSetting()
        {
            string path = Path.Combine(_folder, "b.dsk");
            File.WriteAllBytes(path, Plus3TestDisks.WithAnErrorAndAnEmptyTrack(extended: true));

            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Plus3Fdc.Start(m);
            Assert.That(m.HasSecondDrive, Is.False);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x01).Result[0] & 0x60, Is.EqualTo(0x00), "no drive B:");
            Assert.That(m.MountDiskFile(1, path), Is.False, "no disk into a drive that is not there");
            Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, 1, path, false), Is.False);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x01).Result[0] & 0x60, Is.EqualTo(0x00), "still no drive B:");

            m.ConfigureFromArgs(new[] { "--drive-b=true" });
            Assert.That(m.HasSecondDrive, Is.True);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x01).Result[0] & 0x60, Is.EqualTo(0x40), "drive B: is there and empty");

            Assert.That(m.MountFile(ZXSpectrumMachine.DiskSlotId, 1, path, false), Is.True);
            Assert.That(m.IsMounted(ZXSpectrumMachine.DiskSlotId, 1), Is.True);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x01).Result[0] & 0x60, Is.EqualTo(0x20), "drive B: with a disk");
            Plus3Fdc.Answer read = Plus3Fdc.Command(m, null, 0x46, 0x01, 0, 0, 2, 2, 2, 0x2A, 0xFF);
            Assert.That(read.Data.Count, Is.EqualTo(512));
            Assert.That(read.Data[0], Is.EqualTo(0x02));

            m.EjectDisk(1);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x01).Result[0] & 0x60, Is.EqualTo(0x40), "empty again");

            // The setting taken back: the drive goes, and the disk in it is let go.
            Assert.That(m.MountDiskFile(1, path), Is.True);
            m.ConfigureFromArgs(new[] { "--drive-b=false" });
            Assert.That(m.HasSecondDrive, Is.False);
            Assert.That(Plus3Fdc.Command(m, null, 0x04, 0x01).Result[0] & 0x60, Is.EqualTo(0x00), "no drive B: again");
            Assert.That(SlotOf(m, ZXSpectrumMachine.DiskSlotId)!.Value.MaxUnits, Is.EqualTo(1));
            File.Delete(path);

            Assert.That(() => m.ConfigureFromArgs(new[] { "--drive-b=perhaps" }), Throws.ArgumentException);
        }

        /// <summary>
        /// The setting is one of the +3 alone: a yes or no on the page of the disks, off as the machine comes out of
        /// its box, and asking for a new start because +3DOS looks for the drive when the machine is switched on. On
        /// a machine without a disk controller the switch does nothing.
        /// </summary>
        [Test]
        public void TheSecondDriveSetting_IsDeclaredOnThePlus3Alone()
        {
            MachineOptionAttribute? option = OptionOf(typeof(ZXSpectrumPlus3Machine), ZXSpectrumMachine.SecondDriveOption);
            Assert.That(option, Is.Not.Null);
            Assert.That(option!.Kind, Is.EqualTo(MachineOptionKind.Bool));
            Assert.That(option.Default, Is.EqualTo("false"));
            Assert.That(option.RequiresReset, Is.True);
            Assert.That(option.Tab, Is.EqualTo(MachineOptionTab.Media));
            Assert.That(OptionOf(typeof(ZXSpectrumPlus2AMachine), ZXSpectrumMachine.SecondDriveOption), Is.Null);

            ZXSpectrumMachine plus2a = new ZXSpectrumMachine("+2a");
            plus2a.ConfigureFromArgs(new[] { "--drive-b=true" });
            Assert.That(plus2a.HasSecondDrive, Is.False);
        }

        /// <summary>
        /// A <c>.szx</c> file of a +3 says how many drives are connected: 1, or 2 with the setting (ZXSTPLUS3,
        /// "chNumDrives The number of drives connected. Either 1 or 2").
        /// </summary>
        /// <param name="secondDrive">
        /// Whether the setting is on.
        /// </param>
        /// <param name="drives">
        /// The number the file must have.
        /// </param>
        [TestCase(false, 1)]
        [TestCase(true, 2)]
        public void ASzxFile_SaysOneDriveOrTwo(bool secondDrive, int drives)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            if (secondDrive) m.ConfigureFromArgs(new[] { "--drive-b=true" });

            SpectrumSnapshot state = m.CaptureState();
            Assert.That(state.DiskDrives, Is.EqualTo(drives));
            byte[] file = SzxFile.Write(state);

            int block = IndexOf(file, "+3\0\0");
            Assert.That(block, Is.GreaterThan(0), "the block +3");
            Assert.That(file[block + 8], Is.EqualTo(drives), "chNumDrives");
        }

        /// <summary>
        /// The whole way with the ROMs: +3 BASIC formats a disk that was never formatted, saves a program on it and
        /// lists the disk; after a reset the program is loaded from the disk again and the disk is listed. Then the
        /// file the machine wrote is read back: every sector the controller hands out is, byte for byte, what the
        /// file has, and the file holds the saved program.
        /// </summary>
        /// <param name="extended">
        /// <c>true</c> for a file of the form "EXTENDED CPC DSK", <c>false</c> for "MV - CPC".
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        [Timeout(900_000)]
        public void WithItsRoms_Plus3BasicFormatsSavesAndLoads(bool extended)
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(NoRoms);

            string path = Path.Combine(_folder, "blank.dsk");
            byte[] blank = CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended);
            File.WriteAllBytes(path, blank);
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(m.MountDiskFile(0, path), Is.True);

            GoToPlus3Basic(m);

            // A disk that was never formatted: +3DOS finds no address mark and asks what to do. C is "Cancel".
            Plus3TestKeys.TypeLine(m, "cat");
            Assert.That(WaitForScreen(m, "missing address mark - Retry, Ignore or Cancel?"), Is.True, "+3DOS asks:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.C, sym: false);
            Assert.That(WaitForScreen(m, "0:1"), Is.True, "a report after Cancel:\n" + Screen(m));
            Assert.That(Screen(m), Does.Not.Contain("0 OK"));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            Plus3TestKeys.TypeLine(m, "format \"a:\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "FORMAT ends with 0 OK:\n" + Screen(m));

            // The first key after a report brings the editor back, and is not typed.
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            Plus3TestKeys.TypeLine(m, "10 rem hello");
            Plus3TestKeys.TypeLine(m, "save \"a:test\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "SAVE ends with 0 OK:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            m.Reset();
            GoToPlus3Basic(m);
            Plus3TestKeys.TypeLine(m, "load \"a:test\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "LOAD ends with 0 OK:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            Assert.That(Screen(m), Does.Contain("10 REM hello"), "the loaded program is in the editor");

            Plus3TestKeys.TypeLine(m, "cat");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "CAT ends with 0 OK:\n" + Screen(m));
            string catalogue = Screen(m);
            TestContext.Out.WriteLine(catalogue);
            Assert.That(catalogue, Does.Contain("TEST"));
            Assert.That(catalogue, Does.Contain("K free"));

            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            // The same disk put in write-protected: +3DOS refuses to save on it.
            m.EjectDisk(0);
            byte[] written = File.ReadAllBytes(path);
            Assert.That(m.MountDiskFile(0, path, writeProtected: true), Is.True);
            Plus3TestKeys.TypeLine(m, "save \"a:more\"");
            Assert.That(WaitForScreen(m, "Disk is write protected"), Is.True, "+3 BASIC says why:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            m.EjectDisk(0);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(written), "nothing was written on the protected disk");

            // The file the machine wrote.
            Assert.That(written.Length, Is.EqualTo(blank.Length), "the file has the size it had");
            CpcDiskImage disk = CpcDiskImage.TryOpen((byte[])written.Clone(), true, null)!;
            Assert.That(disk.IsExtended, Is.EqualTo(extended));
            for (int c = 0; c < 40; c++) Assert.That(disk.SectorCount(c, 0), Is.EqualTo(9), "track " + c);
            Assert.That(IndexOf(written, "PLUS3DOS"), Is.GreaterThan(0), "the header +3DOS puts before a file");
            Assert.That(IndexOf(written, "TEST       "), Is.GreaterThan(0), "the name in the directory");
            Assert.That(IndexOf(written, "hello\r"), Is.GreaterThan(0), "the line of the program");

            // Read back through the controller of a second machine, from a write-protected copy.
            string copy = Path.Combine(_folder, "copy.dsk");
            File.Copy(path, copy);
            ZXSpectrumMachine reader = new ZXSpectrumMachine("+3");
            Assert.That(reader.MountDiskFile(0, copy, writeProtected: true), Is.True);
            Plus3Fdc.Start(reader);
            byte[] sector = new byte[512];
            for (int c = 0; c < 40; c++)
            {
                if (c > 0) Plus3Fdc.Seek(reader, c);
                for (int s = 0; s < 9; s++)
                {
                    FloppySectorId id = disk.SectorId(c, 0, s);
                    Plus3Fdc.Answer read = Plus3Fdc.Command(reader, null, 0x46, 0x00, id.Cylinder, id.Head, id.Sector, id.SizeCode, id.Sector, 0x2A, 0xFF);
                    Assert.That(disk.ReadSector(c, 0, s, sector), Is.EqualTo(512));
                    Assert.That(read.Data.ToArray(), Is.EqualTo(sector), "track " + c + " sector " + id.Sector);
                }
            }
            reader.EjectDisk(0);
            Assert.That(File.ReadAllBytes(copy), Is.EqualTo(written), "reading changes nothing");
        }

        /// <summary>
        /// "Loader" of the menu starts a disk: it runs the BASIC program called DISK ("the opening menu's Loader
        /// option first looks for a file called * and the one called DISK before trying to load the first file from
        /// tape", "ZX Spectrum +3" manual, chapter 8, part 26).
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void WithItsRoms_LoaderOfTheMenuStartsTheDisk()
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(NoRoms);

            string path = Path.Combine(_folder, "game.dsk");
            File.WriteAllBytes(path, CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended: false));
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            Assert.That(m.MountDiskFile(0, path), Is.True);

            GoToPlus3Basic(m);
            Plus3TestKeys.TypeLine(m, "format \"a:\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "FORMAT ends with 0 OK:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            Plus3TestKeys.TypeLine(m, "10 print \"started from disk\"");
            Plus3TestKeys.TypeLine(m, "save \"a:disk\" line 10");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "SAVE ends with 0 OK:\n" + Screen(m));

            ResetToTheMenu(m);
            Assert.That(Screen(m), Does.Contain("Loader"));
            Assert.That(Screen(m), Does.Not.Contain("started from disk"));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);   // the first line of the menu

            Assert.That(WaitForScreen(m, "started from disk"), Is.True, "the program on the disk runs:\n" + Screen(m));
        }

        /// <summary>
        /// With the setting <c>drive-b</c> +3DOS finds the second drive when the machine starts, with no disk in it:
        /// the line under the menu names drive B:. A disk put into it afterwards is used without a reset: +3 BASIC
        /// formats it, saves a program on it, and <c>CAT "B:"</c> lists the file.
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void WithItsRoms_TheSecondDrive_IsFoundAndUsedWithoutAReset()
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            m.ConfigureFromArgs(new[] { "--drive-b=true" });
            GoToPlus3Basic(m, "Drives A:, B: and M: available.");

            string path = Path.Combine(_folder, "b.dsk");
            File.WriteAllBytes(path, CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended: false));
            Assert.That(m.MountDiskFile(1, path), Is.True);

            Plus3TestKeys.TypeLine(m, "format \"b:\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "FORMAT ends with 0 OK:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            Plus3TestKeys.TypeLine(m, "10 rem second");
            Plus3TestKeys.TypeLine(m, "save \"b:test\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "SAVE ends with 0 OK:\n" + Screen(m));
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            Plus3TestKeys.TypeLine(m, "cat \"b:\"");
            Assert.That(WaitForScreen(m, "0 OK"), Is.True, "CAT ends with 0 OK:\n" + Screen(m));
            TestContext.Out.WriteLine(Screen(m));
            Assert.That(ScreenText(m), Does.Contain("TEST"));
            Assert.That(ScreenText(m), Does.Contain("K free"));

            // The file of drive B: holds it; drive A: was empty all the time.
            m.EjectDisk(1);
            Assert.That(IndexOf(File.ReadAllBytes(path), "TEST       "), Is.GreaterThan(0), "the name in the directory of the disk in B:");
        }

        /// <summary>
        /// Without the setting +3DOS finds one drive, and says what it does with drive B: in its own words: "Please put
        /// the disk for B: into the drive then press any key" (read from the screen with the ROMs in this machine).
        /// </summary>
        [Test]
        [Timeout(900_000)]
        public void WithItsRoms_WithoutTheSecondDrive_Plus3DosSaysSo()
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            GoToPlus3Basic(m, "Drives A: and M: available.");

            // With one drive +3DOS puts B: on the drive in the case and asks for the other disk.
            Plus3TestKeys.TypeLine(m, "cat \"b:\"");
            Assert.That(WaitForScreen(m, "Please put the disk for B: into the drive then press any key"), Is.True, "what +3DOS says:\n" + Screen(m));
        }

        // ── Private methods ──────────────────────────────────────────────────────

        // A reset, and on until the menu is drawn with the line under it that names the drives.
        private static void ResetToTheMenu(ZXSpectrumMachine m)
        {
            m.Reset();

            // The screen of before the reset stays until the ROM clears it.
            for (int i = 0; i < 600 && ScreenText(m).Contains("available."); i++) m.Run(100_000);
            Assert.That(WaitForScreen(m, "available."), Is.True, "the line that names the drives:\n" + Screen(m));
            Assert.That(WaitForScreen(m, "48 BASIC"), Is.True, "the menu, to its last line:\n" + Screen(m));
            ZXTestKeys.RunFrames(m, 10);
        }

        // From a reset to the editor of +3 BASIC: the second line of the menu (cursor down is CAPS SHIFT and 6). When a
        // text is given, the line under the menu must have it.
        internal static void GoToPlus3Basic(ZXSpectrumMachine m, string? menuLine = null)
        {
            ResetToTheMenu(m);
            if (menuLine != null) Assert.That(ScreenText(m), Does.Contain(menuLine));
            ZXTestKeys.CapsKey(m, HostKey.D6);
            ZXTestKeys.Key(m, HostKey.Return, sym: false);

            // The menu goes away and the editor draws its bar at the bottom.
            for (int i = 0; i < 600 && ScreenText(m).Contains("Loader"); i++) m.Run(100_000);
            Assert.That(WaitForScreen(m, "+3 BASIC"), Is.True, "the editor of +3 BASIC:\n" + Screen(m));
            ZXTestKeys.RunFrames(m, 25);
        }

        internal static string Screen(ZXSpectrumMachine m) => string.Join("\n", m.ReadScreenText());

        // The screen as one line of text, each row without the spaces at its end: a message that goes over two rows
        // reads as one sentence.
        private static string ScreenText(ZXSpectrumMachine m)
        {
            string[] rows = m.ReadScreenText();
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < rows.Length; i++)
            {
                string row = rows[i].TrimEnd();
                if (row.Length == 0) continue;
                if (text.Length > 0) text.Append(' ');
                text.Append(row);
            }
            return text.ToString();
        }

        // Runs until the screen shows a text; gives up after 60 million instructions, more than a minute of the
        // machine's time. The longest thing waited for, the format of a whole disk, takes under 20 seconds of it.
        internal static bool WaitForScreen(ZXSpectrumMachine m, string text)
        {
            for (int i = 0; i < 600; i++)
            {
                if (ScreenText(m).Contains(text)) return true;
                m.Run(100_000);
            }
            return false;
        }

        private static StorageSlotDescriptor? SlotOf(ZXSpectrumMachine m, string id)
        {
            IReadOnlyList<StorageSlotDescriptor> slots = m.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == id) return slots[i];
            }
            return null;
        }

        // The setting of a machine class with a name, as the host reads it; null when the class has none.
        private static MachineOptionAttribute? OptionOf(Type machine, string name)
        {
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machine);
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == name) return options[i];
            }
            return null;
        }

        private static bool HasDiskFolder(Type machine)
        {
            MediaDirectoryAttribute[] folders = MediaDirectoryAttribute.ForMachine(machine);
            for (int i = 0; i < folders.Length; i++)
            {
                if (folders[i].MediaType == MachineMediaType.Disks) return true;
            }
            return false;
        }

        // Reads a file another part of the program holds open.
        private static byte[] ReadShared(string path)
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] data = new byte[file.Length];
            file.ReadExactly(data);
            return data;
        }

        internal static int IndexOf(byte[] data, string text)
        {
            for (int i = 0; i + text.Length <= data.Length; i++)
            {
                int j = 0;
                while (j < text.Length && data[i + j] == (byte)text[j]) j++;
                if (j == text.Length) return i;
            }
            return -1;
        }
    }

    // Disk images the tests make.
    internal static class Plus3TestDisks
    {
        // A disk of one side with three tracks of nine sectors of 512 bytes, in the file form asked for. Each sector
        // starts with its sector number and counts up. On track 0, sector 3 has a checksum error in its data (status
        // register 1 bit 5 and status register 2 bit 5 in the sector information list, bytes 4 and 5 of the entry) and
        // sector 4 has the deleted data mark (status register 2 bit 6). Track 1 was never formatted: in the form
        // "MV - CPC" its block lists no sector; in the form "EXTENDED CPC DSK" its size in the table at 34h is 0 and
        // it has no block in the file.
        public static byte[] WithAnErrorAndAnEmptyTrack(bool extended)
        {
            const int Room = 256 + (9 * 512);
            byte[] file = CpcDiskImage.NewUnformatted(3, 1, 9, 2, extended);
            CpcDiskImage disk = CpcDiskImage.TryOpen(file, false, null)!;
            byte[] data = new byte[512];
            for (int track = 0; track < 3; track += 2)
            {
                FloppySectorId[] ids = new FloppySectorId[9];
                for (int s = 0; s < 9; s++) ids[s] = new FloppySectorId((byte)track, 0, (byte)(s + 1), 2, 0, 0, 512);
                if (!disk.FormatTrack(track, 0, ids, 9, 0x52, 0xE5)) throw new InvalidOperationException("the track was not formatted");
                for (int s = 0; s < 9; s++)
                {
                    for (int i = 0; i < data.Length; i++) data[i] = (byte)(s + 1 + i);
                    if (!disk.WriteSector(track, 0, s, data, 512, false)) throw new InvalidOperationException("the sector was not written");
                }
            }

            int list = 256 + 0x18;
            file[list + (2 * 8) + 4] = 0x20;
            file[list + (2 * 8) + 5] = 0x20;
            file[list + (3 * 8) + 5] = 0x40;
            if (!extended) return file;

            // Take the block of track 1 out of the file and say so in the table of sizes.
            byte[] cut = new byte[file.Length - Room];
            Array.Copy(file, 0, cut, 0, 256 + Room);
            Array.Copy(file, 256 + (2 * Room), cut, 256 + Room, Room);
            cut[0x34 + 1] = 0;
            return cut;
        }
    }

    // The disk controller of a +3 as a program sees it: through ports $2FFD and $3FFD on the bus of the machine,
    // with the chips run by the scheduler between the looks at the status port. The processor is not run.
    internal static class Plus3Fdc
    {
        private const ushort StatusPort = 0x2FFD;
        private const ushort DataPort = 0x3FFD;
        private const byte RQM = 0x80;
        private const byte DIO = 0x40;
        private const byte EXM = 0x20;
        private const byte CB = 0x10;

        // T-states between two looks at the status port: 20 of them are under 6 microseconds, and a byte of the disk
        // lasts 32.
        private const int Step = 20;

        // SPECIFY with the values the ROM of the +3 gives (AFh, 03h: bit 0 of the second byte is the non-DMA mode),
        // and the motor on.
        public static void Start(ZXSpectrumMachine m)
        {
            m.Bus.WriteIO(0x1FFD, 0x0C);
            Command(m, null, 0x03, 0xAF, 0x03);
        }

        // SEEK, then SENSE INTERRUPT STATUS until the seek has ended.
        public static void Seek(ZXSpectrumMachine m, int cylinder)
        {
            Command(m, null, 0x0F, 0x00, (byte)cylinder);
            for (int i = 0; i < 200_000; i++)
            {
                m.DeviceScheduler!.ProcessTicks(Step * 10);
                Answer sense = Command(m, null, 0x08);
                if (sense.Result.Count == 2 && (sense.Result[0] & 0x20) != 0)
                {
                    Assert.That(sense.Result[1], Is.EqualTo(cylinder), "the cylinder after the seek");
                    return;
                }
            }
            Assert.Fail("the seek did not end");
        }

        // Gives the controller a command, moves the bytes of its execution phase and reads its result.
        public static Answer Command(ZXSpectrumMachine m, byte[]? toDisk, params byte[] command)
        {
            for (int i = 0; i < command.Length; i++)
            {
                Assert.That(m.Bus.ReadIO(StatusPort) & (RQM | DIO), Is.EqualTo(RQM), "the controller takes command byte " + i);
                m.Bus.WriteIO(DataPort, command[i]);
            }

            Answer answer = new Answer();

            // Three turns of the disk at most: 600 milliseconds, 3.5469 million T-states a second.
            for (int i = 0; i < 2_200_000 / Step; i++)
            {
                byte status = m.Bus.ReadIO(StatusPort);
                if ((status & (RQM | EXM)) == (RQM | EXM))
                {
                    if ((status & DIO) != 0) answer.Data.Add(m.Bus.ReadIO(DataPort));
                    else m.Bus.WriteIO(DataPort, toDisk![answer.Written++]);
                    continue;
                }
                if ((status & RQM) != 0 && (status & EXM) == 0) break;
                m.DeviceScheduler!.ProcessTicks(Step);
            }

            while ((m.Bus.ReadIO(StatusPort) & (RQM | DIO | CB)) == (RQM | DIO | CB) && answer.Result.Count < 8)
                answer.Result.Add(m.Bus.ReadIO(DataPort));
            return answer;
        }

        // What one command did.
        public sealed class Answer
        {
            public List<byte> Data { get; } = new List<byte>();

            public List<byte> Result { get; } = new List<byte>();

            public int Written { get; set; }
        }
    }

    // Typing on the keyboard of a +3 in +3 BASIC, where every letter is typed by itself.
    internal static class Plus3TestKeys
    {
        // Types a line and presses ENTER. Letters, digits, the space, the double quote (SYMBOL SHIFT and P), the
        // colon (SYMBOL SHIFT and Z) and the comma (SYMBOL SHIFT and N).
        public static void TypeLine(ZXSpectrumMachine m, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= 'a' && c <= 'z') ZXTestKeys.Key(m, HostKey.A + (c - 'a'), sym: false);
                else if (c >= '0' && c <= '9') ZXTestKeys.Key(m, HostKey.D0 + (c - '0'), sym: false);
                else if (c == ' ') ZXTestKeys.Key(m, HostKey.Space, sym: false);
                else if (c == '"') ZXTestKeys.Key(m, HostKey.P, sym: true);
                else if (c == ':') ZXTestKeys.Key(m, HostKey.Z, sym: true);
                else if (c == ',') ZXTestKeys.Key(m, HostKey.N, sym: true);
                else throw new ArgumentException("no key for '" + c + "'");
            }
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
        }
    }
}
