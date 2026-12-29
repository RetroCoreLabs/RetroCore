//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using RetroCore.CPU.ND100.Diagnostics;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// Keeps <see cref="InstrumentRegistry"/> honest against the source tree.
    ///
    /// <para>WHY THIS EXISTS. The 2026-08-29 friction review asked for an instrument catalogue.
    /// <c>ND500UC/DIAGNOSTICS.md</c> was written two days later and never updated again: measured
    /// on 2026-09-21, 112 instrument environment variables existed in this tree and NONE was named
    /// in it. The lesson taken was to prefer things that FAIL LOUDLY when they fall out of date,
    /// so the catalogue moved into code and this test is what makes it load-bearing.</para>
    ///
    /// <para>The load-bearing assertion is <see cref="Registry_entries_are_still_read_where_they_claim"/>:
    /// a registered instrument whose variable is no longer read in its declaring file FAILS. That
    /// is what a Markdown file could never do, and it is why a renamed or deleted instrument
    /// cannot rot here unnoticed.</para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class InstrumentRegistryTests
    {
        /// <summary>
        /// Instrument-shaped environment variables, by prefix. Deliberately narrow: this is about
        /// ND-500 diagnostics, not every environment variable the tree reads.
        /// </summary>
        private static readonly Regex EnvCall = new Regex(
            // `ND500(?:UC)?_` - the UC is optional TOGETHER. It used to read `ND500UC?_`, which
            // makes only the C optional and therefore REQUIRES the U, so the whole plain `ND500_*`
            // family was invisible to this scan. Caught 2026-09-24 by an arithmetic mismatch in
            // this test's own output: 135 knobs found, 30 registered, 108 unregistered - which
            // does not close, because 3 REGISTERED rows (ND500_ITRACE_WINDOW,
            // ND500_ITRACE_FRAMEWORDS, ND500_DEMANDTRAIL_SEG) were not in the scan at all.
            // A coverage scan that silently omits a whole prefix under-reports the working list,
            // which is the same failure this registry exists to prevent, one level up.
            @"GetEnvironmentVariable\(""(ND500(?:UC)?_[A-Z0-9_]+|ND100_[A-Z0-9_]+|RETROCORE_[A-Z0-9_]+|CONVDOM_[A-Z0-9_]+)""\)",
            RegexOptions.Compiled);

        /// <summary>
        /// The directories scanned. Kept explicit so an unrelated project cannot silently inflate
        /// the population and move the floor.
        /// </summary>
        private static readonly string[] ScanDirs =
        {
            "CPU/RetroCore.CPU.ND100", "CPU/RetroCore.CPU.ND500",
            "Buses/RetroCore.Buses.NDBus",
            "Machines/NorskData",
            Path.Combine("CPU", "RetroCore.CPU.Microcode.ND500UC"),
        };

        /// <summary>
        /// COVERAGE FLOOR, in the same spirit as the golden sweep's floor gate. The registry is
        /// deliberately incomplete - an entry is only added once its LANE has actually been
        /// established, because a wrong lane is worse than a missing row. This number may only go
        /// UP. If a change makes it drop, either an instrument lost its registration or the scan
        /// broke; both are worth failing for.
        /// </summary>
        // Raised 20 -> 32 -> 36 on 2026-09-24: the eight ND-100 entry-watch knobs added that day,
        // ND100_LOGWATCH2 and ND100_LOGWATCH_AT_RUN, then four functional-lane knobs that only
        // became visible once the scan stopped requiring the U in `ND500UC?_`. Re-pinning the
        // floor is the point of the ratchet - left at 20, all fourteen could be dropped again
        // without a test going red.
        private const int MinimumRegistered = 62;

        /// <summary>
        /// THE ANTI-DECAY ASSERTION. Every registered instrument must still be read by the file it
        /// claims. Rename, move or delete one and this fails, which is the whole reason the
        /// catalogue is code rather than prose.
        /// </summary>
        [Test]
        public void Registry_entries_are_still_read_where_they_claim()
        {
            string root = RepoRoot();
            var problems = new List<string>();

            foreach (Instrument i in InstrumentRegistry.All)
            {
                string path = Path.Combine(root, i.DeclaringFile.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(path))
                {
                    problems.Add($"{i.Env}: declaring file not found - {i.DeclaringFile}");
                    continue;
                }
                string text = File.ReadAllText(path);
                if (!text.Contains($"\"{i.Env}\"", StringComparison.Ordinal))
                {
                    problems.Add($"{i.Env}: no longer read in {i.DeclaringFile} "
                        + "(renamed, moved or deleted - fix the row or drop it)");
                }
            }

            Assert.That(problems, Is.Empty,
                "InstrumentRegistry has drifted from the source:\n  " + string.Join("\n  ", problems));
        }

        /// <summary>
        /// No two rows may claim the same environment variable, and a probe must declare a lane.
        /// A row with <see cref="InstrumentLane.None"/> is a selector or a budget, not a probe, and
        /// must say so by carrying no tag expectation.
        /// </summary>
        [Test]
        public void Registry_rows_are_well_formed()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var problems = new List<string>();

            foreach (Instrument i in InstrumentRegistry.All)
            {
                if (!seen.Add(i.Env))
                {
                    problems.Add($"{i.Env}: duplicate row");
                }
                if (string.IsNullOrWhiteSpace(i.Question))
                {
                    problems.Add($"{i.Env}: no question - a row nobody can search is not useful");
                }
                if (string.IsNullOrWhiteSpace(i.DeclaringFile))
                {
                    problems.Add($"{i.Env}: no declaring file, so the anti-decay check cannot run");
                }
            }

            Assert.That(problems, Is.Empty, string.Join("\n  ", problems));
        }

        /// <summary>
        /// Reports how much of the instrument population is catalogued, and holds a floor so the
        /// number cannot silently fall. Prints the UNREGISTERED names, which is the working list
        /// for whoever extends the registry next - they are the instruments whose lane nobody has
        /// established yet, and therefore exactly the ones that can still answer with silence.
        /// </summary>
        [Test]
        public void Registry_coverage_is_reported_and_does_not_regress()
        {
            string root = RepoRoot();
            var found = new SortedDictionary<string, string>(StringComparer.Ordinal);

            foreach (string dir in ScanDirs)
            {
                string full = Path.Combine(root, dir);
                if (!Directory.Exists(full))
                {
                    continue;
                }
                foreach (string file in Directory.EnumerateFiles(full, "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        || file.Contains($"{Path.DirectorySeparatorChar}worktrees{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                    {
                        continue;                   // build output and other sessions' worktrees
                    }
                    foreach (Match m in EnvCall.Matches(File.ReadAllText(file)))
                    {
                        string env = m.Groups[1].Value;
                        if (!found.ContainsKey(env))
                        {
                            found[env] = Path.GetRelativePath(root, file).Replace('\\', '/');
                        }
                    }
                }
            }

            var unregistered = new List<string>();
            foreach (KeyValuePair<string, string> kv in found)
            {
                if (InstrumentRegistry.Find(kv.Key) == null)
                {
                    unregistered.Add($"{kv.Key}  ({kv.Value})");
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine($"instrument knobs in tree: {found.Count}");
            sb.AppendLine($"registered:               {InstrumentRegistry.All.Length}");
            sb.AppendLine($"unregistered:             {unregistered.Count}");
            sb.AppendLine();
            sb.AppendLine("UNREGISTERED - each of these can still be armed on a lane it cannot serve");
            sb.AppendLine("and answer with silence. Establish the lane, then add a row:");
            foreach (string u in unregistered)
            {
                sb.AppendLine("  " + u);
            }
            TestContext.Out.WriteLine(sb.ToString());

            Assert.That(InstrumentRegistry.All.Length, Is.GreaterThanOrEqualTo(MinimumRegistered),
                $"registry shrank below the floor of {MinimumRegistered} - an instrument lost its "
                + "registration, or the scan broke");
        }

        /// <summary>
        /// THE WARNING MUST NOT LIE IN EITHER DIRECTION. <see cref="InstrumentRegistry.ArmedButUnavailable"/>
        /// exists to say "you armed this and it cannot print on this lane". A FALSE such warning
        /// is the mirror of the silence the registry exists to prevent, and just as believable.
        ///
        /// <para>2026-09-21: with <c>RETROCORE_ND100_OFTWATCH_ADDR</c> armed on the MICROWORD
        /// lane the harness announced "produces NOTHING on Microword" and then printed 154 hits.
        /// <c>Nd100</c> is a separate flag (8), so the bit test against the ND-500 lane made
        /// every ND-100 probe look dead. The ND-100 runs whichever ND-500 lane is selected.</para>
        /// </summary>
        [Test]
        public void Nd100_instruments_are_never_reported_unavailable_for_a_lane_reason()
        {
            var nd100 = new List<Instrument>();
            foreach (Instrument i in InstrumentRegistry.All)
            {
                if ((i.Lanes & InstrumentLane.Nd100) != 0)
                {
                    nd100.Add(i);
                }
            }
            Assert.That(nd100, Is.Not.Empty, "no ND-100 instruments registered - the test is vacuous");

            var wrongly = new List<string>();
            var missed = new List<string>();
            foreach (Instrument i in nd100)
            {
                string? saved = Environment.GetEnvironmentVariable(i.Env);
                try
                {
                    Environment.SetEnvironmentVariable(i.Env, "1");
                    foreach (InstrumentLane lane in new[] { InstrumentLane.Functional, InstrumentLane.Microword })
                    {
                        foreach (string row in InstrumentRegistry.ArmedButUnavailable(lane))
                        {
                            if (row.StartsWith(i.Env + " ", StringComparison.Ordinal))
                            {
                                wrongly.Add($"{i.Env} reported unavailable on {lane}");
                            }
                        }
                    }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(i.Env, saved);
                }
            }

            // And the check must still FIRE for a genuinely wrong-lane probe, or "no warnings"
            // would be meaningless. ND500_SEGDESC_PSN is the standing example: it lives in the
            // functional bridge and cannot serve the microword lane.
            Instrument? functionalOnly = null;
            foreach (Instrument i in InstrumentRegistry.All)
            {
                if (i.Lanes == InstrumentLane.Functional)
                {
                    functionalOnly = i;
                    break;
                }
            }
            if (functionalOnly != null)
            {
                Instrument fo = functionalOnly.Value;   // Instrument is a record struct
                string? saved = Environment.GetEnvironmentVariable(fo.Env);
                try
                {
                    Environment.SetEnvironmentVariable(fo.Env, "1");
                    bool fired = false;
                    foreach (string row in InstrumentRegistry.ArmedButUnavailable(InstrumentLane.Microword))
                    {
                        if (row.StartsWith(fo.Env + " ", StringComparison.Ordinal))
                        {
                            fired = true;
                        }
                    }
                    if (!fired)
                    {
                        missed.Add($"{fo.Env} is Functional-only but was NOT reported "
                            + "unavailable on Microword - the check has gone blind");
                    }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(fo.Env, saved);
                }
            }

            Assert.That(wrongly, Is.Empty,
                "a working ND-100 instrument was declared dead:\n  " + string.Join("\n  ", wrongly));
            Assert.That(missed, Is.Empty,
                "the availability check no longer fires when it should:\n  " + string.Join("\n  ", missed));
        }

        /// <summary>Walks up from the test binary to the repository root.</summary>
        private static string RepoRoot()
        {
            DirectoryInfo? d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null && !Directory.Exists(Path.Combine(d.FullName, "CPU", "RetroCore.CPU.ND500")))
            {
                d = d.Parent;
            }
            Assert.That(d, Is.Not.Null, "could not find the repository root from the test directory");
            return d!.FullName;
        }
    }
}
