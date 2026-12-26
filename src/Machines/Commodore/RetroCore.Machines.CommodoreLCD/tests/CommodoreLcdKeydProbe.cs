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
    /// Diagnostic: at the "PRESS ANY KEY TO CONTINUE" blocking read, press a normal key and check
    /// whether the KEYD ring-buffer write pointer ($03F7) advances (a key was decoded + buffered) and
    /// whether the CPU leaves the blocking-read loop.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdKeydProbe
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
        [Explicit("Diagnostic — reports KEYD buffer + PC on a key press.")]
        public void PressKey_ReportsKeydBufferAndPc()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(8_000_000);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nbefore: PC=${machine.Cpu65C02.Registers.PC:X4} $03F6=${Peek(machine, 0x03F6):X2} $03F7=${Peek(machine, 0x03F7):X2} $03F8=${Peek(machine, 0x03F8):X2} F4=${Peek(machine, 0x00F4):X2}\n");

            machine.Keyboard.KeyDown(HostKey.A);
            sb.Append($"after KeyDown(A): PeekKey(1,2)={machine.Keyboard.PeekKey(1, 2)} PeekKeyboardRow(2)=${machine.Keyboard.PeekKeyboardRow(2):X2}\n");
            for (int i = 0; i < 12; i++)
            {
                machine.Run(250_000);
                sb.Append($"  hold[{i}] live PeekRow2=${machine.Keyboard.PeekKeyboardRow(2):X2} | fullScanLatch=${machine.Keyboard.DbgFullScanKeyShift:X4}\n");
            }
            machine.Keyboard.KeyUp(HostKey.A);
            machine.Run(3_000_000);
            sb.Append($"after: PC=${machine.Cpu65C02.Registers.PC:X4} $03F7=${Peek(machine, 0x03F7):X2} $03F8=${Peek(machine, 0x03F8):X2}\n");
            sb.Append($"gates: $03FA=${Peek(machine, 0x03FA):X2} $00F4=${Peek(machine, 0x00F4):X2} $00AC=${Peek(machine, 0x00AC):X2} $00AB=${Peek(machine, 0x00AB):X2} $03F9=${Peek(machine, 0x03F9):X2}\n");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
