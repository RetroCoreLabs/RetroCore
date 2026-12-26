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
    /// Diagnostic: runs to the V1541 format ($87C5), then traces the main-loop app dispatch (L843F)
    /// to see which app the KERNAL selects and why it lands in the monitor instead of a menu/BASIC.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdPostFormatTrace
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

        private static byte P(CommodoreLcdMachine m, uint a) => m.Mmu.Ram[a & ((uint)m.Mmu.Ram.Length - 1)];

        [Test]
        [Explicit("Diagnostic — traces the post-format app dispatch.")]
        public void TracePostFormatDispatch()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            int steps = 0;
            while (steps++ < 2_000_000 && machine.Cpu65C02.Registers.PC != 0x87C5)
                machine.Run(1);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append($"\nreached format at step {steps}\n");

            // Trace forward, logging JSR/JMP/BRK control flow and $0200/$0202 (app-dispatch state),
            // until we settle (PC stops advancing into new territory) or hit the monitor.
            uint lastLogged = 0;
            for (int i = 0; i < 4000; i++)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                string dis = machine.Cpu65C02.Disassembler.DisassembleSingleInstruction(pc);
                // Log only control-flow + the dispatch region, to keep it readable.
                bool interesting = dis.StartsWith("JSR") || dis.StartsWith("JMP") || dis.StartsWith("BRK")
                    || (pc >= 0x843F && pc <= 0x84FF) || (pc >= 0x8067 && pc <= 0x80C0);
                if (interesting && pc != lastLogged)
                {
                    sb.Append($"  ${pc:X4}: {dis}  [$0200=${P(machine, 0x0200):X2} $0202=${P(machine, 0x0202):X2}]\n");
                    lastLogged = pc;
                }
                machine.Run(1);
            }
            sb.Append($"settled at PC=${machine.Cpu65C02.Registers.PC:X4}\n");

            TestContext.Progress.WriteLine(sb.ToString());
            Assert.Pass(sb.ToString());
        }
    }
}
