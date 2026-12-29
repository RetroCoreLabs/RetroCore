//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// The harness prints "LANE: Functional|Microword" at the start of every domain run, and that
    /// banner is what every later reading is interpreted against - including the
    /// ArmedButUnavailable warnings, which name instruments that cannot serve the lane.
    ///
    /// <para>So the banner has to agree with the condition that actually ATTACHES the microword
    /// engine. MEASURED 2026-09-24: it did not. The attach reads
    /// <c>!string.IsNullOrEmpty(RETROCORE_ND500_MICROWORD_CS)</c> and the banner read
    /// <c>!= null</c>, so an EMPTY value ran the functional engine and announced
    /// "LANE: Microword". A CONVERT-DOM run was read as a microword result for that reason.
    /// The empty value is not exotic: <c>$env:X=''</c> in PowerShell sets an empty string rather
    /// than removing the variable, so an ordinary attempt to unset it lands exactly there.</para>
    ///
    /// <para>A FALSE banner is the mirror of the silence the banner exists to prevent, and just as
    /// believable - the same argument the registry tests make about a false
    /// "produces NOTHING on this lane" warning. This test pins the two tests to the same shape by
    /// reading the harness source, which is the only way to catch them drifting apart again
    /// without booting SINTRAN.</para>
    /// </summary>
    [TestFixture]
    public sealed class LaneBannerMatchesAttachTests
    {
        private const string HarnessFile = "Machines/NorskData/RetroCore.Machines.ND100/tests/ND100/Nd100SintranNd500BootHarnessTests.cs";

        [Test]
        public void Lane_banner_uses_the_same_emptiness_test_as_the_microword_attach()
        {
            string path = Path.Combine(RepoRoot(), HarnessFile.Replace('/', Path.DirectorySeparatorChar));
            Assert.That(File.Exists(path), Is.True, $"harness not found: {HarnessFile}");
            string text = File.ReadAllText(path);

            // Every place the lane variable is TESTED (not merely read into a local).
            var nullCompares = Regex.Matches(
                text,
                @"GetEnvironmentVariable\(""RETROCORE_ND500_MICROWORD_CS""\)\s*!=\s*null");

            Assert.That(nullCompares.Count, Is.EqualTo(0),
                "a `!= null` test on RETROCORE_ND500_MICROWORD_CS treats an EMPTY value as "
                + "microword, while the attach treats it as functional - that combination prints "
                + "the wrong lane and warns about the wrong instruments. Use "
                + "!string.IsNullOrEmpty(...), the same test the attach uses.");

            // And the attach itself must still be the emptiness-aware form, so this test cannot
            // pass by both sides drifting to `!= null` together.
            Assert.That(
                text.Contains("!string.IsNullOrEmpty(_mwCs)", StringComparison.Ordinal),
                Is.True,
                "the microword attach no longer guards on !string.IsNullOrEmpty(_mwCs); if the "
                + "attach condition moved, this test is checking the wrong thing and has gone "
                + "blind - which is the failure it exists to catch");
        }

        /// <summary>
        /// Walks up from the test binary to the repository root.
        /// </summary>
        /// <returns>
        /// The full path of the directory that contains <c>Emulated.Tests</c>.
        /// </returns>
        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "CPU", "RetroCore.CPU.ND500")))
            {
                dir = dir.Parent;
            }
            Assert.That(dir, Is.Not.Null, "could not find the repo root from the test directory");
            return dir.FullName;
        }
    }
}
