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
    /// Counts the dispatch map's verification grades over the REAL codepoint space.
    /// </summary>
    /// <remarks>
    /// <para>Plan item 8. The audit's figures for this ("88% below OracleVerified", "124 of 130
    /// ManualDocumented rows") were derived by counting grade MENTIONS in the source, which
    /// over- or under-counts badly: one <c>AddRange</c> mention creates many rows, and a single
    /// <c>MapRow</c> mention creates one. This measures rows through <see cref="DispatchMap500.Lookup"/>
    /// - the same door the prefetch uses - so the numbers describe what the engine really has.</para>
    /// <para>It reports rather than gates: the grades are a statement about EVIDENCE, and a test
    /// that failed on the distribution would just invite re-grading to make it pass. What the
    /// numbers are for is deciding where carving effort goes.</para>
    /// </remarks>
    [TestFixture]
    public sealed class DispatchMapGradeCensusTests
    {
        /// <summary>
        /// Reports how many mapped codepoints hold each verification grade.
        /// </summary>
        [Test]
        public void GradeCensus_OverEveryCodepoint()
        {
            int unmapped = 0;
            int manualDocumented = 0;
            int semanticVerified = 0;
            int oracleVerified = 0;
            int other = 0;
            int manualDocumentedAtStub = 0;

            // 000534B is the canonical stub word: ND-05.012.01 section 16.1.1 binds opcode 236B
            // to entry 534B, and this image holds nothing but JMP 000453 there. Comparing whole
            // words against it identifies every other stub without decoding the microword.
            ControlStore cs = TestImage.LoadStore();
            const int CanonicalStubWord = 0x15C;   // 000534B
            ulong stubHi = cs.Hi[CanonicalStubWord];
            ulong stubMid = cs.Mid[CanonicalStubWord];
            ushort stubArg = cs.Arg[CanonicalStubWord];

            int stubWords = 0;
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                if (cs.Hi[a] == stubHi && cs.Mid[a] == stubMid && cs.Arg[a] == stubArg)
                {
                    stubWords++;
                }
            }
            TestContext.Out.WriteLine($"DIAG: words identical to the 000534B stub = {stubWords}");

            CountRange(0x00, 0xFB, cs, stubHi, stubMid, stubArg, ref unmapped, ref manualDocumented,
                ref semanticVerified, ref oracleVerified, ref other, ref manualDocumentedAtStub);
            CountRange(0xFC00, 0xFFFF, cs, stubHi, stubMid, stubArg, ref unmapped, ref manualDocumented,
                ref semanticVerified, ref oracleVerified, ref other, ref manualDocumentedAtStub);

            int mapped = manualDocumented + semanticVerified + oracleVerified + other;

            TestContext.Out.WriteLine($"DIAG: mapped codepoints          = {mapped}");
            TestContext.Out.WriteLine($"DIAG:   OracleVerified           = {oracleVerified}");
            TestContext.Out.WriteLine($"DIAG:   SemanticVerified         = {semanticVerified}");
            TestContext.Out.WriteLine($"DIAG:   ManualDocumented         = {manualDocumented}");
            TestContext.Out.WriteLine($"DIAG:     of those at a 453B stub= {manualDocumentedAtStub}");
            TestContext.Out.WriteLine($"DIAG:   other grades             = {other}");
            TestContext.Out.WriteLine($"DIAG: unmapped codepoints        = {unmapped}");

            if (mapped > 0)
            {
                // NOT "% below OracleVerified", which this used to print. That metric treats
                // agreeing with the functional CpuND500 as the goal, and agreeing with another
                // reconstruction of the same machine is not verification - it catches drift
                // between the pair and can equally be two approximations agreeing. The number
                // worth watching is how many rows were established by READING THE MICROCODE,
                // which is the only authority we actually hold.
                double fromMicrocode = 100.0 * semanticVerified / mapped;
                TestContext.Out.WriteLine(
                    $"DIAG: read out of the microcode  = {fromMicrocode:F1}% of mapped codepoints");
                TestContext.Out.WriteLine(
                    $"DIAG: resting on oracle agreement= {100.0 * oracleVerified / mapped:F1}% (weaker evidence, not stronger)");
            }

            Assert.Pass("census reported above");
        }

        /// <summary>
        /// Adds one codepoint range into the running totals.
        /// </summary>
        /// <param name="lo">
        /// First codepoint, inclusive.
        /// </param>
        /// <param name="hi">
        /// Last codepoint, inclusive.
        /// </param>
        /// <param name="unmapped">
        /// Running count of unmapped codepoints.
        /// </param>
        /// <param name="manualDocumented">
        /// Running count of ManualDocumented rows.
        /// </param>
        /// <param name="semanticVerified">
        /// Running count of SemanticVerified rows.
        /// </param>
        /// <param name="oracleVerified">
        /// Running count of OracleVerified rows.
        /// </param>
        /// <param name="other">
        /// Running count of rows carrying any other grade.
        /// </param>
        /// <param name="manualDocumentedAtStub">
        /// Running count of ManualDocumented rows whose entry is the illegal-instruction stub.
        /// </param>
        private static void CountRange(int lo, int hi, ControlStore cs, ulong stubHi, ulong stubMid,
            ushort stubArg, ref int unmapped, ref int manualDocumented,
            ref int semanticVerified, ref int oracleVerified, ref int other,
            ref int manualDocumentedAtStub)
        {
            // A row is "at a stub" when the WORD AT ITS ENTRY is the illegal-instruction stub -
            // a word holding nothing but JMP 000453 - NOT when the entry address happens to be
            // 000453B itself. Getting that distinction wrong measures nothing: the first census
            // written here tested the address and reported 0.
            for (int op = lo; op <= hi; op++)
            {
                MapRow row = DispatchMap500.Lookup(op);
                switch (row.Grade)
                {
                    case MapGrade.Unmapped:
                        unmapped++;
                        break;
                    case MapGrade.ManualDocumented:
                        manualDocumented++;
                        if (row.Entry < ControlStore.WordCount
                            && cs.Hi[row.Entry] == stubHi && cs.Mid[row.Entry] == stubMid
                            && cs.Arg[row.Entry] == stubArg)
                        {
                            manualDocumentedAtStub++;
                        }
                        break;
                    case MapGrade.SemanticVerified:
                        semanticVerified++;
                        break;
                    case MapGrade.OracleVerified:
                        oracleVerified++;
                        break;
                    default:
                        other++;
                        break;
                }
            }
        }
    }
}
