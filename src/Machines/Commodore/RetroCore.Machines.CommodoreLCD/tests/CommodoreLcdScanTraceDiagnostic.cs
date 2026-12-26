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
    /// Diagnostic: single-steps the KERNAL across its one keyboard scan and disassembles the window
    /// around the shift-register read, to see how it consumes the scanned bytes.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdScanTraceDiagnostic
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
        [Explicit("Diagnostic — prints an instruction trace of the keyboard scan.")]
        public void TraceScan()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            machine.Run(8_000_000);
            machine.Keyboard.KeyDown(RetroCore.Abstractions.Input.HostKey.A);

            // Single-step and capture the instruction stream while PC is inside KL_SCNKEY ($B4FB-$B5E1),
            // for the first full pass that detects the held key, so we can see where the decode diverges.
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int steps = 0;
            // Step until PC enters the T1 IRQ handler ($FA44), then capture ~120 instructions of its path.
            while (steps++ < 4_000_000 && machine.Cpu65C02.Registers.PC != 0xFA44)
                machine.Run(1);
            sb.Append($"\nentered IRQ handler at step {steps}\n");
            for (int i = 0; i < 130; i++)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                sb.Append($"  ${pc:X4}: {machine.Cpu65C02.Disassembler.DisassembleSingleInstruction(pc)}\n");
                machine.Run(1);
            }

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
