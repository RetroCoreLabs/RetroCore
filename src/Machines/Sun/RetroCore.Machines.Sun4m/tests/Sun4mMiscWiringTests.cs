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
    /// End-to-end wiring tests for the SLAVIO misc chip on Sun-4m. Verifies
    /// the chip is allocated and the power-fail IRQ chain reaches the SPARC
    /// CPU via SlavioIntCtl IRQ source 30 (IPL 15 NMI).
    /// </summary>
    [TestFixture]
    public class Sun4mMiscWiringTests
    {
        [Test]
        public void Construct_AllocatesMisc()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            Assert.That(machine.Misc, Is.Not.Null);
        }

        [Test]
        public void PowerFail_WithPwrIntEn_DrivesSparcNmi()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u);

            machine.Misc.WriteCfg(0x08);     // PWRINTEN
            machine.Misc.SetPowerFail(true);

            Assert.That(machine.Sparc.PendingInterruptLevel, Is.EqualTo(15),
                "Power-fail with PWRINTEN must reach the SPARC CPU as NMI (IPL 15) via IntCtl IRQ 30");
        }

        [Test]
        public void Aux2PwrIntClr_DropsCpuPendingIpl()
        {
            Sun4mMachine machine = new Sun4mMachine("ss5");
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u);
            machine.Misc.WriteCfg(0x08);
            machine.Misc.SetPowerFail(true);
            Assume.That(machine.Sparc.PendingInterruptLevel, Is.EqualTo(15));

            // OS acks via AUX2 PWRINTCLR.
            machine.Misc.WriteAux2(0x02);

            Assert.That(machine.Sparc.PendingInterruptLevel, Is.EqualTo(0));
        }
    }
}
