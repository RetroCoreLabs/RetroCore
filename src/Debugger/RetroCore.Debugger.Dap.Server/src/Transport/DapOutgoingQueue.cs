//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Messages;

namespace RetroCore.Debugger.Dap.Server.Transport
{
    /// <summary>
    /// Writes one message to the client.
    /// </summary>
    /// <param name="message">
    /// The message.
    /// </param>
    internal delegate void DapMessageSender(DapMessage message);

    /// <summary>
    /// The messages waiting to go to one client, in order, and the thread that writes them. The
    /// machine's thread puts a message here and goes on; it does not wait for the network.
    /// </summary>
    /// <remarks>
    /// <para>Answers and events always go in: there are never more of them than a client asked for.
    /// Lines of text (a trace, a log) have no such limit. When too many messages wait, the one that
    /// brings a line waits too, so a client that reads gets every line.</para>
    /// <para>A client that does not read at all would hold the machine that way. When nothing has gone
    /// out for <see cref="StalledMs"/>, lines are left out until the client has read what waits, and
    /// one line then says how many.</para>
    /// </remarks>
    internal sealed class DapOutgoingQueue
    {
        /// <summary>How many messages may wait before a line of text has to wait as well.</summary>
        internal const int MaxWaiting = 1024;

        /// <summary>How long nothing may go out before the client counts as not reading.</summary>
        internal const int StalledMs = 1000;

        // How long the last messages may take when the connection is closed.
        private const int LastMessagesMs = 250;

        private readonly Queue<DapMessage> _waiting = new Queue<DapMessage>();
        private readonly object _lock = new object();
        private readonly DapMessageSender _send;
        private readonly Thread _writer;
        private bool _closed;
        private bool _stalled;
        private long _taken;
        private long _leftOut;
        private int _leftOutSeq;

        /// <summary>
        /// Starts the writing thread.
        /// </summary>
        /// <param name="send">
        /// Writes one message; an exception from it means the client is gone.
        /// </param>
        /// <param name="threadName">
        /// The name of the thread.
        /// </param>
        public DapOutgoingQueue(DapMessageSender send, string threadName)
        {
            _send = send;
            _writer = new Thread(WriteLoop) { IsBackground = true, Name = threadName };
            _writer.Start();
        }

        /// <summary>
        /// Puts a message at the end of the queue.
        /// </summary>
        /// <param name="message">
        /// The message.
        /// </param>
        public void Add(DapMessage message)
        {
            lock (_lock)
            {
                if (message is DapEvent evt && evt.Event == DapEventNames.Output && !WaitForRoom())
                {
                    _leftOut++;
                    _leftOutSeq = evt.Seq;
                    return;
                }
                if (_closed) return;
                _waiting.Enqueue(message);
                Monitor.PulseAll(_lock);
            }
        }

        /// <summary>
        /// Takes no more messages and gives those that wait a moment to go out. The caller then closes
        /// the connection, which ends a write that hangs.
        /// </summary>
        public void Close()
        {
            lock (_lock)
            {
                _closed = true;
                Monitor.PulseAll(_lock);
            }
            if (Thread.CurrentThread != _writer) _writer.Join(LastMessagesMs);
        }

        // False when the line must be left out. The lock is held.
        private bool WaitForRoom()
        {
            while (_waiting.Count >= MaxWaiting && !_closed)
            {
                if (_stalled) return false;
                long before = _taken;
                if (!Monitor.Wait(_lock, StalledMs) && _taken == before)
                {
                    _stalled = true;
                    return false;
                }
            }
            // After a stall the lines start again when the client has caught up, not one by one.
            return !_stalled;
        }

        private void WriteLoop()
        {
            while (true)
            {
                DapMessage message;
                lock (_lock)
                {
                    while (_waiting.Count == 0)
                    {
                        if (_closed) return;
                        Monitor.Wait(_lock);
                    }
                    message = _waiting.Dequeue();
                    _taken++;
                    if (_stalled && _waiting.Count == 0) TellLeftOut();
                    Monitor.PulseAll(_lock);
                }

                try
                {
                    _send(message);
                }
                catch
                {
                    // The client is gone; the reader of the connection notices and closes it.
                    lock (_lock)
                    {
                        _closed = true;
                        _waiting.Clear();
                        Monitor.PulseAll(_lock);
                    }
                    return;
                }
            }
        }

        // The client reads again. The lock is held.
        private void TellLeftOut()
        {
            _stalled = false;
            if (_leftOut == 0) return;
            _waiting.Enqueue(new DapEvent
            {
                Seq = _leftOutSeq,
                Event = DapEventNames.Output,
                Body = new OutputEventBody
                {
                    Category = DapOutputCategory.Console,
                    Output = "(" + _leftOut + " lines left out: they were not read in time)\n",
                },
            });
            _leftOut = 0;
        }
    }
}
