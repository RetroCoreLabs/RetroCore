//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Threading;
using RetroCore.Common;

namespace RetroCore.Logging.Nats
{
    /// <summary>
    /// Sends emulator log lines to a NATS server: the receiver for the logger's Nats destination.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="WriteLine"/> runs on the thread that logged, usually the emulation thread, so it
    /// only puts the line in a fixed-size queue and returns. A background thread takes lines off
    /// the queue and publishes them. A slow or missing server therefore never slows the machine
    /// down.
    /// </para>
    /// <para>
    /// When the queue is full the oldest line is dropped to make room, and lines that could not be
    /// published (no server, connection lost) are dropped too. Every dropped line is counted in
    /// <see cref="Dropped"/>, so a log reader can tell that lines are missing. While the server
    /// cannot be reached the thread tries to connect again every <see cref="RetryDelayMilliseconds"/>.
    /// </para>
    /// <para>
    /// The legacy logger published each line itself and waited for the network, which stalled the
    /// emulated machine on every line; the queue replaces that (Ronny's choice, 2026-11-02: drop
    /// and count rather than slow the machine).
    /// </para>
    /// </remarks>
    public sealed class NatsLogSink : Logger.ILogLineSink, IDisposable
    {
        /// <summary>
        /// The server used when none is given, as in the legacy logger.
        /// </summary>
        public const string DefaultServer = "nats://localhost:4222";

        /// <summary>
        /// The topic used when none is given, as in the legacy logger.
        /// </summary>
        public const string DefaultSubject = "LOG";

        /// <summary>
        /// How many lines the queue holds before the oldest is dropped.
        /// </summary>
        public const int DefaultCapacity = 8192;

        /// <summary>
        /// How long the sender waits before trying to connect again after a failure.
        /// </summary>
        public const int RetryDelayMilliseconds = 2000;

        private readonly object _gate = new object();
        private readonly string[] _queue;
        private readonly INatsLinePublisher _publisher;
        private readonly Thread _thread;

        private int _head;
        private int _count;
        private bool _stopping;
        private bool _connected;
        private long _sent;
        private long _dropped;
        private string? _lastError;

        /// <summary>
        /// Create a sink that publishes to a NATS server.
        /// </summary>
        /// <param name="server">
        /// The server URL, for example <c>nats://localhost:4222</c>.
        /// </param>
        /// <param name="subject">
        /// The topic each line is published on.
        /// </param>
        /// <param name="capacity">
        /// How many lines the queue holds.
        /// </param>
        public NatsLogSink(string server, string subject, int capacity = DefaultCapacity)
            : this(new NatsClientPublisher(server), server, subject, capacity, RetryDelayMilliseconds)
        {
        }

        /// <summary>
        /// Create a sink on a given publisher; tests pass one that needs no server.
        /// </summary>
        /// <param name="publisher">
        /// What connects and publishes.
        /// </param>
        /// <param name="server">
        /// The server URL, for display.
        /// </param>
        /// <param name="subject">
        /// The topic each line is published on.
        /// </param>
        /// <param name="capacity">
        /// How many lines the queue holds.
        /// </param>
        /// <param name="retryDelayMilliseconds">
        /// How long to wait before connecting again after a failure.
        /// </param>
        internal NatsLogSink(INatsLinePublisher publisher, string server, string subject, int capacity, int retryDelayMilliseconds)
        {
            if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("A NATS topic is needed.", nameof(subject));
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), "The queue must hold at least one line.");

            _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
            Server = server;
            Subject = subject;
            RetryDelay = retryDelayMilliseconds;
            _queue = new string[capacity];

