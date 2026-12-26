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
    /// Diagnostic: the cold-init dispatcher polls <c>$041D</c> for <c>$85</c> (PETSCII F1). Press F1 and
    /// see whether the KERNAL decodes it into <c>$041D</c> and whether the screen then advances.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdF1Probe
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

        private static byte Peek(CommodoreLcdMachine m, uint addr) => m.Mmu.Ram[addr & ((uint)m.Mmu.Ram.Length - 1)];

        [Test]
        [Explicit("Diagnostic — reports $041D after pressing F1.")]
        public void PressF1_ReportsKeyBufferAndScreen()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(8_000_000);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nbefore: $041D=${Peek(machine, 0x041D):X2} $0396=${Peek(machine, 0x0396):X2} $E6=${Peek(machine, 0x00E6):X2}\n");

            // Hold F1 across several scans, sampling $041D.
            machine.Keyboard.KeyDown(HostKey.F1);
            for (int i = 0; i < 10; i++)
            {
                machine.Run(300_000);
                sb.Append($"  hold[{i}] $041D=${Peek(machine, 0x041D):X2}\n");
            }
            machine.Keyboard.KeyUp(HostKey.F1);
            machine.Run(4_000_000);

            int scanBase = (machine.Lcd.ScrollY * 128) + (machine.Lcd.ScrollX & 0x7F);
            sb.Append($"after: $041D=${Peek(machine, 0x041D):X2} PC=${machine.Cpu65C02.Registers.PC:X4}\n");
            byte[] ram = machine.Mmu.Ram;
            for (int row = 0; row < 4; row++)
            {
                sb.Append("  \"");
                for (int col = 0; col < 60; col++)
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
    }
}
