//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// End-to-end fixed-disk install: FDISK a primary active partition, FORMAT C: /S with
    /// the DOS system files, then boot from C: with the floppy removed. Captures each stage's
    /// screen + the on-disk MBR / boot sector so a "Disk boot failure" can be pinned to the
    /// partition table, the boot sector, or the BIOS boot path. [Explicit] — needs the ROM +
    /// a DOS 3.30 floppy that actually contains IO.SYS/MSDOS.SYS (FORMAT /S copies them).
    /// </summary>
    [TestFixture]
    public class PcAtBootFromCTests
    {
        private const string Rom =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\0a31fdab-f6d4-4ab7-816a-9e99e32fd23c\scratchpad";

        private static readonly string[] FloppyCandidates =
        {
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\Media\Disks\pcdos330.img",
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\Media\Disks\pcdos330.img",
            @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
        };

        private static string ReadScreen(PcAt286Machine m)
        {
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < 25; r++)
            {
                for (int c = 0; c < 80; c++)
                {
                    byte ch = m.Bus.ReadMemory(0xB8000u + (uint)((r * 80 + c) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static void Type(PcAt286Machine m, string s, int perChar = 250_000)
        {
            foreach (char ch in s) { ((IInputMachine)m).TextInput(ch); m.Run(perChar); }
        }

        private static void RunTo(PcAt286Machine m, string marker, int maxChunks = 80, int chunk = 3_000_000)
        {
            for (int c = 0; c < maxChunks; c++) { m.Run(chunk); if (ReadScreen(m).Contains(marker)) return; }
        }

        [Test]
        [Explicit("needs the staged Award 286 ROM + DOS 3.30 floppy with system files")]
        public void Fdisk_format_and_boot_from_C()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");
            string? img = null;
            foreach (string f in FloppyCandidates) if (File.Exists(f)) { img = f; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            string hdd = Path.Combine(Path.GetTempPath(), "pcat-bootc-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(hdd, new byte[10 * 1024 * 1024]);
            var log = new System.Text.StringBuilder();

            try
            {
                byte[] floppy = File.ReadAllBytes(img!);

                // ── Stage 1: FDISK — create primary DOS partition, active ──
                PcAt286Machine m = PcAtTestBios.New286(Rom);
                m.MountFloppy(0, floppy, "pcdos330.img");
                m.MountHardDiskFile(0, hdd);
                m.Reset();
                RunTo(m, "Enter new date");
                Type(m, "\r"); Type(m, "\r");   // date, time → A>
                RunTo(m, "A>", 20, 1_000_000);
                Type(m, "FDISK\r"); RunTo(m, "FDISK Options");
                Type(m, "1\r"); RunTo(m, "Create");            // create partition
                Type(m, "1\r"); RunTo(m, "maximum size");      // primary, "use max size + active? [Y]"
                Type(m, "\r");                                  // accept Y (max + active)
                for (int c = 0; c < 30; c++) m.Run(2_000_000);
                log.AppendLine("── after FDISK ──\n" + ReadScreen(m));
                Type(m, "\x1b"); Type(m, "\x1b");               // ESC out of FDISK (it wants a restart)

                // ── Stage 2: reboot (partition table now on disk), FORMAT C: /S ──
                m.Reset();
                RunTo(m, "Enter new date");
                Type(m, "\r"); Type(m, "\r");
                RunTo(m, "A>", 20, 1_000_000);
                Type(m, "FORMAT C: /S\r");
                RunTo(m, "(Y/N)", 40);                          // "Proceed with Format (Y/N)?"
                Type(m, "Y\r");
                for (int c = 0; c < 120; c++) m.Run(3_000_000); // format the whole disk
                Type(m, "\r");                                  // volume label (blank)
                for (int c = 0; c < 40; c++) m.Run(3_000_000);
                string fmt = ReadScreen(m);
                log.AppendLine("── after FORMAT C: /S ──\n" + fmt);
                bool systemTransferred = fmt.Contains("System transferred") || fmt.Contains("system transferred");

                // ── Stage 3: eject floppy, reboot, try to boot C: ──
                m.EjectFloppyDisk(0);
                m.Reset();
                // Capture the IDE task-file traffic during the boot attempt.
                var ata = new System.Collections.Generic.List<string>();
                m.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                {
                    if ((port >= 0x1F0 && port <= 0x1F7) || port == 0x3F6)
                    {
                        var st = m.Cpu80x86.Registers.State;
                        string line = $"{(isWrite ? "OUT" : "IN ")} 0x{port:X3}={value:X2} @{st.CS:X4}:{st.IP:X4}";
                        if (ata.Count == 0 || ata[ata.Count - 1] != line) ata.Add(line);
                        if (ata.Count > 80) ata.RemoveAt(0);
                    }
                };
                // POST shows the diskette-mismatch F1 prompt; send F1 then let it boot.
                RunTo(m, "PRESS", 60);
                ((IInputMachine)m).KeyDown(HostKey.F1); ((IInputMachine)m).KeyUp(HostKey.F1);
                for (int c = 0; c < 80; c++) m.Run(3_000_000);
                string bootScreen = ReadScreen(m);
                log.AppendLine("── boot from C: (floppy ejected) ──\n" + bootScreen);

                // Release the file-backed mount so we can read the image from disk.
                m.StorageManager.Unmount("pcat-ide0", 0);

                // ── Inspect the on-disk MBR + partition boot sector ──
                byte[] mbr = new byte[512];
                using (FileStream fs = File.OpenRead(hdd)) { fs.ReadExactly(mbr, 0, 512); }
                bool mbrSig = mbr[510] == 0x55 && mbr[511] == 0xAA;
                // First partition entry at offset 0x1BE. Byte 0 = active flag (0x80), byte 4 = type.
                byte activeFlag = mbr[0x1BE];
                byte partType = mbr[0x1BE + 4];
                uint partStartLba = (uint)(mbr[0x1BE + 8] | (mbr[0x1BE + 9] << 8) | (mbr[0x1BE + 10] << 16) | (mbr[0x1BE + 11] << 24));
                byte[] boot = new byte[512];
                bool bootSig = false;
                using (FileStream fs = File.OpenRead(hdd))
                {
                    fs.Seek((long)partStartLba * 512, SeekOrigin.Begin);
                    fs.ReadExactly(boot, 0, 512);
                    bootSig = boot[510] == 0x55 && boot[511] == 0xAA;
                }
                log.AppendLine($"\nMBR: sig55AA={mbrSig} activeFlag=0x{activeFlag:X2} partType=0x{partType:X2} partStartLba={partStartLba}");
                log.AppendLine($"partition boot sector: sig55AA={bootSig}");
                log.AppendLine($"FORMAT system transferred={systemTransferred}");
                log.AppendLine("\n── IDE task-file during boot-from-C attempt ──\n" + string.Join("\n", ata));

                try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-bootc.txt"), log.ToString()); } catch (IOException) { }

                TestContext.Out.WriteLine($"[BootC] mbrSig={mbrSig} active=0x{activeFlag:X2} partType=0x{partType:X2} " +
                                          $"partLba={partStartLba} bootSig={bootSig} sysXfer={systemTransferred}");
                bool bootedC = bootScreen.Contains("C>") || bootScreen.Contains("C:\\")
                               || (bootScreen.Contains("Current date") && !bootScreen.Contains("Boot"));
                bool bootFailure = bootScreen.IndexOf("boot fail", StringComparison.OrdinalIgnoreCase) >= 0
                                   || bootScreen.IndexOf("Non-System", StringComparison.OrdinalIgnoreCase) >= 0;
                TestContext.Out.WriteLine($"[BootC] bootedC={bootedC} bootFailure={bootFailure}");

                Assert.That(mbrSig, Is.True, "MBR has no 0x55AA signature — FDISK did not write a valid partition table");
                Assert.That(activeFlag, Is.EqualTo(0x80), "partition is NOT marked active — MBR bootstrap won't boot it");
                Assert.That(bootSig, Is.True, "partition boot sector has no 0x55AA — FORMAT /S did not write a boot sector");
                Assert.That(bootFailure, Is.False, "BIOS reported a disk boot failure booting C:");
            }
            finally
            {
                try { File.Delete(hdd); } catch (IOException) { }
            }
        }
    }
}
