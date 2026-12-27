//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks the string-move TERMINATOR Z flag against the REAL B30 microcode: SMOVE / SMOVN / SMVWH
    /// leave the condition flag Z = 0 on completion. The termination REASON lives in K, not Z.
    /// </summary>
    /// <remarks>
    /// <para><b>The bug this exists to catch</b></para>
    /// The functional CpuND500 (Smove.cs/Smovn.cs/Smvwh.cs) and nd500x used to set Z=1 on the
    /// "source empty" / "m items moved" completion. That is wrong: every B30 string-move terminator
    /// word is <c>ALU,A A,BM00 B,X1 ST,SAVA</c> (e.g. SMOVE @006257 -&gt; SOUR_RANGE, @006261 -&gt;
    /// DEST_RANGE, @006363), and <c>A,BM00 = 1&lt;&lt;0 = 1</c>, so <c>ST,SAVA</c> latches Z=0. The
    /// termination reason is carried in K: <c>SOUR_RANGE @003117</c> does <c>K,ZRO</c> (source
    /// exhausted -&gt; K=0) and <c>DEST_RANGE @003122</c> does <c>K,ONE</c> (dest full -&gt; K=1);
    /// neither re-latches Z. The already-green SFILL follows the same rule (Sfill.cs never sets Z=1).
    /// The microword was correct all along; setting Z=1 diverged on every completed move (Z=1!=0).
    /// <para>These are LIVE oracle cases (functional CpuND500 vs microword CpuND5000UC), so they judge
    /// the fix directly and would fail against the pre-fix functional. Reference: ND-500 Reference
    /// Manual chapter 14.8 (SMOVE terminating conditions), B30 microcode SMOVE/SOUR_RANGE/DEST_RANGE.</para>
    /// </remarks>
    [TestFixture]
    public class SmoveTerminatorZTests
    {
        private const uint Desc1 = 0x2000;   // source descriptor: count @+0, base @+4
        private const uint Desc2 = 0x2008;   // dest   descriptor: count @+0, base @+4
        private const uint SrcBase = 0x4000; // source string data
        private const uint DstBase = 0x5000; // destination string data

        // BI SMOVE B.100, B.200 (the exact form the golden corpus exercises): FD 66 59 72.
        private static readonly byte[] BiSmoveTwoDescriptors = { 0xFD, 0x66, 0x59, 0x72 };

        // count: elements in each descriptor (a completed move exhausts the source).
        [TestCase(10u, TestName = "smove_completed_move_leaves_Z0")]
        [TestCase(1u, TestName = "smove_single_element_leaves_Z0")]
        [TestCase(0u, TestName = "smove_empty_source_leaves_Z0")]
        public void Smove_LeavesZ0_MatchesMicroword(uint count)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.Zro = 1;   // seed Z=1 so "leaves Z=0" is an OBSERVABLE clear, not a coincidence
            seed.B = 0;

            MacroInstructionOracle.MemCell[] mem =
            {
                // source descriptor {count, base}
                new MacroInstructionOracle.MemCell(Desc1, 4, count),
                new MacroInstructionOracle.MemCell(Desc1 + 4, 4, SrcBase),
                // dest descriptor {count, base}
                new MacroInstructionOracle.MemCell(Desc2, 4, count),
                new MacroInstructionOracle.MemCell(Desc2 + 4, 4, DstBase),
                // a few source bytes so a non-empty move actually copies data
                new MacroInstructionOracle.MemCell(SrcBase, 4, 0x55565758),
                new MacroInstructionOracle.MemCell(SrcBase + 4, 4, 0x595A5B5C),
            };

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(BiSmoveTwoDescriptors, seed, 0, mem, null);

            // Hard-assert the MICROWORD-derived rule: string-move completion latches Z=0.
            Assert.That(r.Micro.Zro, Is.EqualTo(0), "microword: string-move completion latches Z=0 (ALU,A A,BM00 ST,SAVA)");
            // The functional answer key must now agree (it used to set Z=1 "source empty").
            Assert.That(r.Functional.Zro, Is.EqualTo(0), "functional: string-move must leave Z=0, reason is in K not Z");
        }
    }
}
