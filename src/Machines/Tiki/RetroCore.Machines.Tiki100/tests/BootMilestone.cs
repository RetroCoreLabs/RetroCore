//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// One observable step in a machine's boot sequence — "ROM handed off to
    /// RAM", "palette programmed", "VRAM written", "OS prompt drawn", etc.
    /// The test runner walks the machine in small batches and polls every
    /// milestone's <see cref="Check"/> on each batch boundary; the first time
    /// the check returns true, the milestone records when (in instructions
    /// executed) it was reached.
    ///
    /// <para>Milestones are ordered — later milestones typically depend on
    /// earlier ones having reached.  A reach-report groups results so the
    /// user can see exactly which step in the chain first diverged from
    /// the expected boot flow.</para>
    /// </summary>
    public sealed class BootMilestone
    {
        /// <summary>Human-readable milestone name used in the reach-report.</summary>
        public string Name { get; }

        /// <summary>Predicate evaluated every batch — returns true once the milestone is reached.  The parameter is the machine (cast to whatever type the test knows).</summary>
        public Func<object, bool> Check { get; }

        /// <summary>Construct a milestone with a name and a check predicate.</summary>
        public BootMilestone(string name, Func<object, bool> check)
        {
            Name = name;
            Check = check;
        }
    }

    /// <summary>
    /// Result of a single milestone — whether it was reached, and the
    /// instruction-count at which it fired.  The latter is useful for
    /// regression diagnostics ("palette used to program by instr 90K, now
    /// takes 400K — something slowed down the boot path").
    /// </summary>
    public sealed class MilestoneResult
    {
        /// <summary>The milestone this result describes.</summary>
        public BootMilestone Milestone { get; }

        /// <summary>True if the milestone's check returned true during the test run.</summary>
        public bool Reached { get; internal set; }

        /// <summary>Total instructions executed when the milestone was first reached (zero if never reached).</summary>
        public long InstructionsAtReach { get; internal set; }

        internal MilestoneResult(BootMilestone milestone) { Milestone = milestone; }
    }

    /// <summary>
    /// Minimal runner: drives a <see cref="MachineBase"/> in instruction
    /// batches and polls each <see cref="BootMilestone"/> after every batch.
    /// Stops early once every milestone has been reached; otherwise runs up
    /// to <paramref name="maxInstructions"/>.
    /// </summary>
    public static class MachineBootTestRunner
    {
        /// <summary>Drive the machine and poll milestones.  Returns one <see cref="MilestoneResult"/> per milestone in the same order.</summary>
        public static IReadOnlyList<MilestoneResult> Run(MachineBase machine, IReadOnlyList<BootMilestone> milestones, long maxInstructions, int batchSize = 10_000)
        {
            MilestoneResult[] results = new MilestoneResult[milestones.Count];
            for (int i = 0; i < milestones.Count; i++)
                results[i] = new MilestoneResult(milestones[i]);

            long executed = 0;
            machine.Reset();

            while (executed < maxInstructions)
            {
                int thisBatch = (int)Math.Min(batchSize, maxInstructions - executed);
                machine.Run(thisBatch);
                executed += thisBatch;

                bool allReached = true;
                for (int i = 0; i < milestones.Count; i++)
                {
                    MilestoneResult r = results[i];
                    if (r.Reached) continue;
                    if (milestones[i].Check(machine))
                    {
                        r.Reached = true;
                        r.InstructionsAtReach = executed;
                    }
                    else
                    {
                        allReached = false;
                    }
                }
                if (allReached) break;
            }

            return results;
        }

        /// <summary>Format a reach-report — one line per milestone, showing reached / not reached and the instruction count.  Suitable for <see cref="NUnit.Framework.Assert"/> failure messages.</summary>
        public static string FormatReport(IReadOnlyList<MilestoneResult> results)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < results.Count; i++)
            {
                MilestoneResult r = results[i];
                string mark = r.Reached ? "[OK]  " : "[FAIL]";
                string instr = r.Reached ? $"instr={r.InstructionsAtReach}" : "NOT reached";
                sb.AppendLine($"  {mark} {r.Milestone.Name,-40}  {instr}");
            }
            return sb.ToString();
        }
    }
}
