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
using RetroCore.Chips.Atari.Storage.Stx;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// Diagnostic: the floppy boot sector DOES auto-execute (proven elsewhere). This traces
    /// the actual instructions the boot sector runs from the disk buffer at <c>$1004</c> and
    /// shows exactly what it does — whether it loads a game or simply returns to TOS.
    /// </summary>
    /// <remarks>
    /// IMPORTANT lesson that motivated the rewrite of this diagnostic:
    ///  - A STATIC disassembly from a fixed start address ($1004) is MISLEADING. The 68000
    ///    has variable-length instructions, so disassembling from the wrong alignment makes a
    ///    plain <c>RTS</c> ($4E75) disappear inside a bogus 4-byte <c>ORI.B</c>. The previous
    ///    version of this test did exactly that and produced the false conclusion that a "game
    ///    loader" was bailing for a hardware reason.
    ///  - The TRUTH (Secret of Monkey Island, Disk 1 [cr Medway Boys]): its boot sector is an
    ///    AVK 4.2 anti-virus IMMUNIZER, not a game loader. It is literally <c>BRA $103E</c>
    ///    then <c>RTS</c> — a no-op whose word-sum is rigged to <c>0x1234</c> so the sector
    ///    looks "executable". The ASCII string "IMMUNIZED WITH AVK 4.2; NO VIRUS!!" sits at
    ///    sector offset <c>0xFE</c>. Reaching the EmuTOS desktop is CORRECT: this cracked disk
    ///    is launched by double-clicking MONKEY.PRG from the desktop.
    ///
    /// So this diagnostic now traces ACTUALLY-EXECUTED instructions (disassembling each at its
    /// real PC), dumps the live disk-buffer bytes, and hooks the CPU exception path — the only
    /// reliable way to see what a boot sector really does.
    /// </remarks>
    [TestFixture, Explicit("Diagnostic — traces the executed boot-sector instructions; run on demand.")]
    public class AtariStLoaderDisasmDiagnostic
    {
        // dskbufp — where EmuTOS reads the boot sector and (on checksum 0x1234) executes it.
        // Empirically stable at $1004 for this EmuTOS build + memory config.
        private const uint BootBuf = 0x1004;

        // Both disks' boot sectors begin "60 38" (BRA.B +0x38 — skip the BPB to the entry).
        private const byte BootSig0 = 0x60;
        private const byte BootSig1 = 0x38;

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

        private static string DiskFolder() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "AtariST", "Media", "Disks");

        [Test]
        public void Trace_MonkeyIsland_St()
        {
            // Expected: an AVK immunizer no-op (BRA;RTS) — reaching the desktop is correct.
            TraceBootLoader(
                Path.Combine(DiskFolder(),
                    "Secret of Monkey Island, The (1991)(LucasFilm Games)(Disk 1 of 4)[cr Medway Boys].st"),
                "Monkey Island Disk 1 (.st)");
        }

        [Test]
        public void Trace_DungeonMaster_Stx()
        {
            // The genuinely protected original — verify whether its boot sector really runs a
            // loader or, like the cracked Monkey disk, just returns to TOS.
            TraceBootLoader(
                Path.Combine(DiskFolder(), "Dungeon Master.stx"),
                "Dungeon Master (.stx)");
        }

        [Test]
        public void Trace_DungeonMaster_Stx_WithHdd()
        {
            // Repro of the interactive start-atarist.bat panic: same as above but with the ACSI
            // hard disk (drive C:) mounted before boot — that is the only material difference
            // between the clean diagnostic (which returns to TOS) and the SDL run (which panics
            // with an Address Error). If C: presence changes _drvbits / the loader's drive probe,
            // the fault reproduces here.
            TraceBootLoader(
                Path.Combine(DiskFolder(), "Dungeon Master.stx"),
                "Dungeon Master (.stx) + ACSI C:",
                mountAcsiHdd: true);
        }

        [Test]
        public void Trace_DungeonMaster_Stx_InteractiveSwap()
        {
            // Faithful repro of the SDL panic: HDD C: mounted, boot the TOS floppy to the
            // desktop, then swap A: to DM.stx and machine.reset — exactly what the user drove.
            TraceBootLoader(
                Path.Combine(DiskFolder(), "Dungeon Master.stx"),
                "Dungeon Master (.stx) — interactive HDD + TOS-swap + reset",
                mountAcsiHdd: true,
                swapFromTosFloppy: true);
        }

        [Test]
        public void Inventory_DungeonMaster_Stx()
        {
            // Census of DM's PASTI image: which protection mechanism does it actually use?
            // This decides whether a timing-driven read is even relevant — if DM has zero
            // variable-time sectors, its protection is purely weak-bit (already implemented).
            string disk = Path.Combine(DiskFolder(), "Dungeon Master.stx");
            if (!File.Exists(disk)) Assert.Ignore($"Disk not present at {disk}");

            StxDiskImage img = StxDiskImage.Parse(File.ReadAllBytes(disk));

            int sectors = 0, fuzzy = 0, variableTime = 0, rnf = 0, crc = 0, nonZeroReadTime = 0, trackImages = 0;
            for (int t = 0; t < img.TrackCount; t++)
            {
                StxTrack track = img[t];
                if (track.HasTrackImage) trackImages++;
                for (int s = 0; s < track.SectorCount; s++)
                {
                    StxSector sec = track[s];
                    sectors++;
                    if (sec.HasFuzzyBits) fuzzy++;
                    if (sec.HasVariableTime) variableTime++;
                    if (sec.IsRecordNotFound) rnf++;
                    if (sec.HasCrcError) crc++;
                    if (sec.ReadTime != 0) nonZeroReadTime++;
                }
            }

            StringBuilder log = new StringBuilder();
            log.AppendLine("=== Dungeon Master.stx — protection census ===");
            log.AppendLine($"version={img.Version} imagingTool=0x{img.ImagingTool:X4} revision={img.Revision}");
            log.AppendLine($"tracks={img.TrackCount}  sectors={sectors}");
            log.AppendLine($"fuzzy (weak-bit) sectors : {fuzzy}");
            log.AppendLine($"variable-time sectors    : {variableTime}");
            log.AppendLine($"record-not-found sectors : {rnf}");
            log.AppendLine($"intentional-CRC sectors  : {crc}");
            log.AppendLine($"sectors w/ ReadTime!=0   : {nonZeroReadTime}");
            log.AppendLine($"tracks with a raw image  : {trackImages}");
            log.AppendLine();
            // Only VARIABLE-BIT-WIDTH sectors (FlagVariableTime → StxSector.TimingData) drive a
            // timing-paced read. A non-zero ReadTime alone is just the imager's recorded read
            // duration for one sector — NOT a per-byte timing table — so it cannot feed a
            // timing-driven DRQ cadence.
            if (variableTime == 0)
            {
                log.AppendLine(">>> DM has ZERO variable-time sectors → there is NO TimingData to pace a read with. "
                               + "A timing-driven STX read would NOT change DM's boot. DM's protection is the "
                               + "single weak-bit + CRC sector, already implemented.");
                if (nonZeroReadTime > 0)
                    log.AppendLine($"    (note: {nonZeroReadTime} sector(s) carry a non-zero ReadTime scalar — recorded "
                                   + "read duration, not a variable-bit-width timing table.)");
            }
            else
                log.AppendLine($">>> DM HAS {variableTime} variable-time sector(s) → a timing-driven read is relevant.");

            // BOOT-SECTOR BPB dump — the geometry EmuTOS parses from DM.stx to compute the
            // filesystem layout (sectors/cluster, dir size, FAT size). If sectors/cluster (spc)
            // disagrees with the count=2 our DMA issues, or fields are non-standard, that drives
            // EmuTOS's recno/buffer math. Boot sector = track 0 side 0, IdSector 1.
            {
                StxTrack? t0 = img.FindTrack(0, 0);
                StxSector? boot = null;
                if (t0 != null)
                    for (int s = 0; s < t0.SectorCount; s++)
                        if (t0[s].IdSector == 1) { boot = t0[s]; break; }
                log.AppendLine();
                if (boot == null) log.AppendLine("--- boot sector (track0/sect1): NOT FOUND ---");
                else
                {
                    byte[] d = boot.Data.ToArray();
                    ushort Lo(int o) => (ushort)(d[o] | (d[o + 1] << 8)); // BPB fields are little-endian
                    log.AppendLine("--- boot-sector BPB (little-endian) ---");
                    log.AppendLine($"  bps(bytes/sector)   @0x0B = {Lo(0x0B)}");
                    log.AppendLine($"  spc(sectors/cluster)@0x0D = {d[0x0D]}");
                    log.AppendLine($"  res(reserved sects) @0x0E = {Lo(0x0E)}");
                    log.AppendLine($"  nfats               @0x10 = {d[0x10]}");
                    log.AppendLine($"  ndirs(dir entries)  @0x11 = {Lo(0x11)}");
                    log.AppendLine($"  nsects(total)       @0x13 = {Lo(0x13)}");
                    log.AppendLine($"  media               @0x15 = 0x{d[0x15]:X2}");
                    log.AppendLine($"  spf(sectors/FAT)    @0x16 = {Lo(0x16)}");
                    log.AppendLine($"  spt(sectors/track)  @0x18 = {Lo(0x18)}");
                    log.AppendLine($"  nsides              @0x1A = {Lo(0x1A)}");
                    log.AppendLine($"  first 2 bytes (BRA) = 0x{d[0]:X2}{d[1]:X2}  (executable boot if cksum==$1234)");
                }
            }

            // Per-sector descriptor dump of the FAT/directory tracks (track 0, both sides) — the
            // decisive evidence for the sector-SELECTION bug: duplicate IDs, bad-CRC same-ID
            // siblings, or non-512 sizes here mean a normal FAT read served by first-match-by-ID
            // returns a protection sector's bytes.
            for (int side = 0; side < 2; side++)
            {
                StxTrack? t0 = img.FindTrack(0, side);
                log.AppendLine();
                if (t0 == null) { log.AppendLine($"--- track 0 side {side}: (no track) ---"); continue; }
                log.AppendLine($"--- track 0 side {side}: {t0.SectorCount} sectors, trackImage={t0.HasTrackImage} ---");
                for (int s = 0; s < t0.SectorCount; s++)
                {
                    StxSector sec = t0[s];
                    log.AppendLine(
                        $"  [{s,2}] IdTrack={sec.IdTrack,3} IdSector={sec.IdSector,3} IdSize={sec.IdSize} "
                        + $"size={sec.SectorSize,4} fdcStatus=0x{sec.FdcStatus:X2} "
                        + $"fuzzy={(sec.HasFuzzyBits ? 1 : 0)} crc={(sec.HasCrcError ? 1 : 0)} "
                        + $"rnf={(sec.IsRecordNotFound ? 1 : 0)} bitPos={sec.BitPosition}");
                }
            }

            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Boots EmuTOS with the given disk, waits for the boot sector to land in the disk
        /// buffer, then single-steps and disassembles every instruction the boot sector
        /// actually executes — dumping the live buffer bytes and any CPU exception it triggers.
        /// </summary>
        /// <param name="diskPath">
        /// Full path to the <c>.st</c> / <c>.stx</c> disk image to boot.
        /// </param>
        /// <param name="label">
        /// Human-readable label for the trace header.
        /// </param>
        /// <param name="mountAcsiHdd">
        /// When <see langword="true"/>, mount the ACSI hard-disk image (drive C:) before boot —
        /// mirrors the <c>start-atarist.bat</c> setup so an HDD-dependent fault reproduces.
        /// </param>
        /// <param name="swapFromTosFloppy">
        /// When <see langword="true"/>, faithfully reproduce the interactive SDL sequence: boot
        /// with a plain TOS floppy first, then swap drive A: to <paramref name="diskPath"/> and
        /// <c>Reset()</c> — i.e. mount-over-running-floppy then reset, not a fresh cold mount.
        /// </param>
        private static void TraceBootLoader(string diskPath, string label,
            bool mountAcsiHdd = false, bool swapFromTosFloppy = false)
        {
            byte[] emutos = LoadEmuTosOrIgnore();
            if (!File.Exists(diskPath)) Assert.Ignore($"Disk not present at {diskPath}");

            AtariSTMachine machine = new AtariSTMachine("1040", null);
            Assert.That(machine.LoadTosRom(emutos), Is.True);
            machine.Reset();

            // Optionally mount the ACSI hard disk (drive C:) exactly as start-atarist.bat does.
            if (mountAcsiHdd)
            {
                string hdd = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "RetroCore", "Machines", "AtariST", "HardDisks", "sdcard-acsi.img");
                if (File.Exists(hdd))
                    machine.MountFile("acsi0", 0, hdd, readOnly: false);
            }

            // Reproduce the interactive disk-swap: boot a TOS floppy to the desktop, then swap
            // drive A: to the target image and reset — the path the user actually drove.
            if (swapFromTosFloppy)
            {
                string tos = Path.Combine(DiskFolder(), "ST_UK-_ca026249-002 rev d_1987.ST");
                if (File.Exists(tos))
                {
                    Assert.That(machine.MountFile("floppy0", 0, tos, readOnly: true), Is.True);
                    for (int i = 0; i < 40_000; i++) machine.Run(200);   // boot to the desktop
                }
            }

            Assert.That(machine.MountFile("floppy0", 0, diskPath, readOnly: true), Is.True);
            if (swapFromTosFloppy) machine.Reset();   // the interactive machine.reset after the swap

            // Capture CPU exceptions, but ONLY while the boot sector is executing — a gate flag
            // (set after phase 2) keeps EmuTOS's own cold-boot hardware probing out of the log.
            // EmuTOS deliberately traps illegal-instruction / bus-error while detecting optional
            // hardware ($FF82xx blitter, $FFFAxx MFP, …); those ROM-PC faults are NOT loader
            // bugs and would otherwise swamp the real signal.
            bool captureExceptions = false;
            List<string> exceptions = new List<string>();
            // First Address/Bus error seen while the loader is in control — this is the crash
            // (EmuTOS panics on it). Single-element arrays so the lambda can mutate them.
            int[] faultVector = { -1 };
            uint[] faultPc = { 0 };
            uint[] faultAddr = { 0 };
            machine.Cpu68000.ExceptionEntered += (pcAtEntry, handlerPc, vectorNumber, faultAddress) =>
            {
                if (!captureExceptions) return;
                if (exceptions.Count < 40)
                    exceptions.Add($"vec {vectorNumber} ({VectorName(vectorNumber)}) at pc=0x{pcAtEntry:X6}"
                                   + $" → handler 0x{handlerPc:X6} fault=0x{faultAddress:X6}");
                // Bus Error (2) / Address Error (3) = the fatal fault. Latch the first one.
                if (faultVector[0] < 0 && (vectorNumber == 2 || vectorNumber == 3))
                {
                    faultVector[0] = vectorNumber;
                    faultPc[0] = pcAtEntry;
                    faultAddr[0] = faultAddress;
                }
            };

            // Phase 1: coarse-run until the DMA has delivered the boot sector into the disk
            // buffer (its first word becomes "60 38"). This is format-agnostic — both the WD
            // (.st) and the STX-overlay (.stx) paths DMA the sector into the same $1004 buffer.
            // The 64-instruction granularity leaves a wide margin before EmuTOS finishes the
            // ~256-word checksum loop and calls regsafe_call(dskbufp).
            bool bootInBuf = false;
            for (int i = 0; i < 2_000_000 && !bootInBuf; i++)
            {
                machine.Run(64);
                if (machine.Cpu68000.ReadByteForDebugger(BootBuf) == BootSig0
                    && machine.Cpu68000.ReadByteForDebugger(BootBuf + 1) == BootSig1)
                    bootInBuf = true;
            }

            // Phase 2: fine-step until PC enters the boot buffer (regsafe_call has fired).
            bool loaderRunning = false;
            for (int i = 0; i < 400_000 && !loaderRunning; i++)
            {
                machine.Run(1);
                uint pc = machine.Cpu68000.State.PC;
                if (pc >= BootBuf && pc < BootBuf + 0x600) loaderRunning = true;
            }

            // From here on, the boot sector is in control — record its exceptions only.
            captureExceptions = true;

            StringBuilder log = new StringBuilder();
            log.AppendLine($"=== {label}: boot-sector execution trace ===");
            log.AppendLine($"boot sector in buffer={bootInBuf}, loader executing={loaderRunning}");
            log.AppendLine($"entry PC = 0x{machine.Cpu68000.State.PC:X6}");

            // Live hex dump of the boot buffer as the CPU sees it (the ground truth — not a
            // static disassembly). 96 bytes is enough to spot the BRA target + an RTS / TRAP.
            log.AppendLine("--- live disk-buffer bytes $1004..$1063 (as executed) ---");
            DumpMemory(machine, log, BootBuf, 96);

            // Phase 3: trace ACTUALLY-EXECUTED instructions. Disassemble each at its real PC
            // (correct alignment), follow ROM excursions (BIOS/GEMDOS traps) without spamming
            // the log, and stop when the loader either bails back to TOS or clearly does work.
            log.AppendLine("--- executed-instruction trace (low-RAM only; ROM excursions summarised) ---");
            var dis = machine.Cpu68000.DebuggerDisassembler;
            int lowRamExecuted = 0;
            int romExcursions = 0;
            int stepsInRom = 0;
            bool inRomNow = machine.Cpu68000.State.PC >= 0x400000;
            uint lastLowRamPc = 0;
            bool bailed = false;
            // Coarse region tracker (64 KB granularity) so a relocate-and-jump shows up in the
            // log even after the per-instruction log cap — the loader copying itself elsewhere
            // and running there is the most telling thing a boot loader does.
            uint lastRegion = 0xFFFFFFFF;
            // Ring of the most recent low-RAM PCs so that, when the loader finally faults, we can
            // print the trail of instructions that led straight into the bad pointer.
            const int RingSize = 64;
            uint[] recentPc = new uint[RingSize];
            int recentIdx = 0;
            bool faultDumped = false;

            for (int step = 0; step < 60_000_000; step++)
            {
                // Did the loader just take an Address/Bus error? Dump the trail and stop — this
                // is the EmuTOS panic the user saw.
                if (faultVector[0] >= 0 && !faultDumped)
                {
                    faultDumped = true;
                    log.AppendLine();
                    log.AppendLine($"*** FATAL: vec {faultVector[0]} ({VectorName((byte)faultVector[0])}) "
                                   + $"at pc=0x{faultPc[0]:X6} fault-addr=0x{faultAddr[0]:X6} "
                                   + $"after {lowRamExecuted} low-RAM instructions ***");
                    log.AppendLine("--- last executed low-RAM PCs leading to the fault (oldest→newest) ---");
                    if (dis != null)
                    {
                        for (int k = 0; k < RingSize; k++)
                        {
                            uint rp = recentPc[(recentIdx + k) % RingSize];
                            if (rp == 0) continue;
                            log.AppendLine($"  0x{rp:X6}: {dis.DisassembleSingleInstruction(rp)}");
                        }
                    }
                    break;
                }

                uint pc = machine.Cpu68000.State.PC;
                bool inRam = pc < 0x400000;

                if (inRam)
                {
                    if (inRomNow) { inRomNow = false; }   // returned from a ROM excursion
                    stepsInRom = 0;
                    lastLowRamPc = pc;
                    lowRamExecuted++;
                    recentPc[recentIdx] = pc;
                    recentIdx = (recentIdx + 1) % RingSize;

                    // Note every time low-RAM execution enters a new 64 KB region.
                    uint region = pc & 0xFFFF0000;
                    if (region != lastRegion)
                    {
                        lastRegion = region;
                        log.AppendLine($"  [enters region 0x{region:X6} at instruction #{lowRamExecuted}, pc 0x{pc:X6}]");
                    }

                    // Log the first 120 executed low-RAM instructions, correctly aligned.
                    if (lowRamExecuted <= 120 && dis != null)
                    {
                        string text = dis.DisassembleSingleInstruction(pc);
                        log.AppendLine($"  0x{pc:X6}: {text}");
                    }
                }
                else
                {
                    if (!inRomNow) { inRomNow = true; romExcursions++; }
                    stepsInRom++;
                    // The loader RTS'd back into the EmuTOS bootstrap and never came back to
                    // RAM: it has finished / bailed. (A real loader returns to its own RAM code
                    // after each trap; staying in ROM this long means it is done.)
                    if (lowRamExecuted > 0 && stepsInRom > 200_000)
                    {
                        bailed = true;
                        break;
                    }
                }

                machine.Run(1);
            }

            log.AppendLine();
            log.AppendLine($"low-RAM instructions executed: {lowRamExecuted}");
            log.AppendLine($"ROM excursions (trap calls / returns): {romExcursions}");
            log.AppendLine($"last low-RAM PC: 0x{lastLowRamPc:X6}");
            log.AppendLine($"returned to TOS / finished: {bailed} (final PC 0x{machine.Cpu68000.State.PC:X6})");
            log.AppendLine();
            if (exceptions.Count == 0)
                log.AppendLine("CPU exceptions during boot sector: none");
            else
            {
                log.AppendLine($"CPU exceptions during boot sector: {exceptions.Count}");
                for (int i = 0; i < exceptions.Count; i++)
                    log.AppendLine($"  {exceptions[i]}");
            }

            // Interpretation hint for whoever reads the trace.
            if (lowRamExecuted <= 4 && exceptions.Count == 0)
                log.AppendLine(
                    ">>> VERDICT: boot sector is a NO-OP (a few instructions then RTS). Not a game "
                    + "loader — reaching the desktop is correct hardware behaviour (e.g. an AVK "
                    + "immunizer / cracked desktop-launch disk).");
            else if (lowRamExecuted > 50)
                log.AppendLine(
                    ">>> VERDICT: boot sector runs a real loader (many executed instructions). If it "
                    + "still reaches the desktop, investigate the specific check / sector load that fails.");

            TestContext.Out.WriteLine(log.ToString());
        }

        private static void DumpMemory(AtariSTMachine machine, StringBuilder log, uint start, int count)
        {
            for (int row = 0; row < count; row += 16)
            {
                StringBuilder line = new StringBuilder();
                line.Append($"  0x{start + (uint)row:X6}: ");
                for (int col = 0; col < 16 && row + col < count; col++)
                    line.Append($"{machine.Cpu68000.ReadByteForDebugger(start + (uint)(row + col)):X2} ");
                log.AppendLine(line.ToString().TrimEnd());
            }
        }

        private static string VectorName(byte vector)
        {
            switch (vector)
            {
                case 2: return "Bus Error";
                case 3: return "Address Error";
                case 4: return "Illegal Instruction";
                case 5: return "Zero Divide";
                case 6: return "CHK";
                case 7: return "TRAPV";
                case 8: return "Privilege Violation";
                case 9: return "Trace";
                case 10: return "Line-A";
                case 11: return "Line-F";
                default:
                    if (vector >= 32 && vector <= 47) return $"TRAP #{vector - 32}";
                    return "exception";
            }
        }
    }
}
