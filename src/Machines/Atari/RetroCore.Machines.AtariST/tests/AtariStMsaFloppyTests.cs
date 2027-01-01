//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Floppies in the packed <c>.msa</c> form, and floppies the drive cannot take: the user gets the
    /// disk, or a reason and an empty drive.
    /// </summary>
    /// <remarks>
    /// The files are made here, byte by byte: five words, high byte first (0E0Fh, sectors per track,
    /// sides less one, first track, last track), then each track with its length before it. A track
    /// shorter than its sectors is packed: E5h, the byte, and a word with how often it comes.
    /// </remarks>
    [TestFixture]
    public sealed class AtariStMsaFloppyTests
    {
        private const int Tracks = 80;
        private const int Sides = 2;
        private const int SectorsPerTrack = 9;
        private const int TrackBytes = SectorsPerTrack * 512;

        private string _folder = string.Empty;
        private AtariSTMachine? _machine;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "AtariStMsa-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>The disks come out first: Windows does not delete a file that is still in a drive.</summary>
        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
            {
                _machine.Unmount("floppy0", 0);
                _machine.Unmount("floppy0", 1);
                _machine = null;
            }
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>Makes the machine of this test and remembers it for <see cref="TearDown"/>.</summary>
        private AtariSTMachine NewMachine()
        {
            AtariSTMachine machine = new AtariSTMachine();
            _machine = machine;
            return machine;
        }

        [TestCase(0, "floppy0")]
        [TestCase(1, "floppy1")]
        public void MsaDisk_IsUnpackedIntoTheDrive(int unit, string driveController)
        {
            string path = Save("game.msa", MsaFile());
            AtariSTMachine machine = NewMachine();

            Assert.That(machine.MediaProblem("floppy0", unit, path), Is.Null);
            Assert.That(machine.MountFile("floppy0", unit, path, readOnly: false), Is.True);

            Assert.That(machine.IsMounted("floppy0", unit), Is.True);
            Assert.That(machine.GetMountInfo("floppy0", unit)!.Value.Name, Is.EqualTo("game.msa"));
            byte[] first = machine.StorageManager.ReadBlock(driveController, 0, 0, TrackBytes);
            Assert.That(first, Is.EqualTo(FirstTrack()), "the first track, stored as it is");
            byte[] last = machine.StorageManager.ReadBlock(driveController, 0, (Tracks * Sides - 1) * TrackBytes, TrackBytes);
            Assert.That(last, Has.All.EqualTo((byte)(Tracks * Sides - 1)), "the last track, packed");
        }

        [Test]
        public void MsaDisk_CutOff_IsRefusedWithAReason_AndTheOldDiskStays()
        {
            byte[] file = MsaFile();
            string good = Save("good.msa", file);
            string bad = Save("bad.msa", file.AsSpan(0, file.Length - 3).ToArray());
            AtariSTMachine machine = NewMachine();
            Assert.That(machine.MountFile("floppy0", 0, good, readOnly: false), Is.True);

            Assert.That(machine.MountFile("floppy0", 0, bad, readOnly: false), Is.False);

            Assert.That(machine.MediaProblem("floppy0", 0, bad), Does.Contain("cut off"));
            Assert.That(machine.GetMountInfo("floppy0", 0)!.Value.Name, Is.EqualTo("good.msa"));
        }

        [Test]
        public void MsaDisk_ThatIsAPartOfADisk_OrNoMsaAtAll_IsRefusedWithAReason()
        {
            byte[] part = MsaFile();
            part[7] = 1; // the first track
            AtariSTMachine machine = NewMachine();
            string partPath = Save("part.msa", part);
            string otherPath = Save("other.msa", new byte[5000]);

            Assert.That(machine.MountFile("floppy0", 0, partPath, readOnly: false), Is.False);
            Assert.That(machine.MediaProblem("floppy0", 0, partPath), Does.Contain("a part of a disk"));
            Assert.That(machine.MountFile("floppy0", 0, otherPath, readOnly: false), Is.False);
            Assert.That(machine.MediaProblem("floppy0", 0, otherPath), Does.Contain("not an .msa"));
            Assert.That(machine.IsMounted("floppy0", 0), Is.False);
        }

        [Test]
        public void ImageOfNoKnownSize_LeavesTheDriveEmpty_AndSaysSo()
        {
            string path = Save("odd.st", new byte[5000]);
            AtariSTMachine machine = NewMachine();

            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: false), Is.False);

            Assert.That(machine.IsMounted("floppy0", 0), Is.False, "a refused image must not look mounted");
        }

        /// <summary>
        /// A sector written the way TOS does it, through the DMA chip's registers at $FF8604-$FF860D with the
        /// drive and side chosen at the sound chip, is in the image file.
        /// </summary>
        [TestCase("work.st")]
        [TestCase("work.msa")]
        public void SectorWrittenThroughTheDmaChip_IsInTheFile(string name)
        {
            uint buffer = 0x20000;
            const int track = 40;
            const int sector = 3;
            byte[] sectors = Sectors();
            string path = Save(name, name.EndsWith(".msa") ? MsaFile() : sectors);
            AtariSTMachine machine = NewMachine();
            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: false), Is.True);

            for (int i = 0; i < 512; i++)
            {
                byte value = (byte)(i * 13 + (i >> 8));
                Put(machine, buffer + (uint)i, value);
                Assert.That(((SystemBus.SystemBus)machine.Bus).ReadPhysical(buffer + (uint)i, (int)AtariSTSpace.Physical), Is.EqualTo(value), "the RAM answers");
                sectors[(track * Sides + 1) * TrackBytes + (sector - 1) * 512 + i] = value;
            }

            // Port A of the sound chip: drive A (bit 1 low), side 1 (bit 0 low).
            Put(machine, 0xFF8800, 7);
            Put(machine, 0xFF8802, 0xC0);
            Put(machine, 0xFF8800, 14);
            Put(machine, 0xFF8802, 0x04);

            DmaWord(machine, 0xFF8606, 0x086);
            DmaWord(machine, 0xFF8604, track);
            DmaWord(machine, 0xFF8606, 0x080);
            DmaWord(machine, 0xFF8604, 0x10); // Seek
            Put(machine, 0xFF860D, (byte)buffer);
            Put(machine, 0xFF860B, (byte)(buffer >> 8));
            Put(machine, 0xFF8609, (byte)(buffer >> 16));
            DmaWord(machine, 0xFF8606, 0x090); // the direction bit goes over and back: the FIFO is empty
            DmaWord(machine, 0xFF8606, 0x190);
            DmaWord(machine, 0xFF8604, 1);     // one sector
            DmaWord(machine, 0xFF8606, 0x184);
            DmaWord(machine, 0xFF8604, sector);
            DmaWord(machine, 0xFF8606, 0x180);
            // Status of the DMA chip ($FF8606 read; Concise Atari ST 68000 Programmer's Reference Guide,
            // page B.3): bit 0 is 1 without an error, bit 1 is 1 while sectors are still to be moved,
            // bit 2 is 1 while the controller asks for a byte.
            Assert.That(machine.DMA.ReadStatus() & 0x07, Is.EqualTo(0x03), "one sector to move, nothing asked for yet");
            DmaWord(machine, 0xFF8604, 0xA0);  // Write Sector

            Assert.That(ReadDisk(path), Is.EqualTo(sectors));
            Assert.That(machine.DMA.ReadStatus() & 0x07, Is.EqualTo(0x01), "the sector is moved and the controller asks no more");
        }

        // Past the processor's address translation, as the DMA chip itself reads the RAM.
        private static void Put(AtariSTMachine machine, uint address, byte value)
            => ((SystemBus.SystemBus)machine.Bus).WritePhysical(address, (int)AtariSTSpace.Physical, value);

        private static void DmaWord(AtariSTMachine machine, uint address, int value)
        {
            Put(machine, address, (byte)(value >> 8));
            Put(machine, address + 1, (byte)value);
        }

        /// <summary>What a program writes is in the file at once, and in the disk when it is put in again.</summary>
        [TestCase("work.st")]
        [TestCase("work.msa")]
        public void WhatTheGuestWrites_IsInTheFile(string name)
        {
            byte[] sectors = Sectors();
            string path = Save(name, name.EndsWith(".msa") ? MsaFile() : sectors);
            byte[] sector = new byte[512];
            Array.Fill(sector, (byte)0xE5);
            sector[1] = 0x11;
            // Two in tracks that were packed, one across the end of a track.
            long[] places = { 40 * TrackBytes + 512, (Tracks * Sides - 1) * TrackBytes, 3 * TrackBytes - 256 };

            AtariSTMachine machine = NewMachine();
            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: false), Is.True);
            for (int i = 0; i < places.Length; i++)
            {
                machine.StorageManager.WriteBlock("floppy0", 0, places[i], sector);
                sector.CopyTo(sectors, places[i]);
                Assert.That(ReadDisk(path), Is.EqualTo(sectors), "after write " + i + ", with the disk still in the drive");
            }

            // The same file into the same drive, and out.
            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: false), Is.True);
            Assert.That(machine.Unmount("floppy0", 0), Is.True);
            Assert.That(ReadDisk(path), Is.EqualTo(sectors));
        }

        [TestCase("work.st")]
        [TestCase("work.msa")]
        public void DiskThatIsReadOnly_IsWriteProtected_AndTheUserIsTold(string name)
        {
            byte[] file = name.EndsWith(".msa") ? MsaFile() : Sectors();
            string path = Save(name, file);
            AtariSTMachine machine = NewMachine();

            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: true), Is.True);
            Assert.That(machine.StorageManager.GetDeviceInfo("floppy0", 0)!.IsReadOnly, Is.True, "mounted read-only");
            Assert.That(machine.MountNote("floppy0", 0), Is.Null, "the user asked for it");

            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                Assert.That(machine.MountFile("floppy0", 0, path, readOnly: false), Is.True);
                Assert.That(machine.StorageManager.GetDeviceInfo("floppy0", 0)!.IsReadOnly, Is.True, "the file is marked read-only");
                Assert.That(machine.MountNote("floppy0", 0), Does.Contain("write-protected"));
            }
            finally
            {
                machine.Unmount("floppy0", 0);
                File.SetAttributes(path, FileAttributes.Normal);
            }
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(file));
        }

        [TestCase("work.st")]
        [TestCase("work.msa")]
        public void OneDiskInBothDrives_IsRefusedWithAReason(string name)
        {
            string path = Save(name, name.EndsWith(".msa") ? MsaFile() : Sectors());
            AtariSTMachine machine = NewMachine();
            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: false), Is.True);

            Assert.That(machine.MountFile("floppy0", 1, path, readOnly: false), Is.False);

            Assert.That(machine.MediaProblem("floppy0", 1, path), Does.Contain("already open for writing"));
            Assert.That(machine.IsMounted("floppy0", 1), Is.False);
        }

        // The sectors in a file, read here and not by the program: an .msa file whose tracks are all
        // stored as they are, or the file itself.
        private static byte[] ReadDisk(string path)
        {
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] file = new byte[stream.Length];
            stream.ReadExactly(file);
            if (!path.EndsWith(".msa")) return file;
            Assert.That(file.AsSpan(0, 10).ToArray(), Is.EqualTo(MsaFile().AsSpan(0, 10).ToArray()), "the header");
            byte[] sectors = new byte[Tracks * Sides * TrackBytes];
            int at = 10;
            for (int track = 0; track < Tracks * Sides; track++)
            {
                Assert.That((file[at] << 8) | file[at + 1], Is.EqualTo(TrackBytes), "track " + track);
                Array.Copy(file, at + 2, sectors, track * TrackBytes, TrackBytes);
                at += 2 + TrackBytes;
            }
            Assert.That(file.Length, Is.EqualTo(at), "nothing after the last track");
            return sectors;
        }

        // The sectors of the disk in MsaFile.
        private static byte[] Sectors()
        {
            byte[] sectors = new byte[Tracks * Sides * TrackBytes];
            FirstTrack().CopyTo(sectors, 0);
            for (int track = 1; track < Tracks * Sides; track++) Array.Fill(sectors, (byte)track, track * TrackBytes, TrackBytes);
            return sectors;
        }

        private string Save(string name, byte[] bytes)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        // A boot sector that gives the shape of the disk (sectors at 13h, sectors per track at 18h,
        // sides at 1Ah, low byte first), and after it bytes that differ.
        private static byte[] FirstTrack()
        {
            byte[] track = new byte[TrackBytes];
            for (int i = 512; i < track.Length; i++) track[i] = (byte)(i * 7);
            int sectors = Tracks * Sides * SectorsPerTrack;
            track[0x13] = (byte)sectors;
            track[0x14] = (byte)(sectors >> 8);
            track[0x18] = SectorsPerTrack;
            track[0x1A] = Sides;
            return track;
        }

        // The first track as it is, every other one packed: the number of the track all over.
        private static byte[] MsaFile()
        {
            using MemoryStream file = new MemoryStream();
            Word(file, 0x0E0F);
            Word(file, SectorsPerTrack);
            Word(file, Sides - 1);
            Word(file, 0);
            Word(file, Tracks - 1);
            Word(file, TrackBytes);
            file.Write(FirstTrack());
            for (int track = 1; track < Tracks * Sides; track++)
            {
                Word(file, 4);
                file.WriteByte(0xE5);
                file.WriteByte((byte)track);
                Word(file, TrackBytes);
            }
            return file.ToArray();
        }

        private static void Word(Stream file, int value)
        {
            file.WriteByte((byte)(value >> 8));
            file.WriteByte((byte)value);
        }
    }
}
