//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using RetroCore.CPU.ND500.Servicer;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Every MICFU path must declare WHO ANSWERS IT, in <c>MON-PATH-LEDGER.md</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this test exists</b></para>
    /// The project goal is real programs under real SINTRAN with MON calls FORWARDED over the
    /// bus/octobus - a run our own C# layer answers DOES NOT COUNT. So the question "who answered
    /// the MON calls?" has to be answerable, and on 2026-08-24 it was asked in anger and could only
    /// be answered by reading four thousand lines of servicer.
    /// <para>
    /// The ledger answers it as a table. This test is what stops the table going stale: a new
    /// <see cref="N5MicroFunction"/> member cannot be added without declaring who answers it, and a
    /// row cannot outlive the member it describes.
    /// </para>
    /// <para><b>What it deliberately does NOT check</b></para>
    /// It cannot know whether a status is CORRECT - whether something marked REAL truly does the
    /// hardware's work. That stays a human carve, graded like everything else. What it checks is
    /// that every path has a DECLARED answer and that the declaration matches the code's shape.
    /// Claiming more than that would make it the very thing the ledger exists to prevent.
    /// <para><b>It fails rather than skips</b></para>
    /// If the ledger or the servicer source cannot be found, this test FAILS. A skipped NUnit run
    /// still prints "Test Run Successful", which is indistinguishable from a pass at exactly the
    /// place a reader stops reading (measured by the ND-500 session, 2026-08-28). A guard that
    /// vanishes when its inputs go missing is not a guard.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Ledger")]
    public class TestND500_MonPathLedgerIsComplete
    {
        private const string LedgerRelativePath =
            "CPU/RetroCore.CPU.ND500/src/Servicer/MON-PATH-LEDGER.md";

        private const string ServicerRelativePath =
            "CPU/RetroCore.CPU.ND500/src/Servicer/Nd500MicrocodeServicer.cs";

        /// <summary>
        /// Walks up from the test assembly to the directory holding RetroCore.sln.
        /// </summary>
        /// <returns>The repository root.</returns>
        /// <remarks>
        /// Anchored on the solution file rather than a fixed number of "..\" hops, because the
        /// latter breaks silently the moment the output path changes (net9.0 -> net10.0, a
        /// different configuration, a per-RID subfolder) and breaks in the direction of NOT FINDING
        /// the file - which, without the hard failure below, would read as a pass.
        /// </remarks>
        private static string FindRepoRoot()
        {
            DirectoryInfo dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "RetroCore.slnx")))
                    return dir.FullName;
                dir = dir.Parent;
            }

            Assert.Fail(
                "FAILING, NOT SKIPPING: could not find RetroCore.slnx walking up from "
                + $"'{TestContext.CurrentContext.TestDirectory}'. This test guards the MON path "
                + "ledger, and a guard that quietly disappears when it cannot find its inputs is "
                + "worse than no guard - a skipped run still prints \"Test Run Successful\".");
            return null;   // unreachable; Assert.Fail throws
        }

        private static string ReadRequired(string repoRoot, string relative, string what)
        {
            string full = Path.Combine(repoRoot, relative);
            if (!File.Exists(full))
            {
                Assert.Fail($"FAILING, NOT SKIPPING: the {what} is missing at '{full}'. "
                    + "If it moved, update this test's relative path - do not delete the check.");
            }
            return File.ReadAllText(full);
        }

        /// <summary>
        /// Enum member names that appear in a ledger row, taken from the second table column.
        /// </summary>
        private static HashSet<string> LedgerRowMembers(string ledger)
        {
            // Rows look like:  | `24` | `MonitorCallContinue` | yes | yes | **CONDITIONAL** | ... |
            // The member name is the SECOND backticked cell. Rows that intentionally describe no
            // member (the correction row) carry an italic note instead and are skipped.
            var members = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(
                         ledger,
                         @"^\|[^|]*\|\s*`(?<name>[A-Za-z][A-Za-z0-9]*)`\s*\|",
                         RegexOptions.Multiline))
            {
                members.Add(m.Groups["name"].Value);
            }
            return members;
        }

        [Test]
        public void EveryMicroFunctionHasALedgerRow()
        {
            string root = FindRepoRoot();
            string ledger = ReadRequired(root, LedgerRelativePath, "MON path ledger");

            HashSet<string> rows = LedgerRowMembers(ledger);

            // POSITIVE CONTROL ON THE PARSER ITSELF.
            //
            // If the table format changes - a column added, backticks dropped - the regex silently
            // matches nothing, every member looks undeclared, and the failure message would send
            // the reader hunting for missing rows that are all present. Worse, an inverted version
            // of this test would go green. Prove the parser found SOMETHING before trusting what it
            // says is absent. A zero result from an instrument means nothing until the instrument
            // is shown able to produce a non-zero one.
            Assert.That(rows, Is.Not.Empty,
                "PARSER BROKEN, not the ledger: no rows matched in MON-PATH-LEDGER.md. The table "
                + "format has changed and this test's regex no longer reads it. Fix the parser "
                + "before believing anything below.");

            var undeclared = new List<string>();
            foreach (N5MicroFunction fn in Enum.GetValues<N5MicroFunction>())
            {
                string name = fn.ToString();
                if (!rows.Contains(name))
                    undeclared.Add($"{name} (MICFU 0o{Convert.ToString((int)fn, 8)})");
            }

            Assert.That(undeclared, Is.Empty,
                "These MICFU paths have NO ledger row, so nothing records who answers them:\n  "
                + string.Join("\n  ", undeclared)
                + "\n\nAdd a row to " + LedgerRelativePath + " stating REAL / FORWARDED / "
                + "CONDITIONAL / DECLINED-BY-DESIGN / FAKED, and say WHO answers. If you do not "
                + "know yet, mark it UNVERIFIED - that is an honest status and this test accepts "
                + "it. What it will not accept is a path nobody has declared.");
        }

        [Test]
        public void LedgerHasNoRowsForMembersThatNoLongerExist()
        {
            string root = FindRepoRoot();
            string ledger = ReadRequired(root, LedgerRelativePath, "MON path ledger");

            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (N5MicroFunction fn in Enum.GetValues<N5MicroFunction>())
                live.Add(fn.ToString());

            HashSet<string> rows = LedgerRowMembers(ledger);
            Assert.That(rows, Is.Not.Empty, "PARSER BROKEN - see the note in the other test.");

            var orphans = new List<string>();
            foreach (string row in rows)
            {
                if (!live.Contains(row))
                    orphans.Add(row);
            }

            // This is the direction that catches a RENAME. The ND500/ND5000 sweep on 2026-08-28
            // renamed 95 identifiers; had it touched an N5MicroFunction member, the ledger would
            // still describe the old name and would be describing nothing at all - while looking
            // complete.
            Assert.That(orphans, Is.Empty,
                "These ledger rows name enum members that DO NOT EXIST:\n  "
                + string.Join("\n  ", orphans)
                + "\n\nThe member was renamed or removed and the ledger was not updated, so those "
                + "rows now describe nothing while making the table look complete.");
        }

        [Test]
        public void LedgerAgreesWithTheServicerAboutWhichPathsHaveAnArm()
        {
            string root = FindRepoRoot();
            string ledger = ReadRequired(root, LedgerRelativePath, "MON path ledger");
            string servicer = ReadRequired(root, ServicerRelativePath, "servicer source");

            // Which members does the dispatch actually have a `case` arm for?
            var dispatched = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(
                         servicer, @"case\s+N5MicroFunction\.(?<name>[A-Za-z][A-Za-z0-9]*)\s*:"))
            {
                dispatched.Add(m.Groups["name"].Value);
            }

            Assert.That(dispatched, Is.Not.Empty,
                "PARSER BROKEN, not the servicer: found no `case N5MicroFunction.X:` arms at all. "
                + "The dispatch was restructured (a jump table, a dictionary) and this test can no "
                + "longer read it. Fix the parser rather than deleting the check.");

            HashSet<string> rows = LedgerRowMembers(ledger);
            Assert.That(rows, Is.Not.Empty, "PARSER BROKEN - see the note in the other test.");

            // A member with an arm but no row is the dangerous direction: a path that DOES
            // something, undeclared. (The reverse - a row for a member with no arm - is legitimate:
            // the default arm throws for unknown MICFUs, and that is itself a declared behaviour.)
            var dispatchedButUndeclared = new List<string>();
            foreach (string name in dispatched)
            {
                if (!rows.Contains(name))
                    dispatchedButUndeclared.Add(name);
            }

            Assert.That(dispatchedButUndeclared, Is.Empty,
                "These MICFU paths have a `case` arm in the servicer - so they DO something - but "
                + "no ledger row saying what:\n  " + string.Join("\n  ", dispatchedButUndeclared)
                + "\n\nThis is the direction that matters: a path that acts without a declared "
                + "answer is exactly how \"are we running simulated MON calls?\" became "
                + "unanswerable on 2026-08-24.");
        }
    }
}
