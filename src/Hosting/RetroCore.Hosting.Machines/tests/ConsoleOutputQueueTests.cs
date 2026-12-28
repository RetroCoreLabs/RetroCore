//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Hosting.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The console output queue: a write never waits for the console, the text arrives in the
    /// order it was written, and text past the limit is dropped, counted and said. A fake console
    /// that can be held (as a Windows console is while text is selected in its window) stands in
    /// for the real one.
    /// </summary>
    [TestFixture]
    public sealed class ConsoleOutputQueueTests
    {
        // ── Tests ──

        /// <summary>
        /// While the console is held, a write and a flush on another thread return at once; the
        /// text arrives when the console is let go. Fails when the writer writes to the console on
        /// the caller's thread.
        /// </summary>
        [Test]
        public void AWrite_ReturnsWhileTheConsoleIsHeld_AndTheTextArrivesAfterwards()
        {
            HeldConsole console = new HeldConsole("out", new StringBuilder());
            ConsoleOutputQueue queue = new ConsoleOutputQueue();
            TextWriter writer = queue.WriterFor(console);
            console.Hold();

            Thread caller = new Thread(() =>
            {
                writer.Write("first ");
                writer.WriteLine("second");
                writer.Write('!');
                writer.Flush();
            });
            caller.Start();
            bool returned = caller.Join(5000);

            Assert.That(returned, Is.True, "the writing thread waited for the held console");
            Assert.That(queue.Drain(200), Is.False, "the console is held, so the text cannot have been written yet");
            Assert.That(console.Log.ToString(), Is.EqualTo(string.Empty));

            console.LetGo();
            Assert.That(queue.Drain(5000), Is.True);
            // The queue's thread may have taken the first write alone before the others came, so
            // the number of writes to the console varies; the text and its order do not.
            string arrived = console.Log.ToString().Replace("out:", string.Empty, StringComparison.Ordinal).Replace("|", string.Empty, StringComparison.Ordinal);
            Assert.That(arrived, Is.EqualTo("first second" + Environment.NewLine + "!"));
        }

        /// <summary>
        /// Text written to standard output and standard error through one queue reaches the console
        /// in the order it was written.
        /// </summary>
        [Test]
        public void TwoTargets_KeepTheOrderTheTextWasWrittenIn()
        {
            StringBuilder log = new StringBuilder();
            HeldConsole output = new HeldConsole("out", log);
            HeldConsole error = new HeldConsole("err", log);
            ConsoleOutputQueue queue = new ConsoleOutputQueue();
            TextWriter outWriter = queue.WriterFor(output);
            TextWriter errorWriter = queue.WriterFor(error);
            output.Hold();

            outWriter.Write("a");
            // The queue's thread is now stuck with "a", so the rest waits together: "c" and "d" become one write.
            Assert.That(output.WaitUntilHeldInsideAWrite(5000), Is.True);
            errorWriter.Write("b");
            outWriter.Write("c");
            outWriter.Write("d");
            errorWriter.Write("e");
            output.LetGo();

            Assert.That(queue.Drain(5000), Is.True);
            Assert.That(log.ToString(), Is.EqualTo("out:a|err:b|out:cd|err:e|"));
        }

        /// <summary>
        /// Past the limit the text is dropped and counted, the writer still returns, and a line on
        /// the console says how much was dropped once it takes text again.
        /// </summary>
        [Test]
        public void PastTheLimit_TextIsDroppedCountedAndSaid()
        {
            HeldConsole console = new HeldConsole("out", new StringBuilder());
            ConsoleOutputQueue queue = new ConsoleOutputQueue();
            TextWriter writer = queue.WriterFor(console);
            console.Hold();

            // The first write is taken by the queue's thread, which is then held inside the
            // console; everything after it waits in the queue.
            writer.Write("x");
            Assert.That(console.WaitUntilHeldInsideAWrite(5000), Is.True);
            string block = new string('y', ConsoleOutputQueue.HeldLimit / 4);
            for (int i = 0; i < 4; i++) writer.Write(block);
            writer.Write("zzzzz");

            Assert.That(queue.DroppedCharacters, Is.EqualTo(5));

            console.LetGo();
            Assert.That(queue.Drain(20000), Is.True);
            string written = console.Log.ToString();
            Assert.That(written, Does.Contain("5 characters of output were dropped"));
            Assert.That(written, Does.Not.Contain("zzzzz"));
        }

        // ── Nested types ──

        /// <summary>
        /// A console that can be held: while held, a write waits inside it, as a write to a Windows
        /// console does while text is selected in its window. Each write is logged as "name:text|".
        /// </summary>
        private sealed class HeldConsole : TextWriter
        {
            private readonly string _name;
            private readonly ManualResetEventSlim _free = new ManualResetEventSlim(true);
            private readonly ManualResetEventSlim _insideAWrite = new ManualResetEventSlim(false);

            public HeldConsole(string name, StringBuilder log)
            {
                _name = name;
                Log = log;
            }

            public StringBuilder Log { get; }

            public override Encoding Encoding => Encoding.UTF8;

            public void Hold()
            {
                _free.Reset();
            }

            public void LetGo()
            {
                _free.Set();
            }

            public bool WaitUntilHeldInsideAWrite(int milliseconds)
            {
                return _insideAWrite.Wait(milliseconds);
            }

            public override void Write(StringBuilder? value)
            {
                _insideAWrite.Set();
                _free.Wait();
                lock (Log)
                {
                    Log.Append(_name).Append(':').Append(value).Append('|');
                }
            }

            public override void Write(string? value)
            {
                _insideAWrite.Set();
                _free.Wait();
                lock (Log)
                {
                    Log.Append(_name).Append(':').Append(value).Append('|');
                }
            }

            public override void Write(char value)
            {
                Write(value.ToString());
            }
        }
    }
}
