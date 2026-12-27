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
    /// The double store that writes NC-A06's chain head, run on both lanes with a known 8-byte value.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists (plan item T2.2a, 2026-09-27)</b></para>
    /// NC-A06 dies on the microword lane because a chain head is wrong. Traced end to end, the head
    /// arrives like this:
    /// <code>
    /// 080004AD: 28 C1 48   d1 =: b.0x48      B=0x5C, so this writes logical 0xA4
    /// 080004B0: call $0x8024C85,$0x5,b.0x38,b.0x48,...   the descriptor goes on as an argument
    /// </code>
    /// A physical write watch on that cell names this instruction as the writer of the bad value:
    /// <c>val=0x10003E30 instr=0x080004AD opcode=50B</c>, and it is the LAST write before the call.
    /// So <c>0x10003E30</c> is the HIGH WORD of an 8-byte value stored out of D1 - the program uses a
    /// double store to move a two-word descriptor, not to move a float.
    /// <para><b>What is being tested, and why it is the prime suspect</b></para>
    /// A double store that mishandles its two halves - wrong order, wrong width, one half dropped -
    /// corrupts exactly this pointer. There is direct precedent on the sibling lane: the ND-5000
    /// microword decoder had no arm for the <c>0xCC</c> double constant, so no domain there got past
    /// its first double constant until it was fixed. The same family of defect on this lane would
    /// produce a plausible-looking but wrong descriptor.
    /// <para><b>The bytes are NC's own</b></para>
    /// <c>28 C1 48</c> is copied from <c>nc-a06.dom</c>, not hand-assembled, so this tests the
    /// encoding the machine actually executes rather than my reading of the manual.
    /// <para><b>Either outcome advances it</b></para>
    /// If the lanes disagree, that is the defect and it sits one instruction from the fault's origin.
    /// If they agree, the double store is sound and the wrong value was already in D1 - which moves
    /// the question to whatever loaded it, reached honestly rather than assumed.
    /// </remarks>
    [TestFixture]
    public class NcDoubleDescriptorStoreOracleTests
    {
        /// <summary>Frame base; everything stays below 0x10000, the oracle memory's size.</summary>
        private const uint FrameBase = 0x5000;

        /// <summary>Byte offset the real instruction stores at.</summary>
        private const uint StoreOffset = 0x48;

        /// <summary>
        /// High word of the descriptor - the half that becomes the chain head on the real machine.
        /// </summary>
        private const uint DescriptorHigh = 0x10003E30;

        /// <summary>
        /// Low word of the descriptor, deliberately unlike the high word so a swap is visible.
        /// </summary>
        private const uint DescriptorLow = 0x0000ABCD;

        /// <summary>
        /// The double store writes both halves, in the order the descriptor expects, on both lanes.
        /// </summary>
        /// <remarks>
        /// The two halves are deliberately dissimilar: if a lane swapped them, stored only one, or
        /// stored a float conversion instead of the raw words, the check below fails on the exact
        /// cell that differs rather than on a vague mismatch.
        /// </remarks>
        [Test]
        public void DoubleStore_WritesBothHalvesInOrder_OnBothLanes()
        {
            byte[] code =
            {
                0x28, 0xC1, 0x48,               // d1 =: b.0x48
            };

            OracleState seed = new OracleState();
            seed.B = FrameBase;
            seed.A[0] = DescriptorHigh;         // AM#0 - D1's high half
            seed.E[0] = DescriptorLow;          // AL#0 - D1's low half

            // Seeded to a sentinel, so "never written" is distinguishable from "written as zero".
            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(FrameBase + StoreOffset, 4, 0xFFFFFFFF),
                new OracleRunner.MemCell(FrameBase + StoreOffset + 4, 4, 0xFFFFFFFF),
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, null);
            TestContext.Out.WriteLine($"d1 =: b.0x48 {r.Outcome} {r.Diff}{r.UnsupportedReason}");

            if (r.Outcome == OracleRunner.Outcome.Unsupported)
            {
                Assert.Ignore("the oracle cannot run this form: " + r.UnsupportedReason);
            }

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), r.Diff + r.UnsupportedReason);
        }

        /// <summary>
        /// The same store with the halves exchanged, so the test can tell a real match from a
        /// symmetric one.
        /// </summary>
        /// <remarks>
        /// A store that writes one half into both cells, or that always writes a fixed order
        /// regardless of the register contents, passes the first case by luck. Running it again with
        /// the values swapped removes that luck: both cases cannot pass unless the two halves really
        /// travel independently.
        /// </remarks>
        [Test]
        public void DoubleStore_WithHalvesSwapped_AlsoMatches()
        {
            byte[] code =
            {
                0x28, 0xC1, 0x48,               // d1 =: b.0x48
            };

            OracleState seed = new OracleState();
            seed.B = FrameBase;
            seed.A[0] = DescriptorLow;
            seed.E[0] = DescriptorHigh;

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(FrameBase + StoreOffset, 4, 0xFFFFFFFF),
                new OracleRunner.MemCell(FrameBase + StoreOffset + 4, 4, 0xFFFFFFFF),
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, null);
            TestContext.Out.WriteLine($"d1 =: b.0x48 (swapped) {r.Outcome} {r.Diff}{r.UnsupportedReason}");

            if (r.Outcome == OracleRunner.Outcome.Unsupported)
            {
                Assert.Ignore("the oracle cannot run this form: " + r.UnsupportedReason);
            }

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), r.Diff + r.UnsupportedReason);
        }
    }
}
