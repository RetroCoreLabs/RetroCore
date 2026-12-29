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
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100
{
    /// <summary>
    /// Keeps what the ND-100's operator console has printed: the last part of it in memory, for
    /// <c>console tail</c> and <c>console wait</c>, and, when asked, all of it in a text file
    /// with the host's time in front of every line.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the console log stamps host time</b></para>
    /// The console is where SINTRAN and its subsystems report errors. Those lines carry the ND's
    /// own clock, and on an emulated machine that clock does not follow the host's (measured
    /// 2026-09-27 on a TCP pack: the ND clock moved 1 min 46 s while the host moved 3 min 32 s).
    /// So an ND time cannot be matched against anything done from the host. The host stamp can.
    ///
    /// <para><b>Parity</b></para>
    /// SINTRAN sends 7-bit text with EVEN PARITY in bit 7. The bit is taken off before a
    /// character is kept, or every match against ordinary text fails for reasons that cannot be
    /// seen in a printout.
    /// </remarks>
    public sealed class ND100ConsoleRecorder : IDisposable
    {
        /// <summary>How many of the last printed characters are kept in memory.</summary>
        public const int TailCapacity = 64 * 1024;

        private readonly object _lock = new object();
        private readonly TimeProvider _clock;

        // The kept characters are _kept[_start .. _start + _length). The array is twice the
        // capacity, so a full buffer is moved to the front once per TailCapacity characters and
        // not once per character.
        private readonly char[] _kept = new char[TailCapacity * 2];
        private int _start;
        private int _length;

        // The console log file, or null when off.
        private StreamWriter? _log;
        private string? _logPath;

        // True when the next character written to the log starts a new line, so it gets a stamp.
        private bool _logAtLineStart = true;

        // The connection manager the recorder listens to. A reference, not a flag: after the
        // machine gets another connection manager the recorder must move to the new one.
        private ConnectionManager? _listeningTo;

        /// <summary>Makes a recorder that stamps its log lines with the host's clock.</summary>
        public ND100ConsoleRecorder()
            : this(TimeProvider.System)
        {
        }

        /// <summary>Makes a recorder that stamps its log lines with the given clock.</summary>
        /// <param name="clock">The clock for the time in front of each log line.</param>
        public ND100ConsoleRecorder(TimeProvider clock)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        /// <summary>The full path of the console log file, or null when the log is off.</summary>
        public string? LogPath
        {
            get
            {
                lock (_lock)
                {
                    return _logPath;
                }
            }
        }

        /// <summary>Starts listening to the active console of a connection manager.</summary>
        /// <param name="connections">The machine's connection manager.</param>
        /// <remarks>
        /// Listening starts at the first console command and not when the machine is made, so a
        /// machine that never uses these commands is not touched by them.
        /// </remarks>
        public void ListenTo(ConnectionManager connections)
        {
            ArgumentNullException.ThrowIfNull(connections);
            lock (_lock)
            {
                if (ReferenceEquals(connections, _listeningTo)) return;
                if (_listeningTo != null) _listeningTo.OnActiveConsoleOutput -= Record;
                connections.OnActiveConsoleOutput += Record;
                _listeningTo = connections;
            }
        }

        /// <summary>Takes one character the console printed.</summary>
        /// <param name="deviceId">The device that printed it; not used.</param>
        /// <param name="c">The character, with or without its parity bit.</param>
        public void Record(int deviceId, char c)
        {
            lock (_lock)
            {
                char plain = (char)(c & 0x7F);
                if (_length == TailCapacity)
                {
                    _start++;
                    _length--;
                }

                if (_start + _length == _kept.Length)
                {
                    Array.Copy(_kept, _start, _kept, 0, _length);
                    _start = 0;
                }

                _kept[_start + _length] = plain;
                _length++;

                if (_log != null)
                {
                    try
                    {
                        WriteLogChar(plain);
                    }
                    catch (IOException)
                    {
                        // A full disk or a lost network share must not stop the machine; the
                        // log stops instead. This runs on the machine's thread.
                        _log = null;
                    }
                }

                Monitor.PulseAll(_lock);
            }
        }

        /// <summary>The last characters the console printed.</summary>
        /// <param name="count">How many characters to take.</param>
        /// <returns>The text, or an empty string when nothing was printed yet.</returns>
        public string Tail(int count)
        {
            lock (_lock)
            {
                int take = Math.Min(Math.Max(count, 0), _length);
                return new string(_kept, _start + _length - take, take);
            }
        }

        /// <summary>Waits until a text shows in what the console printed, or the time is up.</summary>
        /// <param name="want">The text; upper and lower case count as the same.</param>
        /// <param name="timeoutMs">The longest time to wait, in milliseconds of host time.</param>
        /// <returns>True when the text was seen, false when the time was up.</returns>
        /// <remarks>
        /// The whole kept text is searched, also what was printed before the call. The caller
        /// must not be on the machine's thread: the machine would stand still while it waits.
        /// </remarks>
        public bool WaitForText(string want, int timeoutMs)
        {
            ArgumentNullException.ThrowIfNull(want);
            long deadline = Environment.TickCount64 + timeoutMs;
            lock (_lock)
            {
                while (true)
                {
                    ReadOnlySpan<char> kept = new ReadOnlySpan<char>(_kept, _start, _length);
                    if (kept.IndexOf(want.AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    long left = deadline - Environment.TickCount64;
                    if (left <= 0) return false;
                    Monitor.Wait(_lock, (int)Math.Min(left, int.MaxValue));
                }
            }
        }

        /// <summary>Opens the console log file and starts copying console output into it.</summary>
        /// <param name="path">The file to add to. It is made when it is not there.</param>
        /// <returns>The full path of the file.</returns>
        /// <exception cref="IOException">The file cannot be opened.</exception>
        /// <exception cref="UnauthorizedAccessException">The file may not be written.</exception>
        public string StartLog(string path)
        {
            string full = Path.GetFullPath(path);
            FileStream stream = new FileStream(full, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false));
            lock (_lock)
            {
                _log?.Dispose();
                _log = writer;
                _logPath = full;
                _logAtLineStart = true;
                // A marker line, so separate runs added to one file can be told apart.
                _log.WriteLine("[" + Stamp() + "] ---- console log started ----");
                _log.Flush();
            }

            return full;
        }

        /// <summary>Closes the console log file, if one is open.</summary>
        /// <returns>The full path of the file that was closed, or null when the log was off.</returns>
        public string? StopLog()
        {
            lock (_lock)
            {
                string? was = _logPath;
                if (_log != null)
                {
                    if (!_logAtLineStart) _log.WriteLine();
                    _log.WriteLine("[" + Stamp() + "] ---- console log stopped ----");
                    _log.Dispose();
                }

                _log = null;
                _logPath = null;
                return was;
            }
        }

        /// <summary>Stops listening and closes the log file.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                if (_listeningTo != null) _listeningTo.OnActiveConsoleOutput -= Record;
                _listeningTo = null;
            }

            StopLog();
        }

        // Writes one console character to the log file. The caller holds the lock.
        //
        // SINTRAN ends console lines with CR LF. The CR is dropped and the LF ends the line, so
        // the file reads as ordinary text. Each line starts with the host time. The file is
        // flushed at every line end, so a reader sees a message as soon as it is complete.
        private void WriteLogChar(char c)
        {
            if (c == '\r' || c == '\0' || c == '\x7F') return;
            if (_logAtLineStart)
            {
                _log!.Write("[" + Stamp() + "] ");
                _logAtLineStart = false;
            }

            if (c == '\n')
            {
                _log!.WriteLine();
                _log.Flush();
                _logAtLineStart = true;
                return;
            }

            _log!.Write(c);
        }

        private string Stamp()
        {
            return _clock.GetLocalNow().ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
