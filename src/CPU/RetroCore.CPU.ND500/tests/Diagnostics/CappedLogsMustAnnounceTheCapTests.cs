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
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// H3c, "make silence unrepresentable", as a TRIPWIRE rather than a written rule.
    ///
    /// <para>WHY. A diagnostic list with a FIRST-N cap drops every row past the cap and, unless
    /// it says so, its output reads exactly like a complete answer. That is not hypothetical:
    /// on 2026-09-21 a watch on ND-100 logical cell 0o177104 took 5151 write hits, kept the
    /// first 200 - all of them boot-clear zeros - and printed them with no indication that
    /// 4951 more had been dropped. Grepping that output for the value the run existed to find
    /// returned nothing, which reads like "the system never writes it". It cost a run, and the
    /// empty grep was very nearly recorded as a measurement.</para>
    ///
    /// <para>THE RULE. If a diagnostic log has a cap, the code that PRINTS it must say when the
    /// cap was reached. The total (the denominator) must remain visible even when the rows are
    /// a sample of it.</para>
    ///
    /// <para>This is a FLOOR, in the same spirit as <see cref="InstrumentRegistryTests"/>: the
    /// number of capped logs that announce their cap may only go UP. Existing offenders are
    /// printed as the working list rather than failing the build, because the point is to stop
    /// the population growing, not to dump a day's cleanup on whoever runs the suite next.</para>
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    public sealed class CappedLogsMustAnnounceTheCapTests
    {
        /// <summary>A capped diagnostic list is declared as <c>Diag&lt;Name&gt;Max</c>.</summary>
        private static readonly Regex CapField = new Regex(
            @"\bDiag([A-Za-z0-9]+)Max\b", RegexOptions.Compiled);

        /// <summary>
        /// How many capped logs currently announce their cap. MAY ONLY GO UP. Measured
        /// 2026-09-21: <b>4 of 8</b> - Lbyt, LogWatch, PcWatchLog and ValFind. LogWatch and
        /// ValFind were fixed that day, after the 0o177104 run described above; the other two
        /// already complied. The four still silent are printed by the test as the working list.
        /// </summary>
        private const int MinimumAnnouncing = 4;

        /// <summary>
        /// The phrase a dump uses to say its rows are a sample. Kept as a constant so the test
        /// and the harness cannot drift apart silently.
        /// </summary>
        private const string CapWarning = "CAP REACHED";

        [Test]
        public void Capped_diagnostic_logs_say_when_the_cap_was_reached()
        {
            string root = RepoRoot();

            // Every capped log in the emulator, by its <Name> part.
            var capped = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string file in CsFiles(root))
            {
                foreach (Match m in CapField.Matches(File.ReadAllText(file)))
                {
                    capped.Add(m.Groups[1].Value);
                }
            }

            // A log ANNOUNCES its cap when some file that prints it also carries the warning.
            // "Prints it" is taken as referencing the list itself - a file that never mentions
            // Diag<Name>Log cannot be the one dumping it.
            var announcing = new List<string>();
            var silent = new List<string>();
            string[] searchDirs = { "CPU/RetroCore.CPU.ND100", "CPU/RetroCore.CPU.ND500", "Buses/RetroCore.Buses.NDBus", "Machines/NorskData" };

            foreach (string name in capped)
            {
                // Most caps are Diag<Name>Max guarding Diag<Name>Log, but DiagPcWatchLogMax
                // already carries the "Log" - appending another would search for a symbol that
                // does not exist and mark a compliant log silent.
                string listName = name.EndsWith("Log", StringComparison.Ordinal)
                    ? $"Diag{name}" : $"Diag{name}Log";
                bool found = false;
                foreach (string dir in searchDirs)
                {
                    string full = Path.Combine(root, dir);
                    if (!Directory.Exists(full))
                    {
                        continue;
                    }
                    foreach (string file in CsFiles(full))
                    {
                        string text = File.ReadAllText(file);
                        if (text.Contains(listName, StringComparison.Ordinal)
                            && text.Contains(CapWarning, StringComparison.Ordinal))
                        {
                            found = true;
                            break;
                        }
                    }
                    if (found)
                    {
                        break;
                    }
                }
                (found ? announcing : silent).Add(name);
            }

            var sb = new StringBuilder();
            sb.AppendLine($"capped diagnostic logs: {capped.Count}");
            sb.AppendLine($"announce their cap:     {announcing.Count}  ({string.Join(", ", announcing)})");
            sb.AppendLine($"SILENT when truncated:  {silent.Count}");
            sb.AppendLine();
            sb.AppendLine("SILENT - each of these can drop rows and print a partial answer that");
            sb.AppendLine($"reads as a complete one. Add a \"{CapWarning}\" line to whatever dumps them,");
            sb.AppendLine("and keep the total visible so the rows have a denominator:");
            foreach (string s in silent)
            {
                sb.AppendLine($"  Diag{s}Max");
            }
            TestContext.Out.WriteLine(sb.ToString());

            Assert.That(announcing.Count, Is.GreaterThanOrEqualTo(MinimumAnnouncing),
                $"fewer capped logs announce their cap than the floor of {MinimumAnnouncing} - "
                + "a dump lost its cap warning, or the scan broke. A capped log that prints no "
                + "warning reads exactly like a complete answer; see this fixture's remarks for "
                + "the run that cost.");
        }

        private static IEnumerable<string> CsFiles(string dir)
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}worktrees{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;                   // build output and other sessions' worktrees
                }
                yield return file;
            }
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
