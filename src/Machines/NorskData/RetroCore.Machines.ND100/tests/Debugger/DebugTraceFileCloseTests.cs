//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.Debugger
{
    /// <summary>
    /// The debugger command "debugtrace level 4" sends the trace to a file. Moving the trace
    /// away from the file ("debugtrace level 1") must flush and close the file so it can be
    /// opened, copied or deleted. These tests drive the Logger calls the command makes.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class DebugTraceFileCloseTests
    {
        private string _folder = "";
        private Logger.LogDestination _oldDestination;
        private Logger.LogLevel _oldLevel;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "debugtrace-close-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            _oldDestination = Logger.GetDestination();
            _oldLevel = Logger.GetLogLevel();
        }

        [TearDown]
        public void TearDown()
        {
            Logger.SetDestination(_oldDestination);
            Logger.SetLogLevel(_oldLevel);
            Logger.SetLogFile(null);
            Directory.Delete(_folder, true);
        }

        [Test]
        public void SwitchFromFileToConsole_ClosesTraceFile()
        {
            string path = Path.Combine(_folder, "trace.txt");
            Logger.SetLogFile(path);
            Logger.SetLogLevel(Logger.LogLevel.CPU);
            Logger.SetDestination(Logger.LogDestination.File);
            Logger.Log("trace line one", Logger.LogLevel.Warning);

            Logger.SetDestination(Logger.LogDestination.Console);

            // Opening with no sharing fails with IOException while the logger still holds the file.
            string text;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            using (StreamReader reader = new StreamReader(fs))
            {
                text = reader.ReadToEnd();
            }

            Assert.That(text, Does.Contain("trace line one"));
            File.Delete(path);
            Assert.That(File.Exists(path), Is.False);
        }

        [Test]
        public void SwitchBackToFile_OpensTraceFileAgain()
        {
            string path = Path.Combine(_folder, "trace.txt");
            Logger.SetLogFile(path);
            Logger.SetLogLevel(Logger.LogLevel.CPU);
            Logger.SetDestination(Logger.LogDestination.File);
            Logger.Log("first", Logger.LogLevel.Warning);
            Logger.SetDestination(Logger.LogDestination.Disabled);
            Logger.SetDestination(Logger.LogDestination.File);
            Logger.Log("second", Logger.LogLevel.Warning);
            Logger.SetDestination(Logger.LogDestination.Disabled);

            string text = File.ReadAllText(path);
            Assert.That(text, Does.Contain("first"));
            Assert.That(text, Does.Contain("second"));
        }
    }
}
