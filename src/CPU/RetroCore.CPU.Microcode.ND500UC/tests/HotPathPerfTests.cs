//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using RetroCore.CPU.Base.Perf;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// How many microwords and how many ND-500 instructions a second the engine runs, in four small loops.
    /// </summary>
    /// <remarks>
    /// The results go to <c>perf/perf-history.jsonl</c> of the package, two lines for each loop: the instructions, and the microwords under
    /// the same name with "Microwords" after it. Only a Release build is recorded.
    /// </remarks>
    [TestFixture]
    [Category("Performance")]
    [NonParallelizable]
    public sealed class HotPathPerfTests
    {
        private const uint Program = 0x5000;
        private const uint Routine = 0x5100;
        private const uint Local = 0x2000;
        private const int DispatchEntry = 0x12FF;           // 011377B: DP := P, PRF,START, JMPMAP
        private const int Microwords = 1_000_000;
        private const int Rounds = 5;

        // The processor time of a thread comes in steps of 1/64 second, so it needs a long run to say anything.
        private const int LongRun = 8_000_000;
        private const int LongRounds = 3;

        // Each loop ends with GO:B back to its start. The displacement counts from the GO.
        private static readonly byte[] s_registers =
        [
            0x0C, 0x05,                                     // W1 := 5
            0x54, 0xD0,                                     // W1 + R1
            0x0D, 0x07,                                     // W2 := 7
            0x54, 0xD1,                                     // W1 + R2
            0xC0, 0xF8,                                     // GO to the start
        ];

        private static readonly byte[] s_memory =
        [
            0x0C, 0x42,                                     // W1 := B.8
            0x54, 0x43,                                     // W1 + B.12
            0x20, 0x44,                                     // W1 =: B.16
            0x0D, 0xC1, 0x40,                               // W2 := B.64
            0xC0, 0xF7,                                     // GO to the start
        ];

        private static readonly byte[] s_calls =
        [
            0xC3, 0x00, 0x00, 0x51, 0x00, 0x00,             // CALL the routine, no arguments
            0xC0, 0xFA,                                     // GO to the start
        ];

        private static readonly byte[] s_floats =
        [
            0x10, 0x42,                                     // F1 := B.8
            0x70, 0x43,                                     // F1 * B.12
            0x58, 0x43,                                     // F1 + B.12
            0x7C, 0x43,                                     // F1 / B.12
            0x24, 0x44,                                     // F1 =: B.16
            0xC0, 0xF6,                                     // GO to the start
        ];

        private static readonly byte[] s_routine = [0x9C, 0x0C, 0x07, 0x82];    // ENTD, W1 := 7, RETD

        /// <summary>
        /// An engine that has run the loop for a while, so that everything is compiled and every page and table is in use.
        /// </summary>
        /// <param name="loop">
        /// The name of the loop.
        /// </param>
        /// <returns>
        /// The engine.
        /// </returns>
        private static CpuND500UC Started(string loop)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Run(200);                                   // to IDLE
            ArrayMicroMemory memory = new ArrayMicroMemory(64 * 1024);
            byte[] code = loop switch
            {
                "Registers" => s_registers,
                "Memory" => s_memory,
                "Calls" => s_calls,
                "Floats" => s_floats,
                _ => throw new ArgumentException(loop, nameof(loop)),
            };
            code.CopyTo(memory.Bytes, (int)Program);
            s_routine.CopyTo(memory.Bytes, (int)Routine);
            memory.Write(Local + 8, 4, 0x40400000);         // 1.0
            memory.Write(Local + 12, 4, 0x40C00000);        // 3.0
            cpu.Memory = memory;
            cpu.Regs.P = Program;
            cpu.Regs.B = Local;
            cpu.State.Mpc = DispatchEntry;
            cpu.Run(Microwords / 4);
            return cpu;
        }

        /// <summary>
        /// Measures a loop and records it.
        /// </summary>
        /// <param name="loop">
        /// The name of the loop.
        /// </param>
        [TestCase("Registers")]
        [TestCase("Memory")]
        [TestCase("Calls")]
        [TestCase("Floats")]
        public void Speed(string loop)
        {
            CpuND500UC cpu = Started(loop);
            TimeSpan best = TimeSpan.MaxValue;
            long before = cpu.Prefetch.InstructionsCompleted;
            long words = cpu.TickCount;
            for (int round = 0; round < Rounds; round++)
            {
                PerfHarness.MeasureWork(() => cpu.Run(Microwords), Microwords, out TimeSpan wall);
                if (wall < best)
                {
                    best = wall;
                }
            }

            words = cpu.TickCount - words;
            double share = (double)(cpu.Prefetch.InstructionsCompleted - before) / words;
            double byProcessorTime = ByProcessorTime(cpu);
            Assert.That(cpu.Regs.S2, Is.Zero, "no trap came");
            Assert.That(share, Is.GreaterThan(0.05), "the loop runs");

            int instructions = (int)(Microwords * share);
            TestContext.Out.WriteLine($"{loop}: {Microwords / best.TotalSeconds:N0} microwords/s, {instructions / best.TotalSeconds:N0} instructions/s, "
                + $"{1 / share:F2} microwords for each; by processor time {byProcessorTime:N0} microwords/s, {1e9 / byProcessorTime:F1} ns for each");
            Record(loop, instructions, best);
            Record(loop + "Microwords", Microwords, best);
        }

        /// <summary>
        /// The speed of the idle loop of the microprogram (011014B to 011021B): microwords alone, with no instruction and no memory.
        /// </summary>
        [Test]
        public void SpeedOfTheIdleLoop()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            cpu.Run(Microwords / 4);
            TimeSpan best = TimeSpan.MaxValue;
            for (int round = 0; round < Rounds; round++)
            {
                PerfHarness.MeasureWork(() => cpu.Run(Microwords), Microwords, out TimeSpan wall);
                if (wall < best)
                {
                    best = wall;
                }
            }

            double byProcessorTime = ByProcessorTime(cpu);
            Assert.That(cpu.State.Mpc, Is.InRange(0x120C, 0x1211), "still in the idle loop");
            TestContext.Out.WriteLine($"Idle: {Microwords / best.TotalSeconds:N0} microwords/s; by processor time {byProcessorTime:N0} microwords/s, "
                + $"{1e9 / byProcessorTime:F1} ns for each");
            Record("IdleMicrowords", Microwords, best);
        }

        // The wall clock moves with everything else the computer does. The processor time of the thread moves much less, so that is the
        // number to compare two versions by. The best round is kept. A Debug build gives 0.
        private static double ByProcessorTime(CpuND500UC cpu)
        {
            double best = 0;
#if !DEBUG
            for (int round = 0; round < LongRounds; round++)
            {
                double perSecond = PerfHarness.MeasureWork(() => cpu.Run(LongRun), LongRun, out _);
                if (perSecond > best)
                {
                    best = perSecond;
                }
            }
#else
            _ = cpu;
#endif
            return best;
        }

        private static void Record(string name, int count, TimeSpan time)
        {
#if DEBUG
            TestContext.Out.WriteLine($"{name}: a Debug build, not recorded");
#else
            PerfResult result = PerfRecorder.BuildResult("RetroCore.CPU.Microcode.ND500UC", "CONT-STORE-10611", name, count, time);
            string folder = PerfRecorder.ResolvePerfFolder(Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..")));
            PerfRecorder.Record(result, folder, PerfRecorder.DefaultRegressionTolerance, out PerfOutcome outcome);
            TestContext.Out.WriteLine($"{name}: {outcome}");
#endif
        }

        /// <summary>
        /// The engine runs on when more microwords have run than a 32-bit number counts. That takes about a quarter of an hour.
        /// </summary>
        [Test]
        public void RunsPastTwoToTheThirtyFirstMicrowords()
        {
            CpuND500UC cpu = Started("Calls");
            FieldInfo field = typeof(CpuND500UC).GetField("_csRingCount", BindingFlags.NonPublic | BindingFlags.Instance)!;
            field.SetValue(cpu, Convert.ChangeType(int.MaxValue - 5, field.FieldType));
            cpu.Run(2000);
            ushort[] last = cpu.CsRing();
            Assert.That(last, Has.Length.EqualTo(512));
            Assert.That(last, Has.Some.EqualTo(0x4E6), "the CALL is among the last words");
        }

        /// <summary>
        /// The trace of P keeps the last changes, oldest first, each from where the one before it went.
        /// </summary>
        [Test]
        public void TheTraceOfP_IsInOrder()
        {
            CpuND500UC cpu = Started("Calls");
            Assert.That(cpu.PChanges, Has.Count.EqualTo(400));
            string to = "";
            for (int i = 0; i < cpu.PChanges.Count; i++)
            {
                string row = cpu.PChanges[i];
                Assert.That(row, Does.Match("^P 0x[0-9A-F]{8} -> 0x[0-9A-F]{8} \\(seen entering CS [0-7]+B\\)$"));
                if (i != 0)
                {
                    Assert.That(row.Substring(4, 8), Is.EqualTo(to), "row " + i);
                }

                to = row.Substring(18, 8);
            }
        }

        /// <summary>
        /// A million microwords make nothing on the heap.
        /// </summary>
        /// <param name="loop">
        /// The name of the loop.
        /// </param>
        [TestCase("Registers")]
        [TestCase("Memory")]
        [TestCase("Calls")]
        [TestCase("Floats")]
        public void NothingIsAllocated(string loop)
        {
            CpuND500UC cpu = Started(loop);
            long before = GC.GetAllocatedBytesForCurrentThread();
            cpu.Run(Microwords);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(bytes, Is.Zero, "bytes in a million microwords");
        }
    }
}
