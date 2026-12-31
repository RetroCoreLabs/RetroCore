//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.MC68K.Tests
{
    [TestFixture]
    public class MC68KCpuOptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal | CpuTimings.Accurate, options => new MC68KCpu(new MockSystemBus(), CpuLevel.M68000, 0, options));
        }

        [Test]
        public void ALaterProcessor_HasNoAccurateTiming()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal, options => new MC68KCpu(new MockSystemBus(), CpuLevel.M68040, 0, options));
        }

        [Test]
        public void AProcessorCard_KeepsTheOptions_AndBringsItsOwnTimings()
        {
            CpuOptions accurate = new CpuOptions { Timing = CpuTiming.Accurate };
            MC68KCpu cpu = new MC68KCpu(new MockSystemBus(), CpuLevel.M68020, 0, accurate);
            cpu.AttachAccessClock(new SilentClock());
            Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Accurate));

            cpu.Replace(CpuLevel.M68030);
            Assert.That(cpu.Options, Is.SameAs(accurate));
            Assert.That(cpu.PrepareToRun, Throws.InvalidOperationException, "the clock of the old processor is gone");

            cpu.AttachAccessClock(new SilentClock());
            Assert.That(cpu.PrepareToRun, Throws.Nothing);

            cpu.Replace(CpuLevel.M68060);
            Assert.That(() => cpu.Use(accurate), Throws.TypeOf<NotSupportedException>());
        }

        private sealed class SilentClock : ICpuAccessClock
        {
            public int BeforeAccess(int clocks, uint address, bool isWrite) => 0;

            public void AfterInstruction(int clocks)
            {
            }
        }
    }
}
