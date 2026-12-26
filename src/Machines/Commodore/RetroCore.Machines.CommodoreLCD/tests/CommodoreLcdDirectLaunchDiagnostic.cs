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
    /// Diagnostic: after boot, directly drives the KERNAL app dispatch (L8472 with X = app index) to
    /// launch each enumerated app, to find/prove the BASIC interpreter renders.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdDirectLaunchDiagnostic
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
        [Explicit("Diagnostic — directly launch each app index to find BASIC.")]
        public void DirectLaunch_FindsBasic()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int idx = 1; idx <= 5; idx++)
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine();
                machine.Run(8_000_000); // boot to recovery monitor

                // Drive L8472 (find app X, run it with event X=$08) with X = app index.
                machine.Cpu65C02.Registers.X = (byte)idx;
                machine.Cpu65C02.Registers.PC = 0x8472;
                machine.Run(16_000_000);

                Dump(machine, sb, $"app index {idx}");
            }
            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }

        private static void Dump(CommodoreLcdMachine machine, System.Text.StringBuilder sb, string title)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            sb.Append($"\n=== {title} ===\n");
            for (int row = 0; row < 10; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 70; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    // CBM screen code → ASCII for the printable letter/space range.
                    char ch;
                    if (c == 0x20) ch = ' ';
                    else if (c >= 0x01 && c <= 0x1A) ch = (char)('A' + c - 1);
                    else if (c >= 0x30 && c <= 0x3F) ch = (char)c;
                    else ch = (c >= 32 && c < 127) ? (char)c : '.';
                    line.Append(ch);
                }
                string t = line.ToString().TrimEnd();
                if (t.Length > 0) sb.Append($"r{row,2}|{t}\n");
            }
        }
    }
}
