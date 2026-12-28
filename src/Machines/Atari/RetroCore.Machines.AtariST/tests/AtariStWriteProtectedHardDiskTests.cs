//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// EmuTOS and TOS start with a write-protected drive C: as they do with one that can be written.
    /// </summary>
    /// <remarks>
    /// Drive C: goes in write-protected when another machine is using its file. The disk is made here.
    /// </remarks>
    [TestFixture]
    [Explicit("Starts EmuTOS and TOS twice each: minutes.")]
    public sealed class AtariStWriteProtectedHardDiskTests
    {
        private const int PartitionStart = 2;
        private const int PartitionSectors = 32000;
        private const int ToTheMemoryTest = 60_000_000;
        private const int ToTheDesktop = 100_000_000;

        [TestCase(AtariSTRom.EmuTos)]
        [TestCase(AtariSTRom.Tos)]
        public void WriteProtectedDriveC_DoesNotKeepTheMachineFromStarting(AtariSTRom rom)
        {
            uint[] writable = Boot(rom, readOnly: false, out uint drives, out long commands);
            uint[] writeProtected = Boot(rom, readOnly: true, out uint protectedDrives, out long protectedCommands);

            TestContext.Out.WriteLine(rom + ": drives " + drives.ToString("X") + " and " + protectedDrives.ToString("X")
                + ", disk commands " + commands + " and " + protectedCommands);
            Assert.That(commands, Is.GreaterThan(0), "the disk was looked at");
            Assert.That(protectedDrives, Is.EqualTo(drives), "the same drives");
            // EmuTOS has its own hard disk driver; TOS needs one on the disk, and this disk has none.
            if (rom == AtariSTRom.EmuTos) Assert.That(protectedDrives & 4, Is.EqualTo(4u), "drive C: is there");
            Assert.That(writeProtected, Is.EqualTo(writable), "the same picture at the end");
        }

        // Starts the machine with the disk in and gives its last picture and the drives it found.
        private static uint[] Boot(AtariSTRom rom, bool readOnly, out uint drives, out long commands)
        {
            AtariSTMachine machine = new AtariSTMachine();
            machine.SelectRom(rom);
            Assert.That(machine.RomFamily, Is.EqualTo(rom), "The ROM image is not in the machine's ROMs folder.");
            machine.Monitor = AtariSTMonitor.Monochrome;
            machine.Reset();
            Assert.That(machine.Mount("acsi0", 0, new MemoryStream(MakeDisk()), "c.img", readOnly), Is.True);

            machine.Run(ToTheMemoryTest);
            // The bar TOS shows after its memory test gets shorter as the 200 Hz counter at $4BA goes up, for
            // minutes. Set to 200 seconds, the wait is over.
            for (uint i = 0; i < 4; i++) machine.Cpu68000.WriteByteForDebugger(0x4BA + i, (byte)(40_000 >> (24 - (int)i * 8)));
            machine.Run(ToTheDesktop);

            drives = 0;
            for (uint i = 0; i < 4; i++) drives = (drives << 8) | machine.Cpu68000.ReadByteForDebugger(0x4C2 + i);    // _drvbits
            commands = machine.Acsi.ExecutedCommandCount;
            uint[] picture = (uint[])machine.Shifter.GetDisplayBuffer()!.Clone();
            string? folder = Environment.GetEnvironmentVariable("ATARI_PICTURES");
            if (folder != null)
            {
                using BinaryWriter w = new BinaryWriter(File.Create(Path.Combine(folder, rom + (readOnly ? "-ro" : "-rw") + ".raw")));
                for (int i = 0; i < picture.Length; i++) w.Write(picture[i]);
            }
            return picture;
        }

        // One FAT16 partition of the type GEM (Atari's root sector: table at $1C6, numbers high byte first).
        private static byte[] MakeDisk()
        {
            byte[] disk = new byte[(PartitionStart + PartitionSectors) * 512];
            BinaryPrimitives.WriteUInt32BigEndian(disk.AsSpan(0x1C2), (uint)(disk.Length / 512));
            disk[0x1C6] = 1;
            Encoding.ASCII.GetBytes("GEM").CopyTo(disk, 0x1C7);
            BinaryPrimitives.WriteUInt32BigEndian(disk.AsSpan(0x1CA), PartitionStart);
            BinaryPrimitives.WriteUInt32BigEndian(disk.AsSpan(0x1CE), PartitionSectors);

            Span<byte> boot = disk.AsSpan(PartitionStart * 512, 512);
            BinaryPrimitives.WriteUInt16LittleEndian(boot.Slice(11), 512);                // bytes in a sector
            boot[13] = 2;                                                                 // sectors in a cluster
            BinaryPrimitives.WriteUInt16LittleEndian(boot.Slice(14), 1);                  // reserved sectors
            boot[16] = 2;                                                                 // FATs
            BinaryPrimitives.WriteUInt16LittleEndian(boot.Slice(17), 512);                // root entries
            BinaryPrimitives.WriteUInt16LittleEndian(boot.Slice(19), PartitionSectors);
            boot[21] = 0xF8;
            BinaryPrimitives.WriteUInt16LittleEndian(boot.Slice(22), 63);                 // sectors in a FAT
            for (int fat = 0; fat < 2; fat++)
            {
                Span<byte> start = disk.AsSpan((PartitionStart + 1 + fat * 63) * 512);
                start[0] = 0xF8;
                start[1] = start[2] = start[3] = 0xFF;
            }
            return disk;
        }
    }
}
