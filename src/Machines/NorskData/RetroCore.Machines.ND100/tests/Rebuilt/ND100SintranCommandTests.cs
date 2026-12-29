//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100SintranCommandTests.cs
// PURPOSE: Boots SINTRAN III from the SMD disk image on the machine as it is made
//          (ND-100/CX), logs in as user SYSTEM and runs commands. The boot test
//          (Nd110CxSintranBootHarnessTests) stops at the running banner; this one shows that
//          the terminal, the command processor and the file system answer too.
//
// LONG-RUNNING, so [Explicit]. Run with:
//   dotnet test --filter "FullyQualifiedName~ND100SintranCommandTests"
//
// The environment variable RETROCORE_BIGDISK0L names the disk image (BIGDISK0-L.IMG).
// Without it the tests are Ignored. The image is mounted from a copy in memory, so what
// SINTRAN writes never reaches the file.
// ============================================================================

using System;
using System.Globalization;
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
    [Explicit("Long-running: boots SINTRAN III from the SMD disk image, logs in and runs commands")]
    public sealed class ND100SintranCommandTests
    {
        private const int BatchCycles = 2_000_000;
        private const char Escape = (char)27;

        private readonly StringBuilder _console = new StringBuilder();
        private readonly object _consoleLock = new object();
        private ND100Machine _machine = null!;

        [Test]
        public void LogIn_ThenCommandsAnswer()
        {
            BootToRunning();

            int at = Length();
            _machine.SerialDataOutput(Escape);
            Assert.That(RunUntil(at, 60_000, "ENTER"), Is.True, "ESC gave the login prompt");
            at = Type("SYSTEM");
            Assert.That(RunUntil(at, 60_000, "PASSWORD"), Is.True, "the user name was taken");
            at = Type("");
            Assert.That(RunUntil(at, 60_000, "@"), Is.True, "logged in: the command prompt");

            DateTime before = DateTime.Now.AddYears(-28);
            string date = Command("DATCL");
            DateTime after = DateTime.Now.AddYears(-28);

            // The machine's clock is set 28 years back (ControlPanel.cs, UpdateMachineTime).
            string day = before.Day.ToString(CultureInfo.InvariantCulture);
            string otherDay = after.Day.ToString(CultureInfo.InvariantCulture);
            Assert.That(date, Does.Contain(before.Year.ToString(CultureInfo.InvariantCulture)));
            Assert.That(date, Does.Match(@"\b(" + day + "|" + otherDay + @")\b"));

            string users = Command("WHO-IS-ON");
            Assert.That(users, Does.Contain("SYSTEM"));

            string files = Command("LIST-FILES ,,");
            Assert.That(files, Does.Contain("(PACK-ONE:SYSTEM)"));
        }

        [TearDown]
        public void TearDown()
        {
            TestContext.Out.WriteLine("----- console -----");
            TestContext.Out.WriteLine(ConsoleText());
            if (_machine != null)
                _machine.ConnectionManager.OnActiveConsoleOutput -= OnConsoleChar;
        }

        private void BootToRunning()
        {
            string? image = Environment.GetEnvironmentVariable("RETROCORE_BIGDISK0L");
            if (string.IsNullOrEmpty(image) || !File.Exists(image))
                Assert.Ignore("RETROCORE_BIGDISK0L does not name a SINTRAN disk image.");

            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            lock (_consoleLock) _console.Clear();

            _machine = new ND100Machine(MachineEnvironment.Test);
            SetUpScriptRunner commands = new SetUpScriptRunner(_machine);
            commands.RunText("device.add FX 0\ndevice.add SMD 0\ndevice.add HD 0\ndevice.add TERM 5\ndevice.add TERM 6\ndevice.add TERM 7");
            Assert.That(commands.Errors, Is.Empty);
            _machine.ConnectionManager.OnActiveConsoleOutput += OnConsoleChar;

            // The disk goes in as a copy in memory: SINTRAN writes to it, the image file stays as it is.
            byte[] data = File.ReadAllBytes(image!);
            Assert.That(_machine.AttachDeviceFile("BD0", image, data, loadBootStrap: false), Is.True, _machine.LastAttachError);
            commands.RunText("device.boot BD0");
            Assert.That(commands.Errors, Is.Empty);

            Assert.That(RunUntil(0, 300_000, "SINTRAN III RUNNING"), Is.True, "SINTRAN came up");
        }

        // Runs one command and returns what it printed, without the typed line itself.
        private string Command(string text)
        {
            int at = Type(text);
            Assert.That(RunUntil(at, 120_000, "\n@"), Is.True, text + " came back to the prompt");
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
