//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ConsoleLineClassifierTests.cs
// PURPOSE: Hold the console-line classifier to the property that gives it its value -
//          that an UNREAD line is a failure, not silence.
//
//   The classifier exists because on 2026-09-04 the ND-5000 DOM queue was reported
//   clean while 22 defects sat in its logs, four of them firing in every single run.
//   These tests exist so the classifier cannot quietly regress into the behaviour it
//   was built to replace: they assert that an unknown line is surfaced, that a known
//   bug is counted and named, and that the table cannot carry a verdict with no
//   reason behind it.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Tests for <see cref="ConsoleLineClassifier"/>.
    /// </summary>
    [TestFixture]
    public class ConsoleLineClassifierTests
    {
        private string _tempDir;

        /// <summary>
        /// Creates a scratch directory for the table files these tests write.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "retrocore-classifier-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        /// <summary>
        /// Removes the scratch directory.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); }
            catch (IOException) { /* a locked temp file must not fail an unrelated assertion */ }
        }

        private string WriteTable(string contents)
        {
            string path = Path.Combine(_tempDir, "console-lines.tsv");
            File.WriteAllText(path, contents);
            return path;
        }

        /// <summary>
        /// The literals that differ between runs must collapse, or the same message would
        /// need a table row per occurrence and the table would be useless.
        /// </summary>
        [Test]
        public void Normalize_CollapsesTheLiteralsThatDifferBetweenRuns()
        {
            Assert.That(ConsoleLineClassifier.Normalize("PC=0x0801F10B stopMode=WAIT"),
                        Is.EqualTo("PC=<HEX> stopMode=WAIT"));
            Assert.That(ConsoleLineClassifier.Normalize("servicerCpu#56481639 msgs=1011"),
                        Is.EqualTo("servicerCpu#<N> msgs=<N>"));
            Assert.That(ConsoleLineClassifier.Normalize(" 01.31.39      4 SEPTEMBER   1998"),
                        Is.EqualTo("<F>.<N> <N> SEPTEMBER <N>"));
        }

        /// <summary>
        /// ND octal keeps its trailing B. Losing it would merge <c>MON 0B</c> (exit from
        /// program) with a plain <c>MON 0</c>, which are not the same event - and telling
        /// those apart is exactly what decides whether a DOM program finished.
        /// </summary>
        [Test]
        public void Normalize_KeepsTheOctalMarkerSoMon0BDoesNotMergeWithMon0()
        {
            string octal = ConsoleLineClassifier.Normalize("MON 377B argc=7");
            string dec = ConsoleLineClassifier.Normalize("MON 377 argc=7");

            Assert.That(octal, Is.EqualTo("MON <OCT> argc=<N>"));
            Assert.That(dec, Is.EqualTo("MON <N> argc=<N>"));
            Assert.That(octal, Is.Not.EqualTo(dec), "octal and decimal must not collapse to the same shape");
        }

        /// <summary>
        /// THE CENTRAL PROPERTY: a line nobody has classified is reported, not ignored.
        /// </summary>
        [Test]
        public void ALineNobodyHasClassified_IsReportedAndFailsTheRun()
        {
            string table = "SINTRAN III RUNNING -\tNORMAL\tSINTRAN reports it has finished starting.\n";
            var rules = ConsoleLineClassifier.LoadTable(WriteTable(table));

            string console =
                "SINTRAN III RUNNING -\n" +
                "SOMETHING NOBODY HAS EVER SEEN 0x1234\n" +
                "SOMETHING NOBODY HAS EVER SEEN 0x9999\n";

            var result = ConsoleLineClassifier.Classify(console, rules);

            Assert.That(result.AllLinesClassified, Is.False, "an unclassified line must fail the run");
            Assert.That(result.Unclassified.Count, Is.EqualTo(1), "the two occurrences share one shape");
            Assert.That(result.Unclassified["SOMETHING NOBODY HAS EVER SEEN <HEX>"], Is.EqualTo(2));
            Assert.That(result.NormalLines, Is.EqualTo(1));

            string report = ConsoleLineClassifier.BuildReport(result, rules);
            Assert.That(report, Does.Contain("UNCLASSIFIED"));
            Assert.That(report, Does.Contain("SOMETHING NOBODY HAS EVER SEEN <HEX>"));
        }

        /// <summary>
        /// A known bug is counted, attributed to its BUGS.md id, and its reason is printed -
        /// so a run carrying it can never be summarised as clean.
        /// </summary>
        [Test]
        public void AKnownBugLine_IsCountedNamedAndExplainedInTheReport()
        {
            string table =
                "ND-<N> timeout: ACCP was terminated; Microprogram has stopped\tBUG:B2\tFires 3x in every run, the first before any command is typed.\n" +
                "> Loading Control Store\tBUG:B3\tSINTRAN only prints this when the microprogram clock is stopped.\n" +
                "SINTRAN III RUNNING -\tNORMAL\tSINTRAN reports it has finished starting.\n";
            var rules = ConsoleLineClassifier.LoadTable(WriteTable(table));

            // Three of each, exactly as every real run of the octobus harness produces.
            string console =
                "SINTRAN III RUNNING -\n" +
                "ND-5000 timeout:      ACCP was terminated; Microprogram has stopped\n" +
                "> Loading Control Store\n" +
                "ND-5000 timeout:      ACCP was terminated; Microprogram has stopped\n" +
                "> Loading Control Store\n" +
                "ND-5000 timeout:      ACCP was terminated; Microprogram has stopped\n" +
                "> Loading Control Store\n";

            var result = ConsoleLineClassifier.Classify(console, rules);

            Assert.That(result.AllLinesClassified, Is.True, "every line here has a rule");
            Assert.That(result.BugTotals["B2"], Is.EqualTo(3));
            Assert.That(result.BugTotals["B3"], Is.EqualTo(3));

            string report = ConsoleLineClassifier.BuildReport(result, rules);
            Assert.That(report, Does.Contain("KNOWN BUGS FIRING IN THIS RUN"));
            Assert.That(report, Does.Contain("B2"));
            Assert.That(report, Does.Contain("B3"));
            Assert.That(report, Does.Contain("before any command is typed"),
                        "the recorded reason must reach the report, not just the id");
            Assert.That(report, Does.Contain("is NOT a clean run"));
        }

        /// <summary>
        /// A verdict with no reason is rejected. A NORMAL row with an empty reason is
        /// indistinguishable from nobody having thought about the line, which is the exact
        /// state this mechanism exists to eliminate.
        /// </summary>
        [Test]
        public void AVerdictWithNoReason_IsRejected()
        {
            string path = WriteTable("some line\tNORMAL\t\n");
            var ex = Assert.Throws<InvalidDataException>(() => ConsoleLineClassifier.LoadTable(path));
            Assert.That(ex.Message, Does.Contain("reason"));
        }

        /// <summary>
        /// A BUG verdict must name a BUGS.md entry, so "it is a known bug" can always be
        /// chased to a written description rather than being folklore.
        /// </summary>
        [Test]
        public void ABugVerdictWithNoId_IsRejected()
        {
            string path = WriteTable("some line\tBUG:\ta reason that is present\n");
            Assert.Throws<InvalidDataException>(() => ConsoleLineClassifier.LoadTable(path));
        }

        /// <summary>
        /// The same shape classified twice means two people disagreed about it. Surfacing
        /// that beats resolving it silently by last-one-wins.
        /// </summary>
        [Test]
        public void TheSameShapeClassifiedTwice_IsRejectedRatherThanResolvedSilently()
        {
            string path = WriteTable(
                "same line\tNORMAL\tfirst opinion\n" +
                "same line\tBUG:B9\tsecond and contradictory opinion\n");
            var ex = Assert.Throws<InvalidDataException>(() => ConsoleLineClassifier.LoadTable(path));
            Assert.That(ex.Message, Does.Contain("already classified"));
        }

        /// <summary>
        /// With no table at all, every shape reports unclassified. That is the intended
        /// bootstrap: the first run tells you the true inventory instead of pretending
        /// an empty table means a clean run.
        /// </summary>
        [Test]
        public void WithNoTableAtAll_EverythingIsUnclassifiedRatherThanClean()
        {
            var rules = ConsoleLineClassifier.LoadTable(Path.Combine(_tempDir, "does-not-exist.tsv"));
            Assert.That(rules.Count, Is.EqualTo(0));

            var result = ConsoleLineClassifier.Classify("one line\nanother line\n", rules);

            Assert.That(result.AllLinesClassified, Is.False);
            Assert.That(result.Unclassified.Count, Is.EqualTo(2));
        }

        /// <summary>
        /// The shipped table must load, and must already carry the defects that fire in
        /// every octobus run. If someone deletes a bug row to quieten a run, this fails.
        /// </summary>
        [Test]
        public void TheShippedTable_LoadsAndStillCarriesTheEveryRunDefects()
        {
            string path = RetroCore.Testing.TestDataFiles.Require("Nd100", "console-lines.tsv");
            if (!File.Exists(path))
                path = Path.Combine(TestContext.CurrentContext.TestDirectory, "console-lines.tsv");

            Assert.That(File.Exists(path), Is.True, $"classification table not found beside the test binary (looked at {path})");

            var rules = ConsoleLineClassifier.LoadTable(path);
            Assert.That(rules.Count, Is.GreaterThan(20), "the seeded table should carry the measured console shapes");

            // These two fire in EVERY run and were read as noise for seven investigation
            // sections. They must stay classified as bugs until BUGS.md says otherwise.
            AssertClassifiedAsBug(rules, "ND-<N> timeout: ACCP was terminated; Microprogram has stopped", "B2");
            // "> Loading Control Store" stood here as B3 until 2026-12-30: SINTRAN's own code prints
            // it once as a step of its start sequence, without looking at a stopped clock.
            Assert.That(rules["> Loading Control Store"].Verdict, Is.EqualTo(ConsoleLineVerdict.Normal));
            AssertClassifiedAsBug(rules, "Not used", "B15");
        }

        private static void AssertClassifiedAsBug(Dictionary<string, ConsoleLineRule> rules, string shape, string bugId)
        {
            ConsoleLineRule rule;
            Assert.That(rules.TryGetValue(shape, out rule), Is.True, $"shape missing from the table: {shape}");
            Assert.That(rule.Verdict, Is.EqualTo(ConsoleLineVerdict.KnownBug), $"{shape} must stay classified as a bug");
            Assert.That(rule.BugId, Is.EqualTo(bugId));
            Assert.That(rule.Reason, Is.Not.Empty);
        }
    }
}
