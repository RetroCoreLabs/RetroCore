//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// 80286 cycle-accuracy DELTA report — thin subclass over MooCycleAccuracyBase.
// See that base for the full description and the environment knobs.
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Functional
{
    /// <summary>
    /// Executes the 80286 MOO corpus and reports, per opcode, how far this
    /// core's per-instruction cycle count diverges from the captured silicon
    /// total. A measurement tool for the cycle-accuracy effort, not a gate.
    /// </summary>
    [TestFixture]
    [Category("Functional")]
    [Category("SingleStepTests")]
    [Explicit("80286 cycle-accuracy delta report. Needs the SingleStepTests/80286 MOO data set: 326 files, about 0.3 GB, in TestData/Moo80286 in the RetroCore data folder; "
        + "tests/SingleStep/download-testdata.ps1 fetches it. Ask for this test by name.")]
    public class MooCycleAccuracy286 : MooCycleAccuracyBase
    {
        /// <inheritdoc/>
        protected override string CpuFolder => "80286";

        /// <inheritdoc/>
        protected override CpuLevel Level => CpuLevel.Intel80286;

        /// <summary>
        /// Walk the 80286 corpus and emit the per-opcode cycle delta report.
        /// </summary>
        [Test]
        public void Report286CycleDeltas()
        {
            RunReport();
        }
    }
}