            _thread = new Thread(SendLoop)
            {
                IsBackground = true,
                Name = "NATS log sender",
            };
            _thread.Start();
        }

        /// <summary>
        /// Gets the server URL lines are sent to.
        /// </summary>
        public string Server { get; }

        /// <summary>
        /// Gets the topic lines are published on.
        /// </summary>
        public string Subject { get; }

        /// <summary>
        /// Gets how many lines were published.
        /// </summary>
        public long Sent
        {
            get { return Interlocked.Read(ref _sent); }
        }

        /// <summary>
        /// Gets how many lines were dropped: the queue was full, or the server could not be reached.
        /// </summary>
        public long Dropped
        {
            get { return Interlocked.Read(ref _dropped); }
        }

        /// <summary>
        /// Gets a value indicating whether the sender is connected to the server.
        /// </summary>
        public bool IsConnected
        {
            get { lock (_gate) { return _connected; } }
        }

        /// <summary>
        /// Gets the last connect or publish error, or null when there has been none.
        /// </summary>
        public string? LastError
        {
            get { lock (_gate) { return _lastError; } }
        }

        /// <summary>
        /// Gets how many lines are waiting to be sent.
        /// </summary>
        public int Pending
        {
            get { lock (_gate) { return _count; } }
        }

        private int RetryDelay { get; }

        /// <summary>
        /// Create a sink and make it the logger's Nats receiver.
        /// </summary>
        /// <param name="server">
        /// The server URL, or null or empty for <see cref="DefaultServer"/>.
        /// </param>
        /// <param name="subject">
        /// The topic, or null or empty for <see cref="DefaultSubject"/>.
        /// </param>
        /// <returns>
        /// The new sink. The one it replaces, if any, is disposed.
        /// </returns>
        public static NatsLogSink Install(string? server, string? subject)
        {
            NatsLogSink sink = new NatsLogSink(
                string.IsNullOrWhiteSpace(server) ? DefaultServer : server!,
                string.IsNullOrWhiteSpace(subject) ? DefaultSubject : subject!);

            Logger.ILogLineSink? previous = Logger.GetNatsSink();
            Logger.SetNatsSink(sink);
            if (previous is IDisposable old) old.Dispose();
            return sink;
        }

        /// <summary>
        /// Make the logger's Nats receiver match the settings: start a sink, keep the running one
        /// when server and topic are unchanged, or stop it.
        /// </summary>
        /// <param name="on">
        /// True when lines should go to NATS.
        /// </param>
        /// <param name="server">
        /// The server URL, or null or empty for <see cref="DefaultServer"/>.
        /// </param>
        /// <param name="subject">
        /// The topic, or null or empty for <see cref="DefaultSubject"/>.
        /// </param>
        /// <returns>
        /// The running sink, or null when <paramref name="on"/> is false.
        /// </returns>
        public static NatsLogSink? Configure(bool on, string? server, string? subject)
        {
            NatsLogSink? current = Logger.GetNatsSink() as NatsLogSink;
            if (!on)
            {
                current?.Dispose();
                return null;
            }

            string wantServer = string.IsNullOrWhiteSpace(server) ? DefaultServer : server!;
            string wantSubject = string.IsNullOrWhiteSpace(subject) ? DefaultSubject : subject!;
            if (current != null && current.Server == wantServer && current.Subject == wantSubject) return current;

            return Install(wantServer, wantSubject);
        }

        /// <summary>
        /// Queue one line for sending. Returns at once.
        /// </summary>
        /// <param name="level">
        /// The line's level.
        /// </param>
        /// <param name="text">
        /// The line.
        /// </param>
        public void WriteLine(Logger.LogLevel level, string text)
        {
            lock (_gate)
            {
                if (_stopping) return;

                int tail = (_head + _count) % _queue.Length;
                if (_count == _queue.Length)
                {
                    // Full: the oldest line makes room for the newest.
                    _head = (_head + 1) % _queue.Length;
                    _count--;
                    Interlocked.Increment(ref _dropped);
                }

                _queue[tail] = text;
                _count++;
                Monitor.Pulse(_gate);
            }
        }

        /// <summary>
        /// Send what is still queued, then stop the sender and close the connection.
        /// </summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_stopping) return;
                _stopping = true;
                Monitor.PulseAll(_gate);
            }

            // The queue is sent before the thread ends; a server that does not answer cannot hold
            // the host's shutdown longer than this.
            _thread.Join(5000);
            _publisher.Dispose();

            if (ReferenceEquals(Logger.GetNatsSink(), this)) Logger.SetNatsSink(null);
        }

        /// <summary>
        /// The sender thread: take lines off the queue and publish them.
        /// </summary>
        private void SendLoop()
        {
            while (true)
            {
                string line;
                lock (_gate)
                {
                    while (_count == 0 && !_stopping) Monitor.Wait(_gate);
                    if (_count == 0) return;

                    line = _queue[_head];
                    _queue[_head] = null!;
                    _head = (_head + 1) % _queue.Length;
                    _count--;
                }

                if (!EnsureConnected())
                {
                    Interlocked.Increment(ref _dropped);
                    lock (_gate)
                    {
                        if (_stopping)
                        {
                            // Shutting down with no server: everything left is lost.
                            Interlocked.Add(ref _dropped, _count);
                            _count = 0;
                            return;
                        }
                        Monitor.Wait(_gate, RetryDelay);
                    }
                    continue;
                }

                try
                {
                    _publisher.Publish(Subject, Encoding.UTF8.GetBytes(line));
                    Interlocked.Increment(ref _sent);
                }
                catch (Exception ex)
                {
                    Interlocked.Increment(ref _dropped);
                    lock (_gate)
                    {
                        _connected = false;
                        _lastError = "Publish to " + Server + " failed: " + ex.Message;
                    }
                    _publisher.Disconnect();
                }
            }
        }

        /// <summary>
        /// Connect when not connected.
        /// </summary>
        /// <returns>
        /// True when connected.
        /// </returns>
        private bool EnsureConnected()
        {
            lock (_gate)
            {
                if (_connected) return true;
            }

            try
            {
                _publisher.Connect();
                lock (_gate)
                {
                    _connected = true;
                    _lastError = null;
                }
                return true;
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _lastError = "Cannot connect to " + Server + ": " + ex.Message;
                }
                return false;
            }
        }
    }
}
