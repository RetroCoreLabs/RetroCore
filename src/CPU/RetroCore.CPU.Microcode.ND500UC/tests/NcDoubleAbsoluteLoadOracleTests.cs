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
    /// The absolute double load that produces NC-A06's chain head, checked against the functional
    /// lane with two DIFFERENT words in memory.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists (plan item T2.2a, 2026-09-27)</b></para>
    /// NC-A06 dies on the microword lane on a chain head of <c>0x10003E30</c>. Traced to its source
    /// with the double registers on every trace row:
    /// <code>
    /// #4089  P=0x080004A7  D1=00000000:00000000
    /// #4090  P=0x080004AD  D1=10003E30:10003E30      &lt;- after `d1 := $0x80001D8`
    /// 080004AD: 28 C1 48   d1 =: b.0x48              &lt;- stores it; becomes the chain head
    /// </code>
    /// <b>Both halves of D1 come back identical.</b> A legitimate double a few rows later reads
    /// <c>40A00000:00000000</c>, so <c>X:X</c> is not the normal shape - it is what a load that reads
    /// ONE word and duplicates it into both halves would produce.
    /// <para><b>Why the instruction identification is trustworthy here</b></para>
    /// The trace boundaries put the instruction at <c>0x080004A7</c> spanning six bytes to
    /// <c>0x080004AD</c>, which matches <c>14 C4 08 00 01 D8</c> exactly - opcode, absolute mode, and
    /// a 4-byte address. That is independent of the linear sweep, which had misdecoded a few bytes
    /// earlier in the same region.
    /// <para><b>The test that separates the two explanations</b></para>
    /// Either memory really holds the same word twice, or the load duplicates. Seeding TWO DIFFERENT
    /// words settles it: a correct load returns <c>hi:lo</c>, a duplicating load returns
    /// <c>hi:hi</c>. The functional lane is the answer key.
    /// <para><b>Precedent</b></para>
    /// The sibling ND-5000 microword decoder had no arm for the <c>0xCC</c> double constant, so no
    /// domain there got past its first double constant until it was fixed. A double-width defect on
    /// this lane is the same family.
    /// </remarks>
    [TestFixture]
    public class NcDoubleAbsoluteLoadOracleTests
    {
        /// <summary>Absolute address the double is loaded from; inside the oracle's memory.</summary>
        private const uint SourceAddress = 0x6100;

        /// <summary>High word in memory.</summary>
        private const uint SourceHigh = 0x10003E30;

        /// <summary>
        /// Low word in memory, deliberately unlike the high word - that difference is the test.
        /// </summary>
        private const uint SourceLow = 0x5A5A1234;

        /// <summary>
        /// An absolute double load returns the two DIFFERENT words from memory, not one word twice.
        /// </summary>
        [Test]
        public void AbsoluteDoubleLoad_ReturnsBothWords_NotOneTwice()
        {
            byte[] code =
            {
                0x14, 0xC4, 0x00, 0x00, 0x61, 0x00,     // d1 := $0x6100  (absolute, 4-byte address)
            };

            OracleState seed = new OracleState();

            OracleRunner.MemCell[] memSeed =
            {
                new OracleRunner.MemCell(SourceAddress, 4, SourceHigh),
                new OracleRunner.MemCell(SourceAddress + 4, 4, SourceLow),
            };

            OracleRunner.Result r = OracleRunner.RunBoth(code, seed, memSeed, null);
            TestContext.Out.WriteLine($"d1 := $0x6100 {r.Outcome} {r.Diff}{r.UnsupportedReason}");
            if (r.Micro != null && r.Functional != null)
            {
                TestContext.Out.WriteLine($"  micro D1={r.Micro.A[0]:X8}:{r.Micro.E[0]:X8}"
                    + $"  functional D1={r.Functional.A[0]:X8}:{r.Functional.E[0]:X8}"
                    + $"  memory was {SourceHigh:X8}:{SourceLow:X8}");
            }

            if (r.Outcome == OracleRunner.Outcome.Unsupported)
            {
                Assert.Ignore("the oracle cannot run this form: " + r.UnsupportedReason);
            }

            Assert.That(r.Outcome, Is.EqualTo(OracleRunner.Outcome.Match), r.Diff + r.UnsupportedReason);

            // The absolute expectation as well as lane agreement: if BOTH lanes duplicated, they
            // would match each other and still be wrong, and a bare match would read as a pass.
            Assert.That(r.Micro!.E[0], Is.Not.EqualTo(r.Micro!.A[0]),
                "D1's halves came back identical from two DIFFERENT memory words - the load "
                + "duplicated one word instead of reading both");
        }
    }
}
