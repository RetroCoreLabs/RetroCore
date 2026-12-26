//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using RetroCore.Desktop.Hosting;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The virtual game pad, driven end to end the way MCP drives it: every step is a JSON
    /// <c>tools/call</c> message to the program's own MCP server (<c>cli_run</c>,
    /// <c>cli_commands</c>), in a headless window program with no window and no socket.
    /// </summary>
    /// <remarks>
    /// <para>The machine tests boot a real machine, type a short BASIC program that reads the
    /// joystick hardware and prints what it reads, move the virtual pad with commands, and read
    /// the guest's printout back with <c>machine.screen.text</c>. A pass means the guest program
    /// saw the joystick, not merely that the emulator accepted a command.</para>
    /// <para>Each guest program prints the marker 7777 and then each value it read plus 1000, so
    /// every number keeps four digits and a shorter number never leaves an old digit behind.</para>
    /// <para>The machine tests take tens of seconds each (a boot and typing in real time), so they
    /// are [Explicit]: run them by name. The first test is fast and runs with the rest.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class ControllerMcpEndToEndTests
    {
        // How long a machine may take to boot, to take a typed program, or to show a value.
        private const int BootMs = 60_000;
        private const int ValueMs = 20_000;

        private static readonly Regex Marker = new Regex(@"7777\s+(\d{4})(?:\s+(\d{4}))?", RegexOptions.CultureInvariant);

        /// <summary>
        /// Every controller command is listed by MCP's <c>cli_commands</c> and runs through
        /// <c>cli_run</c>; a virtual pad plugged in through MCP shows in the pad list.
        /// </summary>
        [Test]
        public void Mcp_ListsAndRunsTheControllerCommands()
        {
            RetroCoreHost host = NewHost();
            try
            {
                string list = Tool(host, "cli_commands", "{\"filter\":\"controller\"}");
                string[] expected =
                {
                    "controller.pads", "controller.virtual.plug", "controller.virtual.unplug", "controller.virtual.press",
                    "controller.virtual.release", "controller.virtual.stick", "controller.virtual.trigger", "controller.virtual.state",
                    "machine.controller.setup", "machine.controller.keyboard", "machine.controller.ports",
                };
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.That(list, Does.Contain(expected[i]), "cli_commands must list " + expected[i]);
                }
                Assert.That(Tool(host, "cli_commands", "{\"filter\":\"screen\"}"), Does.Contain("machine.screen.text"));

                Assert.That(Run(host, "controller.virtual.plug"), Does.Contain("pad1: Virtual pad 1 plugged in"));
                Assert.That(Run(host, "controller.virtual.press pad1 a+dup"), Does.Contain("buttons=a+dup"));
                Assert.That(Run(host, "controller.virtual.stick pad1 left -32768 32767"), Does.Contain("left=-32768,32767"));
                Assert.That(Run(host, "controller.pads"), Does.Contain("pad1  Virtual pad 1  (virtual)"));
                Assert.That(Run(host, "controller.virtual.unplug pad1"), Does.Contain("pad1 unplugged"));
                Assert.That(host.VirtualPads.Count, Is.EqualTo(0));
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// C64, control port 2 (CIA #1 port A, $DC00 = 56320) and control port 1 (port B, $DC01 =
        /// 56321): BASIC reads both while the virtual pad moves. The bits are active low: 0 up,
        /// 1 down, 2 left, 3 right, 4 fire (C64 Programmer's Reference Guide p.343-344).
        /// </summary>
        [Test]
        [Explicit("Boots a C64 and types a BASIC program; tens of seconds. Run by name.")]
        public void C64_BasicReadsTheVirtualPad_OnBothPorts()
        {
            RunCommodore("c64");
        }

        /// <summary>
        /// C128 in its own BASIC 7 mode on the 40-column screen: the same CIA #1 ports
        /// (C128 Programmer's Reference Guide p.390-391).
        /// </summary>
        [Test]
        [Explicit("Boots a C128 and types a BASIC program; tens of seconds. Run by name.")]
        public void C128_BasicReadsTheVirtualPad_OnBothPorts()
        {
            RunCommodore("c128");
        }

        /// <summary>
        /// ZX Spectrum 128 with a Kempston interface: 128 BASIC reads I/O port 31; the bits are
        /// active high: 0 right, 1 left, 2 down, 3 up, 4 fire (Kempston Joystick Interface
        /// instructions).
        /// </summary>
        [Test]
        [Explicit("Boots a ZX Spectrum 128 and types a BASIC program; tens of seconds. Run by name.")]
        public void Spectrum128_Kempston_BasicReadsTheVirtualPad()
        {
            RetroCoreHost host = NewHost();
            try
            {
                StartSpectrum128(host, string.Empty);
                Run(host, "controller.virtual.plug");
                Assert.That(Run(host, "machine.controller.setup kempston source=pad1"), Does.Contain("source=pad1"));

                TypeAndRun(host, "10 PRINT AT 0,0;7777;TAB 8;IN 31+1000: GO TO 10\r", "GO TO 10");

                Assert.That(WaitFirst(host, 0), Is.EqualTo(0), "let go: no switch closed");

                Run(host, "controller.virtual.stick pad1 left 0 min");
                Run(host, "controller.virtual.press pad1 a");
                Assert.That(WaitFirst(host, 8 | 16), Is.EqualTo(8 | 16), "up (bit 3) and fire (bit 4)");

                Run(host, "controller.virtual.release pad1");
                Run(host, "controller.virtual.press pad1 dleft+ddown");
                Assert.That(WaitFirst(host, 2 | 4), Is.EqualTo(2 | 4), "left (bit 1) and down (bit 2), from the d-pad");

                Run(host, "controller.virtual.release pad1");
                Run(host, "controller.virtual.stick pad1 left max centre");
                Assert.That(WaitFirst(host, 1), Is.EqualTo(1), "right (bit 0)");
            }
            finally
            {
                host.Shutdown();
            }
        }

        /// <summary>
        /// ZX Spectrum 128 with a ZX Interface 2: its joysticks read as keys. Joystick 1 is the
        /// half-row 6 to 0 (IN 61438: bit 0 key 0 = fire, 1 key 9 = up, 2 key 8 = down, 3 key 7 =
        /// right, 4 key 6 = left), joystick 2 the half-row 1 to 5 (IN 63486: bit 0 key 1 = left,
        /// 1 key 2 = right, 2 key 3 = down, 3 key 4 = up, 4 key 5 = fire); pressed reads 0 (ZX
        /// Interface 2 manual). Two virtual pads, one for each.
        /// </summary>
        [Test]
        [Explicit("Boots a ZX Spectrum 128 and types a BASIC program; tens of seconds. Run by name.")]
        public void Spectrum128_Interface2_BasicReadsBothVirtualPads()
        {
            RetroCoreHost host = NewHost();
            try
            {
                StartSpectrum128(host, " --args \"--joystick=sinclair\"");
                Run(host, "controller.virtual.plug");
                Run(host, "controller.virtual.plug");
                Assert.That(Run(host, "machine.controller.setup sinclair1 source=pad1"), Does.Contain("source=pad1"));
                Assert.That(Run(host, "machine.controller.setup sinclair2 source=pad2"), Does.Contain("source=pad2"));

                TypeAndRun(host, "10 PRINT AT 0,0;7777;TAB 8;IN 61438+1000;TAB 16;IN 63486+1000: GO TO 10\r", "GO TO 10");

                Assert.That(WaitBothKeys(host, 0, 0), Is.EqualTo((0, 0)), "let go: no key closed");

                Run(host, "controller.virtual.stick pad1 left 0 min");
                Run(host, "controller.virtual.press pad1 a");
                Assert.That(WaitBothKeys(host, 0b00011, 0), Is.EqualTo((0b00011, 0)), "joystick 1: fire (key 0) and up (key 9)");

                Run(host, "controller.virtual.release pad1");
                Run(host, "controller.virtual.stick pad2 left min centre");
                Run(host, "controller.virtual.press pad2 a");
                Assert.That(WaitBothKeys(host, 0, 0b10001), Is.EqualTo((0, 0b10001)), "joystick 2: left (key 1) and fire (key 5)");

                Run(host, "controller.virtual.release pad2");
                Run(host, "controller.virtual.press pad1 dright");
                Run(host, "controller.virtual.press pad2 ddown");
                Assert.That(WaitBothKeys(host, 0b01000, 0b00100), Is.EqualTo((0b01000, 0b00100)), "joystick 1 right (key 7), joystick 2 down (key 3)");
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        [Explicit("Boots a Dragon 32 and types a BASIC program; tens of seconds. Run by name.")]
        public void Dragon32_JoystkReadsTheVirtualPad()
        {
            // The Dragon 32 holds no ROM bytes of its own: say plainly which file is missing.
            RetroCore.Testing.TestRoms.Require(typeof(RetroCore.Machines.Dragon.Dragon32Machine));
            RunColorBasic("dragon32", "left", "right", 1);
        }

        [Test]
        [Explicit("Boots a CoCo 2 and types a BASIC program; tens of seconds. Run by name.")]
        public void Coco2_JoystkReadsTheVirtualPad()
        {
            RunColorBasic("coco2", "right", "left", 2);
        }

        [Test]
        [Explicit("Boots an Apple ][+ and types a BASIC program; tens of seconds. Run by name.")]
        public void AppleIIPlus_PdlAndButtonReadTheVirtualPad()
        {
            RetroCoreHost host = NewHost();
            try
            {
                Assert.That(Run(host, "machine.start appleiiplus"), Does.Not.Contain("rror"), "appleiiplus must start");
                WaitForScreen(host, "]", BootMs);

                Run(host, "controller.virtual.plug");
                Assert.That(Run(host, "machine.controller.setup gameport source=pad1"), Does.Contain("source=pad1"));

                // PDL(0) is the stick's left / right; PEEK(-16287) is $C061, button 0 in bit 7. HOME
                // first, so nothing of the sign-on is left on the line the program prints on.
                TypeAndRun(host, "5 HOME\r10 VTAB 1: PRINT 7777,PDL(0)+1000,(PEEK(-16287)>127)+1000: GOTO 10\r", "GOTO 10");

                Run(host, "controller.virtual.stick pad1 left min centre");
                Assert.That(WaitBoth(host, 0, 0), Is.EqualTo((0, 0)), "full left is 0 ohm: PDL(0) reads 0, button up");

                Run(host, "controller.virtual.stick pad1 left max centre");
                Run(host, "controller.virtual.press pad1 a");
                Assert.That(WaitBoth(host, 255, 1), Is.EqualTo((255, 1)), "full right is 150K: PDL(0) reads 255, button 0 down");
            }
            finally
            {
                host.Shutdown();
            }
        }

        [Test]
        [Explicit("Boots a BBC Model B and types a BASIC program; tens of seconds. Run by name.")]
        public void BbcMicroB_AdvalReadsTheVirtualPad()
        {
            RunBbc("bbcmicro", capsLock: false);
        }

        [Test]
        [Explicit("Boots a BBC Master 128 and types a BASIC program; tens of seconds. Run by name.")]
        public void BbcMaster128_AdvalReadsTheVirtualPad()
        {
            RunBbc("bbcmaster128", capsLock: true);
        }

        // ── Machines ──

        // Boots a C64 or C128, types a program printing both CIA #1 ports, and moves two virtual
        // pads: pad1 on control port 2, pad2 on control port 1.
        private static void RunCommodore(string id)
        {
            RetroCoreHost host = NewHost();
            try
            {
                Assert.That(Run(host, "machine.start " + id), Does.Not.Contain("rror"), id + " must start");
                WaitForScreen(host, "READY.", BootMs);

                Run(host, "controller.virtual.plug");
                Run(host, "controller.virtual.plug");
                Assert.That(Run(host, "machine.controller.setup control2 source=pad1"), Does.Contain("source=pad1"));
                Assert.That(Run(host, "machine.controller.setup control1 source=pad2"), Does.Contain("source=pad2"));

                // CHR$(147) clears the screen once, CHR$(19) puts the cursor home each time round.
                // No ';' or ':' in the program: typed on a C128 they arrive as other characters
                // (Nuget/BUGS.md row "C128 typed ; and :"). Commodore BASIC prints items written
                // next to each other as if a ';' were between them.
                TypeAndRun(host, "10 PRINT CHR$(147)\r20 PRINT CHR$(19) 7777 PEEK(56320)+1000 PEEK(56321)+1000\r30 GOTO 20\r", "30 GOTO 20");

                // Let go: port A reads $7F (bit 7 is the KERNAL's keyboard column output, held
                // low; bits 5 and 6 are inputs no joystick uses), port B reads $FF.
                (int a, int b) idle = WaitBoth(host, 0x7F, 0xFF);
                if (idle.a < 0)
                {
                    // The program never printed: show what BASIC made of it.
                    Run(host, "kb.type LIST\\r");
                    Thread.Sleep(3000);
                    TestContext.Out.WriteLine(Run(host, "machine.screen.text"));
                }
                Assert.That(idle, Is.EqualTo((0x7F, 0xFF)), "let go: every joystick line high");

                Run(host, "controller.virtual.stick pad1 left 0 min");
                Run(host, "controller.virtual.press pad1 a");
                Assert.That(WaitBoth(host, 0x7F & ~0x01 & ~0x10, 0xFF), Is.EqualTo((0x6E, 0xFF)), "port 2: up (bit 0) and fire (bit 4) read low");

                Run(host, "controller.virtual.release pad1");
                Run(host, "controller.virtual.press pad2 dleft+ddown");
                Assert.That(WaitBoth(host, 0x7F, 0xFF & ~0x02 & ~0x04), Is.EqualTo((0x7F, 0xF9)), "port 1: down (bit 1) and left (bit 2) read low");

                Run(host, "controller.virtual.release pad2");
                Run(host, "controller.virtual.stick pad2 left max centre");
                Run(host, "controller.virtual.press pad2 a");
                Assert.That(WaitBoth(host, 0x7F, 0xFF & ~0x08 & ~0x10), Is.EqualTo((0x7F, 0xE7)), "port 1: right (bit 3) and fire (bit 4) read low");

                Run(host, "controller.virtual.unplug all");
                Assert.That(WaitBoth(host, 0x7F, 0xFF), Is.EqualTo((0x7F, 0xFF)), "unplugged: both ports let go");
            }
            finally
            {
                host.Shutdown();
            }
        }

        // Boots a BBC Micro, types a program printing joystick 1's left / right (ADVAL(1), in
        // quarters: 0 at full right, 3 at full left) and the fire buttons (ADVAL(0) AND 3), and
        // moves pad1 on joystick 1.
        private static void RunBbc(string id, bool capsLock)
        {
            RetroCoreHost host = NewHost();
            try
            {
                Assert.That(Run(host, "machine.start " + id), Does.Not.Contain("rror"), id + " must start");
                WaitForScreen(host, ">", BootMs);
                if (capsLock)
                {
                    // The Master starts with Caps Lock off, and BASIC takes its keywords in capitals.
                    Hold(host, "CapsLock");
                }

                Run(host, "controller.virtual.plug");
                Assert.That(Run(host, "machine.controller.setup joystick1 source=pad1"), Does.Contain("source=pad1"));

                TypeAndRun(host, "10 PRINTTAB(0,0);7777,ADVAL(1)DIV16384+1000,(ADVAL(0)AND3)+1000:GOTO10\r", "GOTO10");

                Run(host, "controller.virtual.stick pad1 left max centre");
                Assert.That(WaitBoth(host, 0, 0), Is.EqualTo((0, 0)), "full right is 0 V, no button");

                Run(host, "controller.virtual.stick pad1 left min centre");
                Run(host, "controller.virtual.press pad1 a");
                Assert.That(WaitBoth(host, 3, 1), Is.EqualTo((3, 1)), "full left is Vref, joystick 1's button is bit 0");
            }
            finally
            {
                host.Shutdown();
            }
        }

        // Boots a Dragon or a CoCo, types a program printing JOYSTK(0) (left to right) and the two
        // fire-button bits of $FF00, and moves pad1 on the joystick JOYSTK(0) reads: the left one
        // on the Dragon ("X = 0, horizontal left joystick", Dragon 32 BASIC manual), the right one
        // on the CoCo. The other joystick is set to no pad. The pressed button pulls its bit low,
        // so (PEEK(65280) AND 3) reads 3 with no button and pressedBits with this one down.
        private static void RunColorBasic(string id, string port, string otherPort, int pressedBits)
        {
            RetroCoreHost host = NewHost();
            try
            {
                Assert.That(Run(host, "machine.start " + id), Does.Not.Contain("rror"), id + " must start");
                WaitForScreen(host, "OK", BootMs);

                Run(host, "controller.virtual.plug");
                Assert.That(Run(host, "machine.controller.setup " + port + " source=pad1"), Does.Contain("source=pad1"));
                Assert.That(Run(host, "machine.controller.setup " + otherPort + " source=none"), Does.Contain("source=none"));

                TypeAndRun(host, "10 PRINT@0,7777;JOYSTK(0)+1000;(PEEK(65280)AND3)+1000:GOTO 10\r", "GOTO 10");

                Run(host, "controller.virtual.stick pad1 left min centre");
                Assert.That(WaitBoth(host, 0, 3), Is.EqualTo((0, 3)), "full left reads 0, both buttons up (bits 0 and 1 high)");

                Run(host, "controller.virtual.stick pad1 left max centre");
                Run(host, "controller.virtual.press pad1 a");
                Assert.That(WaitBoth(host, 63, pressedBits), Is.EqualTo((63, pressedBits)), "full right reads 63, the button pulls its bit low");
            }
            finally
            {
                host.Shutdown();
            }
        }

        // Starts a ZX Spectrum 128, waits for its menu, and picks 128 BASIC (cursor down once from
        // Tape Loader, then ENTER), so keywords are typed letter by letter.
        private static void StartSpectrum128(RetroCoreHost host, string args)
        {
            Assert.That(Run(host, "machine.start zxspectrum128" + args), Does.Not.Contain("rror"), "zxspectrum128 must start");
            WaitForScreen(host, "128 BASIC", BootMs);
            // Cursor down is CAPS SHIFT + 6 on the Spectrum keyboard (the host's left Shift is CAPS
            // SHIFT). Held through host key presses so the ROM's 50 Hz keyboard scan sees them.
            Hold(host, "LeftShift", "D6");
            Hold(host, "Return");
            WaitForScreenGone(host, "Tape Loader", BootMs);
            Thread.Sleep(1000);
        }

        // Holds keys down for a third of a second, then lets them go in the other order.
        private static void Hold(RetroCoreHost host, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                Run(host, "host.keydown " + keys[i]);
            }
            Thread.Sleep(300);
            for (int i = keys.Length - 1; i >= 0; i--)
            {
                Run(host, "host.keyup " + keys[i]);
            }
            Thread.Sleep(300);
        }

        // ── MCP ──

        // A headless window program: no MCP socket, no pad thread, no saved speed.
        private static RetroCoreHost NewHost()
        {
            RetroCoreHost.SuppressBackgroundServices = true;
            RetroCoreHost host = new RetroCoreHost();
            host.Engine.FullSpeed = false;
            return host;
        }

        // Runs one command line through MCP's cli_run and returns its text.
        private static string Run(RetroCoreHost host, string commandLine)
        {
            return Tool(host, "cli_run", "{\"command\":" + JsonSerializer.Serialize(commandLine) + "}");
        }

        // Sends one MCP tools/call message to the program's MCP server and returns the text of the
        // answer, exactly as an MCP client receives it.
        private static string Tool(RetroCoreHost host, string tool, string argumentsJson)
        {
            string request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\""
                + tool + "\",\"arguments\":" + argumentsJson + "}}";
            string? response = host.Mcp.HandleMessage(request);
            Assert.That(response, Is.Not.Null, "MCP must answer " + tool);
            using JsonDocument doc = JsonDocument.Parse(response!);
            JsonElement content = doc.RootElement.GetProperty("result").GetProperty("content");
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < content.GetArrayLength(); i++)
            {
                sb.Append(content[i].GetProperty("text").GetString());
            }
            return sb.ToString();
        }

        // Types a program through kb.type (\r between lines), waits until its last line shows on
        // the screen, then types RUN and waits for the marker the program prints.
        private static void TypeAndRun(RetroCoreHost host, string program, string lastLineEnd)
        {
            Stopwatch clock = Stopwatch.StartNew();
            string escaped = program.Replace("\r", "\\r", StringComparison.Ordinal);
            Assert.That(Run(host, "kb.type " + escaped), Does.Contain("queued"));
            WaitForScreen(host, lastLineEnd, BootMs);
            TestContext.Out.WriteLine("Typed " + program.Length + " characters in " + clock.ElapsedMilliseconds + " ms.");
            Thread.Sleep(1000);
            Assert.That(Run(host, "kb.type RUN\\r"), Does.Contain("queued"));
            WaitForScreen(host, "7777", BootMs);
        }

        // ── Reading the screen ──

        // The guest's two printed values (minus the 1000 each was printed with), once both equal
        // what is wanted or the time runs out; the last values seen otherwise.
        private static (int, int) WaitBoth(RetroCoreHost host, int first, int second)
        {
            return WaitBoth(host, first, second, keysDown: false);
        }

        // The Interface 2 half-rows, read as "which of the five keys are down" (a pressed key
        // reads 0, so the value is the five low bits turned round).
        private static (int, int) WaitBothKeys(RetroCoreHost host, int first, int second)
        {
            return WaitBoth(host, first, second, keysDown: true);
        }

        private static (int, int) WaitBoth(RetroCoreHost host, int first, int second, bool keysDown)
        {
            (int, int) seen = (-1, -1);
            string screen = string.Empty;
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ValueMs)
            {
                screen = Run(host, "machine.screen.text");
                Match m = Marker.Match(screen);
                if (m.Success && m.Groups[2].Success)
                {
                    int a = Value(m.Groups[1].Value);
                    int b = Value(m.Groups[2].Value);
                    seen = keysDown ? (~a & 0x1F, ~b & 0x1F) : (a, b);
                    if (seen == (first, second))
                    {
                        return seen;
                    }
                }
                Thread.Sleep(100);
            }
            TestContext.Out.WriteLine(screen);
            return seen;
        }

        // The guest's printed value, masked to the five joystick bits, once it equals what is
        // wanted or the time runs out.
        private static int WaitFirst(RetroCoreHost host, int wanted)
        {
            int seen = -1;
            string screen = string.Empty;
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ValueMs)
            {
                screen = Run(host, "machine.screen.text");
                Match m = Marker.Match(screen);
                if (m.Success)
                {
                    seen = Value(m.Groups[1].Value) & 0x1F;
                    if (seen == wanted)
                    {
                        return seen;
                    }
                }
                Thread.Sleep(100);
            }
            TestContext.Out.WriteLine(screen);
            return seen;
        }


        private static int Value(string printed)
        {
            return int.Parse(printed, NumberStyles.Integer, CultureInfo.InvariantCulture) - 1000;
        }

        // Waits until the screen text holds some text.
        private static void WaitForScreen(RetroCoreHost host, string text, int ms)
        {
            string screen = string.Empty;
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                screen = Run(host, "machine.screen.text");
                if (screen.Contains(text, StringComparison.Ordinal))
                {
                    return;
                }
                Thread.Sleep(200);
            }
            Assert.Fail("The screen never showed '" + text + "'. It shows:\n" + screen);
        }

        // Waits until some text has left the screen.
        private static void WaitForScreenGone(RetroCoreHost host, string text, int ms)
        {
            string screen = string.Empty;
            Stopwatch clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                screen = Run(host, "machine.screen.text");
                if (!screen.Contains(text, StringComparison.Ordinal))
                {
                    return;
                }
                Thread.Sleep(200);
            }
            Assert.Fail("The screen kept showing '" + text + "'. It shows:\n" + screen);
        }
    }
}
