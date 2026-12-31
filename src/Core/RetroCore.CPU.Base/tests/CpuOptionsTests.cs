//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Common;

namespace RetroCore.CPU.Base.Tests
{
    // The choice every CPU package has in the same form: CpuOptions in the constructor, Use later, RunsAs for the answer.
    [TestFixture]
    public class CpuOptionsTests
    {
        // Only ISystemBus is missing here: nothing in these tests reads memory.
        private sealed class ChoosyCpu : CpuBase
        {
            public ChoosyCpu(CpuTimings timings, CpuOptions? options = null)
                : base(null!, timings, options)
            {
            }

            public bool GivenAClock { get; set; }

            public CpuJitState Jit { get; set; }

            public int Changes { get; private set; }

            protected override bool HasAccessClock => GivenAClock;

            protected override CpuJitState JitState => Jit;

            protected override void OnOptionsChanged() => Changes++;
        }

        [Test]
        public void WithoutOptions_EverythingIsAutomatic()
        {
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Normal | CpuTimings.Accurate);

            Assert.That(cpu.Options, Is.EqualTo(new CpuOptions { Timing = CpuTiming.Automatic, Jit = CpuJit.Automatic }));
            Assert.That(cpu.RunsAs, Is.EqualTo(new CpuRunsAs(CpuTiming.Normal, CpuJitState.Off, string.Empty)));
            Assert.That(cpu.CanRunAhead, Is.False);
            Assert.That(cpu.RunAhead(100), Is.Zero);
        }

        [TestCase(CpuTimings.Fast, CpuTiming.Fast)]
        [TestCase(CpuTimings.Normal | CpuTimings.Fast, CpuTiming.Normal)]
        public void AutomaticTiming_IsTheTableWhenThereIsOne(CpuTimings has, CpuTiming expected)
        {
            Assert.That(new ChoosyCpu(has).RunsAs.Timing, Is.EqualTo(expected));
        }

        [Test]
        public void TheTimingAskedFor_IsUsed()
        {
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Normal | CpuTimings.Fast, new CpuOptions { Timing = CpuTiming.Fast });

            Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Fast));
        }

        [TestCase(CpuTiming.Accurate)]
        [TestCase(CpuTiming.Fast)]
        [TestCase((CpuTiming)99)]
        public void ATimingItDoesNotHave_IsAnError_AndTheOldOptionsStay(CpuTiming wanted)
        {
            CpuOptions options = new CpuOptions { Timing = wanted };
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Normal);

            Assert.That(() => new ChoosyCpu(CpuTimings.Normal, options), Throws.TypeOf<NotSupportedException>());
            Assert.That(() => cpu.Use(options), Throws.TypeOf<NotSupportedException>().With.Message.Contains("Normal"));
            Assert.That(cpu.Options, Is.SameAs(CpuOptions.Default));
            Assert.That(cpu.Changes, Is.Zero);
        }

        [Test]
        public void AJitItDoesNotHave_IsNoError_AndRunsAsSaysWhy()
        {
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Normal, new CpuOptions { Jit = CpuJit.On });

            Assert.That(cpu.RunsAs, Is.EqualTo(new CpuRunsAs(CpuTiming.Normal, CpuJitState.Off, "This processor has no JIT.")));
            Assert.That(cpu.PrepareToRun, Throws.Nothing);
        }

        [TestCase(CpuJit.Automatic, CpuJitState.Off)]
        [TestCase(CpuJit.Off, CpuJitState.Off)]
        [TestCase(CpuJit.On, CpuJitState.On)]
        [TestCase(CpuJit.On, CpuJitState.Waiting)]
        public void Why_IsEmpty_WhenNothingAskedForIsMissing(CpuJit asked, CpuJitState now)
        {
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Fast, new CpuOptions { Jit = asked }) { Jit = now };

            Assert.That(cpu.RunsAs, Is.EqualTo(new CpuRunsAs(CpuTiming.Fast, now, string.Empty)));
        }

        [Test]
        public void Use_TakesTheNewOptions_AndTellsTheCpu()
        {
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Normal);

            cpu.Use(cpu.Options with { Jit = CpuJit.On });

            Assert.That(cpu.Options.Jit, Is.EqualTo(CpuJit.On));
            Assert.That(cpu.Changes, Is.EqualTo(1));
            Assert.That(() => cpu.Use(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void AccurateTiming_NeedsTheClockOfTheMachine_AtTheFirstRun()
        {
            ChoosyCpu cpu = new ChoosyCpu(CpuTimings.Normal | CpuTimings.Accurate, new CpuOptions { Timing = CpuTiming.Accurate });
            Assert.That(cpu.PrepareToRun, Throws.InvalidOperationException);

            cpu.GivenAClock = true;

            Assert.That(cpu.PrepareToRun, Throws.Nothing);
            Assert.That(cpu.RunsAs.Timing, Is.EqualTo(CpuTiming.Accurate));
        }
    }
}
