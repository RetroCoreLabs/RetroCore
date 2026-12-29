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
    /// H3d as a TRIPWIRE: an ND-100-side dump must not sit inside <c>if (_nd500cpu != null)</c>.
    ///
    /// <para>WHY. <c>_nd500cpu</c> is the FUNCTIONAL ND-500. On the MICROWORD lane it is null, so
    /// anything printed inside that guard prints nothing at all - while its instrument goes on
    /// recording hits perfectly well. The output is not an error and not an empty result; it is
    /// SILENCE, and silence reads as "that never happened".</para>
    ///
    /// <para>This is the single most repeated defect in this harness. Five instruments have been
    /// found behind that brace: the PC watch (<c>e4d986a9a</c>), PFCENSUS and PFRING
    /// (<c>3d410d50b</c>), the LOGWATCH dump (2026-09-21), and separately
    /// <c>ND500_SEGDESC_PSN</c>, which lives in the functional bridge and so cannot serve the
    /// microword lane at all. Each one was found by noticing an ARMED instrument that printed
    /// nothing - never by reading the code.</para>
    ///
    /// <para>H3d proposes replacing every per-lane <c>if</c> block with one dump driver. That is
    /// a large change to a file three sessions share; this test attacks the same defect without
    /// the diff, and should stay useful afterwards as the thing that proves the driver works.</para>
    ///
    /// <para>The check is on the printed BANNER, e.g. <c>[MPMWATCH]</c>, because the banner is
    /// the dump. Arming code may legitimately sit anywhere.</para>
    ///
    /// <para>LIMITATION, worth knowing before you chase a phantom: the scan is over raw TEXT, so
    /// a COMMENT inside a guarded block that writes a banner in square brackets trips it too.
    /// That happened while fixing the first two findings. Write such comments without the
    /// brackets - <c>MPMWATCH "shared MPM ring"</c>, not the bracketed form - or the test will
    /// report a dump that is not there.</para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class NoNd100DumpBehindTheFunctionalGuardTests
    {
        /// <summary>The guard that makes a dump microword-blind.</summary>
        private const string Guard = "if (_nd500cpu != null)";

        /// <summary>The harness that owns the per-lane dump blocks.</summary>
        private const string HarnessFile = "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs";

        [Test]
        public void No_nd100_side_dump_sits_inside_the_functional_lane_guard()
        {
            string path = Path.Combine(RepoRoot(), HarnessFile.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(path), Is.True, $"harness not found: {HarnessFile}");
            string text = File.ReadAllText(path);

            var guardedSpans = FunctionalGuardSpans(text);
            Assert.That(guardedSpans.Count, Is.GreaterThan(0),
                $"found no '{Guard}' blocks - the guard was renamed and this test has gone blind, "
                + "which is exactly the failure it exists to catch");

            var problems = new List<string>();
            var checkedTags = new List<string>();

            foreach (Instrument i in InstrumentRegistry.All)
            {
                // Only instruments that the ND-100 side can serve whichever ND-500 lane runs.
                bool nd100Side = i.Lanes == InstrumentLane.Nd100 || i.Lanes == InstrumentLane.BothNd500;
                if (!nd100Side || string.IsNullOrWhiteSpace(i.Tag))
                {
                    continue;
                }
                string banner = $"[{i.Tag}]";
                checkedTags.Add(i.Tag);

                int from = 0;
                while (true)
                {
                    int at = text.IndexOf(banner, from, StringComparison.Ordinal);
                    if (at < 0)
                    {
                        break;
                    }
                    foreach ((int start, int end) in guardedSpans)
                    {
                        if (at > start && at < end)
                        {
                            problems.Add($"{i.Env}: its dump banner {banner} is inside a "
                                + $"'{Guard}' block (char {at}). On the microword lane that "
                                + "prints NOTHING while the instrument still records hits.");
                            break;
                        }
                    }
                    from = at + banner.Length;
                }
            }

            var sb = new StringBuilder();
            sb.AppendLine($"functional-guard blocks in the harness: {guardedSpans.Count}");
            sb.AppendLine($"ND-100-side instrument banners checked: {checkedTags.Count} "
                + $"({string.Join(", ", checkedTags)})");
            TestContext.Out.WriteLine(sb.ToString());

            Assert.That(problems, Is.Empty,
                "an ND-100-side dump is microword-blind:\n  " + string.Join("\n  ", problems));
        }

        /// <summary>
        /// Character spans of every <c>if (_nd500cpu != null) { ... }</c> block, found by
        /// matching braces from the guard. A guard with no brace (a single-statement if, or the
        /// compound conditions at the top of the file) spans nothing and is skipped.
        /// </summary>
        private static List<(int Start, int End)> FunctionalGuardSpans(string text)
        {
            var spans = new List<(int, int)>();
            int from = 0;
            while (true)
            {
                int g = text.IndexOf(Guard, from, StringComparison.Ordinal);
                if (g < 0)
                {
                    break;
                }
                from = g + Guard.Length;

                // The opening brace must be the next non-whitespace character, otherwise this
                // is a single-statement guard and encloses no dump block.
                int p = from;
                while (p < text.Length && char.IsWhiteSpace(text[p]))
                {
                    p++;
                }
                if (p >= text.Length || text[p] != '{')
                {
                    continue;
                }

                int depth = 0;
                int q = p;
                for (; q < text.Length; q++)
                {
                    if (text[q] == '{')
                    {
                        depth++;
                    }
                    else if (text[q] == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            break;
                        }
                    }
                }
                if (depth == 0)
                {
                    spans.Add((p, q));
                }
            }
            return spans;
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
