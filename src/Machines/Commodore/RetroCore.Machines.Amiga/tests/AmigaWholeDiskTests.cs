//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Path: Machines/Commodore/RetroCore.Machines.Amiga/tests/AmigaWholeDiskTests.cs

using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using NUnit.Framework;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// A disk of the test's own, whose boot block reads the whole disk with Kickstart's trackdisk.device, adds it up and
    /// writes one cylinder. Needs only the Kickstart ROMs.
    /// </summary>
    [TestFixture]
    [Explicit("Runs a real Kickstart for many emulated seconds.")]
    public class AmigaWholeDiskTests
    {
        private const int CylinderBytes = 2 * 11 * 512;
        private const int DiskBytes = 80 * CylinderBytes;
        private const uint Done = 0x444F4E45;

        // Where the program leaves its results: vectors of traps nobody uses.
        private const uint DoneAt = 0x100;
        private const uint ErrorsAt = 0x108;
        private const uint SumAt = 0x10C;
        private const uint LargeBlockAt = 0x110;

        // Kickstart calls it with the open trackdisk request in A1 and ExecBase in A6 (ROM Kernel Reference Manual,
        // Devices, trackdisk). exec: AllocMem -198, DoIO -456. Commands: read 2, write 3, update 4, motor 9.
        private static readonly ushort[] s_program =
        {
            0x42B8, 0x0108,                         // clr.l   $108.w
            0x2A49,                                 // move.l  a1,a5
            0x203C, 0x0000, CylinderBytes,          // move.l  #11264,d0
            0x7202,                                 // moveq   #2,d1          chip memory
            0x4EAE, 0xFF3A,                         // jsr     -198(a6)
            0x2840,                                 // movea.l d0,a4
            0x7C00,                                 // moveq   #0,d6
            0x7E00,                                 // moveq   #0,d7
            // next cylinder
            0x224D,                                 // movea.l a5,a1
            0x337C, 0x0002, 0x001C,                 // move.w  #2,28(a1)
            0x237C, 0x0000, CylinderBytes, 0x0024,  // move.l  #11264,36(a1)
            0x234C, 0x0028,                         // move.l  a4,40(a1)
            0x2346, 0x002C,                         // move.l  d6,44(a1)
            0x4EAE, 0xFE38,                         // jsr     -456(a6)
            0x81B8, 0x0108,                         // or.l    d0,$108.w
            0x204C,                                 // movea.l a4,a0
            0x303C, 0x0AFF,                         // move.w  #2815,d0
            0xDE98,                                 // add.l   (a0)+,d7
            0xE39F,                                 // rol.l   #1,d7
            0x51C8, 0xFFFA,                         // dbra    d0,*-4
            0x0686, 0x0000, CylinderBytes,          // addi.l  #11264,d6
            0x0C86, 0x000D, 0xC000,                 // cmpi.l  #901120,d6
            0x66C4,                                 // bne.s   next cylinder
            0x21C7, 0x010C,                         // move.l  d7,$10c.w
            // the last cylinder goes to the place of cylinder 1
            0x224D,                                 // movea.l a5,a1
            0x337C, 0x0003, 0x001C,                 // move.w  #3,28(a1)
            0x237C, 0x0000, CylinderBytes, 0x002C,  // move.l  #11264,44(a1)
            0x4EAE, 0xFE38,                         // jsr     -456(a6)
            0x81B8, 0x0108,                         // or.l    d0,$108.w
            0x224D,                                 // movea.l a5,a1
            0x337C, 0x0004, 0x001C,                 // move.w  #4,28(a1)
            0x4EAE, 0xFE38,                         // jsr     -456(a6)
            0x81B8, 0x0108,                         // or.l    d0,$108.w
            0x224D,                                 // movea.l a5,a1
            0x337C, 0x0009, 0x001C,                 // move.w  #9,28(a1)
            0x42A9, 0x0024,                         // clr.l   36(a1)
            0x4EAE, 0xFE38,                         // jsr     -456(a6)
            // one block of chip memory larger than any real machine has
            0x203C, 0x0050, 0x0000,                 // move.l  #$500000,d0
            0x7202,                                 // moveq   #2,d1
            0x4EAE, 0xFF3A,                         // jsr     -198(a6)
            0x21C0, 0x0110,                         // move.l  d0,$110.w
            0x21FC, 0x444F, 0x4E45, 0x0100,         // move.l  #"DONE",$100.w
            0x60FE,                                 // bra.s   *
        };

        private static byte[] Disk(out uint sum)
        {
            byte[] disk = new byte[DiskBytes];
            new Random(1985).NextBytes(disk);
            Array.Clear(disk, 0, 1024);
            // "DOS", and the long words of the boot block add up to all ones, with the carry added in.
            disk[0] = (byte)'D';
            disk[1] = (byte)'O';
            disk[2] = (byte)'S';
            for (int i = 0; i < s_program.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(disk.AsSpan(12 + (i * 2)), s_program[i]);
            ulong total = 0;
            for (int i = 0; i < 1024; i += 4)
            {
                total += BinaryPrimitives.ReadUInt32BigEndian(disk.AsSpan(i));
                total = (total & 0xFFFFFFFF) + (total >> 32);
            }
            BinaryPrimitives.WriteUInt32BigEndian(disk.AsSpan(4), ~(uint)total);
            sum = 0;
            for (int i = 0; i < DiskBytes; i += 4) sum = BitOperations.RotateLeft(sum + BinaryPrimitives.ReadUInt32BigEndian(disk.AsSpan(i)), 1);
            return disk;
        }

        private static void RunDisk(AmigaMachineBase machine, int mostSeconds)
        {
            byte[] image = Disk(out uint sum);
            byte[] last = image[(79 * CylinderBytes)..];
            using MemoryStream stream = new MemoryStream(image);
            Assert.That(machine.Storage.Mount(AmigaMachineBase.FloppySlot, 0, stream, "test.adf", readOnly: false), Is.True);
            long start = machine.Cpu.TotalCycles;
            int tenths = 0;
            while (machine.Bus.ReadMemory32(DoneAt) != Done && tenths++ < mostSeconds * 10) TestRom.RunClocks(machine, (long)(machine.CpuClockHz / 10));
            TestContext.Out.WriteLine($"{(machine.Cpu.TotalCycles - start) / machine.CpuClockHz:F1} seconds");
            Assert.That(machine.Bus.ReadMemory32(DoneAt), Is.EqualTo(Done), "the program came to its end");
            Assert.That(machine.Bus.ReadMemory32(ErrorsAt), Is.Zero, "errors of trackdisk.device");
            Assert.That(machine.Bus.ReadMemory32(SumAt), Is.EqualTo(sum), "the sum of the whole disk");
            machine.Storage.Unmount(AmigaMachineBase.FloppySlot, 0);
            Assert.That(image.AsSpan(CylinderBytes, CylinderBytes).SequenceEqual(last), Is.True, "the written cylinder");
        }

        /// <summary>
        /// Each Kickstart reads all 1760 blocks without an error, and its write is on the disk.
        /// </summary>
        [TestCase("1.2")]
        [TestCase("1.3")]
        [TestCase("2.04")]
        public void Kickstart_ReadsAndWritesADisk(string version) =>
            RunDisk(new Amiga500Machine(512, Amiga500KickstartPictureTests.Kickstart(version)), 120);

        /// <summary>
        /// The same on the Amiga 1200, and exec hands out a block of 5 MB when there is that much chip memory.
        /// </summary>
        [TestCase(2048)]
        [TestCase(4096)]
        [TestCase(8192)]
        public void Kickstart31_ReadsAndWritesADisk_AndHandsOutTheChipMemory(int kilobytes)
        {
            Amiga1200Machine machine = new Amiga1200Machine(Amiga500KickstartPictureTests.Kickstart("3.1", typeof(Amiga1200Machine)));
            if (kilobytes != 2048) machine.ConfigureFromArgs(new[] { "--chipram=" + kilobytes });
            RunDisk(machine, 120);
            uint block = machine.Bus.ReadMemory32(LargeBlockAt);
            uint entry = machine.Bus.ReadMemory32(machine.Bus.ReadMemory32(4) + 322);
            TestContext.Out.WriteLine($"5 MB at {block:X6}, memory to {machine.Bus.ReadMemory32(entry + 24):X6}, {machine.Bus.ReadMemory32(entry + 28)} bytes free");
            Assert.That(machine.Bus.ReadMemory32(entry + 24), Is.EqualTo((uint)kilobytes * 1024));
            Assert.That(block != 0, Is.EqualTo(kilobytes == 8192));
        }
    }
}
