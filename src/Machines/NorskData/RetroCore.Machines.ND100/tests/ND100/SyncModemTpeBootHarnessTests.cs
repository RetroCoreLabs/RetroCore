//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: SyncModemTpeBootHarnessTests.cs
// PURPOSE: Full-system boot of the REAL TPE floppy (Nd-210523I01-XX-01D.img) with the
//          synchronous modem buffer card (1050 card, NDBusSyncModem) fitted as modem 1
//          (IOX 100-107 octal, ident 4), then the TPE program SYNC-MODEM-B00:TEST in maintenance
//          mode. Maintenance mode runs the card in its own test mode (ICW bit 3: output
//          looped back to input at 19200 bit/s, no plug needed) and runs four tests:
//          underrun, overrun, input status bits, receiver reset with sync 26 and 62.
//          ND-830005.3 chapter 17 (it calls the program SYNCH-MODEM, an older name): each prints "=== End of test ===" and every error
//          message begins with "****".
//
// LONG-RUNNING (boots from floppy), so [Explicit]. Run it by name:
//   dotnet test --filter "FullyQualifiedName~SyncModemTpeBootHarnessTests"
// The console transcript is written to sync-modem-tpe-console.txt in the test directory.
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
    /// Boots TPE with the 1050 synchronous modem card and runs SYNC-MODEM in maintenance mode.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    [Explicit("Long-running full-system boot: boots TPE from floppy and runs the SYNC-MODEM test program")]
    public class SyncModemTpeBootHarnessTests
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

        /// <summary>Build the machine with modem 1 fitted and load the floppy bootstrap.</summary>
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
            // Modem 1: device number 100 (octal), ident 4. No --listen/--connect: no modem
            // plugged in, so only the card's test mode carries data - which is what
            // maintenance mode uses.
            _machine.CreateAndRegisterDevice("SYNCMODEM", 0);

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
        /// SYNC-MODEM maintenance mode: all four tests reach "=== End of test ===" and no line
        /// starting with "****" (TPE's error marker) is printed.
        /// </summary>
        [Test]
        public void SyncModem_MaintenanceMode_AllFourTestsPass()
        {
            try
            {
                Assert.That(RunUntil("TPE>", 60_000), Is.True, "boot: reached the TPE> prompt");

                // Step 1: TPE's CONFIGURATION program must list the 1050 card at device number
                // 100-107 (octal) with ident 4 before the card is tested.
                Assert.That(TypeThenExpect("config", 30_000, "CONFIGURATION"), Is.EqualTo(0), "CONFIGURATION loaded");
                int configAt = ConsoleLength();
                Type("run");
                int configDone = RunUntilAny(configAt, 120_000, "TPE>");
                string config = ConsoleText().Substring(configAt);
                Assert.That(configDone, Is.EqualTo(0), "CONFIGURATION ran back to TPE>");
                // The exact line CONFIGURATION D05 prints for the card: name, number, first and last
                // device number, ident on level 10 and on level 12, logical device number.
                Assert.That(config, Does.Contain("SYNCHRONOUS MODEM        1    100    107        4             4               6"),
                    "CONFIGURATION lists the 1050 card at 100-107 with ident 4 on levels 10 and 12");
                Assert.That(config, Does.Contain("===  NO ERRORS DETECTED  ==="), "CONFIGURATION found no errors");

                Assert.That(TypeThenExpect("LOAD-PROGRAM SYNC-MODEM", 30_000, "TPE>"), Is.EqualTo(0), "SYNC-MODEM-B00:TEST loaded and prompted");
                Assert.That(ConsoleText(), Does.Contain("SYNC-MODEM - Version : B00"), "SYNC-MODEM banner");

                // ND-830005.3 section 17.2: "The command SELECT-DEVICE must be run to select the device
                // you want to test." It is its own command, typed before RUN.
                int selectAt = ConsoleLength();
                Assert.That(TypeThenExpect("SELECT-DEVICE", 60_000, "TPE>"), Is.EqualTo(0), "SELECT-DEVICE ran back to TPE>");
                TestContext.Out.WriteLine("SELECT-DEVICE said: " + ConsoleText().Substring(selectAt));

                // Maintenance mode = YES: the card's own test mode, no modem needed.
                Assert.That(TypeThenExpect("SET-PARAMETERS", 30_000, "Maintenance mode"), Is.EqualTo(0), "SET-PARAMETERS asks for maintenance mode");
                Assert.That(TypeThenExpect("YES", 30_000, "TPE>"), Is.EqualTo(0), "SET-PARAMETERS done");

                int at = ConsoleLength();
                Type("RUN");
                int result = RunUntilAny(at, 600_000, "TPE>");
                string run = ConsoleText().Substring(at);
                // A device that throws in Clock() is caught by the machine and listed here;
                // that is a card or chip fault, never a pass.
                Assert.That(_machine.ClockFaults.Count, Is.EqualTo(0),
                    "IO device Clock() threw: " + (_machine.ClockFaults.Count > 0 ? _machine.ClockFaults[0] : ""));
                Assert.That(result, Is.EqualTo(0), "RUN returned to the TPE> prompt");
                Assert.That(run, Does.Not.Contain("****"), "TPE printed an error message");
                Assert.That(run, Does.Contain("Underrun test"), "underrun test ran");
                Assert.That(run, Does.Contain("Overrun test"), "overrun test ran");
                Assert.That(run, Does.Contain("Input status bit test"), "input status bit test ran");
                Assert.That(run, Does.Contain("Receiver reset test"), "receiver reset test ran");
                Assert.That(CountOf(run, "End of test"), Is.EqualTo(4), "four tests reached === End of test ===");
            }
            finally
            {
                string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "sync-modem-tpe-console.txt");
                File.WriteAllText(path, ConsoleText());
                TestContext.Out.WriteLine($"transcript: {path}");
                TestContext.Out.WriteLine(ConsoleText());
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
