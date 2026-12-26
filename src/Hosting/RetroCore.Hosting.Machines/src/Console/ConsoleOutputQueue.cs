//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Writes the program's console output on a thread of its own, so no other thread ever waits
    /// for the console.
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> A write to a Windows console can stand still for as long as the user
    /// likes: while text is selected in the console window (one mouse click starts a selection when
    /// the window's QuickEdit setting is on, which is the Windows default), Windows holds every
    /// write to that console until the selection ends (Enter, Escape or a right click). Whichever
    /// thread wrote is stuck inside the write for that time.</para>
    /// <para>Measured 2026-12-10 on retrocore-cli started with no window: with a selection in its
    /// console window the main thread sat in <c>WindowsConsoleStream.Write</c> under
    /// <c>TextConsoleSession.Pump</c>, so the machine's screen and the command line stood still.
    /// The log (<c>Logger.Log</c> with the console as a destination) writes from the machine thread
    /// in the same way, and that thread holds the engine's lock while it runs the machine, so every
    /// thread that then needs the machine waits too.</para>
    /// <para><b>How.</b> A writer made by <see cref="WriterFor"/> only adds its text to a list and
    /// returns. One background thread takes the list and writes it to the real console, in the
    /// order it was written, standard output and standard error together. Only that thread can be
    /// held by the console.</para>
    /// <para><b>The limit.</b> While the console is held the text waits in memory, up to
    /// <see cref="HeldLimit"/> characters. Text written past that is dropped and counted, and a
    /// line says how much when the console takes text again (the same rule as the machine output
    /// held while the command line is open, <see cref="TextConsoleSession.HeldOutputLimit"/>).</para>
    /// </remarks>
    public sealed class ConsoleOutputQueue
    {
        // ── Fields ──

        private readonly object _gate = new object();
        private List<Part> _waiting = new List<Part>();
        private List<Part> _beingWritten = new List<Part>();
        private readonly Thread _thread;
        private int _waitingCharacters;
        private long _dropped;
        private long _droppedTotal;
        private TextWriter? _droppedTarget;
        private bool _writing;

        // ── Constants ──

        /// <summary>
        /// The most characters held while the console takes none; more is dropped and counted.
        /// </summary>
        public const int HeldLimit = 4 * 1024 * 1024;

        /// <summary>
        /// How long the program waits at its end for the console to take the last text, in milliseconds.
        /// </summary>
        public const int EndWaitMilliseconds = 2000;

        // ── Constructors ──

        /// <summary>
        /// Makes the queue and starts its writer thread (a background thread: it never keeps the
        /// program alive).
        /// </summary>
        public ConsoleOutputQueue()
        {
            _thread = new Thread(WriteLoop)
            {
                IsBackground = true,
                Name = "console output",
            };
            _thread.Start();
        }

        // ── Properties ──

        /// <summary>
        /// Gets how many characters were dropped in all because the console took none for too long.
        /// </summary>
        public long DroppedCharacters
        {
            get { lock (_gate) { return _droppedTotal; } }
        }

        // ── Public methods ──

        /// <summary>
        /// Puts the program's standard output and standard error behind one queue, so
        /// <c>Console.Write</c>, <c>Console.Error.Write</c> and everything built on them (the log,
        /// the text console) return at once on every thread. At the program's end the queue is
        /// given <see cref="EndWaitMilliseconds"/> to write what is left.
        /// </summary>
        /// <returns>
        /// The queue.
        /// </returns>
        public static ConsoleOutputQueue InstallOnConsole()
        {
            ConsoleOutputQueue queue = new ConsoleOutputQueue();
            TextWriter realOut = System.Console.Out;
            TextWriter realError = System.Console.Error;
            System.Console.SetOut(queue.WriterFor(realOut));
            System.Console.SetError(queue.WriterFor(realError));
            AppDomain.CurrentDomain.ProcessExit += (sender, e) => queue.Drain(EndWaitMilliseconds);
            return queue;
        }

        /// <summary>
        /// Makes a writer whose text is written to <paramref name="target"/> by the queue's thread.
        /// Writers of one queue keep the order in which their text was written, across targets.
        /// </summary>
        /// <param name="target">
        /// The real writer (the console's standard output or standard error).
        /// </param>
        /// <returns>
        /// The writer; its writes and its Flush never wait for <paramref name="target"/>.
        /// </returns>
        public TextWriter WriterFor(TextWriter target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            return new QueuedWriter(this, target);
        }

        /// <summary>
        /// Waits until everything written so far has reached its target, or the time is up.
        /// </summary>
        /// <param name="timeoutMilliseconds">
        /// The longest wait.
        /// </param>
        /// <returns>
        /// True when nothing is left to write; false when the time ran out (the console is held).
        /// </returns>
        public bool Drain(int timeoutMilliseconds)
        {
            long end = Environment.TickCount64 + timeoutMilliseconds;
            lock (_gate)
            {
                while (_waiting.Count > 0 || _writing)
                {
                    long left = end - Environment.TickCount64;
                    if (left <= 0) return false;
                    Monitor.Wait(_gate, (int)left);
                }
                return true;
            }
        }

        // ── Private methods ──

        private void Add(TextWriter target, ReadOnlySpan<char> text)
        {
            if (text.Length == 0) return;
            lock (_gate)
            {
                if (_waitingCharacters + (long)text.Length > HeldLimit)
                {
                    // The console takes nothing and the limit is reached: dropped and counted, said
                    // on the console when it takes text again (WriteLoop).
                    _dropped += text.Length;
                    _droppedTotal += text.Length;
                    _droppedTarget = target;
                    return;
                }

                Part? last = _waiting.Count > 0 ? _waiting[_waiting.Count - 1] : null;
                if (last == null || !ReferenceEquals(last.Target, target))
                {
                    last = new Part(target);
                    _waiting.Add(last);
                }
                last.Text.Append(text);
                _waitingCharacters += text.Length;
                Monitor.PulseAll(_gate);
            }
        }

        private void WriteLoop()
        {
            while (true)
            {
                List<Part> batch;
                long dropped;
                TextWriter? droppedTarget;
                lock (_gate)
                {
                    _writing = false;
                    Monitor.PulseAll(_gate);   // a Drain waiting for the last batch
                    while (_waiting.Count == 0)
                    {
                        Monitor.Wait(_gate);
                    }
                    batch = _waiting;
                    _waiting = _beingWritten;
                    _beingWritten = batch;
                    _waitingCharacters = 0;
                    _writing = true;
                    dropped = _dropped;
                    droppedTarget = _droppedTarget;
                    _dropped = 0;
                    _droppedTarget = null;
                }

                // Outside the lock: this is the write the console can hold, and only this thread
                // is held by it.
                for (int i = 0; i < batch.Count; i++)
                {
                    Part part = batch[i];
                    part.Target.Write(part.Text);
                    part.Target.Flush();
                }
                if (dropped > 0 && droppedTarget != null)
                {
                    droppedTarget.Write("\r\n[console] " + dropped
                        + " characters of output were dropped: the console took no text for too long"
                        + " (text selected in its window holds it; Enter or Escape lets it go).\r\n");
                    droppedTarget.Flush();
                }
                batch.Clear();
            }
        }

        // ── Nested types ──

        /// <summary>
        /// A run of text for one target.
        /// </summary>
        private sealed class Part
        {
            public readonly TextWriter Target;
            public readonly StringBuilder Text = new StringBuilder();

            public Part(TextWriter target)
            {
                Target = target;
            }
        }

        /// <summary>
        /// The writer handed out by <see cref="WriterFor"/>: every write only queues.
        /// </summary>
        private sealed class QueuedWriter : TextWriter
        {
            private readonly ConsoleOutputQueue _queue;
            private readonly TextWriter _target;

            public QueuedWriter(ConsoleOutputQueue queue, TextWriter target)
                : base(target.FormatProvider)
            {
                _queue = queue;
                _target = target;
            }

            public override Encoding Encoding => _target.Encoding;

            public override void Write(char value)
            {
                _queue.Add(_target, new ReadOnlySpan<char>(in value));
            }

            public override void Write(char[] buffer, int index, int count)
            {
                _queue.Add(_target, new ReadOnlySpan<char>(buffer, index, count));
            }

            public override void Write(ReadOnlySpan<char> buffer)
            {
                _queue.Add(_target, buffer);
            }

            public override void Write(string? value)
            {
                if (value != null) _queue.Add(_target, value.AsSpan());
            }

            public override void Flush()
            {
                // Nothing to do, and nothing to wait for: the queue's thread flushes the target
                // after each batch. Waiting here would bring back the wait this class removes.
            }
        }
    }
}
