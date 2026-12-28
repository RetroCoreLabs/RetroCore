//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100TpeValidationTests.cs
// PURPOSE: Proves the ND-100 machine with Norsk Data's own test programs. Boots the TPE
//          test floppy (ND-210523 I01) on the machine as it is made (ND-100/CX) and runs
//          the four programs CONFIG, INSTRUCTION, MEM and PAGING to their end, and the
//          Ethernet II card's program PIOC-ETHER-B01. An HDLC card is in the machine too;
//          its own program is run by HdlcTpeBootHarnessTests. A program
//          must print its own "end of test" text for every part; a part that is silent,
//          or that prints an error, fails the test.
//
// LONG-RUNNING, so [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~ND100TpeValidationTests"
//
// The floppy image is test data outside this repository (folder NdFloppies of the test
// data folder). Without it the tests are Ignored.
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    [TestFixture]
    [NonParallelizable] // boots a whole machine
    [Explicit("Long-running: boots the TPE test floppy and runs CONFIG, INSTRUCTION, MEM, PAGING and PIOC-ETHER to their end")]
    public sealed class ND100TpeValidationTests
    {
        private const string FloppyImageName = "Nd-210523I01-XX-01D.img";
        private const int BatchCycles = 200_000;

        // The fifteen groups the INSTRUCTION program prints on an ND-100/CX, in its order.
        private static readonly string[] InstructionGroups =
        {
            "Argument instructions", "Memory reference instructions", "Sequencing instructions",
            "Register instructions", "Bit instructions", "Shift instructions",
            "48 bits floating instructions", "Privileged instructions", "Byte instructions",
            "Physical memory instructions", "Binary coded decimal instructions", "Cx instructions",
            "Stack instructions", "Segment instructions", "Internal interrupts",
        };

        // The six parts the MEM program prints, in its order.
        private static readonly string[] MemoryParts =
        {
            "READ TEST ON  PROGRAM  PART", "ADDRESSES  IN  ADDRESSES", "WRITE/READ TEST (7 PATTERNS)",
            "RAPIDLY CHANGING ADDRESS BITS", "PARITY  ERROR  DETECTION", "WALK TEST (34 PATTERNS)",
        };

        private const string MemoryLooping = "THE TESTS ARE NOW LOOPING";

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private ND100Machine _machine = null!;
        private int _bootAddress;

        [SetUp]
        public void SetUp()
        {
            string image = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), FloppyImageName);
            if (!File.Exists(image))
                Assert.Ignore("TPE floppy image '" + FloppyImageName + "' not found in the test data folder.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            lock (_consoleLock) _console.Clear();

            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            _machine.CreateAndRegisterDevice("HDLC", 1); // no line; the test program uses the card's own loop
            _machine.CreateAndRegisterDevice("ETH", 0);  // no network; the test program loads its own 68000 code
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // Mounted from a byte copy, so the file in the test data folder stays as it is.
            byte[] data = File.ReadAllBytes(image);
            Assert.That(_machine.AttachDeviceFile("FD", image, data, loadBootStrap: false), Is.True, _machine.LastAttachError);
            _bootAddress = _machine.LoadBootStrapperFromDevice("FD");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "the floppy's boot program did not load");

            Assert.That(RunUntil(0, 60_000, true, "TPE>"), Is.EqualTo(0), "the TPE monitor's prompt");
        }

        [TearDown]
        public void TearDown()
        {
            TestContext.Out.WriteLine("----- console -----");
            TestContext.Out.WriteLine(ConsoleText());
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
        }

        [Test]
        public void Config_FindsNoErrors()
        {
            LoadProgram("config", "CONFIGURATION");
            int at = Type("run");

            Assert.That(RunUntil(at, 120_000, false, "TPE>"), Is.EqualTo(0), "CONFIG came back to the prompt");
            string text = ConsoleText().Substring(at);
            Assert.That(text, Does.Contain("===  NO ERRORS DETECTED  ==="));
            Assert.That(text, Does.Contain("CPU type.............: ND-100/CX"));
            Assert.That(text, Does.Contain("M E M O R Y   M A P"));
        }

        [Test]
        public void Instruction_EveryGroupEnds_OnAllNineLevels()
        {
            LoadProgram("INSTRUCTION", "INSTRUCTION - Version");
            int at = Type("run");

            Assert.That(RunUntil(at, 300_000, false, "The tests are now looping"), Is.EqualTo(0),
                "INSTRUCTION went through all its levels");
            string text = ConsoleText().Substring(at);
            for (int i = 0; i < InstructionGroups.Length; i++)
            {
                Assert.That(text, Does.Match("=== " + System.Text.RegularExpressions.Regex.Escape(InstructionGroups[i]) + " +=== End of test ==="),
                    InstructionGroups[i]);
            }

            for (int level = 1; level <= 9; level++)
            {
                Assert.That(text, Does.Contain("=== Running Tests on Level " + level + "  ==="));
            }

            Assert.That(text, Does.Not.Contain("ERROR"));
            Assert.That(text, Does.Not.Contain("ABORTED"));
        }

        [Test]
        public void Memory_EveryPartEnds()
        {
            LoadProgram("MEM", "MEMORY - Version");
            int at = Type("run");

            // After its last part the program says that it starts over; it does not go back to the
            // prompt. Its slow parts walk all of memory, so it is given a long time.
            int done = RunUntil(at, 1_800_000, false, MemoryLooping, "ROUTINE ABORTED", "*** ERROR ***", "Did not get parity error interrupt");

            string text = ConsoleText().Substring(at);
            Assert.That(done, Is.EqualTo(0), "MEM went through all its parts");
            for (int i = 0; i < MemoryParts.Length; i++)
            {
                Assert.That(text, Does.Match(System.Text.RegularExpressions.Regex.Escape(MemoryParts[i]) + " +=== END OF TEST ==="), MemoryParts[i]);
            }

            // Between the tested area and the looping line the program prints one line per part and,
            // when something is wrong, its error lines. So every line must end with the end text.
            string[] lines = text.Split('\n');
            int parts = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("AREA TESTED", StringComparison.Ordinal) || line.Contains(MemoryLooping) || line == "run") continue;
                parts++;
                Assert.That(line, Does.EndWith("=== END OF TEST ==="), "a part of MEM");
            }

            Assert.That(parts, Is.GreaterThanOrEqualTo(MemoryParts.Length));
            Assert.That(text, Does.Not.Contain("ERROR ***"));
            Assert.That(text, Does.Not.Contain("ABORTED"));
            Assert.That(text, Does.Not.Contain("Did not get parity error interrupt"));
        }

        [Test]
        public void Paging_EachOfTheElevenTestsEnds([Range(1, 11)] int number)
        {
            LoadProgram("PAGING-C02", "PAGING - Version");
            int at = Type("run");
            Assert.That(RunUntil(at, 30_000, false, "Test number(s)"), Is.EqualTo(0), "RUN asked for the test number");

            int atTest = Type(number.ToString(System.Globalization.CultureInfo.InvariantCulture));
            int done = RunUntil(atTest, 300_000, false, "Test finished.", "ABORTED", "Maximum errors");

            string text = ConsoleText().Substring(atTest);
            Assert.That(done, Is.EqualTo(0), "PAGING test " + number + " finished");
            Assert.That(text, Does.Not.Contain("ABORTED"));
            Assert.That(text, Does.Not.Contain("Maximum errors"));

            // Between "Test started" and "Test finished" the program prints one line per test
            // and, when something is wrong, its error lines. So exactly one line may be there:
            // this test's own, with "End of test".
            int started = text.IndexOf("Test started.", StringComparison.Ordinal);
            int finished = text.IndexOf("Test finished.", StringComparison.Ordinal);
            Assert.That(started, Is.GreaterThanOrEqualTo(0));
            Assert.That(finished, Is.GreaterThan(started));
            string[] lines = text.Substring(started, finished - started).Split('\n');
            int said = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                said++;
                Assert.That(line, Does.Match("^" + number + @"\. .+ - End of test -$"), "the only line of PAGING test " + number);
            }

            Assert.That(said, Is.EqualTo(1), "PAGING test " + number + " printed one line");
        }

        [Test]
        public void Ethernet_TheProgramFindsTheCard()
        {
            LoadProgram("PIOC-ETHER-B01", "PIOC-ETHERNET - Version");
            int at = Type("LIST-DEVICES-PRESENT");
            Assert.That(RunUntil(at, 120_000, false, "TPE>"), Is.EqualTo(0), "the list came back to the prompt");
            string text = ConsoleText().Substring(at);
            Assert.That(text, Does.Not.Contain("No PIOC or ETHERNET devices present"));
            Assert.That(text, Does.Contain("ETHERNET"));
        }

        [Test]
        public void Ethernet_AllTestsInOrder_EndWithoutError()
        {
            // The order of the run on a real ND-110 (its output is at the end of NDBusEthernetII.cs):
            // one run, from test 1 up. Test 33 takes 5 to 15 minutes and has its own test below.
            LoadProgram("PIOC-ETHER-B01", "PIOC-ETHERNET - Version");
            int at = Type("RUN 1:28");
            Assert.That(RunUntil(at, 900_000, false, "TPE>"), Is.EqualTo(0), "the program came back to the prompt");
            string text = ConsoleText().Substring(at);
            Assert.That(text, Does.Not.Contain("ABORTED"));

            // Test 12 is not in the list: on the real ND-110 it ends with "Timer exceed seriously the
            // expected count limits" and the rate 12562359 Hz. The card's clock is 12.5 MHz (12CLK,
            // drawing ND-324534 print G, sheet 1); 1 percent either way is allowed here.
            System.Text.RegularExpressions.Match rate = System.Text.RegularExpressions.Regex.Match(text, @"Calculated freq: (\d+) Hz");
            int[] numbers = { 1, 2, 3, 4, 5, 6, 7, 8, 11, 20, 21, 22, 23, 24, 25, 26, 27, 28 };
            Assert.Multiple(() =>
            {
                Assert.That(rate.Success, Is.True, "Ethernet test 12 prints the measured rate");
                Assert.That(rate.Success ? int.Parse(rate.Groups[1].Value) : 0, Is.InRange(12_375_000, 12_625_000), "Ethernet test 12, the rate in Hz");
                for (int i = 0; i < numbers.Length; i++)
                {
                    Assert.That(text, Does.Match(@"\n\s+" + numbers[i] + @"\. .+ - End of test -"),
                        "Ethernet test " + numbers[i] + " ends without an error");
                }
            });
        }

        [Test]
        public void Ethernet_MemoryAndDmaTest_EndsWithoutError()
        {
            // The manual (ND-830005.3, chapter 14) says to run the basic tests first, so that the
            // card is set up. Tests 1 to 8 are the basic tests that need nothing else.
            LoadProgram("PIOC-ETHER-B01", "PIOC-ETHERNET - Version");
            int before = Type("RUN 1:8");
            Assert.That(RunUntil(before, 120_000, false, "TPE>"), Is.EqualTo(0), "the basic tests came back to the prompt");
            Assert.That(ConsoleText().Substring(before), Does.Not.Contain("ERROR"), "the basic tests");

            int at = Type("RUN 33");
            Assert.That(RunUntil(at, 900_000, false, "TPE>"), Is.EqualTo(0), "Ethernet test 33 came back to the prompt");
            string text = ConsoleText().Substring(at);
            Assert.That(text, Does.Not.Contain("ERROR"));
            Assert.That(text, Does.Not.Contain("ABORTED"));
            Assert.That(text, Does.Match(@"\n\s+33\. .+ - End of test -"), "the line of Ethernet test 33");
        }

        private void LoadProgram(string name, string banner)
        {
            int at = Type(name);
            Assert.That(RunUntil(at, 60_000, false, banner, "No such", "NO SUCH"), Is.EqualTo(0), "the program " + name + " loaded");
            Assert.That(RunUntil(at, 60_000, false, "TPE>"), Is.EqualTo(0), "back at the prompt after loading " + name);
        }

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        private string ConsoleText()
        {
            lock (_consoleLock) return _console.ToString();
        }

        // Types a line and returns where in the console text the answer to it starts.
        private int Type(string text)
        {
            int at;
            lock (_consoleLock) at = _console.Length;
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            _machine.SerialDataOutput('\r');
            return at;
        }

        // Runs the machine until one of the texts is on the console after the given place.
        // Returns the index of the text that came, or -1 when the time is up.
        private int RunUntil(int from, int timeoutMs, bool first, params string[] markers)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                _machine.Run(first ? (uint)_bootAddress : 0u, BatchCycles);
                first = false;
                string text = ConsoleText();
                if (text.Length > from)
                {
                    for (int i = 0; i < markers.Length; i++)
                        if (text.IndexOf(markers[i], from, StringComparison.Ordinal) >= 0) return i;
                }

                Thread.Sleep(1);
            }

            return -1;
        }
    }
}
