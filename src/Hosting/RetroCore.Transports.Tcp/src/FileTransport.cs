//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Desktop-only — excluded from the net10.0-browser build (no host file system in the browser).
#if !BROWSER
using System;
using System.IO;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// Concrete <see cref="IConsoleTransport"/> that bridges a host FILE to a machine
    /// character device — the byte source/sink behind <c>console.attach &lt;dev&gt; file:PATH</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Read</b> (the default, and the cassette-LOAD path): a background thread streams
    /// the file's bytes into the device's RX via <see cref="IMachineConsole.TryWriteByte"/>,
    /// honouring back-pressure (it retries when the device's input ring is full), so a consumer
    /// that drains slowly — e.g. a tape codec playing at tape speed — paces the feed. The thread
    /// ends at end-of-file; the transport stays <see cref="ConsoleTransportState.Open"/> (the
    /// bytes already delivered keep playing out).</para>
    /// <para><b>Write</b> (e.g. a cassette SAVE): every byte the device emits
    /// (<see cref="IMachineConsole.OnByteOutput"/>) is appended to the file.</para>
    /// <para>The transport is format-agnostic — it moves raw bytes. Any decoding/encoding
    /// (e.g. <c>.tap</c> pulse generation) lives OUTSIDE, in the device's codec.</para>
    /// </remarks>
    public sealed class FileTransport : IConsoleTransport
    {
        private readonly string _path;
        private readonly bool _write;

        private IMachineConsole? _console;
        private ConsoleTransportState _state;
        private Thread? _readerThread;
        private byte[] _data = Array.Empty<byte>();
        private FileStream? _writeStream;
        private volatile bool _shutdown;

        /// <summary>Create a file transport.</summary>
        /// <param name="path">Absolute or relative path to the file. For read it must exist when <see cref="Attach"/> runs.</param>
        /// <param name="write">
        /// <c>false</c> (default) streams the file's bytes INTO the device (LOAD);
        /// <c>true</c> appends the device's emitted bytes to the file (SAVE).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is null/empty.</exception>
        public FileTransport(string path, bool write = false)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("File path is empty.", nameof(path));
            _path = path;
            _write = write;
            _state = ConsoleTransportState.Idle;
        }

        /// <inheritdoc />
        public string Name => (_write ? "file-write:" : "file:") + _path;

        /// <inheritdoc />
        public ConsoleTransportState State => _state;

        /// <inheritdoc />
        public event ConsoleTransportStateChanged? OnStateChanged;

        /// <inheritdoc />
        public void Attach(IMachineConsole console)
        {
            if (console == null) throw new ArgumentNullException(nameof(console));
            if (ReferenceEquals(console, _console)) return;
            if (_console != null) Detach();

            _console = console;
            _shutdown = false;
            TransitionTo(ConsoleTransportState.Opening, string.Empty);

            try
            {
                if (_write)
                {
                    _writeStream = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read);
                    _console.OnByteOutput += OnByteOutputHandler;
                }
                else
                {
                    // Read here, not in the thread: a file that is missing or cannot be read then
                    // fails the attach itself, and the state is never Open for it.
                    _data = File.ReadAllBytes(_path);
                    _readerThread = new Thread(ReaderLoop) { IsBackground = true, Name = "FileTransport.Reader" };
                    _readerThread.Start();
                }
            }
            catch (Exception ex)
            {
                _console = null;
                TransitionTo(ConsoleTransportState.Failed, ex.Message);
                return;
            }

            TransitionTo(ConsoleTransportState.Open, string.Empty);
        }

        /// <inheritdoc />
        public void Detach()
        {
            if (_console == null) return;
            _shutdown = true;
            if (_write)
            {
                _console.OnByteOutput -= OnByteOutputHandler;
                try { _writeStream?.Flush(); _writeStream?.Dispose(); } catch { /* closing must not throw */ }
                _writeStream = null;
            }
            _console = null;
            _readerThread = null;   // the reader thread exits on _shutdown / EOF
            TransitionTo(ConsoleTransportState.Closed, string.Empty);
        }

        private void OnByteOutputHandler(byte b)
        {
            try { _writeStream?.WriteByte(b); }
            catch { /* a write fault must not crash the emulation thread */ }
        }

        private void ReaderLoop()
        {
            byte[] data = _data;

            // Stream the file in, honouring the device's back-pressure: when the RX ring is
            // full, the consumer (e.g. a tape codec) hasn't drained yet — wait and retry.
            for (int i = 0; i < data.Length && !_shutdown;)
            {
                IMachineConsole? port = _console;
                if (port == null) break;
                if (port.TryWriteByte(data[i]))
                {
                    i++;
                }
                else
                {
                    Thread.Sleep(1);   // ring full — let the consumer drain
                }
            }
        }

        private void TransitionTo(ConsoleTransportState next, string reason)
        {
            if (_state == next) return;
            _state = next;
            OnStateChanged?.Invoke(next, reason);
        }
    }
}
#endif
