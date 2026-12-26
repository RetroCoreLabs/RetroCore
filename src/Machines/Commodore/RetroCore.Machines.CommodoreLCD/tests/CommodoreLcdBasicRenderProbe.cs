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
    /// Diagnostic: boots straight into BASIC via <see cref="CommodoreLcdMachine.BootToApp"/> and dumps
    /// the live 80x16 character screen (using the live scroll registers) to inspect what BASIC renders.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdBasicRenderProbe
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
        [Explicit("Diagnostic — dump the BASIC screen after BootToApp.")]
        public void Probe_BasicScreen()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.BootToApp(CommodoreLcdApp.Basic);
            machine.Run(30_000_000);

            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nlive scrollX={machine.Lcd.ScrollX} scrollY={machine.Lcd.ScrollY} mode=${machine.Lcd.ModeRegister:X2} size=${machine.Lcd.SizeRegister:X2} scanBase={scanBase}\n");
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch;
                    if (c == 0x20) ch = ' ';
                    else if (c >= 0x01 && c <= 0x1A) ch = (char)('A' + c - 1);
                    else if (c >= 0x30 && c <= 0x3F) ch = (char)c;
                    else ch = (c >= 32 && c < 127) ? (char)c : '.';
                    line.Append(ch);
                }
                sb.Append($"r{row,2}|{line.ToString().TrimEnd()}\n");
            }

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
