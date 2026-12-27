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
    /// MILESTONE 21 — the mechanism pin behind the retirement of TICK-MODEL
    /// INFERRED item 90 ("the 66411/65112 identity rewrite").
    /// </summary>
    /// <remarks>
    /// <para>Item 90 recorded a disagreement: the fn-5 carve relay
    /// (<c>E:\Dev\Ronny\NDInsight\SINTRAN\ND500\FN5-COMPLETION-STAGING-CARVE-RELAY-2026-08-17.md</c>)
    /// read the three <c>call 1000001755</c> sites at 1000067133, 1000067267
    /// and 1000065222 as IDENTITY rewrites - "A[100] unchanged", "the
    /// page-number identity overwrite of A[pA..]" - while the engine executed
    /// them as stores of ZERO. Adjudication: the ENGINE IS RIGHT and the relay
    /// misread one instruction.</para>
    /// <para>Sub 1000001755 takes its VALUE argument in R1. Its first
    /// instruction is <c>1000001763 w1 =: b.34</c>, and both of its store arms
    /// (<c>1000002343 w1 := b.34</c> then <c>h1 =: r.0</c>, and the word twin
    /// at 1000002360) write that local out under <c>dmof</c>. Immediately
    /// before each of the three "identity" calls the swapper executes a single
    /// byte, <c>0o204</c>, which the swapper disassembler prints as
    /// <c>bi1 clr</c>. The relay took that for an index-register clear and
    /// concluded "none touch r1".</para>
    /// <para>It is CLR R1. The disassembler names R1 in BI (bit) type "bi1";
    /// opcodes 0o204-0o207 are CLR R1-R4 - the functional CpuND500's own
    /// <c>Clr.cs:18</c> says "BIn CLR (bit register clear) Hex 0x0084 +
    /// (n-1)", and <c>DispatchMap500</c> maps 0x84-0x87 to microcode entry
    /// 000137B. The WIDTH comes off the listing
    /// (<c>E:\Dev\Repos\Ronny\ND110Compile\ND110Compile\uCode\CONT-STORE-10611.LISTING.TXT</c>
    /// line 97):</para>
    /// <code>000137/ ALU,FZRO ORD ORT JMPMAP PRF,EOP SLOW2 ST,SAVA ;</code>
    /// <para>There is NO TYP field on that word, so the ORD register write is
    /// the default 32 bits: CLR zeroes the WHOLE register regardless of the
    /// type prefix the assembler printed. (The float twin 000140B does carry
    /// TYP,F, which is what makes the absence meaningful.)</para>
    /// <para>So those three write-backs store 0 on purpose: the swapper is
    /// UNMAPPING the slot-1 page-table entries for every page it has just
    /// handed to slot 6 (66411) or slot 4 (65112) - ordinary pager behaviour.
    /// The discriminator is that the one 1755 call which must write a real
    /// value, the probe store at 1000067217, has NO <c>bi1 clr</c> in front of
    /// it and duly lands nonzero; so does the dir-build loop's call at
    /// 1000067006. Both arms are pinned end to end in
    /// <c>SwapperAttemptTests.SwapperN5Swap_Fn22B_SetConfig_ThroughJumpgTable</c>.</para>
    /// <para>Full adjudication:
    /// <c>E:\Dev\Ronny\ND500UC\docs\CARVE-ANSWER-ITEMS-89-90-ADJUDICATION-2026-08-18.md</c></para>
    /// </remarks>
    [TestFixture]
    public class ClrR1UnmapWriteBackTests
    {
        private const byte ClrR1 = 0x84;            // 0o204 - "bi1 clr" in the swapper listing
        private const byte ClrR2 = 0x85;            // 0o205 - "bi2 clr"
        private const byte IncrW1 = 0x54;           // W1 + <byte>  (used as a harmless carrier)

        private static OracleState Seed()
        {
            OracleState s = new OracleState
            {
                L = 0x00051111,
                B = 0x6000,
                R = 0x6800,
            };
            // Deliberately WIDE, non-byte-sized values: if CLR only cleared a
            // byte or a bit the residue would show.
            s.X[0] = 0xDEADBEEF;                    // R1
            s.X[1] = 0xCAFEF00D;                    // R2
            s.X[2] = 0x33333333;                    // R3
            s.X[3] = 0x44444444;                    // R4
            return s;
        }

        /// <summary>
        /// CLR R1 (0o204) zeroes ALL 32 bits of R1 and leaves R2-R4 alone -
        /// on the microword engine AND the functional CpuND500. This is the
        /// single instruction the fn-5 carve relay misread; entry 000137B
        /// carries no TYP field, so the ORD write is word-wide.
        /// </summary>
        [Test]
        public void ClrR1_ZeroesWholeRegister_BothEnginesAgree()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("clr r1/r2");
            tally.Count("clr r1", OracleRunner.RunBoth(new byte[] { ClrR1 }, Seed(), functionalInstructions: 1));
            tally.Count("clr r2", OracleRunner.RunBoth(new byte[] { ClrR2 }, Seed(), functionalInstructions: 1));
            tally.AssertAndPrint();

            OracleState after = OracleRunner.RunMicroOnly(new byte[] { ClrR1 }, Seed(), null, null, out _,
                microCompletions: 1);
            Assert.That(after.X[0], Is.Zero,
                "CLR R1 (0o204) zeroes the WHOLE of R1 - 000137B has no TYP field, so ORD writes 32 bits");
            Assert.That(after.X[1], Is.EqualTo(0xCAFEF00Du), "CLR R1 must not touch R2");
            Assert.That(after.X[2], Is.EqualTo(0x33333333u), "CLR R1 must not touch R3");
            Assert.That(after.X[3], Is.EqualTo(0x44444444u), "CLR R1 must not touch R4");
        }

        /// <summary>
        /// The other half of the refutation: WITHOUT the 0o204 byte R1 keeps
        /// its value across the instruction that precedes the call in the
        /// swapper. So the zero the fn-5 run observes is produced by
        /// <c>bi1 clr</c> and by nothing else - it is not a lost value on an
        /// engine operand path.
        /// </summary>
        [Test]
        public void WithoutClr_R1_SurvivesTheInstructionBeforeTheCall()
        {
            OracleState after = OracleRunner.RunMicroOnly(new byte[] { IncrW1, 0x01 }, Seed(), null, null, out _,
                microCompletions: 1);
            Assert.That(after.X[0], Is.EqualTo(0xDEADBEF0u),
                "R1 survives an ordinary instruction - only CLR R1 zeroes it");
        }
    }
}
