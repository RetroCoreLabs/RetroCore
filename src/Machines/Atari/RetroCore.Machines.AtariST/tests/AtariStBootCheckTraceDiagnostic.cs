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
    /// Diagnostic: pin down why EmuTOS doesn't auto-execute a bootable floppy boot sector.
    /// EmuTOS's bootcheck() compares the boot-sector checksum against 0x1234 at known ROM
    /// addresses (CMPI.W #$1234,Dn). We run until the boot-sector FDC read happens, then
    /// single-step watching for those compare PCs — capturing the data register (the
    /// computed checksum) tells us whether bootcheck is even reached and what it sees.
    /// </summary>
    [TestFixture, Explicit("Diagnostic — single-steps EmuTOS to the boot checksum compare; run on demand.")]
    public class AtariStBootCheckTraceDiagnostic
    {
        // CMPI.W #$1234,D0 at $E028F8 and CMPI.W #$1234,D4 at $E06082 — the boot-checksum
        // compares found by scanning the EmuTOS ROM.
        private const uint Cmp1 = 0xE028F8;
        private const uint Cmp2 = 0xE06082;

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

        private static string DiskPath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks",
            "Secret of Monkey Island, The (1991)(LucasFilm Games)(Disk 1 of 4)[cr Medway Boys].st");

        [Test]
        public void TraceBootChecksumCompare()
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            string disk = DiskPath();
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();
            Assert.That(machine.MountFile("floppy0", 0, disk, readOnly: true), Is.True);

            bool bootReadSeen = false;
            machine.FDC.OnCommandTrace += (cmd, track, sector, status) =>
            {
                // The boot read is a single Read Sector of sector 1 at track 0.
                if (cmd == 0x80 && track == 0 && sector == 1) bootReadSeen = true;
            };

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== Monkey Island — trace EmuTOS bootcheck checksum compare ===");

            // Phase 1: run in FINE chunks until the boot-sector read happens, so we don't
            // overshoot the compute_cksum + compare that follow within the same window.
            int chunksToRead = 0;
            for (; chunksToRead < 600_000 && !bootReadSeen; chunksToRead++)
                machine.Run(200);
            log.AppendLine($"boot read seen: {bootReadSeen} (after {chunksToRead} x 200)");

            // Phase 2: single-step, watching for the checksum-compare PCs. compute_cksum runs
            // shortly after the read, so a bounded single-step window catches it.
            int hits1 = 0, hits2 = 0;
            uint d0AtCmp1 = 0, d4AtCmp2 = 0;
            int steps = 0;
            const int MaxSteps = 600_000;
            bool sawCompare = false;
            int stepsAfterCompare = -1;
            bool bootSectorExecuted = false;
            uint bootExecPc = 0;
            uint minPcAfterCompare = 0xFFFFFFFF;
            for (; steps < MaxSteps; steps++)
            {
                uint pc = machine.Cpu68000.State.PC;
                if (pc == Cmp1) { hits1++; if (hits1 == 1) { d0AtCmp1 = machine.Cpu68000.State.D0; sawCompare = true; stepsAfterCompare = 0; } }
                else if (pc == Cmp2) { hits2++; if (hits2 == 1) d4AtCmp2 = machine.Cpu68000.State.D4; }

                if (sawCompare)
                {
                    stepsAfterCompare++;
                    if (pc < minPcAfterCompare) minPcAfterCompare = pc;
                    // The boot sector executes from dskbufp (~$1004, low RAM). If regsafe_call
                    // fires, PC visits low RAM shortly after the (passing) checksum compare.
                    if (pc < 0x400000 && !bootSectorExecuted)
                    {
                        bootSectorExecuted = true;
                        bootExecPc = pc;
                    }
                }
                machine.Run(1);
            }

            log.AppendLine($"single-stepped {steps} instructions");
            log.AppendLine($"CMPI #$1234,D0 @ $E028F8 hits = {hits1}" + (hits1 > 0 ? $", D0 first = 0x{d0AtCmp1 & 0xFFFF:X4}" : ""));
            log.AppendLine($"CMPI #$1234,D4 @ $E06082 hits = {hits2}" + (hits2 > 0 ? $", D4 first = 0x{d4AtCmp2 & 0xFFFF:X4}" : ""));
            if (sawCompare)
            {
                log.AppendLine($"checksum compare PASSED (D0=0x{d0AtCmp1 & 0xFFFF:X4}); single-stepped {stepsAfterCompare} more instructions");
                log.AppendLine($"min PC after compare = 0x{minPcAfterCompare:X6}");
                if (bootSectorExecuted)
                    log.AppendLine($">>> BOOT SECTOR EXECUTED — PC reached low RAM 0x{bootExecPc:X6} (regsafe_call fired)");
                else
                    log.AppendLine(">>> checksum matched 0x1234 but PC NEVER reached low RAM — regsafe_call(dskbufp) did NOT execute the boot sector");
            }
            else
                log.AppendLine(">>> NEITHER checksum compare reached — bootcheck() not called (boot gated BEFORE the checksum)");

            TestContext.Out.WriteLine(log.ToString());
        }
    }
}
