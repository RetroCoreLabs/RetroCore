//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100FlomonAutostartTests.cs
// PURPOSE: A floppy MADE BY RetroIO boots the ND-100 and starts its program by
//          itself. RetroIO makes a blank 1.2 MB FLOMON floppy, the TPE monitor
//          program is copied onto it, and the machine boots from it.
//
// How FLOMON (the floppy monitor in page 0 of the floppy) picks the program,
// measured on nd100x with the TPE floppy 210523I01-XX-01D: when the directory
// holds exactly ONE file of type BPUN, FLOMON loads and starts it, whatever its
// name; with none (or two) it prints "FLOPPY-MON-H02" and waits at "*".
//
// LONG-RUNNING integration test - [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~Nd100FlomonAutostartTests"
// The TPE floppy is the committed test asset ND100\TestData\Nd-210523I01-XX-01D.img;
// if it is absent the tests are Ignored.
// ============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;
using RetroIO.Storage.Core;
using RetroIO.Storage.Ndfs.Drivers;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    [NonParallelizable] // a full machine boot each; in parallel they starve each other's timing
    [Explicit("Long-running full-system boot from a RetroIO-made FLOMON floppy")]
    public class Nd100FlomonAutostartTests
    {
        private const string TpeFloppyName = "Nd-210523I01-XX-01D.img";
        private const string TpeProgramPath = "/FLOPPY-USER/TPE-MON-100-B01:BPUN";
        private const string Layout = "ndfs-floppy-1200k";
        private const int BatchCycles = 200_000;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private ND100Machine? _machine;
        private string _workDir = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            lock (_consoleLock) _console.Clear();
            _workDir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "flomon-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_workDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
            {
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
                _machine = null;
            }

            if (Directory.Exists(_workDir))
                Directory.Delete(_workDir, true);
        }

        [Test]
        public void OneBpunFile_StartsByItself()
        {
            byte[] program = ReadTpeProgram();

            NdfsDriverProvider ndfs = new NdfsDriverProvider();
            byte[] blank = ndfs.CreateBlank(Layout, new Dictionary<string, string>());
            MemoryStream stream = new MemoryStream();
            stream.Write(blank, 0, blank.Length);
            stream.Position = 0;
            IFileSystemDriver driver = ndfs.Mount(stream, false, Layout);
            // A plain write: every page is stored. FLOMON cannot load a file with holes.
            driver.WriteFile("/SYSTEM/TPE:BPUN", program);
            ((IDisposable)driver).Dispose();

            string console = Boot(stream.ToArray(), "TPE>", 60_000);

            Assert.That(console, Does.Contain("TPE Monitor, ND-100 series"), console);
            Assert.That(console, Does.Not.Contain("FLOPPY-MON"), "FLOMON must start the program, not prompt");
        }

        [Test]
        public void NoBpunFile_StopsAtTheFlomonPrompt()
        {
            NdfsDriverProvider ndfs = new NdfsDriverProvider();
            byte[] blank = ndfs.CreateBlank(Layout, new Dictionary<string, string>());

            string console = Boot(blank, "FLOPPY-MON-H02", 60_000);

            Assert.That(console, Does.Contain("FLOPPY-MON-H02"), console);
        }

        private static byte[] ReadTpeProgram()
        {
            string? image = FindTpeFloppy();
            if (image == null)
                Assert.Ignore($"TPE floppy image '{TpeFloppyName}' not found.");

            using FileStream stream = new FileStream(image!, FileMode.Open, FileAccess.Read);
            NdfsDriver driver = new NdfsDriver();
            driver.Mount(stream, readOnly: true);
            byte[] program = driver.ReadFile(TpeProgramPath);
            driver.Dispose();
            return program;
        }

        private static string? FindTpeFloppy()
        {
            string baseDir = TestContext.CurrentContext.TestDirectory;
            string[] candidates =
            {
                Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), TpeFloppyName),
                Path.Combine(baseDir, "TestData", TpeFloppyName),
            };
            for (int i = 0; i < candidates.Length; i++)
                if (File.Exists(candidates[i]))
                    return candidates[i];
            return null;
        }

        /// <summary>
        /// Boots the machine from the floppy and runs until the console shows the marker or the
        /// time runs out; returns everything the console printed.
        /// </summary>
        private string Boot(byte[] floppy, string marker, int timeoutMs)
        {
            string path = Path.Combine(_workDir, "flomon.img");
            File.WriteAllBytes(path, floppy);

            _machine = new ND100Machine(MachineEnvironment.Test);
            // Same device set as the other ND-100 floppy harnesses (FX 0 = the DMA floppy).
            _machine.CreateAndRegisterDevice("FX", 0);
            _machine.CreateAndRegisterDevice("TERM", 5);
            _machine.CreateAndRegisterDevice("TERM", 6);
            _machine.CreateAndRegisterDevice("SMD", 0);
            _machine.CreateAndRegisterDevice("HD", 0);
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            bool mounted = _machine.AttachDeviceFile("FD", path, floppy, loadBootStrap: false);
            Assert.That(mounted, Is.True, $"floppy did not mount: {_machine.LastAttachError}");
            int bootAddress = _machine.LoadBootStrapperFromDevice("FD");
            Assert.That(bootAddress, Is.GreaterThanOrEqualTo(0), "the floppy's BPUN loader did not load");

            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            uint pc = (uint)bootAddress;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                _machine.Run(pc, BatchCycles);
                pc = 0u;
                if (ConsoleText().Contains(marker))
                    break;
            }

            return ConsoleText();
        }

        private void OnConsoleChar(int deviceId, char c)
        {
            lock (_consoleLock) _console.Append(c);
        }

        private string ConsoleText()
        {
            lock (_consoleLock) return _console.ToString();
        }
    }
}
