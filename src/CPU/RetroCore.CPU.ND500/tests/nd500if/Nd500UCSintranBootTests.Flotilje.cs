//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable disable
using System;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// FLOTILJE (DHB 87.06.03), Norsk Data's floating point test, run under SINTRAN on the microcode CPU. It makes random numbers, works out the result and the status itself, and compares.
    /// </summary>
    public partial class Nd500UCSintranBootTests
    {
        private const string EndOfFlotilje = "END OF TEST";

        // The questions, by a piece of their text, and the answers. ND500_LOOPS gives another number of rounds, ND500_HIT_FACTOR another hit factor.
        private static readonly string[] s_flotiljeQuestions = ["(R/L/S)", "(S/C/L)", "HOW MANY LOOPS", "HIT TEST FACTOR", "<CR> = CONTINUE"];
        private static readonly string[] s_flotiljeAnswers = ["R", "C", "1", "0", ""];

        /// <summary>
        /// Runs the test with its own random numbers. It may report no error.
        /// </summary>
        [Test]
        [Explicit("Long")]
        public void Program_Flotilje()
        {
            BootAndLogin();
            EnterMonitor();
            Reply("status", Monitor);
            Reply("give-n500-pages 100B", Monitor);
            Reply("define-swap-file SWAP-FILE:DATA", Monitor);
            Reply("d-place (N500-USER-TEST)FLOTILJE", Monitor);
            int start = ConsoleLength();
            string line = "run";
            bool enter = true;
            for (int asked = 0; asked < 200; asked++)
            {
                int from = ConsoleLength();
                Type(line, enter);
                int found = RunUntilAny(from, ProgramTimeout, "/:", ") :", "= 2 :", "= END :", Monitor);
                RunFor(1_000);
                string text = ConsoleText().Substring(from);
                GateLine(text);
                if (found < 0)
                {
                    DumpTraps(line);
                }

                if (found < 0 || text.Contains(Monitor, StringComparison.Ordinal))
                {
                    break;
                }

                // The last question in the text is the one that waits.
                int last = -1;
                line = null;
                for (int i = 0; i < s_flotiljeQuestions.Length; i++)
                {
                    int at = text.LastIndexOf(s_flotiljeQuestions[i], StringComparison.Ordinal);
                    if (at > last)
                    {
                        last = at;

                        // The letters and the hit factor are read as one key; an Enter after them would answer the next question.
                        enter = s_flotiljeQuestions[i] is "HOW MANY LOOPS" or "<CR> = CONTINUE";
                        string set = i == 2 ? Environment.GetEnvironmentVariable("ND500_LOOPS") : i == 3 ? Environment.GetEnvironmentVariable("ND500_HIT_FACTOR") : null;
                        line = set ?? s_flotiljeAnswers[i];
                    }
                }

                Assert.That(line, Is.Not.Null, "A question without an answer here:\n" + text);
            }

            string printed = ConsoleText().Substring(start);
            Assert.That(printed, Does.Contain(EndOfFlotilje));
            Assert.That(printed, Does.Not.Contain("ERROR"));
        }
    }
}
