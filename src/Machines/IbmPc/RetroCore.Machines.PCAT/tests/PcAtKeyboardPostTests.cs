//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The DTK 386 BIOS keyboard test at power-on, and the "KEYBOARD error user check !" it can print.
    /// </summary>
    /// <remarks>
    /// Reported 2026-11-02 from the desktop app: the message shows early in the boot. The BIOS code
    /// at F000:8A50-8B0B resets the keyboard and reads up to 8 bytes from port 0x60 looking for the
    /// self-test byte 0xAA; when it does not come it writes 0xAA to port 0x84 and later prints the
    /// message (F000:97B4). The Explicit tests are diagnostics that write a log to %TEMP%;
    /// <c>Post_prints_no_keyboard_error</c> is the regression test for the fix.
    /// </remarks>
    [TestFixture]
    public class PcAtKeyboardPostTests
    {
        /// <summary>
        /// Logs the keyboard port traffic of the power-on test with no keys, with keys pressed
        /// after the first keyboard command, and with keys pressed right after the reset.
        /// </summary>
        [Test]
        [Explicit("diagnostic: writes %TEMP%/retrocore-kbd-post.txt")]
        public void Diagnose_KeyboardCommandsDuringPost()
        {
            StringBuilder log = new StringBuilder();
            log.Append("=== quiet POST ===\n");
            RunPost(log, pressKeysAt: -1, presses: 0);
            log.Append("\n=== POST with 10 key presses right after the first keyboard command ===\n");
            RunPost(log, pressKeysAt: 0, presses: 10);
            log.Append("\n=== POST with 200 key presses (a held key repeating) ===\n");
            RunPost(log, pressKeysAt: 0, presses: 200);
            log.Append("\n=== POST with 12 key presses made right after the reset, before the BIOS runs ===\n");
            RunPost(log, pressKeysAt: -2, presses: 12);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-kbd-post.txt"), log.ToString());
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// Boots MINIX to the login prompt, resets the machine as the desktop app does, and
        /// logs the keyboard port traffic of the second power-on test.
        /// </summary>
        [Test]
        [Explicit("diagnostic: boots MINIX, resets, writes %TEMP%/retrocore-kbd-post-after-minix.txt")]
        public void Diagnose_KeyboardTestAfterResetFromMinix()
        {
            // Boot MINIX from the floppy to login:, then reset the machine the way the desktop
            // app's Reset does, and log the second POST's keyboard traffic and screen.
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            string image = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)),
                "Disks", "minix-2.0.4-1440kB.img");
            Assert.That(File.Exists(image), Is.True, "the MINIX floppy must be at " + image);
            machine.MountFloppy(0, File.ReadAllBytes(image), "minix-2.0.4-1440kB.img");
            machine.Reset();

            bool started = false;
            bool login = false;
            for (int c = 0; c < 100 && !login; c++)
            {
                machine.Run(4_000_000);
                string screen = ReadScreen(machine);
                if (!started && screen.Contains("Start Minix"))
                {
                    ((IInputMachine)machine).TextInput('=');
                    started = true;
                }
                login = screen.Contains("login:");
            }
            Assert.That(login, Is.True, "MINIX must reach login: first");

            StringBuilder log = new StringBuilder();
            long total = 0;
            List<string> events = new List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if ((port == 0x60 || port == 0x64 || (port == 0x84 && isWrite)) && events.Count < 200)
                    events.Add($"@{total,10} {(isWrite ? "OUT" : "IN ")} {port:X2} = {value:X2}");
            };
            machine.Reset();
            for (int step = 0; step < 2000; step++) total += machine.Run(20_000);

            for (int i = 0; i < events.Count; i++) log.Append(events[i]).Append('\n');
            string after = ReadScreen(machine);
            log.Append("KEYBOARD error on screen: ").Append(after.Contains("KEYBOARD error")).Append('\n');
            log.Append(after);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-kbd-post-after-minix.txt"), log.ToString());
            TestContext.Out.WriteLine(log.ToString());
        }

        /// <summary>
        /// The DTK 386sx BIOS power-on test must not print "KEYBOARD error user check !",
        /// with no keys pressed and with keys typed right after the reset.
        /// </summary>
        /// <remarks>
        /// Reported 2026-11-02. The message showed on every boot, for a moment, and the BIOS
        /// later cleared the screen. Cause, read from the port traffic in order: after its own
        /// CPU reset the BIOS keyboard test (F000:8A2C-8B0B) writes command byte 0x54
        /// (keyboard disabled) and sends 8042 command E0, Read Test Inputs; the 8042 model
        /// did not know E0 and gave no answer, the BIOS waited 196,608 status polls, took its
        /// failure exit F000:8B08 (port 0x84 = AA) and printed the message. The case with 12
        /// key presses also checks that keys waiting at the reset do not hide the keyboard's
        /// AA self-test answer.
        /// </remarks>
        /// <param name="presses">
        /// How many A key presses (make and break) to inject right after the reset.
        /// </param>
        [TestCase(0)]
        [TestCase(12)]
        public void Post_prints_no_keyboard_error(int presses)
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            bool bios = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "bios" && report[i].IsSatisfied) bios = true;
            }
            Assert.That(bios, Is.True, "the 386 BIOS must be in the PC/AT ROMs folder");

            machine.Reset();
            for (int k = 0; k < presses; k++)
            {
                ((IInputMachine)machine).KeyDown(HostKey.A);
                ((IInputMachine)machine).KeyUp(HostKey.A);
            }
            bool error = false;
            for (int step = 0; step < 2000 && !error; step++)
            {
                machine.Run(20_000);
                if ((step & 63) == 0 && ReadScreen(machine).Contains("KEYBOARD error")) { error = true; TestContext.Out.WriteLine("KEYBOARD error first seen after step " + step + " (" + ((step + 1) * 20_000) + " instructions)"); }
            }
            string screen = ReadScreen(machine);
            Assert.That(error || screen.Contains("KEYBOARD error"), Is.False, "the BIOS printed a keyboard error:\n" + screen);
        }

        /// <summary>
        /// Logs every keyboard port access with the CPU address, from the reset until the
        /// keyboard error message is on the screen.
        /// </summary>
        [Test]
        [Explicit("diagnostic: writes %TEMP%/retrocore-kbd-post-full.txt")]
        public void Diagnose_EveryKeyboardPortAccessUntilTheError()
        {
            // Every access to ports 0x60 / 0x64 / 0x84 (write) with the CPU's CS:IP, from the
            // reset until "KEYBOARD error" is on the screen. Identical consecutive lines are
            // folded into one with a repeat count.
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            long total = 0;
            List<string> events = new List<string>();
            string last = "";
            int repeat = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (!(port == 0x60 || port == 0x64 || (port == 0x84 && isWrite))) return;
                string line = $"{machine.Cpu80x86.Registers.State.CS:X4}:{machine.Cpu80x86.Registers.State.EIP:X4} {(isWrite ? "OUT" : "IN ")} {port:X2} = {value:X2}";
                if (line == last) { repeat++; return; }
                if (repeat > 0) events.Add($"            (same line {repeat} more times)");
                repeat = 0;
                last = line;
                if (events.Count < 5000) events.Add($"@{total,10} {line}");
            };
            machine.Reset();
            bool error = false;
            for (int step = 0; step < 2000 && !error; step++)
            {
                total += machine.Run(20_000);
                error = ReadScreen(machine).Contains("KEYBOARD error");
            }
            if (repeat > 0) events.Add($"            (same line {repeat} more times)");
            StringBuilder log = new StringBuilder();
            for (int i = 0; i < events.Count; i++) log.Append(events[i]).Append('\n');
            log.Append("KEYBOARD error on screen: ").Append(error).Append(" at ").Append(total).Append('\n');
            log.Append(ReadScreen(machine));
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-kbd-post-full.txt"), log.ToString());
        }

        /// <summary>
        /// Boots MINIX, logs in as root, runs reboot -R and logs the keyboard port traffic
        /// that follows.
        /// </summary>
        [Test]
        [Explicit("diagnostic: boots MINIX, runs reboot -R, writes %TEMP%/retrocore-kbd-post-minix-reset.txt")]
        public void Diagnose_KeyboardTestAfterMinixRebootReset()
        {
            // MINIX 2.0 "reboot -R" asks the kernel for RBT_RESET: wreboot() masks every
            // interrupt, writes the warm-boot mark 0x1234 to 0x472 ("Stop BIOS memory test")
            // and calls reset(), which loads an empty IDT and executes INT 3, so the CPU
            // shuts down and the board resets the CPU only (kernel/keyboard.c wreboot,
            // kernel/klib386.s _reset). The 8042 and the keyboard keep the state MINIX left.
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            string image = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)),
                "Disks", "minix-2.0.4-1440kB.img");
            Assert.That(File.Exists(image), Is.True, "the MINIX floppy must be at " + image);
            machine.MountFloppy(0, File.ReadAllBytes(image), "minix-2.0.4-1440kB.img");
            machine.Reset();

            bool started = false;
            bool login = false;
            for (int c = 0; c < 100 && !login; c++)
            {
                machine.Run(4_000_000);
                string screen = ReadScreen(machine);
                if (!started && screen.Contains("Start Minix"))
                {
                    ((IInputMachine)machine).TextInput('=');
                    started = true;
                }
                login = screen.Contains("login:");
            }
            Assert.That(login, Is.True, "MINIX must reach login: first");

            TypeSlowly(machine, "root\r");
            bool shell = false;
            for (int c = 0; c < 50 && !shell; c++)
            {
                machine.Run(4_000_000);
                string screen = ReadScreen(machine);
                shell = screen.TrimEnd().EndsWith("#");
            }
            string atShell = ReadScreen(machine);
            Assert.That(shell, Is.True, "a root shell prompt must appear:\n" + atShell);

            StringBuilder log = new StringBuilder();
            long total = 0;
            List<string> events = new List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if ((port == 0x60 || port == 0x64 || (port == 0x84 && isWrite)) && events.Count < 600)
                    events.Add($"@{total,10} {(isWrite ? "OUT" : "IN ")} {port:X2} = {value:X2}");
            };
            TypeSlowly(machine, "reboot -R\r");
            bool sawKbdError = false;
            for (int step = 0; step < 4000 && !sawKbdError; step++)
            {
                total += machine.Run(20_000);
                if ((step & 63) == 0) sawKbdError = ReadScreen(machine).Contains("KEYBOARD error");
            }

            for (int i = 0; i < events.Count; i++) log.Append(events[i]).Append('\n');
            string after = ReadScreen(machine);
            log.Append("KEYBOARD error on screen: ").Append(after.Contains("KEYBOARD error")).Append('\n');
            log.Append(after);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "retrocore-kbd-post-minix-reset.txt"), log.ToString());
            TestContext.Out.WriteLine(log.ToString());
        }

        // Type text one character at a time with 1 M instructions between characters, so
        // the guest reads each keystroke before the next arrives.
        private static void TypeSlowly(PcAt386Machine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ((IInputMachine)machine).TextInput(text[i]);
                machine.Run(1_000_000);
            }
        }

        // Run the 386 POST for 40 M instructions in 20 K steps, logging every byte the CPU writes
        // to ports 0x60 / 0x64 and every byte it reads from 0x60, with the instruction count.
        // pressKeysAt = 0: inject the make/break pairs as soon as the first keyboard command is seen;
        // pressKeysAt = -2: inject them right after the reset, before the BIOS runs.
        private static void RunPost(StringBuilder log, int pressKeysAt, int presses)
        {
            PcAt386Machine machine = PcAtTestBios.New386(PcAtTestBios.Dtk386);
            bool bios = false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "bios" && report[i].IsSatisfied) bios = true;
            }
            Assert.That(bios, Is.True, "the 386 BIOS must be in the PC/AT ROMs folder");

            long total = 0;
            bool sawKbdCommand = false;
            bool pressed = false;
            List<string> events = new List<string>();
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (port == 0x60 || port == 0x64 || (port == 0x84 && isWrite))
                {
                    if (events.Count < 400)
                        events.Add($"@{total,10} {(isWrite ? "OUT" : "IN ")} {port:X2} = {value:X2}");
                    if (isWrite && port == 0x60) sawKbdCommand = true;
                }
            };

            machine.Reset();
            if (pressKeysAt == -2)
            {
                events.Add($"@{total,10} --- {presses} keys pressed right after the reset ({presses * 2} scan codes) ---");
                for (int k = 0; k < presses; k++)
                {
                    ((IInputMachine)machine).KeyDown(HostKey.A);
                    ((IInputMachine)machine).KeyUp(HostKey.A);
                }
            }
            for (int step = 0; step < 2000; step++)
            {
                total += machine.Run(20_000);
                if (pressKeysAt == 0 && sawKbdCommand && !pressed)
                {
                    pressed = true;
                    events.Add($"@{total,10} --- {presses} keys pressed ({presses * 2} scan codes) ---");
                    for (int k = 0; k < presses; k++)
                    {
                        ((IInputMachine)machine).KeyDown(HostKey.A);
                        ((IInputMachine)machine).KeyUp(HostKey.A);
                    }
                }
            }

            for (int i = 0; i < events.Count; i++) log.Append(events[i]).Append('\n');
            string screen = ReadScreen(machine);
            log.Append("KEYBOARD error on screen: ").Append(screen.Contains("KEYBOARD error")).Append('\n');
            log.Append(screen);
        }

        private static string ReadScreen(PcAt386Machine machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                StringBuilder line = new StringBuilder();
                for (int col = 0; col < 80; col++)
                {
                    byte ch = machine.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    line.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                string text = line.ToString().TrimEnd();
                if (text.Length > 0) sb.Append(text).Append('\n');
            }
            return sb.ToString();
        }
    }
}
