//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    /// <summary>
    /// The File log destination: a file that cannot be opened is refused when it is set.
    /// </summary>
    /// <remarks>
    /// Before 2026-11-10 any path was accepted and only opened on the first log line. A path with
    /// quote marks in it (log.file --path="..." kept the quotes) then threw on the emulation
    /// thread and ended the application.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class LoggerFileTests
    {
        private string _good = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _good = Path.Combine(Path.GetTempPath(), "loggerfile-" + Guid.NewGuid().ToString("N") + ".txt");
        }

        [TearDown]
        public void TearDown()
        {
            Logger.SetDestination(Logger.LogDestination.Disabled);
            Logger.SetLogFile(null);
            if (File.Exists(_good)) File.Delete(_good);
        }

        [Test]
        public void A_path_with_quote_marks_is_refused_and_the_old_file_stays()
        {
            Assert.That(Logger.TrySetLogFile(_good, out _), Is.True);

            bool set = Logger.TrySetLogFile("\"" + _good + "\"", out string? error);

            Assert.That(set, Is.False);
            Assert.That(error, Does.Contain("Cannot open log file"));
            Assert.That(Logger.GetLogFile(), Is.EqualTo(_good), "The file in use before must stay in use.");
        }

        [Test]
        public void SetLogFile_with_a_bad_path_throws_at_the_call()
        {
            Assert.Throws<IOException>(() => Logger.SetLogFile("\"" + _good + "\""));
        }

        [Test]
        public void Logging_after_a_refused_path_still_writes_to_the_old_file()
        {
            Logger.SetLogFile(_good);
            Logger.SetLogLevel(Logger.LogLevel.Information);
            Logger.SetDestination(Logger.LogDestination.File);
            Logger.TrySetLogFile("\"" + _good + "\"", out _);

            Logger.Log("still here", Logger.LogLevel.Warning);

            Logger.SetLogFile(null);
            Assert.That(File.ReadAllText(_good), Does.Contain("still here"));
            Assert.That(Logger.GetLogFileError(), Is.Null);
        }
    }
}
