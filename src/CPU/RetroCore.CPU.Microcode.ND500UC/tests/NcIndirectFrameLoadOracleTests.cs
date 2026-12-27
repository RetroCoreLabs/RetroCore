//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The indirect frame-relative load at NC-A06's crash site, run on both lanes with a frame whose
    /// contents are known, so a wrong pointer is caught at the instruction instead of inferred from
    /// a boot.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists (plan item T2.2a, 2026-09-26)</b></para>
    /// NC-A06 passes on the functional lane and fails on the microword lane with
    /// ADDRESS OUTSIDE DATA SEGMENT. Measured with the trap record's fault address printed, the fill
    /// that was blamed for years of this hunt actually COMPLETES - 128 consecutive pages of psn 13,
    /// every fault served - and the failure is one read at logical <c>0x00591000</c> from a different
    /// PC entirely:
    /// <code>
    /// 08025195: B8 CD 3C     ents $0x3C          routine entry, 0x3C-byte frame
    /// 080251BA: 0C C5 18     w1 := @b.0x18       INDIRECT load through frame slot 0x18
    /// 080251BD: 0D F4 00     w2 := r1.(0x0)      FAULTS: dereferences R1 = 0x00591000
    /// </code>
    /// So <c>0x00591000</c> is the VALUE of R1, loaded indirectly one instruction earlier. The
    /// sibling sequence at <c>0x080251AD</c> does the same unpack from <c>b.0x14</c> using DIRECT
    /// mode, so the two differ in exactly one respect and the addressing mode is the thing to test.
    /// <para><b>Why the bytes are copied from the program, not hand-assembled</b></para>
    /// <c>0C C5 18</c> and <c>0D F4 00</c> are the real encodings out of
    /// <c>nc-a06.dom</c> (DOM file offset = <c>0x4000 + (VA - 0x08000000)</c>, verified against the
    /// raw file, and the instruction boundary verified by sweeping from the routine entry so it is
    /// not a mid-instruction artefact). Hand-assembling the mode would test my reading of the manual
    /// rather than the encoding the machine actually executes.
    /// <para><b>Either outcome advances it</b></para>
    /// If R1 differs between the lanes, that is the defect, and it is the same family as T2.6's
    /// BY SMVWH/SMVUN operand-width bug. If R1 AGREES, the pointer is genuinely what the program
    /// asked for and the question moves upstream to whoever filled frame slot 0x18 - which is a
    /// different hunt, honestly reached.
    /// </remarks>
    [TestFixture]
    public class NcIndirectFrameLoadOracleTests
    {
        /// <summary>Frame base; everything stays below 0x10000, the oracle memory's size.</summary>
        private const uint FrameBase = 0x5000;

        /// <summary>Address held IN frame slot 0x18 - the pointer the indirect load must follow.</summary>
        private const uint PointerTarget = 0x6000;

        /// <summary>The word the pointer points at, and the value R1 must end up holding.</summary>
        private const uint PointedWord = 0x0001CAFE;

        /// <summary>
        /// The indirect frame-relative load alone: R1 must come back as the word AT the address held
        /// in frame slot 0x18, identically on both lanes.
        /// </summary>
        [Test]
        public void IndirectFrameLoad_LoadsThroughTheSlot_OnBothLanes()
        {
            byte[] code =
            {
                0x0C, 0xC5, 0x18,               // w1 := @b.0x18
            };

            OracleState seed = new OracleState();
            seed.B = FrameBase;

            OracleRunner.MemCell[] memSeed =
            {
                // The frame slot holds a POINTER, and the pointer's target holds the value. Two
                // levels, deliberately: a lane that skips the indirection returns the pointer
                // itself, which a single level could not tell apart from a correct load.
                new OracleRunner.MemCell(FrameBase + 0x18, 4, PointerTarget),
                new OracleRunner.MemCell(PointerTarget, 4, PointedWord),
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, null);
            TestContext.Out.WriteLine($"w1 := @b.0x18 {r.Outcome} {r.Diff}{r.UnsupportedReason}");
            TestContext.Out.WriteLine($"  micro W1=0x{r.Micro!.X[0]:X8}  functional W1=0x{r.Functional!.X[0]:X8}"
                + $"  (pointer=0x{PointerTarget:X8}, pointed word=0x{PointedWord:X8})");

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), r.Diff + r.UnsupportedReason);

            // State the ABSOLUTE expectation too, not just lane agreement. Two lanes can agree and
            // both be wrong, and "they match" would then read as a pass for the wrong reason.
            Assert.That(r.Micro!.X[0], Is.EqualTo(PointedWord),
                "the indirect load must follow the slot: a result equal to the POINTER itself "
                + "(0x" + PointerTarget.ToString("X8") + ") means the indirection was skipped");
        }

        /// <summary>
        /// The crash pair as the program runs it: load the pointer indirectly, then dereference it.
        /// </summary>
        /// <remarks>
        /// Run together because that is the sequence that faults on the real machine. R1 must hold
        /// the pointer read out of the slot and R2 the word it points at.
        /// </remarks>
        [Test]
        public void IndirectFrameLoadThenDereference_MatchesOnBothLanes()
        {
            byte[] code =
            {
                0x0C, 0xC5, 0x18,               // w1 := @b.0x18
                0x0D, 0xF4, 0x00,               // w2 := r1.(0x0)
            };

            OracleState seed = new OracleState();
            seed.B = FrameBase;

            // Three levels here: slot -> pointer -> pointer-to-data -> data, so that after the pair
            // R1 is an ADDRESS and R2 is the word at it, matching what the real code does before it
            // stores R2 into b.0x2C.
            const uint Level2 = 0x6800;
            const uint FinalWord = 0x0002BEEF;

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(FrameBase + 0x18, 4, PointerTarget),
                new OracleRunner.MemCell(PointerTarget, 4, Level2),
                new OracleRunner.MemCell(Level2, 4, FinalWord),
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, null, functionalInstructions: 2);
            TestContext.Out.WriteLine($"w1 := @b.0x18 ; w2 := r1.(0x0) {r.Outcome} {r.Diff}{r.UnsupportedReason}");
            TestContext.Out.WriteLine($"  micro W1=0x{r.Micro!.X[0]:X8} W2=0x{r.Micro!.X[1]:X8}"
                + $"  functional W1=0x{r.Functional!.X[0]:X8} W2=0x{r.Functional!.X[1]:X8}");

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), r.Diff + r.UnsupportedReason);
            Assert.That(r.Micro!.X[0], Is.EqualTo(Level2), "R1 must be the pointer read out of the slot");
            Assert.That(r.Micro!.X[1], Is.EqualTo(FinalWord), "R2 must be the word R1 points at");
        }
    }
}
