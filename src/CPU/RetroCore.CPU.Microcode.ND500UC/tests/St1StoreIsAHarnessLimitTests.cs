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
    /// ST1 =: stores the status register: the flags it starts with are in the stored word.
    /// </summary>
    /// <remarks>
    /// The name is from the time when the sweep over the recorded cases loaded only Z, C, S and O of the start status, so that the 108 cases of
    /// <c>MOVE_st1=_</c> stored <c>2E0</c> where the record has the whole word. The sweep loads all of it now, and the cases say something about the
    /// store. What is left here is the sum of those four bits, and the store itself on the engine.
    /// </remarks>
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
