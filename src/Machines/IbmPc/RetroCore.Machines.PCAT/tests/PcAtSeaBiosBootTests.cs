//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Boot bring-up diagnostic for <see cref="PcAt386Machine"/> — runs the real Bochs
    /// BIOS (LGPL) when present in the machine ROMs folder and records how far POST
    /// gets via the BIOS debug-port log (ports 0x402 / 0x403 / 0xE9). Skips gracefully
    /// when no ROM is installed so CI without ROMs stays green. Modelled on the
    /// PC/XT <c>BootDiagnosticTests</c>.
    /// </summary>
    /// <remarks>
    /// Achieved milestone: with the 8042 + MC146818 + the VGA BIOS option ROM (0xC0000)
    /// wired, POST runs the 8042 self-test, PCI enumeration, the memory test, the
    /// option-ROM scan and the VGA BIOS init, then prints its banner via INT 10h — which
    /// the CGA card renders to the text page. The anchor below asserts that banner (a
    /// full visible-POST anchor). POST then derails at the BIOS's "rombios32" 32-bit
    /// self-relocation (it copies a 32-bit segment to RAM at 0x7989 but the destination
    /// stays empty) — see <c>PcAtDerailFinderTests</c>; that 386 protected-mode /
    /// relocation step in the shared CPU core is the next blocker for full boot.
    /// </remarks>
    [TestFixture]
    public class PcAtSeaBiosBootTests
    {
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\72b53099-9b94-4e66-b8d8-0aad392ee7b8\scratchpad";

        /// <summary>
        /// Boot regression: the 286 with a real AT BIOS (OpenAT) completes full POST —
        /// all device checks, the protected-mode memory test (returning to real mode via
        /// the 286 shutdown→reset handoff), the option-ROM scan — and reaches the BIOS
        /// bootstrap. Asserts the visible POST output rendered to the text page. Skips
        /// when the SysVue ROM is not staged.
        /// The SysVue / OpenAT ROM (atbios.rom) is deliberately NOT in the 286 ROM list (it is
        /// a diagnostic BIOS that does not boot a disk), so this test selects it by name
        /// through <see cref="PcAtTestBios"/>, which sets it on this machine object only.
        /// </summary>
        [Test]
        public void Boot_286_completes_post_and_reaches_bootstrap()
        {
            string rom = @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\atbios.rom";
            if (!File.Exists(rom)) Assert.Ignore("SysVue atbios.rom not staged in PCAT ROMs.");
            PcAt286Machine machine = PcAtTestBios.New286(rom);
            bool resolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].Slot == "bios" && machine.RomReport[i].State == RomSlotState.Overridden)
                    resolved = true;
            if (!resolved) Assert.Ignore("SysVue atbios.rom override was not applied.");

            machine.Reset();
            string screen = string.Empty;
            long total = 0;
            for (int c = 0; c < 80; c++)
            {
                total += machine.Run(2_000_000);
                screen = ReadCgaText(machine, out _);
                if (screen.Contains("Booting System")) break;   // reached the bootstrap
            }

            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-286-boot.txt"),
                    $"=== PC/AT 286 + real BIOS ===\ninstr={total} state={machine.RunState}\n{screen}\n");
            }
            catch (IOException) { }
            TestContext.Progress.WriteLine(screen);

            // Anchors that remain on screen at the bootstrap (the POST banner scrolls off).
            Assert.That(screen, Does.Contain("Keyboard Function.....OK"), "keyboard POST check did not pass.");
            Assert.That(screen, Does.Contain("Hard Disk Check.......OK"), "hard-disk POST check did not pass.");
            Assert.That(screen, Does.Contain("Ext Ram"), "extended-memory test did not run (shutdown→reset handoff regressed).");
            Assert.That(screen, Does.Contain("Booting System"),
                "POST did not reach the bootstrap — boot regressed. See pcat-286-boot.txt.");
        }

        // Read the 80x25 CGA text page (0xB8000) as printable text.
        private static string ReadCgaText(PcAt286Machine machine, out int nonBlank)
        {
            StringBuilder scr = new StringBuilder();
            int nb = 0;
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    if (ch >= 0x20 && ch < 0x7F) { scr.Append((char)ch); nb++; }
                    else scr.Append(ch == 0 ? ' ' : '.');
                }
                scr.Append('\n');
            }
            nonBlank = nb;
            return scr.ToString();
        }

        /// <summary>
        /// Run the Bochs rombios on the 486 and record the POST debug log + CPU trajectory.
        /// The Bochs rombios executes CPUID in its 32-bit POST stage, so it needs the 486
        /// (measured 2026-09-06: on the 386 it stops at 0F A2 at 0010:000E2ADC with #UD).
        /// The boot anchor is the BIOS banner on the text page.
        /// </summary>
        [Test]
        public void Boot_486_runs_bochs_bios_and_records_post_progress()
        {
            PcAt486Machine machine = PcAtTestBios.New486(PcAtTestBios.Bochs);
            RunBochsBiosAndAssertBanner(machine, "486");
        }

        /// <summary>
        /// The 386 pairs with a real/clone 386 BIOS the user stages in PCAT\ROMs (see the
        /// PcAt386Machine ROM list). With no such ROM the test is ignored, never green by
        /// accident. With one staged it must at least put text on the screen; tighten this
        /// anchor (boot sector, DOS prompt) as the real-386-BIOS track advances.
        /// </summary>
        [Test]
        public void Boot_386_real_bios_puts_text_on_screen()
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                // Only the system-BIOS slot counts: the VGA option-ROM slot resolves on its own
                // (VGABIOS-lgpl-latest.bin is always staged) and must not make a machine with
                // no system BIOS look bootable.
                if (report[i].Slot == "bios" &&
                    (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden))
                    biosResolved = true;
            }
            if (!biosResolved)
                Assert.Ignore("No 386 BIOS staged in the PCAT ROMs folder — the 386 boot smoke is skipped.");

            machine.Reset();
            long total = 0;
            for (int c = 0; c < 20; c++)
            {
                total += machine.Run(2_000_000);
                if (machine.RunState == MachineRunState.Halted) break;
            }
            int nonBlank = 0;
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    if (ch > 0x20 && ch < 0x7F) nonBlank++;
                }
            }
            Assert.That(nonBlank, Is.GreaterThan(0),
                $"the staged 386 BIOS put nothing on the text page after {total} instructions (state={machine.RunState}, CS:EIP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.EIP:X8}).");
        }

        /// <summary>
        /// The 486 + Bochs rombios boots PC-DOS 3.30 from the floppy in A:. The rombios waits
        /// out its "Press F12 for boot menu" delay on the 18.2 Hz tick (about 1.1 M instructions
        /// per tick at the 20 M instructions/s pace), so the budget is generous: 400 M
        /// instructions, sampled every 4 M for the DOS sign-on. Skipped (never green by
        /// accident) when the floppy image or the BIOS is not staged.
        /// </summary>
        [Test]
        public void Boot_486_from_pcdos_floppy()
        {
            BootFromPcDosFloppy(PcAtTestBios.New486(PcAtTestBios.Bochs), "486", null);
        }

        /// <summary>
        /// The 386 + a real 386 AT BIOS boots PC-DOS 3.30 from the floppy in A:. Verified
        /// 2026-09-06 with the DTK 386sx BIOS 4.26 (3cto001.bin). Skipped when no 386 BIOS
        /// is staged in the PCAT ROMs folder, so it can never pass by accident.
        /// </summary>
        [Test]
        public void Boot_386_from_pcdos_floppy()
        {
            BootFromPcDosFloppy(PcAtTestBios.New386(PcAtTestBios.Dtk386), "386", "01-date-prompt-floppy");
        }

        /// <summary>
        /// The 486 + Bochs rombios boots PC-DOS from the IDE hard disk with NO floppy in the
        /// drive. Verified 2026-09-06 after four ATA fixes (soft-reset BSY + signature,
        /// absent-device register reads, IDENTIFY string field lengths, IDENTIFY words 4/5).
        /// </summary>
        [Test]
        public void Boot_486_from_ide_harddisk()
        {
            BootFromIdeHardDisk(PcAtTestBios.New486(PcAtTestBios.Bochs), PcAtTestBios.Bochs, "486", null);
        }

        /// <summary>
        /// The 386 + a real 386 AT BIOS boots PC-DOS from the IDE hard disk with no floppy
        /// mounted. Fails, naming the file and the folder, when the 386 BIOS is not there.
        /// </summary>
        [Test]
        public void Boot_386_from_ide_harddisk()
        {
            BootFromIdeHardDisk(PcAtTestBios.New386(PcAtTestBios.Dtk386), PcAtTestBios.Dtk386, "386", "02-date-prompt-hard-disk");
        }

        /// <summary>
        /// The 286 boots PC-DOS from the IDE hard disk with no floppy in the drive. Measured
        /// 2026-09-06: it reaches the DOS sign-on in 100 M instructions. The 286 was said to
        /// boot from unittest-hd10.img before, but nothing ran that path automatically; this anchor
        /// holds it. (Installing DOS onto a blank disk from inside the machine is a different
        /// path, covered by the Explicit <c>Fdisk_format_and_boot_from_C</c>.)
        /// </summary>
        [Test]
        public void Boot_286_from_ide_harddisk()
        {
            BootFromIdeHardDisk(PcAtTestBios.New286(PcAtTestBios.Award286), PcAtTestBios.Award286, "286", null);
        }

        /// <summary>
        /// Shared body: mount the DOS hard-disk image on IDE unit 0 with NO floppy in A: and
        /// assert the DOS sign-on. Writes the trajectory to the scratchpad.
        /// </summary>
        /// <param name="machine">The AT variant to boot.</param>
        /// <param name="biosFile">The file name of the BIOS the machine was built with, in
        /// <see cref="PcAtTestBios.RomsFolder"/>; named in the failure when it was not taken.</param>
        /// <param name="variant">Short variant name for messages and the report file.</param>
        /// <param name="docsPicture">The documentation picture of the DOS start-up, in
        /// docs/images/pc-dos-3.30 (written only with the docs switch on), or null for none.</param>
        private static void BootFromIdeHardDisk(PcAtMachineBase machine, string biosFile, string variant, string? docsPicture)
        {
            string hardDisks = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "HardDisks");
            string hdd = Path.Combine(hardDisks, "unittest-hd10.img");
            Assert.That(File.Exists(hdd), Is.True, "The PC-DOS hard disk image unittest-hd10.img must be in the folder " + hardDisks);

            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
                if (report[i].Slot == "bios" && (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden))
                    biosResolved = true;
            // A missing BIOS fails the test (house rule: no skipped tests), naming the file and
            // the folder it must be in.
            Assert.That(biosResolved, Is.True, "The " + variant + " BIOS " + biosFile + " must be in the folder " + PcAtTestBios.RomsFolder);

            Assert.That(machine.MountHardDiskFile(0, hdd), Is.True, "failed to mount unittest-hd10.img on IDE unit 0");
            // The disk is ejected in the finally below, pass or fail. A writable mount lets other
            // openers only READ the image (DiskImageFile.Open, FileShare.Read since 2026-12-10), so a
            // machine left holding it makes the NEXT hard disk test fail at its own mount. Measured
            // 2026-12-22: Boot_386_from_ide_harddisk failed in 39 ms on "failed to mount" when it ran
            // straight after Boot_286_from_ide_harddisk, and passed when run alone.
            try
            {
                machine.Reset();

                string screen = string.Empty;
                long total = 0;
                bool dos = false;
                for (int c = 0; c < 100; c++)
                {
                    total += machine.Run(4_000_000);
                    screen = ReadTextPage(machine);
                    if (screen.Contains("Current date") || screen.Contains("Enter new date") ||
                        screen.Contains("COMMAND") || screen.Contains("C>") || screen.Contains("C:\\"))
                    { dos = true; break; }
                    if (machine.RunState == MachineRunState.Halted) break;
                }

                string full = $"=== PC/AT ({variant}) PC-DOS hard-disk boot ===\ninstr={total} dos={dos} state={machine.RunState}\n" +
                              $"BIOS debug log:\n{machine.BiosDebugLog}\n----\nscreen:\n{screen}";
                try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, $"pcat-{variant}-hdd-boot.txt"), full); } catch (IOException) { }
                TestContext.Progress.WriteLine(full);

                Assert.That(dos, Is.True, $"the {variant} did not reach the PC-DOS sign-on from the hard disk. See pcat-{variant}-hdd-boot.txt.");
                if (docsPicture != null)
                {
                    GuestDesktopDriver.DocsPicture(machine, "pc-dos-3.30", docsPicture);
                }
            }
            finally
            {
                machine.UnmountHardDisk(0);
            }
        }

        /// <summary>
        /// Shared body: mount the PC-DOS 3.30 floppy in A:, run the machine and assert the DOS
        /// sign-on appears on the text page. Writes the full trajectory to the scratchpad.
        /// </summary>
        /// <param name="machine">The AT variant to boot.</param>
        /// <param name="variant">Short variant name used in messages and the report file name.</param>
        /// <param name="docsPicture">The documentation picture of the DOS start-up, in
        /// docs/images/pc-dos-3.30 (written only with the docs switch on), or null for none.</param>
        private static void BootFromPcDosFloppy(PcAtMachineBase machine, string variant, string? docsPicture)
        {
            string[] floppyCandidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\Media\Disks\pcdos330.img",
            };
            string? img = null;
            for (int i = 0; i < floppyCandidates.Length; i++)
                if (File.Exists(floppyCandidates[i])) { img = floppyCandidates[i]; break; }
            if (img == null) Assert.Ignore($"pcdos330.img not found — {variant} floppy boot skipped.");

            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
                if (report[i].Slot == "bios" && (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden))
                    biosResolved = true;
            if (!biosResolved) Assert.Ignore($"No {variant} BIOS resolved — {variant} floppy boot skipped.");

            byte[] floppy = File.ReadAllBytes(img!);
            Assert.That(machine.MountFloppy(0, floppy, "pcdos330.img"), Is.True, "failed to mount the DOS floppy in A:");
            machine.Reset();

            StringBuilder traj = new StringBuilder();
            string screen = string.Empty;
            long total = 0;
            bool dos = false;
            for (int c = 0; c < 100; c++)
            {
                total += machine.Run(4_000_000);
                screen = ReadTextPage(machine);
                uint tick = (uint)(machine.Bus.ReadMemory(0x46C) | (machine.Bus.ReadMemory(0x46D) << 8));
                if ((c % 5) == 0)
                    traj.AppendLine($"@{total,10}: CS:EIP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.EIP:X8} tick={tick} log={machine.BiosDebugLog.Length} boot7C00={machine.Bus.ReadMemory(0x7C00):X2}");
                if (screen.Contains("Current date") || screen.Contains("Enter new date") ||
                    screen.Contains("COMMAND") || screen.Contains("A>") || screen.Contains("A:\\"))
                { dos = true; break; }
                if (machine.RunState == MachineRunState.Halted) break;
            }

            string full = $"=== PC/AT ({variant}) PC-DOS floppy boot ===\ninstr={total} dos={dos} state={machine.RunState}\n" +
                          $"BIOS debug log:\n{machine.BiosDebugLog}\n----\n{traj}\nscreen:\n{screen}";
            try { Directory.CreateDirectory(ScratchDir); File.WriteAllText(Path.Combine(ScratchDir, $"pcat-{variant}-floppy-boot.txt"), full); } catch (IOException) { }
            TestContext.Progress.WriteLine(full);

            Assert.That(dos, Is.True, $"the {variant} did not reach the PC-DOS sign-on. See pcat-{variant}-floppy-boot.txt.");
            if (docsPicture != null)
            {
                GuestDesktopDriver.DocsPicture(machine, "pc-dos-3.30", docsPicture);
            }
        }

        /// <summary>Read the 80x25 text page at 0xB8000 as plain text.</summary>
        private static string ReadTextPage(PcAtMachineBase machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Shared body: run the Bochs rombios on an AT variant and assert its banner rendered.</summary>
        private static void RunBochsBiosAndAssertBanner(PcAtMachineBase machine, string variant)
        {

            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                // Only the system-BIOS slot counts: the VGA option-ROM slot resolves on its own
                // (VGABIOS-lgpl-latest.bin is always staged) and must not make a machine with
                // no system BIOS look bootable.
                if (report[i].Slot == "bios" &&
                    (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden))
                    biosResolved = true;
            }
            if (!biosResolved)
                Assert.Ignore("No system BIOS resolved in the PCAT ROMs folder — boot diagnostic skipped.");

            machine.Reset();

            StringBuilder traj = new StringBuilder();
            long total = 0;
            const int chunks = 8;
            const int per = 2_000_000;
            int lastLogLen = 0;
            for (int c = 0; c < chunks; c++)
            {
                long ran = machine.Run(per);
                total += ran;
                int logLen = machine.BiosDebugLog.Length;
                if (c < 6 || logLen != lastLogLen || (c % 20) == 0)
                {
                    traj.AppendLine(
                        $"chunk {c,3}: ran={ran,8} linearPC=0x{machine.Cpu80x86.LinearPC:X6} " +
                        $"CS:IP={machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.IP:X4} " +
                        $"A20={machine.A20Enabled} log={logLen} state={machine.RunState}");
                }
                lastLogLen = logLen;
                if (machine.RunState == MachineRunState.Halted)
                    break;
            }

            // Dump the CGA text page (0xB8000, 80x25) — did anything render?
            StringBuilder scr = new StringBuilder();
            int scrNonBlank = 0;
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    if (ch >= 0x20 && ch < 0x7F) { scr.Append((char)ch); scrNonBlank++; }
                    else scr.Append(ch == 0 ? ' ' : '.');
                }
                scr.Append('\n');
            }

            string log = machine.BiosDebugLog;
            string fullReport =
                $"=== PC/AT ({variant}) BOOT DIAGNOSTIC ===\n" +
                $"CGA text page non-blank chars: {scrNonBlank}\nCGA screen (0xB8000):\n" + scr + "\n" +
                $"BIOS resolved: {biosResolved}\n" +
                $"Total instructions: {total}\n" +
                $"Final state: {machine.RunState}\n" +
                $"BIOS debug log ({log.Length} chars):\n----\n" + log + "\n----\n" +
                "CPU trajectory:\n" + traj;

            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, "pcat-boot-diagnostic.txt"), fullReport);
            }
            catch (IOException) { /* best-effort */ }

            TestContext.Progress.WriteLine(fullReport);

            // Boot anchor: the BIOS completes video init (via the VGA BIOS option ROM
            // at 0xC0000, which hooks INT 10h) and prints its banner to the text page,
            // which the CGA card renders. This is a full visible-POST anchor: it proves
            // the CPU reset, BIOS execution, the 8042/RTC POST gates, the option-ROM
            // scan + VGA BIOS call, INT 10h, and text rendering all work end-to-end.
            string screen = scr.ToString();
            Assert.That(log, Does.Contain("BIOS BUILD DATE"),
                "BIOS wrote no build-date banner to the debug ports — boot regressed.");
            Assert.That(screen, Does.Contain("Bochs").And.Contain("BIOS"),
                "BIOS banner not rendered to the text page — video init / VGA BIOS / INT 10h regressed. See pcat-boot-diagnostic.txt.");
        }
    }
}
