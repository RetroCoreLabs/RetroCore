//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: HdlcTpeBootHarnessTests.cs
// PURPOSE: Full-system boot of the REAL TPE floppy (Nd-210523I01-XX-01D.img) with HDLC card 1
//          (IOX 1640-1657 octal, no line), then the TPE program HDLC-MEGALIN-D00:TEST with
//          SPECIFY-TEST-CONFIGURATION 1640 YES NO (the card's internal maintenance loop) and RUN DMA.
//          On nd100x the same run prints DMA compare errors ("DMA from ... >< to ...") and loops, with
//          and without the COM5025 model (nd100x BUGS.md H2, cause not found). This harness says what
//          RetroCore's card does in the same run.
//
// LONG-RUNNING (boots from floppy), so [Explicit]. Run it by name:
//   dotnet test --filter "FullyQualifiedName~HdlcTpeBootHarnessTests"
// The console transcript is written to hdlc-tpe-console.txt in the test directory.
// ============================================================================

using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Boots TPE with HDLC card 1 and runs HDLC-MEGALIN's DMA test on the card's maintenance loop.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [Explicit("Long-running full-system boot: boots TPE from floppy and runs the HDLC-MEGALIN test program")]
    public class HdlcTpeBootHarnessTests
    {

        #region Fields

        private ND100Machine _machine = null!;
        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;

        #endregion Fields

        #region Constants

        private const string FloppyImageName = "Nd-210523I01-XX-01D.img";

        /// <summary>CPU cycles per Run() batch between console checks.</summary>
        private const int BatchCycles = 200_000;

        #endregion Constants

        #region Public methods

        /// <summary>Build the machine with HDLC card 1 fitted and load the floppy bootstrap.</summary>
        [SetUp]
        public void Setup()
        {
            string img = Path.Combine(TestContext.CurrentContext.TestDirectory, "ND100", "TestData", FloppyImageName);
            Assert.That(File.Exists(img), Is.True, $"TPE floppy image not found: {img}");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            // HDLC card 1: IOX 1640-1657, ident 150. No --listen/--connect: no line; the test uses
            // the card's internal maintenance loop.
            _machine.CreateAndRegisterDevice("HDLC", 1);

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            byte[] data = File.ReadAllBytes(img);
            bool mounted = _machine.AttachDeviceFile("FD", img, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount TPE floppy: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("FD");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "floppy BPUN bootstrap did not load");
        }

        /// <summary>Unhook the console.</summary>
        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
        }

        /// <summary>
        /// HDLC-MEGALIN RUN DMA on the internal maintenance loop: back at TPE> with no compare error
        /// ("&gt;&lt;" between the two words) and no line starting with "****".
        /// </summary>
        [Test]
        public void HdlcMegalink_RunDma_MaintenanceLoop_NoErrors()
        {
            try
            {
                Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

                Assert.That(TypeThenExpect("config", 30_000, "CONFIGURATION"), Is.EqualTo(0), "CONFIGURATION loaded");
                int configAt = ConsoleLength();
                Type("run");
                Assert.That(RunUntilAny(configAt, 120_000, "TPE>"), Is.EqualTo(0), "CONFIGURATION ran back to TPE>");
                string config = ConsoleText().Substring(configAt);
                Assert.That(config, Does.Contain("1640"), "CONFIGURATION lists the HDLC card at 1640");

                Assert.That(TypeThenExpect("LOAD-PROGRAM HDLC-MEGALIN", 30_000, "TPE>"), Is.EqualTo(0), "HDLC-MEGALIN-D00:TEST loaded");
                Assert.That(TypeThenExpect("SPECIFY-TEST-CONFIGURATION 1640 YES NO", 30_000, "TPE>"), Is.EqualTo(0), "SPECIFY-TEST-CONFIGURATION done");

                int at = ConsoleLength();
                Type("RUN DMA");
                // On this set-up TPE prints "Tests are looping." and repeats the test until it is stopped, so it never
                // comes back to TPE> by itself. Run 10 minutes and stop early on the first compare error or message.
                // Measured 2026-12-22: before the bank fix about 600 error lines a minute, after it none in 15 minutes.
                int result = RunUntilAny(at, 600_000, "TPE>", "><", "****");
                string run = ConsoleText().Substring(at);
                Assert.That(_machine.ClockFaults.Count, Is.EqualTo(0),
                    "IO device Clock() threw: " + (_machine.ClockFaults.Count > 0 ? _machine.ClockFaults[0] : ""));
                Assert.That(run, Does.Not.Contain("><"), "TPE printed a DMA compare error");
                Assert.That(run, Does.Not.Contain("****"), "TPE printed an error message");
                Assert.That(run, Does.Contain("Tests are looping."), "TPE started the looping DMA test");
                Assert.That(result, Is.EqualTo(-1), "RUN DMA was still looping with no error after 10 minutes");
            }
            finally
            {
                string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "hdlc-tpe-console.txt");
                File.WriteAllText(path, ConsoleText());
                TestContext.Out.WriteLine($"transcript: {path}");
            }
        }

        #endregion Public methods

        #region Private methods

        private static int CountOf(string text, string what)
        {
            int count = 0;
            int at = text.IndexOf(what, System.StringComparison.Ordinal);
            while (at >= 0)
            {
                count++;
                at = text.IndexOf(what, at + what.Length, System.StringComparison.Ordinal);
            }
            return count;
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

        private int ConsoleLength()
        {
            lock (_consoleLock)
                return _console.Length;
        }

        private bool RunUntil(string marker, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool firstBatch = true;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                uint pc = firstBatch ? (uint)_bootAddress : 0u;
                firstBatch = false;
                _machine.Run(pc, BatchCycles);
                if (ConsoleText().Contains(marker))
                    return true;
                // ND-100 RTC is wall-clock paced; give real time so it advances.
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
                string text = ConsoleText();
                if (text.Length > fromOffset)
                {
                    string window = text.Substring(fromOffset);
                    for (int i = 0; i < markers.Length; i++)
                        if (window.Contains(markers[i]))
                            return i;
                }
                Thread.Sleep(1);
            }
            return -1;
        }

        private void Type(string text)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            _machine.SerialDataOutput('\r');
        }

        private int TypeThenExpect(string text, int timeoutMs, params string[] markers)
        {
            int at = ConsoleLength();
            Type(text);
            return RunUntilAny(at, timeoutMs, markers);
        }

        #endregion Private methods
    }
}
