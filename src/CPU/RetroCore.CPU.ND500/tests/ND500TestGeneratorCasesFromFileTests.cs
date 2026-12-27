//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Pins the two behaviours of <see cref="ND500TestGenerator.CasesFromFile"/> that plan item H1
    /// exists for. Both are easy to "fix" into something worse, so they are held by tests rather
    /// than by a comment.
    /// </summary>
    [TestFixture]
    public class ND500TestGeneratorCasesFromFileTests
    {
        /// <summary>
        /// A missing corpus file must yield exactly ONE case, and that case must be ignored.
        ///
        /// The failure this replaces: the loader threw, and because every caller is a
        /// TestCaseSource enumerator, NUnit reported a missing GENERATOR OUTPUT as ~21 failing
        /// tests on a clean checkout - with nothing wrong in the CPU at all.
        /// </summary>
        [Test]
        public void MissingCorpusFile_YieldsOneIgnoredCase_NotAFailure()
        {
            string absent = Path.Combine(TestContext.CurrentContext.TestDirectory,
                                         "Instructions", "JsonTests", "no-such-corpus-file.json");
            Assert.That(File.Exists(absent), Is.False, "the test needs a path that really is absent");

            int count = 0;
            string name = null;
            foreach (TestCaseData tc in ND500TestGenerator.CasesFromFile(absent, "Probe"))
            {
                count++;
                name = tc.TestName;
                Assert.That(tc.RunState, Is.EqualTo(NUnit.Framework.Interfaces.RunState.Ignored),
                            "a not-yet-generated corpus is a SETUP condition, so the case must be "
                            + "ignored - reporting it as a failure is what H1 is about");
            }

            Assert.That(count, Is.EqualTo(1), "exactly one placeholder case, naming the absent file");
            Assert.That(name, Does.Contain("Probe"), "the placeholder carries the caller's prefix");
        }

        /// <summary>
        /// And it must NEVER answer an empty sequence.
        ///
        /// An empty source discovers zero tests SILENTLY, which is precisely how a real corpus
        /// loss would hide - far worse than a fresh checkout looking untidy. This is the reason
        /// the fix is a placeholder case and not `return Array.Empty`.
        /// </summary>
        [Test]
        public void MissingCorpusFile_NeverYieldsNothing()
        {
            string absent = Path.Combine(TestContext.CurrentContext.TestDirectory,
                                         "Instructions", "JsonTests", "also-absent.json");

            IEnumerator<TestCaseData> e = ND500TestGenerator.CasesFromFile(absent, "Probe").GetEnumerator();
            Assert.That(e.MoveNext(), Is.True,
                        "an empty sequence would make a lost corpus invisible - see H1");
        }
    }
}
