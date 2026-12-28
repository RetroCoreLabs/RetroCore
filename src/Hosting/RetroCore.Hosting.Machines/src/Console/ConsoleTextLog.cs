//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Common;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Copies what a console prints to a text file, with the host's time in front of every line.
    /// </summary>
    /// <remarks>
    /// The time is the host's and not the guest's, because the guest's clock need not follow the
    /// host's, and then its own times cannot be matched with anything done from outside.
    /// </remarks>
    internal sealed class ConsoleTextLog
    {
        private readonly IMachineConsole _console;
        private readonly IConsoleOutputActivity _output;
        private readonly TimeProvider _clock;
        private readonly StreamWriter _file;

        // Turns the console's bytes into letters; a letter of several bytes may come in pieces.
        private readonly Decoder _decoder;
        private readonly char[] _letters = new char[4];

        private bool _atLineStart = true;
        private bool _open = true;

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleTextLog"/> class and starts the copy.
        /// Call it on the machine's thread.
        /// </summary>
        /// <param name="console">The console.</param>
        /// <param name="output">The same console's output announcement.</param>
        /// <param name="path">The file to add to; made when it is not there.</param>
        /// <param name="clock">The clock for the time in front of each line.</param>
        public ConsoleTextLog(IMachineConsole console, IConsoleOutputActivity output, string path, TimeProvider clock)
        {
            _console = console;
            _output = output;
            _clock = clock;
            _decoder = console.Encoding.GetDecoder();
            FullPath = Path.GetFullPath(path);
            _file = new StreamWriter(new FileStream(FullPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false));

            // A marker line, so separate runs added to one file can be told apart.
            _file.WriteLine("[" + Stamp() + "] ---- console log started: " + console.Name + " ----");
            _file.Flush();
            _output.OnBytesEmitted += OnEmitted;
        }

        /// <summary>
        /// Gets the console's name.
        /// </summary>
        public string ConsoleName => _console.Name;

        /// <summary>
        /// Gets the file's full path.
        /// </summary>
        public string FullPath { get; }

        /// <summary>
        /// Gets a value indicating whether the log still writes; false after <see cref="Stop"/> and
        /// after a write to the file failed.
        /// </summary>
        public bool IsOpen => _open;

        /// <summary>
        /// Ends the copy and closes the file. Call it on the machine's thread.
        /// </summary>
        public void Stop()
        {
            if (!_open) return;
            _open = false;
            _output.OnBytesEmitted -= OnEmitted;
            if (!_atLineStart) _file.WriteLine();
            _file.WriteLine("[" + Stamp() + "] ---- console log stopped ----");
            _file.Dispose();
        }

        private void OnEmitted(ReadOnlySpan<byte> data)
        {
            try
            {
                ConsoleLineFormat line = ConsoleLineFormats.Of(_console);
                Span<byte> one = stackalloc byte[1];
                for (int i = 0; i < data.Length; i++)
                {
                    one[0] = line.ToTerminal(data[i]);
                    int count = _decoder.GetChars(one, _letters, flush: false);
                    for (int c = 0; c < count; c++) Write(_letters[c]);
                }
            }
            catch (IOException ex)
            {
                // A full disk or a lost network share must not stop the machine; the log stops, and says so.
                _open = false;
                _output.OnBytesEmitted -= OnEmitted;
                Logger.Log($"[ConsoleLog] Writing to {FullPath} failed, the log of '{ConsoleName}' is off: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        // The CR of a CR LF line end is dropped and the LF ends the line, so the file reads as ordinary
        // text. Written out at every line end, so a reader sees a message as soon as it is complete.
        private void Write(char c)
        {
            if (c == '\r' || c == '\0' || c == '\x7F') return;
            if (_atLineStart)
            {
                _file.Write("[" + Stamp() + "] ");
                _atLineStart = false;
            }
            if (c == '\n')
            {
                _file.WriteLine();
                _file.Flush();
                _atLineStart = true;
                return;
            }
            _file.Write(c);
        }

        private string Stamp()
        {
            return _clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        }
    }
}
