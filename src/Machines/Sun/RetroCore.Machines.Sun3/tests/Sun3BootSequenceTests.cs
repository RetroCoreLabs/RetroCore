//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Explicit-only POST-stage progression diagnostic for the Sun-3/60 PROM.
    /// Taps the diagnostic LED register (FC=3 control space, register type
    /// <c>0x7</c>) that the PROM writes to mark each POST checkpoint and
    /// reports cycle-by-cycle LED transitions plus the human-readable test
    /// name for each stage.
    /// </summary>
    /// <remarks>
    /// <para>Verbatim port of <c>Emulated.Tests/Sun3BootSequenceTests.cs ::
    /// Sun3Boot_FullProgressReport</c> -- the legacy-only diagnostic that
    /// identified WHICH POST stage Sun-3 boot reached. Replaces the much
    /// less actionable "last PC = 0x..." snapshot the existing boot tests
    /// produce.</para>
    ///
    /// <para>POST-stage LED values are taken from the original Ghidra ROM
    /// analysis embedded in the legacy fixture. The PROM POST dispatcher
    /// (<c>0x0FEFBABC</c>) writes the active test number to the diagnostic
    /// LED before running each test; on failure the LED holds the number
    /// of the test that failed (bit 7 cleared from its previous value).</para>
    ///
    /// <para>Marked <see cref="ExplicitAttribute"/> so it does NOT run on
    /// default <c>dotnet test</c> sweeps -- it is run on demand to triage
    /// boot progression.</para>
    /// </remarks>
    [TestFixture]
    public class Sun3BootSequenceTests
    {
        /// <summary>
        /// POST LED values and their human-readable test names, from Ghidra
        /// ROM analysis. The PROM writes the LED then runs the test; on
        /// failure the LED holds the failed test number with bit 7 cleared.
        /// </summary>
        private static readonly (byte Led, string Test)[] PostStages =
        {
            (0xFF, "SCC register read-back"),
            (0xFE, "PROM checksum"),
            (0xFC, "Context register read-back"),
            (0xFB, "Segment map read-back"),
            (0xFA, "Segment map pattern test"),
            (0xF9, "Page map pattern test"),
            (0xF8, "RAM basic write/read"),
            (0xF7, "RAM probe (bus error)"),
            (0xF6, "Software interrupt level 1"),
            (0xF5, "Clock interrupt level 5"),
            (0xF4, "PTE invalid/protection bus error"),
            (0xF1, "Bus error register validation"),
            (0xF0, "Memory parity error test"),
            (0x0D, "Main init entry (mmu_init_segments)"),
            (0xF2, "Init continued"),
        };

        /// <summary>
        /// Drive the Sun-3/60 from cold reset and report each diagnostic LED
        /// transition with its cycle count and POST-stage label. Used to
        /// pinpoint exactly which POST stage the PROM reaches (or hangs at)
        /// without requiring a debugger session.
        /// </summary>
        [Test]
        [Explicit("Diagnostic only -- run on demand to identify which POST stage Sun-3 boot reaches.")]
        public void Sun3Boot_FullProgressReport()
        {
            // Legacy uses 200M cycles for full boot to monitor. POST itself
            // finishes around ~15M; the memory test after mmu_init_segments
            // can run to 50M+. Batch-execute via Run() so the device
            // scheduler ticks once per instruction (see Sun3_60BootTests
            // remarks for why ExecuteOneSafe is wrong here).
            const long InstructionBudget = 200_000_000L;
            const int BatchSize = 4096;

            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            byte lastLed = 0;
            long lastTransitionInstr = 0;
            long retired = 0;
            int transitionCount = 0;

            // Track which POST stages were ever observed. Index-aligned with
            // PostStages[].
            bool[] reached = new bool[PostStages.Length];

            StringBuilder sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("===========================================================");
            sb.AppendLine("  Sun-3/60 POST progression (PROM v3.0.1)");
            sb.AppendLine("===========================================================");

            string failure = string.Empty;

            try
            {
                while (retired < InstructionBudget)
                {
                    long remaining = InstructionBudget - retired;
                    int batch = remaining < BatchSize ? (int)remaining : BatchSize;
                    long thisBatch = machine.Run(batch);
                    retired += thisBatch;

                    byte led = machine.DiagLed.Register;
                    if (led != lastLed)
                    {
                        // Map LED -> stage name (no LINQ).
                        string stageName = "?";
                        int stageIndex = -1;
                        for (int s = 0; s < PostStages.Length; s++)
                        {
                            if (PostStages[s].Led == led)
                            {
                                stageName = PostStages[s].Test;
                                stageIndex = s;
                                break;
                            }
                        }
                        if (stageIndex >= 0)
                        {
                            reached[stageIndex] = true;
                        }

                        // Error detection: bit 7 cleared from previous value
                        // (matches legacy heuristic). The PROM marks a failed
                        // test by toggling bit 7 of the active test number.
                        bool isError = lastLed != 0 && led == (byte)(lastLed & 0x7F);
                        string marker = isError ? " *** ERROR ***" : string.Empty;

                        long elapsed = retired - lastTransitionInstr;
                        sb.AppendLine($"  instr {retired,12:N0}  LED=0x{led:X2}  (+{elapsed,10:N0} instr)  {stageName}{marker}");

                        lastLed = led;
                        lastTransitionInstr = retired;
                        transitionCount++;
                    }

                    if (machine.M68K.State.HaltedFlag != 0)
                    {
                        failure = $"CPU halted at {retired:N0} retired (PC=0x{machine.M68K.State.PC:X8})";
                        break;
                    }

                    if (thisBatch == 0)
                    {
                        failure = $"Run() returned 0 retired at {retired:N0} (PC=0x{machine.M68K.State.PC:X8})";
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                failure = $"exception at {retired:N0}: {ex.GetType().Name}: {ex.Message}";
            }

            // Final summary.
            sb.AppendLine();
            sb.AppendLine("---- POST Stages Reached ----------------------------------");
            for (int i = 0; i < PostStages.Length; i++)
            {
                string status = reached[i] ? "PASS" : "not reached";
                sb.AppendLine($"  LED 0x{PostStages[i].Led:X2}  {PostStages[i].Test,-40} {status}");
            }

            sb.AppendLine();
            sb.AppendLine($"  instructions retired : {retired:N0} / {InstructionBudget:N0}");
            sb.AppendLine($"  LED transitions      : {transitionCount}");
            sb.AppendLine($"  final LED            : 0x{lastLed:X2}");
            sb.AppendLine($"  final PC             : 0x{machine.M68K.State.PC:X8}");
            sb.AppendLine($"  CPU halted           : {(machine.M68K.State.HaltedFlag != 0)}");
            sb.AppendLine($"  failure              : {(string.IsNullOrEmpty(failure) ? "none" : failure)}");

            TestContext.Out.WriteLine(sb.ToString());

            // Minimal sanity: the first POST stage (SCC register read-back,
            // LED=0xFF) must be reached. If even this didn't fire, the PROM
            // never made it past cold reset and the test is reporting a
            // total boot regression rather than a stage-specific stall.
            Assert.That(reached[0], Is.True,
                "PROM never wrote LED=0xFF (SCC register read-back) -- boot did not start.");
        }
    }
}
