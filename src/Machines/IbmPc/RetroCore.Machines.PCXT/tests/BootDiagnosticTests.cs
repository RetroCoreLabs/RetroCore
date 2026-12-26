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
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Ibm.Diagnostics;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Boot bring-up diagnostic — runs the machine against a real BIOS ROM (when one
    /// is present in the machine ROMs folder) and records how far POST gets. Skips
    /// gracefully when no ROM is installed so CI without ROMs stays green.
    /// </summary>
    [TestFixture]
    public class BootDiagnosticTests
    {
        [Test]
        public void Boot_runs_bios_and_records_post_progress()
        {
            PcXtMachine machine = new PcXtMachine();
            // GLaBIOS (its banner is what this test looks for) on the MDA card, the screen this
            // test was written for; the defaults are IBM 05/09/86 and CGA since 2026-11-20.
            machine.ConfigureFromArgs(new[] { "--bios=glabios", "--video=mda" });

            // Is a real BIOS resolved?
            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden)
                    biosResolved = true;
            }
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved in the PCXT ROMs folder — boot diagnostic skipped.");

            // Collect the POST code sequence.
            List<string> postCodes = new List<string>();
            machine.PostPort.OnPostCode += (code, seq) =>
                postCodes.Add($"#{seq} 0x{code:X2} {PostCodePort.DecodePostCode(code)}".TrimEnd());

            machine.Reset();

            // Run in chunks, sampling the CPU trajectory.
            StringBuilder traj = new StringBuilder();
            long total = 0;
            const int chunks = 40;
            const int per = 250_000;
            for (int c = 0; c < chunks; c++)
            {
                long ran = machine.Run(per);
                total += ran;
                uint linear = machine.Intel8086.LinearPC;
                traj.AppendLine($"chunk {c,2}: ran={ran,8} linearPC=0x{linear:X5} CS:IP={machine.Intel8086.Registers.State.CS:X4}:{machine.Intel8086.Registers.State.IP:X4} state={machine.RunState}");
                if (machine.RunState == MachineRunState.Halted)
                    break;
            }

            bool framebufferNonBlank = FramebufferHasForeground(machine);
            string screen = ReadMdaText(machine);

            // Write a full report to the scratchpad for inspection.
            string report1 =
                "=== PC/XT BOOT DIAGNOSTIC ===\n" +
                $"BIOS resolved: {biosResolved}\n" +
                $"Total instructions: {total}\n" +
                $"Final state: {machine.RunState}\n" +
                $"Framebuffer has foreground pixels: {framebufferNonBlank}\n" +
                $"POST codes ({postCodes.Count}):\n  " + string.Join("\n  ", postCodes) + "\n" +
                "MDA text screen (80x25 from 0xB0000):\n" + screen + "\n" +
                "CPU trajectory:\n" + traj;

            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try
            {
                Directory.CreateDirectory(outDir);
                File.WriteAllText(Path.Combine(outDir, "boot-diagnostic.txt"), report1);
            }
            catch (IOException) { /* report file is best-effort */ }

            TestContext.Progress.WriteLine(report1);

            // Boot anchor: GLaBIOS completes POST and renders its banner + the RAM /
            // video / FDD detection block to the MDA text page, then idles at the
            // keyboard-wait loop. Asserting the late-POST banner + the "640 KB OK"
            // memory-test result locks in a full, verified boot (RAM sizing, MDA
            // video, CPU/FDD detection, PIT timer wake, and the keyboard wait).
            Assert.That(screen, Does.Contain("GLaBIOS"), "BIOS banner not rendered to video RAM — boot regressed. See boot-diagnostic.txt.");
            Assert.That(screen, Does.Contain("640 KB OK"), "RAM sizing did not complete — boot regressed.");
            Assert.That(postCodes.Count, Is.GreaterThan(0), "BIOS wrote no POST codes — POST did not start.");
        }

        [Test]
        public void Boot_from_pcdos_floppy_loads_dos()
        {
            // PC-DOS 3.30 boot floppy (360 KB) from the legacy FDC test data.
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"),
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            }
            if (img == null)
                Assert.Ignore("pcdos330.img not found — floppy boot diagnostic skipped.");

            PcXtMachine machine = new PcXtMachine();
            bool biosResolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved) biosResolved = true;
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved — floppy boot diagnostic skipped.");

            Assert.That(machine.LoadFloppyDisk(0, img!), Is.True, "failed to mount the DOS floppy in drive A:");

            machine.Reset();
            // Up to 80M instructions (about 17 s at 4.77 MHz). Since 2026-11-08 the floppy
            // controller runs at real speed (head load, rotation, step times), and DOS reaches its
            // date prompt after about 42.5M instructions (8.9 s), measured; before, with every
            // floppy command done at once, 40M was enough.
            for (int c = 0; c < 160; c++)
            {
                machine.Run(500_000);
                if (machine.RunState == MachineRunState.Halted) break;
                if (ReadMdaText(machine).Contains("Current date")) break;
            }

            string screen = ReadMdaText(machine);
            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "floppy-boot.txt"), screen); } catch (IOException) { }
            TestContext.Progress.WriteLine(screen);

            // Past "Disk Boot Fail" means the boot sector loaded; the DOS date prompt
            // means IO.SYS / MSDOS.SYS loaded and ran — the whole BIOS INT 13h → uPD765
            // FDC → DMA channel 2 → memory (page-latched) chain delivered the OS.
            Assert.That(screen, Does.Not.Contain("Disk Boot Fail"), "BIOS still reports no boot disk — the FDC/DMA read chain did not deliver the boot sector. See floppy-boot.txt.");
            Assert.That(screen, Does.Contain("Current date"), "DOS did not reach its startup prompt — the floppy boot regressed. See floppy-boot.txt.");
        }

        [Test]
        public void Keyboard_input_drives_dos_to_command_prompt()
        {
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"),
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            if (img == null)
                Assert.Ignore("pcdos330.img not found — keyboard diagnostic skipped.");

            PcXtMachine machine = new PcXtMachine();
            bool biosResolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved) biosResolved = true;
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved — keyboard diagnostic skipped.");

            machine.LoadFloppyDisk(0, img!);
            machine.Reset();

            // Boot to the DOS "Enter new date" prompt.
            // Up to 80M instructions (about 17 s at 4.77 MHz). Since 2026-11-08 the floppy
            // controller runs at real speed (head load, rotation, step times), and DOS reaches its
            // date prompt after about 42.5M instructions (8.9 s), measured; before, with every
            // floppy command done at once, 40M was enough.
            for (int c = 0; c < 160 && !ReadMdaText(machine).Contains("Current date"); c++)
                RunFor(machine, 500_000);
            Assert.That(ReadMdaText(machine), Does.Contain("Current date"), "DOS did not reach the date prompt.");

            // Type ENTER to accept the default date — exercises the keyboard chain:
            // IInputMachine → XT scan code → 8255 Port A → IRQ1 → BIOS INT 09h →
            // keyboard buffer → DOS INT 16h. Then ENTER again to accept the time.
            IInputMachine input = machine;
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);

            string screen = ReadMdaText(machine);
            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "keyboard-boot.txt"), screen); } catch (IOException) { }
            TestContext.Progress.WriteLine(screen);

            // Reaching the "A>" command prompt proves keystrokes were delivered, the
            // BIOS serviced IRQ1, and DOS consumed them through INT 16h.
            Assert.That(screen, Does.Contain("A>"), "DOS did not reach the A> command prompt after ENTER keystrokes. See keyboard-boot.txt.");
        }

        [Test]
        public void Dos_dir_command_lists_disk_contents()
        {
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"),
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            if (img == null)
                Assert.Ignore("pcdos330.img not found — DIR diagnostic skipped.");

            PcXtMachine machine = new PcXtMachine();
            bool biosResolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved) biosResolved = true;
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved — DIR diagnostic skipped.");

            machine.LoadFloppyDisk(0, img!);
            machine.Reset();

            // Boot DOS and accept the date/time defaults to reach A>.
            RunFor(machine, 40_000_000);
            IInputMachine input = machine;
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            Assert.That(ReadMdaText(machine), Does.Contain("A>"), "did not reach the A> prompt.");

            // Type "DIR" + ENTER — multi-key typing through the ring buffer, then DOS
            // runs the internal DIR command, which reads the floppy directory (FDC) and
            // prints the listing.
            TypeKey(machine, input, HostKey.D);
            TypeKey(machine, input, HostKey.I);
            TypeKey(machine, input, HostKey.R);
            PressEnter(machine, input);
            RunFor(machine, 12_000_000);

            string screen = ReadMdaText(machine);
            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "dir-command.txt"), screen); } catch (IOException) { }
            TestContext.Progress.WriteLine(screen);

            // DOS DIR always prints a "Directory of" header and a "File(s)" trailer.
            Assert.That(screen, Does.Contain("Directory of").Or.Contain("File(s)"),
                "DIR produced no directory listing — typing a command + reading the directory regressed. See dir-command.txt.");
        }

        [Test]
        public void TextInput_echoes_symbols_and_case_correctly_at_dos_prompt()
        {
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"),
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            if (img == null)
                Assert.Ignore("pcdos330.img not found — TextInput echo diagnostic skipped.");

            PcXtMachine machine = new PcXtMachine();
            bool biosResolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved) biosResolved = true;
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved — TextInput echo diagnostic skipped.");

            machine.LoadFloppyDisk(0, img!);
            machine.Reset();

            // Boot to A> (accept date + time defaults).
            RunFor(machine, 40_000_000);
            IInputMachine input = machine;
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            Assert.That(ReadMdaText(machine), Does.Contain("A>"), "did not reach the A> prompt.");

            // Type a probe mixing case + the symbols the user reported broken, through
            // the SAME path kb.queue uses (text-input mode → IInputMachine.TextInput).
            // DOS echoes each typed character verbatim on the command line, so the
            // screen tells us exactly what the guest received:
            //   'A' upper (needs Shift), 'z' lower, then ':' '/' ';' '.' '7'.
            // If Shift sticks (the 0xAA/BAT collision) we would instead see e.g.
            // "AZ:/?:>&" — uppercase 'z', '/'→'?', ';'→':', '.'→'>', '7'→'&'.
            input.SetTextInputMode(true);

            // Capture the EXACT scan-code byte stream GLaBIOS receives.
            StringBuilder stream = new StringBuilder();
            machine.OnScanCodeDelivered += sc => stream.Append(sc.ToString("X2")).Append(' ');

            const string probe = "Az:/;.7";
            TypeText(machine, input, probe);
            RunFor(machine, 4_000_000);

            // BDA 40:17h = keyboard shift-state flag (bit0 R-shift, bit1 L-shift).
            byte shiftFlag = machine.Bus.ReadMemory(0x00417u);

            string screen = ReadMdaText(machine);
            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "textinput-echo.txt"), "scancodes: " + stream + "\nBDA 40:17h=" + shiftFlag.ToString("X2") + "\n\n" + screen); } catch (IOException) { }
            TestContext.Progress.WriteLine("scancodes delivered: " + stream);
            TestContext.Progress.WriteLine("BDA 40:17h shift flag = 0x" + shiftFlag.ToString("X2"));
            TestContext.Progress.WriteLine(screen);

            Assert.That(screen, Does.Contain(probe),
                "DOS did not echo the typed characters verbatim — Shift handling / symbol mapping is wrong. See textinput-echo.txt.");
        }

        [Test]
        public void TextInput_nordic_letters_enter_via_alt_numpad()
        {
            string[] candidates =
            {
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\Intel\FDC\TestData\pcdos330.img",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"RetroCore\Machines\PCXT\Media\Disks\pcdos330.img"),
            };
            string? img = null;
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i])) { img = candidates[i]; break; }
            if (img == null)
                Assert.Ignore("pcdos330.img not found — Nordic-key diagnostic skipped.");

            PcXtMachine machine = new PcXtMachine();
            bool biosResolved = false;
            for (int i = 0; i < machine.RomReport.Count; i++)
                if (machine.RomReport[i].State == RomSlotState.Resolved) biosResolved = true;
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved — Nordic-key diagnostic skipped.");

            machine.LoadFloppyDisk(0, img!);
            machine.Reset();

            RunFor(machine, 40_000_000);
            IInputMachine input = machine;
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            PressEnter(machine, input);
            RunFor(machine, 8_000_000);
            Assert.That(ReadMdaText(machine), Does.Contain("A>"), "did not reach the A> prompt.");

            // Type the Nordic lower-case trio. With no US scan code, TextInput enters
            // each via the BIOS ALT+numpad method (æ=145, ø=155, å=134) → the guest
            // receives the CP437 bytes 0x91, 0x9B, 0x86 and echoes them on the line.
            input.SetTextInputMode(true);
            TypeText(machine, input, "æøå");
            RunFor(machine, 6_000_000);

            byte[] raw = ReadMdaRawChars(machine);
            byte[] expected = { 0x91, 0x9B, 0x86 };

            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "nordic-keys.txt"), ReadMdaText(machine)); } catch (IOException) { }

            Assert.That(ContainsSequence(raw, expected), Is.True,
                "DOS did not echo æ ø å as CP437 0x91 0x9B 0x86 — ALT+numpad entry failed. See nordic-keys.txt.");
        }

        // Type a string through the layout-correct TextInput path, one char at a time,
        // letting the BIOS service each character's scan codes (incl. synthetic Shift).
        private static void TypeText(PcXtMachine machine, IInputMachine input, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                input.TextInput(text[i]);
                RunFor(machine, 1_500_000);
            }
        }

        // Read the raw character bytes (even addresses) of the text page of the screen (the display card fitted: CGA by default, B8000h; MDA, B0000h).
        private static byte[] ReadMdaRawChars(PcXtMachine machine)
        {
            byte[] chars = new byte[25 * 80];
            int n = 0;
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    uint addr = machine.Video.VideoRamBase + (uint)((row * 80 + col) * 2);
                    chars[n++] = machine.Bus.ReadMemory(addr);
                }
            }
            return chars;
        }

        // True when 'needle' appears as a contiguous subsequence of 'haystack'.
        private static bool ContainsSequence(byte[] haystack, byte[] needle)
        {
            if (needle.Length == 0 || haystack.Length < needle.Length) return false;
            for (int i = 0; i <= haystack.Length - needle.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j]) { match = false; break; }
                }
                if (match) return true;
            }
            return false;
        }

        private static void TypeKey(PcXtMachine machine, IInputMachine input, HostKey key)
        {
            input.KeyDown(key);
            RunFor(machine, 400_000);
            input.KeyUp(key);
            RunFor(machine, 400_000);
        }

        private static void PressEnter(PcXtMachine machine, IInputMachine input)
        {
            input.KeyDown(HostKey.Return);
            RunFor(machine, 500_000); // let the BIOS service the make-code IRQ1
            input.KeyUp(HostKey.Return);
            RunFor(machine, 500_000);
        }

        private static void RunFor(PcXtMachine machine, long instructions)
        {
            long done = 0;
            while (done < instructions)
            {
                long ran = machine.Run(500_000);
                done += ran;
                if (machine.RunState == MachineRunState.Halted) break;
            }
        }

        [Test]
        public void Boot_in_cga_mode_renders_color_banner()
        {
            PcXtMachine machine = new PcXtMachine();

            // Is a real BIOS resolved?
            bool biosResolved = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].State == RomSlotState.Resolved || report[i].State == RomSlotState.Overridden)
                    biosResolved = true;
            }
            if (!biosResolved)
                Assert.Ignore("No BIOS ROM resolved in the PCXT ROMs folder — CGA boot diagnostic skipped.");

            // GLaBIOS (its banner is what this test looks for) with the CGA card; this resets the machine.
            ((IConfigurableMachine)machine).ConfigureFromArgs(new[] { "--bios=glabios", "--video=cga" });

            // Run ~10M instructions to get past POST and into the keyboard-wait loop.
            long total = 0;
            const int chunks = 40;
            const int per = 250_000;
            for (int c = 0; c < chunks; c++)
            {
                total += machine.Run(per);
                if (machine.RunState == MachineRunState.Halted)
                    break;
            }

            // GLaBIOS renders its banner + detection block to the CGA text page at 0xB8000.
            string screen = ReadCgaText(machine);

            string outDir = @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\09d3d533-e80e-4809-a1e3-e6387ea7bce6\scratchpad";
            try { Directory.CreateDirectory(outDir); File.WriteAllText(Path.Combine(outDir, "cga-boot.txt"), screen); } catch (IOException) { }
            TestContext.Progress.WriteLine(screen);

            // The DIP-switch CGA selection makes GLaBIOS report "Video [ CGA ]" (vs
            // "Video [ MDA ]" for monochrome) and render to the CGA page — proves CGA
            // boots from the colour adapter, not the mono one.
            Assert.That(screen, Does.Contain("GLaBIOS"), "BIOS banner not rendered to CGA video RAM — CGA boot regressed. See cga-boot.txt.");
            Assert.That(screen, Does.Contain("CGA"), "GLaBIOS did not report the CGA (colour) video adapter — CGA DIP-switch selection regressed. See cga-boot.txt.");
        }

        /// <summary>Read the 80x25 MDA text page from video RAM (0xB0000) as printable text.</summary>
        /// <summary>
        /// Diagnostic (Explicit): can the XT reach DOS from the hard disk with the DEFAULT
        /// fixed-disk path, host high-level emulation of INT 13h?
        /// </summary>
        [Test, Explicit]
        public void Diag_boot_from_xtide_harddisk()
        {
            BootFromHardDisk(useOptionRom: false);
        }

        /// <summary>
        /// Diagnostic (Explicit): the same boot with the REAL XT-IDE option ROM providing
        /// INT 13h in guest code (<c>--hdd-bios=rom</c>).
        /// </summary>
        /// <remarks>
        /// A stock IBM PC/XT could not boot from a hard disk at all: the system BIOS had no
        /// fixed-disk support, and the Fixed Disk Adapter carried its own option ROM that
        /// hooked INT 13h and supplied the boot path. This is the modern equivalent of that
        /// card. Needs an XT-IDE option ROM built for port 0x300 staged in the machine's
        /// ROMs folder (the 86Box library ships one as <c>ide_xt.bin</c>).
        /// </remarks>
        [Test, Explicit]
        public void Diag_boot_from_xtide_harddisk_with_option_rom()
        {
            BootFromHardDisk(useOptionRom: true);
        }

        /// <summary>Shared body for the two XT hard-disk boot diagnostics.</summary>
        /// <param name="useOptionRom">True to run the real XT-IDE option ROM instead of host INT 13h emulation.</param>
        private static void BootFromHardDisk(bool useOptionRom)
        {
            // The PC-DOS 3.30 hard disk the PC/AT tests use ("unittest-" names the image the tests
            // own; the plain name in the same folder is the user's copy for the setups). It is read
            // into memory and mounted from there, so the kept image is never written.
            string kept = Path.Combine(RetroCorePaths.GetMachineMediaRoot("PCAT"), "HardDisks", "unittest-hd10.img");
            Assert.That(File.Exists(kept), Is.True, "The PC-DOS hard disk image unittest-hd10.img must be in the folder " + Path.GetDirectoryName(kept));

            PcXtMachine machine = new PcXtMachine();
            try
            {
                BootFromHardDiskImage(machine, File.ReadAllBytes(kept), useOptionRom);
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>The run of <see cref="BootFromHardDisk"/> on the disk image read into memory.</summary>
        /// <param name="machine">The new machine.</param>
        /// <param name="image">The hard disk image.</param>
        /// <param name="useOptionRom">True to run the real XT-IDE option ROM instead of host INT 13h emulation.</param>
        private static void BootFromHardDiskImage(PcXtMachine machine, byte[] image, bool useOptionRom)
        {
            if (useOptionRom)
            {
                string rom = Path.Combine(RetroCorePaths.GetMachineRomsRoot(typeof(PcXtMachine)), "ide_xt.bin");
                if (!File.Exists(rom)) Assert.Ignore("no XT-IDE option ROM staged (ide_xt.bin) — ROM-path diagnostic skipped.");
                machine.ConfigureFromArgs(new[] { "--hdd-bios=rom", "--rom:xtide=" + rom });
                Assert.That(machine.HardDiskBiosMode, Is.EqualTo(HddBiosMode.Rom), "the machine did not switch to the option-ROM path");
            }
            if (!machine.MountHardDisk(0, image, "unittest-hd10.img"))
                Assert.Ignore("the XT refused to mount hd10.img — nothing to measure.");
            machine.Reset();

            string screen = string.Empty;
            long total = 0;
            bool dos = false;
            bool pressedC = false;
            IInputMachine input = machine;
            for (int c = 0; c < 100; c++)
            {
                total += machine.Run(4_000_000);
                screen = ReadMdaText(machine) + ReadCgaText(machine);
                if (screen.Contains("Current date") || screen.Contains("Enter new date") ||
                    screen.Contains("COMMAND") || screen.Contains("C>") || screen.Contains("C:\\"))
                { dos = true; break; }

                // GLaBIOS ends POST on a boot-device menu ("A.FDD [A]  C.HDD [C]") and waits
                // for a key. With the XT-IDE option ROM loaded the hard disk IS offered as C,
                // which is the proof that the option ROM installed and registered a fixed
                // disk. Answering it does not start the boot, though: measured 2026-09-06,
                // neither a C keystroke nor the text-input path changes the screen, so the
                // stall is after the menu, not a missing keypress. Kept here so the next
                // person does not have to rediscover that the key is not the problem.
                if (!pressedC && screen.Contains("C.HDD"))
                {
                    input.TextInput('C');
                    machine.Run(400_000);
                    input.TextInput('c');
                    machine.Run(400_000);
                    pressedC = true;
                }
                if (machine.RunState == MachineRunState.Halted) break;
            }

            TestContext.Progress.WriteLine($"=== XT hard-disk boot (optionRom={useOptionRom}) ===\ninstr={total} dos={dos} state={machine.RunState}\nscreen:\n{screen}");
            Assert.That(dos, Is.True, $"the XT did not reach the DOS sign-on from the hard disk (optionRom={useOptionRom}).");
        }

        // The text page of the screen: the display card fitted (CGA by default since 2026-11-20).
        private static string ReadMdaText(PcXtMachine machine) => ReadTextPage(machine, machine.Video.VideoRamBase);

        /// <summary>Read the 80x25 CGA text page from video RAM (0xB8000) as printable text.</summary>
        private static string ReadCgaText(PcXtMachine machine) => ReadTextPage(machine, 0xB8000u);

        // Read an 80x25 text page (char at even bytes, attribute at odd bytes) from the
        // given video-RAM base and turn it into printable text.
        private static string ReadTextPage(PcXtMachine machine, uint baseAddr)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    uint addr = baseAddr + (uint)((row * 80 + col) * 2);
                    byte ch = machine.Bus.ReadMemory(addr);
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : (ch == 0 ? ' ' : '.'));
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static bool FramebufferHasForeground(PcXtMachine machine)
        {
            uint[]? fb = machine.Video.GetDisplayBuffer();
            if (fb == null) return false;
            for (int i = 0; i < fb.Length; i++)
            {
                // Any pixel that isn't opaque black is foreground text/graphics.
                if (fb[i] != 0xFF000000u && fb[i] != 0x00000000u)
                    return true;
            }
            return false;
        }
    }
}
