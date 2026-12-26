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
    /// Diagnostic: while the established system's main loop is dispatching the recovery monitor, force
    /// the dispatcher's app lookup (L8472, jsr L840F at $8472) to resolve a chosen app index instead,
    /// so the dispatch runs that SHOWN app (BASIC) — proving whether driving the dispatch launches it.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdForceLaunchProbe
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
        [Explicit("Diagnostic — force the dispatcher to launch BASIC.")]
        public void Probe_ForceLaunch()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            // Single-step from the start; the FIRST time the establish reaches the dispatcher's app
            // lookup (L8472), force it to BASIC (index 3) instead of the recovery monitor.
            System.Text.StringBuilder probe = new System.Text.StringBuilder();
            int forced = 0, runHits = 0, initHits = 0, brkHits = 0;
            for (int i = 0; i < 8_000_000; i++)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                if (pc == 0x8472) { machine.Cpu65C02.Registers.X = 0x03; forced++; }     // force lookup → BASIC
                else if (pc == 0x8475 && forced > 0 && probe.Length < 200)               // just after jsr L840F
                    probe.Append($"L840F(3)->A=${(byte)machine.Cpu65C02.Registers.A:X2} ");
                else if (pc == 0x849B) runHits++;                                          // L849B = run (X=$08)
                else if (pc == 0x8482) initHits++;                                         // L8482 = init (X=$04)
                else if (pc == 0x8458) brkHits++;                                          // BRK → monitor
                machine.Run(1);
            }
            machine.Run(20_000_000); // let the launched app settle
            machine.Run(0);
            System.Text.StringBuilder dbg = new System.Text.StringBuilder();
            dbg.Append($"\nflags: {probe} | runL849B={runHits} initL8482={initHits} brk={brkHits}\n");
            TestContext.Progress.WriteLine(dbg.ToString());
            // fall through to the screen dump + assert below using `forced`

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nforced dispatch->BASIC {forced} times; PC=${machine.Cpu65C02.Registers.PC:X4} scrollY={machine.Lcd.ScrollY}\n");
            Dump(machine, sb);
            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }

        private static void Dump(CommodoreLcdMachine machine, System.Text.StringBuilder sb)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch = c == 0x20 ? ' ' : (c >= 0x01 && c <= 0x1A ? (char)('A' + c - 1) : (c >= 0x30 && c <= 0x3F ? (char)c : (c >= 32 && c < 127 ? (char)c : '.')));
                    line.Append(ch);
                }
                string t = line.ToString().TrimEnd();
                if (t.Length > 0) sb.Append($"r{row,2}|{t}\n");
            }
        }
    }
}
