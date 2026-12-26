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
    /// Diagnostic: cold-boots once (formatting the fresh NVRAM), snapshots the battery-backed RAM,
    /// then restores it into a second machine and dumps both screens — to see whether the warm
    /// restore boots past the no-NVRAM cold-init.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdNvramDiagnostic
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

        private static string DumpScreen(CommodoreLcdMachine m, string tag)
        {
            byte[] ram = m.Mmu.Ram;
            int scanBase = (m.Lcd.ScrollY * 128) + (m.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\n[{tag}] PC=${m.Cpu65C02.Registers.PC:X4} scrollY={m.Lcd.ScrollY} scanBase={scanBase}\n");
            for (int row = 0; row < 8; row++)
            {
                sb.Append($"  ");
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch = c == 0x20 ? ' ' : (c >= 1 && c <= 26) ? (char)('@' + c) : (c >= 0x30 && c < 0x7F) ? (char)c : '.';
                    sb.Append(ch);
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        [Test]
        [Explicit("Diagnostic — prints both boots' screens, not a pass/fail gate.")]
        public void NvramRoundTrip_DumpsBothBoots()
        {
            CommodoreLcdMachine first = new CommodoreLcdMachine();
            first.Run(30_000_000); // cold boot + format the fresh NVRAM
            byte[] nvram = first.SaveNvram();
            string firstDump = DumpScreen(first, "FIRST (cold)");

            CommodoreLcdMachine second = new CommodoreLcdMachine();
            second.RestoreNvram(nvram);
            second.Run(15_000_000); // warm boot from restored NVRAM
            string secondDump = DumpScreen(second, "SECOND (restored)");

            string report = firstDump + secondDump;
            TestContext.Progress.WriteLine(report);
            Assert.Pass(report);
        }
    }
}
