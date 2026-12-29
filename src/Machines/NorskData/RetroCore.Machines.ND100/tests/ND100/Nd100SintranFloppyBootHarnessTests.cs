//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100SintranFloppyBootHarnessTests.cs
// PURPOSE: Full-system boot harness for a SINTRAN III boot floppy (the BACKUP-SYSTEM
//          diskette). Boots the ND-100 from the floppy the way the operator's "1560&"
//          does: the BPUN bootstrap (the floppy monitor) is loaded by the host boot path
//          and pulls the rest of itself out of the controller's Z80 RAM with test 14
//          "Load Z80 to ND-100" (ND-11.021.1 chapter 7). The monitor auto-loads the only
//          :BPUN file only when X on level 15 is not 0 (ND-10022S); the emulator leaves it
//          0 (no measured value for it yet), so the monitor stops at its '*' prompt and the
//          test types LOAD-FILE and MINI-LOAD. The console must then show
//          "LOAD FROM FLOPPY STARTS", the BACKUP-SYSTEM banner and its "Ba-sy:" prompt.
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~Nd100SintranFloppyBootHarnessTests"
//
// The SINTRAN boot floppy is not a committed asset. The image is looked for in
// ND100\TestData\FLOPPY-SINTRAN.img next to the test binary, or at the path in the
// environment variable RETROCORE_SINTRAN_FLOPPY_IMAGE. Work on a COPY: the running
// system writes to its boot diskette. If no image is found the test is Ignored.
//
// Modeled on Nd100PagingTpeBootHarnessTests.cs (same boot/drive plumbing).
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
    [NonParallelizable] // boots a full machine on wall-clock-paced RTC
    [Explicit("Long-running full-system boot: boots the SINTRAN BACKUP-SYSTEM floppy")]
    public class Nd100SintranFloppyBootHarnessTests
    {
        private const string FloppyImageName = "FLOPPY-SINTRAN.img";
        private const string FloppyImageEnvVar = "RETROCORE_SINTRAN_FLOPPY_IMAGE";
        private const int BatchCycles = 200_000;

        private ND100Machine _machine = null!;
        private string _img = null!;
        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private int _bootAddress;

        private static string? FindFloppyImage()
        {
            string? fromEnv = Environment.GetEnvironmentVariable(FloppyImageEnvVar);
            if (!string.IsNullOrEmpty(fromEnv) && File.Exists(fromEnv))
                return fromEnv;

            string baseDir = TestContext.CurrentContext.TestDirectory;
            string[] candidates =
            {
                Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), FloppyImageName),
                Path.Combine(baseDir, "TestData", FloppyImageName),
            };
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i]))
                    return candidates[i];
            return null;
        }

        [SetUp]
        public void Setup()
        {
            string? img = FindFloppyImage();
            if (img == null)
                Assert.Ignore($"SINTRAN boot floppy '{FloppyImageName}' not found (set {FloppyImageEnvVar}) - skipping the harness.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error); // keep the boot quiet

            lock (_consoleLock) _console.Clear();
            _img = img!;
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
        }

        private void BootMachine()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);

            // Same device set the TPE harness uses (FX 0 = DMA floppy boot device).
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);

            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // Mounted from a byte copy: the running system writes to its boot diskette and the
            // file on disk must stay as it was.
            byte[] data = File.ReadAllBytes(_img);
            bool mounted = _machine.AttachDeviceFile("FD", _img, data, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"failed to mount the SINTRAN floppy: {_machine.LastAttachError}");

            _bootAddress = _machine.LoadBootStrapperFromDevice("FD");
            Assert.That(_bootAddress, Is.GreaterThanOrEqualTo(0), "floppy BPUN bootstrap did not load");
        }

        private void OnConsoleChar(int deviceId, char c)
        {
            // The card sends all eight bits of an 8-bit line (since 2026-12-11), and this floppy's
            // programs put even parity in bit 7. The console is a 7-bit terminal and drops that
            // bit (ND100Machine.ConsoleOutput); this reads what such a terminal shows.
            lock (_consoleLock) _console.Append((char)(c & 0x7F));
        }

        private string ConsoleText() { lock (_consoleLock) return _console.ToString(); }

        private void Type(string text)
        {
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            _machine.SerialDataOutput('\r');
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
                if (ConsoleText().Contains(marker)) return true;
                Thread.Sleep(1);
            }
            return false;
        }

        /// <summary>
        /// Boot the SINTRAN floppy, load MINI-LOAD from the floppy monitor's '*' prompt and wait
        /// for the BACKUP-SYSTEM prompt. The console text is written to the test output whatever
        /// the outcome.
        /// </summary>
        [Test]
        public void Boot_SintranFloppy_ReachesBackupSystemPrompt()
        {
            BootMachine();
            bool reached = RunUntil("*", 30_000);
            if (reached)
            {
                Type("LOAD-FILE");
                reached = RunUntil("FILE NAME:", 10_000);
            }
            if (reached)
            {
                Type("MINI-LOAD");
                reached = RunUntil("Ba-sy:", 120_000);
            }

            TestContext.Out.WriteLine("----- captured console (boot) -----");
            TestContext.Out.WriteLine(ConsoleText());
            TestContext.Out.WriteLine("----- end -----");

            string text = ConsoleText();
            Assert.That(text, Does.Contain("LOAD FROM FLOPPY STARTS"),
                "MINI-LOAD must announce the load");
            Assert.That(text, Does.Contain("BACKUP-SYSTEM"), "the BACKUP-SYSTEM banner must appear");
            Assert.That(reached, Is.True, "boot: '*' prompt, LOAD-FILE, MINI-LOAD, then the Ba-sy: prompt");
        }
    }
}
