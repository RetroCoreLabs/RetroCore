//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusTpeBootHarnessTests.cs
// PURPOSE: Full-system boot harness for the REAL TPE OCTOBUS B00 diagnostic.
//          Boots the ND-100 from the TPE test floppy (Nd-210523I01-XX-01D.img),
//          captures the console output, drives the interactive TPE menu, and
//          runs the OCTOBUS test program (tests 4/5 - the OMD-0 Test Protocol
//          against station 10) - the exact path a user runs by hand. This is
//          the end-to-end oracle that the register-level OctobusTpeConfigRepro
//          tests cannot cover (they proved the octobus HW layer correct in
//          isolation; a live boot exercises the CPU, interrupts and SINTRAN/TPE
//          on top of it).
//
// This is a LONG-RUNNING integration test (boots an OS from floppy and drives an
// interactive diagnostic), so it is [Explicit] - it does not run in the normal
// fast suite; run it deliberately with:
//   dotnet test --filter "FullyQualifiedName~OctobusTpeBootHarnessTests"
//
// The floppy image is a committed test asset under ND100\TestData\. If it is not
// present the test is Ignored (never a red failure on a machine without it).
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [Explicit("Long-running full-system boot: boots SINTRAN/TPE from floppy and drives the OCTOBUS diagnostic")]
    // One object per test. Otherwise NUnit runs every test of the class on one object, and the
    // console text of the test before is still in _console: this test then finds that machine's
    // prompt at once and types before its own machine has started, so every test after the
    // first one of a class run is red, while each passes alone (measured 2026-12-29).
    [FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
    public class OctobusTpeBootHarnessTests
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
            // 1) Beside the test binary (csproj copies TestData\ to output).
            string baseDir = TestContext.CurrentContext.TestDirectory;
            string[] candidates =
            {
                Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), FloppyImageName),
                Path.Combine(baseDir, "TestData", FloppyImageName),
                // 2) Source tree fallbacks (developer machine).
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

            // Replicate the ND5000-TEST config (scripts\ND100\ND100-configs.ini):
            // ND100CX / MMS2 / FPP48 / 2 MB (the machine's own defaults already), plus
            //   FX 0 (DMA floppy = the boot device), TERM 5/6, SMD 0, HD 0, ND5000 0
            //   (the octobus/MPM card - the whole point of this harness).
            // FX registers under bus type "FD", so ATTACH/boot uses "FD".
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            _machine.CreateAndRegisterDevice("ND5000", 0);

            // Capture everything the ND-100 writes to the active console.
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // Mount the floppy and load its BPUN bootstrap (sets runState = RUN).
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

        // ── Execution: batch the CPU, letting wall-clock RTC time advance on WAIT ──

        /// <summary>
        /// Run the CPU until <paramref name="untilOutputContains"/> appears in the
        /// captured console, or the wall-clock timeout elapses. Returns true if the
        /// marker was seen. Passing PC address 0 to Run() continues from the current
        /// PC; the first batch seeds the boot address.
        /// </summary>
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

                // The ND-100 RTC is wall-clock paced (20 ms). When the CPU parks in
                // WAIT (idle waiting for a timer/keyboard interrupt), Run() returns
                // immediately; yield a little real time so the RTC can advance and
                // wake it, rather than busy-spinning.
                Thread.Sleep(1);
            }
            return false;
        }

        /// <summary>
        /// Run until any of <paramref name="markers"/> appears in the console text after
        /// the current length, or timeout. Returns the index of the matched marker, or -1.
        /// Anchored at the current console length so a marker printed by an EARLIER step
        /// (e.g. a reused prompt string) does not match immediately.
        /// </summary>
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

        /// <summary>Type a string into the ND-100 console (one 7-bit key per char), then a CR if requested.</summary>
        private void Type(string text, bool enter = true)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            if (enter)
                _machine.SerialDataOutput('\r');
        }

        /// <summary>Type text, then run the CPU until one of the follow-up markers appears (or timeout).</summary>
        private int TypeThenExpect(string text, int timeoutMs, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, timeoutMs, markers);
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 1: the machine boots the TPE floppy headless and prints its
        // banner. If this fails, the interactive driving below cannot work and
        // the boot plumbing (RTC/WAIT pacing) needs attention first.
        // ─────────────────────────────────────────────────────────────────────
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
        // MILESTONE 2: drive the OCTOBUS diagnostic and run test 4 (Check Octobus
        // configuration) - the OMD-0 identify/get-present exchange against station
        // 10. This is the end-to-end oracle: it must NOT report "No answer from
        // Octobus station number: 10D". Reproduces the exact user-run failure.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void OctobusTest4_CheckConfiguration_Station10_GetsAnswer()
        {
            // 1) Boot to the TPE monitor prompt.
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

            // 2) Enter the OCTOBUS test program (abbrev 'oct', as in the live session).
            int loaded = TypeThenExpect("oct", 30_000, "OCTOBUS", "*** No such");
            Assert.That(loaded, Is.EqualTo(0), "the OCTOBUS test program loaded (banner printed)");

            // 3) RUN, then answer the "Test number(s)" prompt with test 4 only.
            int atRun = ConsoleLength();
            Type("run");
            int prompt = RunUntilAny(atRun, 30_000, "Test number", "number(s)");
            Assert.That(prompt, Is.GreaterThanOrEqualTo(0), "RUN asked for the test number(s)");

            // 4) Select test 4 (Check Octobus configuration) and let it complete.
            int atTest = ConsoleLength();
            Type("4");
            int done = RunUntilAny(atTest, 60_000, "End of test", "ABORTED", "No answer");

            string output = ConsoleText();
            TestContext.Out.WriteLine("----- captured console -----");
            TestContext.Out.WriteLine(output);

            Assert.That(done, Is.GreaterThanOrEqualTo(0), "test 4 produced a result");
            Assert.That(output, Does.Not.Contain("No answer from Octobus station"),
                "TPE test 4 must get an OMD-0 Test Protocol answer from station 10 "
                + "(the live 'No answer from Octobus station number: 10D' failure)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // MILESTONE 3: run the OCTOBUS "All-tests" sequence (1-6) end to end and
        // assert NONE of them report "No answer from Octobus station" and the run
        // is not aborted on errors. Covers test 4 (config), 5 (echo single) and 6
        // (echo multi) - the full set that failed live.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void OctobusAllTests_NoErrors_Station10AnswersEveryProtocol()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");
            Assert.That(TypeThenExpect("oct", 30_000, "OCTOBUS"), Is.EqualTo(0), "OCTOBUS loaded");

            int atRun = ConsoleLength();
            Type("run");
            Assert.That(RunUntilAny(atRun, 30_000, "Test number", "number(s)"), Is.GreaterThanOrEqualTo(0), "RUN prompt");

            // "All-tests" runs 1..6; wait for the final summary or an abort.
            int atTests = ConsoleLength();
            Type("All-tests");
            int done = RunUntilAny(atTests, 120_000, "Test completed", "Test ABORTED", "ABORTED", "No answer");

            string output = ConsoleText();
            TestContext.Out.WriteLine("----- captured console -----");
            TestContext.Out.WriteLine(output);

            Assert.That(output, Does.Not.Contain("No answer from Octobus station"),
                "no OMD-0 Test Protocol timeouts in the full run");
            Assert.That(output, Does.Not.Contain("ABORTED"),
                "the run must not abort on accumulated errors");
        }

        // ─────────────────────────────────────────────────────────────────────
        // DIAGNOSTIC: capture the octobus device-trace DURING the test-4 OMD-0
        // exchange, so we can see exactly where the station-10 reply is lost on
        // the live path. Not an assertion test - it dumps the trace to the test
        // output for analysis.
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Diagnose_OctobusTest4_CaptureDeviceTrace()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");
            Assert.That(TypeThenExpect("oct", 30_000, "OCTOBUS"), Is.EqualTo(0), "OCTOBUS loaded");
            int atRun = ConsoleLength();
            Type("run");
            Assert.That(RunUntilAny(atRun, 30_000, "Test number", "number(s)"), Is.GreaterThanOrEqualTo(0), "RUN prompt");

            // Start capturing octobus-relevant device-trace lines just before the exchange.
            var trace = new System.Collections.Generic.List<string>();
            void Handler(Logger.CoreLogMessage m)
            {
                string s = m.LogMessage;
                if (s == null) return;
                if (s.Contains("Octobus") || s.Contains("OctobusND5000") || s.Contains("Fabric")
                    || s.Contains("MAILBOX") || s.Contains("SendFrame") || s.Contains("Transmit frame")
                    || s.Contains("Frame from octobus") || s.Contains("Busy-retry") || s.Contains("station")
                    || s.Contains("Test Protocol") || s.Contains("SOMB") || s.Contains("EOMB")
                    || s.Contains("responded") || s.Contains("timeout") || s.Contains("Read [")
                    || s.Contains("Write [") || s.Contains("IDENT"))
                {
                    if (trace.Count < 4000) trace.Add(s);
                }
            }

            Logger.OnLogDebugMessage += Handler;
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            try
            {
                int atTest = ConsoleLength();
                Type("4");
                RunUntilAny(atTest, 60_000, "End of test", "ABORTED", "No answer");
            }
            finally
            {
                Logger.OnLogDebugMessage -= Handler;
                Logger.SetDestination(Logger.LogDestination.Disabled);
                Logger.SetLogLevel(Logger.LogLevel.Error);
            }

            string outPath = Environment.GetEnvironmentVariable("OCTO_TRACE_OUT")
                             ?? Path.Combine(Path.GetTempPath(), "octo_trace.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"----- octobus device trace ({trace.Count} lines) -----");
            for (int i = 0; i < trace.Count; i++)
                sb.AppendLine(trace[i]);
            sb.AppendLine("----- console -----");
            sb.AppendLine(ConsoleText());
            File.WriteAllText(outPath, sb.ToString());
            TestContext.Out.WriteLine($"octobus trace written to {outPath} ({trace.Count} lines)");
        }

        // ─────────────────────────────────────────────────────────────────────
        // DIAGNOSTIC: drive LIST-HARDWARE-CONFIGURATION with the octobus IOX trace
        // captured, to see EXACTLY which register reads TPE uses to derive the
        // "STATION NO." column (the card's own station is set by hardware
        // thumbwheels TH3/TH4 - there is no station-number IOX register, so TPE
        // must read it back some other way; live TPE prints 0 while the emulator
        // uses station 1 internally).
        // ─────────────────────────────────────────────────────────────────────
        [Test]
        public void Diagnose_ListHardwareConfig_HowStationNumberIsRead()
        {
            Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");
            Assert.That(TypeThenExpect("oct", 30_000, "OCTOBUS"), Is.EqualTo(0), "OCTOBUS loaded");

            // Select controller 1 (answers the "Octobus controller number" prompt).
            int atSel = ConsoleLength();
            Type("SELECT-DEVICE");
            if (RunUntilAny(atSel, 15_000, "controller number", "number") >= 0)
                Type("1");
            RunUntilAny(ConsoleLength(), 10_000, "TPE>", "OCTOBUS>");

            // Capture the octobus IOX trace across LIST-HARDWARE-CONFIGURATION.
            var trace = new System.Collections.Generic.List<string>();
            void Handler(Logger.CoreLogMessage m)
            {
                string s = m.LogMessage;
                if (s == null) return;
                if (s.Contains("Read [") || s.Contains("Write [") || s.Contains("Transmit frame")
                    || s.Contains("SendFrame") || s.Contains("Frame from octobus") || s.Contains("IDENT")
                    || s.Contains("loopback") || s.Contains("LOOPBACK") || s.Contains("station"))
                    if (trace.Count < 4000) trace.Add(s);
            }
            Logger.OnLogDebugMessage += Handler;
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            int atList = ConsoleLength();
            try
            {
                Type("LIST-HARDWARE-CONFIGURATION");
                RunUntilAny(atList, 30_000, "STATION", "STATIONS SEEN", "configuration");
                // let the whole table print
                RunUntilAny(ConsoleLength(), 5_000, " nevermatch ");
            }
            finally
            {
                Logger.OnLogDebugMessage -= Handler;
                Logger.SetDestination(Logger.LogDestination.Disabled);
                Logger.SetLogLevel(Logger.LogLevel.Error);
            }

            string outPath = Environment.GetEnvironmentVariable("OCTO_CFG_OUT")
                             ?? Path.Combine(Path.GetTempPath(), "octo_cfg.txt");
            var sb = new StringBuilder();
            sb.AppendLine($"----- octobus IOX trace during LIST-HARDWARE-CONFIGURATION ({trace.Count} lines) -----");
            for (int i = 0; i < trace.Count; i++) sb.AppendLine(trace[i]);
            sb.AppendLine("----- console -----");
            sb.AppendLine(ConsoleText());
            File.WriteAllText(outPath, sb.ToString());
            TestContext.Out.WriteLine($"config trace written to {outPath} ({trace.Count} lines)");
        }
    }
}
