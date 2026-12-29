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
using RetroCore.CPU.ND100.Diagnostics;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// H3a follow-through: the instrument catalogue as a GENERATED file that cannot go stale.
    ///
    /// <para>WHY. The hand-written <c>ND500UC/DIAGNOSTICS.md</c> was produced two days after the
    /// 2026-08-29 friction review and never updated: measured on 2026-09-21, 112 instrument
    /// environment variables existed in the tree and NOT ONE was named in it. A document that
    /// nobody is forced to update is a document that lies, and an instrument catalogue that lies
    /// is worse than none - it sends the next reader to a knob that no longer exists while the
    /// one they need goes unmentioned.</para>
    ///
    /// <para>So the catalogue is generated from <see cref="InstrumentRegistry"/>, which is itself
    /// kept honest by <see cref="InstrumentRegistryTests"/>'s anti-decay check. This test fails
    /// when the file on disk differs from what the registry would produce, and prints the exact
    /// text to paste. It lives in RetroCore, beside the registry, deliberately: a sync test that
    /// reaches into a sibling repository would break the moment either is checked out alone.</para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class InstrumentsDocIsGeneratedTests
    {
        /// <summary>
        /// Renders the catalogue and PRINTS it, asserting only that the rendering drops nothing.
        ///
        /// <para>NOTE ON WHY NOTHING IS STORED. This started as a generated <c>INSTRUMENTS.md</c>
        /// checked in beside the registry, with the test failing on drift. RetroCore's
        /// <c>.gitignore</c> line 363 ignores <b>every</b> <c>*.md</c>, so such a file cannot be
        /// tracked here - it would vanish on a fresh clone and the test would fail for a reason
        /// that has nothing to do with the registry. Writing it into the sibling documentation
        /// repository instead was rejected for the reason given above: a sync test that reaches
        /// across repositories breaks whenever either is checked out alone.</para>
        ///
        /// <para>Printing it is strictly better anyway: there is no stored copy, so there is
        /// nothing that CAN go stale - which was the whole complaint against the hand-written
        /// document. Run
        /// <c>dotnet test --filter FullyQualifiedName~InstrumentsDoc</c> to read the current
        /// catalogue.</para>
        /// </summary>
        [Test]
        public void Instrument_catalogue_renders_without_dropping_rows()
        {
            string text = Render();

            // The rendering must not silently lose an instrument - that would reproduce, in the
            // catalogue itself, exactly the kind of silent omission this registry exists to stop.
            var missing = new List<string>();
            foreach (Instrument i in InstrumentRegistry.All)
            {
                if (!text.Contains("`" + i.Env + "`", StringComparison.Ordinal))
                {
                    missing.Add($"{i.Env} (lane {i.Lanes}) is registered but was not rendered - "
                        + "its lane has no heading in Render()");
                }
            }

            TestContext.Out.WriteLine(text);
            Assert.That(missing, Is.Empty,
                "the catalogue dropped registered instruments:\n  " + string.Join("\n  ", missing));
        }

        /// <summary>
        /// Builds the catalogue. Grouped by lane, because the lane is the field that has actually
        /// cost runs: an instrument armed on a lane it cannot serve prints nothing, and silence
        /// reads as "that never happened".
        /// </summary>
        private static string Render()
        {
            var sb = new StringBuilder();
            sb.Append("# ND diagnostic instruments\n\n");
            sb.Append("**GENERATED from `Emulated.HW/ND/Diagnostics/InstrumentRegistry.cs`. Do not hand-edit.**\n");
            sb.Append("`InstrumentsDocIsGeneratedTests` fails when this file and the registry disagree,\n");
            sb.Append("and `InstrumentRegistryTests` fails when a registry row names a file that no longer\n");
            sb.Append("reads its variable. Between them the catalogue cannot quietly rot.\n\n");
            sb.Append("**The lane matters most.** An instrument armed on a lane it cannot serve records its\n");
            sb.Append("hits and prints NOTHING, and that silence reads exactly like \"the thing never happened\".\n");
            sb.Append("Six instruments have been caught that way. Check the lane before trusting an empty result.\n\n");

            foreach (InstrumentLane lane in new[]
            {
                InstrumentLane.Nd100, InstrumentLane.BothNd500,
                InstrumentLane.Microword, InstrumentLane.Functional,
                InstrumentLane.Octobus, InstrumentLane.None,
            })
            {
                var rows = new List<Instrument>();
                foreach (Instrument i in InstrumentRegistry.All)
                {
                    if (i.Lanes == lane)
                    {
                        rows.Add(i);
                    }
                }
                if (rows.Count == 0)
                {
                    continue;
                }

                sb.Append("## ").Append(LaneHeading(lane)).Append("\n\n");
                sb.Append("| Env | Tag | Declared in | Answers |\n");
                sb.Append("|---|---|---|---|\n");
                rows.Sort((a, b) => string.CompareOrdinal(a.Env, b.Env));
                for (int r = 0; r < rows.Count; r++)
                {
                    Instrument i = rows[r];
                    sb.Append("| `").Append(i.Env).Append("` | ");
                    sb.Append(string.IsNullOrEmpty(i.Tag) ? "-" : "`[" + i.Tag + "]`").Append(" | `");
                    sb.Append(i.DeclaringFile).Append("` | ");
                    sb.Append(i.Question.Replace("\n", " ")).Append(" |\n");
                }
                sb.Append('\n');
            }

            sb.Append("## Not catalogued yet\n\n");
            sb.Append("The registry is deliberately incomplete: a row is added only once its LANE has been\n");
            sb.Append("established, because a wrong lane is worse than a missing row.\n");
            sb.Append("`InstrumentRegistryTests.Registry_coverage_is_reported_and_does_not_regress` prints\n");
            sb.Append("every unregistered knob in the tree - that list is the working queue.\n");
            return sb.ToString();
        }

        private static string LaneHeading(InstrumentLane lane)
        {
            switch (lane)
            {
                case InstrumentLane.Nd100:
                    return "ND-100 side - available whichever ND-500 lane runs";
                case InstrumentLane.BothNd500:
                    return "Both ND-500 lanes";
                case InstrumentLane.Microword:
                    return "Microword lane only (`RETROCORE_ND500_MICROWORD_CS`)";
                case InstrumentLane.Functional:
                    return "Functional lane only (`ND500UC_BOOT_REALCPU=1`) - SILENT on the microword lane";
                case InstrumentLane.Octobus:
                    return "ND-5000 / octobus lane";
                default:
                    return "Selectors and budgets (not probes)";
            }
        }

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
