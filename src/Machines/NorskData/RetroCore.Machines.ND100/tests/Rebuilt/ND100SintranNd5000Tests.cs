//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100SintranNd5000Tests.cs
// PURPOSE: Boots SINTRAN III from a disk image with the ND-500 monitor on it, on a machine that
//          is put together with set-up file lines (device.add ND5000 0 --cpus=N), and runs the
//          ND-500 program CPU-STAT on it.
//
// LONG-RUNNING, so [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~ND100SintranNd5000Tests"
//
// The environment variable RETROCORE_ND5000_PACK names the disk image. Without it the tests are
// Ignored. The image is mounted from a copy in memory, so what SINTRAN writes never reaches the file.
// ============================================================================

using System;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    [TestFixture]
    [NonParallelizable] // boots a whole machine
    [Explicit("Long-running: boots SINTRAN III and runs a program on an ND-5000")]
    public sealed class ND100SintranNd5000Tests
    {
        private const int BatchCycles = 2_000_000;
        private const char Escape = (char)27;
        private const string Prompt = "\nND-5000: ";

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private ND100Machine _machine = null!;

        [TestCase("LOAD", 1)]
        [TestCase("LOAD", 2)]
        [TestCase("LOAD", 4)]
        [TestCase("RAW", 1)]
        public void PlacedProgram_RunsOnTheNd5000(string way, int processors)
        {
            BootToRunning(way, processors);
            LogInAndStartTheMonitor();

            string placed = Command("PLACE-DOMAIN CPU-STAT");
            Assert.That(placed, Does.Not.Contain("rror"), "the control store and the swapper were loaded");
            Assert.That(placed, Does.Contain("Allocating memory"));

            Assert.That(Command("RUN"), Does.Contain("System type"), "the program's own table");
        }

        [Test]
        public void TheCardWithoutAProcessor_IsReportedBySintran()
        {
            BootToRunning("LOAD", 0);
            LogInAndStartTheMonitor();

            Assert.That(Command("PLACE-DOMAIN CPU-STAT"), Does.Contain("No ND-500(0) CPU found"));
        }

        private void LogInAndStartTheMonitor()
        {
            int at = Length();
            _machine.SerialDataOutput(Escape);
            Assert.That(RunUntil(at, 60_000, "ENTER"), Is.True, "ESC gave the login prompt");
            at = Type("SYSTEM");
            Assert.That(RunUntil(at, 60_000, "PASSWORD"), Is.True, "the user name was taken");
            at = Type("");
            Assert.That(RunUntil(at, 60_000, "@"), Is.True, "logged in: the command prompt");

            at = Type("ND-500");
            Assert.That(RunUntil(at, 60_000, Prompt), Is.True, "the ND-500 monitor started");
        }

        [TearDown]
        public void TearDown()
        {
            TestContext.Out.WriteLine("----- console -----");
            TestContext.Out.WriteLine(ConsoleText());
            if (_machine != null)
            {
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
                _machine.ReleaseHostResources();
            }
        }

        private void BootToRunning(string way, int processors)
        {
            string? image = Environment.GetEnvironmentVariable("RETROCORE_ND5000_PACK");
            if (string.IsNullOrEmpty(image) || !File.Exists(image))
                Assert.Ignore("RETROCORE_ND5000_PACK does not name a SINTRAN disk image.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            lock (_consoleLock) _console.Clear();

            _machine = new ND100Machine(MachineEnvironment.Test);
            SetUpScriptRunner commands = new SetUpScriptRunner(_machine);
            commands.RunText("device.add FX 0\ndevice.add SMD 0\ndevice.add HD 0\ndevice.add ND5000 0 --cpus=" + processors + "\ndevice.add TERM 5\ndevice.add TERM 6\ndevice.add TERM 7");
            Assert.That(commands.Errors, Is.Empty);
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // The disk goes in as a copy in memory: SINTRAN writes to it, the image file stays as it is.
            byte[] data = File.ReadAllBytes(image!);
            Assert.That(_machine.AttachDeviceFile("BD0", image, data, loadBootStrap: false), Is.True, _machine.LastAttachError);
            if (way == "RAW") _machine.Cpu.CpuRegisters.PC = (uint)_machine.LoadBootStrapperFromDevice("BD0");
            else commands.RunText("device.boot BD0");
            Assert.That(commands.Errors, Is.Empty);

            Assert.That(RunUntil(0, 300_000, "SINTRAN III RUNNING"), Is.True, "SINTRAN came up");
        }

        // Runs one command and returns what it printed, without the typed line itself.
        private string Command(string text)
        {
            int at = Type(text);
            Assert.That(RunUntil(at, 120_000, Prompt), Is.True, text + " came back to the prompt");
            string answer = ConsoleText().Substring(at);
            int line = answer.IndexOf('\n');
            return line < 0 ? "" : answer.Substring(line + 1);
        }

        private void OnConsoleChar(int deviceId, char c)
        {
            // The console is a 7-bit terminal; SINTRAN puts even parity in bit 7 (ND100Machine.ConsoleOutput).
            lock (_consoleLock) _console.Append((char)(c & 0x7F));
        }

        private string ConsoleText()
        {
            lock (_consoleLock) return _console.ToString();
        }

        private int Length()
        {
            lock (_consoleLock) return _console.Length;
        }

        // Types a line and returns where in the console text the answer to it starts.
        private int Type(string text)
        {
            int at = Length();
            for (int i = 0; i < text.Length; i++)
                _machine.SerialDataOutput(text[i]);
            _machine.SerialDataOutput('\r');
            return at;
        }

        // Runs the machine until the text is on the console after the given place, or the time is up.
        private bool RunUntil(int from, int timeoutMs, string marker)
        {
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                _machine.Run(0u, BatchCycles);
                string text = ConsoleText();
                if (text.Length > from && text.IndexOf(marker, from, StringComparison.Ordinal) >= 0) return true;
                Thread.Yield();
            }

            return false;
        }
    }
}
