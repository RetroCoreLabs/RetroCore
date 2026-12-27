//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests.TestPrograms
{
    /// <summary>
    /// The public C64 test program collection, one test per program: CPU, video chip, CIA, SID,
    /// interrupts, cartridges and disk.
    /// </summary>
    /// <remarks>
    /// <para>The programs are not in the repository. <c>src/eng/scripts/c64/get-test-programs.sh</c>
    /// puts them in <c>Machines/C64/test-programs</c> under the data folder, or in the folder the
    /// <c>C64_TEST_PROGRAMS</c> environment variable names.</para>
    /// <para>All tests are <c>[Explicit]</c>, so an ordinary test run starts none of them. They
    /// are in three sets, see <see cref="C64ProgramLists"/>. Choose a set by its category, for example
    /// <c>--filter "TestCategory=C64ProgramsFailing"</c>, or some programs by name, for example
    /// <c>--filter "FullyQualifiedName~VICII/spritesteal"</c>.</para>
    /// <para>A program that needs hardware the machine lacks (NTSC, a memory expansion, the later CIA
    /// and SID, a G64 or P64 disk) is not a test here; <see cref="ListProgramsNotRun"/> prints those with the reason.</para>
    /// </remarks>
    [TestFixture]
    [Explicit("Long: about 960 programs. Run some by name.")]
    public class C64TestProgramTests
    {
        private const string FolderVariable = "C64_TEST_PROGRAMS";
        // Set by run-test-programs.sh, which spreads the programs over several processes.
        private const string ShardVariable = "C64_TEST_SHARD";           // "2/12": every 12th program, from the third
        private const string ResultsVariable = "C64_TEST_RESULTS";       // folder for one results file per process
        private const string MaxCyclesVariable = "C64_TEST_MAX_CYCLES";  // give up earlier than the list says
        private const string PicturesVariable = "C64_TEST_PICTURES";     // folder for the picture of each picture program
        // The lists that say how each program is treated are copied beside the test program.
        internal static readonly string ListFolder = Path.Combine(TestContext.CurrentContext.TestDirectory, "TestPrograms");
        private static readonly C64ProgramLists Lists = new C64ProgramLists(ListFolder);

        // The copy of the disk of the running program; empty when there is none.
        private string _diskFolder = string.Empty;

        private const string HowToGet = "run src/eng/scripts/c64/get-test-programs.sh";

        // Where the top left text pixel is: (32, 35) in the reference pictures (the collection's
        // testbench/x64sc-hooks.sh), (32, 36) in the 6569 frame buffer (VicTiming.Pal: the buffer
        // starts 8 cells and 24 lines in, and line 51 is the 61st line after the retrace at 303).
        private const int ShiftX = 0;
        private const int ShiftY = 1;

        /// <summary>
        /// Runs one program and compares its exit code, or its picture, with the reference.
        /// </summary>
        /// <param name="program">
        /// The program, or null when the collection is not there.
        /// </param>
        [TestCaseSource(nameof(Programs))]
        public void Program(C64TestProgram? program)
        {
            if (program == null)
            {
                Assert.Fail("no test programs in " + CollectionFolder() + ": " + HowToGet);
                return;
            }

            byte[]? image = program.Program.Length > 0
                ? File.ReadAllBytes(Path.Combine(program.FolderPath, program.Program))
                : null;
            C64Machine machine = new C64Machine(
                TestRoms.Bytes(typeof(C64Machine), "basic"),
                TestRoms.Bytes(typeof(C64Machine), "kernal"),
                TestRoms.Bytes(typeof(C64Machine), "chargen"));
            if (program.NeedsLaterVideoChip)
                machine.ConfigureFromArgs(new[] { "--video-chip=8565" });
            if (program.Cartridge.Length > 0)
                InsertCopyOfCartridge(machine, Path.Combine(program.FolderPath, program.Cartridge));
            string realDrive = Lists.RealDriveOf(program.Name);
            if (realDrive.Length == 0 && program.TestsTheDrive) realDrive = "lle1541";
            if (realDrive.Length > 0)
                Assert.That(((IIecBusMachine)machine).AttachIecDevice(8, realDrive), Is.True, "the drive " + realDrive + " was refused");
            if (program.LoadName.Length > 0 && program.Disk.Length == 0)
                Assert.That(machine.MountDrive(program.FolderPath), Is.True, "the folder was refused as a disk");
            if (program.Disk.Length > 0)
                Assert.That(machine.MountDrive(CopyOfDisk(Path.Combine(program.FolderPath, program.Disk))), Is.True, "the disk was refused");

            C64TestProgramRunner runner = new C64TestProgramRunner(machine);
            string? maxCycles = Environment.GetEnvironmentVariable(MaxCyclesVariable);
            long limit = program.CycleLimit;
            if (!string.IsNullOrEmpty(maxCycles)) limit = Math.Min(limit, long.Parse(maxCycles, CultureInfo.InvariantCulture));
            string? notStarted = program.LoadName.Length > 0
                ? runner.LoadAndRun(program.LoadName, limit)
                : runner.Run(image, limit, Lists.StartDelayOf(program.Name));
            Assert.That(notStarted, Is.Null);

            string cycles = " after " + runner.Cycles + " cycles, PC $" + machine.ProgramCounter.ToString("X4");
            if (program.ExpectsTimeout)
            {
                Assert.That(runner.ExitCode, Is.EqualTo(-1), "real hardware never finishes this program" + cycles);
                return;
            }
            Assert.That(runner.ExitCode, Is.Not.EqualTo(-1), (limit < program.CycleLimit ? "CUT SHORT" : "TIMEOUT") + ": no exit code" + cycles);

            if (!program.IsPicture)
            {
                Assert.That(runner.ExitCode, Is.EqualTo(program.ExpectsError ? 0xFF : 0x00), "WRONG RESULT: exit code" + cycles);
                return;
            }

            string? referencePath = program.ReferencePicture;
            Assert.That(referencePath, Is.Not.Null, "the collection has no reference picture for this program");
            C64ColourPicture reference = C64ColourPicture.FromPng(referencePath!);
            C64ColourPicture picture = C64ColourPicture.FromFrameBuffer(machine.Framebuffer!, VicTiming.Pal().VisibleW, VicPalette.Colors);
            // Asked for with C64_TEST_PICTURES: our picture as colour numbers, one byte a dot.
            string? pictureFolder = Environment.GetEnvironmentVariable(PicturesVariable);
            if (!string.IsNullOrEmpty(pictureFolder))
                File.WriteAllBytes(Path.Combine(pictureFolder, program.Program + "." + picture.Width + "x" + picture.Height + ".raw"), picture.Colours.ToArray());
            int different = picture.CountDifferences(reference, ShiftX, ShiftY, Lists.WrongDotsOf(program.Name), out string first);
            if (program.ExpectsError)
                Assert.That(different, Is.GreaterThan(0), "the picture should differ from the reference");
            else
                Assert.That(different, Is.Zero, "WRONG PICTURE: pixels differ, first at " + first + cycles + "; reference " + referencePath);
        }

        /// <summary>
        /// Adds the outcome to this process's results file when <c>run-test-programs.sh</c> asked for one.
        /// </summary>
        [TearDown]
        public void WriteResult()
        {
            if (_diskFolder.Length > 0)
            {
                Directory.Delete(_diskFolder, recursive: true);
                _diskFolder = string.Empty;
            }
            string? folder = Environment.GetEnvironmentVariable(ResultsVariable);
            if (string.IsNullOrEmpty(folder) || TestContext.CurrentContext.Test.MethodName != nameof(Program)) return;
            bool passed = TestContext.CurrentContext.Result.Outcome.Status == TestStatus.Passed;
            string message = (TestContext.CurrentContext.Result.Message ?? string.Empty).Trim();
            int end = message.IndexOf('\n');
            if (end >= 0) message = message.Substring(0, end).TrimEnd();
            File.AppendAllText(Path.Combine(folder, "results-" + Environment.ProcessId + ".tsv"),
                TestContext.CurrentContext.Test.Name + "\t" + (passed ? "pass" : "FAIL") + "\t" + message + "\n");
        }

        /// <summary>
        /// Prints the programs that are not run, and the hardware each one needs.
        /// </summary>
        [Test]
        public void ListProgramsNotRun()
        {
            List<C64TestProgram> all = C64TestProgram.ReadList(CollectionFolder());
            int count = 0;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Missing.Length == 0) continue;
                count++;
                TestContext.Out.WriteLine(all[i].Name + " needs " + all[i].Missing);
            }
            TestContext.Out.WriteLine(count + " of " + all.Count + " programs not run");
        }

        /// <summary>
        /// The lists name only programs that are run, so a line for one that is gone is found.
        /// </summary>
        [Test]
        public void Lists_NameOnlyProgramsThatAreRun()
        {
            HashSet<string> known = new HashSet<string>();
            List<C64TestProgram> all = C64TestProgram.ReadList(CollectionFolder());
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Missing.Length == 0) known.Add(all[i].Name);
            }
            List<string> unknown = Lists.Names();
            unknown.RemoveAll(known.Contains);
            Assert.That(unknown, Is.Empty);
        }

        private static string CollectionFolder()
        {
            string? folder = Environment.GetEnvironmentVariable(FolderVariable);
            return string.IsNullOrEmpty(folder)
                ? Path.Combine(RetroCorePaths.GetMachineHome("C64"), "test-programs")
                : folder;
        }

        private static List<TestCaseData> Programs()
        {
            List<TestCaseData> cases = new List<TestCaseData>();
            string folder = CollectionFolder();
            if (File.Exists(Path.Combine(folder, "testbench", "c64-testlist.in")))
            {
                List<C64TestProgram> all = C64TestProgram.ReadList(folder);
                string[] shard = (Environment.GetEnvironmentVariable(ShardVariable) ?? "0/1").Split('/');
                int own = int.Parse(shard[0], CultureInfo.InvariantCulture);
                int shards = int.Parse(shard[1], CultureInfo.InvariantCulture);
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i].Missing.Length == 0 && i % shards == own) cases.Add(new TestCaseData(all[i]).SetName(all[i].Name).SetCategory(Lists.CategoryOf(all[i].Name)));
                }
            }
            // In every set, so a set asked for without the programs fails and says how to get them.
            if (cases.Count == 0)
            {
                cases.Add(new TestCaseData(null).SetName("test-programs-missing").SetCategory(C64ProgramLists.Passing)
                    .SetCategory(C64ProgramLists.Failing).SetCategory(C64ProgramLists.WrongPicture));
            }
            return cases;
        }

        // A program can write to its disk (drive/format formats it). The collection must stay as it is.
        private string CopyOfDisk(string path)
        {
            _diskFolder = Directory.CreateTempSubdirectory("c64_disk_").FullName;
            string copy = Path.Combine(_diskFolder, Path.GetFileName(path));
            File.Copy(path, copy);
            return copy;
        }

        // A program can write into its cartridge, and the machine saves that beside the file. The collection
        // must stay as it is, so the machine gets a copy.
        private static void InsertCopyOfCartridge(C64Machine machine, string path)
        {
            string folder = Directory.CreateTempSubdirectory("c64_cartridge_").FullName;
            try
            {
                string copy = Path.Combine(folder, Path.GetFileName(path));
                File.Copy(path, copy);
                Assert.That(machine.InsertCartridgeFromFile(copy), Is.True, "the cartridge was refused");
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
