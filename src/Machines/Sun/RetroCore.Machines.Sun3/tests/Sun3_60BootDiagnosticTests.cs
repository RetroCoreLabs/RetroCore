//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Explicit-only diagnostic fixtures for the Sun-3/60 PROM boot stall at
    /// PC=0x0FEFAC34. Each test is marked <see cref="ExplicitAttribute"/> so
    /// it does NOT run on default <c>dotnet test</c> sweeps -- they are run
    /// on demand to triage progression vs. tight-spin questions.
    /// </summary>
    /// <remarks>
    /// <para>See <c>src/docs/worklogs/2026-05-17_Sun3_Boot_Investigation.md</c> for
    /// the session context. These tests answer two questions:</para>
    /// <list type="number">
    ///   <item><description><b>Test A</b> -- PC histogram of the last 64
    ///   distinct PCs at boot-test end. Tells us whether the CPU is in a
    ///   tight 2-5 PC spin, a wide POST master loop, or genuinely spanning
    ///   PROM code.</description></item>
    ///   <item><description><b>Test B</b> -- 100M cycle budget run. Tells us
    ///   if the issue is just an undersized cycle budget vs. a real
    ///   stall.</description></item>
    /// </list>
    /// </remarks>
    [TestFixture]
    public class Sun3_60BootDiagnosticTests
    {
        /// <summary>Sun-3/60 v3.0.1 PROM <c>print_banner</c> anchor.</summary>
        private const uint PrintBannerEntry = 0x0FEF_0C58u;

        /// <summary>
        /// Test A: capture last 64 distinct PCs as the boot test runs to
        /// its existing 10M-instruction budget, then dump them in order
        /// of first observation. Identifies tight-spin vs wide-loop
        /// behaviour at the stall point.
        /// </summary>
        [Test]
        [Explicit("Diagnostic only -- run on demand to triage PC=0x0FEFAC34 stall.")]
        public void Sun3_60_Boot_PcHistogram_LastDistinctPcs()
        {
            const int MaxBootInstructions = 10_000_000;
            const int BatchSize = 1024;
            const int RingCapacity = 64;

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            // Ring buffer of distinct PCs (oldest dropped). Stored in insertion
            // order so the dump reflects temporal progression.
            uint[] ring = new uint[RingCapacity];
            int ringCount = 0;
            int ringHead = 0; // index of oldest entry

            long retired = 0;
            uint lastPc = machine.M68K.State.PC;
            bool reached = false;
            string failure = string.Empty;

            void Push(uint pc)
            {
                // Skip duplicates: only record when this PC differs from the
                // most recently pushed one. This compresses tight loops to
                // just their distinct PCs rather than overwriting the ring
                // with the same value repeatedly.
                if (ringCount > 0)
                {
                    int lastIndex = (ringHead + ringCount - 1) % RingCapacity;
                    if (ring[lastIndex] == pc) return;
                }

                if (ringCount < RingCapacity)
                {
                    int writeIndex = (ringHead + ringCount) % RingCapacity;
                    ring[writeIndex] = pc;
                    ringCount++;
                }
                else
                {
                    // Full -- overwrite oldest, advance head.
                    ring[ringHead] = pc;
                    ringHead = (ringHead + 1) % RingCapacity;
                }
            }

            try
            {
                while (retired < MaxBootInstructions && !reached)
                {
                    int remaining = (int)(MaxBootInstructions - retired);
                    int batch = remaining < BatchSize ? remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    lastPc = machine.M68K.State.PC;
                    Push(lastPc);

                    if (lastPc == PrintBannerEntry) { reached = true; break; }
                    if (machine.M68K.State.HaltedFlag != 0)
                    {
                        failure = $"CPU halted at {retired:N0} retired";
                        break;
                    }
                    if (thisBatch == 0)
                    {
                        failure = $"Run() returned 0 retired at {retired:N0}";
                        break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                failure = $"exception at {retired:N0}: {ex.GetType().Name}: {ex.Message}";
            }

            // Dump ring in insertion order. Compute distinct count for the
            // classification.
            var sb = new System.Text.StringBuilder();
            sb.AppendLine();
            sb.AppendLine("Sun-3/60 PROM boot PC histogram (last 64 distinct PCs):");
            sb.AppendLine($"  reached print_banner : {reached}");
            sb.AppendLine($"  instructions retired : {retired:N0} / {MaxBootInstructions:N0}");
            sb.AppendLine($"  last PC              : 0x{lastPc:X8}");
            sb.AppendLine($"  ring entries         : {ringCount}");
            sb.AppendLine($"  failure              : {(string.IsNullOrEmpty(failure) ? "none" : failure)}");
            sb.AppendLine();

            // Walk ring in temporal order (oldest -> newest).
            uint minPc = uint.MaxValue;
            uint maxPc = 0u;
            for (int i = 0; i < ringCount; i++)
            {
                int idx = (ringHead + i) % RingCapacity;
                uint pc = ring[idx];
                if (pc < minPc) minPc = pc;
                if (pc > maxPc) maxPc = pc;
                sb.AppendLine($"  [{i:D2}] 0x{pc:X8}");
            }

            if (ringCount > 1)
            {
                uint span = maxPc - minPc;
                sb.AppendLine();
                sb.AppendLine($"  PC span (max - min)  : 0x{span:X} ({span} bytes)");
                sb.AppendLine($"  PC range             : 0x{minPc:X8} .. 0x{maxPc:X8}");

                string classification;
                if (ringCount <= 5)
                {
                    classification = "TIGHT SPIN (<=5 distinct PCs) -- next dig point is the specific code at these PCs";
                }
                else if (span <= 0x200)
                {
                    classification = "WIDE POST LOOP (many PCs within <=512-byte range) -- POST master loop iterating, may be slow real work";
                }
                else
                {
                    classification = "SPANNING CODE (PCs across wide PROM range) -- POST is doing genuine work, just hasn't reached print_banner";
                }
                sb.AppendLine($"  classification       : {classification}");
            }

            TestContext.Out.WriteLine(sb.ToString());
        }

        /// <summary>
        /// Test B: bump the cycle budget to 100M and report whether
        /// print_banner is reached or what the new last-PC is. Distinguishes
        /// "budget too small" from "genuine stall".
        /// </summary>
        [Test]
        [Explicit("Diagnostic only -- 100M budget, may take ~30-60s.")]
        public void Sun3_60_Boot_100M_Budget_Progression()
        {
            const long MaxBootInstructions = 100_000_000L;
            const int BatchSize = 4096;

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            long retired = 0;
            uint lastPc = machine.M68K.State.PC;
            bool reached = false;
            string failure = string.Empty;
            var sw = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                while (retired < MaxBootInstructions && !reached)
                {
                    long remaining = MaxBootInstructions - retired;
                    int batch = remaining < BatchSize ? (int)remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;
                    lastPc = machine.M68K.State.PC;
                    if (lastPc == PrintBannerEntry) { reached = true; break; }
                    if (machine.M68K.State.HaltedFlag != 0)
                    {
                        failure = $"CPU halted at {retired:N0} retired";
                        break;
                    }
                    if (thisBatch == 0)
                    {
                        failure = $"Run() returned 0 retired at {retired:N0}";
                        break;
                    }
                }
            }
            catch (System.Exception ex)
            {
                failure = $"exception at {retired:N0}: {ex.GetType().Name}: {ex.Message}";
            }
            sw.Stop();

            double ips = retired / System.Math.Max(0.001, sw.Elapsed.TotalSeconds);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine();
            sb.AppendLine("Sun-3/60 PROM boot 100M budget result:");
            sb.AppendLine($"  reached print_banner : {reached}");
            sb.AppendLine($"  instructions retired : {retired:N0} / {MaxBootInstructions:N0}");
            sb.AppendLine($"  last PC              : 0x{lastPc:X8}");
            sb.AppendLine($"  wall time            : {sw.Elapsed.TotalSeconds:F2} s");
            sb.AppendLine($"  effective rate       : {ips:N0} instr/sec");
            sb.AppendLine($"  failure              : {(string.IsNullOrEmpty(failure) ? "none" : failure)}");

            string verdict;
            if (reached)
            {
                verdict = "REACHED -- POST is slow real work. Recommend permanent budget bump to >=" + retired.ToString("N0");
            }
            else if (lastPc == 0x0FEFAC34u)
            {
                verdict = "SAME STALL -- genuine spin at 0x0FEFAC34, 10M conclusion stands";
            }
            else
            {
                verdict = $"PROGRESS -- new last-PC differs from 0x0FEFAC34; POST is advancing, need different progress target or larger budget";
            }
            sb.AppendLine($"  verdict              : {verdict}");

            TestContext.Out.WriteLine(sb.ToString());
        }
    }
}
