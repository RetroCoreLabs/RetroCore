//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// Diagnostic: boots, types a string through the keyboard scan path, and dumps the visible screen
    /// so we can see what the KERNAL echoed.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdKeyboardEchoDiagnostic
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
        [Explicit("Diagnostic — prints the screen after typing, not a pass/fail gate.")]
        public void Type_DumpsEcho()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(8_000_000); // cold-init → "PRESS ANY KEY TO CONTINUE"

            // Dismiss the prompt, then type a BASIC line.
            PressKey(machine, HostKey.Space);
            machine.Run(8_000_000);
            foreach (char c in "PRINT 2+3\r")
                machine.Keyboard.QueueChar(c);
            for (int i = 0; i < 80 && machine.Keyboard.QueuedCount > 0; i++)
                machine.Run(300_000);
            machine.Run(4_000_000);

            byte[] ram = machine.Mmu.Ram;
            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nqueuedRemaining={machine.Keyboard.QueuedCount} scanBase={scanBase}");
            sb.Append($" slPulses={machine.Keyboard.DbgSlPulses}\n");
            for (int row = 0; row < 8; row++)
            {
                sb.Append($"row{row}: \"");
                for (int col = 0; col < 80; col++)
                {
                    byte c = (byte)(ram[(scanBase + row * 128 + col) & (ram.Length - 1)] & 0x7F);
                    char ch = c == 0x20 ? ' ' : (c >= 1 && c <= 26) ? (char)('@' + c) : (c >= 0x30 && c < 0x7F) ? (char)c : '.';
                    sb.Append(ch);
                }
                sb.Append("\"\n");
            }
            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }

        // Hold a physical key down across several keyboard scans, then release.
        private static void PressKey(CommodoreLcdMachine machine, HostKey key)
        {
            machine.Keyboard.KeyDown(key);
            machine.Run(1_000_000);
            machine.Keyboard.KeyUp(key);
            machine.Run(500_000);
        }
    }
}
