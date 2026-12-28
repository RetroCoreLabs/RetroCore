//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// End-to-end wiring tests for the SLAVIO interrupt controller on the
    /// Sun-4m machine. Verifies that asserting an IRQ source drives the
    /// SPARC CPU's pending IPL via the OnIplChanged event.
    /// </summary>
    [TestFixture]
    public class Sun4mIntCtlWiringTests
    {
        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Construct_AllocatesIntCtl(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assert.That(machine.InterruptController, Is.Not.Null);
            Assert.That(machine.InterruptController.ComputeCurrentIpl(), Is.EqualTo(0),
                "No IRQ pending right after construction (MASTER_DISABLE on)");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void SetIrq_AfterEnable_DrivesSparcPendingIpl(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);

            // Mirror what PROM does: clear Mask All and source 14's mask bit by writing
            // the mask-clear register (offset 8 = idx 2). Reset sets every mask bit
            // (NCR89C105), so a source must be unmasked by name.
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u | (1u << 14));

            // Assert IRQ source 14 (keyboard/mouse SCC -> IPL 12).
            machine.InterruptController.SetIrq(irq: 14, asserted: true);

            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(12),
                "SLAVIO IRQ 14 must drive the SPARC's pending IPL to 12");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void ClearIrq_DropsSparcPendingIplToZero(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u | (1u << 14));

            machine.InterruptController.SetIrq(irq: 14, asserted: true);
            Assume.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(12));

            machine.InterruptController.SetIrq(irq: 14, asserted: false);

            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(0),
                "Clearing the IRQ must drop the SPARC's pending IPL");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Reset_ClearsIntCtlAndCpuPendingIpl(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u | (1u << 14));
            machine.InterruptController.SetIrq(irq: 14, asserted: true);
            Assume.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(12));

            machine.Reset();

            Assert.That(machine.InterruptController.MasterPending, Is.EqualTo(0u));
            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(0));
        }
    }
}
