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
    /// LOOP general step (ND-05.009.4 13.6), entry 000314B (int) - the family the
    /// 2026-09-04 opcode-map fill added and the golden sweep then reported as
    /// diverging on all 780 of its vectors, on the Z flag alone.
    /// </summary>
    /// <remarks>
    /// <para>The corpus cannot settle that on its own: all 780 vectors are the same
    /// five instruction shapes (<c>LOOP B.10, 1, 100, 0x1000</c> in BY/H/W/F/D)
    /// with 180-ish different flag SEEDS, and every one records final
    /// <c>st = 0</c>. The functional <c>Loop.cs</c> says "Data status bits:
    /// Unaffected" and writes none, so its golden can only ever say Z=0.</para>
    /// <para>The manual disagrees with the functional CPU. §13.6's data-status
    /// table is <c>modified index = 0 -&gt; Z</c> and
    /// <c>modified index.signbit -&gt; S</c>, and the microcode agrees with the
    /// manual: the body's add
    /// <c>002277B ALU,A+B A,AM#20 B,AM#31 D,AM#20 ORT ... ST,SAVA</c> carries
    /// ST,SAVA on exactly that sum.</para>
    /// <para>These tests measure the microword engine against the MANUAL, on
    /// values the corpus never varies, so the two readings can be told apart:
    /// a flag that is correct-and-present looks different from a flag that is
    /// stuck on.</para>
    /// </remarks>
    [TestFixture]
    public sealed class LoopGeneralAdjudicationTests
    {
        private const uint BaseB = 0x6000;
        private const uint Index = BaseB + 0x0A;        // the `B.10` operand

        /// <summary>
        /// Assembles <c>W LOOP B.10, $step, $limit, :B disp</c>.
        /// Opcode 176457B = 0xFD2F (the :B word form).
        /// </summary>
        private static byte[] Program(int step, int limit, byte disp)
        {
            return new byte[]
            {
                0xFD, 0x2F,                                     // W LOOP:B
                0xC1, 0x0A,                                     // op1 <index/rw/W> = B.10
                0xCF, (byte)(step >> 24), (byte)(step >> 16), (byte)(step >> 8), (byte)step,     // $step (0CFH = 32-bit immediate)
                0xCF, (byte)(limit >> 24), (byte)(limit >> 16), (byte)(limit >> 8), (byte)limit,   // $limit
                disp,                                           // :B trailing displacement
            };
        }

        private static OracleState Seed()
        {
            return new OracleState { B = BaseB };
        }

        /// <summary>
        /// The discriminator. Index 5 + step 1 = 6, which is neither zero nor
        /// negative, so the manual's rule says Z=0 and S=0. If the engine's Z is
        /// a correct flag it reads 0 here; if the sweep's 780 divergences came
        /// from a stuck or miscomputed flag, it reads 1.
        /// </summary>
        [Test]
        public void Loop_ModifiedIndexNonZero_ClearsZ()
        {
            byte[] code = Program(1, 100, 0x10);
            OracleRunner.MemCell[] seed = { new OracleRunner.MemCell(Index, 4, 5) };
            OracleRunner.MemCell[] check = { new OracleRunner.MemCell(Index, 4, 0) };
            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals);

            Assert.That(vals[0], Is.EqualTo(6u), "index := index + step (002277B)");
            Assert.That(final.Zro, Is.EqualTo(0), "modified index 6 is not zero, so Z=0 (13.6 data status)");
            Assert.That(final.Sgn, Is.EqualTo(0), "modified index 6 is positive, so S=0");
        }

        /// <summary>Index -1 + step 1 = 0: the manual's Z=1 case.</summary>
        [Test]
        public void Loop_ModifiedIndexZero_SetsZ()
        {
            byte[] code = Program(1, 100, 0x10);
            OracleRunner.MemCell[] seed = { new OracleRunner.MemCell(Index, 4, 0xFFFFFFFF) };
            OracleRunner.MemCell[] check = { new OracleRunner.MemCell(Index, 4, 0) };
            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals);

            Assert.That(vals[0], Is.EqualTo(0u), "index := -1 + 1 = 0");
            Assert.That(final.Zro, Is.EqualTo(1), "modified index is zero, so Z=1");
        }

        /// <summary>Index -5 + step 1 = -4: the manual's S=1 case.</summary>
        [Test]
        public void Loop_ModifiedIndexNegative_SetsS()
        {
            byte[] code = Program(1, 100, 0x10);
            OracleRunner.MemCell[] seed = { new OracleRunner.MemCell(Index, 4, 0xFFFFFFFB) };
            OracleRunner.MemCell[] check = { new OracleRunner.MemCell(Index, 4, 0) };
            OracleState final = OracleRunner.RunMicroOnly(code, Seed(), seed, check, out uint[] vals);

            Assert.That(vals[0], Is.EqualTo(0xFFFFFFFCu), "index := -5 + 1 = -4");
            Assert.That(final.Zro, Is.EqualTo(0), "not zero");
            Assert.That(final.Sgn, Is.EqualTo(1), "modified index is negative, so S=1");
        }

        /// <summary>
        /// The branch itself, which the corpus DOES exercise and which matched on
        /// all 780 vectors: with step &gt; 0 and index still below the limit, the
        /// displacement is taken; past the limit, control falls through.
        /// </summary>
        [Test]
        public void Loop_BranchDecision_FollowsTheLimit()
        {
            // 5 + 1 = 6, limit 100: still looping, so P = instruction start + disp.
            byte[] code = Program(1, 100, 0x10);
            OracleRunner.MemCell[] seed = { new OracleRunner.MemCell(Index, 4, 5) };
            OracleState looping = OracleRunner.RunMicroOnly(code, Seed(), seed, null, out _);
            Assert.That(looping.P, Is.EqualTo(OracleRunner.Program + 0x10), "loop taken: P = start + displacement");

            // 100 + 1 = 101, limit 100: done, so P = the next instruction.
            OracleRunner.MemCell[] done = { new OracleRunner.MemCell(Index, 4, 100) };
            OracleState exit = OracleRunner.RunMicroOnly(code, Seed(), done, null, out _);
            Assert.That(exit.P, Is.EqualTo(OracleRunner.Program + 15), "loop finished: P = the next instruction (15 bytes)");
        }
    }
}
