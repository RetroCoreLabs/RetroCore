//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Checks the operating-system pages in the package's <c>docs</c> folder against the files and
    /// the tests they name: every picture a page shows exists, every test a page names exists in
    /// this test project, and every row of the index names at least one test and links a page
    /// that exists.
    /// </summary>
    /// <remarks>
    /// <para>The pages are read from the source tree (found with
    /// <see cref="GuestDesktopDriver.DocsFolder"/>), so a page edited without building is checked
    /// as it is. Fast: no machine runs an instruction (the BIOS settings check only builds each board and mounts an empty disk), so the test is in the normal suite.</para>
    /// <para>A test is written in the pages as <c>Class.Method</c> in backticks, where the class
    /// name starts with <c>PcAt</c> and ends with <c>Tests</c>; that is the form this test
    /// looks for.</para>
    /// </remarks>
    [TestFixture]
    public class PcAtOsDocsTests
    {
        // ── Constants ──

        // A picture: ![text](path), the path relative to the page.
        private const string PicturePattern = @"!\[[^\]]*\]\(([^)\s]+)\)";

        // A test name in backticks: `PcAtSomethingTests.Method`.
        private const string TestNamePattern = @"`(PcAt[A-Za-z0-9]*Tests)\.([A-Za-z_][A-Za-z0-9_]*)`";

        // A link to a page of the docs folder: ](name.md), no folder.
        private const string PageLinkPattern = @"\]\(([a-z0-9][a-z0-9.\-]*\.md)\)";

        // The heading of the section on every OS page that says what to set in the BIOS setup.
        private const string BiosSettingsHeading = "## BIOS settings";

        // A row of that table: its first cell names the board's machine id in backticks.
        private const string BiosSettingsRowPattern = @"^\|\s*`(pcat[a-z0-9\-]*)`";

        // A hard disk cell: "type 1: 306 cylinders, 4 heads, 17 sectors".
        private const string HardDiskTypePattern = @"type (\d+): (\d+) cylinders, (\d+) heads, (\d+) sectors";

        // ── Public methods ──

        /// <summary>
        /// Every picture shown on a page of the docs folder is a file that exists.
        /// </summary>
        [Test]
        public void EveryPictureAPageShows_Exists()
        {
            string docs = GuestDesktopDriver.DocsFolder();
            string[] pages = Directory.GetFiles(docs, "*.md");
            Assert.That(pages.Length, Is.GreaterThan(1), "the docs folder must hold the index and the OS pages: " + docs);
            List<string> missing = new List<string>();
            int seen = 0;
            for (int p = 0; p < pages.Length; p++)
            {
                string text = File.ReadAllText(pages[p]);
                MatchCollection pictures = Regex.Matches(text, PicturePattern);
                for (int i = 0; i < pictures.Count; i++)
                {
                    seen++;
                    string relative = pictures[i].Groups[1].Value.Replace('/', Path.DirectorySeparatorChar);
                    string file = Path.GetFullPath(Path.Combine(docs, relative));
                    if (!File.Exists(file))
                    {
                        missing.Add(Path.GetFileName(pages[p]) + ": " + pictures[i].Groups[1].Value);
                    }
                }
            }
            Assert.That(seen, Is.GreaterThan(0), "the pages show no picture at all, so the pattern no longer matches them");
            Assert.That(missing, Is.Empty, "pictures shown on a page but not in the docs folder");
        }

        /// <summary>
        /// Every test named on a page of the docs folder is a test method of this project, or of the
        /// desktop-app test project (the serial-login tests run through the app's terminal tabs).
        /// </summary>
        /// <remarks>
        /// This project does not reference the desktop-app test project, so a test of that project
        /// is found in its source: a file named after the class, holding the method as a
        /// <c>public void</c> marked <c>[AvaloniaTest]</c> or <c>[Test]</c>.
        /// </remarks>
        [Test]
        public void EveryTestAPageNames_Exists()
        {
            string docs = GuestDesktopDriver.DocsFolder();
            string[] pages = Directory.GetFiles(docs, "*.md");
            List<string> missing = new List<string>();
            int seen = 0;
            for (int p = 0; p < pages.Length; p++)
            {
                MatchCollection names = Regex.Matches(File.ReadAllText(pages[p]), TestNamePattern);
                for (int i = 0; i < names.Count; i++)
                {
                    seen++;
                    string type = names[i].Groups[1].Value;
                    string method = names[i].Groups[2].Value;
                    if (!IsTest(type, method) && !IsDesktopAppTest(docs, type, method))
                    {
                        missing.Add(Path.GetFileName(pages[p]) + ": " + type + "." + method);
                    }
                }
            }
            Assert.That(seen, Is.GreaterThan(0), "the pages name no test at all, so the pattern no longer matches them");
            Assert.That(missing, Is.Empty, "tests named on a page that are not test methods of this project or of the desktop-app test project");
        }

        /// <summary>
        /// Every OS row of the index names at least one test and links a page that exists, and
        /// every page in the docs folder is linked from the index.
        /// </summary>
        [Test]
        public void EveryOsInTheIndex_NamesATest_AndHasItsPage()
        {
            string docs = GuestDesktopDriver.DocsFolder();
            string[] lines = File.ReadAllLines(Path.Combine(docs, "README.md"));
            List<string> problems = new List<string>();
            HashSet<string> linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int rows = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                // An index row: a table row whose last cell links an OS page.
                if (!line.StartsWith("| ", StringComparison.Ordinal))
                {
                    continue;
                }
                Match page = Regex.Match(line, PageLinkPattern + @"\s*\|\s*$");
                if (!page.Success)
                {
                    continue;
                }
                rows++;
                string os = line.Substring(2, line.IndexOf('|', 2) - 2).Trim();
                string name = page.Groups[1].Value;
                linked.Add(name);
                if (!File.Exists(Path.Combine(docs, name)))
                {
                    problems.Add(os + ": its page " + name + " does not exist");
                }
                if (!Regex.IsMatch(line, TestNamePattern))
                {
                    problems.Add(os + ": the row names no test");
                }
            }
            Assert.That(rows, Is.GreaterThan(0), "the index has no OS row, so the pattern no longer matches it");
            string[] pages = Directory.GetFiles(docs, "*.md");
            for (int p = 0; p < pages.Length; p++)
            {
                string file = Path.GetFileName(pages[p]);
                if (!string.Equals(file, "README.md", StringComparison.OrdinalIgnoreCase) && !linked.Contains(file))
                {
                    problems.Add(file + ": a page the index does not link");
                }
            }
            Assert.That(problems, Is.Empty, "the index of docs/README.md");
        }

        /// <summary>
        /// Every OS page has a "BIOS settings" table, and every hard disk type it names is the type
        /// that board gives a disk of that many cylinders, heads and sectors, with that geometry
        /// in the board's own BIOS.
        /// </summary>
        /// <remarks>
        /// Added 2026-11-18 with the tables (Ronny asked for one per board on every page): a saved
        /// CMOS keeps the drive types set in the BIOS setup, so the user needs the number to set,
        /// and a wrong number in a page makes the disk unreadable. Each row is checked by building
        /// the board with its BIOS (no instruction runs), mounting an empty disk of the size the
        /// row names, and reading the type the machine chose and that type's geometry. A test run
        /// has no saved CMOS, so the mount writes the type (see the README).
        /// </remarks>
        [Test]
        public void EveryBiosSettingsTable_NamesTheTypeTheBoardGivesThatDisk()
        {
            string docs = GuestDesktopDriver.DocsFolder();
            string[] pages = Directory.GetFiles(docs, "*.md");
            List<string> problems = new List<string>();
            int checkedRows = 0;
            for (int p = 0; p < pages.Length; p++)
            {
                string file = Path.GetFileName(pages[p]);
                if (string.Equals(file, "README.md", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string[] lines = File.ReadAllLines(pages[p]);
                int start = Array.IndexOf(lines, BiosSettingsHeading);
                if (start < 0)
                {
                    problems.Add(file + ": no \"" + BiosSettingsHeading + "\" section");
                    continue;
                }
                int rows = 0;
                for (int i = start + 1; i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal); i++)
                {
                    Match board = Regex.Match(lines[i], BiosSettingsRowPattern);
                    if (!board.Success)
                    {
                        continue;
                    }
                    rows++;
                    Match disk = Regex.Match(lines[i], HardDiskTypePattern);
                    if (!disk.Success)
                    {
                        continue;
                    }
                    checkedRows++;
                    string problem = CheckDriveType(board.Groups[1].Value,
                        int.Parse(disk.Groups[1].Value, CultureInfo.InvariantCulture),
                        int.Parse(disk.Groups[2].Value, CultureInfo.InvariantCulture),
                        int.Parse(disk.Groups[3].Value, CultureInfo.InvariantCulture),
                        int.Parse(disk.Groups[4].Value, CultureInfo.InvariantCulture));
                    if (problem.Length > 0)
                    {
                        problems.Add(file + ", " + board.Groups[1].Value + ": " + problem);
                    }
                }
                if (rows == 0)
                {
                    problems.Add(file + ": the BIOS settings section has no row for a board");
                }
            }
            Assert.That(checkedRows, Is.GreaterThan(0), "no hard disk type was found in any table, so the pattern no longer matches them");
            Assert.That(problems, Is.Empty, "the BIOS settings tables of docs/*.md");
        }

        // ── Private methods ──

        // The type the board gives an empty disk of cylinders x heads x sectors, checked against
        // the type the page names and that type's geometry in the board's BIOS; empty when they
        // agree, else what is wrong.
        private static string CheckDriveType(string board, int type, int cylinders, int heads, int sectors)
        {
            PcAtMachineBase machine;
            switch (board)
            {
                case "pcat286": machine = PcAtTestBios.New286(PcAtTestBios.Award286); break;
                case "pcat386": machine = PcAtTestBios.New386(PcAtTestBios.Dtk386); break;
                case "pcat486": machine = PcAtTestBios.New486(PcAtTestBios.Bochs); break;
                case "pcat486-cs4031": machine = AmiCs4031Setup.NewBoard(); break;
                default: return "not a PC/AT board this test knows";
            }
            try
            {
                if (!machine.MountHardDisk(0, new byte[cylinders * heads * sectors * 512], "page.img"))
                {
                    return "the board refuses a disk of " + cylinders + " x " + heads + " x " + sectors;
                }
                int nibble = machine.Rtc.ReadRegisterDirect(0x12) >> 4;
                int chosen = nibble == 15 ? machine.Rtc.ReadRegisterDirect(0x19) : nibble;
                IReadOnlyList<RetroCore.Abstractions.Storage.StorageImageSize> sizes = machine.GetImageSizes("hdd", 0);
                string geometry = "not in the BIOS's list";
                for (int i = 0; i < sizes.Count; i++)
                {
                    if (sizes[i].Id == chosen.ToString(CultureInfo.InvariantCulture))
                    {
                        if (sizes[i].Cylinders == cylinders && sizes[i].Heads == heads && sizes[i].SectorsPerTrack == sectors)
                        {
                            geometry = string.Empty;
                        }
                        else
                        {
                            geometry = sizes[i].Cylinders + " x " + sizes[i].Heads + " x " + sizes[i].SectorsPerTrack;
                        }
                    }
                }
                if (chosen != type || geometry.Length > 0)
                {
                    return "the page says type " + type + " (" + cylinders + " x " + heads + " x " + sectors
                        + "); the board gives that disk type " + chosen + (geometry.Length > 0 ? ", which is " + geometry : string.Empty);
                }
                return string.Empty;
            }
            finally
            {
                machine.Dispose();
            }
        }

        // Whether the test project has a class of that name with a [Test] or [TestCase] method of
        // that name.
        // A test method of the desktop-app test project, read from its source: the file
        // <typeName>.cs under RetroCore.Desktop.Tests (found by its name; a missing project throws)
        // holds "public void <methodName>(" with [AvaloniaTest] or [Test] on one of the lines
        // just above it.
        private static bool IsDesktopAppTest(string docs, string typeName, string methodName)
        {
            string project = RetroCore.Testing.RepoFolders.Package("RetroCore.Desktop.Tests");
            string[] files = Directory.GetFiles(project, typeName + ".cs", SearchOption.AllDirectories);
            for (int f = 0; f < files.Length; f++)
            {
                string[] lines = File.ReadAllLines(files[f]);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].TrimStart().StartsWith("public void " + methodName + "(", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    for (int j = i - 1; j >= 0 && j >= i - 4; j--)
                    {
                        string above = lines[j].Trim();
                        if (above == "[AvaloniaTest]" || above == "[Test]")
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        private static bool IsTest(string typeName, string methodName)
        {
            Type[] types = typeof(PcAtOsDocsTests).Assembly.GetTypes();
            for (int t = 0; t < types.Length; t++)
            {
                if (!string.Equals(types[t].Name, typeName, StringComparison.Ordinal))
                {
                    continue;
                }
                MethodInfo[] methods = types[t].GetMethods(BindingFlags.Public | BindingFlags.Instance);
                for (int m = 0; m < methods.Length; m++)
                {
                    if (string.Equals(methods[m].Name, methodName, StringComparison.Ordinal)
                        && (methods[m].IsDefined(typeof(TestAttribute), false) || methods[m].IsDefined(typeof(TestCaseAttribute), false)))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
