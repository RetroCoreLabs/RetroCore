//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Hard-disk INT 13h + boot tests for the two selectable approaches
    /// (<c>--hdd-bios=hle|rom</c>). Covers:
    /// <para>
    /// - A direct INT 13h read-sector unit test that exercises the HLE servicer
    ///   deterministically WITHOUT needing a BIOS ROM (CI-safe).
    /// - A full boot test: GLaBIOS's option-ROM POST scan runs the synthetic HLE
    ///   option ROM (which sets the BDA fixed-disk count), INT 19h reads the MBR
    ///   from the hard disk via the C# INT 13h trap, and the MBR boot code writes
    ///   a marker into MDA VRAM and halts. Skipped when no BIOS ROM is present.
    /// </para>
    /// </summary>
    [TestFixture]
    public class HardDiskBootTests
    {
        // The marker the synthetic MBR boot code writes straight into MDA VRAM.
        private const string Marker = "HDBOOTOK";

        // MDA text page base — the MBR writes there directly (no INT 10h needed).

        [Test]
        public void Int13_read_sector_lands_bytes_in_guest_memory()
        {
            // Build a 10 MB blank disk and put a known 512-byte pattern at LBA 5.
            PcXtMachine machine = new PcXtMachine();
            int sizeBytes = 10 * 1024 * 1024;
            byte[] image = new byte[sizeBytes];
            Assert.That(machine.MountHardDisk(0, image, "lba5.img"), Is.True, "failed to mount the HDD image");

            // Geometry (from AtaDiskConfig.FromSectors): 16 heads, 63 sectors/track.
            const int heads = 16;
            const int spt = 63;
            const long lba = 5;

            // Write a recognisable pattern into LBA 5 directly through the
            // StorageManager (bypassing INT 13h) so the read test is independent.
            byte[] pattern = new byte[512];
            for (int i = 0; i < 512; i++) pattern[i] = (byte)(i ^ 0xA5);
            machine.StorageManager!.WriteBlock("xt-ide0", 0, lba * 512, pattern);

            // CHS for LBA 5: cyl = lba / (heads*spt) = 0; head = (lba/spt) % heads = 0;
            // sector = (lba % spt) + 1 = 6.
            int cyl = (int)(lba / (heads * spt));
            int head = (int)((lba / spt) % heads);
            int sector = (int)(lba % spt) + 1;

            // Set up the CPU registers for INT 13h AH=02h (read 1 sector to ES:BX).
            ref CpuState8086 s = ref machine.Intel8086.Registers.State;
            ushort destSeg = 0x2000;
            ushort destOff = 0x0100;
            s.AX = (ushort)(0x0200 | 1);                       // AH=02h, AL=1 sector
            s.CX = (ushort)(((cyl & 0xFF) << 8) | ((sector & 0x3F) | ((cyl >> 2) & 0xC0)));
            s.DX = (ushort)((head << 8) | 0x80);               // DH=head, DL=0x80
            s.ES = destSeg;
            s.BX = destOff;
            s.CF = true;                                       // pre-set so success clears it

            bool handled = machine.HardDiskBios.TryServiceInt13();
            Assert.That(handled, Is.True, "fixed-disk call (DL=0x80) should be serviced");
            Assert.That(s.CF, Is.False, "CF should be clear on a successful read");
            Assert.That((byte)(s.AX >> 8), Is.EqualTo(0x00), "AH should be 0 (no error)");
            Assert.That((byte)(s.AX & 0xFF), Is.EqualTo(1), "AL should report 1 sector read");

            // Verify the 512 bytes landed at ES:BX (linear 0x20100).
            uint dest = (uint)((destSeg << 4) + destOff);
            for (int i = 0; i < 512; i++)
            {
                byte got = machine.Bus.ReadMemory(dest + (uint)i);
                Assert.That(got, Is.EqualTo(pattern[i]), $"byte {i} mismatch at LBA 5 read");
            }
        }

        [Test]
        public void Int13_floppy_call_is_not_intercepted()
        {
            // A DL<0x80 (floppy) call must fall through (return false) so the
            // real GLaBIOS floppy INT 13h handler still services it.
            PcXtMachine machine = new PcXtMachine();
            ref CpuState8086 s = ref machine.Intel8086.Registers.State;
            s.AX = 0x0200;       // AH=02h
            s.DX = 0x0000;       // DL=0x00 (floppy A:)
            Assert.That(machine.HardDiskBios.TryServiceInt13(), Is.False,
                "floppy INT 13h (DL<0x80) must NOT be intercepted by the HDD servicer");
        }

        [Test]
        public void Int13_get_parameters_reports_geometry()
        {
            PcXtMachine machine = new PcXtMachine();
            byte[] image = new byte[10 * 1024 * 1024];
            machine.MountHardDisk(0, image, "geo.img");

            ref CpuState8086 s = ref machine.Intel8086.Registers.State;
            s.AX = 0x0800;       // AH=08h
            s.DX = 0x0080;       // DL=0x80
            Assert.That(machine.HardDiskBios.TryServiceInt13(), Is.True);
            Assert.That(s.CF, Is.False, "AH=08h should succeed for a mounted disk");
            // DL = number of fixed disks = 1.
            Assert.That((byte)(s.DX & 0xFF), Is.EqualTo(1), "DL should report 1 fixed disk");
        }

        [Test]
        public void Boots_from_hard_disk_via_hle()
        {
            PcXtMachine machine = new PcXtMachine();
            // The MDA card: the MBR below writes its marker to B0000h (the defaults have the CGA card since 2026-11-20).
            machine.ConfigureFromArgs(new[] { "--video=mda" });

            // Require a real BIOS ROM (CI without one skips).
            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if ((report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden)
                    && !string.Equals(report[i].Slot, "xtide", StringComparison.OrdinalIgnoreCase))
                    biosResolved = true;
            }
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved in the PCXT ROMs folder — HDD boot test skipped.");

            // Build a 10 MB disk with a bootable MBR that writes the marker to MDA
            // VRAM and halts. No floppy is mounted, so INT 19h must boot the HDD.
            byte[] image = new byte[10 * 1024 * 1024];
            byte[] mbr = BuildBootMbr(Marker);
            Array.Copy(mbr, 0, image, 0, mbr.Length);
            Assert.That(machine.MountHardDisk(0, image, "boot.img"), Is.True, "failed to mount the bootable HDD image");

            // Default mode is HLE — assert it explicitly.
            Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Hle), "default HDD bios mode should be HLE");

            machine.Reset();

            // Run ~40M instructions in chunks; stop early if the CPU halts (the MBR
            // boot code ends in JMP $, but our Run keeps the CPU spinning there).
            long total = 0;
            for (int c = 0; c < 160; c++)
            {
                total += machine.Run(250_000);
                if (ReadMdaText(machine).Contains(Marker)) break;
                if (machine.RunState == MachineRunState.Halted) break;
            }

            string screen = ReadMdaText(machine);
            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "hdd-boot.txt"), $"total={total}\n{screen}"); } catch (IOException) { }
            TestContext.Progress.WriteLine($"HDD boot screen (total={total}):\n{screen}");

            Assert.That(screen, Does.Contain(Marker),
                "HDD MBR boot code did not run — the marker never reached MDA VRAM. See hdd-boot.txt.");
        }

        // Build a 512-byte MBR whose boot code writes the marker string straight
        // into MDA VRAM (0xB000:0000) and halts. This needs no BIOS INT 10h.
        //   cli                          FA
        //   mov ax, 0xB000               B8 00 B0
        //   mov es, ax                   8E C0
        //   xor di, di                   31 FF
        //   for each char:
        //     mov al, <char>             B0 <char>
        //     stosb                      AA
        //     mov al, 0x07               B0 07     ; normal attribute
        //     stosb                      AA
        //   jmp $                        EB FE
        // 0xAA55 boot signature at offset 0x1FE.
        private static byte[] BuildBootMbr(string marker)
        {
            byte[] mbr = new byte[512];
            int i = 0;
            mbr[i++] = 0xFA;                                   // cli
            mbr[i++] = 0xB8; mbr[i++] = 0x00; mbr[i++] = 0xB0; // mov ax, 0xB000
            mbr[i++] = 0x8E; mbr[i++] = 0xC0;                  // mov es, ax
            mbr[i++] = 0x31; mbr[i++] = 0xFF;                  // xor di, di
            for (int c = 0; c < marker.Length; c++)
            {
                mbr[i++] = 0xB0; mbr[i++] = (byte)marker[c];   // mov al, char
                mbr[i++] = 0xAA;                               // stosb
                mbr[i++] = 0xB0; mbr[i++] = 0x07;              // mov al, 0x07
                mbr[i++] = 0xAA;                               // stosb
            }
            mbr[i++] = 0xEB; mbr[i++] = 0xFE;                  // jmp $

            mbr[0x1FE] = 0x55;
            mbr[0x1FF] = 0xAA;
            return mbr;
        }

        // Read the 80x25 text page of the screen (the display card fitted) as printable text.
        private static string ReadMdaText(PcXtMachine machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    uint addr = machine.Video.VideoRamBase + (uint)((row * 80 + col) * 2);
                    byte ch = machine.Bus.ReadMemory(addr);
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : (ch == 0 ? ' ' : '.'));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
