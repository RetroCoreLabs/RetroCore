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
    ///
    /// Whether quote marks are a bad path depends on the system. Windows allows no quote mark in a
    /// file name and refuses the open. Linux and macOS allow every character but '/' and NUL, so
    /// there the quoted path is a good one and the file is made. The rule under test, "a file that
    /// cannot be opened is refused", is therefore also tested with a path no system can open: one
    /// that goes through a file as if it were a folder.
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

        /// <summary>
        /// Paths that cannot be opened on this system, made from the path of a good file.
        /// </summary>
        /// <returns>
        /// The kinds of bad path, as <see cref="BadPath"/> takes them.
        /// </returns>
        private static string[] BadPathKinds()
        {
            return OperatingSystem.IsWindows() ? new[] { "through a file", "quote marks" } : new[] { "through a file" };
        }

        /// <summary>
        /// On a system that allows quote marks in a file name, the path is taken as it stands: the
        /// file with the quote marks in its name is the one written.
        /// </summary>
        [Test]
        [Platform(Exclude = "Win", Reason = "Windows allows no quote mark in a file name; there the quoted path is one of the bad paths.")]
        public void A_path_with_quote_marks_is_an_ordinary_file_name_outside_Windows()
        {
            string quoted = Path.Combine(Path.GetTempPath(), "\"" + Path.GetFileName(_good) + "\"");
            try
            {
                Assert.That(Logger.TrySetLogFile(quoted, out string? error), Is.True, error);
                Assert.That(Logger.GetLogFile(), Is.EqualTo(quoted));
                Assert.That(File.Exists(quoted), Is.True);
                Assert.That(File.Exists(_good), Is.False);
            }
            finally
            {
                Logger.SetLogFile(null);
                File.Delete(quoted);
            }
        }

        [TestCaseSource(nameof(BadPathKinds))]
        public void A_path_that_cannot_be_opened_is_refused_and_the_old_file_stays(string kind)
        {
            Assert.That(Logger.TrySetLogFile(_good, out _), Is.True);

            bool set = Logger.TrySetLogFile(BadPath(kind), out string? error);

            Assert.That(set, Is.False);
            Assert.That(error, Does.Contain("Cannot open log file"));
            Assert.That(Logger.GetLogFile(), Is.EqualTo(_good), "The file in use before must stay in use.");
        }

        [TestCaseSource(nameof(BadPathKinds))]
        public void SetLogFile_with_a_bad_path_throws_at_the_call(string kind)
        {
            string bad = BadPath(kind);
            Assert.Throws<IOException>(() => Logger.SetLogFile(bad));
        }

        [TestCaseSource(nameof(BadPathKinds))]
        public void Logging_after_a_refused_path_still_writes_to_the_old_file(string kind)
        {
            Logger.SetLogFile(_good);
            Logger.SetLogLevel(Logger.LogLevel.Information);
            Logger.SetDestination(Logger.LogDestination.File);
            Assert.That(Logger.TrySetLogFile(BadPath(kind), out _), Is.False);

            Logger.Log("still here", Logger.LogLevel.Warning);

            Logger.SetLogFile(null);
            Assert.That(File.ReadAllText(_good), Does.Contain("still here"));
            Assert.That(Logger.GetLogFileError(), Is.Null);
        }

        /// <summary>
        /// A file the logger no longer writes to is let go: it can be opened by somebody who
        /// shares it with nobody. The next line logged to the file comes after the first.
        /// </summary>
        /// <param name="how">
        /// Which call takes the File destination off.
        /// </param>
        [TestCase("set")]
        [TestCase("disable")]
        [TestCase("enable logger")]
        public void Taking_the_file_destination_off_lets_go_of_the_file(string how)
        {
            Logger.SetLogFile(_good);
            Logger.SetLogLevel(Logger.LogLevel.Information);
            Logger.SetDestination(Logger.LogDestination.File | Logger.LogDestination.Trace);
            Logger.Log("first", Logger.LogLevel.Warning);

            if (how == "set") Logger.SetDestination(Logger.LogDestination.Trace);
            else if (how == "disable") Logger.DisableDestination(Logger.LogDestination.File);
            else Logger.EnableLogger(Logger.LogLevel.Information, Logger.LogDestination.Trace);

            // Opening with no sharing fails while the logger still holds the file.
            using (FileStream alone = new FileStream(_good, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.That(alone.Length, Is.GreaterThan(0));
            }

            Logger.EnableDestination(Logger.LogDestination.File);
            Logger.Log("second", Logger.LogLevel.Warning);
            Logger.SetDestination(Logger.LogDestination.Disabled);

            string text = File.ReadAllText(_good);
            Assert.That(text.IndexOf("first", StringComparison.Ordinal), Is.GreaterThanOrEqualTo(0));
            Assert.That(text.IndexOf("second", StringComparison.Ordinal), Is.GreaterThan(text.IndexOf("first", StringComparison.Ordinal)));
        }

        /// <summary>
        /// Taking another destination off leaves the file open and written to.
        /// </summary>
        [Test]
        public void Taking_another_destination_off_keeps_the_file()
        {
            Logger.SetLogFile(_good);
            Logger.SetLogLevel(Logger.LogLevel.Information);
            Logger.SetDestination(Logger.LogDestination.File | Logger.LogDestination.Trace);
            Logger.Log("first", Logger.LogLevel.Warning);

            Logger.DisableDestination(Logger.LogDestination.Trace);

            Assert.Throws<IOException>(() => new FileStream(_good, FileMode.Open, FileAccess.Read, FileShare.None).Dispose());
        }

        /// <summary>
        /// Makes a path that cannot be opened.
        /// </summary>
        /// <param name="kind">
        /// One of <see cref="BadPathKinds"/>.
        /// </param>
        /// <returns>
        /// The path.
        /// </returns>
        private string BadPath(string kind)
        {
            if (kind == "quote marks") return "\"" + _good + "\"";

            // The good file must be there: it is what stands where a folder should be.
            if (!File.Exists(_good)) File.WriteAllText(_good, string.Empty);
            return Path.Combine(_good, "log.txt");
        }
    }
}
