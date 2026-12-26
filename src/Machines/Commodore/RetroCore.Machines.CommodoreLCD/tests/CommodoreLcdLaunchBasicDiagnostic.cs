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
    /// Diagnostic: boots, dumps the full 16-row screen, then tries the monitor "X" (exit) command and
    /// typing "BASIC" to see whether an app menu / the BASIC interpreter can be reached.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdLaunchBasicDiagnostic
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
        [Explicit("Diagnostic — full screen + attempt to launch BASIC.")]
        public void TryLaunchBasic()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(8_000_000);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            DumpScreen(machine, sb, "after boot (16 rows)");

            // Type "X" + RETURN — the monitor Exit command.
            Type(machine, "X\r");
            DumpScreen(machine, sb, "after X<RETURN>");

            // Then try launching BASIC by name.
            Type(machine, "BASIC\r");
            DumpScreen(machine, sb, "after BASIC<RETURN>");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }

        private static void Type(CommodoreLcdMachine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
                machine.Keyboard.QueueChar(text[i]);
            for (int i = 0; i < 120 && machine.Keyboard.QueuedCount > 0; i++)
                machine.Run(300_000);
            machine.Run(3_000_000);
        }

        private static void DumpScreen(CommodoreLcdMachine machine, System.Text.StringBuilder sb, string title)
        {
            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            sb.Append($"\n=== {title} (scanBase={scanBase}) ===\n");
            for (int row = 0; row < 16; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    line.Append(c >= 32 && c < 127 ? (char)c : ' ');
                }
                sb.Append($"r{row,2}|{line.ToString().TrimEnd()}\n");
            }
        }
    }
}
