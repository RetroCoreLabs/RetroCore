//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Diagnostic: determine whether EmuTOS auto-executes a bootable floppy boot sector
    /// (word-sum 0x1234). Boots with a bootable game disk mounted and samples the CPU PC
    /// across the boot, classifying each sample as ROM ($E00000+) vs low RAM (where an
    /// executed boot sector / game loader runs). If EmuTOS hands control to the boot
    /// sector, the PC visits low RAM; if it never leaves ROM, EmuTOS is NOT auto-booting
    /// the floppy.
    /// </summary>
    [TestFixture, Explicit("Diagnostic — traces boot-sector execution; run on demand.")]
    public class AtariStBootSectorExecDiagnostic
    {
        // Sample at a fine granularity so a transient boot-sector hand-off is caught.
        private const int SampleChunk = 25_000;   // fine — catch a brief boot-sector hand-off
        private const int SampleCount = 900;       // ~22.5 M instructions total

        private static byte[] LoadEmuTosOrIgnore()
        {
            string romFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RetroCore", "Machines", "AtariST", "ROMs");
            foreach (string name in new[] { "emutos.img", "etos256uk.img", "etos256us.img", "emutos-us.img" })
            {
                string c = Path.Combine(romFolder, name);
                if (File.Exists(c)) { byte[] b = File.ReadAllBytes(c); if (b.Length == 256 * 1024) return b; }
            }
            Assert.Ignore($"No 256 KB EmuTOS image in {romFolder}.");
            return Array.Empty<byte>();
        }

        private static string MonkeyIslandPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks",
            "Secret of Monkey Island, The (1991)(LucasFilm Games)(Disk 1 of 4)[cr Medway Boys].st");

        [Test]
        public void FdcDelivers_BootSector_WithCorrectChecksum()
        {
            // Drive the machine's real FDC+DMA to read the boot sector (track 0/side 0/
            // sector 1) the way EmuTOS's flop_boot_read does, then checksum it. EmuTOS only
            // auto-executes the boot sector when this word-sum is 0x1234, so this proves
            // whether our hardware path delivers a bootable boot sector at all.
            string disk = MonkeyIslandPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True);

            // Side 0 (the boot sector is on side 0). The machine normally drives this from
            // the PSG; set it directly for the standalone read.
            machine.FDC.SetSide(0);

            uint ramAddr = 0x00010000;   // free RAM target for the DMA
            // Program the DMA: address, sector count = 1, read direction.
            machine.DMA.WriteByte(0xFF8609, (byte)((ramAddr >> 16) & 0xFF));
            machine.DMA.WriteByte(0xFF860B, (byte)((ramAddr >> 8) & 0xFF));
            machine.DMA.WriteByte(0xFF860D, (byte)(ramAddr & 0xFF));
            machine.DMA.WriteByte(0xFF8606, 0x00);   // sector-count register select (mode hi)
            machine.DMA.WriteByte(0xFF8607, 0x10);
            machine.DMA.WriteByte(0xFF8604, 0x00);   // sector count = 1
            machine.DMA.WriteByte(0xFF8605, 0x01);
            machine.DMA.WriteByte(0xFF8606, 0x00);   // back to FDC-register access, read mode
            machine.DMA.WriteByte(0xFF8607, 0x00);

            // FDC: restore to track 0, select sector 1, read sector.
            machine.FDC.Write(0, 0x08);   // Restore
            machine.FDC.Write(2, 1);      // Sector register = 1
            machine.FDC.Write(0, 0x80);   // Read Sector (single)

            // The boot sector should now be in RAM at ramAddr; checksum it the EmuTOS way.
            ushort sum = WordSum(machine, ramAddr, 512);
            byte[] head = new byte[8];
            for (int k = 0; k < 8; k++) head[k] = machine.Cpu68000.ReadByteForDebugger(ramAddr + (uint)k);

            TestContext.Out.WriteLine("=== boot sector read straight from the FDC+DMA ===");
            TestContext.Out.WriteLine($"word-sum = 0x{sum:X4} (EmuTOS auto-boots only on 0x1234)");
            TestContext.Out.WriteLine($"first 8 bytes: {BitConverter.ToString(head)}");

            Assert.That(sum, Is.EqualTo((ushort)0x1234),
                "the FDC must deliver a boot sector whose word-sum is 0x1234, or EmuTOS will not auto-boot it");
        }

        [Test]
        public void CaptureBootSectorChecksum_MonkeyIsland()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = MonkeyIslandPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True);

            // dskbufp is allocated early and stable; watch the 512 bytes there for the
            // boot-sector read and record the word-sum EmuTOS would compute (it executes
            // only on 0x1234). Fine granularity to catch the early boot read.
            const uint dskbufp = 0x1004;
            bool saw1234 = false;
            int firstChunkWith1234 = -1;
            int firstBootLooking = -1;
            ushort firstBootSum = 0;
            byte[] firstBootHead = new byte[8];

            for (int i = 0; i < 300; i++)
            {
                machine.Run(100_000);
                ushort sum = WordSum(machine, dskbufp, 512);
                byte b0 = machine.Cpu68000.ReadByteForDebugger(dskbufp);
                if (sum == 0x1234 && !saw1234) { saw1234 = true; firstChunkWith1234 = i; }
                // A boot sector usually starts with a BRA ($60xx) or jump; capture the first
                // time the buffer looks like one, with the checksum our FDC produced.
                if (firstBootLooking < 0 && (b0 == 0x60 || b0 == 0xE9 || b0 == 0x4E))
                {
                    firstBootLooking = i;
                    firstBootSum = sum;
                    for (int k = 0; k < 8; k++) firstBootHead[k] = machine.Cpu68000.ReadByteForDebugger(dskbufp + (uint)k);
                }
            }

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== Monkey Island — boot sector as our FDC delivers it (at dskbufp $1004) ===");
            log.AppendLine($"word-sum 0x1234 ever seen at $1004: {saw1234}" + (saw1234 ? $" (first at chunk {firstChunkWith1234})" : ""));
            if (firstBootLooking >= 0)
            {
                log.AppendLine($"first boot-looking buffer at chunk {firstBootLooking}, word-sum=0x{firstBootSum:X4} " +
                    $"(EmuTOS executes only on 0x1234)");
                log.AppendLine($"  first 8 bytes: {BitConverter.ToString(firstBootHead)}");
            }
            else log.AppendLine("no boot-looking buffer ever appeared at $1004");
            TestContext.Out.WriteLine(log.ToString());
        }

        private static ushort WordSum(AtariSTMachine m, uint addr, int bytes)
        {
            int sum = 0;
            for (int i = 0; i < bytes; i += 2)
            {
                int hi = m.Cpu68000.ReadByteForDebugger(addr + (uint)i);
                int lo = m.Cpu68000.ReadByteForDebugger(addr + (uint)i + 1);
                sum = (sum + ((hi << 8) | lo)) & 0xFFFF;
            }
            return (ushort)sum;
        }

        [Test]
        public void TraceBootSectorExecution_MonkeyIsland()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = MonkeyIslandPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True);

            // Capture the FDC command stream so we can see the boot-sector read (a single
            // Read Sector, cmd 0x80, sector 1 at track 0) and the STATUS it returns — an
            // error there makes EmuTOS's bootcheck() skip execution.
            int fdcCount = 0;
            StringBuilder fdcLog = new StringBuilder();
            machine.FDC.OnCommandTrace += (cmd, track, sector, status) =>
            {
                fdcCount++;
                if (fdcCount <= 30)
                    fdcLog.AppendLine($"  #{fdcCount,3} cmd={cmd:X2} trk={track} sec={sector} status={status:X2}");
            };

            int romSamples = 0;
            int lowRamSamples = 0;
            int cartSamples = 0;
            int otherSamples = 0;
            uint firstLowRamPc = 0;
            int firstLowRamSample = -1;
            uint minPc = 0xFFFFFFFF;

            for (int i = 0; i < SampleCount; i++)
            {
                machine.Run(SampleChunk);
                uint pc = machine.Cpu68000.State.PC;
                if (pc < minPc) minPc = pc;

                if (pc >= 0xE00000 && pc <= 0xE3FFFF) romSamples++;
                else if (pc >= 0xFA0000 && pc <= 0xFEFFFF) cartSamples++;
                else if (pc < 0x400000)
                {
                    lowRamSamples++;
                    if (firstLowRamSample < 0) { firstLowRamSample = i; firstLowRamPc = pc; }
                }
                else otherSamples++;
            }

            // _bootdev ($446, word) — the GEMDOS boot device EmuTOS chose.
            uint bootdev = (uint)((machine.Cpu68000.ReadByteForDebugger(0x446) << 8)
                                  | machine.Cpu68000.ReadByteForDebugger(0x447));
            // _dskbufp ($4C6, long) — the disk buffer EmuTOS reads the boot sector into.
            uint dskbufp = Read32(machine, 0x4C6);

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== Monkey Island boot — boot-sector execution trace ===");
            log.AppendLine($"samples: {SampleCount} (x{SampleChunk} instr)");
            log.AppendLine($"  ROM ($E0xxxx)      : {romSamples}");
            log.AppendLine($"  low RAM (<$400000) : {lowRamSamples}");
            log.AppendLine($"  cartridge ($FAxxxx): {cartSamples}");
            log.AppendLine($"  other              : {otherSamples}");
            log.AppendLine($"min PC seen   = 0x{minPc:X6}");
            log.AppendLine($"_bootdev ($446) = {bootdev}");
            log.AppendLine($"_dskbufp ($4C6) = 0x{dskbufp:X6}");
            if (firstLowRamSample >= 0)
                log.AppendLine($">>> FIRST low-RAM execution at sample {firstLowRamSample}, PC=0x{firstLowRamPc:X6} — boot sector / loader RAN");
            else
                log.AppendLine(">>> NO low-RAM execution — EmuTOS never handed control to the boot sector (stayed in ROM)");
            log.AppendLine($"total FDC commands: {fdcCount}");
            log.AppendLine("--- first 30 FDC commands (look for cmd=80 sec=1 trk=0 = boot read) ---");
            log.Append(fdcLog);

            TestContext.Out.WriteLine(log.ToString());
        }

        private static uint Read32(AtariSTMachine m, uint a)
        {
            uint b0 = m.Cpu68000.ReadByteForDebugger(a);
            uint b1 = m.Cpu68000.ReadByteForDebugger(a + 1);
            uint b2 = m.Cpu68000.ReadByteForDebugger(a + 2);
            uint b3 = m.Cpu68000.ReadByteForDebugger(a + 3);
            return (b0 << 24) | (b1 << 16) | (b2 << 8) | b3;
        }
    }
}
