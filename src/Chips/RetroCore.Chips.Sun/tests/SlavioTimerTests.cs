//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// Tests for the SLAVIO timer. Covers register round-trip, free-run
    /// counter advance, IRQ firing on limit reached, and IRQ clearing on
    /// LIMIT-register read.
    /// </summary>
    [TestFixture]
    public class SlavioTimerTests
    {
        [Test]
        public void Reset_BothChannelsStopped()
        {
            SlavioTimer t = new SlavioTimer();
            t.Cpu0.Running = true;
            t.Cpu0.Limit = 100;
            t.Cpu0.Count = 50;

            t.Reset();

            Assert.That(t.System.Running, Is.True, "System counter free-runs out of reset");
            Assert.That(t.Cpu0.Running, Is.False);
            Assert.That(t.Cpu0.Limit, Is.EqualTo(0u));
            Assert.That(t.Cpu0.Count, Is.EqualTo(0u));
        }

        [Test]
        public void Tick_SystemCounter_FreeRunIncrements()
        {
            SlavioTimer t = new SlavioTimer();
            // System runs out of reset; limit=0 (free-run).
            t.Tick(nanoseconds: 5000);   // 5000 / 500 = 10 periods

            // Each period adds one in bit position 9 (NCR89C105, Counter-Timers),
            // so 10 + 256 = 266 periods read 266 x 0x200.
            t.Tick(nanoseconds: 256 * 500);   // 256 periods
            Assert.That(t.System.Count, Is.EqualTo(266u * 0x200u));
        }

        [Test]
        public void Tick_Cpu0_FiresIrqOnLimitReached()
        {
            SlavioTimer t = new SlavioTimer();
            int irqCalls = 0;
            bool? lastAsserted = null;
            t.OnCpuTimerIrq += a =>
            {
                irqCalls++;
                lastAsserted = a;
            };

            // Program CPU0 with limit (must land on TIMER_COUNT_MASK32 bits).
            // Use limit value with bits 9..31 set so the mask is non-zero.
            // Limit value = 0x1000 (4096) — high enough that count goes
            // through several Tick batches.
            t.WriteChannelRegister(channel: 1, offset: 0, value: 0x1000u);
            t.WriteChannelRegister(channel: 1, offset: 12, value: 1u);   // STATUS = start

            int callsBefore = irqCalls;
            t.Tick(nanoseconds: 0x2000 * 500);                            // 0x2000 periods - exceeds limit

            Assert.That(irqCalls, Is.GreaterThanOrEqualTo(callsBefore + 1),
                "CPU0 timer must fire IRQ when the count reaches the limit");
            Assert.That(lastAsserted, Is.True);
            Assert.That((t.Cpu0.Reached & 0x80000000u) != 0, Is.True,
                "REACHED flag must latch");
        }

        [Test]
        public void ReadLimitRegister_ClearsReachedAndLowersIrq()
        {
            SlavioTimer t = new SlavioTimer();
            int irqAssertCount = 0;
            int irqDeassertCount = 0;
            t.OnCpuTimerIrq += a =>
            {
                if (a) irqAssertCount++;
                else irqDeassertCount++;
            };

            // Force a reached state.
            t.WriteChannelRegister(channel: 1, offset: 0, value: 0x1000u);
            t.WriteChannelRegister(channel: 1, offset: 12, value: 1u);
            t.Tick(nanoseconds: 0x2000 * 500);
            int assertsAfterTick = irqAssertCount;
            int deassertsAfterTick = irqDeassertCount;

            // Read LIMIT — must clear reached + lower IRQ.
            uint v = t.ReadChannelRegister(channel: 1, offset: 0);

            Assert.That((v & 0x80000000u) != 0, Is.True,
                "LIMIT read returns the REACHED bit folded in");
            Assert.That(t.Cpu0.Reached, Is.EqualTo(0u),
                "LIMIT read clears the REACHED flag");
            Assert.That(irqDeassertCount, Is.EqualTo(deassertsAfterTick + 1),
                "LIMIT read must lower the IRQ line");
        }

        [Test]
        public void Tick_FreeRunCpu0_DoesNotFire()
        {
            SlavioTimer t = new SlavioTimer();
            int irqCalls = 0;
            t.OnCpuTimerIrq += _ => irqCalls++;

            // Limit = 0 → free-run, no IRQ ever.
            t.WriteChannelRegister(channel: 1, offset: 12, value: 1u);
            t.Tick(nanoseconds: 0x10_000 * 500);

            Assert.That(irqCalls, Is.EqualTo(0),
                "Free-run channel (limit = 0) must not fire IRQs");
        }

        [Test]
        public void StatusRegister_StartStop_TogglesRunning()
        {
            SlavioTimer t = new SlavioTimer();

            t.WriteChannelRegister(channel: 1, offset: 12, value: 1u);
            Assert.That(t.Cpu0.Running, Is.True);
            Assert.That(t.ReadChannelRegister(channel: 1, offset: 12), Is.EqualTo(1u));

            t.WriteChannelRegister(channel: 1, offset: 12, value: 0u);
            Assert.That(t.Cpu0.Running, Is.False);
        }
    }
}
