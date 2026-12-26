//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// 80386 cycle-accuracy DELTA report — thin subclass over MooCycleAccuracyBase.
// See that base for the full description and the environment knobs.
//
// NB: the 80386 corpus uses the 32-bit RG32 register layout; the base loads it
// accordingly. The 80386 timing table is currently an approximation seeded from
// the 80286 (the 386 per-opcode timing reference does not map 1:1 to this
// slot model), and the 0x0F two-byte instructions are not yet wired — so the
// 386 deltas are expected to be larger than the 286's. This report makes the
// remaining per-opcode gaps visible.
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Executes the 80386 MOO corpus and reports, per opcode, how far this
    /// core's per-instruction cycle count diverges from the captured silicon
    /// total. A measurement tool for the cycle-accuracy effort, not a gate.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("80386 cycle-accuracy delta report. Needs the SingleStepTests/80386 MOO data set: 941 files, about 0.6 GB, in TestData/Moo80386 in the RetroCore data folder; "
        + "tests/SingleStep/download-testdata.ps1 fetches it. Ask for this test by name.")]
    public class MooCycleAccuracy386 : MooCycleAccuracyBase
    {
        /// <inheritdoc/>
        protected override string CpuFolder => "80386";

        /// <inheritdoc/>
        protected override CpuLevel Level => CpuLevel.Intel80386;

        /// <summary>
        /// Walk the 80386 corpus and emit the per-opcode cycle delta report.
        /// </summary>
        [Test]
        public void Report386CycleDeltas()
        {
            RunReport();
        }
    }
}
