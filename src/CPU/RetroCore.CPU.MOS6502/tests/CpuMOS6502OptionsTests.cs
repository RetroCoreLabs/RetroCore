//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.MOS6502.Tests
{
    // The options every CPU has, and the two clocks that make the 6502 accurate.
    [TestFixture]
    public class CpuMOS6502OptionsTests
    {
        private static readonly CpuOptions s_accurate = new CpuOptions { Timing = CpuTiming.Accurate };

        private sealed class SilentClock : ICpuAccessClock
        {
            public int BeforeAccess(int clocks, uint address, bool isWrite) => 0;

            public void AfterInstruction(int clocks)
            {
            }
        }

        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu([Values] CpuLevel6502 level)
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal | CpuTimings.Accurate, options => new CpuMOS6502(new TestBus6502(), level, options));
        }

        [Test]
        public void ABusClock_MakesItAccurate()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new TestBus6502(), CpuLevel6502.NMOS, s_accurate);
            Assert.That(cpu.PrepareToRun, Throws.InvalidOperationException);

            cpu.AttachBusClock(new TestBusClock());

            Assert.That(cpu.PrepareToRun, Throws.Nothing);
        }

        [Test]
        public void AnAccessClock_MakesItAccurate_AlsoWhenNobodyAskedForIt()
        {
            CpuMOS6502 cpu = new CpuMOS6502(new TestBus6502(), CpuLevel6502.CMOS_65C02);

            cpu.AttachAccessClock(new SilentClock());
            Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Accurate));

            cpu.AttachAccessClock(null);
            Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Normal));
        }
    }
}
