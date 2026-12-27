//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Microcode.ND500UC;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// T3.5 - record the opcode map FROM THE CODE, so the written map cannot drift from it.
    ///
    /// <para>`ND500-STANDARD-OPCODE-MAP-2026-08-11.md` is a hand-maintained grading of the
    /// opcode-to-entry map. `DispatchMap500` is what the emulator actually dispatches on. Two
    /// records of one fact drift, and the written one loses silently - the same shape as the
    /// instrument catalogue that ended up naming none of the tree's 112 knobs.</para>
    ///
    /// <para>So this renders the census from the map itself and holds a FLOOR on the number of
    /// mapped opcodes, which may only go UP. It prints the per-grade breakdown, which is the
    /// number worth quoting in the plan, and it costs no emulator run.</para>
    ///
    /// <para><b>What a grade does NOT mean.</b> `ManualDocumented` certifies the MAP ROW only -
    /// measured 2026-08-22, 124 of 130 such rows point at a word holding nothing but
    /// `JMP 000453`, the illegal-instruction stub. That is correct hardware behaviour, not a
    /// gap. Do not read this census as an implementation count.</para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class OpcodeMapCensusTests
    {
        /// <summary>
        /// Mapped opcodes today. MAY ONLY GO UP. A drop means a row was lost or the map was
        /// reshaped - both worth failing for, because the golden sweep grades what this dispatches.
        /// </summary>
        /// Measured 2026-09-21: 1145 of 1280 slots, as SemanticVerified 770, FamilyInferred 135,
        /// ManualDocumented 130, OracleVerified 110, with 135 Unmapped.
        ///
        /// NOTE THE DENOMINATOR, because it differs from the plan's. This walks EVERY slot in
        /// both opcode spaces, so its 135 "Unmapped" includes codes that are genuinely
        /// UNDEFINED - for those, routing to the illegal entry is correct hardware behaviour and
        /// not a gap. The plan's census counts DEFINED opcodes only and reports far fewer
        /// unmapped. The two numbers measure different things and neither refutes the other.
        private const int MinimumMapped = 1145;

        [Test]
        public void Opcode_map_census_is_rendered_from_the_code()
        {
            var byGrade = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int mapped = 0, total = 0;

            // Single-byte space 0x00..0xFF, then the two-byte space 0xFC00..0xFFFF.
            for (int op = 0x00; op <= 0xFF; op++)
            {
                Tally(DispatchMap500.Lookup(op), byGrade, ref mapped, ref total);
            }
            for (int op = 0xFC00; op <= 0xFFFF; op++)
            {
                Tally(DispatchMap500.Lookup(op), byGrade, ref mapped, ref total);
            }

            var sb = new StringBuilder();
            sb.AppendLine("OPCODE MAP CENSUS - rendered from DispatchMap500, not from any document");
            sb.AppendLine($"  opcode slots examined : {total}");
            sb.AppendLine($"  mapped (graded)       : {mapped}");
            sb.AppendLine();
            foreach (KeyValuePair<string, int> kv in byGrade)
            {
                sb.AppendLine($"  {kv.Key,-24} {kv.Value}");
            }
            sb.AppendLine();
            sb.AppendLine("A grade certifies the MAP ROW, not an implementation: most ManualDocumented");
            sb.AppendLine("rows point at the illegal stub 000453B, which is correct hardware behaviour.");
            TestContext.Out.WriteLine(sb.ToString());

            Assert.That(mapped, Is.GreaterThanOrEqualTo(MinimumMapped),
                $"mapped opcodes fell below the floor of {MinimumMapped} - a row was lost, or the "
                + "map was reshaped. The golden sweep grades what this dispatches, so a silent "
                + "drop here shows up later as unexplained divergences.");
        }

        private static void Tally(MapRow row, SortedDictionary<string, int> byGrade,
            ref int mapped, ref int total)
        {
            total++;
            string g = row.Grade.ToString();
            byGrade.TryGetValue(g, out int n);
            byGrade[g] = n + 1;
            if (row.Grade != MapGrade.Unmapped)
            {
                mapped++;
            }
        }
    }
}
