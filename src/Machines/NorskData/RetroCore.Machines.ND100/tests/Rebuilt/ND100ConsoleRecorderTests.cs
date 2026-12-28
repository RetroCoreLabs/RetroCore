//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using NUnit.Framework;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// What the ND-100 console recorder keeps, how it waits for a text, its log file, and the
    /// login at the console that is built on it.
    /// </summary>
    [TestFixture]
    public sealed class ND100ConsoleRecorderTests
    {
        private static void Print(ND100ConsoleRecorder recorder, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                recorder.Record(1, text[i]);
            }
        }

        // ── the kept tail ───────────────────────────────────────────────────

        [Test]
        public void Tail_GivesTheLastCharacters_WithTheParityBitTakenOff()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            Assert.That(recorder.Tail(10), Is.EqualTo(string.Empty));

            // 'C' (0x43) has three 1-bits, so with even parity it comes as 0xC3.
            recorder.Record(1, 'A');
            recorder.Record(1, 'B');
            recorder.Record(1, (char)0xC3);

            Assert.That(recorder.Tail(2), Is.EqualTo("BC"));
            Assert.That(recorder.Tail(400), Is.EqualTo("ABC"));
        }

        [Test]
        public void Tail_KeepsTheLast64KCharacters_HoweverManyWerePrinted()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            int printed = (ND100ConsoleRecorder.TailCapacity * 3) + 7;
            for (int i = 0; i < printed; i++)
            {
                recorder.Record(1, (char)('0' + (i % 10)));
            }

            string tail = recorder.Tail(int.MaxValue);
            Assert.That(tail.Length, Is.EqualTo(ND100ConsoleRecorder.TailCapacity));
            int first = printed - ND100ConsoleRecorder.TailCapacity;
            for (int i = 0; i < tail.Length; i++)
            {
                if (tail[i] != (char)('0' + ((first + i) % 10)))
                {
                    Assert.Fail("character " + i + " of the tail is '" + tail[i] + "'");
                }
            }
        }

        // ── waiting for a text ──────────────────────────────────────────────

        [Test]
        public void WaitForText_SeesWhatWasPrintedBefore_InEitherCase()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            Print(recorder, "Sintran III Running");

            Assert.That(recorder.WaitForText("SINTRAN III RUNNING", 0), Is.True);
            Assert.That(recorder.WaitForText("SINTRAN IV", 0), Is.False);
        }

        [Test]
        public void WaitForText_ComesBackAsSoonAsTheTextIsPrinted()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            bool seen = false;
            using ManualResetEventSlim waiting = new ManualResetEventSlim(false);
            Stopwatch watch = Stopwatch.StartNew();
            Thread waiter = new Thread(() =>
            {
                waiting.Set();
                seen = recorder.WaitForText("TPE>", 120_000);
            });
            waiter.Start();
            Assert.That(waiting.Wait(30_000), Is.True);

            Print(recorder, "TP");
            Print(recorder, "E>");

            Assert.That(waiter.Join(30_000), Is.True, "the wait ended long before its two minutes were up");
            Assert.That(seen, Is.True);
            Assert.That(watch.ElapsedMilliseconds, Is.LessThan(60_000));
        }

        [Test]
        public void WaitForText_GivesUpWhenTheTimeIsUp()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            Print(recorder, "FLOPPY-MON");

            Assert.That(recorder.WaitForText("TPE>", 30), Is.False);
        }

        // ── the log file ────────────────────────────────────────────────────

        [Test]
        public void Log_WritesEachLineWithTheHostTimeInFront_AndAddsToAFileThatIsThere()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-console-" + Guid.NewGuid().ToString("N") + ".log");
            FixedClock clock = new FixedClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 6, TimeSpan.Zero));
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder(clock);
            try
            {
                Assert.That(recorder.LogPath, Is.Null);
                Assert.That(recorder.StopLog(), Is.Null);

                string full = recorder.StartLog(file);
                Assert.That(full, Is.EqualTo(Path.GetFullPath(file)));
                Assert.That(recorder.LogPath, Is.EqualTo(full));

                // CR, NUL and DEL are left out; LF ends the line.
                Print(recorder, "AB\r\n");
                clock.Now = clock.Now.AddSeconds(1);
                Print(recorder, "C\0\x7F" + "D");
                Assert.That(recorder.StopLog(), Is.EqualTo(full));
                Assert.That(recorder.LogPath, Is.Null);

                recorder.StartLog(file);
                recorder.StopLog();

                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                Assert.That(lines, Is.EqualTo(new[]
                {
                    "[2026-01-02 03:04:05.006] ---- console log started ----",
                    "[2026-01-02 03:04:05.006] AB",
                    "[2026-01-02 03:04:06.006] CD",
                    "[2026-01-02 03:04:06.006] ---- console log stopped ----",
                    "[2026-01-02 03:04:06.006] ---- console log started ----",
                    "[2026-01-02 03:04:06.006] ---- console log stopped ----",
                }));
            }
            finally
            {
                recorder.Dispose();
                File.Delete(file);
            }
        }

        [Test]
        public void Log_ShowsALineToAReaderAsSoonAsItIsComplete()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-console-" + Guid.NewGuid().ToString("N") + ".log");
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder(new FixedClock(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 6, TimeSpan.Zero)));
            try
            {
                recorder.StartLog(file);
                Print(recorder, "READY\r\n");

                string text;
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    text = reader.ReadToEnd();
                }

                Assert.That(text, Does.EndWith("[2026-01-02 03:04:05.006] READY" + Environment.NewLine));
            }
            finally
            {
                recorder.Dispose();
                File.Delete(file);
            }
        }

        // ── the login at the console ────────────────────────────────────────

        // A console that answers as SINTRAN does: ENTER after ESC, the "@" prompt after the
        // user name. What is typed is kept in order.
        private sealed class AnsweringConsole
        {
            private readonly ND100ConsoleRecorder _recorder;
            private readonly object _lock = new object();

            public AnsweringConsole(ND100ConsoleRecorder recorder) => _recorder = recorder;

            public List<string> Typed { get; } = new List<string>();

            public List<string> Told { get; } = new List<string>();

            public bool AnswersEscape { get; set; } = true;

            public bool AnswersLogin { get; set; } = true;

            public void Type(string text)
            {
                lock (_lock)
                {
                    Typed.Add(text);
                }

                if (text == "\x1B" && AnswersEscape) Print(_recorder, "\r\nENTER ");
                if (text.EndsWith("\r\r", StringComparison.Ordinal) && AnswersLogin) Print(_recorder, "\r\nOK\r\n@");
            }

            public void Tell(string line)
            {
                lock (_lock)
                {
                    Told.Add(line);
                }
            }
        }

        private static ND100ConsoleAutoLogin QuickLogin(ND100ConsoleRecorder recorder, AnsweringConsole console)
        {
            ND100ConsoleAutoLogin login = new ND100ConsoleAutoLogin(recorder, console.Type, console.Tell);
            login.SettleMs = 0;
            login.AfterCommandMs = 0;
            login.RunningTimeoutMs = 30_000;
            login.PromptTimeoutMs = 30_000;
            return login;
        }

        [Test]
        public void AutoLogin_TypesEscThenTheUserWithTwoReturnsThenSetAvailable_EachAfterItsPrompt()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            AnsweringConsole console = new AnsweringConsole(recorder);
            ND100ConsoleAutoLogin login = QuickLogin(recorder, console);

            Thread thread = login.Start("OPERATOR");
            Print(recorder, "SINTRAN III RUNNING\r\n");

            Assert.That(thread.Join(60_000), Is.True);
            Assert.That(console.Typed, Is.EqualTo(new[] { "\x1B", "OPERATOR\r\r", "SET-AVAILABLE\r" }));
            Assert.That(console.Told[0], Is.EqualTo("nd100.console.autologin: armed for user OPERATOR; will log in and run SET-AVAILABLE once SINTRAN is up."));
            Assert.That(console.Told[1], Is.EqualTo("nd100.console.autologin: SET-AVAILABLE sent - telnet terminals should now accept logins."));
            Assert.That(console.Told[2], Does.StartWith("console tail: ").And.Contain("ENTER <CR>\nOK<CR>\n@"));
        }

        [Test]
        public void AutoLogin_TypesNothing_WhenSintranNeverSaysItRuns()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            AnsweringConsole console = new AnsweringConsole(recorder);
            ND100ConsoleAutoLogin login = QuickLogin(recorder, console);
            login.RunningTimeoutMs = 30;

            Print(recorder, "ENTER @");
            Thread thread = login.Start("SYSTEM");

            Assert.That(thread.Join(60_000), Is.True);
            Assert.That(console.Typed, Is.Empty);
            Assert.That(console.Told[console.Told.Count - 1], Is.EqualTo("nd100.console.autologin: SINTRAN never reported RUNNING - giving up."));
        }

        [Test]
        public void AutoLogin_StopsAfterEsc_WhenNoEnterPromptComes()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            AnsweringConsole console = new AnsweringConsole(recorder);
            console.AnswersEscape = false;
            ND100ConsoleAutoLogin login = QuickLogin(recorder, console);
            login.PromptTimeoutMs = 30;

            Print(recorder, "SINTRAN III RUNNING\r\n");
            Thread thread = login.Start("SYSTEM");

            Assert.That(thread.Join(60_000), Is.True);
            Assert.That(console.Typed, Is.EqualTo(new[] { "\x1B" }));
            Assert.That(console.Told[1], Is.EqualTo("nd100.console.autologin: no ENTER prompt after ESC - console input is not reaching SINTRAN."));
            Assert.That(console.Told[2], Is.EqualTo("console tail: SINTRAN III RUNNING<CR>\n"));
        }

        [Test]
        public void AutoLogin_StopsAfterTheUserName_WhenNoCommandPromptComes()
        {
            ND100ConsoleRecorder recorder = new ND100ConsoleRecorder();
            AnsweringConsole console = new AnsweringConsole(recorder);
            console.AnswersLogin = false;
            ND100ConsoleAutoLogin login = QuickLogin(recorder, console);
            login.PromptTimeoutMs = 30;

            Print(recorder, "SINTRAN III RUNNING\r\n");
            Thread thread = login.Start("SYSTEM");

            Assert.That(thread.Join(60_000), Is.True);
            Assert.That(console.Typed, Is.EqualTo(new[] { "\x1B", "SYSTEM\r\r" }));
            Assert.That(console.Told[1], Is.EqualTo("nd100.console.autologin: no command prompt after logging in as SYSTEM."));
        }

        // A clock that stands where it is put; its local time is UTC.
        private sealed class FixedClock : TimeProvider
        {
            public FixedClock(DateTimeOffset now) => Now = now;

            public DateTimeOffset Now { get; set; }

            public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
