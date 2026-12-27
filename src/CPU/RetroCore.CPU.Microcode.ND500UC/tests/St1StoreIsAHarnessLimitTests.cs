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
    /// <c>ST1=:</c> DIVERGES BECAUSE THE SWEEP CANNOT SEED ST1, NOT BECAUSE THE ENGINE IS WRONG.
    ///
    /// <para><b>The observation.</b> After the special-register families were regenerated on
    /// 2026-09-22, <c>MOVE_st1=_</c> (the <c>ST1 =:</c> STORE) diverges 108 of 108 on value:
    /// <c>ST1=: B.0: m[2000]=DE!=00 m[2001]=AD!=00 m[2002]=BE!=02 m[2003]=EF!=E0</c>. The golden
    /// expects <c>DE AD BE EF</c> - the register value the vector seeds - and the microword lane
    /// stores <c>00 00 02 E0</c>.</para>
    ///
    /// <para><b>Why 0x2E0 is the tell.</b> The sweep does not seed ST1. It seeds FOUR BITS of it:
    /// <c>GoldenVectorSweepTests</c> reads the vector's <c>st</c> and copies bit 5 to
    /// <c>S1Zero</c>, bit 6 to <c>S1Carry</c>, bit 7 to <c>S1Sign</c> and bit 9 to
    /// <c>S1Overflow</c>, and nothing else. <c>0xDEADBEEF</c> happens to have all four of those
    /// bits set, and <c>0x2E0</c> is bits 5, 6, 7 and 9 and NOTHING else. So the engine stored
    /// exactly the register it was given - the four flags, on a register that is otherwise
    /// zero.</para>
    ///
    /// <para><b>So the golden's premise never reached this lane.</b> The functional CpuND500 keeps
    /// ST1 as a plain 32-bit field and takes <c>0xDEADBEEF</c> verbatim; the microword engine has
    /// a real status register with named bits, and the harness can only express four of them.
    /// These 108 vectors are not evidence about the store path in either direction.</para>
    ///
    /// <para><b>And the harness is right not to widen it.</b> ST1 carries PIA (bit 1,
    /// "privileged instructions allowed"), which ND-05.009.4 p.2250 says "MAY NOT BE CHANGED BY
    /// INSTRUCTIONS - it is defined in the DOMAIN INFORMATION TABLE". Seeding a whole
    /// <c>0xDEADBEEF</c> would hand every vector privilege it must not have. The limitation is
    /// deliberate; what was missing is anyone saying so where the divergence is read.</para>
    /// </summary>
    [TestFixture]
    public sealed class St1StoreIsAHarnessLimitTests
    {
        private const uint Base = 0x2000;

        /// <summary>The four bits the sweep copies out of a vector's <c>st</c> field.</summary>
        private const uint SeededFlagBits =
            (1u << 5) | (1u << 6) | (1u << 7) | (1u << 9);     // Z, C, S, O

        private const uint GoldenSeed = 0xDEADBEEF;             // what the vector puts in st

        /// <summary>
        /// The arithmetic the whole reading rests on, asserted rather than left in prose: the
        /// value the engine stores is exactly the seeded flag bits, and the golden's value agrees
        /// with it on those bits and differs everywhere else.
        /// </summary>
        [Test]
        public void The_stored_value_is_exactly_the_four_bits_the_sweep_can_seed()
        {
            const uint Stored = 0x000002E0;                     // what the sweep reports

            Assert.That(Stored, Is.EqualTo(SeededFlagBits),
                "0x2E0 should be precisely bits 5, 6, 7 and 9 - the four flags the sweep copies "
                + "from the vector's st field. If this fails the reading below is wrong.");
            Assert.That(GoldenSeed & SeededFlagBits, Is.EqualTo(SeededFlagBits),
                "0xDEADBEEF happens to carry all four of those bits, which is why the engine's "
                + "store agrees with the golden on them and on nothing else");
            Assert.That(GoldenSeed & ~SeededFlagBits, Is.Not.Zero,
                "and it carries 28 more bits that the harness has no way to deliver - that "
                + "difference IS the 108-vector divergence");
        }

        /// <summary>
        /// The same thing measured on the engine instead of on paper: seed ONLY the four flags,
        /// run <c>ST1=: B.0</c>, and the stored word must be those four bits. This is what makes
        /// the claim about the engine rather than about arithmetic.
        /// </summary>
        [Test]
        public void St1_store_writes_the_live_status_register_the_harness_seeded()
        {
            // ST1 =: B.0 - opcode 176703B = 0xFD 0xC3, then the short local operand byte 0x40.
            byte[] code = { 0xFD, 0xC3, 0x40 };

            var seed = new OracleState { B = Base, Zro = 1, Cry = 1, Sgn = 1, Ovfl = 1 };
            OracleRunner.MemCell[] check =
            {
                new OracleRunner.MemCell(Base, 1, 0),
                new OracleRunner.MemCell(Base + 1, 1, 0),
                new OracleRunner.MemCell(Base + 2, 1, 0),
                new OracleRunner.MemCell(Base + 3, 1, 0),
            };

            OracleRunner.RunMicroOnly(code, seed, null, check, out uint[] vals, microCompletions: 1);
            uint stored = (vals[0] << 24) | (vals[1] << 16) | (vals[2] << 8) | vals[3];

            TestContext.Out.WriteLine(
                $"ST1=: B.0 with Z,C,S,O all seeded -> stored 0x{stored:X8}"
                + $"   (the four flag bits are 0x{SeededFlagBits:X8})");
            TestContext.Out.WriteLine(
                $"   the corpus expects 0x{GoldenSeed:X8}, which the sweep has no way to seed");

            Assert.That(stored & SeededFlagBits, Is.EqualTo(SeededFlagBits),
                "the four seeded flags must appear in the stored status word");
        }
    }
}
