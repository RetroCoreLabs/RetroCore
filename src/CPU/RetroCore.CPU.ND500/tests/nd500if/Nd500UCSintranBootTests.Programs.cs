//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#nullable disable
using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroIO.Storage.Ndfs.Drivers;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// ND-500 programs with typed input, run under SINTRAN on the microcode CPU. Each test checks what its own program must print.
    /// </summary>
    public partial class Nd500UCSintranBootTests
    {
        // Milliseconds for one program. ND500_PROGRAM_SECONDS gives another limit, for the long programs of DESMODUR.
        private static readonly int ProgramTimeout = int.TryParse(Environment.GetEnvironmentVariable("ND500_PROGRAM_SECONDS"), out int seconds) ? seconds * 1000 : 300_000;
        private const string Monitor = "N500:";

        // The disk with the ND-500 programs. The libraries, the linker's own files and the two sources are not on it.
        private static readonly string ProgramImagePath =
            Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L_DOM") ?? Path.Combine(TestDataFiles.Folder("NdHardDisks"), "BIGDISK0-L-ALLDOMS-FTNLIB.IMG");

        private const string PlancSource = """
            MODULE hello
                INTEGER ARRAY : stack(0:100)
                BYTES : msg := 'HELLO FROM PLANC ON ND-500!'

                PROGRAM : main
                    INISTACK stack
                    OUTPUT (1,'AL27',msg)
                    OUTPUT (1,'AL1','$')
                ENDROUTINE
            ENDMODULE

            """;

        private const string CSource = """
            main()
            {
                int i, sum;
                sum = 0;
                for (i = 1; i <= 10; i++)
                    sum = sum + i;
                printf("SUM %d\n", sum);
            }

            """;

        private static bool IsProgramTest => (TestContext.CurrentContext.Test.Name ?? string.Empty).StartsWith("Program", StringComparison.Ordinal);

        /// <summary>
        /// TEST-REAL reads a number as text, makes a floating number of it and prints it.
        /// </summary>
        [Test]
        public void Program_TestReal_PrintsTheNumbers()
        {
            StartMonitorAndSwapper();
            const string Prompt = "Give real as ASCII string: ";
            RunProgram("TEST-REAL", Prompt);
            ReadOnlySpan<string> typed = ["1.5", "-0.25", "1234.5", "3.0E10"];
            ReadOnlySpan<string> printed = [" 1.50000000000000E+00", "-2.50000000000000E-01", " 1.23450000000000E+03", " 3.00000000000000E+10"];
            for (int i = 0; i < typed.Length; i++)
            {
                Assert.That(Reply(typed[i], Prompt), Does.Contain("Real value : " + printed[i]));
            }
        }

        /// <summary>
        /// A small PLANC program is compiled, linked and run.
        /// </summary>
        [Test]
        public void Program_Planc_CompileLinkRun()
        {
            StartMonitorAndSwapper("SET-TERMINAL-TYPE,,53", "CREATE-FILE PHELLO:LIST,0", "CREATE-FILE PHELLO:NRF,0");
            RunProgram("PLANC-500-G00", "*");
            Assert.That(Reply("COMPILE PHELLO:PLNC,PHELLO:LIST,PHELLO:NRF", "DIAGNOSTICS"), Does.Contain("LINES COMPILED.       0 DIAGNOSTICS"));
            Reply("EXIT", Monitor);
            Link("PHELLO");
            Assert.That(RunProgram("PHELLO", Monitor), Does.Contain("HELLO FROM PLANC ON ND-500!"));
        }

        /// <summary>
        /// A small C program goes through the C compiler and its code generator, is linked and run.
        /// </summary>
        [Test]
        public void Program_C_CompileLinkRun()
        {
            StartMonitorAndSwapper("SET-TERMINAL-TYPE,,53", "CREATE-FILE CHELLO:LIST,0", "CREATE-FILE CHELLO:NRF,0");
            // The compiler starts itself again by these names, CAT-500 is its code generator.
            Reply("DEFINE-STANDARD-DOMAIN CAT-CAT5-B,CAT-CAT5-B06", Monitor);
            Reply("DEFINE-STANDARD-DOMAIN NC-A,NC-A06", Monitor);
            RunProgram("NC-A06", "1989-01-10");
            Reply("", "NC:");
            Assert.That(Reply("COMPILE CHELLO,CHELLO,CHELLO", "NC:"), Does.Contain("code generation : ok"));
            // It ends in SINTRAN and not in the ND-500 monitor.
            Reply("EXIT", "@");
            EnterMonitor();
            Link("CHELLO");
            Assert.That(RunProgramThatReadsFirst("CHELLO", Monitor), Does.Contain("SUM 55"));
        }

        /// <summary>
        /// The LED editor reads the C program, changes a number in it and writes it to a new file, which SINTRAN then prints.
        /// </summary>
        [Test]
        public void Program_Led_EditsAFile()
        {
            StartMonitorAndSwapper("SET-TERMINAL-TYPE,,53");
            const string Prompt = "LED:";
            RunProgramThatReadsFirst("LED-FORTRAN-A01", Prompt);
            Assert.That(Reply("read CHELLO:C", Prompt), Does.Contain("8 lines read (130 bytes.)"));
            Reply("substitute 10,100", "Manual check");
            Assert.That(Reply("N", Prompt), Does.Contain("1 substitutions."));
            Reply("write \"LEDOUT:C\"", "(Y/N)");
            // One letter is the whole answer. A RETURN after it would move the cursor into the text.
            Assert.That(Reply("N", Prompt, enter: false), Does.Contain("8 lines written (131 bytes)."));
            Reply("exit", Monitor);
            Reply("EXIT", "@");
            Assert.That(Reply("COPY TERMINAL,LEDOUT:C", "@"), Does.Contain("for (i = 1; i <= 100; i++)"));
        }

        /// <summary>
        /// Reads the disk and puts the files on it that the compilers and the linker need. The disk image itself is not changed.
        /// </summary>
        /// <returns>
        /// The disk, in memory.
        /// </returns>
        private static byte[] ReadProgramDisk()
        {
            ReadOnlySpan<string> names =
            [
                "PLANC-LIB.NRF", "NC-LIB.NRF", "CAT-LIB.NRF", "USLIB3.NRF", "LINKER-AUTO.JOB", "LINKER-AUTO-PLNC.JOB", "LINKER-AUTO-C.JOB",
                "LINKER-AUTO-FORT.JOB", "LINKER-B01.HELP", "LINKER-B01.INIT",
            ];
            byte[] disk = File.ReadAllBytes(ProgramImagePath);
            string folder = Path.Combine(TestDataFiles.Folder("Nd500Users"), "SYSTEM");
            using MemoryStream stream = new MemoryStream(disk);
            using NdfsDriver driver = new NdfsDriver();
            driver.Mount(stream, false);
            for (int i = 0; i < names.Length; i++)
            {
                driver.WriteFile("/SYSTEM/" + names[i].Replace('.', ':'), File.ReadAllBytes(Path.Combine(folder, names[i])));
            }

            driver.WriteFile("/SYSTEM/PHELLO:PLNC", SourceFile(PlancSource));
            driver.WriteFile("/SYSTEM/CHELLO:C", SourceFile(CSource));
            AddTestPrograms(disk);
            return disk;
        }

        private static byte[] SourceFile(string text)
        {
            return Encoding.ASCII.GetBytes(text.ReplaceLineEndings("\r\n"));
        }

        /// <summary>
        /// Starts SINTRAN, the ND-500 monitor and the swapper, and gives the ND-500 its memory and swap file.
        /// </summary>
        /// <param name="commands">
        /// SINTRAN commands to give before the monitor is started.
        /// </param>
        private void StartMonitorAndSwapper(params string[] commands)
        {
            BootAndLogin();
            for (int i = 0; i < commands.Length; i++)
            {
                Reply(commands[i], "@");
            }

            EnterMonitor();
            Reply("status", Monitor);
            Reply("load-swapper SWAPPER", Monitor);
            Reply("start-swapper", Monitor);
            Reply("give-n500-pages 100B", Monitor);
            Reply("define-swap-file SWAP-FILE:DATA", Monitor);
        }

        /// <summary>
        /// Links an object file to a domain with the ND Linker.
        /// </summary>
        /// <param name="name">
        /// The name of the object file and the domain.
        /// </param>
        private void Link(string name)
        {
            // LINKER-B01:INIT turns the advanced mode on.
            const string Prompt = "NDL(ADV):";
            RunProgramThatReadsFirst("LINKER-B01", Prompt);
            Reply($"OPEN-DOMAIN \"{name}\"", Prompt);
            Reply("LOAD " + name, Prompt);
            Reply("CLOSE", Prompt);
            Reply("EXIT", Monitor);
        }

        /// <summary>
        /// Places a domain and starts it.
        /// </summary>
        /// <param name="domain">
        /// The name of the domain.
        /// </param>
        /// <param name="expected">
        /// The text to wait for.
        /// </param>
        /// <returns>
        /// What came on the terminal from the start to the text.
        /// </returns>
        private string RunProgram(string domain, string expected)
        {
            Reply("place-domain " + domain, Monitor);
            return Reply("run", expected);
        }

        /// <summary>
        /// Places and starts a domain that reads a line before it prints anything: C programs, the linker and LED take their arguments
        /// that way. An empty line is typed.
        /// </summary>
        /// <param name="domain">
        /// The name of the domain.
        /// </param>
        /// <param name="expected">
        /// The text to wait for.
        /// </param>
        /// <returns>
        /// What came on the terminal from the empty line to the text.
        /// </returns>
        private string RunProgramThatReadsFirst(string domain, string expected)
        {
            Reply("place-domain " + domain, Monitor);
            Type("run");
            RunFor(3_000);
            return Reply("", expected);
        }

        /// <summary>
        /// Types a line and waits for a text. The test fails if it does not come.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="expected">
        /// The text to wait for.
        /// </param>
        /// <param name="enter">
        /// False to type the text without a RETURN.
        /// </param>
        /// <returns>
        /// What came on the terminal.
        /// </returns>
        private string Reply(string line, string expected, bool enter = true)
        {
            int from = ConsoleLength();
            Type(line, enter);
            int found = RunUntilAny(from, ProgramTimeout, expected);
            RunFor(1_000);
            string answer = ConsoleText().Substring(from);
            GateLine("[program] " + line);
            GateLine(answer);
            if (found != 0)
            {
                DumpTraps(line);
            }

            Assert.That(found, Is.Zero, $"'{expected}' must come after '{line}'. The terminal shows:\n{answer}");
            return answer;
        }

        /// <summary>
        /// Prints the last instructions and traps of the microcode CPU.
        /// </summary>
        /// <param name="line">
        /// The line that was typed last.
        /// </param>
        private void DumpTraps(string line)
        {
            DumpEngineState("after " + line);
            if (_adapter == null)
            {
                return;
            }

            PrintLines("traps", _adapter.Cpu.TrapTrail);
            PrintLines("illegal instructions", _adapter.Cpu.IllegalTrail);
            PrintLines("instructions", _adapter.Cpu.ITrace);
        }

        /// <summary>
        /// Prints a list of lines.
        /// </summary>
        /// <param name="title">
        /// The title.
        /// </param>
        /// <param name="lines">
        /// The lines.
        /// </param>
        private static void PrintLines(string title, System.Collections.Generic.IReadOnlyList<string> lines)
        {
            TestContext.Out.WriteLine($"----- {title}: {lines.Count} -----");
            for (int i = 0; i < lines.Count; i++)
            {
                TestContext.Out.WriteLine("  " + lines[i]);
            }
        }
    }
}
