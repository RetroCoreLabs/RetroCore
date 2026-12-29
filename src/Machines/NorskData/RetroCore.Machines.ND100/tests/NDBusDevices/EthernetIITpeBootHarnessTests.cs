//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: EthernetIITpeBootHarnessTests.cs
// PURPOSE: Full-system boot harness for the REAL TPE PIOC-ETHER diagnostic.
//          Boots the ND-100 from the TPE test floppy (Nd-210523I01-XX-01D.img),
//          captures the console output, drives the interactive TPE menu, and
//          runs test 6 (software-interrupt controller test) - the exact path a
//          real ND-100 driver takes. This is ground truth for
//          Test6_SoftwareInterruptController in TestNDBusEthernetII.cs, which
//          uses a synthetic single-shot command write that never reproduces
//          the real ND-100-side command sequence (see memory
//          project_nd_ethernetii_rxpool_starvation.md, "GROUND TRUTH FOUND").
//
// This is a LONG-RUNNING integration test (boots an OS from floppy and drives an
// interactive diagnostic), so it is [Explicit] - it does not run in the normal
// fast suite; run it deliberately with:
//   dotnet test --filter "FullyQualifiedName~EthernetIITpeBootHarnessTests"
//
// The floppy image is a committed test asset under ND100\TestData\. If it is not
// present the test is Ignored (never a red failure on a machine without it).
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    [TestFixture]
    [Explicit("Long-running full-system boot: boots SINTRAN/TPE from floppy and drives the Ethernet II diagnostic")]
    // One object per test. Otherwise NUnit runs every test of the class on one object, and the
    // console text of the test before is still in _console: this test then finds that machine's
    // prompt at once and types before its own machine has started, so every test after the
    // first one of a class run is red, while each passes alone (measured 2026-12-29).
    [FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
    public class EthernetIITpeBootHarnessTests
    {
        private const string FloppyImageName = "Nd-210523I01-XX-01D.img";

        // How many CPU clock cycles per Run() batch between output/input servicing.
        private const int BatchCycles = 200_000;

        private ND100Machine _machine = null!;
        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;

        /// <summary>Locate the committed TPE floppy image, or null if it cannot be found.</summary>
        private static string? FindFloppyImage()
        {
            string baseDir = TestContext.CurrentContext.TestDirectory;
            string[] candidates =
            {
                Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), FloppyImageName),
                Path.Combine(baseDir, "TestData", FloppyImageName),
                @"E:\Dev\Repos\Ronny\RetroCore\Emulated.Tests\ND100\TestData\" + FloppyImageName,
                @"D:\ND\S\" + FloppyImageName,
                @"E:\Dev\Emulators\ND\nd100x\images\" + FloppyImageName,
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                    return candidates[i];
            }
            return null;
        }

        [SetUp]
        public void Setup()
        {
            string? img = FindFloppyImage();
            if (img == null)
                Assert.Ignore($"TPE floppy image '{FloppyImageName}' not found - skipping the full-boot harness.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the boot quiet

            _machine = new ND100Machine(MachineEnvironment.Test);

            // Same peripheral set as the Octobus harness (FX boot device, two terminals,
            // SMD/HD present because TPE-MON probes them at boot), plus ETH 0 - the
            // Ethernet II controller under test, in place of the Octobus harness's ND5000.
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            _machine.CreateAndRegisterDevice("ETH", 0);

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = File.ReadAllBytes(img!);
            bool mounted = _machine.AttachDeviceFile("FD", img!, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount TPE floppy: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("FD");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "floppy BPUN bootstrap did not load");
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
        }

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock)
                _console.Append(c);
        }

        private string ConsoleText()
        {
            lock (_consoleLock)
                return _console.ToString();
        }

        private bool RunUntil(string untilOutputContains, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool firstBatch = true;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                uint pc = firstBatch ? (uint)_bootAddress : 0u;
                firstBatch = false;

                _machine.Run(pc, BatchCycles);

                if (ConsoleText().Contains(untilOutputContains))
                    return true;

                // ND-100 RTC is wall-clock paced (20 ms); yield real time so it can advance.
                Thread.Sleep(1);
            }
            return false;
        }

        private int RunUntilAny(int fromOffset, int timeoutMs, params string[] markers)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                _machine.Run(0u, BatchCycles);
                string tail = ConsoleText();
                if (tail.Length > fromOffset)
                {
                    string window = tail.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i]))
                            return i;
                }
                Thread.Sleep(1);
            }
            return -1;
        }

        private int ConsoleLength()
        {
            lock (_consoleLock)
                return _console.Length;
        }

        private void Type(string text, bool enter = true)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter)
                _machine.SerialDataOutput('\r');
        }

        private int TypeThenExpect(string text, int timeoutMs, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, timeoutMs, markers);
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 1: the machine boots the TPE floppy headless and prints its
        // banner. If this fails, nothing below can work.
        // ─────────────────────────────────────────────────────────────────────
        // Runs the whole PIOC-ETHER (ETHERNET-TWO) program with the differential trace
        // attached (bus bytes off) and saves the console and trace for the nd100x port:
        // ethii-tpe-console.txt and ethii-tpe-trace.txt in the test directory.
        [Test]
        [Explicit("Runs all PIOC-ETHER tests (minutes) and writes console + trace for the nd100x port")]
        public void RunAllTests_WithTrace()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");
            var card = _machine.mem.GetEthernetCard(0xC01C);
            Assert.That(card, Is.Not.Null, "Ethernet II card with ident 140034B");
            string dir = TestContext.CurrentContext.TestDirectory;
            using var trace = new RetroCore.Buses.NDBus.EthernetII.EthIITrace(Path.Combine(dir, "ethii-tpe-trace.txt"));
            trace.BusBytes = false;
            card!.Trace = trace;

            Assert.That(TypeThenExpect(PROGRAM_NAME, 30_000, "PIOC-ETHERNET"), Is.EqualTo(0), "program loaded");
            int at = ConsoleLength();
            Assert.That(RunUntilAny(at, 10_000, "TPE>"), Is.EqualTo(0), "prompt after load");
            Assert.That(TypeThenExpect("run", 30_000, "dec):"), Is.EqualTo(0), "test number prompt");
            Assert.That(TypeThenExpect("", 30_000, "All-tests"), Is.EqualTo(0), "default shown");
            int done = TypeThenExpect("", 3_600_000, "Test finished");
            card.Trace = null;
            File.WriteAllText(Path.Combine(dir, "ethii-tpe-console.txt"), ConsoleText());
            TestContext.Out.WriteLine(ConsoleText());
            Assert.That(done, Is.EqualTo(0), "ETHERNET-TWO ran to 'Test finished'");
        }

        [Test]
        public void Boot_TpeFloppy_ReachesMonitorBanner()
        {
            bool banner = RunUntil("TPE", timeoutMs: 60_000);
            TestContext.Out.WriteLine("----- captured console -----");
            TestContext.Out.WriteLine(ConsoleText());
            Assert.That(banner, Is.True,
                "expected the TPE monitor banner within 60s of booting the floppy");
        }

        // ─────────────────────────────────────────────────────────────────────
        // DISCOVERY: we don't yet know the exact catalog abbreviation TPE-MON
        // uses for the PIOC-ETHER program (file is "pioc-ether-b01.test" on
        // disk, but the TPE-MON catalog name typed at the prompt may differ -
        // the Octobus harness types "oct" for a file that isn't literally
        // named "oct"). List whatever TPE-MON shows for "?" so the real test
        // below can use the right string instead of guessing.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Discover_ListPrograms()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

            // HELP,,,, (comma-syntax, Ronny's tip) already showed the top-level TPE-MON
            // commands: LOAD-PROGRAM <file name> is how a test program gets loaded, and
            // LIST-FILES <file name> enumerates the catalog. Use LIST-FILES with a blank
            // pattern to find the real PIOC-ETHER catalog name.
            int at = ConsoleLength();
            Type("LIST-FILES,,");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 15_000)
            {
                _machine.Run(0u, BatchCycles);
                Thread.Sleep(1);
            }

            string output = ConsoleText();
            TestContext.Out.WriteLine("----- captured console (after 'LIST-FILES,,') -----");
            TestContext.Out.WriteLine(output);
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 2 / GROUND TRUTH CAPTURE: load the PIOC-ETHER test program,
        // run test 6, and capture a Device-level Logger trace of every write
        // the ND-100 driver makes into the 68K DRAM / SCIP mailbox window, so
        // we can see the REAL command sequence instead of guessing from static
        // PLANC tracing. See NDBusDevices/TestNDBusEthernetII.cs Test6 for the
        // synthetic version this is meant to validate/replace.
        //
        // PROGRAM_NAME confirmed via Discover_ListPrograms (LIST-FILES,,): catalog
        // entry is "PIOC-ETHER-B01:TEST"; TPE-MON accepts the abbreviated stem at
        // the top-level prompt (same pattern the Octobus harness uses with "oct").
        // ─────────────────────────────────────────────────────────────────────
        private const string PROGRAM_NAME = "PIOC-ETHER";

        [Test]
        public void Diagnose_Test6_CaptureRealCommandSequence()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

            int loaded = TypeThenExpect(PROGRAM_NAME, 30_000, "PIOC", "ETHER", "*** No such", "?");
            TestContext.Out.WriteLine("----- console after program load attempt -----");
            TestContext.Out.WriteLine(ConsoleText());
            Assert.That(loaded, Is.GreaterThanOrEqualTo(0).And.LessThan(2),
                $"the '{PROGRAM_NAME}' test program must load (got marker index {loaded}; " +
                "if this is -1 or matches '*** No such'/'?', re-run Discover_ListPrograms to find the real name)");

            int atRun = ConsoleLength();
            Type("run");
            int prompt = RunUntilAny(atRun, 30_000, "Test number", "number(s)");
            Assert.That(prompt, Is.GreaterThanOrEqualTo(0), "RUN asked for the test number(s)");

            // Start capturing every write the ND-100 driver makes into the card's
            // shared DRAM / SCIP mailbox window (the OnRegisterWrite / DRAM-write
            // trace already exists in NDBusEthernetII for this purpose).
            var trace = new List<string>();
            void Handler(Logger.CoreLogMessage m)
            {
                string s = m.LogMessage;
                if (s == null) return;
                if (s.Contains("Ethernet") || s.Contains("SCIP") || s.Contains("MBOX")
                    || s.Contains("DRAM") || s.Contains("CMD_") || s.Contains("PIOC")
                    || s.Contains("Write [") || s.Contains("Read [") || s.Contains("IOX"))
                {
                    if (trace.Count < 8000) trace.Add(s);
                }
            }

            Logger.OnLogDebugMessage += Handler;
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            string output;
            int done;
            try
            {
                int atTest = ConsoleLength();
                Type("6");
                done = RunUntilAny(atTest, 60_000, "End of test", "ABORTED", "No answer", "TPE>");
            }
            finally
            {
                Logger.OnLogDebugMessage -= Handler;
                Logger.SetDestination(Logger.LogDestination.Disabled);
                Logger.SetLogLevel(Logger.LogLevel.Error);
            }

            output = ConsoleText();
            TestContext.Out.WriteLine("----- captured console -----");
            TestContext.Out.WriteLine(output);

            string outPath = Environment.GetEnvironmentVariable("ETH_TEST6_TRACE_OUT")
                             ?? Path.Combine(Path.GetTempPath(), "eth_test6_trace.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"----- ethernet-ii test6 device trace ({trace.Count} lines) -----");
            for (int i = 0; i < trace.Count; i++)
                sb.AppendLine(trace[i]);
            sb.AppendLine("----- console -----");
            sb.AppendLine(output);
            File.WriteAllText(outPath, sb.ToString());
            TestContext.Out.WriteLine($"test6 trace written to {outPath} ({trace.Count} lines)");

            Assert.That(done, Is.GreaterThanOrEqualTo(0), "test 6 produced a result");
        }
    }
}
