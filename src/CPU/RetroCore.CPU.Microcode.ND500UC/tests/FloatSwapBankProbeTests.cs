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
    /// <c>F SWAP r1, r2</c> - WHICH REGISTER BANK DOES THE DESTINATION LAND IN?
    ///
    /// <para><b>The observation.</b> <c>MOVE_swap</c> diverges 24, and the sweep sample is
    /// <c>F SWAP r1, r2: i1=00000000!=3F800000 a1=3F800000!=00000000 a2=00000000!=3F800000</c>
    /// (left = corpus, right = microword engine). The vector seeds <c>a2 = 0x3F800000</c> with A1
    /// clear; the golden swaps within the A bank, so A1 ends up holding it. The engine instead
    /// leaves A2 holding it and puts a copy in <b>I1</b> - the INTEGER bank.</para>
    ///
    /// <para><b>Why this is worth its own fixture.</b> It is the same SHAPE as the
    /// <c>An:=</c>/<c>En:=</c> bug fixed on 2026-09-22 (RetroCore <c>a178c08c3</c>): a register
    /// operand whose BANK is chosen by the declared operand type, and the declared type being
    /// wrong. Whether it is the same cause is exactly what must not be assumed - the existing
    /// swap coverage (<c>SwapFamilyOracleTests</c>) is W, BY, H and BI only, so the float bank has
    /// never been exercised, and <c>DispatchMap500.cs:818</c> says outright "F/D SWAP rows stay
    /// unmapped - separate float entries, no oracle case yet". An unmapped row should report
    /// NOTFOUND, and the sweep reports a DIVERGE, so at least one of those two statements needs
    /// re-reading before anything is concluded.</para>
    ///
    /// <para><b>FOUND AND FIXED 2026-09-22, and it is NOT the declared type.</b>
    /// <c>DestTyp</c> defaults to the operand type, so this row's destination was already
    /// <c>TypF</c> - this was never a fourth type-declaration bug. SWAP writes its register
    /// destinations through its OWN pair of write words, <c>Prefetch500.ExecuteSwapWrite</c>
    /// (CS 002016B/002017B), which is neither <c>WriteRegisterD</c> nor the ORMEM redirect. That
    /// method wrote <c>_regs.X[]</c> unconditionally - the INTEGER bank for every type. Right for
    /// W/BY/H/BI, wrong for F. It now picks the bank from <c>typ</c>, the same <c>typ == 1</c>
    /// test the ORMEM register redirect already used, and <c>MOVE_swap</c> went 24 diverge -> 0.</para>
    ///
    /// <para><b>How the earlier reading went wrong, because it is worth keeping.</b> The first
    /// pass concluded "F SWAP bypasses the typed write path entirely" from an EMPTY
    /// register-write section. The section was empty because the trace did not cover this write
    /// site, not because no write happened - absence of a trace was read as absence of a write.
    /// What settled it was seeding <b>I1 with 0xDEADBEEF instead of 0</b>: the functional lane
    /// returned the sentinel untouched and the microword lane returned <c>3F800000</c>, which
    /// proves a write occurred no matter what any trace says. A zero seed could never have told
    /// those two apart. The sentinel stays in the fixture for that reason.</para>
    /// </summary>
    [TestFixture]
    public sealed class FloatSwapBankProbeTests
    {
        /// <summary><c>F SWAP r1, r2</c> = <c>FC DC D0 D1</c>, exactly the four bytes the corpus
        /// vector carries. <c>D SWAP</c> is the same with <c>DD</c> in place of <c>DC</c>.</summary>
        private static readonly byte[] FSwap = { 0xFC, 0xDC, 0xD0, 0xD1 };
        private static readonly byte[] DSwap = { 0xFC, 0xDD, 0xD0, 0xD1 };

        private const uint Value = 0x3F800000;          // 1.0f, the vector's seeded A2
        private const uint Sentinel = 0xDEADBEEF;       // seeded into I1 - see the test

        [Test]
        public void Float_swap_reports_which_bank_each_side_writes()
        {
            var cases = new[]
            {
                (name: "F SWAP r1, r2", code: FSwap),
                (name: "D SWAP r1, r2", code: DSwap),
            };

            foreach ((string name, byte[] code) in cases)
            {
                var seed = new OracleState();
                seed.A[1] = Value;                       // A2 = 1.0f, A1 left clear

                // I1 carries a SENTINEL, not zero. With zero there is no way to tell
                // "the engine wrote 1.0f into the integer bank" from "the integer bank
                // was never written and something else explains the reading" - both
                // leave a plain number behind. If I1 comes back 0xDEADBEEF, nothing
                // wrote it; if it comes back 3F800000, a write happened that the
                // register-write trace still cannot see.
                seed.X[0] = Sentinel;

                // WHICH write path fires, not just where the value ended up. Prefetch500 traces
                // every register write with the bank and the CS address it came from, which is
                // what separates "the destination type is wrong" from "a different arm ran".
                var writes = new System.Text.StringBuilder();
                Prefetch500.RegisterWriteTrace = m => writes.Append("      ").Append(m).Append('\n');

                string line;
                try
                {
                    OracleRunner.Result r = OracleRunner.RunBoth(code, seed, budgetOverride: 4096);
                    string f = r.Functional == null ? "(none)"
                        : $"A1={r.Functional.A[0]:X8} A2={r.Functional.A[1]:X8} I1={r.Functional.X[0]:X8}";
                    string m = r.Micro == null ? "(unsupported)"
                        : $"A1={r.Micro.A[0]:X8} A2={r.Micro.A[1]:X8} I1={r.Micro.X[0]:X8}";
                    line = $"{r.Outcome,-11} functional [{f}]   microword [{m}]";
                }
                catch (System.InvalidOperationException ex)
                {
                    string msg = ex.Message;
                    line = "threw: " + (msg.Length > 130 ? msg.Substring(0, 130) : msg);
                }

                Prefetch500.RegisterWriteTrace = null;
                TestContext.Out.WriteLine($"{name}  (seeded A2 = 0x{Value:X8}, A1 clear)");
                TestContext.Out.WriteLine($"    {line}");
                if (writes.Length != 0)
                {
                    TestContext.Out.WriteLine("    register writes:");
                    TestContext.Out.Write(writes.ToString());
                }
            }

            // A measurement, not a verdict. What it means goes in the plan once read - the same
            // way the CALL, OTE1 and PMON questions were handled.
            Assert.Pass();
        }
    }
}
