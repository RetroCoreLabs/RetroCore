//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests
{
    /// <summary>
    /// The notice screen wraps by hand so a file path is never cut mid-word. This checks the
    /// wrapping actually fits the screen.
    ///
    /// <para>It matters because the notice is what a user sees when something has already gone
    /// wrong — a missing ROM, a CPU fault — and the most important thing on it is usually a path
    /// they have to act on. A line that overflows gets hard-wrapped by the terminal at column 80,
    /// which is exactly the mid-path break the hand wrapping exists to avoid.</para>
    /// </summary>
    [TestFixture]
    public class NoticeScreenWrapTests
    {
        [Test]
        public void AnUnbrokenTokenStillFitsTheScreen()
        {
            // The hard case: no spaces to break on, so the wrapper must cut at the width. A
            // continuation line also carries a 4-space indent, and if the cut does not account for
            // that the line is indent + width and the terminal wraps it anyway.
            string token = new string('X', 200);

            TerminalDisplay display = NoticeScreen.Build("Long token", new List<string> { token });

            // Checking only "no row is wider than 80" does NOT catch this: the terminal has already
            // hard-wrapped the overflow by the time the row is read, so the damage shows up as a
            // tiny ORPHAN row after each full one (the broken version produced 80, 3, 80, 3, 46).
            // The orphans are what the assertion has to look for.
            List<int> lengths = new List<int>();
            for (int y = 0; y < NoticeScreen.Rows; y++)
            {
                string trimmed = (display.Terminal.GetViewLine(y) ?? string.Empty).TrimEnd();
                TestContext.Out.WriteLine("tok " + y.ToString("00") + " [" + trimmed.Length.ToString("00") + "]");
                lengths.Add(trimmed.Length);
            }

            List<string> problems = new List<string>();
            for (int y = 0; y < lengths.Count; y++)
            {
                if (lengths[y] > NoticeScreen.Columns) problems.Add("row " + y + " is " + lengths[y] + " columns");

                // An orphan: a very short line with more content directly under it.
                bool moreFollows = y + 1 < lengths.Count && lengths[y + 1] > 0;
                if (lengths[y] > 0 && lengths[y] < 8 && moreFollows)
                {
                    problems.Add("row " + y + " is an orphan of " + lengths[y] + " columns");
                }
            }

            Assert.That(problems, Is.Empty,
                "Unbroken-token wrapping does not fit the screen: " + string.Join("; ", problems));
        }

        [Test]
        public void NoPaintedLineOverflowsTheScreenWidth()
        {
            // A realistic offender: the kind of path the missing-ROM notice prints.
            string longPath = "searched: C:\\Users\\someone\\OneDrive\\Documents\\RetroCore\\Machines\\Macintosh\\ROMs "
                + "and C:\\Users\\someone\\OneDrive\\Documents\\RetroCore\\Machines\\Macintosh\\unsorted";

            TerminalDisplay display = NoticeScreen.Build("Required ROM missing",
                new List<string> { "Machine: MacIIci", string.Empty, longPath });

            List<string> overflow = new List<string>();
            for (int y = 0; y < NoticeScreen.Rows; y++)
            {
                string line = display.Terminal.GetViewLine(y) ?? string.Empty;
                string trimmed = line.TrimEnd();
                TestContext.Out.WriteLine(y.ToString("00") + " [" + trimmed.Length.ToString("00") + "] " + trimmed);

                if (trimmed.Length > NoticeScreen.Columns)
                {
                    overflow.Add("row " + y + " is " + trimmed.Length + " columns");
                }
            }

            Assert.That(overflow, Is.Empty,
                "These lines are wider than the screen, so the terminal hard-wraps them and breaks "
                + "the path anyway: " + string.Join("; ", overflow));
        }
    }
}
