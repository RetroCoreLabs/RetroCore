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
    /// End-to-end test: a CPU0 timer limit-reached on the SLAVIO timer must
    /// drive the SPARC CPU's pending IPL to 14 via the interrupt controller.
    /// Validates the full chain: SlavioTimer.OnCpuTimerIrq -> SlavioIntCtl.SetTimerIrq
    /// -> SlavioIntCtl.OnIplChanged -> SPARCCpu.RaiseInterrupt.
    /// </summary>
    [TestFixture]
    public class Sun4mTimerWiringTests
    {
        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Construct_AllocatesTimer(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            Assert.That(machine.Timer, Is.Not.Null);
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void Tick_LimitReached_DrivesSparcIplTo14(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);

            // Unmask the SLAVIO master + drop MASTER_DISABLE so the timer
            // IPL-14 can propagate to the CPU.
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u);

            // Program CPU0 timer with a small limit and start it.
            machine.Timer.WriteChannelRegister(channel: 1, offset: 0, value: 0x1000u);
            machine.Timer.WriteChannelRegister(channel: 1, offset: 12, value: 1u);

            // Tick enough periods to reach the limit.
            machine.Timer.Tick(nanoseconds: 0x2000 * 500);

            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(14),
                "SLAVIO CPU0 timer limit-reached must drive the SPARC CPU's pending IPL to 14");
        }

        [TestCase("openbios")]
        [TestCase("ss10")]
        public void ReadLimit_AfterFire_ClearsCpuPendingIpl(string configId)
        {
            Sun4mMachine machine = new Sun4mMachine(configId);
            machine.InterruptController.WriteMasterRegister(offset: 8, value: 0x80000000u);
            machine.Timer.WriteChannelRegister(channel: 1, offset: 0, value: 0x1000u);
            machine.Timer.WriteChannelRegister(channel: 1, offset: 12, value: 1u);
            machine.Timer.Tick(nanoseconds: 0x2000 * 500);
            Assume.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(14));

            // OS acks the timer interrupt by reading the LIMIT register.
            machine.Timer.ReadChannelRegister(channel: 1, offset: 0);

            Assert.That(machine.InterruptLevelAfterThreeClocks(), Is.EqualTo(0),
                "LIMIT-register read must lower the timer IRQ and drop the CPU's pending IPL");
        }
    }
}
