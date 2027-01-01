//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable disable
using System;
using System.Text;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// DESMODUR, Norsk Data's own test of the ND-500 instructions (version 88.02.01), run under SINTRAN on the microcode CPU.
    /// </summary>
    /// <remarks>
    /// The disk needs the programs under the user N500-VERIFY-DOM, and <c>VERSION:DATA</c> and <c>SDATA1:DATA</c> to <c>SDATA6:DATA</c> also under SYSTEM: the programs open them
    /// without a user name. <c>ND500_MODULES</c> names other modules than those of the test case.
    /// </remarks>
    public partial class Nd500UCSintranBootTests
    {
        private const string ErrorCount = "NUMBER OF ERRORS IN MODULE:";
        private const string SpeedQuestion = "TESTRUN SPEED";
        private const string ErrorsQuestion = "NUMBER OF ERRORS ALLOWED";
        private const string TypeQuestion = "CPU TYPE=";

        // The questions of the start program SPAR, by a piece of their text, and the answers: every module, complete, going on after an error, on an ND-500/I.
        private static readonly string[] s_questions =
        [
            "DO YOU WANT DEFAULT TESTRUN", "SPECIFY MONITOR TYPE", "MODULE NAMES LISTED", "TESTRUN-MODE", "TEST MODULE RUN", SpeedQuestion, ErrorsQuestion,
            "NUMBER OF TESTRUN LOOPS(", "NUMBER OF LOOPS PR. MODULE", "STOP IN BP INSTRUCTION", "TESTRUN LOOPS FOR STRINGS", TypeQuestion,
        ];

        private static readonly string[] s_answers = ["N", "M", "N", "C", "A", "C", "377", "1", "1", "N", "1", "O"];

        /// <summary>
        /// Runs a number of modules, each a program of its own. No module may find an error.
        /// </summary>
        /// <param name="modules">
        /// The names, with a blank between them, in the order of <c>DESMODUR:MACR</c>.
        /// </param>
        /// <param name="speed">
        /// C for complete or Q for quick, which the modules for strings take as fewer conditions. The others do not look at it (ND-05.017.01, 8.2.1).
        /// </param>
        [TestCase("IFGOBOOT LOADWORD WORDADD TYPELOAD ADDRESSING SIARITH LOGICAL DESCADDR", "C", TestName = "Program_Desmodur_Part1")]
        [TestCase("MIARITH-1 MIARITH-2 FLOAT-COMP FLOAT-ARIT FLOAT-FUNC FLOAT-CONV-W FLOAT-CONV-F FLOAT-CONR LOOPI LOOPD LOOPST INDEX STBITS BITFICKLE SHIFTOP", "C",
            TestName = "Program_Desmodur_Part2_Arithmetic")]
        [TestCase("LOADADDR-1 LOADADDR-2 LOADADDR-3 LOADADDR-4 LOADADDR-5 LOADADDR-6 LOADADDR-7 LOADADDR-8 LOADADDR-9 LOADADDR-10 LOADADDR-11 LOADADDR-12 JUMPER "
            + "ERBE-INIT ERBE-ENTM ERBE-ENTF ERBE-ENTFN ERBE-ENTS ERBE-ENTSN ERBE-ENTT ERBE-ENTB BUDDY I-F-REG", "C", TestName = "Program_Desmodur_Part2_Control")]
        [TestCase("BMOVEFILL STRINGS-1 STRINGS-2 STRINGS-3 STRINGS-4 STRINGS-5 STRINGS-6 STRINGS-7 STRINGS-8 STRINGS-9 STRINGS-10 STRINGS-11 STRINGS-12 STRINGS-13 "
            + "STRINGS-14 STRINGS-15 STRINGS-16 STRINGS-17 STRINGS-18 STRINGS-19", "Q", TestName = "Program_Desmodur_Part3_Strings")]
        [TestCase("BMOVEFILL STRINGS-1 STRINGS-2 STRINGS-3 STRINGS-4 STRINGS-5 STRINGS-6 STRINGS-7 STRINGS-8 STRINGS-9 STRINGS-10 STRINGS-11 STRINGS-12 STRINGS-13 "
            + "STRINGS-14 STRINGS-15 STRINGS-16 STRINGS-17 STRINGS-18 STRINGS-19", "C", TestName = "Program_Desmodur_Part3_StringsComplete")]
        [TestCase("SPEC-REG TRAP-1 TRAP-2 TRAP-3 SPEC-INS TRAP-N-1 TRAP-N-2 TRAP-N-3 TRAP-N-4 TRAP-N-5 TRAP-N-6 TRAP-N-7 AD-HOC", "C", TestName = "Program_Desmodur_Part4_Traps")]
        [Explicit("Long, and needs a disk with the test programs: RETROCORE_BIGDISK0L_DOM")]
        public void Program_Desmodur(string modules, string speed)
        {
            StartWithRoomForOneProgram();
            Reply("d-place (N500-VERIFY-DOM)BOOTSTRAP", Monitor);
            Reply("run", Monitor);
            Reply("d-place (N500-VERIFY-DOM)SPAR", Monitor);
            AnswerTheQuestions(speed);

            string[] names = (Environment.GetEnvironmentVariable("ND500_MODULES") ?? modules).Split(' ');
            StringBuilder wrong = new StringBuilder();
            for (int i = 0; i < names.Length; i++)
            {
                Reply("d-place (N500-VERIFY-DOM)" + names[i], Monitor);
                string printed = Reply("run", Monitor);
                int at = printed.IndexOf(ErrorCount, StringComparison.Ordinal);
                string count = at < 0 ? "no count of errors" : printed.Substring(at + ErrorCount.Length).Split('\r', '\n')[0].Trim();
                GateLine($"[desmodur] {names[i]}: {count}");
                if (at < 0)
                {
                    DumpTraps(names[i]);
                }

                // The D behind the number says that it is decimal.
                if (count != "0D")
                {
                    wrong.AppendLine($"{names[i]}: {count}");
                    TypeAfterAnError();
                }
            }

            Assert.That(wrong.ToString(), Is.Empty);
        }

        /// <summary>
        /// Types the commands of the environment variable ND500_AFTER_ERROR, with a semicolon between them: LOOK-AT-DATA shows what the module has compared.
        /// </summary>
        private void TypeAfterAnError()
        {
            string commands = Environment.GetEnvironmentVariable("ND500_AFTER_ERROR");
            if (string.IsNullOrEmpty(commands))
            {
                return;
            }

            string[] lines = commands.Split(';');
            for (int i = 0; i < lines.Length; i++)
            {
                int from = ConsoleLength();
                Type(lines[i]);
                RunFor(10_000);
                GateLine("[after error] " + ConsoleText().Substring(from));
            }
        }

        /// <summary>
        /// Starts the ND-500 with a table of physical segments that has room for one program.
        /// </summary>
        /// <remarks>
        /// SPAR marks its file of answers with the number of its process segment, and a module looks for the file with its own number. SINTRAN hands the numbers out in a ring: a new
        /// program gets the next three, not the ones that were given back. A table of 15B leaves a ring of three, so every program gets the same number.
        /// </remarks>
        private void StartWithRoomForOneProgram()
        {
            BootAndLogin();
            EnterMonitor();
            Reply("status", Monitor);

            // A question ends with the value that holds now; what is typed before that is lost.
            Reply("set-system-parameters", "B ");
            Reply("15", "B ");
            Reply("", "B ");
            Reply("", "B ");
            Reply("", "B ");

            // The questions start again with the new values until "exit", which stores them. The prompt comes after ESC.
            Reply("", " 15B ");
            Type("exit");
            RunFor(8_000);
            Reply("\u001b", Monitor, false);

            // The table is made when the ND-500 starts, so it must stop first.
            Reply("stop-nd-500", "ND-500(0) stopped");
            Reply("", "@");
            EnterMonitor();
            Reply("status", Monitor);
            Reply("give-n500-pages 100B", Monitor);
            Reply("define-swap-file SWAP-FILE:DATA", Monitor);
        }

        /// <summary>
        /// The answer to one question of SPAR. ND500_MAX_ERRORS gives another number of errors: with 1 a module ends after its first error, and its data is then still there to look at.
        /// ND500_CPU_TYPE gives another processor: G is the ND-500/II, S the ND-5000.
        /// </summary>
        /// <param name="question">
        /// The index of the question.
        /// </param>
        /// <param name="speed">
        /// C or Q.
        /// </param>
        /// <returns>
        /// The answer.
        /// </returns>
        private static string Answer(int question, string speed)
        {
            if (s_questions[question] == SpeedQuestion)
            {
                return speed;
            }

            string setting = s_questions[question] == ErrorsQuestion ? "ND500_MAX_ERRORS" : s_questions[question] == TypeQuestion ? "ND500_CPU_TYPE" : null;
            return (setting is null ? null : Environment.GetEnvironmentVariable(setting)) ?? s_answers[question];
        }

        /// <summary>
        /// Starts SPAR and answers what it asks until the ND-500 monitor is back.
        /// </summary>
        /// <param name="speed">
        /// The answer to the question about the speed.
        /// </param>
        private void AnswerTheQuestions(string speed)
        {
            // SPAR goes on after one letter, and a RETURN behind it would answer the next question. Only a number ends with RETURN.
            string line = "run";
            for (int asked = 0; asked <= s_questions.Length; asked++)
            {
                int from = ConsoleLength();
                Type(line, asked == 0 || char.IsDigit(line[0]));
                int found = RunUntilAny(from, ProgramTimeout, ")?:", Monitor);
                RunFor(1_000);
                string text = ConsoleText().Substring(from);
                GateLine(text);
                if (found == 1 || text.Contains(Monitor, StringComparison.Ordinal))
                {
                    Assert.That(asked, Is.GreaterThan(1), "SPAR must ask its questions");
                    return;
                }

                Assert.That(text.IndexOf(")?:", StringComparison.Ordinal), Is.EqualTo(text.LastIndexOf(")?:", StringComparison.Ordinal)), "One question at a time:\n" + text);
                line = null;
                for (int i = 0; i < s_questions.Length && found == 0; i++)
                {
                    if (text.Contains(s_questions[i], StringComparison.Ordinal))
                    {
                        line = Answer(i, speed);
                    }
                }

                Assert.That(line, Is.Not.Null, "A question without an answer here:\n" + text);
            }

            Assert.Fail("SPAR asks more questions than it has.");
        }
    }
}
