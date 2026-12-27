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
    /// PMON / PMOF: the experiment the sweep's own note asked for.
    ///
    /// <para><b>The standing entry</b> in <c>GoldenVectorSweepTests</c> says PMON and PMOF each
    /// diverge on P alone - "the golden says pc = 0x1002, we end at 0" - and offers a reading:
    /// these two turn PROGRAM PAGING on and off, so the very next instruction fetch goes through
    /// the MMU, and the bench has no page tables for it. It then names the test to run:
    /// <i>"To adjudicate properly, stage the classic PST/index tables the milestone-6 MMU tests
    /// use and re-run these two."</i> This is that run.</para>
    ///
    /// <para><b>What the harness stages and what it does not.</b> <c>OracleRunner</c>'s translated
    /// mode builds the classic tables for the DATA side and sets <c>IPROCC = 0</c> - "instruction
    /// side physical, the vertical slice". So even in a translated run the program is fetched
    /// untranslated. PMON switches that on, and the program at <c>0x5000</c> is logical page 10,
    /// for which nothing is mapped. The mapping is added here.</para>
    ///
    /// <para><b>MEASURED 2026-09-22, AND THE PAGE-TABLE READING DOES NOT SURVIVE.</b> All six
    /// runs - PMON and PMOF, untranslated, translated without the program page, and translated
    /// WITH it - end with <c>P = 0</c> on BOTH lanes, and every one is a <c>Match</c>. Mapping the
    /// program page changes nothing, and the untranslated run behaves identically, so "the bench
    /// has no page tables for the fetch" is not what produces the zero.</para>
    ///
    /// <para><b>ANSWERED 2026-09-22, AND THE GOLDEN IS THE THING THAT IS WRONG.</b> Neither lane
    /// "loses" P: <b>PMON's documented operation is <c>L -&gt; P</c></b>. ND-05.009.4 16.14 says
    /// outright *"The virtual address of the next instruction to be executed is found in the L
    /// register"*, and PMOF 16.16 is the mirror. The vectors seed no <c>L</c>, so <b>P = 0 is the
    /// CORRECT answer</b> and the golden's <c>pc = 0x1002</c> - its base plus the two instruction
    /// bytes - is a plain advance that ignores the transfer.</para>
    ///
    /// <para><b>Why this sat open so long, and it is the lesson:</b> with <c>L = 0</c> both lanes
    /// give 0 whether they implement <c>L-&gt;P</c> or ignore P entirely, so every all-zero run
    /// above was consistent with both explanations and could not separate them. <b>Seeding L
    /// settles it in one run</b> - with <c>L = 0x00ABCD00</c> both lanes put exactly that in P.
    /// A control was added too: an ordinary <c>W1 := $1</c> through the identical path reports
    /// <c>P = 0x5002</c>, which kills the "the harness never reports P" reading before it can be
    /// believed.</para>
    ///
    /// <para><b>The first version of this test was wrong in a way worth keeping.</b> It compared
    /// only the two translated configurations, changing translation AND the mapping at once
    /// against a corpus generated with neither. The untranslated row was added so the run has a
    /// baseline that matches how the vectors were actually produced.</para>
    /// </summary>
    [TestFixture]
    public sealed class PmonPmofNeedProgramPagesTests
    {
        /// <summary>PMON = 0xFF 0x17, PMOF = 0xFF 0x19 - the two bytes each corpus vector holds.
        /// Both are privileged, so the runs below grant PIA the way the sweep does.</summary>
        private static readonly byte[] Pmon = { 0xFF, 0x17 };
        private static readonly byte[] Pmof = { 0xFF, 0x19 };

        /// <summary>
        /// The milestone-6 data pages, PLUS logical page 10 mapped identically - that is the page
        /// the program itself sits on (<c>OracleRunner.Program</c> = 0x5000 = 10 * 2048), and the
        /// one the fetch needs the moment program paging comes on.
        /// </summary>
        private static readonly OracleRunner.MmuPage[] MapWithProgramPage =
        {
            new OracleRunner.MmuPage(4, 16),
            new OracleRunner.MmuPage(5, 20),
            new OracleRunner.MmuPage(10, 10),       // the program page, identity mapped
        };

        /// <summary>The same map WITHOUT the program page - the state the sweep runs in.</summary>
        private static readonly OracleRunner.MmuPage[] MapWithoutProgramPage =
        {
            new OracleRunner.MmuPage(4, 16),
            new OracleRunner.MmuPage(5, 20),
        };

        [Test]
        public void Pmon_and_pmof_with_and_without_a_mapped_program_page()
        {
            var cases = new[]
            {
                (name: "PMON", code: Pmon),
                (name: "PMOF", code: Pmof),
            };

            foreach ((string name, byte[] code) in cases)
            {
                // THREE configurations, because the first version of this test changed TWO things
                // at once - translation AND the program-page mapping - and a run whose conditions
                // differ from the corpus's in two ways cannot be compared with it. The
                // untranslated row is the one that matches how the vectors were generated.
                foreach ((string label, OracleRunner.MmuPage[]? map) in new (string, OracleRunner.MmuPage[]?)[]
                {
                    ("untranslated (how the corpus vectors were generated)", null),
                    ("no program page (what the sweep does)", MapWithoutProgramPage),
                    ("program page 10 mapped", MapWithProgramPage),
                })
                {
                    string outcome;
                    try
                    {
                        OracleRunner.Result r = OracleRunner.RunBoth(
                            code, new OracleState(), null, null, map,
                            privileged: true, budgetOverride: 4096);
                        string micro = r.Micro == null ? "(unsupported)" : $"0x{r.Micro.P:X8}";
                        string func = r.Functional == null ? "(none)" : $"0x{r.Functional.P:X8}";
                        outcome = $"{r.Outcome,-10} functional P = {func}   microword P = {micro}"
                            + (r.Diff.Length != 0 ? $"   diff: {r.Diff}" : "");
                    }
                    catch (System.InvalidOperationException ex)
                    {
                        // A parked run is a RESULT here, not a crash: it says the fetch could not
                        // be resolved, which is the whole question.
                        string msg = ex.Message;
                        outcome = "threw: " + (msg.Length > 110 ? msg.Substring(0, 110) : msg);
                    }
                    TestContext.Out.WriteLine($"{name}  [{label}]");
                    TestContext.Out.WriteLine($"    {outcome}");
                }
            }

            // No verdict asserted. The printed lines are the measurement the sweep entry asked
            // for; what they mean goes in the plan once read, the same way the CALL and OTE1
            // questions were handled.
            Assert.Pass();
        }

        /// <summary>
        /// THE CONTROL THE RUN ABOVE WAS MISSING.
        ///
        /// <para>Both lanes return <c>P = 0</c> for PMON and PMOF and AGREE doing it. Two
        /// independent implementations landing on exactly the same wrong value points at what
        /// they SHARE - this harness - rather than at either engine. That is a claim with an
        /// obvious test and it had not been run: put an ordinary, non-privileged, well-covered
        /// instruction through the identical path and see whether <b>its</b> P comes back.</para>
        ///
        /// <para>If the control reports a sensible P, the harness reports P fine and PMON/PMOF
        /// genuinely lose it. If the control ALSO reports 0, then <c>OracleRunner</c> does not
        /// carry P out of a run at all, the sweep's "pc" column is comparing the golden against
        /// a constant zero, and the PMON/PMOF "divergence" is an artefact of the bench - which
        /// would also explain why it is the ONLY thing these two differ on.</para>
        /// </summary>
        [Test]
        public void Does_the_harness_report_P_at_all_for_an_ordinary_instruction()
        {
            // W1 := $1  -> 0xFE 0x30 0x01 ... use the simplest well-covered shape available:
            // `W1 := B.0` is a plain two-operand move the suite exercises everywhere.
            var cases = new[]
            {
                (name: "PMON              ", code: Pmon),
                (name: "W1 := $1 (control)", code: new byte[] { 0x04, 0xD0, 0x01 }),
            };

            foreach ((string name, byte[] code) in cases)
            {
                string outcome;
                try
                {
                    OracleRunner.Result r = OracleRunner.RunBoth(
                        code, new OracleState(), null, null, null,
                        privileged: true, budgetOverride: 4096);
                    string micro = r.Micro == null ? "(unsupported)" : $"0x{r.Micro.P:X8}";
                    string func = r.Functional == null ? "(none)" : $"0x{r.Functional.P:X8}";
                    outcome = $"{r.Outcome,-11} functional P = {func}   microword P = {micro}";
                }
                catch (System.InvalidOperationException ex)
                {
                    string msg = ex.Message;
                    outcome = "threw: " + (msg.Length > 110 ? msg.Substring(0, 110) : msg);
                }
                TestContext.Out.WriteLine($"{name}   {outcome}");
            }
            TestContext.Out.WriteLine(
                $"    (the program is based at 0x{OracleRunner.Program:X}, so a retired instruction"
                + " should leave P just past it)");

            // ── AND THE ONE THAT SETTLES IT: SEED L ──────────────────────────────────────
            // ND-05.009.4 16.14 gives PMON's operation as "L -> P", and says outright: "The
            // virtual address of the next instruction to be executed is found in the L
            // register." So with L unseeded, P = 0 is the CORRECT answer and the corpus's
            // pc = 0x1002 (a plain advance past the two bytes) is not.
            // With L = 0 both lanes give 0 whether they implement L->P or ignore P entirely,
            // so a zero L cannot tell those apart. Seeding L does.
            var seeded = new OracleState { L = 0x00ABCD00 };
            OracleRunner.Result lr = OracleRunner.RunBoth(
                Pmon, seeded, null, null, null, privileged: true, budgetOverride: 4096);
            TestContext.Out.WriteLine(
                $"PMON with L = 0x{seeded.L:X8}   {lr.Outcome,-11} "
                + $"functional P = 0x{(lr.Functional == null ? 0 : lr.Functional.P):X8}   "
                + $"microword P = 0x{(lr.Micro == null ? 0 : lr.Micro.P):X8}"
                + "   (both should be L if L->P is implemented)");

            Assert.Pass();
        }
    }
}
