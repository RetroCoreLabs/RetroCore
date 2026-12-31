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
    /// The three instructions NC-A06's allocator uses to decide a bucket size, checked against the
    /// functional lane.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists (plan item T2.2a, 2026-09-27)</b></para>
    /// NC-A06's allocator at <c>0x0802CF08</c> rounds a size up to a power-of-two bucket using FLOAT
    /// arithmetic, and the microword lane allocates systematically more than the functional lane -
    /// 424 allocations in pass 1 against 58, which shifts the heap and eventually faults. Traced at
    /// the instruction level for size 7:
    /// <code>
    /// 0802CF1D  w1 + $0x3          7 -> 10
    /// 0802CF1F  w shl r1,$0x3E     10 >> 2 = 2 words
    /// 0802CF23  w dconv r1,r1      2 -> 2.0
    /// 0802CF27  d4 alog2 r1        alog2(2.0), which is exactly 1.0
    /// 0802CF2A  d1 int r4          int of it, exactly 1.0
    /// 0802CF2D  d4 comp r1         compare them
    /// 0802CF2F  if = go $0xD       equal: SKIP the increment
    /// 0802CF32  d4 + $&lt;double&gt;     not equal: round UP to the next bucket
    /// </code>
    /// On the microword lane the branch is NOT taken, so the increment runs and a 2-word bucket
    /// becomes a 4-word one - every such allocation is twice the size it should be.
    /// <para><b>What this test asks</b></para>
    /// Whether the compare-and-branch agrees between the lanes for a value whose log2 is exact. If
    /// the lanes differ, that is the T2.2a root cause and it sits in three instructions. If they
    /// agree, the branch behaviour is correct on both and the extra allocations come from elsewhere -
    /// in which case the reasoning above is wrong and the trace needs re-reading.
    /// <para><b>The bytes are NC's own</b></para>
    /// Copied from <c>nc-a06.dom</c> at the addresses listed, not hand-assembled.
    /// </remarks>
    [TestFixture]
    public class NcAllocatorBucketOracleTests
    {
        /// <summary>
        /// <c>alog2</c> of an exact power of two, then its integer part, then the equality compare -
        /// the branch must agree between the lanes.
        /// </summary>
        /// <param name="words">
        /// The word count the allocator computed, whose log2 decides the bucket.
        /// </param>
        /// <remarks>
        /// Powers of two are the interesting inputs: their log2 is exact, so the compare SHOULD be
        /// equal and the increment SHOULD be skipped. A non-power-of-two (3, 5, 6) must take the
        /// other arm, so both arms are covered and a lane that always picks one is caught.
        /// </remarks>
        [Test]
        public void AllocatorBucketDecision_AgreesBetweenLanes()
        {
            OracleRunner.Tally tally = new OracleRunner.Tally("alloc-bucket");

            // THE T2.2a DEFECT, REPAIRED 2026-12-30 (see the end of this note); kept for what it did. On this lane alog2 is imprecise for the small
            // exact powers of two - alog2(2.0) returns 40400000:00000004 where the functional lane
            // returns 40400000:00000000, and alog2(1.0) returns 33400000:00000000 where functional
            // returns 0. Those low-word errors make the allocator's EQUALITY test fail, so it rounds
            // the bucket up when it should not and every such allocation comes out twice the size.
            // That is the root of NC-A06's failure: 424 allocations in pass 1 against the functional
            // lane's 58, a shifted heap, and finally ADDRESS OUTSIDE DATA SEGMENT.
            // Whitelisted rather than left red so the suite stays honest about what is known - and the
            // tally FAILS if either case starts matching, which is what stops a fixed defect from
            // sitting here silently (that mechanism caught a stale entry of mine on 2026-09-27).
            // NOT caused by T4.2: restoring the pre-T4.2 double rounding gives the identical
            // divergence, checked before this was written down.
            // TWO KINDS OF DIVERGENCE HERE, AND ONLY ONE OF THEM BREAKS ANYTHING:
            //
            //   words=1, words=2  -  THE DEFECT. The Z FLAG DIFFERS, so the branch differs, so the
            //     bucket doubles. alog2(2.0) gives 40400000:00000004 against the functional lane's
            //     40400000:00000000, and alog2(1.0) gives 33400000:00000000 against 0. These are the
            //     ones that break NC-A06.
            //
            //   words=3, 5, 6     -  low mantissa word off by a few (8E7EF5A4 against A1, 25E68DC8
            //     against C5, 473F7AD0 against D1) with Z=0 on BOTH lanes. The branch agrees, so the
            //     allocator behaves identically. Real imprecision, no behavioural consequence - listed
            //     separately so nobody "fixes" NC by chasing these.
            //
            // Powers of two above 2 (4, 8, 16) match EXACTLY on both lanes, which is the odd part: the
            // error is confined to the smallest exponents and is not a general log2 inaccuracy.
            // words=1 and words=2 agree since the sums are done on the machine's own 54 + 1 bits (FloatAdder): the base 2 logarithm of 2 is
            // exactly 1.0 now, which is what the C compiler tests for. words=3 and words=6 agree since the products are too (FloatMultiplier).
            // words=5 still differs in the last bit, Z agrees.
            tally.AllowKnownDiverge("words=5");

            uint[] cases = { 1u, 2u, 3u, 4u, 5u, 6u, 8u, 16u };
            for (int i = 0; i < cases.Length; i++)
            {
                RunOne(tally, cases[i]);
            }

            tally.AssertAndPrint();
        }

        /// <summary>
        /// Runs the bucket decision for one word count and counts the outcome.
        /// </summary>
        /// <param name="tally">
        /// Tally collecting the results.
        /// </param>
        /// <param name="words">
        /// The word count whose log2 decides the bucket.
        /// </param>
        private static void RunOne(OracleRunner.Tally tally, uint words)
        {
            // dconv the word count to a double, alog2 it, take the integer part, compare.
            // W1 is seeded with the word count, exactly as the shift at 0x0802CF1F leaves it.
            byte[] code =
            {
                0xFD, 0x57, 0xD0, 0xD0,         // w dconv r1,r1
                0xFF, 0xAB, 0xD0,               // d4 alog2 r1
                0xFE, 0x64, 0xD3,               // d1 int r4
                0x3F, 0xD0,                     // d4 comp r1
            };

            OracleState seed = new OracleState();
            seed.X[0] = words;

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, null, null, functionalInstructions: 4);
            TestContext.Out.WriteLine($"words={words} {r.Outcome} {r.Diff}{r.UnsupportedReason}");
            if (r.Micro != null && r.Functional != null)
            {
                TestContext.Out.WriteLine($"  micro      D1={r.Micro.A[0]:X8}:{r.Micro.E[0]:X8} "
                    + $"D4={r.Micro.A[3]:X8}:{r.Micro.E[3]:X8} Z={r.Micro.Zro}");
                TestContext.Out.WriteLine($"  functional D1={r.Functional.A[0]:X8}:{r.Functional.E[0]:X8} "
                    + $"D4={r.Functional.A[3]:X8}:{r.Functional.E[3]:X8} Z={r.Functional.Zro}");
            }

            tally.Count($"words={words}", r);
        }
    }
}
