//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.nd500if
{
    /// <summary>
    /// Fails when an ND-500 diagnostic exists, is correct, and nothing calls it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> Five times in one session (2026-08-29) the instrument that would have
    /// answered the open question already existed and was silent because no harness called it:
    /// <c>TrapConditionReport</c> (which had been stamping event-clock sequence numbers all
    /// along), the chain-visit ring, <c>MonPathReport</c>, <c>DiagPcWatch</c>, and
    /// <c>UncaughtProtectionFaults</c>. A manual audit then found SIX ND-500 reports called by
    /// neither harness - and three of them answered the question open at that moment.</para>
    /// <para><b>This is the only check in the tree that finds MISSING measurement.</b> Every
    /// other test asserts that a measurement is correct. None of them notices that a view nobody
    /// asked for would have shown the answer.</para>
    /// <para><b>Read the per-lane split, not just the total.</b> A report called by exactly ONE
    /// harness usually means the sister lane is blind to it - someone already needed that view
    /// and the other lane never got it. That is how <c>SwpfuHistogram</c> surfaced: the octobus
    /// harness printed it and the classic harness never did, so the two lanes could not be
    /// compared until it was added. The per-lane columns below are therefore the useful output,
    /// and the hard failure is reserved for reports NO lane calls at all.</para>
    /// <para><b>WHAT THIS TEST DOES NOT CHECK - read before trusting a green run.</b> It asks
    /// only whether SOMETHING calls a report. It does NOT check that the calls cover the phase
    /// you care about. Measured 2026-08-29: the per-step MICFU histogram is called - so this test
    /// is happy - but only from the interactive session-line helper, so `place-domain`, the step
    /// both lanes were actually debugging, had no per-step census at all. A green result here
    /// means "wired somewhere", never "wired where the question is".</para>
    /// <para>That is a general shape worth recognising in any check: <b>the check is real, and its
    /// precondition is narrower than its name suggests.</b> The sister case on the ND-5000 lane is
    /// the decline-storm detector - it requires CONSECUTIVE same-MICFU declines with nothing
    /// serviced between, so interleaved watchdog traffic makes a real refusal loop untrippable, and
    /// "no decline storm" therefore rules out a TIGHT loop rather than a loop. Both checks earn
    /// their keep; neither means what its name implies.</para>
    /// <para><b>Deliberately source-text based.</b> Reflection can enumerate the methods but
    /// cannot see who calls them, and a call-graph analyser is far more machinery than this
    /// needs. Scanning the harness sources for the method name is crude, has no false negatives
    /// that matter here (a name that appears is a name that is referenced), and costs
    /// milliseconds.</para>
    /// </remarks>
    [TestFixture]
    public class DiagnosticsHaveCallersTests
    {
        /// <summary>Reports whose absence from every lane is accepted, each with a reason.</summary>
        /// <remarks>
        /// An allow-list entry is a CLAIM that the report is not needed. Put the reason in, so a
        /// later reader can disagree with it. Do not add a name here to make the test green.
        /// </remarks>
        private static readonly Dictionary<string, string> Exempt = new Dictionary<string, string>
        {
            ["DumpHeaderInfo"] = "DOM header dump - used from ad-hoc tooling and one-off tests, not from a boot lane",
        };

        /// <summary>Method-name suffixes/prefixes that mark a method as a diagnostic view.</summary>
        private static bool LooksLikeDiagnostic(string name)
            => name.EndsWith("Report", StringComparison.Ordinal)
            || name.EndsWith("Histogram", StringComparison.Ordinal)
            || name.EndsWith("Census", StringComparison.Ordinal)
            || (name.StartsWith("Dump", StringComparison.Ordinal) && name.Length > 4);

        /// <summary>
        /// True when the harness source references the report. Matches both `.Name(` for methods
        /// and `.Name` for property getters - a property is called without parentheses, so a
        /// paren-only match reports every property as an orphan.
        /// </summary>
        private static bool Referenced(string source, string name)
            => source.Contains("." + name + "(", StringComparison.Ordinal)
            || source.Contains("." + name + ")", StringComparison.Ordinal)
            || source.Contains("." + name + " ", StringComparison.Ordinal)
            || source.Contains("." + name + ";", StringComparison.Ordinal);

        private static string RepoRoot()
        {
            // Walk up from the test binary until the solution folder is found. Deliberately not a
            // hardcoded path: this test must survive the repo moving.
            DirectoryInfo? d = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "RetroCore.slnx"))) d = d.Parent;
            return d?.FullName ?? throw new DirectoryNotFoundException("RetroCore.slnx not found above the test binary");
        }

        [Test]
        public void EveryNd500Diagnostic_IsPrintedBySomeLane()
        {
            string root = RepoRoot();
            string classicHarness = Path.Combine(root, "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs");
            string octobusHarness = Path.Combine(root, "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd5000OctobusBootHarnessTests.cs");
            Assert.That(File.Exists(classicHarness), Is.True, $"classic harness not found at {classicHarness}");
            Assert.That(File.Exists(octobusHarness), Is.True, $"octobus harness not found at {octobusHarness}");

            string classic = File.ReadAllText(classicHarness);
            string octobus = File.ReadAllText(octobusHarness);

            // Every public diagnostic view on the ND-500 CPU and its servicer.
            List<string> names = new List<string>();
            Assembly hw = typeof(RetroCore.CPU.ND500.CpuND500).Assembly;
            Type[] types =
            {
                typeof(RetroCore.CPU.ND500.CpuND500),
                hw.GetType("RetroCore.CPU.ND500.Servicer.Nd500MicrocodeServicer")!,
            };
            for (int t = 0; t < types.Length; t++)
            {
                if (types[t] == null) continue;
                MethodInfo[] ms = types[t].GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                for (int i = 0; i < ms.Length; i++)
                {
                    MethodInfo m = ms[i];
                    if (m.GetParameters().Length != 0) continue;      // views take no arguments
                    if (m.ReturnType != typeof(string)) continue;      // and return text
                    // Property getters arrive as get_X. Report the PROPERTY name - the harness
                    // calls it as `.X`, and printing `get_X` would send a reader looking for a
                    // method that does not exist. (Three diagnostics were only found because
                    // properties were included at all; a methods-only audit missed them.)
                    string name = m.Name.StartsWith("get_", StringComparison.Ordinal) ? m.Name.Substring(4) : m.Name;
                    if (!LooksLikeDiagnostic(name)) continue;
                    if (names.Contains(name)) continue;
                    names.Add(name);
                }
            }
            names.Sort(StringComparer.Ordinal);
            Assert.That(names.Count, Is.GreaterThan(0), "no diagnostic views discovered - the filter is wrong, not the code");

            StringBuilder table = new StringBuilder();
            table.Append("ND-500 diagnostic coverage per lane").Append(Environment.NewLine);
            table.Append(string.Format("{0,-34} {1,-8} {2,-8} {3}", "REPORT", "CLASSIC", "OCTOBUS", "NOTE")).Append(Environment.NewLine);

            List<string> orphans = new List<string>();
            List<string> oneLaneOnly = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i];
                bool inClassic = Referenced(classic, n);
                bool inOctobus = Referenced(octobus, n);
                string note = "";
                if (!inClassic && !inOctobus)
                {
                    if (Exempt.ContainsKey(n)) note = "exempt: " + Exempt[n];
                    else { note = "<-- NO LANE CALLS THIS"; orphans.Add(n); }
                }
                else if (inClassic != inOctobus)
                {
                    note = inClassic ? "classic only - octobus is blind to it" : "octobus only - classic is blind to it";
                    oneLaneOnly.Add(n);
                }
                table.Append(string.Format("{0,-34} {1,-8} {2,-8} {3}", n, inClassic ? "yes" : "-", inOctobus ? "yes" : "-", note))
                     .Append(Environment.NewLine);
            }

            // The one-lane list is INFORMATION, not a failure: a view can legitimately belong to
            // one generation. Printing it is the point - it is the list of each lane's blind spots.
            table.Append(Environment.NewLine)
                 .Append($"{names.Count} diagnostics, {orphans.Count} called by no lane, {oneLaneOnly.Count} called by exactly one")
                 .Append(Environment.NewLine);
            TestContext.Out.WriteLine(table.ToString());

            Assert.That(orphans, Is.Empty,
                "These ND-500 diagnostics exist, are correct, and NOTHING prints them: "
                + string.Join(", ", orphans)
                + ". Wire each into a lane, or add it to Exempt WITH A REASON. "
                + "An instrument nobody calls is the failure mode this test exists for.");
        }
    }
}
