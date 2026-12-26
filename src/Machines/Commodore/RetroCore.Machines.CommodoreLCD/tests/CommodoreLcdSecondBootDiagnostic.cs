//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: first boot force-formats (no NVRAM) and establishes the system into battery RAM;
    /// the second boot RESTORES that NVRAM (no force-format) and should reach the menu / BASIC instead
    /// of the recovery monitor. Mirrors MAME's nvram_init (force-format only when NVRAM is empty).
    /// </summary>
    [TestFixture]
    public class CommodoreLcdSecondBootDiagnostic
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        [Test]
        [Explicit("Diagnostic — two-boot (establish then restore) to reach the menu/BASIC.")]
        public void SecondBoot_RestoresEstablishedState()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            // Try each app index: build a self-consistent saved state with that index as the current app
            // ($0200), restore it, and see which one launches a real interactive app (BASIC).
            for (int appIndex = 3; appIndex <= 3; appIndex++)
            {
                CommodoreLcdMachine first = new CommodoreLcdMachine();
                first.Run(16_000_000); // force-format → establish → recovery monitor

                // Run the REAL KERNAL clean-shutdown save (L84FA): closes channels, shuts the V1541 down,
                // saves SP→$0207, then computes the L83A2 checksum at $8527 and spins at $8532. Inject the
                // desired current-app index just before the checksum so the saved state is self-consistent.
                first.Cpu65C02.Registers.PC = 0x84FA;
                bool injected = false;
                for (int i = 0; i < 4_000_000 && first.Cpu65C02.Registers.PC != 0x8532; i++)
                {
                    if (first.Cpu65C02.Registers.PC == 0x8527 && !injected)
                    {
                        first.Mmu.Ram[0x0200] = (byte)appIndex;
                        injected = true;
                    }
                    first.Run(1);
                }
                byte[] nvram = first.Mmu.GetNvramSnapshot();

                CommodoreLcdMachine second = new CommodoreLcdMachine();
                second.RestoreNvram(nvram);
                bool failed = false;
                for (int i = 0; i < 1_500_000; i++)
                {
                    if (second.Cpu65C02.Registers.PC == 0x8582) { failed = true; break; }
                    second.Run(1);
                }
                second.Run(40_000_000);
                DumpAt(second, sb, $"index {appIndex} {(failed ? "COULD-NOT-RESTORE" : "RESTORED")} base0", 0);
                DumpAt(second, sb, $"index {appIndex} base2048", 2048);

                // The app is at a keyboard read — type a BASIC line (uses the keyboard's own 60 Hz
                // queue cadence) and see if it echoes cleanly.
                // Type LOWERCASE: the CLCD's unshifted keys already produce upper-case letters, so
                // lower-case input hits the unshifted cells with no SHIFT synthesis (uppercase input
                // would press SHIFT+letter and garble both the decode and the timing).
                foreach (char ch in "print 3+4\r")
                    second.Keyboard.QueueChar(ch);
                for (int t = 0; t < 200 && second.Keyboard.QueuedCount > 0; t++) second.Run(200_000);
                second.Run(10_000_000);
                int liveBase = (second.Lcd.ScrollY * 128) + (second.Lcd.ScrollX & 0x7F);
                DumpAt(second, sb, $"index {appIndex} after typing, LIVE base={liveBase} (scrollY={second.Lcd.ScrollY})", liveBase);
            }

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }

        private static void DumpAt(CommodoreLcdMachine machine, System.Text.StringBuilder sb, string title, int scanBase)
        {
            byte[] ram = machine.Mmu.Ram;
            sb.Append($"\n=== {title} (scanBase={scanBase}) ===\n");
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch;
                    if (c == 0x20) ch = ' ';
                    else if (c >= 0x01 && c <= 0x1A) ch = (char)('A' + c - 1); // CBM screen code A-Z
                    else if (c >= 0x30 && c <= 0x3F) ch = (char)c;            // digits/punct
                    else ch = (c >= 32 && c < 127) ? (char)c : '.';
                    line.Append(ch);
                }
                string t = line.ToString().TrimEnd();
                if (t.Length > 0) sb.Append($"r{row,2}|{t}\n");
            }
        }
    }
}
