//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Disk BASIC's DOS command loads track 34 of drive 0 (18 sectors) to $2600 and jumps
    /// to $2602 when the track starts with "OS". This is how a NitrOS-9 floppy boots, so
    /// every byte of that track must arrive.
    /// </summary>
    /// <remarks>
    /// The defect this pins: with the floppy controller completing commands instantly, the
    /// end-of-sector /INTRQ (wired to NMI) fired in the same instant the last data byte was
    /// read, so Disk BASIC's HALT-mode read loop was interrupted before it stored that byte.
    /// Byte 255 of every sector stayed zero, the NitrOS-9 kernel copied from the track was
    /// damaged, and the boot never got past "NITROS9 BOOT".
    /// </remarks>
    [TestFixture]
    [Category("Coco3")]
    public class Coco3DiskBasicDosCommandTests
    {
        private const int SectorsPerTrack = 18;
        private const int SectorBytes = 256;
        private const int KernelTrack = 34;

        /// <summary>
        /// Builds a double-sided 40-track OS-9 floppy (headerless .dsk) whose track 34 side 0
        /// holds a known pattern, starts with "OS", and has "BRA *" at offset 2 so the CPU
        /// parks at $2602 once DOS jumps there.
        /// </summary>
        private static byte[] MakeBootFloppy()
        {
            const int totalSectors = 40 * 2 * SectorsPerTrack;
            byte[] image = new byte[totalSectors * SectorBytes];

            // OS-9 identification sector: DD.TOT, DD.TKS, DD.FMT (double-sided), DD.SPT.
            image[0] = (byte)((totalSectors >> 16) & 0xFF);
            image[1] = (byte)((totalSectors >> 8) & 0xFF);
            image[2] = (byte)(totalSectors & 0xFF);
            image[3] = SectorsPerTrack;
            image[16] = 0x03;
            image[18] = SectorsPerTrack;

            int track = KernelTrack * 2 * SectorsPerTrack * SectorBytes;   // track 34, side 0
            for (int i = 0; i < SectorsPerTrack * SectorBytes; i++)
                image[track + i] = (byte)(i * 13 + (i >> 8) * 7 + 1);
            image[track + 0] = (byte)'O';
            image[track + 1] = (byte)'S';
            image[track + 2] = 0x20;   // BRA *
            image[track + 3] = 0xFE;
            return image;
        }

        [Test]
        public void Dos_LoadsEveryByteOfTrack34_IncludingTheLastByteOfEachSector()
        {
            Coco3Machine machine = new Coco3Machine();
            if (machine.HasMissingRequiredRoms)
                Assert.Ignore("coco3.rom (the CoCo 3 system ROM) is not in the Coco ROMs folder.");
            string diskRom = Path.Combine(RetroCorePaths.GetMachineRomsRoot("Coco"), "disk11.rom");
            if (!File.Exists(diskRom))
                Assert.Ignore("disk11.rom (Disk Extended Color BASIC) is not in the Coco ROMs folder.");

            machine.Cpu6809.TurboMode = true;
            machine.ConfigureFromArgs(new[] { "--rom:disk=" + diskRom });
            byte[] image = MakeBootFloppy();
            Assert.That(machine.MountDisk(0, "boot.dsk", image, writeProtected: true), Is.True);

            machine.Run(maxInstructions: 2_000_000);   // to the OK prompt
            machine.Keyboard.QueueText("DOS\r");

            bool parked = false;
            for (int step = 0; step < 400 && !parked; step++)
            {
                machine.Run(maxInstructions: 50_000);
                parked = machine.Cpu6809.Registers.PC == 0x2602;
            }
            Assert.That(parked, Is.True, $"DOS never jumped to $2602 (PC=${machine.Cpu6809.Registers.PC:X4}).");

            int track = KernelTrack * 2 * SectorsPerTrack * SectorBytes;
            for (int i = 0; i < SectorsPerTrack * SectorBytes; i++)
            {
                byte ram = machine.Gime.ReadCpu((ushort)(0x2600 + i));
                Assert.That(ram, Is.EqualTo(image[track + i]),
                    $"byte {i % SectorBytes} of sector {i / SectorBytes + 1} (${0x2600 + i:X4}) differs from the disk");
            }
        }
    }
}
