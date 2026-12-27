//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using Cell = RetroCore.CPU.Microcode.ND5000UC.Tests.MacroInstructionOracle.MemCell;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Phase O4 (branch/control-flow family): cross-check the CONDITIONAL and UNCONDITIONAL
    /// branches. For a branch the only architectural effect is P, which the register/flag diff
    /// excludes (the microword runs one instruction-fetch ahead of the functional PC at the step
    /// boundary). So these tests compare P DIRECTLY with that +1 prefetch normalisation, driving
    /// conditional branches by seeding the status flags they test.
    ///
    /// Displacement convention [V, InstructionFamilyTests]: target = instruction-start + disp, e.g.
    /// a GO at 0x5000 with disp 5 targets 0x5005. A NOOP (0x03) is seeded at each taken target so
    /// the microword's boundary fetch of the next instruction lands on a defined byte (the
    /// functional CPU stops after the branch and never fetches the target, so it does not need it).
    /// </summary>
    [TestFixture]
    public class MacroOracleBranchTests
    {
        private const uint Program = MacroInstructionOracle.Program;   // 0x5000
        private const uint Target = Program + 5;                       // taken target for disp=5
        private const uint FallThrough2 = Program + 2;                 // after a 2-byte branch

        // NOOP seeded at the taken target so the microword can fetch past the branch boundary.
        private static Cell[] NoopAtTarget => new[] { new Cell(Target, 1, 0x03) };

        /// <summary>
        /// Asserts both engines put P at the SAME place (modulo the +1 microword prefetch) and that
        /// the branch changed no register or flag.
        /// </summary>
        private static void AssertSemanticP(MacroInstructionOracle.Result r, uint expectedFunctionalP)
        {
            Assert.That(r.Match, Is.True, $"branch must not change registers/flags; got {r.Diff}");
            Assert.That(r.Functional.P, Is.EqualTo(expectedFunctionalP),
                "functional PC after the branch");
            Assert.That(r.Micro.P, Is.EqualTo(r.Functional.P + 1),
                "microword P is one prefetched-NOOP byte ahead of the functional PC");
        }

        /// <summary>
        /// <c>IF = GO:B +5</c> (0xC4 05) with Z=1: the equal branch is TAKEN on both engines,
        /// P -> 0x5005.
        /// </summary>
        [Test]
        public void IfEqual_ZSet_BranchTaken_BothAgree()
        {
            MacroOracleState seed = new MacroOracleState { Zro = 1 };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xC4, 0x05 }, seed, 0, NoopAtTarget, null);
            AssertSemanticP(r, Target);
        }

        /// <summary>
        /// <c>IF = GO:B +5</c> (0xC4 05) with Z=0: the equal branch FALLS THROUGH on both engines,
        /// P -> 0x5002 (past the 2-byte branch).
        /// </summary>
        [Test]
        public void IfEqual_ZClear_FallsThrough_BothAgree()
        {
            MacroOracleState seed = new MacroOracleState { Zro = 0 };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xC4, 0x05 }, seed, 0, NoopAtTarget, null);
            AssertSemanticP(r, FallThrough2);
        }

        /// <summary>
        /// <c>BY GO +5</c> (0xC0 05): the UNCONDITIONAL byte-displacement branch is always taken,
        /// P -> 0x5005 on both engines regardless of flags.
        /// </summary>
        [Test]
        public void ByGo_Unconditional_BothAgree()
        {
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xC0, 0x05 }, seed, 0, NoopAtTarget, null);
            AssertSemanticP(r, Target);
        }

        /// <summary>
        /// <c>H GO +5</c> (0xC1 00 05): the UNCONDITIONAL halfword-displacement branch (2-byte
        /// big-endian disp). target = 0x5000 + 5 = 0x5005 on both engines.
        /// </summary>
        [Test]
        public void HGo_Unconditional_BothAgree()
        {
            MacroOracleState seed = new MacroOracleState();
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xC1, 0x00, 0x05 }, seed, 0, NoopAtTarget, null);
            AssertSemanticP(r, Target);
        }

        /// <summary>
        /// Asserts the two engines AGREE on where the branch went (modulo the +1 microword
        /// prefetch) and that P landed on one of the two legal outcomes - the taken target or the
        /// fall-through - WITHOUT asserting which. This is the oracle's strength for the signed
        /// conditional branches: whatever flag semantics the branch uses, the two engines must make
        /// the SAME decision from the SAME seeded flags. A disagreement would be a finding.
        /// </summary>
        private static void AssertBranchAgrees(MacroInstructionOracle.Result r, uint takenTarget, uint fallThrough)
        {
            Assert.That(r.Match, Is.True, $"branch must not change registers/flags; got {r.Diff}");
            Assert.That(r.Micro.P, Is.EqualTo(r.Functional.P + 1),
                "both engines must land P at the same place (microword +1 prefetch)");
            Assert.That(r.Functional.P, Is.AnyOf(takenTarget, fallThrough),
                "P must be either the taken target or the fall-through");
        }

        /// <summary>
        /// <c>IF &lt; GO:B +5</c> (0xCA 05): the signed less-than branch. Seeded with S set and
        /// with S clear; whichever way the condition resolves, BOTH engines must resolve it
        /// identically (agreement-only assertion - see <see cref="AssertBranchAgrees"/>).
        /// </summary>
        [TestCase(1, 0, 0, 0, TestName = "IfLess_Sset")]
        [TestCase(0, 0, 0, 0, TestName = "IfLess_Sclear")]
        [TestCase(0, 0, 1, 0, TestName = "IfLess_Cset")]
        public void IfLess_BothAgree(int z, int c, int s, int o)
        {
            MacroOracleState seed = new MacroOracleState { Zro = z, Cry = c, Sgn = s, Ovfl = o };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xCA, 0x05 }, seed, 0, NoopAtTarget, null);
            AssertBranchAgrees(r, Target, FallThrough2);
        }

        /// <summary>
        /// <c>IF &gt; GO:B +5</c> (0xC8 05): the signed greater-than branch. Agreement-only across
        /// several seeded flag states.
        /// </summary>
        [TestCase(0, 0, 0, 0, TestName = "IfGreater_allClear")]
        [TestCase(1, 0, 0, 0, TestName = "IfGreater_Zset")]
        [TestCase(0, 0, 1, 0, TestName = "IfGreater_Sset")]
        public void IfGreater_BothAgree(int z, int c, int s, int o)
        {
            MacroOracleState seed = new MacroOracleState { Zro = z, Cry = c, Sgn = s, Ovfl = o };
            MacroInstructionOracle.Result r =
                MacroInstructionOracle.RunBoth(new byte[] { 0xC8, 0x05 }, seed, 0, NoopAtTarget, null);
            AssertBranchAgrees(r, Target, FallThrough2);
        }
    }
}
