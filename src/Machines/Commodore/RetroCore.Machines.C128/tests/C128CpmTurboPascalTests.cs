//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

using NUnit.Framework;

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Turbo Pascal 3.01A under CP/M 3.0 on the 80-column screen, the whole way as a person does it: set
    /// up the terminal, write a program in the editor, run it in memory, compile it to a .COM file, save,
    /// leave, run the .COM file, switch the machine off and on, and run it again.
    /// </summary>
    /// <remarks>
    /// <para>The disk is <c>Machines/C128/Disks/cpm.turbo-pascal.d64</c> in the data folder: the C128's CP/M
    /// system disk (28 May 1987) with only CPM+.SYS, CCP.COM and PIP.COM on it, and Turbo Pascal's
    /// TURBO.COM, TURBO.MSG, TURBO.OVR, TINST.COM, TINST.DTA and TINST.MSG, not yet set up for a terminal.
    /// The test works on a copy and never writes to that file.</para>
    /// <para>The terminal is entry 13 of TINST's list, Lear-Siegler ADM-31.</para>
    /// </remarks>
    [TestFixture]
    public sealed class C128CpmTurboPascalTests
    {

        // VDC registers: start of the attributes in the VDC's own memory.
        private const int AttributeStartHigh = 20;
        private const int AttributeStartLow = 21;

        // Real numbers, a loop, strings and a text file.
        private static readonly string[] Program =
        {
            "program demo;",
            "var i, n: integer; s: real; t: string[40]; f: text;",
            "begin",
            "s := 0; for i := 1 to 100 do s := s + 1 / i;",
            "writeln('h(100) = ', s:12:8);",
            "writeln('sqrt 2 = ', sqrt(2):12:9);",
            "t := 'commodore' + ' 128';",
            "writeln(t, ' ', length(t), ' ', pos('128', t));",
            "assign(f, 'data.txt'); rewrite(f);",
            "for i := 1 to 10 do writeln(f, i * i);",
            "close(f); reset(f); n := 0;",
            "while not eof(f) do begin readln(f, i); n := n + i end;",
            "close(f); writeln('sum = ', n);",
            "end.",
        };

        // 1 + 1/2 + ... + 1/100 = 5.18737751763962; the square root of 2 = 1.41421356237310;
        // "commodore 128" has 13 characters, 128 is at 11; 1 + 4 + 9 + ... + 100 = 385.
        private static readonly string[] Results =
        {
            "h(100) =   5.18737752",
            "sqrt 2 =  1.414213562",
            "commodore 128 13 11",
            "sum = 385",
        };

        /// <summary>The whole way, from the first start to the .COM file after a cold start.</summary>
        [Test]
        [Explicit("Long: about six minutes of machine time. Needs the C128 and 1571 ROMs and the disk cpm.turbo-pascal.d64 in the data folder.")]
        public void TurboPascal_WriteRunCompileSave_AndAgainAfterAColdStart()
        {
            string original = C128CpmConsole.FindDisk();
            string folder = Path.Combine(Path.GetTempPath(), "rc-c128-turbo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string disk = Path.Combine(folder, "work.d64");
                File.Copy(original, disk);
                File.SetAttributes(disk, FileAttributes.Normal);
                OsTestReport.Current?.Media("disk in the 1571, device 8 (a copy)", original);

                using (C128Machine first = Start(disk))
                {
                    SetUpTheTerminal(first);
                    WriteTheProgram(first);
                    RunInMemory(first);
                    CompileToFileAndLeave(first);
                    RunTheComFile(first, "com-file");
                    Assert.That(((IStorageMountable)first).Unmount("drive", 0), Is.True, "the disk is taken out");
                }

                using (C128Machine second = Start(disk))
                {
                    C128CpmConsole.Type(second, "dir\r");
                    C128CpmConsole.WaitFor(second, "PAS", 30);
                    C128CpmConsole.WaitForPrompt(second, 10);
                    string list = C128CpmConsole.Screen(second);
                    Assert.That(list, Does.Match("TEST +COM"), "TEST.COM is on the disk");
                    Assert.That(list, Does.Match("TEST +PAS"), "TEST.PAS is on the disk");
                    Assert.That(list, Does.Match("DATA +TXT"), "DATA.TXT is on the disk");
                    RunTheComFile(second, "after-cold-start");
                }
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // ── The steps ──

        private static C128Machine Start(string disk)
        {
            C128Machine c128 = C128CpmConsole.Start(disk);
            Picture(c128, "start", "CP/M's prompt");
            return c128;
        }

        private static void SetUpTheTerminal(C128Machine c128)
        {
            C128CpmConsole.Type(c128, "tinst\r");
            C128CpmConsole.WaitFor(c128, "Enter S, C, or Q", 60);
            C128CpmConsole.Type(c128, "s");
            C128CpmConsole.WaitFor(c128, "Which terminal", 60);
            Assert.That(C128CpmConsole.Screen(c128), Does.Contain("13) Lear-Siegler ADM-31"));
            C128CpmConsole.Type(c128, "13\r");
            C128CpmConsole.WaitFor(c128, "(Y/N)", 30);
            C128CpmConsole.Type(c128, "n");
            C128CpmConsole.WaitFor(c128, "Change to", 30);
            C128CpmConsole.Type(c128, "2\r");
            C128CpmConsole.WaitFor(c128, "Enter S, C, or Q", 60);
            C128CpmConsole.Type(c128, "q");
            C128CpmConsole.WaitForPrompt(c128, 60);
        }

        private static void WriteTheProgram(C128Machine c128)
        {
            C128CpmConsole.Type(c128, "turbo\r");
            C128CpmConsole.WaitFor(c128, "Include error messages", 60);
            Assert.That(C128CpmConsole.Screen(c128), Does.Contain("Lear-Siegler ADM-31"), "TINST's choice is on the disk");
            C128CpmConsole.Type(c128, "y");
            C128CpmConsole.WaitFor(c128, "Free:", 60);
            C128CpmConsole.Run(c128, 2);
            Picture(c128, "menu", "Turbo Pascal's menu");
            AssertHighlighted(c128, "Edit");

            C128CpmConsole.Type(c128, "w");
            C128CpmConsole.WaitFor(c128, "Work file name", 20);
            C128CpmConsole.Type(c128, "test\r");
            C128CpmConsole.WaitFor(c128, "New File", 60);
            C128CpmConsole.Type(c128, "e");
            C128CpmConsole.WaitFor(c128, "Insert", 30);
            for (int i = 0; i < Program.Length; i++)
            {
                C128CpmConsole.Type(c128, Program[i] + "\r");
            }

            C128CpmConsole.Run(c128, 2);
            string[] rows = C128CpmConsole.ScreenRows(c128);
            for (int i = 0; i < Program.Length; i++)
            {
                Assert.That(rows[i + 1], Is.EqualTo(Program[i]), $"line {i + 1} in the editor");
            }

            // The program's last RETURN leaves the cursor in column 1 of line 15.
            C128CpmConsole.Press(c128, HostKey.Up, 3);
            C128CpmConsole.Press(c128, HostKey.Right, 5);
            C128CpmConsole.Press(c128, HostKey.Down, 1);
            C128CpmConsole.Press(c128, HostKey.Left, 2);
            C128CpmConsole.Run(c128, 1);
            Assert.That(C128CpmConsole.ScreenRows(c128)[0], Does.Match("Line 13 +Col 4 "), "the cursor keys move the cursor");
            Picture(c128, "editor", "the program in the editor, cursor on line 13, column 4");

            IInputMachine keyboard = c128;
            keyboard.KeyDown(HostKey.LeftCtrl);
            C128CpmConsole.Run(c128, 0.05);
            C128CpmConsole.Press(c128, HostKey.K, 1);
            keyboard.KeyUp(HostKey.LeftCtrl);
            C128CpmConsole.Run(c128, 0.1);
            C128CpmConsole.Type(c128, "d");
            C128CpmConsole.Run(c128, 3);
        }

        private static void RunInMemory(C128Machine c128)
        {
            C128CpmConsole.Type(c128, "c");
            double seconds = C128CpmConsole.WaitFor(c128, "Data:", 60);
            OsTestReport.Current?.Measure("time to compile 14 lines in memory", "under 60 s",
                seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s of machine time", true);
            TestContext.Out.WriteLine($"compiled in memory in {seconds:0.00} s of machine time");
            Assert.That(C128CpmConsole.Screen(c128), Does.Contain("14 lines"));
            C128CpmConsole.Type(c128, "r");
            C128CpmConsole.WaitFor(c128, "sum = 385", 60);
            Picture(c128, "run-in-memory", "the program's results, run in memory");
            AssertResults(c128);
        }

        private static void CompileToFileAndLeave(C128Machine c128)
        {
            C128CpmConsole.Run(c128, 2);
            C128CpmConsole.Type(c128, "o");
            C128CpmConsole.WaitFor(c128, "Com-file", 30);
            C128CpmConsole.Type(c128, "c");
            C128CpmConsole.WaitFor(c128, "Start address", 30);
            C128CpmConsole.Type(c128, "q");
            C128CpmConsole.Run(c128, 2);
            C128CpmConsole.Type(c128, "c");
            C128CpmConsole.WaitFor(c128, "TEST.COM", 60);
            double seconds = C128CpmConsole.WaitFor(c128, "Data:   362", 90);
            TestContext.Out.WriteLine($"compiled to TEST.COM in {seconds:0.00} s of machine time after its name came");
            C128CpmConsole.Run(c128, 2);
            Picture(c128, "compiled", "compiled to TEST.COM");
            C128CpmConsole.Type(c128, "q");
            C128CpmConsole.WaitFor(c128, "Save (Y/N)", 30);
            C128CpmConsole.Type(c128, "y");
            C128CpmConsole.WaitForPrompt(c128, 60);
        }

        private static void RunTheComFile(C128Machine c128, string picture)
        {
            // Clear the old results away first: 25 empty commands.
            for (int i = 0; i < C128CpmConsole.Rows; i++)
            {
                C128CpmConsole.Type(c128, "\r");
                C128CpmConsole.Run(c128, 0.3);
            }

            Assert.That(C128CpmConsole.Screen(c128), Does.Not.Contain("sum = 385"), "the old results are gone");
            C128CpmConsole.Type(c128, "test\r");
            C128CpmConsole.WaitFor(c128, "sum = 385", 60);
            C128CpmConsole.WaitForPrompt(c128, 30);
            Picture(c128, picture, "TEST.COM from CP/M's prompt");
            AssertResults(c128);
        }

        // ── Checks ──

        private static void AssertResults(C128Machine c128)
        {
            string screen = C128CpmConsole.Screen(c128);
            for (int i = 0; i < Results.Length; i++)
            {
                Assert.That(screen, Does.Contain(Results[i]));
            }
        }

        // The menu's first letters have another brightness than the rest of the word.
        private static void AssertHighlighted(C128Machine c128, string word)
        {
            string[] rows = C128CpmConsole.ScreenRows(c128);
            for (int row = 0; row < C128CpmConsole.Rows; row++)
            {
                int column = rows[row].IndexOf(word, StringComparison.Ordinal);
                if (column >= 0)
                {
                    int attributes = C128CpmConsole.VdcAddress(c128, AttributeStartHigh, AttributeStartLow) + (row * C128CpmConsole.Columns) + column;
                    ReadOnlySpan<byte> memory = c128.Vdc.VideoRam;
                    Assert.That(memory[attributes % memory.Length], Is.Not.EqualTo(memory[(attributes + 1) % memory.Length]),
                        $"the first letter of {word} stands out");
                    return;
                }
            }

            Assert.Fail(word + " is not on the screen");
        }

        private static void Picture(C128Machine c128, string name, string seen)
        {
            c128.Vdc.RenderFrame();
            string? path = OsTestReport.Current?.SaveScreen(c128.Vdc, name);
            OsTestReport.Current?.Step(string.Empty, seen, path);
        }
    }
}
