//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base.Perf;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Speed of the whole machine: the processor with the ULA, the loudspeaker and the other chips getting their
    /// T-states, as it runs for a user. Each step of the measurement is 1000 instructions through
    /// <see cref="ZXSpectrumMachine.Run"/>; the results go to <c>perf/perf-history.jsonl</c>.
    /// </summary>
    /// <remarks>
    /// Three programs: a loop in memory the ULA does not share, the same loop in memory it shares (every fetch asks
    /// the ULA, and is held while the picture is drawn), and a loop that stores into the picture (the chips are
    /// brought up to the processor before every store). The speed is given in T-states a second as well as in
    /// instructions, because an instruction that is held takes more T-states, and the chips are stepped for each one.
    /// The floor is half the speed of a real Spectrum, whose clock gives 3 500 000 T-states a second (3 546 900 on
    /// the 128K): a build without optimisation on a busy host still passes it, and a machine that is slower than
    /// that is broken.
    /// </remarks>
    [TestFixture, Category("Performance")]
    public class ZXSpectrumRunPerfTests
    {
        private const string Package = "RetroCore.Machines.ZXSpectrum";
        private const int InstructionsPerStep = 1000;
        private const int Steps = 2000;
        private const int WarmupSteps = 300;
        private const double FloorTStates = 1_750_000.0;

        /// <summary>
        /// JR to itself at $8000: 12 T-states, nothing for the ULA to hold.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="level">
        /// Name of the model in the history.
        /// </param>
        [TestCase("48k", "Spectrum48K")]
        [TestCase("128k", "Spectrum128K")]
        public void Perf_Run_LoopInFreeMemory(string model, string level)
        {
            ZXSpectrumMachine machine = Start(model, 0x8000, 0x18, 0xFE);
            Measure(machine, level, "RunLoopInFreeMemory");
        }

        /// <summary>
        /// JR to itself at $6000: every fetch, read and inside T-state has an address the ULA shares.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="level">
        /// Name of the model in the history.
        /// </param>
        [TestCase("48k", "Spectrum48K")]
        [TestCase("128k", "Spectrum128K")]
        public void Perf_Run_LoopInContendedMemory(string model, string level)
        {
            ZXSpectrumMachine machine = Start(model, 0x6000, 0x18, 0xFE);
            Measure(machine, level, "RunLoopInContendedMemory");
        }

        /// <summary>
        /// LD (HL),A / INC L / JR at $8000 with HL in the picture: a store into shared memory in every round.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="level">
        /// Name of the model in the history.
        /// </param>
        [TestCase("48k", "Spectrum48K")]
        [TestCase("128k", "Spectrum128K")]
        public void Perf_Run_StoresIntoThePicture(string model, string level)
        {
            ZXSpectrumMachine machine = Start(model, 0x8000, 0x77, 0x2C, 0x18, 0xFC);
            machine.Z80.Registers.H = 0x40;
            machine.Z80.Registers.L = 0x00;
            Measure(machine, level, "RunStoresIntoThePicture");
        }

        private static ZXSpectrumMachine Start(string model, ushort at, params byte[] program)
        {
            ZXSpectrumMachine machine = new ZXSpectrumMachine(model);
            machine.Reset();
            for (int n = 0; n < program.Length; n++) machine.Bus.WriteMemory((uint)(at + n), program[n]);
            machine.Z80.Registers.PC = at;
            machine.Z80.TurboMode = true;   // no waiting for the real clock: the speed of the host is measured
            return machine;
        }

        private static void Measure(ZXSpectrumMachine machine, string level, string benchmark)
        {
            string testDir = TestContext.CurrentContext.TestDirectory;
            string packageRoot = Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", ".."));
            string perfFolder = PerfRecorder.ResolvePerfFolder(packageRoot);

            long steps = 0;
            long before = machine.Z80.TotalCycles;
            PerfRunOutcome outcome = PerfHarness.RunAndRecord(
                cpuPackage: Package,
                cpuLevel: level,
                benchmarkName: benchmark,
                perfFolder: perfFolder,
                executeOne: () =>
                {
                    machine.Run(InstructionsPerStep);
                    steps++;
                },
                instructionCount: Steps,
                warmupIterations: WarmupSteps);

            double tStatesPerStep = (machine.Z80.TotalCycles - before) / (double)steps;
            double instructions = outcome.MiddlePerSecond * InstructionsPerStep;
            double tStates = outcome.MiddlePerSecond * tStatesPerStep;
            TestContext.Out.WriteLine(
                $"[ZX Spectrum perf] {level} {benchmark}: {instructions:F0} instr/sec, {tStates:F0} T-states/sec, "
                + $"{tStatesPerStep / InstructionsPerStep:F2} T-states to an instruction");
            Assert.That(tStates, Is.GreaterThan(FloorTStates), "half the speed of a real ZX Spectrum");
        }
    }
}
