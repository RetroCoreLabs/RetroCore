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
    /// Diagnostic harness: runs the KERNAL from reset and reports how far the boot gets — the live
    /// PC, the MMU mode, and how many LCD pixels are lit. Used to drive the port forward; not a hard
    /// assertion of full boot (which depends on later phases).
    /// </summary>
    [TestFixture]
    public class CommodoreLcdBootDiagnostic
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

        private const uint PenOn = 0xFF364041;

        [Test]
        public void Boot_ReachesVideoInit_AndRendersBanner()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            machine.Run(8_000_000);

            // The KERNAL must reach video initialisation (configure the LCD scan base) and render
            // a banner — the strongest boot anchor we can lock before the keyboard goes live.
            Assert.That(machine.Lcd.ScrollY, Is.Not.EqualTo(0), "KERNAL should configure the LCD scan base (scrollY).");

            uint[] frame = machine.Lcd.GetDisplayBuffer()!;
            int onPixels = 0;
            for (int i = 0; i < frame.Length; i++)
                if (frame[i] == PenOn) onPixels++;
            Assert.That(onPixels, Is.GreaterThan(50), "The LCD must render a non-blank banner.");
        }

        [Test]
        [Explicit("Diagnostic — prints boot progress + screen dump, not a pass/fail gate.")]
        public void Boot_ReportProgress()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            machine.Run(8_000_000);

            uint[] fb = machine.Lcd.GetDisplayBuffer()!;
            int lit = 0;
            for (int i = 0; i < fb.Length; i++)
                if (fb[i] == PenOn) lit++;

            // Dump the actual visible text rows using the LCD's live scan base.
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"scrollX={machine.Lcd.ScrollX} scrollY={machine.Lcd.ScrollY} modeReg={machine.Lcd.ModeRegister} sizeReg={machine.Lcd.SizeRegister} scanBase={scanBase}\n");
            for (int row = 0; row < 8; row++)
            {
                sb.Append($"row{row}: \"");
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + (row * 128) + col) & (ram.Length - 1)] & 0x7F);
                    // Screen codes: 1-26 = A-Z, 0x20 = space, 0x30-0x39 = digits, else '.'.
                    char ch = c == 0x20 ? ' '
                            : (c >= 1 && c <= 26) ? (char)('@' + c)
                            : (c >= 0x30 && c < 0x7F) ? (char)c : '.';
                    sb.Append(ch);
                }
                sb.Append("\"\n");
            }

            // Also scan RAM for the longest printable run, in case the banner lives elsewhere.
            int bestStart = 0, bestLen = 0, curStart = 0, curLen = 0;
            for (int i = 0; i < 0x10000; i++)
            {
                byte c = (byte)(ram[i] & 0x7F);
                if (c >= 0x20 && c < 0x7F) { if (curLen == 0) curStart = i; curLen++; if (curLen > bestLen) { bestLen = curLen; bestStart = curStart; } }
                else curLen = 0;
            }
            sb.Append($"longestText @${bestStart:X5} len={bestLen}: \"");
            for (int i = 0; i < bestLen && i < 80; i++) sb.Append((char)(ram[bestStart + i] & 0x7F));
            sb.Append("\"");

            // Probe VIA0's SR configuration (ACR/PCR) so we know which shift mode the keyboard uses.
            byte acr = machine.Via0.PeekByte(0xF80B);
            byte pcr = machine.Via0.PeekByte(0xF80C);
            sb.Append($"\nvia0 ACR=${acr:X2} PCR=${pcr:X2} (SRC bits = {(acr >> 2) & 7})");

            string report = $"PC=${machine.Cpu65C02.Registers.PC:X4} mode={machine.Mmu.Mode} litPixels={lit}/{fb.Length}\n{sb}";
            TestContext.Progress.WriteLine(report);
            Assert.Pass(report);
        }
    }
}
