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

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Writing to a floppy, and the second drive. A 6502 program does the writing with the instructions and the
    /// exact times of DOS 3.3: a byte every 32 cycles, a sync byte every 40 (Sather, "Understanding the Apple II",
    /// chapter 9, "The WRITE Sequence").
    /// </summary>
    [TestFixture]
    public class AppleIIDiskWriteTests
    {
        private const uint Slot6 = 0xC0E0;
        private const ushort Program = 0x0840, Buffer = 0x0A00, Done = 0x07FF;
        private const byte Finished = 1, Protected = 2;

        private string _folder = null!;

        [SetUp]
        public void MakeFolder() => _folder = Directory.CreateTempSubdirectory("retrocore-apple2-").FullName;

        [TearDown]
        public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

        // A machine with a file in drive 1.
        private static AppleIIMachine With(string path, bool readOnly = false)
        {
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            if (!machine.Storage.MountFile("disk", 0, path, readOnly))
            {
                Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom("3410027A.bin and 3410028A.bin")));
            }
            return machine;
        }

        private string NewFile(string name, byte[] content)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, content);
            return path;
        }

        private static byte[] Sectors(byte first)
        {
            byte[] disk = new byte[DiskIIGcr.DiskImageSize];
            for (int i = 0; i < disk.Length; i++) disk[i] = (byte)(first + i / DiskIIGcr.SectorSize);
            return disk;
        }

        private static byte[] NewSector()
        {
            byte[] sector = new byte[DiskIIGcr.SectorSize];
            for (int i = 0; i < sector.Length; i++) sector[i] = (byte)(i * 5 + 3);
            return sector;
        }

        // Moves the head from an even half track to the next one, as DOS does.
        private static void HalfTracksUp(AppleIIMachine machine, int count)
        {
            machine.Bus.ReadMemory(Slot6 + 9);
            for (int i = 1; i <= count; i++)
            {
                uint magnet = (uint)(i & 3);
                machine.Bus.ReadMemory(Slot6 + 2 * magnet + 1);
                machine.Bus.ReadMemory(Slot6 + 2 * ((magnet + 3) & 3));
            }
            machine.Bus.ReadMemory(Slot6 + 2 * (uint)(count & 3));
        }

        // Finds a sector on the track under the head and writes a new data field after its address field, or
        // writes at once when no sector is asked for. Returns what the program put in Done.
        private static byte WriteDataField(AppleIIMachine machine, int drive, int sector, byte[] data)
        {
            byte[] ram = machine.Memory.MainRam;
            byte[] field = new byte[DiskIIGcr.SectorSize + 87];
            DiskIIGcr.EncodeSector(data, field);
            List<byte> stream = new List<byte> { 0xD5, 0xAA, 0xAD };
            stream.AddRange(field);
            stream.AddRange(new byte[] { 0xDE, 0xAA, 0xEB, 0xFF, 0xFF, 0 });
            stream.CopyTo(ram, Buffer);
            ram[Done] = 0;
            ram[6] = Buffer & 0xFF;
            ram[7] = Buffer >> 8;

            List<byte> p = new List<byte>();
            void Add(params byte[] bytes) => p.AddRange(bytes);
            void Card(byte opcode, byte register) => Add(opcode, (byte)(0x80 + register), 0xC0);
            const byte LdaX = 0xBD, StaX = 0x9D, OraX = 0x1D, Nop = 0xEA;

            Add(0xA2, 0x60);                                // LDX #$60
            Card(LdaX, 9);
            Card(LdaX, (byte)(10 + drive));
            Card(LdaX, 14);
            if (sector >= 0)
            {
                int find = p.Count;
                void Read()
                {
                    Card(LdaX, 12);
                    Add(0x10, 0xFB, Nop, Nop);              // BPL to the LDA; not at once again, the byte still stands there
                }
                void Want(byte value)
                {
                    Read();
                    Add(0xC9, value, 0xD0, (byte)(find - (p.Count + 4)));   // CMP #value, BNE find
                }
                Want(0xD5); Want(0xAA); Want(0x96);
                for (int i = 0; i < 4; i++) Read();
                DiskIIGcr.Encode44((byte)sector, out byte high, out byte low);
                Want(high); Want(low);
                for (int i = 0; i < 5; i++) Read();
            }

            Card(LdaX, 13);                                 // is the disk protected?
            Card(LdaX, 14);
            Add(0x10, 0x05);                                // BPL over the next two
            Add(0xA9, Protected);
            int toEnd = p.Count + 1;
            Add(0x4C, 0, 0);                                // JMP to the end

            Add(0xA0, 0x00, 0xA9, 0xFF);                    // LDY #0, LDA #$FF
            Card(StaX, 15);
            for (int sync = 0; sync < 5; sync++)
            {
                Card(OraX, 12);                             // 4
                for (int i = 0; i < 13; i++) Add(Nop);      // 26
                Add(0xA5, 0x00, 0xA9, 0xFF);                // LDA $00, LDA #$FF: 5, so 40 with the STA
                Card(StaX, 13);                             // 5
            }
            Card(OraX, 12);
            for (int i = 0; i < 12; i++) Add(Nop);          // 40 with the LDA, the BEQ and the STA of the loop

            int loop = Program + p.Count;
            Add(0xB1, 0x06, 0xF0, 0x17);                    // LDA (6),Y, BEQ out
            Card(StaX, 13);
            Card(OraX, 12);
            Add(0xC8, 0xD0, 0x07);                          // INY, BNE
            Add(0xE6, 0x07, Nop, Nop, 0x4C, (byte)loop, (byte)(loop >> 8));     // INC 7
            Add(Nop, Nop, Nop, Nop, 0x4C, (byte)loop, (byte)(loop >> 8));
            Card(LdaX, 14);                                 // out: read mode
            Card(LdaX, 12);
            Add(0xA9, Finished);
            int end = Program + p.Count;
            p[toEnd] = (byte)end;
            p[toEnd + 1] = (byte)(end >> 8);
            Add(0x8D, Done & 0xFF, Done >> 8);
            Card(LdaX, 14);
            Card(LdaX, 8);
            int stay = Program + p.Count;
            Add(0x4C, (byte)stay, (byte)(stay >> 8));
            Assert.That(p.Count, Is.LessThan(Buffer - Program));
            Assert.That(loop >> 8, Is.EqualTo((loop + 0x1C) >> 8), "a branch over a page would take a cycle more");

            p.CopyTo(ram, Program);
            machine.MOS6502.Registers.State.PC = Program;
            machine.Run(300_000);
            return ram[Done];
        }

        /// <summary>A sector that a program writes is in the file at once, and nothing else there changes.</summary>
        [TestCase("disk.dsk")]
        [TestCase("disk.po")]
        public void AWrittenSector_IsInTheFile(string name)
        {
            byte[] before = Sectors(1);
            string path = NewFile(name, before);
            AppleIIMachine machine = With(path);
            HalfTracksUp(machine, 2 * 5);

            Assert.That(WriteDataField(machine, 0, 7, NewSector()), Is.EqualTo(Finished));

            int[] interleave = name.EndsWith(".po") ? DiskIIGcr.ProdosInterleave : DiskIIGcr.Dos33Interleave;
            NewSector().CopyTo(before, (5 * 16 + interleave[7]) * DiskIIGcr.SectorSize);
            machine.Storage.Unmount("disk", 0);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        /// <summary>A <c>.woz</c> file gets the bits of the track and the right checksum.</summary>
        [Test]
        public void AWrittenSector_IsInTheWozFile()
        {
            byte[] file = DiskIIWozTests.DiskToWoz(Sectors(1), writeProtected: false);
            string path = NewFile("disk.woz", file);
            AppleIIMachine machine = With(path);

            Assert.That(WriteDataField(machine, 0, 7, NewSector()), Is.EqualTo(Finished));

            machine.Storage.Unmount("disk", 0);
            WozImage disk = WozImage.Parse(File.ReadAllBytes(path));    // refuses a wrong checksum
            byte[] sectors = new byte[DiskIIGcr.TrackImageSize];
            Assert.That(DiskIIGcr.DecodeTrack(disk, disk.TrackAt(0), 0, sectors), Is.EqualTo(0xFFFF), "all 16 sectors");
            Assert.That(sectors.AsSpan(7 * DiskIIGcr.SectorSize, DiskIIGcr.SectorSize).ToArray(), Is.EqualTo(NewSector()));
        }

        /// <summary>A write protected disk says so to the program, and its file is not touched.</summary>
        [Test]
        public void AWriteProtectedDisk_SaysSo()
        {
            byte[] before = Sectors(1);
            string path = NewFile("disk.dsk", before);
            AppleIIMachine machine = With(path, readOnly: true);

            Assert.That(WriteDataField(machine, 0, 7, NewSector()), Is.EqualTo(Protected));

            // A program that writes all the same writes nothing.
            machine.Bus.ReadMemory(Slot6 + 9);
            machine.Bus.ReadMemory(Slot6 + 15);
            machine.Run(10_000);
            machine.Bus.ReadMemory(Slot6 + 14);
            machine.Storage.Unmount("disk", 0);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        /// <summary>With magnet 1 on, a drive says every disk is write protected (Sather, page 9-43).</summary>
        [Test]
        public void WithMagnet1On_TheDiskIsWriteProtected()
        {
            AppleIIMachine machine = With(NewFile("disk.dsk", Sectors(1)));
            machine.Bus.ReadMemory(Slot6 + 9);
            machine.Bus.ReadMemory(Slot6 + 3);
            Assert.That(WriteDataField(machine, 0, -1, NewSector()), Is.EqualTo(Protected));
            machine.Storage.Unmount("disk", 0);
        }

        /// <summary>What is written between two tracks can be read there, and is not put in a sector file.</summary>
        [Test]
        public void WritingBetweenTracks_StaysOnTheDisk()
        {
            byte[] before = Sectors(1);
            string path = NewFile("disk.dsk", before);
            AppleIIMachine machine = With(path);
            HalfTracksUp(machine, 1);

            Assert.That(WriteDataField(machine, 0, -1, NewSector()), Is.EqualTo(Finished));

            DiskIICard card = (DiskIICard)machine.Slots.CardInSlot(6)!;
            WozImage disk = card.DiskIn(0)!.Image;
            Assert.That(disk.TrackAt(2), Is.EqualTo(35), "a new track");
            Assert.That(disk.TrackAt(1), Is.Zero, "beside track 0");
            machine.Storage.Unmount("disk", 0);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        /// <summary>The second drive holds its own disk, its own head and its own lamp.</summary>
        [Test]
        public void TheSecondDrive_WritesOnItsOwnDisk()
        {
            byte[] first = Sectors(1), second = Sectors(100);
            string path1 = NewFile("one.dsk", first), path2 = NewFile("two.dsk", second);
            AppleIIMachine machine = With(path1);
            Assert.That(machine.Storage.MountFile("disk", 1, path2, false), Is.True);
            DiskIICard card = (DiskIICard)machine.Slots.CardInSlot(6)!;
            HalfTracksUp(machine, 2 * 3);
            Assert.That(card.Track, Is.EqualTo(3));

            Assert.That(WriteDataField(machine, 1, 4, NewSector()), Is.EqualTo(Finished));

            Assert.That(card.Track, Is.Zero, "the head of drive 2 has not moved");
            machine.Bus.ReadMemory(Slot6 + 10);
            Assert.That(card.Track, Is.EqualTo(3), "and that of drive 1 is where it was");
            machine.Storage.Unmount("disk", 0);
            machine.Storage.Unmount("disk", 1);
            NewSector().CopyTo(second, DiskIIGcr.Dos33Interleave[4] * DiskIIGcr.SectorSize);
            Assert.That(File.ReadAllBytes(path1), Is.EqualTo(first));
            Assert.That(File.ReadAllBytes(path2), Is.EqualTo(second));
        }

        /// <summary>
        /// DOS 3.3 itself makes an empty disk of a file of zeros in drive 2, saves a program on it, and starts from
        /// it when it is in drive 1.
        /// </summary>
        [Test]
        public void Dos33_MakesADisk_SavesAProgram_AndStartsFromIt()
        {
            if (!File.Exists(AppleIIFiles.Dos33Disk)) Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Dos33Disk));
            string empty = NewFile("empty.dsk", new byte[DiskIIGcr.DiskImageSize]);
            AppleIIMachine machine = With(NewFile("dos.do", File.ReadAllBytes(AppleIIFiles.Dos33Disk)));
            Assert.That(machine.Storage.MountFile("disk", 1, empty, false), Is.True);
            machine.Run(20_000_000);

            AppleIIBasic.Type(machine, "NEW\r10 PRINT 6*7\rINIT HELLO,D2\r");
            machine.Run(20_000_000);
            AppleIIBasic.Type(machine, "20 PRINT \"SAVED\"\rSAVE SECOND\rCATALOG\r");
            string screen = string.Join("\n", machine.ReadScreenText());
            TestContext.Out.WriteLine(screen);
            Assert.That(screen, Does.Contain("HELLO").And.Contain("SECOND"));

            // One machine at a time has a disk: the first one lets go of both files.
            machine.Storage.Unmount("disk", 0);
            machine.Storage.Unmount("disk", 1);
            machine = With(empty);
            machine.Run(20_000_000);
            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("\n42"), "the greeting program ran");
            AppleIIBasic.Type(machine, "RUN SECOND\r");
            Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("SAVED"));
            machine.Storage.Unmount("disk", 0);
        }

        /// <summary>Selecting the other drive stops one motor and starts the other.</summary>
        [Test]
        public void SelectingADrive_MovesTheLamp()
        {
            DiskIICard card = new DiskIICard(new byte[256]);
            List<string> lamps = new List<string>();
            card.MotorChanged += (drive, on) => lamps.Add((drive + 1) + (on ? " on" : " off"));
            card.ReadIo(9, 0);
            card.ReadIo(11, 0);
            card.ReadIo(11, 0);
            card.ReadIo(8, 0);
            Assert.That(lamps, Is.EqualTo(new[] { "1 on", "1 off", "2 on", "2 off" }));
        }

        /// <summary>No drive moves its head while its motor is off (Sather, page 9-43).</summary>
        [Test]
        public void AHead_MovesOnlyWhileTheDriveIsOn()
        {
            DiskIICard card = new DiskIICard(new byte[256]);
            card.ReadIo(3, 0);
            Assert.That(card.HalfTrack, Is.Zero);
            card.ReadIo(9, 0);
            Assert.That(card.HalfTrack, Is.EqualTo(1), "the magnet was still on");
        }
    }
}
