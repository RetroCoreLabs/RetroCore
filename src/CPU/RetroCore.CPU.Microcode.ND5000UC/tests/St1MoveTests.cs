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
    /// Locks the STORE-ST1 (st1=:) macro-flag behavior against the REAL B30 microcode. Storing the
    /// status register ST1 to memory does NOT update the condition flags: the microword path
    /// STORST1 @001107 -> @001110 -> READST1 (@015017-@015025) -> @001111 -> @001112 (G,OOPS) runs
    /// with Status=0 on EVERY word - there is no ST,SAVA anywhere (verified by a microword
    /// single-step trace). The functional CpuND500 St1Get.cs previously called SetStatusZS(ST1, W),
    /// which cleared Z whenever ST1 was non-zero, diverging from the microword on every store-ST1.
    ///
    /// <para>These are LIVE oracle tests (functional CpuND500 vs microword CpuND5000UC, no stored
    /// golden), so they validate the fix directly and would fail against the pre-fix functional.</para>
    /// </summary>
    [TestFixture]
    public class St1MoveTests
    {
        // Store-ST1 to memory at B.00: FD C3 40. Base register B and a 4-byte destination cell.
        private const uint MemBase = 0x2000;

        // Distinctive flag seeds so "flags unchanged" is observable (Z=1 is the bit St1Get wrongly
        // cleared; also exercise the other flags). Columns: Z, S, C, O seed.
        [TestCase(1, 1, 0, 0, TestName = "storeSt1_Z1_S1_leaves_flags")]
        [TestCase(1, 0, 1, 1, TestName = "storeSt1_Z1_C1_O1_leaves_flags")]
        [TestCase(0, 1, 0, 1, TestName = "storeSt1_Z0_S1_O1_leaves_flags")]
        [TestCase(1, 1, 1, 1, TestName = "storeSt1_all_set_leaves_flags")]
        [TestCase(0, 0, 0, 0, TestName = "storeSt1_all_clear_leaves_flags")]
        public void StoreSt1_LeavesFlagsUnchanged_MatchesMicroword(int z, int s, int c, int o)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.Zro = z;
            seed.Sgn = s;
            seed.Cry = c;
            seed.Ovfl = o;

            byte[] code = { 0xFD, 0xC3, 0x40 };   // st1=: B.00 (store ST1 to memory at B+0)
            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(MemBase, 4, 0x00000000),
            };

            // NOTE: we do NOT compare the stored ST1 VALUE here. The microword reads ST1 from the
            // internal ALU-status register (A,ALU,STS), which MacroOracleState cannot seed (it only
            // carries the macro flags), so the two engines' ST1 word would differ purely from the
            // un-seeded register - a harness limitation, not a divergence. The ST1 VALUE is validated
            // by the full-status-word sweep corpus (MOVE_st1=_). This test isolates the FLAG rule.
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, MemBase, memSeed, null);

            // Hard-assert the MICROWORD-derived rule: the seeded flags are UNCHANGED by store-ST1.
            Assert.That(r.Micro.Zro, Is.EqualTo(z), "store-ST1 leaves Z (no ST,SAVA on the STORST1 path)");
            Assert.That(r.Micro.Sgn, Is.EqualTo(s), "store-ST1 leaves S");
            Assert.That(r.Micro.Cry, Is.EqualTo(c), "store-ST1 leaves C");
            Assert.That(r.Micro.Ovfl, Is.EqualTo(o), "store-ST1 leaves O");
            // And the functional answer key now agrees (it used to clear Z via SetStatusZS).
            Assert.That(r.Functional.Zro, Is.EqualTo(z), "functional store-ST1 must also leave Z unchanged");
        }

        // Load-ST1 (st1:=) memory value: FD B9 40 reads the 4-byte cell at B+0 into ST1.
        //
        // REWRITTEN with the status-register unification (ledger item 81). The old rule here - "the
        // live condition flags are UNTOUCHED" - rested on ST,LOAD @012062 writing "internal AluSts
        // only", which was true only while AluSts and the macro flags were separate variables. They
        // are one register now, and ST1 IS that register, so loading ST1 loads the condition flags.
        //
        // The microcode says the same thing and this fixture's own earlier note already carried the
        // evidence: LOAST1 @001012 -> @001013 -> LOAD_ST1 @012052..@012062 builds
        // (old AND mask) OR (new ANDC mask) and commits it with ST,LOAD @012062. The mask is the
        // LARG literal that @012057 puts in SC13, decoded 0x00F80000 - it preserves bits 19-23 and
        // NOTHING ELSE, so Z (5), C (6), S (7) and O (9) all come from the loaded word.
        //
        // The functional CpuND500 still preserves the live flags across st1:=, so this fixture
        // asserts the MICROWORD only; the functional side is recorded as a defect
        // (retrocore-mon-fixes.md item 82).
        //
        // Columns: seeded Z, S, C, O ; loaded word. The seeds are deliberately the OPPOSITE of the
        // word's own flag bits, so "loads the flags from the word" is what is actually observed.
        [TestCase(1, 1, 0, 0, 0xFFFFFFFFu, TestName = "loadSt1_word_all_ones_sets_flags")]
        [TestCase(0, 0, 0, 0, 0xFFFFFFFFu, TestName = "loadSt1_word_all_ones_sets_flags_from_clear")]
        [TestCase(1, 1, 1, 1, 0x00000000u, TestName = "loadSt1_word_zero_clears_flags")]
        [TestCase(0, 1, 0, 1, 0xDEADBEEFu, TestName = "loadSt1_word_mixed_sets_flags")]
        [TestCase(1, 0, 1, 0, 0x000002E0u, TestName = "loadSt1_word_flagbits_only_sets_flags")]
        public void LoadSt1_TakesConditionFlagsFromTheWord_MatchesMicroword(int z, int s, int c, int o, uint word)
        {
            MacroOracleState seed = new MacroOracleState();
            seed.Zro = z;
            seed.Sgn = s;
            seed.Cry = c;
            seed.Ovfl = o;

            byte[] code = { 0xFD, 0xB9, 0x40 };   // st1:= B.00 (load ST1 from memory at B+0)
            // Seed the 4-byte word at B+0. Endianness is irrelevant to this test: st1:= leaves the
            // condition flags UNCHANGED regardless of the loaded word, so we only need each engine to
            // read back a NON-trivial value (whatever byte order it uses for its own seed write).
            MacroInstructionOracle.MemCell[] memSeed =
            {
                new MacroInstructionOracle.MemCell(MemBase, 4, word),
            };

            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(code, seed, MemBase, memSeed, null);

            // Hard-assert the MICROWORD-derived rule: the condition flags come from the LOADED WORD
            // (bits 5/6/7/9), because ST1 is the status register and @012062's mask does not
            // protect them. The seeds only prove the flags moved.
            Assert.That(r.Micro.Zro, Is.EqualTo((int)((word >> 5) & 1)), "load-ST1 takes Z from the word (bit 5)");
            Assert.That(r.Micro.Cry, Is.EqualTo((int)((word >> 6) & 1)), "load-ST1 takes C from the word (bit 6)");
            Assert.That(r.Micro.Sgn, Is.EqualTo((int)((word >> 7) & 1)), "load-ST1 takes S from the word (bit 7)");
            Assert.That(r.Micro.Ovfl, Is.EqualTo((int)((word >> 9) & 1)), "load-ST1 takes O from the word (bit 9)");
        }
    }
}
