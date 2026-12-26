//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.IBM3705.Tests
{
    /// <summary>How many instructions a second the core runs.</summary>
    [TestFixture]
    [Category("Performance")]
    public sealed class Ibm3705PerfTests
    {
        private const int Instructions = 2_000_000;

        private const double Floor = 1_000_000.0;

        /// <summary>A branch to itself, and a mix of loads, arithmetic, stores and branches, at level 5 and with keys at level 4.</summary>
        [TestCase("BranchToSelf", false)]
        [TestCase("InstructionMix", true)]
        public void Instruction_rate(string name, bool mix)
        {
            Ibm3705TestFixture f = Ibm3705TestFixture.Create(mix ? 4 : 5);
            if (mix)
            {
                f.Set(4, 0x2000);
                f.State.ProtectionEnabled = true;

                // L 3,8(4); ARI 3(1),1; ST 3,8(4); IC 5(1),4(4); NRI 5(1),X'0F'; LR 6,3; CRI 5(1),0; B back.
                f.Load(0x1000, 0x430A, 0x9301, 0x438A, 0x4D04, 0xE50F, 0x3688, 0xB500, 0xA811);
            }
            else
            {
                f.Load(0x1000, 0xA803);
            }

            string packageRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", ".."));
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: "RetroCore.CPU.IBM3705",
                cpuLevel: "IBM3705-II",
                benchmarkName: name,
                perfFolder: PerfRecorder.ResolvePerfFolder(packageRoot),
                executeOne: () => f.Cpu.ExecuteOne(),
                instructionCount: Instructions);
            TestContext.Out.WriteLine(name + ": " + outcome.Result.InstructionsPerSecond.ToString("N0") + " instructions/second, " + outcome.Outcome);
            Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(Floor));
            Assert.That(f.State.Requests7E, Is.Zero);
        }
    }
}
