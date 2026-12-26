//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Documents (and locks in) the Sun-3/60 PROM's console-routing behaviour
    /// during cold boot.
    ///
    /// <para><b>Default (eed_console = 0x00 / EED_CONS_BW).</b> PROM directs
    /// every banner / memory-test / monitor-prompt byte to the bwtwo
    /// framebuffer, not to the SCC serial console. When the keyboard probe
    /// times out the PROM prints "No keyboard found -- using rs232 port as
    /// input" (on the framebuffer) and starts polling ttya for INPUT only;
    /// OUTPUT stays on the framebuffer. This is why `console.show` in
    /// retrocore-cli sees no bytes -- the chip really has nothing to emit, the
    /// user's text is on the SDL window instead.</para>
    ///
    /// <para><b>Serial-console mode (eed_console = 0x10 / EED_CONS_TTYA).</b>
    /// PROM directs banner + monitor output to the SCC zs0 channel A so a
    /// headless Sun-3 (no display, terminal on RS-232) gets a usable boot
    /// log. This mode is reached either by booting the variant with no
    /// framebuffer (Sun-3/260 VME-only) or by manually seeding the EEPROM
    /// byte.</para>
    /// </summary>
    [TestFixture]
    public class Sun3_60_ConsoleOutputDuringBootTests
    {
        // EEPROM offset of eed_console (mirrors EE_CONSOLE constant in Sun3Machine).
        private const uint EE_CONSOLE = 0x0B0;
        private const byte EED_CONS_BW = 0x00;
        private const byte EED_CONS_TTYA = 0x10;

        [Test]
        [Timeout(120000)]
        public void DefaultBwConsole_OutputGoesToFramebuffer_NotSerial()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            // Tap every SCC channel and both port adapters so the failure
            // localises if something IS emitting bytes somewhere unexpected.
            StringBuilder zs0ChA = new StringBuilder();
            StringBuilder zs0ChB = new StringBuilder();
            StringBuilder zs1ChA = new StringBuilder();
            StringBuilder zs1ChB = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => zs0ChA.Append((char)b);
            machine.SccConsole.OnChannelBTransmit += b => zs0ChB.Append((char)b);
            machine.SccKeyboard.OnChannelATransmit += b => zs1ChA.Append((char)b);
            machine.SccKeyboard.OnChannelBTransmit += b => zs1ChB.Append((char)b);

            RunUntilEnableActiveOrBudget(machine, budget: 100_000_000);

            int pixels = machine.Framebuffer.CountNonFFVramBytes();

            TestContext.Out.WriteLine($"Enable register   : 0x{machine.EnableRegister.Register:X2}");
            TestContext.Out.WriteLine($"zs0 ttya TX bytes : {zs0ChA.Length}");
            TestContext.Out.WriteLine($"zs0 ttyb TX bytes : {zs0ChB.Length}");
            TestContext.Out.WriteLine($"zs1 kbd  TX bytes : {zs1ChA.Length} (keyboard probe is expected to write 1 byte)");
            TestContext.Out.WriteLine($"zs1 mouse TX bytes: {zs1ChB.Length}");
            TestContext.Out.WriteLine($"VRAM non-0xFF     : {pixels:N0} (framebuffer pixels written by PROM)");

            // Boot completed (Enable=0xA8 set after mmu_init_segments).
            Assert.That(machine.EnableRegister.Register, Is.EqualTo((byte)0xA8),
                "Cold-boot regression — PROM must finish mmu_init_segments and reach "
                + "Enable=0xA8 inside the instruction budget.");

            // Framebuffer is the output sink. PROM clears VRAM to all 0x00 then
            // draws banner / memory-test / "no keyboard" text on top, so a
            // post-boot VRAM with non-0xFF bytes proves the PROM is writing
            // pixels.
            Assert.That(pixels, Is.GreaterThan(0),
                "Framebuffer should have pixel content (banner / memory test) drawn by PROM.");

            // ttya is INPUT-only in default mode -- the PROM falls back to it
            // for keystrokes but never echoes output there. Zero bytes here
            // is correct behaviour, not a missing console.
            Assert.That(zs0ChA.Length, Is.EqualTo(0),
                "Default eed_console=BW mode -- PROM must NOT emit output on ttya. "
                + "Banner / memory test go to the framebuffer; ttya is silent until "
                + "the user switches to serial-console mode.");
        }

        [Test]
        [Timeout(120000)]
        public void SerialConsoleMode_OutputAppearsOnTtya()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            // Switch console mode via the IConfigurableMachine surface --
            // same path the Cli's `machine.start sun3 --args "--display=serial-a"`
            // uses. ConfigureFromArgs patches eed_console + recomputes the
            // diag-section checksum + Reset()s the machine so the PROM
            // re-reads the EEPROM on the next boot pass.
            machine.ConfigureFromArgs(new[] { "--display=serial-a" });

            StringBuilder ttya = new StringBuilder();
            StringBuilder ttyb = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);
            machine.SccConsole.OnChannelBTransmit += b => ttyb.Append((char)b);

            RunUntilEnableActiveOrBudget(machine, budget: 100_000_000);

            TestContext.Out.WriteLine($"Enable register   : 0x{machine.EnableRegister.Register:X2}");
            TestContext.Out.WriteLine($"zs0 ttya TX bytes : {ttya.Length}");
            TestContext.Out.WriteLine($"zs0 ttyb TX bytes : {ttyb.Length}");
            if (ttya.Length > 0)
            {
                TestContext.Out.WriteLine($"zs0 ttya first 200 chars:\n  {Truncate(ttya, 200)}");
            }

            // In serial-console mode the bwtwo is disabled so the PROM never
            // sets the VIDEO bit (0x08) in the Enable register. NOTBOOT (0x80)
            // and SDVMA (0x20) still get set the same way as the BW path, so
            // a successful boot lands on 0xA0 instead of 0xA8.
            Assert.That(machine.EnableRegister.Register, Is.EqualTo((byte)0xA0),
                "Cold boot with --display=serial-a must reach Enable = 0xA0 "
                + "(NOTBOOT | SDVMA, no VIDEO since bwtwo is disabled).");

            // With eed_console=TTYA the PROM directs banner / memory test
            // output to ttya instead of the framebuffer. Any non-trivial
            // payload (more than just one stray byte) is enough evidence
            // the routing flipped correctly.
            Assert.That(ttya.Length, Is.GreaterThan(16),
                "With --display=serial-a the PROM must emit banner / memory test bytes on ttya. "
                + "Zero (or near-zero) bytes here means ConfigureFromArgs didn't patch eed_console, "
                + "the diag-section checksum is wrong (PROM POST rejects EEPROM as invalid), or "
                + "Reset() wasn't called to re-read the new value.");
        }

        private static string Truncate(StringBuilder sb, int n)
        {
            string s = sb.ToString().Replace("\r", "\\r").Replace("\n", "\\n");
            return s.Length <= n ? s : s.Substring(0, n) + "...";
        }

        private static void RunUntilEnableActiveOrBudget(Sun3Machine machine, long budget)
        {
            const int batch = 4096;
            long retired = 0;
            while (retired < budget)
            {
                long n = machine.Run(batch);
                retired += n;
                if (n == 0) break;
                if (machine.M68K.State.HaltedFlag != 0) break;
                if (machine.EnableRegister.Register == 0xA8 && retired > 50_000_000) break;
            }
        }
    }
}
