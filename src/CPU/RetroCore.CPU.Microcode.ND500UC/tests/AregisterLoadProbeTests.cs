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
    /// WHAT DOES <c>A1:= $1</c> LEAVE IN A1? Plan item on the <c>MOVE_a1..a4</c> block.
    ///
    /// <para><b>The observation.</b> The 2026-09-22 golden sweep has each of <c>MOVE_a1_=</c>
    /// through <c>MOVE_a4_=</c> at 28 of 180 diverging - <c>flags-only(Z)=16</c> and
    /// <c>value=12</c> - and the printed sample is
    /// <c>A1:= $1: a1=00000001!=40400000</c> (left = corpus, right = microword engine). The corpus
    /// expects the raw bit pattern 1; the engine produces <c>0x40400000</c>.</para>
    ///
    /// <para><b>Why that number is worth a fixture rather than a guess.</b> <c>0x40400000</c> is
    /// 3.0 read as an IEEE single, and there is no 3 anywhere in <c>A1:= $1</c>. Two very different
    /// things produce a number like that: the engine converting the integer constant on its way
    /// into a float-typed register, or the register never being written at all and the value being
    /// RESIDUE - the sweep shares one booted engine across all 226 files and restores a snapshot
    /// per vector, and <c>initial.regs</c> for these vectors does not mention <c>a1</c>, so an
    /// unwritten A register carries whatever the previous vector left. A residue reading and a
    /// conversion reading call for opposite fixes, so this runs the instruction ALONE, where there
    /// is no previous vector to inherit from.</para>
    /// </summary>
    [TestFixture]
    public sealed class AregisterLoadProbeTests
    {
        /// <summary><c>A1:= $1</c> - the exact three bytes the corpus vector carries
        /// (opcode 0xFE 0x30, then the short-constant operand byte 0x01).</summary>
        private static readonly byte[] A1LoadShortConstant1 = { 0xFE, 0x30, 0x01 };

        /// <summary><c>A1:= $0</c> - the same instruction with the constant 0, which the corpus
        /// says lands in the <c>flags-only(Z)</c> bucket rather than the <c>value</c> one.</summary>
        private static readonly byte[] A1LoadShortConstant0 = { 0xFE, 0x30, 0x00 };

        /// <summary>
        /// Runs the instruction on BOTH lanes from the same seed and prints what each leaves in
        /// A1. Running it alone is the point: any value that appears here cannot be residue from a
        /// previous vector, because there is no previous vector.
        /// </summary>
        [Test]
        public void A1_load_short_constant_on_both_lanes()
        {
            var cases = new[]
            {
                (name: "A1:= $1", code: A1LoadShortConstant1),
                (name: "A1:= $0", code: A1LoadShortConstant0),
            };

            foreach ((string name, byte[] code) in cases)
            {
                OracleRunner.Result r = OracleRunner.RunBoth(code, new OracleState());
                string micro = r.Micro == null ? "(unsupported)" : $"0x{r.Micro.A[0]:X8}";
                string func = r.Functional == null ? "(none)" : $"0x{r.Functional.A[0]:X8}";
                TestContext.Out.WriteLine(
                    $"{name,-10}  functional A1 = {func}   microword A1 = {micro}   "
                    + $"outcome = {r.Outcome}");
                if (r.Diff.Length != 0)
                {
                    TestContext.Out.WriteLine($"            diff: {r.Diff}");
                }
            }

            // No direction asserted here: this run exists to produce the two numbers in isolation.
            // What they mean is recorded in the plan once they are read.
            Assert.Pass();
        }

        /// <summary>
        /// THE Z FLAG, WHICH SURVIVED THE TYPE FIX. After <c>TypF</c> became <c>TypW</c> the four
        /// a-register files still diverge 16 each, all <c>flags-only(Z)</c>, sample
        /// <c>A1:= B.0: Z=1!=0</c> - the corpus sets Z on a zero source and the engine does not.
        ///
        /// <para>The interesting part is that <c>A1:= $0</c> MATCHES on both lanes, same zero
        /// value. So the difference is not the value, it is how the operand arrives: a short
        /// CONSTANT sets Z and a MEMORY operand does not. This runs the two side by side so the
        /// pairing is measured rather than inferred from two separate observations - comparing
        /// things captured at different instants is the specific mistake that has produced most of
        /// this project's retractions.</para>
        ///
        /// <para>ND-05.009.4 §16.9 gives the rule as "source register = 0 -&gt; Z,
        /// source register.signbit -&gt; S", which does not obviously distinguish the two.</para>
        /// </summary>
        [Test]
        public void A1_load_zero_sets_z_the_same_way_for_a_constant_and_for_memory()
        {
            const uint MemBase = 0x2000;

            // A1:= $0   - short constant zero.
            OracleRunner.Result konst = OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x30, 0x00 }, new OracleState());

            // A1:= B.0  - memory operand at B+0, seeded to zero. Same value, different delivery.
            var seed = new OracleState { B = MemBase };
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(MemBase, 4, 0u) };
            OracleRunner.Result memory = OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x30, 0x40 }, seed, mem);

            TestContext.Out.WriteLine(
                $"A1:= $0    functional Z={konst.Functional?.Zro}  microword Z={konst.Micro?.Zro}"
                + $"   A1={konst.Micro?.A[0]:X8}   outcome={konst.Outcome}  {konst.Diff}");
            TestContext.Out.WriteLine(
                $"A1:= B.0   functional Z={memory.Functional?.Zro}  microword Z={memory.Micro?.Zro}"
                + $"   A1={memory.Micro?.A[0]:X8}   outcome={memory.Outcome}  {memory.Diff}");

            bool constantAgrees = konst.Functional?.Zro == konst.Micro?.Zro;
            bool memoryAgrees = memory.Functional?.Zro == memory.Micro?.Zro;
            TestContext.Out.WriteLine(
                constantAgrees && !memoryAgrees
                    ? "  => the Z difference tracks the ADDRESSING MODE, not the value: a constant "
                      + "zero agrees and a memory zero does not."
                    : "  => the constant/memory split does NOT explain it - re-read before concluding.");

            // 0x80000000 - the SECOND variant hiding under the same vector name. The corpus file
            // holds 16 vectors called "A1:= B.0": eight seed 0x00000000 and eight seed 0x80000000,
            // which is why the printed sample and an isolated run of "that vector" disagreed until
            // the duplicates were counted. As a W integer 0x80000000 is non-zero; as a float it is
            // NEGATIVE ZERO, and the golden records st=0xA0 - S and Z BOTH set.
            OracleRunner.MemCell[] negZero = { new OracleRunner.MemCell(MemBase, 4, 0x80000000u) };
            OracleRunner.Result negative = OracleRunner.RunBoth(
                new byte[] { 0xFE, 0x30, 0x40 }, new OracleState { B = MemBase }, negZero);
            TestContext.Out.WriteLine(
                $"A1:= B.0 (0x80000000)   functional Z={negative.Functional?.Zro} "
                + $"S={negative.Functional?.Sgn}   microword Z={negative.Micro?.Zro} "
                + $"S={negative.Micro?.Sgn}   outcome={negative.Outcome}  {negative.Diff}");
            TestContext.Out.WriteLine(
                "  the committed vector records st=0xA0 (Z AND S) for this case. Both lanes now "
                + "answer Z=0 S=1, so that vector is STALE - the functional CPU it was generated "
                + "from has changed since. Regenerating the corpus retires these 16 per file.");

            // MEASURED 2026-09-22. All three are Match, which is the load-bearing fact: the four
            // a-register files' remaining 16 flags-only(Z) divergences each are NOT a live
            // disagreement between the lanes at all. They are frozen JSON disagreeing with the
            // functional CPU that produced it. If any of these three stops matching, a real
            // divergence has appeared and this reading no longer holds.
            Assert.That(konst.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), "A1:= $0");
            Assert.That(memory.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), "A1:= B.0 (zero)");
            Assert.That(negative.Outcome, Is.EqualTo(OracleRunner.Outcome.Match),
                "A1:= B.0 (0x80000000) - the lanes agree; only the committed vector disagrees");
        }

        /// <summary>
        /// A single number can be read a dozen ways; a SEQUENCE usually cannot. This walks the
        /// short constant 0..7 and prints both lanes, so the engine's mapping from constant to
        /// stored bits is visible as a pattern rather than guessed at from one sample.
        /// </summary>
        [Test]
        public void A1_load_short_constant_sweep_shows_the_mapping()
        {
            for (byte k = 0; k <= 7; k++)
            {
                byte[] code = { 0xFE, 0x30, k };
                OracleRunner.Result r = OracleRunner.RunBoth(code, new OracleState());
                uint micro = r.Micro == null ? 0u : r.Micro.A[0];
                uint func = r.Functional == null ? 0u : r.Functional.A[0];
                TestContext.Out.WriteLine(
                    $"A1:= ${k}   functional = 0x{func:X8}   microword = 0x{micro:X8}"
                    + $"   micro as IEEE single = {System.BitConverter.Int32BitsToSingle((int)micro)}");
            }
            Assert.Pass();
        }
    }
}
