//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Phase-A floppy boot: mount a PC-DOS boot floppy on the 286 and run the BIOS
    /// INT 19h → INT 13h → uPD765 → DMA-channel-2 → 0x7C00 → 0xAA55 → jump chain, then
    /// look for DOS coming up on the text page. Uses the same PC-DOS 3.30 image the
    /// PC/XT floppy test uses. Skips when the BIOS or image is absent.
    /// </summary>
    [TestFixture]
    public class PcAtFloppyBootTests
    {
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\72b53099-9b94-4e66-b8d8-0aad392ee7b8\scratchpad";

        private static readonly string[] FloppyCandidates =
        {
            @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCXT\pcdos330.img",
        };

        /// <summary>
        /// Regression anchor for the DEVICE-side POST. With the Award 286 BIOS, every test that
        /// depends on a chip behaving correctly now PASSes — interrupt controllers, CMOS, 640K +
        /// 4096K (4736K total, the 286 default since 2026-11-02) memory through protected mode — and POST reaches the CPU's
        /// processor-exception test. This locks those device gains so CPU-side work cannot
        /// silently regress them. WHEN the CPU's protected-mode/IOPL-NT fixes land and the
        /// exception test passes, UPDATE this to assert the DOS boot prompt instead.
        /// Skips when the Award ROM is absent (CI has no 86Box ROMs).
        /// </summary>
        [Test]
        public void Award286_passes_device_POST_through_protected_mode()
        {
            string[] romCandidates =
            {
                @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom",
                @"C:\Utils\86Box-Windows-64\roms\machines\award286\award.bin",
            };
            string? rom = null;
            for (int i = 0; i < romCandidates.Length; i++)
                if (File.Exists(romCandidates[i])) { rom = romCandidates[i]; break; }
            if (rom == null) Assert.Ignore("Award 286 ROM not found — device-POST anchor skipped.");

            string screen;
            PcAt286Machine machine = PcAtTestBios.New286(rom);
            machine.Reset();
            screen = string.Empty;
            // The processor-exception test is a reset-driven CHAIN of faults
            // (#BR → #UD → #GP → …) so it needs more cycles than the earlier
            // single-shot steps — run a wider budget and stop once the line
            // resolves to PASS/FAIL.
            for (int c = 0; c < 120; c++)   // up to 240M
            {
                machine.Run(2_000_000);
                screen = ReadCga(machine);
                if (screen.Contains("EXCEPTION INTERRUPTS") &&
                    (screen.Contains("INTERRUPTS........PASS") || screen.Contains("INTERRUPTS........FAIL")))
                    break;
                if (machine.RunState == MachineRunState.Halted) break;
            }

            // Device-dependent POST lines (the chips behaving correctly) + the protected-mode +
            // memory anchors, then the CPU exception test which must now PASS.
            Assert.That(screen, Does.Contain("INTERRUPT CONTROLLER"), "PIC test line absent — device POST regressed. See screen.");
            Assert.That(screen, Does.Contain("CMOS"), "RTC/CMOS test line absent — device POST regressed.");
            Assert.That(screen, Does.Contain("PROTECTED MODE"), "protected-mode test line absent — POST regressed.");
            Assert.That(screen, Does.Contain("04736K"), "4736K (640K+4096K, the 286 default since 2026-11-02) memory-in-protected-mode line absent — memory/DMA/addressing regressed.");
            // The 286 protected-mode exception chain (BOUND #BR → undefined-opcode #UD
            // via FF /7 → invalid-selector #GP → …) must complete. Regression lock for
            // the FF /7 #UD fix (InstructionsArithmetic.OpGroup5_FF_Rm_Word case 7).
            Assert.That(screen, Does.Match(@"PROCESSOR EXCEPTION INTERRUPTS\.+PASS"),
                "286 processor-exception POST must PASS. If this FAILs, a link in the exception chain stopped faulting (FF /7 #UD, invalid-selector #GP, …). Full screen:\n" + screen);
        }

        /// <summary>
        /// Regression lock for the uPD765 DSKCHG (disk-change line) fix. With a 360 KB image
        /// mounted in A: and the matching CMOS floppy-type byte (0x10 = type 1), the Award 286
        /// BIOS POST must NOT print "DISKETTE DRIVES OR TYPES MISMATCH ERROR - RUN SETUP".
        ///
        /// Before the fix the DIR (port 0x3F7) bit 7 was latched permanently high — the model
        /// asserted DSKCHG on mount and never cleared it — so POST's recalibrate-then-read-DIR
        /// drive-confirm probe always saw "media changed / drive unconfirmable" and reported
        /// the mismatch. The fix clears the per-drive change-line latch on a SEEK/RECALIBRATE
        /// with a disk present (and keeps it asserted for empty drives), so POST confirms the
        /// configured drive. Skips when the Award ROM is absent (CI has no 86Box ROMs).
        /// </summary>
        [Test]
        public void Award286_diskette_drives_mismatch_cleared()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("Award 286 ROM not staged — diskette-mismatch regression skipped.");
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img (360 KB) not found — diskette-mismatch regression skipped.");

            string finalScreen;
            // Marker first-appearance trackers (the four late-POST config errors + the F1 prompt).
            string[] markers = { "REFRESH TIMING", "EQUIPMENT CONFIGURATION", "DISKETTE DRIVES", "REAL TIME CLOCK", "PRESS F1" };
            long[] markerAt = new long[markers.Length];
            for (int i = 0; i < markerAt.Length; i++) markerAt[i] = -1;
            PcAt286Machine machine = PcAtTestBios.New286(rom);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True, "mount 360 KB image in A:");
            // Confirm the CMOS floppy-type byte agrees with the mounted media (drive A = type 1 = 360 KB).
            Assert.That(machine.Rtc.ReadRegisterDirect(0x10) & 0xF0, Is.EqualTo(0x10),
                "CMOS 0x10 high nibble must be 1 (360 KB) for the mounted image");
            machine.Reset();

            long total = 0; bool reachedF1 = false;
            for (int c = 0; c < 200 && !reachedF1; c++)   // up to ~1B instr; breaks at the F1 prompt
            {
                total += machine.Run(5_000_000);
                string screen = ReadCga(machine);
                for (int m = 0; m < markers.Length; m++)
                    if (markerAt[m] < 0 && screen.Contains(markers[m]))
                    {
                        markerAt[m] = total;
                        if (m == markers.Length - 1) reachedF1 = true;
                    }
                if (machine.RunState == MachineRunState.Halted) break;
                // POST is over and the disk has booted: DOS asks for the date. Without this stop
                // a clean POST (no F1 prompt) ran all 200 chunks, which since the chips move by
                // CPU cycles (2026-11-09) is many minutes of emulated time at the DOS prompt.
                if (screen.Contains("Enter new date")) break;
            }
            finalScreen = ReadCga(machine);

            // Evidence dump (the markers + the final screen) for the work log.
            StringBuilder mk = new StringBuilder();
            for (int m = 0; m < markers.Length; m++)
                mk.AppendLine($"  \"{markers[m]}\" first seen @ {(markerAt[m] < 0 ? "NEVER" : "instr " + markerAt[m])}");
            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-diskette-mismatch.txt"),
                    "=== Award 286 diskette-mismatch regression ===\n" + mk + "\nfinal screen:\n" + finalScreen);
            }
            catch (IOException) { }
            TestContext.Progress.WriteLine(mk.ToString());

            // The fix: the diskette mismatch error must NEVER appear.
            Assert.That(markerAt[2], Is.EqualTo(-1L),
                "\"DISKETTE DRIVES OR TYPES MISMATCH\" must NEVER appear after the DSKCHG fix. Markers:\n" + mk + "\nScreen:\n" + finalScreen);
        }

        /// <summary>
        /// Regression lock for the INSTALLED-BUT-EMPTY floppy drive. Booting the Award 286
        /// BIOS with NO diskette mounted must STILL detect drive A: (it is physically present
        /// per CMOS 0x10) and therefore must NOT print "DISKETTE DRIVES OR TYPES MISMATCH
        /// ERROR - RUN SETUP" (which forces an F1-to-continue). The physical drive answers the
        /// POST diskette-detect even with no media; only the diskette is absent.
        /// Skips when the Award ROM is absent (CI has no 86Box ROMs).
        /// </summary>
        [Test]
        public void Award286_no_floppy_mounted_still_detects_drive_no_mismatch()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("Award 286 ROM not staged — empty-drive regression skipped.");

            string finalScreen;
            bool sawMismatch = false;
            long mismatchAt = -1;

            // Exact user scenario (start-at.bat): a hard disk in C:, NO floppy in A:.
            // Drive A: is installed-but-empty; boot should reach C: (or DISK BOOT FAILURE)
            // without the diskette mismatch / F1 prompt.
            PcAt286Machine machine = PcAtTestBios.New286(rom);
            Assert.That(machine.MountHardDisk(0, new byte[10 * 1024 * 1024], "hd10.img"), Is.True, "mount blank 10 MB C:");
            Assert.That(machine.Fdc.IsDriveReady(0), Is.False, "no diskette → drive not ready");
            machine.Reset();

            long total = 0;
            for (int c = 0; c < 200; c++)   // up to ~1B instr
            {
                total += machine.Run(5_000_000);
                string s = ReadCga(machine);
                if (!sawMismatch && s.Contains("DISKETTE DRIVES")) { sawMismatch = true; mismatchAt = total; }
                // Stop once the POST reaches the F1 prompt (errors fire just before it) or halts.
                if (s.Contains("PRESS F1") || machine.RunState == MachineRunState.Halted) break;
                // A clean POST has no F1 prompt: it ends trying to boot, and with no disk the
                // BIOS says so. Without this stop the run went on for all 200 chunks, which since
                // the chips move by CPU cycles (2026-11-09) is many minutes of emulated time.
                if (s.Contains("DISK BOOT FAILURE")) break;
            }
            finalScreen = ReadCga(machine);

            // Evidence dump for the work log.
            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-no-floppy-mismatch.txt"),
                    $"sawMismatch={sawMismatch} @ {mismatchAt}\n\nfinal screen:\n" + finalScreen);
            }
            catch (IOException) { }
            TestContext.Progress.WriteLine(finalScreen);

            Assert.That(sawMismatch, Is.False,
                "\"DISKETTE DRIVES OR TYPES MISMATCH\" must NOT appear when booting with an installed-but-empty drive A:.\nScreen:\n" + finalScreen);
        }

        /// <summary>
        /// Diagnostic (Explicit): MEASURE the pre-boot delay when booting with NO floppy (empty
        /// installed A:) + a blank hard disk. Logs, per 1M-instruction chunk, the BIOS 18.2 Hz
        /// tick counter (0040:006C — gives emulated seconds), the decoded FDC command sequence
        /// (RECALIBRATE/READ/SENSE/SEEK) and how long the boot spends attempting A: before it
        /// gives up. Writes pcat-boot-delay.txt. This tells us whether the "10-second delay"
        /// the user sees is the floppy boot-attempt timeout and how many emulated seconds it is.
        /// </summary>
        [Test, Explicit]
        public void Diag_286_measure_no_floppy_boot_delay()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("Award 286 ROM not staged.");

            StringBuilder log = new StringBuilder();
            PcAt286Machine machine = PcAtTestBios.New286(rom);
            machine.MountHardDisk(0, new byte[10 * 1024 * 1024], "hd10.img"); // blank C:, no floppy

            // Decode the FDC command stream (writes to the DATA port 0x3F5), tagging each
            // command with the current BIOS tick so we see the retry cadence.
            int paramsRemaining = 0, cmd = 0, paramIdx = 0;
            byte[] p = new byte[9];
            System.Collections.Generic.List<string> fdcCmds = new System.Collections.Generic.List<string>();
            int recalibrates = 0, reads = 0, senses = 0, seeks = 0;
            System.Func<uint> tick = () => (uint)(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8) |
                                                  (machine.Bus.ReadMemory(0x46E) << 16) | (machine.Bus.ReadMemory(0x46F) << 24));
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port != 0x3F5 || !isWrite) return;
                if (paramsRemaining == 0)
                {
                    cmd = value & 0x1F; paramIdx = 0; p[0] = value;
                    if (cmd == 0x06 || cmd == 0x05) paramsRemaining = 8;
                    else if (cmd == 0x0F || cmd == 0x03) paramsRemaining = 2;
                    else if (cmd == 0x07 || cmd == 0x0A) paramsRemaining = 1;
                    else paramsRemaining = 0;
                    string nm = cmd switch { 0x07 => "RECALIBRATE", 0x06 => "READ", 0x08 => "SENSE-INT", 0x0F => "SEEK", 0x04 => "SENSE-DRV", 0x0A => "READ-ID", 0x03 => "SPECIFY", _ => "cmd" + cmd.ToString("X2") };
                    if (cmd == 0x07) recalibrates++;
                    if (cmd == 0x06) reads++;
                    if (cmd == 0x08) senses++;
                    if (cmd == 0x0F) seeks++;
                    if (fdcCmds.Count < 200) fdcCmds.Add($"  tick={tick(),5}  {nm} (drive {value & 3})");
                }
                else { paramIdx++; if (paramIdx < p.Length) p[paramIdx] = value; paramsRemaining--; }
            };

            machine.Reset();

            long total = 0; uint bootTick = 0; long postDoneInstr = -1, bootInstr = -1; uint postDoneTick = 0;
            for (int c = 0; c < 400; c++)
            {
                total += machine.Run(1_000_000);
                string s = ReadCga(machine);
                // POST reaches the F1 prompt (mismatch) OR completes to the boot attempt.
                if (postDoneInstr < 0 && (s.Contains("PRESS F1") || s.Contains("Starting") || s.Contains("DISK BOOT")))
                { postDoneInstr = total; postDoneTick = tick(); }
                if (bootInstr < 0 && s.Contains("DISK BOOT FAILURE")) { bootInstr = total; bootTick = tick(); break; }
                if (machine.RunState == MachineRunState.Halted) break;
            }

            uint endTick = tick();
            log.AppendLine("=== no-floppy boot-delay measurement ===");
            log.AppendLine($"instr total={total}  final tick(0040:006C)={endTick}  (~{endTick / 18.2:F1} emulated seconds since boot)");
            log.AppendLine($"POST-done @ instr {postDoneInstr} tick {postDoneTick} (~{postDoneTick / 18.2:F1}s)");
            log.AppendLine($"DISK BOOT FAILURE @ instr {bootInstr} tick {bootTick} (~{bootTick / 18.2:F1}s)");
            log.AppendLine($"delay POST→boot: {bootTick - postDoneTick} ticks = ~{(bootTick - postDoneTick) / 18.2:F1} emulated seconds");
            log.AppendLine($"FDC command tally: RECALIBRATE={recalibrates} READ={reads} SENSE-INT={senses} SEEK={seeks}");
            log.AppendLine("FDC command sequence (first 200):");
            log.AppendLine(string.Join("\n", fdcCmds));
            log.AppendLine("\nfinal screen:\n" + ReadCga(machine));

            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-boot-delay.txt"), log.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(log.ToString());
            Assert.Pass();
        }

        [Test]
        public void Boot_286_from_pcdos_floppy()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found — floppy boot skipped.");

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden)
                    resolved = true;
            if (!resolved) Assert.Ignore("No 286 BIOS resolved — floppy boot skipped.");

            byte[] floppy = File.ReadAllBytes(img!);
            Assert.That(machine.MountFloppy(0, floppy, "pcdos330.img"), Is.True, "failed to mount the DOS floppy in A:");
            Assert.That(machine.Fdc.IsDriveReady(0), Is.True, "drive A: should be ready");

            // Bus-debug trace: count BIOS I/O to the disk path + ring the FDC accesses.
            int fdcAccesses = 0, dmaAccesses = 0;
            System.Collections.Generic.List<string> fdcRing = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port >= 0x3F0 && port <= 0x3F7)
                {
                    fdcAccesses++;
                    fdcRing.Add($"  {(isWrite ? "OUT" : "IN ")} 0x{port:X3} {(isWrite ? "<=" : "=>")} 0x{value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}");
                    if (fdcRing.Count > 40) fdcRing.RemoveAt(0);
                }
                else if ((port <= 0x0F) || (port >= 0x80 && port <= 0x8F))
                {
                    dmaAccesses++;
                }
            };

            machine.Reset();
            string screen = string.Empty;
            long total = 0;
            bool dos = false;
            for (int c = 0; c < 120; c++)
            {
                total += machine.Run(2_000_000);
                screen = ReadCga(machine);
                // PC-DOS 3.30 sign-on: "Current date is …" / "Enter new date:" and the A> prompt.
                if (screen.Contains("Current date") || screen.Contains("Enter new date") ||
                    screen.Contains("COMMAND") || screen.Contains("A>") || screen.Contains("A:\\"))
                {
                    dos = true;
                    break;
                }
                if (machine.RunState == MachineRunState.Halted) break;
            }

            // Boot-sector check: INT 19h loads the boot sector to 0x7C00; a valid one
            // ends with the 0xAA55 signature at 0x7DFE.
            StringBuilder boot = new StringBuilder();
            for (uint a = 0x7C00; a < 0x7C10; a++) boot.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
            ushort sig = (ushort)(machine.Bus.ReadMemory(0x7DFE) | (machine.Bus.ReadMemory(0x7DFF) << 8));
            // Compare the whole loaded sector against the image to find where it diverges.
            int firstMismatch = -1, mismatches = 0;
            for (int i = 0; i < 512; i++)
            {
                if (machine.Bus.ReadMemory((uint)(0x7C00 + i)) != floppy[i])
                {
                    if (firstMismatch < 0) firstMismatch = i;
                    mismatches++;
                }
            }
            boot.Append($"\n   sector match: firstMismatch@0x{firstMismatch:X3} totalMismatches={mismatches}/512");
            StringBuilder memTail = new StringBuilder(), imgTail = new StringBuilder();
            for (uint a = 0x7DF0; a < 0x7E00; a++) memTail.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
            for (int i = 0x1F0; i < 0x200; i++) imgTail.Append(floppy[i].ToString("X2")).Append(' ');
            boot.Append($"\n   mem 0x7DF0: {memTail}\n   img 0x1F0: {imgTail}");

            string report =
                $"=== PC/AT 286 floppy boot ===\ninstr={total} state={machine.RunState} dos={dos} " +
                $"CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4} linear=0x{machine.Cpu80x86.LinearPC:X6}\n" +
                $"FDC port accesses: {fdcAccesses}   DMA/page accesses: {dmaAccesses}\n" +
                $"0x7C00: {boot}   sig@0x7DFE=0x{sig:X4} (want 0xAA55)\n" +
                "last FDC traffic:\n" + string.Join("\n", fdcRing) + "\n\n" + screen;
            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-floppy-boot.txt"), report);
            }
            catch (IOException) { }
            TestContext.Progress.WriteLine(screen);

            // Milestone (locked 2026-09-06): the 286 boots PC-DOS 3.30 from the floppy
            // and shows the DOS sign-on ("Current date" / "Enter new date" / A>). Once
            // DOS is up the boot-sector bytes at 0x7C00 are gone — DOS reuses that RAM —
            // so the byte checks below only make sense on the way to DOS, never after it.
            if (dos)
            {
                Assert.That(screen, Does.Contain("Current date").Or.Contain("Enter new date").Or.Contain("A>").Or.Contain("COMMAND").Or.Contain("A:\\"),
                    "dos flag set but the DOS sign-on is not on screen. See pcat-floppy-boot.txt.");
                return;
            }

            // Not at DOS yet: the BIOS INT 19h → INT 13h → uPD765 → DMA-channel-2
            // chain must at least have delivered the boot sector. The 0xEB JMP and the
            // "IBM" OEM string of the PC-DOS boot sector are at 0x7C00, and the FDC did
            // not spin (the DMA single-mode transfer completed — vs 248k accesses when
            // it stalled at one byte). A failure here means the boot went backwards.
            byte jmp = machine.Bus.ReadMemory(0x7C00);
            string oem = string.Concat(
                (char)machine.Bus.ReadMemory(0x7C03), (char)machine.Bus.ReadMemory(0x7C04), (char)machine.Bus.ReadMemory(0x7C05));
            Assert.That(jmp, Is.EqualTo((byte)0xEB), "boot-sector JMP not loaded at 0x7C00 — FDC/DMA read failed. See pcat-floppy-boot.txt.");
            Assert.That(oem, Is.EqualTo("IBM"), "boot-sector OEM name not delivered — DMA transfer corrupt. See pcat-floppy-boot.txt.");
            Assert.That(fdcAccesses, Is.LessThan(50000), "FDC spun without completing the read (DMA single-mode stall regressed).");
        }

        /// <summary>
        /// Diagnostic (Explicit): single-step the int 14h path and log every IF
        /// transition + STI/CLI/INT/IRET/RETF/POPF, to find exactly where the BIOS
        /// drops interrupts before its tick-wait settle delay.
        /// </summary>
        [Test, Explicit]
        public void Trace_286_int14_if_history()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden) resolved = true;
            if (!resolved) Assert.Ignore("No 286 BIOS resolved.");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True);

            bool armed = false;
            int c0pulses = 0;
            byte picImr = 0xFF;
            machine.Pit.OnClockOut += (byte id, bool s) => { if (id == 0 && !s) c0pulses++; };
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port == 0x2FB && isWrite) armed = true;   // COM2 DLAB = int 14h serial init start
                if (port == 0x21 && isWrite) picImr = value;  // master PIC interrupt mask
            };

            machine.Reset();
            // Run in small chunks until the int 14h serial init begins.
            int guard = 0;
            while (!armed && guard++ < 200000) machine.Run(2000);

            // Single-step, logging IF transitions + interrupt-flow opcodes.
            System.Collections.Generic.List<string> log = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> decisions = new System.Collections.Generic.List<string>();
            bool prevIf = machine.Cpu80x86.Registers.State.IF;
            for (int s = 0; s < 200000 && log.Count < 120; s++)
            {
                var stt = machine.Cpu80x86.Registers.State;
                uint lin = (uint)((stt.CS << 4) + stt.IP);
                byte op = machine.Bus.ReadMemory(lin);
                bool curIf = stt.IF;
                // Dispatcher SHALLOW/DEEP decision point (F000:F742 = cmp bx,[02E4]; jb DEEP).
                if (stt.CS == 0xF000 && stt.IP == 0xF742 && decisions.Count < 12)
                {
                    uint dsbase = (uint)(stt.DS << 4);
                    ushort e2 = (ushort)(machine.Bus.ReadMemory(dsbase + 0x02E2) | (machine.Bus.ReadMemory(dsbase + 0x02E3) << 8));
                    ushort e4 = (ushort)(machine.Bus.ReadMemory(dsbase + 0x02E4) | (machine.Bus.ReadMemory(dsbase + 0x02E5) << 8));
                    bool deep = stt.BX < e4;
                    decisions.Add($"  DS={stt.DS:X4} BX(=[02E2]+100)={stt.BX:X4} [02E2]={e2:X4} [02E4]={e4:X4} -> {(deep ? "DEEP(loses IF)" : "SHALLOW(keeps IF)")}");
                }
                bool flow = op == 0xFA || op == 0xFB || op == 0xCD || op == 0xCF || op == 0xCA || op == 0x9C || op == 0x9D || op == 0xCB;
                if (curIf != prevIf || flow)
                {
                    string mn = op switch { 0xFA => "CLI", 0xFB => "STI", 0xCD => "INT", 0xCF => "IRET", 0xCA => "RETF", 0xCB => "RETF", 0x9C => "PUSHF", 0x9D => "POPF", _ => "" };
                    log.Add($"  {stt.CS:X4}:{stt.IP:X4} op={op:X2} {mn,-5} IF={(prevIf ? 1 : 0)}->{(curIf ? 1 : 0)}");
                    prevIf = curIf;
                }
                machine.Run(1);
                // Stop once we're spinning in the tick-wait loop.
                var after = machine.Cpu80x86.Registers.State;
                if (after.CS == 0xF000 && (after.IP >= 0x41C0 && after.IP <= 0x4205) && !after.IF && s > 50) { log.Add("  --> reached tick-wait loop with IF=0"); break; }
            }
            int c0after = c0pulses;
            // Let it spin a bit more in the hang loop to see if counter 0 keeps pulsing.
            for (int k = 0; k < 50; k++) machine.Run(200000);
            string report = $"=== int 14h IF history ===\narmed={armed} finalCS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}\n" +
                $"counter-0 IRQ0 pulses: {c0after} (before hang-spin) -> {c0pulses} (after 10M more in hang loop)  PIC master IMR=0x{picImr:X2} (bit0=IRQ0 {( (picImr & 1) == 0 ? "ENABLED" : "MASKED")})\n" +
                $"dispatcher SHALLOW/DEEP decisions:\n{string.Join("\n", decisions)}\n\nIF history:\n" + string.Join("\n", log) + "\n";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-int14-if.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
        }

        /// <summary>
        /// Diagnostic (Explicit): bus-debug the SysVue DOS hang. Builds a per-port I/O
        /// histogram (which device the BIOS hammers) plus the ring of the last distinct
        /// I/O accesses with CS:IP — to find a device the BIOS polls for a status that
        /// never arrives.
        /// </summary>
        [Test, Explicit]
        public void Trace_286_sysvue_hang_io()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden) resolved = true;
            if (!resolved) Assert.Ignore("No 286 BIOS resolved.");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True);

            // Per-port read/write histograms + a ring of the last distinct I/O with CS:IP.
            System.Collections.Generic.Dictionary<ushort, int> reads = new System.Collections.Generic.Dictionary<ushort, int>();
            System.Collections.Generic.Dictionary<ushort, int> writes = new System.Collections.Generic.Dictionary<ushort, int>();
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                System.Collections.Generic.Dictionary<ushort, int> h = isWrite ? writes : reads;
                h.TryGetValue(port, out int n); h[port] = n + 1;
                string line = $"  IF={(machine.Cpu80x86.Registers.State.IF ? 1 : 0)} {(isWrite ? "OUT" : "IN ")} 0x{port:X4} {(isWrite ? "<=" : "=>")} 0x{value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}";
                if (ring.Count == 0 || ring[ring.Count - 1] != line) ring.Add(line);
                if (ring.Count > 70) ring.RemoveAt(0);
            };

            machine.Reset();
            long total = 0;
            for (int c = 0; c < 120; c++)
            {
                total += machine.Run(2_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
            }

            // Rank ports by access count.
            System.Collections.Generic.List<string> hot = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<ushort> ports = new System.Collections.Generic.List<ushort>();
            foreach (ushort k in reads.Keys) if (!ports.Contains(k)) ports.Add(k);
            foreach (ushort k in writes.Keys) if (!ports.Contains(k)) ports.Add(k);
            ports.Sort((a, b) => { reads.TryGetValue(b, out int rb); writes.TryGetValue(b, out int wb); reads.TryGetValue(a, out int ra); writes.TryGetValue(a, out int wa); return (rb + wb).CompareTo(ra + wa); });
            for (int i = 0; i < ports.Count && i < 24; i++)
            {
                reads.TryGetValue(ports[i], out int r); writes.TryGetValue(ports[i], out int w);
                hot.Add($"  port 0x{ports[i]:X4}: reads={r} writes={w}");
            }

            // Disassemble the int 14h vs int 15h handlers to compare STI behaviour.
            StringBuilder vec = new StringBuilder();
            int[] ivt = { 0x14, 0x15 };
            for (int v = 0; v < ivt.Length; v++)
            {
                uint b = (uint)(ivt[v] * 4);
                ushort off = (ushort)(machine.Bus.ReadMemory(b) | (machine.Bus.ReadMemory(b + 1) << 8));
                ushort seg = (ushort)(machine.Bus.ReadMemory(b + 2) | (machine.Bus.ReadMemory(b + 3) << 8));
                uint lin = (uint)((seg << 4) + off);
                vec.AppendLine($"INT {ivt[v]:X2}h -> {seg:X4}:{off:X4} (lin {lin:X5}):");
                for (int n = 0; n < 12; n++)
                {
                    vec.AppendLine($"    {lin:X5}: {machine.Cpu80x86.Disassembler.DisassembleSingleInstruction(lin)}");
                    System.Collections.Generic.Dictionary<uint, string> one = machine.Cpu80x86.Disassembler.Disassemble(lin, lin + 1);
                    uint nx = lin + 1; System.Collections.Generic.List<uint> ks = new System.Collections.Generic.List<uint>(one.Keys); ks.Sort();
                    for (int k = 0; k < ks.Count; k++) { if (ks[k] > lin) { nx = ks[k]; break; } }
                    lin = nx > lin ? nx : lin + 1;
                }
            }

            var st = machine.Cpu80x86.Registers.State;
            // Who is waiting on the tick? At the helper's RET, [SS:SP] = the caller's return address.
            uint spLin = (uint)((st.SS << 4) + st.SP);
            ushort retAddr = (ushort)(machine.Bus.ReadMemory(spLin) | (machine.Bus.ReadMemory(spLin + 1) << 8));
            ushort tick6C = (ushort)(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8));
            ushort tick6E = (ushort)(machine.Bus.ReadMemory(0x46E) | (machine.Bus.ReadMemory(0x46F) << 8));
            StringBuilder stk = new StringBuilder();
            for (int w = 0; w < 24; w++)
            {
                uint a = spLin + (uint)(w * 2);
                ushort word = (ushort)(machine.Bus.ReadMemory(a) | (machine.Bus.ReadMemory(a + 1) << 8));
                stk.Append($"[SP+{w * 2:X2}]={word:X4} ");
                if (w % 6 == 5) stk.Append("\n  ");
            }
            string caller = $"SS:SP={st.SS:X4}:{st.SP:X4} retAddr=F000:{retAddr:X4} AX={st.AX:X4} BX={st.BX:X4} CX={st.CX:X4}  tick[0040:006C]={tick6C:X4} tick[006E]={tick6E:X4}\n  stack: {stk}";

            string report =
                $"=== SysVue DOS hang — bus debug ===\nstate={machine.RunState} instr={total} CS:IP={st.CS:X4}:{st.IP:X4} IF={(st.IF ? 1 : 0)}\n" +
                $"hang caller: {caller}\n\n" +
                $"int-vector handlers:\n{vec}\n" +
                $"hottest I/O ports (device the BIOS hammers):\n{string.Join("\n", hot)}\n\n" +
                $"last distinct I/O before the hang:\n{string.Join("\n", ring)}\n";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-sysvue-hang.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
        }

        /// <summary>
        /// Diagnostic (Explicit): trace the DOS file-load — decode every FDC READ DATA
        /// command (which C/H/R it reads) and sample the CPU trajectory, to see whether
        /// the boot code is progressing through the disk or looping.
        /// </summary>
        [Test, Explicit]
        public void Trace_286_floppy_dos_load()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden) resolved = true;
            if (!resolved) Assert.Ignore("No 286 BIOS resolved.");

            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True);

            // FDC command FSM over the IOAccessed stream: decode READ DATA (cmd 0x06)
            // C/H/R so we can see the read sequence.
            int paramsRemaining = 0, cmd = 0, paramIdx = 0;
            byte[] p = new byte[9];
            System.Collections.Generic.List<string> reads = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port != 0x3F5 || !isWrite) return;
                if (paramsRemaining == 0)
                {
                    cmd = value & 0x1F;
                    paramIdx = 0; p[0] = value;
                    if (cmd == 0x06 || cmd == 0x05) paramsRemaining = 8;
                    else if (cmd == 0x0F || cmd == 0x03) paramsRemaining = 2;
                    else if (cmd == 0x07 || cmd == 0x04 || cmd == 0x0A) paramsRemaining = 1;
                    else paramsRemaining = 0;
                }
                else
                {
                    paramIdx++; if (paramIdx < p.Length) p[paramIdx] = value;
                    paramsRemaining--;
                    if (paramsRemaining == 0 && cmd == 0x06)
                        reads.Add($"C{p[2]} H{p[3]} R{p[4]} EOT{p[6]}");
                }
            };

            machine.Reset();
            StringBuilder traj = new StringBuilder();
            long total = 0;
            int minCs = 0xFFFF, minCsAtChunk = -1;
            bool ranDosCode = false; int dosFirstChunk = -1;
            for (int c = 0; c < 480; c++)   // fine 250K chunks → catch the boot→DOS jump
            {
                total += machine.Run(250_000);
                int cs = machine.Cpu80x86.Registers.State.CS;
                if (cs < minCs) { minCs = cs; minCsAtChunk = c; }
                // DOS code lives well below the BIOS/option-ROM area (boot sector 0x07C0,
                // IBMBIO ~0x0070, MSDOS low). F000/C000 = BIOS/option ROM.
                if (cs < 0x8000 && cs >= 0x0040 && !ranDosCode) { ranDosCode = true; dosFirstChunk = c; }
                // Timer tick at 0040:006C (linear 0x46C) — incremented by the INT 8 (IRQ0)
                // handler. If it never advances, IRQ0/INT 8 is dead and any BIOS timed-wait
                // loop deadlocks.
                uint tick = (uint)(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8) |
                                   (machine.Bus.ReadMemory(0x46E) << 16) | (machine.Bus.ReadMemory(0x46F) << 24));
                if (c < 40)
                    traj.AppendLine($"chunk {c,3}: CS:IP={cs:X4}:{machine.Cpu80x86.Registers.State.IP:X4} reads={reads.Count} tick={tick} IF={machine.Cpu80x86.Registers.State.IF}");
                if (ReadCga(machine).Contains("Current date") || machine.RunState == MachineRunState.Halted) break;
            }
            traj.AppendLine($"minCS ever = {minCs:X4} (chunk {minCsAtChunk}); ranDosCode(<0x8000) = {ranDosCode} (first chunk {dosFirstChunk})");

            // Show the last 40 READ DATA commands (the load sequence) + the trajectory.
            int from = reads.Count > 40 ? reads.Count - 40 : 0;
            StringBuilder rd = new StringBuilder();
            for (int i = from; i < reads.Count; i++) rd.AppendLine("  " + reads[i]);

            // Disassemble the two BIOS loop regions to identify what it spins on.
            StringBuilder dis = new StringBuilder();
            int[] bases = { 0xF597, 0x41FA };
            for (int b = 0; b < bases.Length; b++)
            {
                dis.AppendLine($"-- F000:{bases[b]:X4} --");
                uint lin = (uint)(0xF0000 + bases[b]);
                for (int n = 0; n < 18; n++)
                {
                    string text = machine.Cpu80x86.Disassembler.DisassembleSingleInstruction(lin);
                    dis.AppendLine($"  {lin:X5}: {text}");
                    System.Collections.Generic.Dictionary<uint, string> one = machine.Cpu80x86.Disassembler.Disassemble(lin, lin + 1);
                    uint next = lin + 1;
                    System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(one.Keys);
                    keys.Sort();
                    for (int k = 0; k < keys.Count; k++) { if (keys[k] > lin) { next = keys[k]; break; } }
                    lin = next > lin ? next : lin + 1;
                }
            }

            string report =
                $"=== 286 DOS-load trace ===\ninstr={total} state={machine.RunState} totalReads={reads.Count}\n" +
                $"BIOS loop disassembly:\n{dis}\n" +
                $"final CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}\n" +
                $"last READ DATA cmds:\n{rd}\nCPU trajectory:\n{traj}\n{ReadCga(machine)}";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-dos-load.txt"), report); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            Assert.Pass();
        }

        /// <summary>
        /// Diagnostic (Explicit): single-step across the boot→hang transition and log every
        /// IF (interrupt-enable) true→false transition with the instruction that caused it,
        /// to find why the CPU ends up spinning in a timer-wait loop with interrupts off.
        /// </summary>
        [Test, Explicit]
        public void Find_286_if_deadlock()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden) resolved = true;
            if (!resolved) Assert.Ignore("No 286 BIOS resolved.");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True);

            // ATA/IDE bus trace (bus-debug skill: AtaBus.OnBusActivity + AtaBusSniffer) —
            // see whether DOS probes the hard disk and what it reads back.
            System.Collections.Generic.List<string> ata = new System.Collections.Generic.List<string>();
            AtaBusSniffer ataSniffer = new AtaBusSniffer();
            ataSniffer.OnCommand += (cmd, nm) => { if (ata.Count < 80) ata.Add($"CMD 0x{cmd:X2} {nm}"); };
            machine.IdeChannel.AttachMonitor(ataSniffer);
            machine.IdeChannel.OnBusActivity += (AtaRegister reg, ushort val, bool isWrite) =>
            {
                if (reg != AtaRegister.Data && ata.Count < 80)
                    ata.Add($"{(isWrite ? "W" : "R")} {reg} {(isWrite ? "<=" : "=>")} 0x{val:X2}");
            };

            // Capture all serial-port (COM1 0x3F8-0x3FF, COM2 0x2F8-0x2FF) I/O — the int 14h
            // handler talks to the UART here, and there is none wired.
            System.Collections.Generic.List<string> serial = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if ((port >= 0x3F8 && port <= 0x3FF) || (port >= 0x2F8 && port <= 0x2FF))
                {
                    if (serial.Count < 60)
                        serial.Add($"{(isWrite ? "OUT" : "IN ")} 0x{port:X3} {(isWrite ? "<=" : "=>")} 0x{value:X2}");
                }
            };

            machine.Reset();

            // Run up to just before the documented IF=false transition (~1.75M instr).
            long n = 0;
            while (n < 1_700_000) n += machine.Run(50_000);

            // Single-step and record the last IF true→false transitions + a tail trace.
            System.Collections.Generic.List<string> transitions = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> tail = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> events = new System.Collections.Generic.List<string>();
            string? branch120 = null, branch126 = null, dispatch = null;
            bool dumped = false, capturing = false;
            for (int i = 0; i < 600_000; i++)
            {
                int cs = machine.Cpu80x86.Registers.State.CS, ip = machine.Cpu80x86.Registers.State.IP;
                bool before = machine.Cpu80x86.Registers.State.IF;
                string instr = machine.Cpu80x86.Disassembler.DisassembleSingleInstruction((uint)((cs << 4) + ip));
                // Identify the BIOS operations: every INT 15h (with AH) and the OUT in the
                // delay routine (port + value) — so we can match against reference behaviour.
                if (instr.StartsWith("int 0x15"))
                    events.Add($"INT 15h @{cs:X4}:{ip:X4} AX={machine.Cpu80x86.Registers.State.AX:X4} BX={machine.Cpu80x86.Registers.State.BX:X4} CX={machine.Cpu80x86.Registers.State.CX:X4} DX={machine.Cpu80x86.Registers.State.DX:X4}");
                if (cs == 0xF000 && ip == 0xF70C)
                {
                    if (events.Count < 80) events.Add($"OUT @F70C port=0x{machine.Cpu80x86.Registers.State.DX:X4} val=0x{machine.Cpu80x86.Registers.State.AX & 0xFF:X2}");
                }
                // At the dispatcher nesting-check (F000:F73D, bx just loaded from [02E2]),
                // capture DS, [02E2], [02E4], BX, BX+0x100, and which path the F746 jb takes
                // (F752 = context-switch, loses IF; F748 = no-switch, preserves IF).
                if (cs == 0xF000 && ip == 0xF73D && dispatch == null)
                {
                    int ds = machine.Cpu80x86.Registers.State.DS;
                    uint dsl = (uint)(ds << 4);
                    ushort p02E2 = (ushort)(machine.Bus.ReadMemory(dsl + 0x02E2) | (machine.Bus.ReadMemory(dsl + 0x02E3) << 8));
                    ushort p02E4 = (ushort)(machine.Bus.ReadMemory(dsl + 0x02E4) | (machine.Bus.ReadMemory(dsl + 0x02E5) << 8));
                    int bx = machine.Cpu80x86.Registers.State.BX;
                    int bxp = (bx + 0x100) & 0xFFFF;
                    dispatch = $"DISPATCH @F73D DS={ds:X4} [02E2](sysSP)={p02E2:X4} [02E4](limit)={p02E4:X4} BX={bx:X4} BX+100={bxp:X4} → {(bxp < p02E4 ? "jb F752 (CONTEXT-SWITCH, loses IF)" : "F748 (no-switch, PRESERVES IF)")}";
                }
                // At DOS's int 0x14 (COM init), capture DX (the COM port#), the BIOS-data
                // COM base table 0040:0000-0007, and the config char that picks the port.
                if (cs == 0x0070 && ip == 0x3282 && branch120 == null)
                {
                    int dx = machine.Cpu80x86.Registers.State.DX;
                    string bases = "";
                    for (uint a = 0x400; a < 0x408; a += 2)
                        bases += $"COM{(a - 0x400) / 2 + 1}=0x{(ushort)(machine.Bus.ReadMemory(a) | (machine.Bus.ReadMemory(a + 1) << 8)):X4} ";
                    events.Add($"INT14 @0070:3282 AX={machine.Cpu80x86.Registers.State.AX:X4} DX(port#)={dx:X4}  {bases}");
                }
                // Capture the branch-selecting routine at F000:4120 (once) — the bytes, BP,
                // the [bp+0x12] value, and AX after the shift that drives the je/jne.
                if (cs == 0xF000 && ip == 0x4120 && branch120 == null)
                {
                    uint a = 0xF4120;
                    string bytes = "";
                    for (uint z = a; z < a + 0x12; z++) bytes += machine.Bus.ReadMemory(z).ToString("X2") + " ";
                    ushort bp = machine.Cpu80x86.Registers.State.BP, ss = machine.Cpu80x86.Registers.State.SS;
                    uint pa = (uint)((ss << 4) + ((bp + 0x12) & 0xFFFF));
                    ushort param = (ushort)(machine.Bus.ReadMemory(pa) | (machine.Bus.ReadMemory(pa + 1) << 8));
                    branch120 = $"BRANCH @4120 BP={bp:X4} SS={ss:X4} [bp+12]={param:X4} AX={machine.Cpu80x86.Registers.State.AX:X4} bytes={bytes}";
                }
                if (cs == 0xF000 && ip == 0x4126 && branch126 == null)
                    branch126 = $"after-shift @4126 AX={machine.Cpu80x86.Registers.State.AX:X4} (or ax,ax → je 413E if 0; cmp ax,1 → delay if ==1)";
                // Capture the COMPLETE path from the inner iret (F000:6029) to the deadlock
                // (F000:41FA), with IF on every line — to settle whether any sti/cli/iret in
                // the epilogue should have set IF=1.
                if (!dumped && cs == 0xF000 && ip == 0x6029) capturing = true;
                if (capturing && tail.Count < 400)
                {
                    tail.Add($"  {cs:X4}:{ip:X4} IF={(before ? 1 : 0)} '{instr}'");
                    if (cs == 0xF000 && ip == 0x41FA && tail.Count > 1) { dumped = true; capturing = false; }
                }
                machine.Run(1);
                bool after = machine.Cpu80x86.Registers.State.IF;
                if (before && !after)
                {
                    transitions.Add($"@{cs:X4}:{ip:X4} '{instr}' IF 1→0");
                    if (transitions.Count > 20) transitions.RemoveAt(0);
                }
            }

            // Disassemble the INT 15h handler entry (vector at 0000:0054) — does it STI?
            ushort v15off = (ushort)(machine.Bus.ReadMemory(0x54) | (machine.Bus.ReadMemory(0x55) << 8));
            ushort v15seg = (ushort)(machine.Bus.ReadMemory(0x56) | (machine.Bus.ReadMemory(0x57) << 8));
            uint h = (uint)((v15seg << 4) + v15off);
            StringBuilder h15 = new StringBuilder($"INT 15h vector = {v15seg:X4}:{v15off:X4}\n");
            for (int k = 0; k < 30; k++)
            {
                h15.AppendLine($"  {h:X5}: {machine.Cpu80x86.Disassembler.DisassembleSingleInstruction(h)}");
                System.Collections.Generic.Dictionary<uint, string> one = machine.Cpu80x86.Disassembler.Disassemble(h, h + 1);
                uint next = h + 1; System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(one.Keys); keys.Sort();
                for (int z = 0; z < keys.Count; z++) { if (keys[z] > h) { next = keys[z]; break; } }
                h = next > h ? next : h + 1;
            }

            string report = $"=== IF-deadlock hunt ===\nfinal CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4} IF={machine.Cpu80x86.Registers.State.IF}\n" +
                $"ATA/IDE bus activity ({ata.Count} events):\n  {string.Join("\n  ", ata)}\n\n" +
                $"SERIAL I/O (0x3F8/0x2F8):\n  {string.Join("\n  ", serial)}\n\n" +
                $"{dispatch}\n{branch120}\n{branch126}\n\n" +
                $"BIOS ops (INT 15h calls + delay OUT):\n  {string.Join("\n  ", events.Count > 40 ? events.GetRange(events.Count - 40, 40) : events)}\n\n" +
                $"INT 15h handler:\n{h15}\n" +
                "last IF 1→0 transitions:\n  " + string.Join("\n  ", transitions) + "\n\ntail single-step:\n" + string.Join("\n", tail);
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-if-deadlock.txt"), report); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            Assert.Pass();
        }

        /// <summary>
        /// Experiment (Explicit): if the CPU is spinning in the BIOS timer-wait loop with
        /// interrupts disabled, force IF=1 so the PIT tick can advance — and see whether
        /// DOS then boots. Confirms whether IF=0 is the SOLE blocker to the DOS prompt.
        /// </summary>
        [Test, Explicit]
        public void Experiment_286_force_if_unblocks_dos()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved || machine.RomReport[i].State == RomSlotState.Overridden) resolved = true;
            if (!resolved) Assert.Ignore("No 286 BIOS resolved.");
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img"), Is.True);
            machine.Reset();

            int forced = 0;
            bool dos = false;
            string screen = string.Empty;
            for (int c = 0; c < 4000; c++)
            {
                machine.Run(100_000);
                // If parked in the F000:41xx / F59x timer-wait loop with IF off, nudge IF on
                // so the timer interrupt can fire and the tick advances.
                int cs = machine.Cpu80x86.Registers.State.CS, ip = machine.Cpu80x86.Registers.State.IP;
                if (cs == 0xF000 && ((ip >= 0x4100 && ip <= 0x4220) || (ip >= 0xF590 && ip <= 0xF5B0)) &&
                    !machine.Cpu80x86.Registers.State.IF)
                {
                    machine.Cpu80x86.Registers.State.IF = true;
                    forced++;
                }
                screen = ReadCga(machine);
                if (screen.Contains("Current date") || screen.Contains("Enter new date") || screen.Contains("A>"))
                { dos = true; break; }
                if (machine.RunState == MachineRunState.Halted) break;
            }
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-force-if.txt"), $"dos={dos} forcedIF={forced}\n{screen}"); }
            catch (IOException) { }
            TestContext.Progress.WriteLine($"dos={dos} forcedIF={forced}\n{screen}");
            Assert.Pass();
        }

        /// <summary>
        /// Experiment (Explicit): try booting the DOS floppy under each available BIOS
        /// (the SysVue atbios.rom hangs in a multitasking-dispatcher timer-wait; a standard
        /// AT BIOS may not). Dumps each one's final screen.
        /// </summary>
        [Test, Explicit]
        public void Experiment_286_try_each_bios()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            string romDir = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs";
            string[] roms = { "ami286.rom", "openat.rom", "atbios.rom" };
            StringBuilder all = new StringBuilder();
            for (int r = 0; r < roms.Length; r++)
            {
                string path = Path.Combine(romDir, roms[r]);
                if (!File.Exists(path)) { all.AppendLine($"== {roms[r]}: MISSING =="); continue; }
                PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
                machine.ConfigureFromArgs(new[] { "--rom:bios=" + path });
                if (!machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img")) { all.AppendLine($"== {roms[r]}: mount failed =="); continue; }
                machine.Reset();
                string screen = string.Empty; bool dos = false;
                for (int c = 0; c < 200; c++)
                {
                    machine.Run(2_000_000);
                    screen = ReadCga(machine);
                    if (screen.Contains("Current date") || screen.Contains("Enter new date") || screen.Contains("A>")) { dos = true; break; }
                    if (machine.RunState == MachineRunState.Halted) break;
                }
                all.AppendLine($"== {roms[r]}: dos={dos} ==");
                all.AppendLine(screen.TrimEnd());
                all.AppendLine();
            }
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-try-bios.txt"), all.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(all.ToString());
            Assert.Pass();
        }

        /// <summary>
        /// Experiment (Explicit): try the real 286 AT BIOSes from the local 86Box ROM library
        /// against the DOS floppy boot. 86Box boots DOS with these, so any that also boots (or
        /// gets further than SysVue) here is a drop-in replacement.
        /// </summary>
        [Test, Explicit]
        public void Experiment_286_try_86box_bioses()
        {
            string img = null!;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");

            string lib = @"C:/Utils/86Box-Windows-64/roms/machines";
            // 64KB single-file 286 AT BIOSes (drop-in at 0xF0000).
            string[] roms =
            {
                lib + "/ami286/AMIC206.BIN",
                lib + "/award286/award.bin",
                lib + "/px286/KENITEC.BIN",
                lib + "/tg286m/ami.bin",
                lib + "/gw286ct/2ctc001.bin",
                lib + "/ax286/ami.bin",
                lib + "/deskmaster286/dm.bin",
                lib + "/super286c/hyundai_award286.bin",
            };
            StringBuilder all = new StringBuilder();
            for (int r = 0; r < roms.Length; r++)
            {
                if (!File.Exists(roms[r])) { all.AppendLine($"== {roms[r]}: MISSING =="); continue; }
                PcAt286Machine machine = PcAtTestBios.New286(roms[r]);
                bool resolved = false;
                for (int i = 0; i < machine.RomReport.Count; i++)
                    if (machine.RomReport[i].State == RomSlotState.Overridden) resolved = true;
                if (!machine.MountFloppy(0, File.ReadAllBytes(img), "pcdos330.img")) { all.AppendLine($"== {roms[r]}: mount failed =="); continue; }
                machine.Reset();
                string screen = string.Empty; bool dos = false;
                for (int c = 0; c < 60; c++)
                {
                    machine.Run(2_000_000);
                    screen = ReadCga(machine);
                    if (screen.Contains("Current date") || screen.Contains("Enter new date") || screen.Contains("A>") || screen.Contains("A:\\")) { dos = true; break; }
                    if (machine.RunState == MachineRunState.Halted) break;
                }
                string[] sl = screen.TrimEnd().Split('\n');
                int from = sl.Length > 6 ? sl.Length - 6 : 0;
                string tail = string.Join("\n", sl, from, sl.Length - from);
                all.AppendLine($"== {System.IO.Path.GetFileName(roms[r])}: dos={dos} resolved={resolved} CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4} ==");
                all.AppendLine(tail);
                all.AppendLine();
            }
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-86box-bioses.txt"), all.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(all.ToString());
            Assert.Pass();
        }

        /// <summary>
        /// Diagnostic (Explicit): trace a real BIOS's POST via the I/O bus — capture the
        /// port-0x80 POST diagnostic codes (the IBM AT writes one before each test) and a
        /// ring of the last device accesses, then run to halt. The last POST code + the
        /// last device accesses pinpoint which self-test failed and which chip is wrong.
        /// </summary>
        [Test, Explicit]
        public void Diagnose_286_ibm5170_post()
        {
            string romPath = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\ibm5170_15NOV85.rom";
            if (!File.Exists(romPath)) Assert.Ignore("ibm5170 rom not built.");

            PcAt286Machine machine = PcAtTestBios.New286(romPath);
            System.Collections.Generic.List<string> post = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            int total = 0;
            // Count PIT OUT transitions per counter — the refresh toggle depends on
            // counter 1 pulsing its OUT.
            int[] outLow = new int[3];
            int[] outHigh = new int[3];
            machine.Pit.OnClockOut += (byte cid, bool state) =>
            {
                if (cid > 2) return;
                if (state) outHigh[cid]++; else outLow[cid]++;
            };
            string lastPost = "";
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                // POST diagnostic code port — dedupe the F000:02DD counter loop.
                if (port == 0x0080 && isWrite)
                {
                    string at = $"{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}";
                    if (at != lastPost) { post.Add($"  POST 0x{value:X2} @{at}"); lastPost = at; }
                }
                // Capture every PIT control-word write (port 0x43) with a decode — shows
                // each counter's mode + read/load setup. Dedupe consecutive duplicates.
                if (port == 0x43 && isWrite)
                {
                    int cnt = value >> 6, rw = (value >> 4) & 3, mode = (value >> 1) & 7;
                    string[] rwn = { "latch", "LSB", "MSB", "LSB+MSB" };
                    string line = $"  CTRL 0x{value:X2} → counter{cnt} rw={rwn[rw]} mode={mode}";
                    if (post.Count == 0 || !post[post.Count - 1].Contains($"CTRL 0x{value:X2}")) post.Add(line);
                }
                // Ring of ALL device I/O (deduped consecutive) with CS:IP — to see what the
                // current stall loop polls.
                {
                    string line = $"  {(isWrite ? "OUT" : "IN ")} 0x{port:X4} {(isWrite ? "<=" : "=>")} 0x{value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}";
                    if (ring.Count == 0 || ring[ring.Count - 1] != line) ring.Add(line);
                    if (ring.Count > 50) ring.RemoveAt(0);
                }
            };

            machine.Reset();
            System.Collections.Generic.List<string> c1trace = new System.Collections.Generic.List<string>();
            int execBefore = RetroCore.Machines.Base.Scheduler.DeviceScheduler.DebugDeviceExecutionCount;
            string lastSample = "";
            for (int c = 0; c < 120; c++)   // 6M is well past the F000:0513 stall
            {
                total += (int)machine.Run(50_000);
                string s = $"c1pulses={outLow[1]} c0pulses={outLow[0]}";
                if (s != lastSample) { c1trace.Add($"  @{total}: {s}"); lastSample = s; }
                if (machine.RunState == MachineRunState.Halted) break;
            }
            int execAfter = RetroCore.Machines.Base.Scheduler.DeviceScheduler.DebugDeviceExecutionCount;

            // Disassemble the stall loop region from the RUNNING machine (correct addressing)
            // + capture loop registers, to classify the POST 0xDD stall.
            StringBuilder dis = new StringBuilder();
            uint lin = 0xF0510;
            for (int n = 0; n < 50 && lin < 0xF05A0; n++)
            {
                dis.AppendLine($"  {lin:X5}: {machine.Cpu80x86.Disassembler.DisassembleSingleInstruction(lin)}");
                System.Collections.Generic.Dictionary<uint, string> one = machine.Cpu80x86.Disassembler.Disassemble(lin, lin + 1);
                uint next = lin + 1;
                System.Collections.Generic.List<uint> keys = new System.Collections.Generic.List<uint>(one.Keys); keys.Sort();
                for (int k = 0; k < keys.Count; k++) { if (keys[k] > lin) { next = keys[k]; break; } }
                lin = next > lin ? next : lin + 1;
            }
            var st = machine.Cpu80x86.Registers.State;
            string regs = $"CX={st.CX:X4} DX={st.DX:X4} SI={st.SI:X4} DI={st.DI:X4} DS={st.DS:X4} ES={st.ES:X4} SS={st.SS:X4} SP={st.SP:X4} AX={st.AX:X4} BX={st.BX:X4} BP={st.BP:X4}";


            string report =
                $"=== IBM 5170 POST diagnosis ===\nstate={machine.RunState} instr={total} " +
                $"\nregs at stall: {regs}\nstall-loop disasm (from running machine):\n{dis}\n" +
                $"CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}\n" +
                $"scheduler device-Clock calls during run: {execAfter - execBefore}\n\n" +
                $"PIT OUT transitions: c0(low/high)={outLow[0]}/{outHigh[0]} c1={outLow[1]}/{outHigh[1]} c2={outLow[2]}/{outHigh[2]}\n" +
                $"counter-1 value trace (distinct):\n{string.Join("\n", c1trace)}\n\n" +
                $"POST codes (port 0x80) in order:\n{string.Join("\n", post)}\n\n" +
                $"last {ring.Count} device I/O before stop:\n{string.Join("\n", ring)}";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-ibm5170-post.txt"), report); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            Assert.Pass();
        }

        /// <summary>
        /// Diagnostic (Explicit): trace the Award 286 BIOS early-POST stall (it hangs near
        /// F000:0146). Capture port-0x80 POST codes + a ring of recent device I/O + the final
        /// CS:IP, to see which device it polls and where it spins.
        /// </summary>
        [Test, Explicit]
        public void Diagnose_286_award_post()
        {
            string romPath = @"C:/Utils/86Box-Windows-64/roms/machines/award286/award.bin";
            if (!File.Exists(romPath)) Assert.Ignore("award.bin not found.");

            PcAt286Machine machine = PcAtTestBios.New286(romPath);
            System.Collections.Generic.List<string> post = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port == 0x0080 && isWrite)
                {
                    string pl = $"  POST 0x{value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}";
                    if (post.Count == 0 || post[post.Count - 1] != pl) post.Add(pl);  // dedupe the stuck-loop flood
                }
                string line = $"  {(isWrite ? "OUT" : "IN ")} 0x{port:X4} {(isWrite ? "<=" : "=>")} 0x{value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}";
                if (ring.Count == 0 || ring[ring.Count - 1] != line) ring.Add(line);
                if (ring.Count > 50) ring.RemoveAt(0);
            };

            machine.Reset();
            long total = 0;
            for (int c = 0; c < 40; c++)
            {
                total += machine.Run(1_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
            }

            string report =
                $"=== Award 286 POST diagnosis ===\nstate={machine.RunState} instr={total} " +
                $"CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}\n\n" +
                $"POST codes:\n{string.Join("\n", post)}\n\nlast device I/O (where it spins):\n{string.Join("\n", ring)}";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-award-post.txt"), report); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            Assert.Pass();
        }

        /// <summary>
        /// The PIT, clocked through the REAL DeviceScheduler exactly as the machine does
        /// (ProcessTicks once per instruction), must pulse counter 1 in mode 2. The chip
        /// works under direct Clock(); this proves the scheduler path does too — isolating
        /// the IBM 5170 / Award refresh-test failure to elsewhere if it passes.
        /// </summary>
        [Test]
        public void Pit_clocked_via_scheduler_pulses_counter1_mode2()
        {
            RetroCore.Machines.Base.Scheduler.DeviceScheduler sched =
                new RetroCore.Machines.Base.Scheduler.DeviceScheduler(6_000_000);
            RetroCore.Chips.Intel.PIT.I8253 pit =
                new RetroCore.Chips.Intel.PIT.I8253(0x40, 4, "8254");
            sched.RegisterDeviceByFrequency(pit, 1_193_182, "PIT");   // ~5-tick interval at 6 MHz

            int pulses = 0;
            pit.OnClockOut += (byte id, bool s) => { if (id == 1 && !s) pulses++; };
            pit.SetGate(1, true);
            pit.WritePort(0x43, 0x54);   // counter 1, LSB-only, mode 2
            pit.WritePort(0x41, 0x12);   // count 18

            for (int i = 0; i < 2000; i++) sched.ProcessTicks(1);   // 1 tick per "instruction"

            Assert.That(pulses, Is.GreaterThan(0), "PIT counter 1 must pulse when clocked via the scheduler");
        }

        /// <summary>
        /// Diagnostic (Explicit): sweep every available AT BIOS against the PC-DOS 3.30
        /// floppy and report how far each one boots — which reaches DOS, which stalls in
        /// POST, which hangs. The PIT LSB-load fix should let the refresh-test BIOSes
        /// (Award, etc.) past the point they used to stall.
        /// </summary>
        [Test, Explicit]
        public void Sweep_286_bioses_for_a_booting_one()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            byte[] floppy = File.ReadAllBytes(img!);

            string romDir = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs";
            // name -> rom file (all pre-built 64KB images)
            string[][] candidates =
            {
                new[] { "SysVue(atbios)", romDir + @"\atbios.rom" },
                new[] { "Award286",       romDir + @"\sweep_award286.rom" },
                new[] { "GW286CT",        romDir + @"\sweep_gw286ct.rom" },
                new[] { "Deskmaster286",  romDir + @"\sweep_deskmaster.rom" },
                new[] { "AMI286",         romDir + @"\sweep_ami286.rom" },
                new[] { "AMI-on-AT(89)",  romDir + @"\sweep_amiat.rom" },
                new[] { "IBM5170(NOV85)", romDir + @"\ibm5170_15NOV85.rom" },
                new[] { "IBM5170(JUN85)", romDir + @"\ibm5170_10JUN85.rom" },
            };

            StringBuilder report = new StringBuilder("=== AT BIOS boot sweep (PC-DOS 3.30 floppy) ===\n");
            for (int b = 0; b < candidates.Length; b++)
            {
                string name = candidates[b][0], rom = candidates[b][1];
                if (!File.Exists(rom)) { report.AppendLine($"{name,-16}: ROM missing ({rom})"); continue; }

                PcAt286Machine machine;
                try { machine = PcAtTestBios.New286(rom); }
                catch (System.Exception ex) { report.AppendLine($"{name,-16}: ctor threw {ex.GetType().Name}: {ex.Message}"); continue; }

                byte lastPost = 0; int postWrites = 0; bool dosFlag = false;
                machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
                { if (port == 0x0080 && isWrite) { lastPost = value; postWrites++; } };

                machine.MountFloppy(0, floppy, "pcdos330.img");
                machine.Reset();
                string screen = string.Empty;
                long total = 0;
                for (int c = 0; c < 40; c++)   // up to 80M instructions
                {
                    total += machine.Run(2_000_000);
                    screen = ReadCga(machine);
                    if (screen.Contains("Current date") || screen.Contains("Enter new date") ||
                        screen.Contains("COMMAND") || screen.Contains("A>") || screen.Contains("A:\\"))
                    { dosFlag = true; break; }
                    if (machine.RunState == MachineRunState.Halted) break;
                }
                var st = machine.Cpu80x86.Registers.State;
                byte jmp = machine.Bus.ReadMemory(0x7C00);
                string flat = screen.Replace("\n", " ");
                string visible = flat.Trim();
                if (visible.Length > 64) visible = visible.Substring(0, 64);
                report.AppendLine($"{name,-16}: {(dosFlag ? "*** DOS ***" : machine.RunState.ToString()),-12} CS:IP={st.CS:X4}:{st.IP:X4} lastPOST=0x{lastPost:X2} bootsig@7C00={jmp:X2} screen=\"{visible.Trim()}\"");
            }

            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-bios-sweep.txt"), report.ToString()); }
            catch (IOException) { }
            TestContext.Progress.WriteLine(report.ToString());
            Assert.Pass();
        }

        /// <summary>
        /// Diagnostic (Explicit): run the Award 286 BIOS far enough to clear the POST 0x26
        /// memory count and reach the floppy boot. Samples the screen + POST code as it goes.
        /// </summary>
        [Test, Explicit]
        public void Boot_286_award_long()
        {
            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }
            if (img == null) Assert.Ignore("pcdos330.img not found.");
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("award rom not staged.");

            PcAt286Machine machine = PcAtTestBios.New286(rom);
            byte lastPost = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            { if (port == 0x0080 && isWrite) lastPost = value; };
            machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img");
            machine.Reset();

            System.Collections.Generic.List<string> samples = new System.Collections.Generic.List<string>();
            long total = 0; bool dos = false; byte prevPost = 0xFF;
            for (int c = 0; c < 400; c++)   // up to 2B instructions
            {
                total += machine.Run(5_000_000);
                var st = machine.Cpu80x86.Registers.State;
                if (lastPost != prevPost) { samples.Add($"  @{total / 1_000_000}M POST=0x{lastPost:X2} CS:IP={st.CS:X4}:{st.IP:X4}"); prevPost = lastPost; }
                string screen = ReadCga(machine);
                if (screen.Contains("Current date") || screen.Contains("Enter new date") || screen.Contains("COMMAND") || screen.Contains("A>") || screen.Contains("Starting"))
                { dos = true; samples.Add($"  @{total / 1_000_000}M DOS DETECTED"); break; }
                if (machine.RunState == MachineRunState.Halted) { samples.Add($"  @{total / 1_000_000}M HALTED"); break; }
            }
            string finalScreen = ReadCga(machine);
            var stf = machine.Cpu80x86.Registers.State;
            string report = $"=== Award long boot ===\ndos={dos} state={machine.RunState} instr={total} CS:IP={stf.CS:X4}:{stf.IP:X4} lastPOST=0x{lastPost:X2} bootsig@7C00={machine.Bus.ReadMemory(0x7C00):X2}\n" +
                $"POST progression:\n{string.Join("\n", samples)}\n\nscreen:\n{finalScreen}";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-award-long.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
        }

        /// <summary>
        /// Diagnostic (Explicit): log every hardware interrupt vector the CPU services during
        /// the Award boot, to see what fires in the "unexpected interrupts / stuck NMI" test.
        /// </summary>
        [Test, Explicit]
        public void Trace_286_award_interrupts()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("award rom not staged.");

            PcAt286Machine machine = PcAtTestBios.New286(rom);
            byte lastPost = 0;
            System.Collections.Generic.List<string> nmiIo = new System.Collections.Generic.List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port == 0x0080 && isWrite) lastPost = value;
                // Capture NMI/PIC-relevant ports during the interrupt/NMI POST window.
                if (lastPost >= 0x1B && lastPost <= 0x24 && (port == 0x70 || port == 0x61 || port == 0x21 || port == 0xA1 || port == 0x20 || port == 0xA0))
                {
                    string l = $"  POST=0x{lastPost:X2} {(isWrite ? "OUT" : "IN ")} 0x{port:X2} {(isWrite ? "<=" : "=>")} 0x{value:X2} @{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}";
                    if (nmiIo.Count == 0 || nmiIo[nmiIo.Count - 1] != l) nmiIo.Add(l);
                    if (nmiIo.Count > 60) nmiIo.RemoveAt(0);
                }
            };

            // Wrap the INTA callback to log every serviced IRQ vector.
            System.Collections.Generic.List<string> ints = new System.Collections.Generic.List<string>();
            System.Collections.Generic.Dictionary<byte, int> vecCount = new System.Collections.Generic.Dictionary<byte, int>();
            var orig = machine.Cpu80x86.OnInterruptAcknowledge;
            machine.Cpu80x86.OnInterruptAcknowledge = () =>
            {
                byte v = orig != null ? orig() : (byte)0xFF;
                vecCount.TryGetValue(v, out int n); vecCount[v] = n + 1;
                if (ints.Count < 60)
                    ints.Add($"  INT 0x{v:X2} @POST=0x{lastPost:X2} CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4}");
                return v;
            };

            // TEMP DIAGNOSTIC: every vector dispatched through RaiseInterrupt (CPU exceptions +
            // interrupt entries) during the processor-exception test (POST >= 0x24) — the gap in
            // the sequence is the exception the CPU fails to generate.
            System.Collections.Generic.List<string> vecLog = new System.Collections.Generic.List<string>();
            string int5Detail = "";
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = (vector) =>
            {
                var s = machine.Cpu80x86.Registers.State;
                bool pe = (s.CR0 & 1u) != 0;
                // Capture the IDT gate + state for the first protected-mode INT 5 (the failing one).
                if (vector == 5 && pe && int5Detail.Length == 0)
                {
                    uint gateAddr = s.IdtrBase + 5u * 8u;
                    byte[] g = new byte[8];
                    for (uint i = 0; i < 8; i++) g[i] = machine.Bus.ReadMemory(gateAddr + i);
                    ushort tsel = (ushort)(g[2] | (g[3] << 8));
                    uint toff = (uint)(g[0] | (g[1] << 8) | (g[6] << 16) | (g[7] << 24));
                    int5Detail =
                        $"INT5 raised @ CS:IP={s.CS:X4}:{s.IP:X4} CPL={s.CS & 3} SS:SP={s.SS:X4}:{s.SP:X4} IF={(s.IF ? 1 : 0)}\n" +
                        $"  IDTR base={s.IdtrBase:X6} limit={s.IdtrLimit:X4}  gate[5]={string.Join(" ", System.Array.ConvertAll(g, b => b.ToString("X2")))}\n" +
                        $"  present={(g[5] & 0x80) != 0} gateType=0x{g[5] & 0x0F:X1} dpl={(g[5] >> 5) & 3} targetSel={tsel:X4} targetOff={toff:X4}";
                }
                // Skip the BIOS service INTs (0x10 video, 0x13 disk, 0x16 kbd, 0x1A time).
                if (lastPost >= 0x24 && vector != 0x10 && vector != 0x13 && vector != 0x16 && vector != 0x1A && vecLog.Count < 250)
                {
                    string l = $"  INT 0x{vector:X2} @POST=0x{lastPost:X2} CS:IP={s.CS:X4}:{s.IP:X4} PE={(pe ? 1 : 0)}";
                    if (vecLog.Count == 0 || vecLog[vecLog.Count - 1] != l) vecLog.Add(l);   // dedupe consecutive
                }
            };

            machine.Reset();
            long total = 0;
            for (int c = 0; c < 60; c++)   // up to 120M — covers the early interrupt test
            {
                total += machine.Run(2_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
                string scr = ReadCga(machine);
                if (scr.Contains("Press") || scr.Contains("Current date") || scr.Contains("Starting")) break;   // setup prompt / boot
            }
            RetroCore.CPU.Intelx86.Cpu8086.DebugVectorRaised = null;   // clear the static hook

            StringBuilder hist = new StringBuilder();
            foreach (var kv in vecCount) hist.AppendLine($"  INT 0x{kv.Key:X2}: {kv.Value}x");
            string report = $"=== Award interrupt trace ===\ninstr={total} lastPOST=0x{lastPost:X2} state={machine.RunState}\n" +
                $"vector histogram:\n{hist}\nINT5 gate detail:\n{int5Detail}\n\nRaiseInterrupt vectors during the exception test (POST>=0x24):\n{string.Join("\n", vecLog)}\n\n" +
                $"first serviced interrupts:\n{string.Join("\n", ints)}\n\nscreen:\n{ReadCga(machine)}\n";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-award-ints.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
        }

        /// <summary>
        /// Diagnostic (Explicit): raw instruction trace of the Award "PROCESSOR EXCEPTION
        /// INTERRUPTS" test (POST 0x26). Captures, per retired instruction, the CPU MODE
        /// (REAL / PROT / V86), CS:IP, CPL, the 6 raw opcode bytes at CS:IP, the GP regs,
        /// SS:SP and the flag image — plus a one-shot dump of the #BR (INT 5) stack frame
        /// at handler entry (0008:2346). This shows exactly what the BIOS handler inspects
        /// and why it concludes FAIL. Tracing is armed only when POST reaches 0x26 and is
        /// capped, so the 120M-instruction boot stays fast outside the window.
        /// </summary>
        [Test, Explicit]
        public void Trace_286_exception_handler_disasm()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("award rom not staged.");

            PcAt286Machine machine = PcAtTestBios.New286(rom);
            byte[] postBox = new byte[1];
            HandlerDisasmTracer tracer = new HandlerDisasmTracer(machine, postBox, capLines: 6000);
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port == 0x0080 && isWrite)
                {
                    postBox[0] = value;
                    // Arm full instruction tracing the moment the exception test starts.
                    if (value >= 0x26 && !machine.Cpu80x86.TracingEnabled && !tracer.Done)
                        machine.Cpu80x86.TracingEnabled = true;
                }
            };
            machine.Cpu80x86.Tracer = tracer;

            machine.Reset();
            long total = 0;
            for (int c = 0; c < 60; c++)
            {
                total += machine.Run(2_000_000);
                if (tracer.Done) machine.Cpu80x86.TracingEnabled = false;
                if (machine.RunState == MachineRunState.Halted) break;
                string scr0 = ReadCga(machine);
                if (scr0.Contains("EXCEPTION INTERRUPTS........FAIL") || scr0.Contains("EXCEPTION INTERRUPTS........PASS")) break;
            }
            machine.Cpu80x86.TracingEnabled = false;
            machine.Cpu80x86.Tracer = null;

            StringBuilder body = new StringBuilder();
            for (int i = 0; i < tracer.Lines.Count; i++) body.AppendLine(tracer.Lines[i]);
            string report = $"=== Award processor-exception instruction trace ===\ninstr={total} lastPOST=0x{postBox[0]:X2} captured={tracer.Lines.Count}\n\n{body}\nscreen:\n{ReadCga(machine)}\n";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-exc-disasm.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
        }

        /// <summary>
        /// Per-instruction trace sink for <see cref="Trace_286_exception_handler_disasm"/>.
        /// Records the CPU mode + raw bytes + register file on the BeforeExecution edge.
        /// </summary>
        private sealed class HandlerDisasmTracer : RetroCore.CPU.Base.ICpuTracer
        {
            private readonly PcAt286Machine _machine;
            private readonly byte[] _postBox;
            private readonly int _capLines;
            private readonly System.Collections.Generic.List<string> _lines = new System.Collections.Generic.List<string>();
            private bool _frameDumped;
            // Capture is armed on the FIRST protected-mode instruction seen during the
            // exception test (POST >= 0x26). The banner-print that precedes it is all
            // real-mode INT 10h and would otherwise fill the whole cap.
            private bool _armed;
            // Per-(CS:IP) visit cap so tight delay/fill loops (the 128-entry IDT
            // build and the 65535-iteration DEC DI / JNZ spin) collapse to a few
            // lines and the capture reaches the LATER exception sub-tests.
            private readonly System.Collections.Generic.Dictionary<uint, int> _ipVisits = new System.Collections.Generic.Dictionary<uint, int>();
            private const int PerIpCap = 6;

            /// <summary>Captured trace lines.</summary>
            public System.Collections.Generic.List<string> Lines => _lines;

            /// <summary>True once the line cap is reached (tells the run loop to stop tracing).</summary>
            public bool Done => _lines.Count >= _capLines;

            public HandlerDisasmTracer(PcAt286Machine machine, byte[] postBox, int capLines)
            {
                _machine = machine;
                _postBox = postBox;
                _capLines = capLines;
            }

            public void Trace(in RetroCore.CPU.Base.CpuTraceEvent evt, RetroCore.CPU.Base.CpuTraceStage stage, StringBuilder output)
            {
                if (stage != RetroCore.CPU.Base.CpuTraceStage.BeforeExecution) return;
                if (_lines.Count >= _capLines) return;
                if (_postBox[0] < 0x26) return;

                ref RetroCore.CPU.Intelx86.CpuState8086 s = ref _machine.Cpu80x86.Registers.State;
                bool pe = (s.CR0 & 1u) != 0;
                string mode = s.Vm ? "V86 " : (pe ? "PROT" : "REAL");

                // Arm on the first protected-mode instruction of the exception test.
                if (!_armed)
                {
                    if (!pe) return;       // still in the real-mode banner-print preamble
                    _armed = true;
                }
                // Keep capturing the real-mode resume after the reset so we see the BIOS
                // evaluate the saved exception result and branch to PASS/FAIL. The per-IP
                // cap below collapses the INT 10h print loops so this stays bounded.

                // True instruction-start offset (the trace fires AFTER the opcode fetch,
                // so s.IP has already advanced; InstructionStartIp is the real CS:IP).
                ushort startIp = s.InstructionStartIp;

                // One-shot: dump the INT 5 (#BR) stack frame the handler sees on entry.
                if (!_frameDumped && s.CS == 0x0008 && startIp == 0x2346)
                {
                    _frameDumped = true;
                    uint sp = s.SsBase + s.SP;
                    ushort fIp = (ushort)(_machine.Bus.ReadMemory(sp) | (_machine.Bus.ReadMemory(sp + 1) << 8));
                    ushort fCs = (ushort)(_machine.Bus.ReadMemory(sp + 2) | (_machine.Bus.ReadMemory(sp + 3) << 8));
                    ushort fFl = (ushort)(_machine.Bus.ReadMemory(sp + 4) | (_machine.Bus.ReadMemory(sp + 5) << 8));
                    _lines.Add($">>> #BR handler entry: pushed frame @ SS:SP={s.SS:X4}:{s.SP:X4} -> IP={fIp:X4} CS={fCs:X4} FLAGS={fFl:X4}");
                }

                // Collapse hot loops: cap how many times any single CS:IP is logged.
                uint ipKey = ((uint)s.CS << 16) | startIp;
                _ipVisits.TryGetValue(ipKey, out int seen);
                _ipVisits[ipKey] = seen + 1;
                if (seen >= PerIpCap) return;

                uint lin = s.CsBase + startIp;
                byte b0 = _machine.Bus.ReadMemory(lin);
                byte b1 = _machine.Bus.ReadMemory(lin + 1);
                byte b2 = _machine.Bus.ReadMemory(lin + 2);
                byte b3 = _machine.Bus.ReadMemory(lin + 3);
                byte b4 = _machine.Bus.ReadMemory(lin + 4);
                byte b5 = _machine.Bus.ReadMemory(lin + 5);
                string fl = $"{(s.OF ? "O" : "-")}{(s.DF ? "D" : "-")}{(s.IF ? "I" : "-")}{(s.SF ? "S" : "-")}{(s.ZF ? "Z" : "-")}{(s.AF ? "A" : "-")}{(s.PF ? "P" : "-")}{(s.CF ? "C" : "-")} IOPL{s.Iopl}{(s.Nt ? " NT" : "")}";
                _lines.Add($"{mode} {s.CS:X4}:{startIp:X4} CPL{s.CS & 3} [{b0:X2} {b1:X2} {b2:X2} {b3:X2} {b4:X2} {b5:X2}] AX{s.AX:X4} BX{s.BX:X4} CX{s.CX:X4} DX{s.DX:X4} SI{s.SI:X4} DI{s.DI:X4} BP{s.BP:X4} SP{s.SP:X4} SS{s.SS:X4} {fl}");
            }
        }

        private static string ReadCga(PcAt286Machine machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : (ch == 0 ? ' ' : '.'));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Diagnostic (Explicit): MEASURE the four late-POST config/timing errors the Award 286
        /// BIOS prints after the exception test passes — REFRESH TIMING, EQUIPMENT CONFIGURATION,
        /// DISKETTE DRIVES MISMATCH, REAL TIME CLOCK. Boots until the screen reaches the "PRESS F1"
        /// prompt (the errors fire just before it), capturing:
        ///  - every CMOS (port 0x70 index / 0x71 data) read+write decoded as CMOS[index] with CS:IP.
        ///  - the port-0x61 refresh-bit (bit 4) toggle count the BIOS actually observed.
        ///  - PIT (0x40-0x43) + FDC (0x3F2/0x3F4/0x3F5/0x3F7) access counts.
        ///  - the instruction count at which each error string first appears on screen.
        ///  - the last ~90 distinct relevant-port I/O lines before the F1 prompt.
        /// Writes pcat-postconfig-diag.txt to the scratch dir. No assertion beyond running.
        /// </summary>
        [Test, Explicit]
        public void Diag_286_late_post_config_errors()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("award rom not staged.");

            string? img = null;
            for (int i = 0; i < FloppyCandidates.Length; i++)
                if (File.Exists(FloppyCandidates[i])) { img = FloppyCandidates[i]; break; }

            PcAt286Machine machine = PcAtTestBios.New286(rom);
            if (img != null) machine.MountFloppy(0, File.ReadAllBytes(img!), "pcdos330.img");

            // CMOS index latch (last value written to port 0x70, low 7 bits).
            int cmosIndex = 0;
            // Per-CMOS-register access tally (read count, write count, last value).
            int[] cmosRd = new int[128];
            int[] cmosWr = new int[128];
            int[] cmosLastVal = new int[128];
            for (int i = 0; i < 128; i++) cmosLastVal[i] = -1;

            // Distinct ordered log of every CMOS data access (the meat).
            System.Collections.Generic.List<string> cmosTrace = new System.Collections.Generic.List<string>();
            // Ring of the last distinct relevant-port I/O.
            System.Collections.Generic.List<string> ring = new System.Collections.Generic.List<string>();

            // Refresh-bit observation: count how many times bit 4 of port 0x61 changed
            // across consecutive reads (what the BIOS's refresh-timing loop actually sees).
            int p61Reads = 0; int p61Bit4Toggles = 0; int lastBit4 = -1;
            int pitAcc = 0; int fdcAcc = 0;

            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                var s = machine.Cpu80x86.Registers.State;
                if (port == 0x70 && isWrite) { cmosIndex = value & 0x7F; }
                if (port == 0x71)
                {
                    int idx = cmosIndex & 0x7F;
                    if (isWrite) { cmosWr[idx]++; cmosLastVal[idx] = value; }
                    else cmosRd[idx]++;
                    string l = $"  CMOS[{idx:X2}] {(isWrite ? "<=" : "=>")} 0x{value:X2} @{s.CS:X4}:{s.IP:X4}";
                    if (cmosTrace.Count == 0 || cmosTrace[cmosTrace.Count - 1] != l) cmosTrace.Add(l);
                    if (cmosTrace.Count > 400) cmosTrace.RemoveAt(0);
                }
                if (port == 0x61 && !isWrite)
                {
                    p61Reads++;
                    int b4 = (value & 0x10) != 0 ? 1 : 0;
                    if (lastBit4 >= 0 && b4 != lastBit4) p61Bit4Toggles++;
                    lastBit4 = b4;
                }
                if (port >= 0x40 && port <= 0x43) pitAcc++;
                if (port == 0x3F2 || port == 0x3F4 || port == 0x3F5 || port == 0x3F7) fdcAcc++;

                // Ring of relevant ports only.
                bool rel = port == 0x70 || port == 0x71 || port == 0x61 ||
                           (port >= 0x40 && port <= 0x43) ||
                           port == 0x3F2 || port == 0x3F4 || port == 0x3F5 || port == 0x3F7;
                if (rel)
                {
                    string line = $"  {(isWrite ? "OUT" : "IN ")} 0x{port:X4} {(isWrite ? "<=" : "=>")} 0x{value:X2} @{s.CS:X4}:{s.IP:X4}";
                    if (ring.Count == 0 || ring[ring.Count - 1] != line) ring.Add(line);
                    if (ring.Count > 90) ring.RemoveAt(0);
                }
            };

            machine.Reset();

            // Screen-error first-appearance markers.
            string[] markers = { "REFRESH TIMING", "EQUIPMENT CONFIGURATION", "DISKETTE DRIVES", "REAL TIME CLOCK", "PRESS F1" };
            long[] markerAt = new long[markers.Length];
            for (int i = 0; i < markerAt.Length; i++) markerAt[i] = -1;

            long total = 0; bool reachedF1 = false;
            for (int c = 0; c < 200 && !reachedF1; c++)   // up to 1B instr; breaks at F1
            {
                total += machine.Run(5_000_000);
                string screen = ReadCga(machine);
                for (int m = 0; m < markers.Length; m++)
                {
                    if (markerAt[m] < 0 && screen.Contains(markers[m]))
                    {
                        markerAt[m] = total;
                        if (m == markers.Length - 1) reachedF1 = true;
                    }
                }
                if (machine.RunState == MachineRunState.Halted) break;
            }

            string finalScreen = ReadCga(machine);

            // BIOS data area (segment 0x40) snapshot — what the BIOS DETECTED, so we can
            // seed CMOS to match instead of guessing.
            ushort equipWord = (ushort)(machine.Bus.ReadMemory(0x410) | (machine.Bus.ReadMemory(0x411) << 8));  // 40:10 INT 11h equipment word
            byte videoMode = machine.Bus.ReadMemory(0x449);                                                     // 40:49 current video mode
            byte videoCols = machine.Bus.ReadMemory(0x44A);                                                     // 40:4A text columns
            ushort timerTick = (ushort)(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8));  // 40:6C timer-tick low
            // Live RTC time registers (port 0x70/0x71) — seconds/min/hour/day/month/year (BCD).
            byte[] rtcTime = new byte[10];
            for (int i = 0; i < 10; i++) rtcTime[i] = machine.Rtc.ReadRegisterDirect(i);
            string bda =
                $"BIOS data area + RTC after POST:\n" +
                $"  40:10 equipment word = 0x{equipWord:X4}  (bits: floppy/video/coproc)\n" +
                $"  40:49 video mode = 0x{videoMode:X2}   40:4A cols = {videoCols}\n" +
                $"  40:6C timer tick = 0x{timerTick:X4} (0 = timer IRQ0 never advanced BDA)\n" +
                $"  RTC time regs (BCD) sec={rtcTime[0]:X2} min={rtcTime[2]:X2} hr={rtcTime[4]:X2} dow={rtcTime[6]:X2} day={rtcTime[7]:X2} mon={rtcTime[8]:X2} yr={rtcTime[9]:X2}\n" +
                $"  RTC RegA={machine.Rtc.ReadRegisterDirect(0x0A):X2} RegB={machine.Rtc.ReadRegisterDirect(0x0B):X2} RegD={machine.Rtc.ReadRegisterDirect(0x0D):X2}\n";


            // Build the CMOS register summary (only touched registers).
            StringBuilder cmosSum = new StringBuilder();
            for (int i = 0; i < 128; i++)
            {
                if (cmosRd[i] == 0 && cmosWr[i] == 0) continue;
                cmosSum.AppendLine($"  CMOS[{i:X2}]: reads={cmosRd[i]} writes={cmosWr[i]} lastWrite={(cmosLastVal[i] < 0 ? "--" : cmosLastVal[i].ToString("X2"))}");
            }

            StringBuilder mk = new StringBuilder();
            for (int m = 0; m < markers.Length; m++)
                mk.AppendLine($"  \"{markers[m]}\" first seen @ {(markerAt[m] < 0 ? "NEVER" : "instr " + markerAt[m])}");

            var stf = machine.Cpu80x86.Registers.State;
            string report =
                $"=== Award 286 late-POST config/timing diagnostic ===\n" +
                $"state={machine.RunState} instr={total} CS:IP={stf.CS:X4}:{stf.IP:X4} reachedF1={reachedF1}\n\n" +
                $"refresh (port 0x61): reads={p61Reads} bit4-toggles-observed={p61Bit4Toggles}\n" +
                $"PIT (0x40-0x43) accesses={pitAcc}   FDC (0x3F2/4/5/7) accesses={fdcAcc}\n\n" +
                $"error-string first appearance:\n{mk}\n" +
                $"{bda}\n" +
                $"CMOS registers touched:\n{cmosSum}\n" +
                $"full CMOS data-port trace:\n{string.Join("\n", cmosTrace)}\n\n" +
                $"last relevant-port I/O before F1:\n{string.Join("\n", ring)}\n\n" +
                $"final screen:\n{finalScreen}";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-postconfig-diag.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            Assert.Pass();
        }

        /// <summary>
        /// Diagnostic (Explicit): measure the PIT-vs-RTC time base. Counts the REAL PIT counter-0 OUT
        /// pulses (= IRQ0 firings) and counter-1 OUT pulses (= DRAM-refresh toggles) while booting the
        /// Award 286 BIOS to the F1 prompt, then reads the scheduler's own emulated nanoseconds and the
        /// RTC seconds+minutes. Proves the PIT (18.2 Hz) and the MC146818 share ONE consistent time base.
        /// </summary>
        [Test, Explicit]
        public void Diag_286_pit_rtc_timebase()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("award rom not staged.");

            PcAt286Machine machine = PcAtTestBios.New286(rom);

            // Count REAL PIT OUT transitions. Counter 0 -> IRQ0 (rising edges); counter 1 -> refresh.
            long ch0Rising = 0, ch1Falling = 0;
            machine.Pit.OnClockOut += (counterId, state) =>
            {
                if (counterId == 0 && state) ch0Rising++;
                else if (counterId == 1 && !state) ch1Falling++;
            };

            machine.Reset();

            bool reachedF1 = false;
            for (int c = 0; c < 200 && !reachedF1; c++)
            {
                machine.Run(5_000_000);
                if (ReadCga(machine).Contains("PRESS F1")) reachedF1 = true;
                if (machine.RunState == MachineRunState.Halted) break;
            }


            long schedNs = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
            double schedSeconds = schedNs / 1_000_000_000.0;
            byte rtcSec = machine.Rtc.ReadRegisterDirect(0x00);
            byte rtcMin = machine.Rtc.ReadRegisterDirect(0x02);
            int rtcSeconds = (rtcMin >> 4) * 600 + (rtcMin & 0x0F) * 60 + (rtcSec >> 4) * 10 + (rtcSec & 0x0F);

            string report =
                $"=== Award 286 PIT-vs-RTC time-base diagnostic ===\n" +
                $"reachedF1={reachedF1}  scheduler emulated {schedSeconds:F3} s\n" +
                $"PIT ch0 IRQ0 = {ch0Rising} ({(schedSeconds>0?ch0Rising/schedSeconds:0):F2} Hz)\n" +
                $"PIT ch1 refresh falling = {ch1Falling} ({(schedSeconds>0?ch1Falling/schedSeconds:0):F0} Hz)\n" +
                $"RTC = {rtcSeconds} s (sec={rtcSec:X2} min={rtcMin:X2})\n" +
                $"RTC-s / scheduler-s ratio = {(schedSeconds>0?rtcSeconds/schedSeconds:0):F3} (about 1.0 means ONE consistent time base)\n";

            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-pit-rtc-timebase.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);
            Assert.Pass();
        }

        // ── REFRESH-TIMING validation (no host wall-clock; deterministic virtual time) ──
        //
        // The Award 286 BIOS refresh-rate POST polls port-0x61 bit 4 (the DRAM-refresh-detect
        // toggle, driven by PIT counter 1) and counts how fast it toggles. Before concluding the
        // failure is a CPU cycle-accuracy problem, these tests prove the BIOS-VISIBLE refresh path
        // is itself correct: (1) bit 4 toggles at the expected virtual-PIT interval, (2) the PIT
        // advances from emulated CPU cycles and NOT from host wall-clock time, and (3) PIT counter 1
        // is programmed/decoded as the AT BIOS expects (mode 2, reload 18). Decision rule per
        // src\docs — if these pass, the residual REFRESH failure is isolated to the 286
        // instruction cycle model, not the chip / coupling path.

        /// <summary>
        /// The 8254 PIT input clock (1.193182 MHz) — same constant the machine uses internally.
        /// </summary>
        private const double PitClockHz = 1_193_182.0;

        /// <summary>286 AT CPU clock — 6 MHz, the rate the device scheduler is driven at.</summary>
        private const int Cpu286Hz = 6_000_000;

        /// <summary>
        /// Program PIT counter 1 exactly as the AT BIOS does for DRAM refresh: control word 0x54
        /// (select counter 1, RW = LSB only, mode 2 rate-generator, binary) then reload value 18.
        /// At reload 18 the counter-1 OUT pulses low once every 18 PIT input ticks ≈ 15.085 µs,
        /// which is the canonical PC/AT refresh interval. Counter-1 GATE is tied high in the ctor.
        /// </summary>
        /// <param name="machine">The machine whose PIT is programmed via its system bus.</param>
        private static void ProgramRefreshCounter1(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x43, 0x54);   // ctrl: ctr1, LSB-only, mode 2, binary
            machine.Bus.WriteIO(0x41, 18);     // reload = 18 (0x12)
        }

        /// <summary>
        /// TEST 1 — port-0x61 bit 4 toggles at the expected virtual-PIT interval.
        /// Advances the device scheduler in single-PIT-tick steps (no CPU, no ROM, no host clock)
        /// and records every CPU-tick position where bit 4 flips. With counter 1 in mode 2 reload 18,
        /// bit 4 must flip once per 18 PIT ticks; at the 6 MHz / 1.193182 MHz divider (5 CPU ticks
        /// per PIT tick) that is ≈ 90 CPU cycles per flip — the prompt's 6 MHz refresh figure.
        /// </summary>
        [Test]
        public void Refresh_port61_bit4_toggles_at_expected_pit_interval()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.Reset();
            ProgramRefreshCounter1(machine);

            int pitDivider = (int)System.Math.Round(Cpu286Hz / PitClockHz);   // = 5 CPU ticks / PIT tick
            Assert.That(pitDivider, Is.EqualTo(5), "286 PIT divider should be round(6e6/1.193182e6)=5.");

            int lastBit4 = machine.Bus.ReadIO(0x61) & 0x10;
            int flips = 0;
            long lastFlipPitTick = 0;
            long sumIntervalPitTicks = 0;
            long firstFlipPitTick = -1;

            // Advance ~3000 PIT ticks (≈ 2.5 ms virtual) one PIT tick at a time.
            const int PitTicksToRun = 3000;
            for (int t = 1; t <= PitTicksToRun; t++)
            {
                machine.DeviceScheduler!.ProcessTicks(pitDivider);   // one PIT tick
                int b4 = machine.Bus.ReadIO(0x61) & 0x10;
                if (b4 != lastBit4)
                {
                    lastBit4 = b4;
                    flips++;
                    if (firstFlipPitTick < 0) firstFlipPitTick = t;
                    else sumIntervalPitTicks += (t - lastFlipPitTick);
                    lastFlipPitTick = t;
                }
            }

            Assert.That(flips, Is.GreaterThan(0), "port-0x61 bit 4 never toggled — refresh-detect path is dead.");

            // Average PIT ticks between flips must be ≈ the reload value (18). Allow a small band
            // for the one-clock low pulse and the read-after-advance sampling phase.
            double avgIntervalPitTicks = flips > 1 ? (double)sumIntervalPitTicks / (flips - 1) : 0;
            Assert.That(avgIntervalPitTicks, Is.InRange(16.0, 20.0),
                $"bit-4 flip interval = {avgIntervalPitTicks:F2} PIT ticks; expected ≈ 18 (reload value).");

            double avgCpuCyclesPerFlip = avgIntervalPitTicks * pitDivider;
            TestContext.Progress.WriteLine(
                $"Refresh bit4: {flips} flips in {PitTicksToRun} PIT ticks; " +
                $"avg interval {avgIntervalPitTicks:F2} PIT ticks ≈ {avgCpuCyclesPerFlip:F1} CPU cycles (6 MHz).");
        }

        /// <summary>
        /// TEST 2 — the PIT is driven by emulated CPU cycles, never by host wall-clock time.
        /// Reads bit 4 and the scheduler's virtual nanoseconds, sleeps real host time WITHOUT
        /// advancing the scheduler, and confirms NOTHING changed; then advances emulated CPU cycles
        /// and confirms virtual time and bit 4 DO move. This is the regression guard against ever
        /// reintroducing DateTime.Now / Stopwatch / TickCount into the refresh-detect path.
        /// </summary>
        [Test]
        public void Refresh_pit_is_not_host_wall_clock_driven()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.Reset();
            ProgramRefreshCounter1(machine);

            long nsBefore = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
            int bit4Before = machine.Bus.ReadIO(0x61) & 0x10;

            // Real host time elapses, but we deliberately do NOT advance the scheduler.
            Thread.Sleep(60);

            long nsAfterSleep = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
            int bit4AfterSleep = machine.Bus.ReadIO(0x61) & 0x10;

            Assert.That(nsAfterSleep, Is.EqualTo(nsBefore),
                "virtual time advanced while only host wall-clock time passed — PIT is host-clock driven.");
            Assert.That(bit4AfterSleep, Is.EqualTo(bit4Before),
                "port-0x61 bit 4 changed from host wall-clock time alone — refresh is not deterministic.");

            // Now advance enough emulated CPU cycles to cross at least one refresh interval.
            int pitDivider = (int)System.Math.Round(Cpu286Hz / PitClockHz);
            machine.DeviceScheduler!.ProcessTicks(pitDivider * 40);   // ~40 PIT ticks > one flip

            long nsAfterRun = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
            Assert.That(nsAfterRun, Is.GreaterThan(nsBefore),
                "virtual time did not advance after running emulated CPU cycles.");
        }

        /// <summary>
        /// TEST 3 — PIT counter 1 programming is decoded correctly (mode 2, reload 18) and the
        /// counter actually counts down from the reload value when the scheduler advances. This
        /// proves the chip-side programming the AT BIOS performs is honoured, so a wrong refresh
        /// interval can be attributed to the CPU loop timing rather than a mis-decoded counter.
        /// </summary>
        [Test]
        public void Refresh_pit_channel1_programming_is_decoded()
        {
            PcAt286Machine machine = PcAtTestBios.New286(PcAtTestBios.Award286);
            machine.Reset();
            ProgramRefreshCounter1(machine);

            Assert.That(machine.Pit.GetCounterMode(1), Is.EqualTo(Mode.Mode2),
                "counter 1 should be in mode 2 (rate generator) after the AT refresh programming.");
            Assert.That(machine.Pit.GetCounterReload(1), Is.EqualTo(18u),
                "counter 1 reload value should be 18 (the AT DRAM-refresh divisor).");

            // Advance a few PIT ticks and confirm the live counter is within the reload window.
            int pitDivider = (int)System.Math.Round(Cpu286Hz / PitClockHz);
            machine.DeviceScheduler!.ProcessTicks(pitDivider * 5);
            ushort live = machine.Pit.GetCounterValue(1);
            Assert.That(live, Is.LessThanOrEqualTo((ushort)18),
                $"counter 1 live value {live} exceeds its reload 18 — counter not loaded/counting.");
        }

        /// <summary>
        /// TEST 4 — golden trace of the Award 286 BIOS refresh loop. Boots with the real ROM and
        /// captures, for every IN from port 0x61 during the first refresh-poll burst: CS:IP, the
        /// returned value + bit 4, virtual CPU cycles, virtual PIT ticks, counter-1 mode/reload/
        /// counter, whether bit 4 changed, and the running DX count the BIOS accumulates. Also logs
        /// every PIT control/data write and POST code. Writes pcat-refresh-loop-trace.txt and asserts
        /// the invariants that must hold if the refresh path is sound: bit 4 actually toggles, and the
        /// observed bit-4 interval is a physically plausible number of PIT ticks. Skips without the ROM.
        /// </summary>
        [Test]
        public void Refresh_loop_trace_guard()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
            if (!File.Exists(rom)) Assert.Ignore("award rom not staged — refresh-loop golden trace skipped.");

            PcAt286Machine machine = PcAtTestBios.New286(rom);
            int pitDivider = (int)System.Math.Round(Cpu286Hz / PitClockHz);

            System.Collections.Generic.List<string> pitWrites = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> refreshTrace = new System.Collections.Generic.List<string>();

            // Measure the refresh period AT THE CHIP (counter-1 OUT falling edges), NOT from the
            // BIOS's port-0x61 sampling. The BIOS reads port 0x61 from many different loops at very
            // different (and slow) rates — a memory test that touches bit 4 once per ~45 000-cycle
            // iteration aliases the 18-tick toggle into a meaningless average. The chip-level falling
            // edge count divided by the elapsed virtual PIT ticks is the true refresh interval and is
            // the only honest "is the refresh path correct?" metric.
            long ch1Falling = 0;
            machine.Pit.OnClockOut += (counterId, state) =>
            {
                if (counterId == 1 && !state) ch1Falling++;
            };

            int p61Reads = 0;
            int lastBit4 = -1;
            long lastEdgeCpuCycle = -1;
            long lastEdgePitTick = -1;
            int readsSinceEdge = 0;
            int bit4Edges = 0;
            long sumEdgeIntervalPitTicks = 0;
            int dxAtFirstEdge = -1;
            int lastDx = -1;

            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                var s = machine.Cpu80x86.Registers.State;
                long ns = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
                long nsPerTick = machine.DeviceScheduler!.NanosecondsPerTick;
                long cpuCycles = nsPerTick > 0 ? ns / nsPerTick : 0;
                long pitTicks = pitDivider > 0 ? cpuCycles / pitDivider : 0;

                // PIT control/data writes + POST code, decoded.
                if (isWrite && (port == 0x43 || port == 0x40 || port == 0x41 || port == 0x42 || port == 0x80))
                {
                    string w = $"  OUT 0x{port:X2} <= 0x{value:X2} @{s.CS:X4}:{s.IP:X4} " +
                               $"[ch1 mode={machine.Pit.GetCounterModeNumber(1)} reload={machine.Pit.GetCounterReload(1)}]";
                    // Dedupe consecutive identical lines (e.g. the 191× read-back loop at F000:03BA).
                    if (pitWrites.Count == 0 || pitWrites[pitWrites.Count - 1] != w) pitWrites.Add(w);
                    if (pitWrites.Count > 200) pitWrites.RemoveAt(0);
                }

                if (port == 0x61 && !isWrite)
                {
                    p61Reads++;
                    readsSinceEdge++;
                    int b4 = (value & 0x10) != 0 ? 1 : 0;
                    bool changed = lastBit4 >= 0 && b4 != lastBit4;
                    long cyclesSinceEdge = lastEdgeCpuCycle >= 0 ? cpuCycles - lastEdgeCpuCycle : 0;
                    long pitSinceEdge = lastEdgePitTick >= 0 ? pitTicks - lastEdgePitTick : 0;

                    // Capture the first refresh-poll burst (cap the line count).
                    if (refreshTrace.Count < 400)
                    {
                        refreshTrace.Add(
                            $"  IN61 @{s.CS:X4}:{s.IP:X4} val=0x{value:X2} b4={b4} " +
                            $"cpu={cpuCycles} pit={pitTicks} " +
                            $"ch1[m{machine.Pit.GetCounterModeNumber(1)} r{machine.Pit.GetCounterReload(1)} c{machine.Pit.GetCounterValue(1)}] " +
                            $"DX={s.DX} {(changed ? $"<EDGE +{cyclesSinceEdge}cyc +{pitSinceEdge}pit reads={readsSinceEdge}>" : "")}");
                    }

                    if (changed)
                    {
                        bit4Edges++;
                        if (dxAtFirstEdge < 0) dxAtFirstEdge = s.DX;
                        if (lastEdgePitTick >= 0) sumEdgeIntervalPitTicks += pitSinceEdge;
                        lastEdgeCpuCycle = cpuCycles;
                        lastEdgePitTick = pitTicks;
                        readsSinceEdge = 0;
                    }
                    lastBit4 = b4;
                    lastDx = s.DX;
                }
            };

            machine.Reset();

            bool reachedF1 = false;
            long total = 0;
            for (int c = 0; c < 200 && !reachedF1; c++)
            {
                total += machine.Run(5_000_000);
                string screen = ReadCga(machine);
                if (screen.Contains("PRESS F1") || screen.Contains("REFRESH TIMING")) reachedF1 = true;
                if (machine.RunState == MachineRunState.Halted) break;
                // Stop early once we have a solid refresh sample to keep the trace focused.
                if (bit4Edges > 40) break;
            }


            // BIOS-observed (aliased) interval — reported for context only, NOT asserted.
            double avgEdgeIntervalPitTicks = bit4Edges > 1 ? (double)sumEdgeIntervalPitTicks / (bit4Edges - 1) : 0;
            double avgEdgeIntervalCpuCycles = avgEdgeIntervalPitTicks * pitDivider;

            // Chip-level (true) refresh interval — elapsed virtual PIT ticks per counter-1 OUT
            // falling edge. This is independent of how fast the BIOS happens to sample port 0x61.
            long endNs = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
            long endNsPerTick = machine.DeviceScheduler!.NanosecondsPerTick;
            long endCpuCycles = endNsPerTick > 0 ? endNs / endNsPerTick : 0;
            long endPitTicks = pitDivider > 0 ? endCpuCycles / pitDivider : 0;
            double chipPitTicksPerRefresh = ch1Falling > 0 ? (double)endPitTicks / ch1Falling : 0;

            string report =
                $"=== Award 286 refresh-loop golden trace ===\n" +
                $"instr={total} p61Reads={p61Reads} bit4Edges(BIOS-observed)={bit4Edges}\n" +
                $"CHIP refresh: counter-1 OUT falling edges={ch1Falling} over {endPitTicks} PIT ticks " +
                $"→ {chipPitTicksPerRefresh:F2} PIT ticks/refresh (expect ≈ reload 18)\n" +
                $"BIOS-observed bit4 interval (ALIASED, not asserted) = {avgEdgeIntervalPitTicks:F2} PIT ticks " +
                $"≈ {avgEdgeIntervalCpuCycles:F1} CPU cycles\n" +
                $"DX at first edge = {dxAtFirstEdge}   last DX = {lastDx}\n\n" +
                $"PIT / POST writes:\n{string.Join("\n", pitWrites)}\n\n" +
                $"refresh-poll trace (first burst):\n{string.Join("\n", refreshTrace)}\n";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, "pcat-refresh-loop-trace.txt"), report); } catch (IOException) { }
            TestContext.Progress.WriteLine(report);

            // Invariants that must hold if the BIOS-visible refresh path is sound.
            Assert.That(bit4Edges, Is.GreaterThan(0),
                "BIOS never observed a port-0x61 bit-4 transition — refresh-detect path is broken.");
            Assert.That(ch1Falling, Is.GreaterThan(0),
                "PIT counter 1 produced no OUT falling edges — refresh counter never pulsed.");
            Assert.That(chipPitTicksPerRefresh, Is.InRange(12.0, 26.0),
                $"chip refresh interval {chipPitTicksPerRefresh:F2} PIT ticks is wrong for a reload-18 counter — " +
                "the chip/coupling path is the bug, not the CPU cycle model.");
        }
    }
}
