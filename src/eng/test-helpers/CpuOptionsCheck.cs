//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for every CPU package. A test project takes it in with a Compile line in its project file.

#nullable enable

using System;
using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Makes a CPU.
    /// </summary>
    /// <param name="options">
    /// The options for its constructor.
    /// </param>
    /// <returns>
    /// The new CPU.
    /// </returns>
    internal delegate CpuBase CpuWithOptions(CpuOptions? options);

    /// <summary>
    /// Checks that a CPU without a JIT treats its options as every other CPU does.
    /// </summary>
    internal static class CpuOptionsCheck
    {
        private static readonly CpuTiming[] s_timings = { CpuTiming.Accurate, CpuTiming.Normal, CpuTiming.Fast };

        /// <summary>
        /// Tries every option in the constructor and in <see cref="CpuBase.Use(CpuOptions)"/>.
        /// </summary>
        /// <param name="has">
        /// The ways of counting clocks the CPU has.
        /// </param>
        /// <param name="make">
        /// Makes the CPU; it must hand the options on to the constructor.
        /// </param>
        public static void FollowTheRule(CpuTimings has, CpuWithOptions make)
        {
            CpuBase cpu = make(null);
            CpuTiming usual = (has & CpuTimings.Normal) != 0 ? CpuTiming.Normal : CpuTiming.Fast;
            Assert.That(cpu.Options, Is.SameAs(CpuOptions.Default));
            Assert.That(cpu.RunsAs, Is.EqualTo(new CpuRunsAs(usual, CpuJitState.Off, string.Empty)));

            for (int i = 0; i < s_timings.Length; i++)
            {
                CpuOptions wanted = new CpuOptions { Timing = s_timings[i] };
                if ((has & Flag(s_timings[i])) != 0)
                {
                    Assert.That(make(wanted).Options, Is.SameAs(wanted));
                    cpu.Use(wanted);
                    Assert.That(cpu.RunsAs.Timing, Is.EqualTo(s_timings[i]));
                    continue;
                }
                Assert.That(() => make(wanted), Throws.TypeOf<NotSupportedException>(), s_timings[i].ToString());
                Assert.That(() => cpu.Use(wanted), Throws.TypeOf<NotSupportedException>(), s_timings[i].ToString());
            }

            // Only the speed would change, so it runs, and says what is missing.
            CpuBase withoutJit = make(new CpuOptions { Jit = CpuJit.On });
            Assert.That(withoutJit.RunsAs, Is.EqualTo(new CpuRunsAs(usual, CpuJitState.Off, "This processor has no JIT.")));
            Assert.That(withoutJit.CanRunAhead, Is.False);
            Assert.That(withoutJit.RunAhead(1000), Is.Zero);
        }

        private static CpuTimings Flag(CpuTiming timing)
        {
            return timing == CpuTiming.Accurate ? CpuTimings.Accurate : timing == CpuTiming.Normal ? CpuTimings.Normal : CpuTimings.Fast;
        }
    }
}
