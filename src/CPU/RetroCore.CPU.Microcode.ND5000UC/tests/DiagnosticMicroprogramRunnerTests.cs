//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// FAST-PATH runner for the ND-5000 "Test Microprograms" (product 211124B, the SEMICS/TPE
    /// hardware diagnostics) — loads one diagnostic's <c>:DATA</c> (a real ND-5000 control-store
    /// image, same 16-byte/128-bit word format as MICRO-5800-B30.DATA) straight into a CpuND5000UC
    /// and runs it from its labelled START, WITHOUT the ND-100/ACCP driver. The point is to learn,
    /// per diagnostic, whether it self-checks on the 5000 side alone (reaches its CHK### / TRAP
    /// points and completes) or STALLS waiting for TPE-MON stimulus (a tight micro-PC spin) — either
    /// outcome is signal about how usable these are as a microword-engine oracle.
    ///
    /// Point it at an extracted diagnostic with env vars (skips cleanly when unset):
    ///   ND5000_DIAG_DATA  = full path to a &lt;test&gt;-b00.data file (e.g. ida-verify-b00.data)
    ///   ND5000_DIAG_START = entry micro-PC in OCTAL (default 0o151 = IDA-VERIFY's START label)
    ///   ND5000_DIAG_TICKS = tick budget (default 500000)
    /// The :DATA is smaller than a full store (a partial diagnostic microprogram); it is zero-padded
    /// to the 262144-byte control-store size that LoadImage requires and loaded at CS address 0.
    /// See memory note nd5000-test-microprograms-211124 and ND-05.017.01 §8.1. [2026-08-22]
    /// </summary>
    [TestFixture]
    public class DiagnosticMicroprogramRunnerTests
    {
        [Test]
        [Explicit("diagnostic: run a 211124 SEMICS test microprogram's :DATA on CpuND5000UC (set ND5000_DIAG_DATA)")]
        public void Run_DiagnosticMicroprogram_FromData()
        {
            string? dataPath = Environment.GetEnvironmentVariable("ND5000_DIAG_DATA");
            if (string.IsNullOrEmpty(dataPath) || !File.Exists(dataPath))
            {
                Assert.Ignore("Set ND5000_DIAG_DATA to an extracted <test>-b00.data path to run this.");
            }

            string startEnv = Environment.GetEnvironmentVariable("ND5000_DIAG_START") ?? "151";
            ushort start = (ushort)Convert.ToInt32(startEnv, 8);   // OCTAL entry (default 0o151)
            int tickBudget = int.TryParse(Environment.GetEnvironmentVariable("ND5000_DIAG_TICKS"), out int tb) && tb > 0
                ? tb : 500_000;

            // ---- load the diagnostic :DATA as a (zero-padded) control store ----
            byte[] raw = File.ReadAllBytes(dataPath!);
            int words = raw.Length / 16;
            TestContext.Out.WriteLine($"[diag] {Path.GetFileName(dataPath)}: {raw.Length} bytes = {words} words; "
                + $"START=0o{Convert.ToString(start, 8)} ({start}); tickBudget={tickBudget}");
            byte[] image = new byte[ControlStore.ImageSize];      // 262144, rest stays zero
            Array.Copy(raw, image, Math.Min(raw.Length, image.Length));

            ControlStore cs = new ControlStore();
            cs.LoadImage(image);
            MicrowordCache cache = new MicrowordCache(cs);

            CpuND5000UC cpu = new CpuND5000UC(cs, cache);
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = start;

            // ---- run, watching the micro-PC trajectory for: throw / stop / tight spin / completion ----
            // Spin detection: if the last SpinWindow ticks visited <= SpinDistinct distinct Mpc values,
            // the microprogram is looping in place (most likely waiting on ACCP/ND-100 stimulus it will
            // never get here) — report it and stop rather than burn the whole budget.
            const int SpinWindow = 2000;
            const int SpinDistinct = 6;
            var recent = new Queue<ushort>(SpinWindow);
            var recentSet = new Dictionary<ushort, int>();
            var allVisited = new HashSet<ushort>();
            ushort firstMpc = start, lastMpc = start;
            int ticks = 0;
            string outcome;

            try
            {
                for (; ticks < tickBudget; ticks++)
                {
                    ushort mpc = (ushort)cpu.State.Mpc;
                    lastMpc = mpc;
                    allVisited.Add(mpc);
                    if (ticks < 40)
                    {
                        TestContext.Out.WriteLine($"  t={ticks,5} Mpc=0o{Convert.ToString(mpc, 8)}");
                    }

                    // rolling spin window
                    recent.Enqueue(mpc);
                    recentSet[mpc] = recentSet.TryGetValue(mpc, out int c) ? c + 1 : 1;
                    if (recent.Count > SpinWindow)
                    {
                        ushort old = recent.Dequeue();
                        if (--recentSet[old] == 0) recentSet.Remove(old);
                    }
                    if (recent.Count == SpinWindow && recentSet.Count <= SpinDistinct)
                    {
                        var loop = new List<string>();
                        foreach (var kv in recentSet) loop.Add($"0o{Convert.ToString(kv.Key, 8)}x{kv.Value}");
                        outcome = $"SPIN — last {SpinWindow} ticks cycled {recentSet.Count} micro-PCs [{string.Join(" ", loop)}] "
                            + "(most likely waiting for ACCP/ND-100 stimulus)";
                        goto done;
                    }

                    cpu.Tick();

                    if (cpu.State.Stopped != 0)
                    {
                        outcome = $"STOPPED at Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} after {ticks + 1} ticks";
                        goto done;
                    }
                }
                outcome = $"RAN OUT tick budget ({tickBudget}) still executing at Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)}";
            }
            catch (Exception ex)
            {
                outcome = $"THROW at Mpc=0o{Convert.ToString(cpu.State.Mpc, 8)} after {ticks} ticks: "
                    + $"{ex.GetType().Name}: {ex.Message}";
            }

        done:
            TestContext.Out.WriteLine($"[diag] outcome: {outcome}");
            TestContext.Out.WriteLine($"[diag] distinct micro-PCs visited: {allVisited.Count}; "
                + $"first=0o{Convert.ToString(firstMpc, 8)} last=0o{Convert.ToString(lastMpc, 8)}");
            // Report-only: the point is the outcome line, not a pass/fail assertion. Non-empty guard so
            // an empty/garbage image (which would never leave START) surfaces as a failure, not a pass.
            Assert.That(allVisited.Count, Is.GreaterThan(1),
                "the microprogram never advanced past START — wrong entry, wrong image, or an immediate fault");
        }
    }
}
