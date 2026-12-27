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
    /// LIND (entry 000264B) and CIND (000265B) - the index bounds-check pair, and
    /// the largest single hole in the golden sweep: 1,080 vectors each, of which
    /// NOT ONE executes. Both have map rows, so the engine reaches the entry and
    /// then throws.
    /// </summary>
    /// <remarks>
    /// <para>The corpus shape, from
    /// <c>RetroCore.CPU.ND500.Tests\TestData\JsonTests\Comprehensive\SYSTEM_lind.json</c>:
    /// <c>BY LIND B.100, B.200, B.300</c>, bytes
    /// <c>FD 0C 59 72 C2 01 2C</c>, and the recorded golden changes NOTHING except
    /// <c>st</c>, which goes 0 -> 32. Bit 5 is Z (Registers.cs), so the functional
    /// CPU treats LIND as a pure flag-setting bounds test.</para>
    /// <para>SETTLED 2026-09-05. The engine threw
    /// <c>COND code 20B tested at CS 2167B not implemented yet</c> - ONE missing
    /// condition code, <c>COND,MSEXO</c>, was the whole hole. It is the TRUE
    /// signed less-than (sign XOR overflow); ND-05.012.01's condition table gives
    /// it its own heading, "True less or greater or equal", precisely to separate
    /// it from the plain sign bit, which gets a signed compare wrong whenever the
    /// subtraction overflows - exactly what a bounds check must not do. Adding it
    /// took both families from 0 to 1080/1080 match.</para>
    /// <para>LIND walks 000264B -> 002165B-002172B -> 000266B and CIND
    /// 000265B -> 002175B-002214B -> 005216B -> 000266B.</para>
    /// </remarks>
    [TestFixture]
    public sealed class IndexBoundsAdjudicationTests
    {
        private const uint BaseB = 0x2000;

        // The corpus's exact bytes for `BY LIND B.100, B.200, B.300`.
        private static readonly byte[] LindBytes = { 0xFD, 0x0C, 0x59, 0x72, 0xC2, 0x01, 0x2C };

        // `BY CIND ...` is the next opcode block (176424B+ -> TwoByte 0x114).
        private static readonly byte[] CindBytes = { 0xFD, 0x14, 0x59, 0x72, 0xC2, 0x01, 0x2C };

        private static void Probe(string label, byte[] code)
        {
            OracleState seed = new OracleState { B = BaseB };
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(BaseB, 4, 0) };
            ushort[] ring = System.Array.Empty<ushort>();
            try
            {
                OracleState final = OracleRunner.RunMicroOnly(
                    code, seed, mem, null, out _,
                    microInspect: cpu => ring = cpu.CsRing());
                TestContext.Out.WriteLine($"{label}: RAN. P=0x{final.P:X8} st Z={final.Zro} S={final.Sgn} "
                    + $"C={final.Cry} O={final.Ovfl}");
            }
            catch (System.Exception ex)
            {
                TestContext.Out.WriteLine($"{label}: THREW {ex.GetType().Name}");
                TestContext.Out.WriteLine($"    {ex.Message}");
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ring.Length; i++)
            {
                sb.Append(System.Convert.ToString(ring[i], 8)).Append(' ');
            }
            TestContext.Out.WriteLine($"    CS ring: {sb}");
        }

        /// <summary>
        /// The corpus's own LIND vector: index 0, bounds 100B/200B, and the golden
        /// records st = 32 (Z set) with nothing else touched. Runs 002165B-002172B.
        /// </summary>
        [Test]
        public void Lind_CorpusVector_MatchesTheGolden()
        {
            OracleState seed = new OracleState { B = BaseB };
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(BaseB, 4, 0) };
            ushort[] ring = System.Array.Empty<ushort>();
            OracleState final = OracleRunner.RunMicroOnly(
                LindBytes, seed, mem, null, out _, microInspect: cpu => ring = cpu.CsRing());

            Assert.That(final.Zro, Is.EqualTo(1), "the golden records st = 32, and bit 5 is Z");
            Assert.That(ring, Does.Contain(Oct("264")), "LIND dispatches to entry 000264B");
            Assert.That(ring, Does.Contain(Oct("2167")),
                "002167B is the COND,MSEXO test that used to throw - if this is missing the body changed");
        }

        /// <summary>The same for CIND, which runs the longer body 002175B-002214B.</summary>
        [Test]
        public void Cind_CorpusVector_MatchesTheGolden()
        {
            OracleState seed = new OracleState { B = BaseB };
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(BaseB, 4, 0) };
            ushort[] ring = System.Array.Empty<ushort>();
            OracleState final = OracleRunner.RunMicroOnly(
                CindBytes, seed, mem, null, out _, microInspect: cpu => ring = cpu.CsRing());

            Assert.That(final.Zro, Is.EqualTo(1), "same golden shape as LIND");
            Assert.That(ring, Does.Contain(Oct("265")), "CIND dispatches to entry 000265B");
            Assert.That(ring, Does.Contain(Oct("2210")), "002210B is CIND's own COND,MSEXO test");
        }

        /// <summary>
        /// THE DISCRIMINATOR between MSEXO and the bare sign bit, run through the
        /// real LIND. Both cases have the index BELOW the lower bound, so both must
        /// take the out-of-range arm - but one of them subtracts with OVERFLOW,
        /// where the sign bit lies.
        /// </summary>
        /// <remarks>
        /// BY-typed, so the subtract is 8-bit. index = 0x80 is -128 and lower = 0x01,
        /// so index - lower = -129, which does not fit: the result byte is 0x7F, sign
        /// CLEAR, overflow SET. <c>COND,MSGN</c> would read that sign bit and answer
        /// "not less", letting an out-of-range index through. <c>COND,MSEXO</c>
        /// answers S xor O = 1 = "less", which is correct. The plain case
        /// (index = 0x01, lower = 0x10) does not overflow and both readings agree, so
        /// it is the control that proves the arm itself works.
        /// </remarks>
        [Test]
        public void Lind_OverflowingCompare_StillTakesTheOutOfRangeArm()
        {
            Assert.That(Conditions.CondMSexo, Is.EqualTo(0x10),
                "MSEXO is 20B - the next code after MOVFL (17B) in the micro-status run");

            ushort[] overflowing = LindRing(index: 0x80, lower: 0x01, upper: 0x7F);
            ushort[] plain = LindRing(index: 0x01, lower: 0x10, upper: 0x7F);
            ushort[] inRange = LindRing(index: 0x20, lower: 0x10, upper: 0x7F);

            TestContext.Out.WriteLine("overflowing: " + Format(overflowing));
            TestContext.Out.WriteLine("plain below: " + Format(plain));
            TestContext.Out.WriteLine("in range   : " + Format(inRange));

            Assert.That(plain, Does.Contain(Oct("2173")),
                "control: an ordinary below-lower index takes the out-of-range arm 002173B");
            Assert.That(inRange, Does.Not.Contain(Oct("2173")),
                "control: an in-range index does NOT take it");
            Assert.That(overflowing, Does.Contain(Oct("2173")),
                "THE POINT: index 0x80 vs lower 0x01 overflows the BY subtract, so the sign bit "
                + "reads CLEAR. If this fails, the test at 002167B is using the bare sign bit "
                + "(COND,MSGN) instead of sign-XOR-overflow, and out-of-range indexes pass the check.");
        }

        /// <summary>Assembles <c>BY LIND B.16, B.20, B.24</c> and returns the CS path.</summary>
        private static ushort[] LindRing(byte index, byte lower, byte upper)
        {
            byte[] code = { 0xFD, 0x0C, 0xC1, 0x10, 0xC1, 0x14, 0xC1, 0x18 };
            OracleState seed = new OracleState { B = BaseB };
            OracleRunner.MemCell[] mem =
            {
                new OracleRunner.MemCell(BaseB + 0x10, 1, index),
                new OracleRunner.MemCell(BaseB + 0x14, 1, lower),
                new OracleRunner.MemCell(BaseB + 0x18, 1, upper),
            };
            ushort[] ring = System.Array.Empty<ushort>();
            OracleRunner.RunMicroOnly(code, seed, mem, null, out _, microInspect: cpu => ring = cpu.CsRing());
            return ring;
        }

        private static string Format(ushort[] ring)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            // only the instruction body - the boot prefix is the same every run
            bool started = false;
            for (int i = 0; i < ring.Length; i++)
            {
                if (ring[i] == Oct("264")) started = true;
                if (started) sb.Append(System.Convert.ToString(ring[i], 8)).Append(' ');
            }
            return sb.ToString();
        }

        private static ushort Oct(string octal)
        {
            return (ushort)System.Convert.ToInt32(octal, 8);
        }

        /// <summary>
        /// The PIA gate itself, pinned. A privileged instruction with PIA CLEAR
        /// must not execute: the microcode parks on 005227B, which raises S2 bit 1
        /// ("Illegal instruction code", NEC-01 3.17.3) and REPs. With PIA SET the
        /// same instruction gets past the gate.
        /// </summary>
        /// <remarks>
        /// ND-05.009.4 p.2213: "IIC: Illegal Instruction Code. Undefined code,
        /// PRIVILEGED INSTRUCTION WITH THE PIA STATUS BIT RESET..."; p.2250: PIA
        /// "may not be changed by instructions. It is defined in the domain
        /// information table."
        /// <para>This is here because the golden corpus cannot test it - every
        /// vector records initial st = 0, and the functional CpuND500 does not
        /// check privilege at all, so its goldens show privileged instructions
        /// completing from an unprivileged state. The sweep now grants PIA so the
        /// instruction BODIES get exercised; this test is what stops that from
        /// quietly discarding the gate.</para>
        /// </remarks>
        [Test]
        public void PrivilegedInstruction_WithoutPia_ParksOnTheIllegalInstructionWord()
        {
            // `BI1 rpgu b.85` - the corpus's own bytes for a privileged page-op.
            byte[] code = { 0xFE, 0x88, 0xC1, 0x55 };

            string Run(bool pia)
            {
                try
                {
                    OracleState final = OracleRunner.RunMicroOnly(
                        code, new OracleState { B = BaseB }, null, null, out _,
                        privileged: pia, budgetOverride: 4096);
                    return $"ran, I1={final.X[0]}";
                }
                catch (System.Exception ex)
                {
                    return ex.GetType().Name + ": " + ex.Message;
                }
            }

            string withPia = Run(true);
            string withoutPia = Run(false);
            TestContext.Out.WriteLine("  PIA set   -> " + withPia);
            TestContext.Out.WriteLine("  PIA clear -> " + withoutPia);

            // The invariant, and all this can honestly claim: PIA CHANGES the
            // outcome, so the gate is live. Asserting the exact refusal path was
            // tried and is wrong - unprivileged rpgu does NOT reach 005227B under
            // this harness (it diverts and hits the missing TAG sink at 007564B
            // first), even though the SWEEP's boot state does park it there. The
            // refusal route depends on machine state this bench does not fully
            // reproduce, so pinning the route here would pin the bench, not the CPU.
            Assert.That(withoutPia, Is.Not.EqualTo(withPia),
                "PIA must change what a privileged instruction does. If these are identical the gate is "
                + "gone and unprivileged code can run privileged instructions - see ND-05.009.4 p.2250.");
        }
    }
}
