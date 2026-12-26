//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// The build stamp shown in Help / About.
    /// </summary>
    /// <remarks>
    /// <para><b>What these are really guarding</b></para>
    /// The stamp is produced by MSBuild, not by C#, so the code can be perfect while the project
    /// file quietly stops stamping and About shows "unknown" for ever. Nothing in a compile would
    /// notice. These assert the values are actually present and actually look like a date and a
    /// commit — which is the only way the build file itself gets tested.
    /// </remarks>
    [TestFixture]
    public class BuildIdentityTests
    {
        /// <summary>
        /// The build recorded a date, in the format the project file writes.
        /// </summary>
        [Test]
        public void TheBuildRecordedItsDate()
        {
            Assert.That(BuildIdentity.BuildDate, Is.Not.EqualTo(BuildIdentity.Unknown),
                "no BuildDate was stamped — check the AssemblyMetadata items in "
                + "RetroCore.Desktop.csproj.");

            Assert.That(DateTime.TryParseExact(BuildIdentity.BuildDate, "yyyy-MM-dd",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime built),
                        Is.True,
                        "BuildDate should read like 2026-09-10, but was: " + BuildIdentity.BuildDate);

            // A build cannot have happened in the future, and one from before this feature existed
            // means a stale stamp is being read rather than a fresh one.
            Assert.That(built, Is.LessThanOrEqualTo(DateTime.Now.AddDays(1)),
                "the stamped build date is in the future.");
        }

        /// <summary>
        /// The build recorded a time of day.
        /// </summary>
        [Test]
        public void TheBuildRecordedItsTime()
        {
            Assert.That(BuildIdentity.BuildTime, Is.Not.EqualTo(BuildIdentity.Unknown),
                "no BuildTime was stamped.");

            Assert.That(TimeSpan.TryParseExact(BuildIdentity.BuildTime, "hh\\:mm\\:ss",
                            CultureInfo.InvariantCulture, out TimeSpan _),
                        Is.True,
                        "BuildTime should read like 14:31:07, but was: " + BuildIdentity.BuildTime);
        }

        /// <summary>
        /// The build recorded which commit it came from.
        /// </summary>
        /// <remarks>
        /// The commit is captured by running git, which is allowed to fail — on a machine with no
        /// git, or a source tree that is not a checkout, "unknown" is the honest answer and must
        /// not fail the build. It is not the honest answer HERE, though: these tests only ever run
        /// from the repository, so an unknown commit means the capture target stopped working.
        /// </remarks>
        [Test]
        public void TheBuildRecordedItsCommit()
        {
            Assert.That(BuildIdentity.Commit, Is.Not.EqualTo(BuildIdentity.Unknown),
                "no GitCommit was stamped — check the CaptureGitIdentity target.");
            Assert.That(BuildIdentity.Commit.Length, Is.EqualTo(12),
                "the commit is captured with --short=12, so it should be twelve characters; was: "
                + BuildIdentity.Commit);
            Assert.That(BuildIdentity.Branch, Is.Not.EqualTo(BuildIdentity.Unknown),
                "no GitBranch was stamped.");
        }

        /// <summary>
        /// The About window's two lines are readable, not fragments.
        /// </summary>
        [Test]
        public void TheAboutLinesReadAsSentences()
        {
            string builtAt = BuildIdentity.DescribeBuiltAt();
            Assert.That(builtAt, Does.Contain(BuildIdentity.BuildDate));
            Assert.That(builtAt, Does.Contain(BuildIdentity.BuildTime));

            string source = BuildIdentity.DescribeSource();
            Assert.That(source, Does.StartWith(BuildIdentity.Commit));
            Assert.That(source, Does.Contain(BuildIdentity.Branch));

            // The dirty flag is the part that stops a hash from claiming a clean tree it does not
            // have, so it has to actually show up when it is set.
            if (BuildIdentity.IsDirty)
            {
                Assert.That(source, Does.Contain("uncommitted changes"));
            }
            else
            {
                Assert.That(source, Does.Not.Contain("uncommitted"));
            }
        }
    }
}
