//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.CPU.MC68K;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Diagnostic: mount the copy-protected <c>Dungeon Master.stx</c> (PASTI) image — which
    /// routes to the STX controller instead of the standard WD17XX path — and boot it on the
    /// plain ST and the Mega ST, reporting the CPU exception profile so we can see whether
    /// the weak-bit protection is satisfied (the disk loads) rather than panic-looping.
    /// </summary>
    [TestFixture, Explicit("Diagnostic — boots the real Dungeon Master .stx; run on demand.")]
    public class AtariStStxBootDiagnostic
    {
        private const int BootChunk = 20_000_000;
        private const int BootChunks = 8;
        private const int PanicLoopThreshold = 50;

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

        private static string StxPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks", "Dungeon Master.stx");

        [Test]
        public void BootDungeonMasterStx_OnPlainST()
        {
            RunStxBoot(() => new AtariSTMachine("1040", null), "Atari ST (1040)");
        }

        [Test]
        public void BootDungeonMasterStx_OnMegaST()
        {
            RunStxBoot(() => new AtariMegaSTMachine("MEGA2", null), "Mega ST (2 MB)");
        }

        private static void RunStxBoot(Func<AtariSTMachine> factory, string label)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = StxPath();
            if (!File.Exists(disk)) Assert.Ignore($"Dungeon Master.stx not present at {disk}");

            AtariSTMachine machine = factory();
            Assert.That(machine.LoadTosRom(emutos), Is.True, "EmuTOS must load");
            machine.Reset();

            // Mounting a .stx routes to the STX controller (LooksLikeStx → MountStxDisk).
            bool mounted = machine.MountFile("floppy0", 0, disk, readOnly: true);
            Assert.That(mounted, Is.True, "the .stx image must mount on floppy0 unit 0 (drive A:)");

            int[] vectorCounts = new int[256];
            int exceptionTotal = 0;
            StringBuilder log = new StringBuilder();
            log.AppendLine($"=== {label} — boot Dungeon Master.stx ===");

            Mc68KExceptionEnteredHandler onException = (pc, handler, vector, fault) =>
            {
                exceptionTotal++;
                vectorCounts[vector]++;
            };
            machine.Cpu68000.ExceptionEntered += onException;

            try
            {
                for (int c = 0; c < BootChunks; c++)
                {
                    machine.Run(BootChunk);
                    if (vectorCounts[2] >= PanicLoopThreshold || vectorCounts[3] >= PanicLoopThreshold)
                    {
                        log.AppendLine($"[panic loop detected at chunk {c + 1}]");
                        break;
                    }
                }
            }
            finally
            {
                machine.Cpu68000.ExceptionEntered -= onException;
            }

            log.AppendLine($"total exceptions: {exceptionTotal}");
            log.AppendLine($"  bus errors (vec 2):     {vectorCounts[2]}");
            log.AppendLine($"  address errors (vec 3): {vectorCounts[3]}");
            log.AppendLine($"  TRAP #1 (GEMDOS):       {vectorCounts[33]}");
            log.AppendLine($"  TRAP #13 (BIOS):        {vectorCounts[45]}");
            log.AppendLine($"  TRAP #14 (XBIOS):       {vectorCounts[46]}");
            log.AppendLine($"final PC = 0x{machine.Cpu68000.State.PC:X6}");

            TestContext.Out.WriteLine(log.ToString());

            // The protection must not derail into a panic loop: a healthy boot keeps the
            // group-0 fault count low (EmuTOS's hardware probes), not hammering at vec 2/3.
            Assert.That(vectorCounts[2], Is.LessThan(PanicLoopThreshold),
                "Dungeon Master.stx must not bus-error-loop (protection / read path derail)");
            Assert.That(vectorCounts[3], Is.LessThan(PanicLoopThreshold),
                "Dungeon Master.stx must not address-error-loop");
        }
    }
}
