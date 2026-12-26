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
    /// Diagnostic: confirms whether VIA0 (KERNAL "VIA1") Timer-1 fires the 60 Hz IRQ that runs the
    /// keyboard scan (KL_SCNKEY) which fills the KEYD buffer the blocking key-read waits on.
    /// </summary>
    [TestFixture]
    public class CommodoreLcdIrqProbe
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
        [Explicit("Diagnostic — reports VIA0 IRQ + KL_SCNKEY execution.")]
        public void Probe_Via0Timer1Irq_AndScanKey()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();

            long via0IrqAsserts = 0;
            machine.Via0.OnInterruptChanged += asserted => { if (asserted) via0IrqAsserts++; };

            machine.Run(8_000_000); // reach the "PRESS ANY KEY" blocking wait

            // Single-step a window and watch whether PC ever enters the keyboard-scan ISR (KL_SCNKEY,
            // roughly $B4FB-$B5E1) or the VIA T1 IRQ handler (~$FA44).
            long inScanKey = 0;
            long inIrqHandler = 0;
            for (int i = 0; i < 200_000; i++)
            {
                uint pc = machine.Cpu65C02.Registers.PC;
                if (pc >= 0xB4FB && pc <= 0xB5E1) inScanKey++;
                if (pc >= 0xFA44 && pc <= 0xFAA0) inIrqHandler++;
                machine.Run(1);
            }

            // VIA0 timer state.
            byte acr = machine.Via0.PeekByte(0xF80B);
            byte ier = machine.Via0.PeekByte(0xF80E);
            byte ifr = machine.Via0.PeekByte(0xF80D);

            string report = $"via0 IRQ asserts={via0IrqAsserts} inScanKey={inScanKey} inIrqHandler={inIrqHandler} | ACR=${acr:X2} IER=${ier:X2} IFR=${ifr:X2}";
            TestContext.Progress.WriteLine(report);
            Assert.Pass(report);
        }
    }
}
