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
    /// <para>All tests are <c>[Explicit]</c>. Choose some by name, for example
    /// <c>--filter "FullyQualifiedName~C64TestProgramTests&amp;Name~VICII/spritesteal"</c>.</para>
    /// <para>A program that needs hardware the machine lacks (NTSC, a memory expansion, the newer
    /// chips) is not a test here; <see cref="ListProgramsNotRun"/> prints those with the reason.</para>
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
            if (program.Cartridge.Length > 0)
                Assert.That(machine.InsertCartridgeFromFile(Path.Combine(program.FolderPath, program.Cartridge)), Is.True, "the cartridge was refused");
            if (program.Disk.Length > 0)
                Assert.That(machine.MountDrive(Path.Combine(program.FolderPath, program.Disk)), Is.True, "the disk was refused");

            C64TestProgramRunner runner = new C64TestProgramRunner(machine);
            string? maxCycles = Environment.GetEnvironmentVariable(MaxCyclesVariable);
            long limit = program.CycleLimit;
            if (!string.IsNullOrEmpty(maxCycles)) limit = Math.Min(limit, long.Parse(maxCycles, CultureInfo.InvariantCulture));
            string? notStarted = runner.Run(image, limit);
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
            int different = picture.CountDifferences(reference, ShiftX, ShiftY, out string first);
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
                    if (all[i].Missing.Length == 0 && i % shards == own) cases.Add(new TestCaseData(all[i]).SetName(all[i].Name));
                }
            }
            if (cases.Count == 0) cases.Add(new TestCaseData(null).SetName("test-programs-missing"));
            return cases;
        }
    }
}
