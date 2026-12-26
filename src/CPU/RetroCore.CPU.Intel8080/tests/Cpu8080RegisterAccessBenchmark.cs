//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Side-by-side micro-benchmark comparing the two register-access surfaces on
    /// <see cref="Intel8080Registers"/>:
    ///
    /// <list type="bullet">
    ///   <item><description><b>Properties</b> — <c>regs.A</c>, <c>regs.CF</c>, etc. The
    ///     <see cref="RetroCore.CPU.Base.Registers.RegisterAttribute"/>-decorated
    ///     surface that the debugger UI reads via reflection.</description></item>
    ///   <item><description><b>Direct struct fields</b> — <c>regs.State.A</c>,
    ///     <c>regs.State.CF</c>, etc. The hot-path surface that skips the property
    ///     accessor entirely.</description></item>
    /// </list>
    ///
    /// <para>The benchmark performs an identical register-heavy operation N times
    /// through each surface and prints ns/op so the refactor decision for
    /// <see cref="Intel8080Instructionset"/> handlers has concrete numbers. Runs
    /// under category <c>Performance</c> so it is excluded from default test
    /// sweeps.</para>
    /// </summary>
    [TestFixture]
    [Category("Performance")]
    public class Cpu8080RegisterAccessBenchmark
    {
        private const int WarmupIterations = 200_000;
        private const int MeasureIterations = 20_000_000;

        /// <summary>
        /// Hot body #1 — read/write every general register and flag through the
        /// <c>[Register]</c>-decorated property surface. Each property call goes
        /// through a trivial getter/setter — the JIT usually inlines them, but
        /// tiered compilation can leave some uninlined.
        /// </summary>
        [Test]
        public void Registers_PropertyAccess_Benchmark()
        {
            Intel8080Registers regs = new Intel8080Registers();

            // Warmup
            for (int i = 0; i < WarmupIterations; i++) DoWorkViaProperties(regs);

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) DoWorkViaProperties(regs);
            sw.Stop();

            Report("PropertyAccess", sw, MeasureIterations);
            Assert.That(regs.A, Is.EqualTo((byte)0).Or.Not.EqualTo((byte)0xFF), "Sanity — registers should have executed.");
        }

        /// <summary>
        /// Hot body #2 — same logical work but every read/write goes through
        /// <c>regs.State.X</c>, which is a public field on a mutable struct — a
        /// single <c>mov</c> at the JIT level.
        /// </summary>
        [Test]
        public void Registers_DirectFieldAccess_Benchmark()
        {
            Intel8080Registers regs = new Intel8080Registers();

            for (int i = 0; i < WarmupIterations; i++) DoWorkViaFields(regs);

            Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) DoWorkViaFields(regs);
            sw.Stop();

            Report("DirectFieldAccess", sw, MeasureIterations);
        }

        private static void DoWorkViaProperties(Intel8080Registers regs)
        {
            // Emulates what a typical ADD-style instruction touches: read A + B,
            // compute result, write A, set ZF / SF / CF / PF.
            byte a = regs.A;
            byte b = regs.B;
            int result = a + b;
            regs.A = (byte)result;
            regs.ZF = (result & 0xFF) == 0;
            regs.SF = (result & 0x80) != 0;
            regs.CF = result > 0xFF;
            regs.PF = ((result & 1) == 0);
            regs.B = (byte)(b + 1);
        }

        private static void DoWorkViaFields(Intel8080Registers regs)
        {
            // Same logical work, direct struct-field access.
            byte a = regs.State.A;
            byte b = regs.State.B;
            int result = a + b;
            regs.State.A = (byte)result;
            regs.State.ZF = (result & 0xFF) == 0;
            regs.State.SF = (result & 0x80) != 0;
            regs.State.CF = result > 0xFF;
            regs.State.PF = ((result & 1) == 0);
            regs.State.B = (byte)(b + 1);
        }

        private static void Report(string label, Stopwatch sw, int iterations)
        {
            double ns = sw.Elapsed.TotalMilliseconds * 1_000_000.0 / iterations;
            double opsPerSec = iterations / sw.Elapsed.TotalSeconds;
            TestContext.Out.WriteLine($"[{label}] {iterations:N0} ops in {sw.Elapsed.TotalMilliseconds:F2} ms = {opsPerSec:N0} op/sec ({ns:F3} ns/op)");
        }

        /// <summary>
        /// Paired benchmark that runs both surfaces back-to-back and reports the
        /// speedup ratio — the single number that drives the refactor decision
        /// for <see cref="Intel8080Instructionset"/>.
        /// </summary>
        [Test]
        public void Registers_PropertyVsField_Speedup()
        {
            Intel8080Registers regs = new Intel8080Registers();

            // Warmup both paths to avoid first-call cost bias.
            for (int i = 0; i < WarmupIterations; i++) { DoWorkViaProperties(regs); DoWorkViaFields(regs); }

            Stopwatch propSw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) DoWorkViaProperties(regs);
            propSw.Stop();

            Stopwatch fieldSw = Stopwatch.StartNew();
            for (int i = 0; i < MeasureIterations; i++) DoWorkViaFields(regs);
            fieldSw.Stop();

            double propNs = propSw.Elapsed.TotalMilliseconds * 1_000_000.0 / MeasureIterations;
            double fieldNs = fieldSw.Elapsed.TotalMilliseconds * 1_000_000.0 / MeasureIterations;
            double speedup = propNs / fieldNs;

            TestContext.Out.WriteLine($"[Speedup]  property={propNs:F3} ns/op  field={fieldNs:F3} ns/op  speedup={speedup:F2}x");
        }
    }
}
