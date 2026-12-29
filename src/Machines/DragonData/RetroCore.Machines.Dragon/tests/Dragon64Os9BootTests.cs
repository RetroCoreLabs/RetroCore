//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// End-to-end NitrOS-9 boot diagnostic for the Dragon 64 + DragonDOS WD2797
    /// floppy controller running with Accurate (datasheet-timed) /INTRQ.
    /// </summary>
    /// <remarks>
    /// This exercises the full interrupt-driven floppy path the user asked for:
    /// <list type="bullet">
    ///   <item>Dragon 64 boots IC17 BASIC to the READY prompt.</item>
    ///   <item>A real NitrOS-9/6809 Level-1 v3.3.0 Dragon 64 disk image is mounted
    ///         into drive 0 (auto-inserting the DragonDOS cartridge).</item>
    ///   <item>"BOOT" + ENTER is typed at the prompt — DragonDOS reads the boot
    ///         track via the WD2797 (seek → INTRQ → NMI, read → DRQ → FIRQ) and
    ///         jumps into the OS-9 kernel.</item>
    /// </list>
    ///
    /// The disk images live OUTSIDE the repo (machine-specific OneDrive path), so
    /// the test self-skips via <see cref="Assert.Ignore(string)"/> when the image
    /// is absent — it must never fail CI on a machine that doesn't have the disk.
    ///
    /// Boot image: nos96809l1v030300d64_40s_1.dsk — the 40-track SINGLE-sided
    /// image (184320 bytes = 40 × 18 × 256). Single-sided was chosen when
    /// FloppyDisk.AutoidentifyConfig took every headerless JVC image as one-sided
    /// and the WD2797 never selected side 1. Both are fixed: a headerless image
    /// with an OS-9 identification sector takes its side count from DD.FMT, and
    /// Dragon64NitrOS9FloppyBootTests boots the double-sided NITR09.DSK.
    /// </remarks>
    [TestFixture]
    [Category("Dragon64")]
    [Category("DragonDOS")]
    [Category("Boot")]
    public class Dragon64Os9BootTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
            DragonTestRoms.DragonDos(typeof(Dragon64Machine));
        }

        // Machine-specific media location (the user's NitrOS-9 download target).
        private static string DiskDir => Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineHome(typeof(Dragon64Machine)), "Media", "Disks", "Drives");
        private const string BootDisk = "nos96809l1v030300d64_40s_1.dsk";

        // One emulated "frame" of MC6809 instructions, matching the runner cadence
        // used by the other Dragon boot tests (~17 K instructions ≈ one 50 Hz frame).
        private const int FrameInstructions = 17_000;

        [Test]
        public void Boot_NitrOS9_FromDrive0_ReachesOs9()
        {
            string diskPath = Path.Combine(DiskDir, BootDisk);
            if (!File.Exists(diskPath))
                Assert.Ignore($"Disk not installed. Wanted: {diskPath}. Put the NitrOS-9 boot disk there to run this test.");

            Dragon64Machine machine = new Dragon64Machine();

            // 1) Insert the DragonDOS cart + NitrOS-9 disk BEFORE first boot, the
            //    way a real user powers on with the cartridge already plugged in.
            //    MountDisk auto-installs the DragonDOS cartridge (the WD2797 lives
            //    on it), maps its ROM at $C000, and registers the controller with
            //    the device scheduler for Accurate /INTRQ timing.
            bool mounted = machine.MountDisk(0, diskPath);
            Assert.That(mounted, Is.True,
                $"Failed to mount NitrOS-9 boot disk {diskPath} into drive 0.");
            TestContext.Out.WriteLine($"Mounted {BootDisk} into drive 0.");

            // Re-run reset so cold-start sees the cart from the very first
            // instruction (the ctor already reset once, before the cart existed).
            // The WD2797 stays in its DragonDOS default (Accurate /INTRQ timing).
            machine.Reset();

            // Diagnostic: the Dragon BASIC cold-start detects a DOS cartridge by the
            // 'DK' ($44 $4B) autostart signature at $C000. Confirm the DragonDOS ROM
            // is actually visible there (not shadowed by the IC18 overlay).
            byte c000 = machine.Bus.ReadMemory(0xC000);
            byte c001 = machine.Bus.ReadMemory(0xC001);
            TestContext.Out.WriteLine($"$C000/$C001 after mount+reset: ${c000:X2} ${c001:X2} " +
                $"(expect $44 $4B = 'DK' DOS-cart signature)");

            // 2) Boot BASIC to the READY prompt. If the 'DK' signature is seen, the
            //    cold-start hooks the DragonDOS command table (BOOT/DIR/…) in.
            machine.Run(FrameInstructions * 60); // ~1.2 s of emulated time

            TestContext.Out.WriteLine("── Screen after DragonDOS boot ──");
            DumpScreen(machine.Bus);

            // 3) Type "BOOT" + ENTER. DragonDOS's BOOT command reads the OS-9
            //    bootstrap from the disk and transfers control to the kernel.
            QueueText(machine, "BOOT\r");

            // 4) Run until OS-9 boots (or a generous ceiling). The Accurate WD2797
            //    timing means every seek/sector read costs real emulated time, and
            //    OS-9 must read the boot track (sectors 3-18 of track 0 → $2600) and
            //    then load the whole OS9Boot kernel (many more sectors) before the
            //    shell banner appears — so poll for the boot landmarks and stop as
            //    soon as they're hit (keeps the success path fast).
            int modules = 0;
            bool bootCodeLoaded = false;
            int framesRun = 0;
            for (int frame = 0; frame < 3000; frame++)
            {
                machine.Run(FrameInstructions);
                framesRun++;

                // Landmark 1: DragonDOS loaded the boot track to $2600 ('OS' + code).
                bootCodeLoaded = machine.Bus.ReadMemory(0x2600) == 0x4F   // 'O'
                              && machine.Bus.ReadMemory(0x2601) == 0x53;  // 'S'

                // Landmark 2: OS-9 kernel modules ($87 $CD sync word) linked into RAM.
                if (frame % 50 == 0 || bootCodeLoaded)
                {
                    modules = CountOs9Modules(machine.Bus);
                    // Boot confirmed once the kernel has relocated a healthy module
                    // set into RAM AND the bootstrap is present at $2600.
                    if (bootCodeLoaded && modules >= 10) break;
                }
            }

            string screen = DumpScreen(machine.Bus);
            modules = CountOs9Modules(machine.Bus);

            // Report state for the diagnostic record.
            TestContext.Out.WriteLine($"── after BOOT + {framesRun} frames ──");
            TestContext.Out.WriteLine($"VDG frames: {machine.Vdg.GetDisplayStatistics().FrameCount}");
            TestContext.Out.WriteLine($"PC: ${machine.Cpu6809.Registers.PC:X4}");
            System.Text.StringBuilder boot = new System.Text.StringBuilder("$2600: ");
            for (uint a = 0x2600; a < 0x2610; a++) boot.Append(machine.Bus.ReadMemory(a).ToString("X2")).Append(' ');
            TestContext.Out.WriteLine(boot.ToString());
            TestContext.Out.WriteLine($"OS-9 module sync words ($87CD) in RAM: {modules}");

            // Hard boot proof — robust, non-flaky landmarks (the on-screen banner
            // is rendered through OS-9's own console driver and decodes messily, so
            // we anchor on memory state, not a screen scrape):
            //   • The DragonDOS BOOT command read track-0 sectors 3-18 into $2600
            //     via the interrupt-driven WD2797 — the bytes there must be the
            //     NitrOS-9 bootstrap ('OS' + boot code).
            //   • The OS-9 kernel linked its module set into RAM ($87CD sync words).
            Assert.That(bootCodeLoaded, Is.True,
                "DragonDOS BOOT must read the NitrOS-9 bootstrap ('OS') into $2600 over the WD2797.");
            Assert.That(modules, Is.GreaterThanOrEqualTo(10),
                $"NitrOS-9 kernel must link its modules into RAM (found {modules} $87CD sync words; expected >= 10).");
        }

        /// <summary>Count OS-9 ROM/RAM module headers (sync word $87 $CD) across the 64 KB address space.</summary>
        private static int CountOs9Modules(ISystemBus bus)
        {
            int modules = 0;
            for (uint a = 0x0100; a < 0xFE00; a++)
                if (bus.ReadMemory(a) == 0x87 && bus.ReadMemory(a + 1) == 0xCD) modules++;
            return modules;
        }

        /// <summary>
        /// Push a string into the Dragon keyboard matrix one char at a time,
        /// running a few frames between chars so BASIC's scan loop actually
        /// observes each key press/release (the matrix debounces over multiple
        /// column scans).
        /// </summary>
        private static void QueueText(Dragon64Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                machine.Keyboard.QueueChar(text[i]);
                // ~3 frames per char gives the matrix its required column
                // observations + idle gap between presses.
                for (int f = 0; f < 3; f++)
                    machine.Run(FrameInstructions);
            }
        }

        /// <summary>
        /// Decode the 32×16 MC6847 alphanumeric screen buffer at $0400-$05FF to
        /// text, print it, and return it as a single newline-joined string for
        /// banner matching. (Same glyph decode as Dragon64ExtendedBootTests.)
        /// </summary>
        private static string DumpScreen(ISystemBus bus)
        {
            StringBuilder all = new StringBuilder();
            for (int row = 0; row < 16; row++)
            {
                StringBuilder line = new StringBuilder();
                line.Append("  | ");
                for (int col = 0; col < 32; col++)
                {
                    byte b = bus.ReadMemory((uint)(0x0400 + row * 32 + col));
                    // Bits 0-5 hold the character code; top bits select the
                    // inverse/normal glyph half on the MC6847.
                    int code = b & 0x3F;
                    char ch = code < 0x20
                        ? (char)('@' + code)             // 0x00-0x1F → @ABC…_
                        : (char)(' ' + (code - 0x20));   // 0x20-0x3F → space..?
                    if (ch < 0x20 || ch > 0x7E) ch = '.';
                    line.Append(ch);
                    all.Append(ch);
                }
                line.Append(" |");
                TestContext.Out.WriteLine(line.ToString());
                all.Append('\n');
            }
            return all.ToString();
        }
    }
}
