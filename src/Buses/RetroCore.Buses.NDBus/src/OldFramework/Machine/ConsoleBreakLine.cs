//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

namespace RetroCore.Buses.NDBus.OldFramework.Machine
{
    /// <summary>
    /// The Ctrl-E break on a machine's operator console when that console is published on TCP
    /// ("tcp console &lt;port&gt;").
    /// </summary>
    /// <remarks>
    /// <para>
    /// In the RetroCore window, Ctrl-E stops the emulated CPU and gives the RetroCore command console
    /// (MachineBase.CheckConsoleKeyboard). A telnet client on the console port could not do that: the
    /// byte 05 went to the guest like any other key. This class gives the TCP console the same break.
    /// </para>
    /// <para>
    /// Only the single byte 05 is caught, and only on the console connection. Every other byte passes
    /// through to the guest unchanged. After 05 the line is in command mode: the bytes typed are
    /// collected into command lines (echoed, with backspace) for the RetroCore command loop, and the
    /// command output is sent back on the same connection. The command loop is the normal one with the
    /// normal command table (see Emulated.Debugger ConsoleBreakSession); this class is only the line.
    /// </para>
    /// <para>
    /// Threads: the network is serviced from the CPU clock, or by <see cref="ReadLine"/> while the CPU is
    /// stopped. All state is guarded by one lock all the same.
    /// </para>
    /// </remarks>
    public sealed class ConsoleBreakLine
    {
        #region Fields

        /// <summary>
        /// The byte that asks for the break: Ctrl-E, the same key as in the RetroCore window.
        /// </summary>
        public const char BreakCharacter = (char)0x05;

        private readonly object _lock = new object();
        private readonly StringBuilder _currentLine = new StringBuilder();
        private readonly Queue<string> _lines = new Queue<string>();
        private readonly SendText _send;
        private bool _commandMode;
        private bool _breakPending;
        private bool _hungUp;

        #endregion

        #region Delegates

        /// <summary>
        /// Sends text back to the client on the console connection.
        /// </summary>
        /// <param name="text">
        /// The text to send.
        /// </param>
        public delegate void SendText(string text);

        /// <summary>
        /// Called when the client sends Ctrl-E (from the network service, normally inside the CPU clock).
        /// </summary>
        public delegate void BreakRequestedHandler();

        /// <summary>
        /// Services the network connection once.
        /// </summary>
        public delegate void PollHandler();

        #endregion

        #region Events

        /// <summary>
        /// Raised when Ctrl-E arrives on the console connection. The machine stops its CPU here,
        /// exactly as for Ctrl-E in the RetroCore window.
        /// </summary>
        public event BreakRequestedHandler? OnBreakRequested;

        #endregion

        #region Constructors

        /// <summary>
        /// Create the break line for one console connection.
        /// </summary>
        /// <param name="send">
        /// Sends text back to the client.
        /// </param>
        public ConsoleBreakLine(SendText send)
        {
            _send = send;
        }

        #endregion

        #region Properties

        /// <summary>
        /// True while the typed bytes go to the RetroCore command loop instead of the guest.
        /// </summary>
        public bool InCommandMode
        {
            get
            {
                lock (_lock)
                    return _commandMode;
            }
        }

        #endregion

        #region Public methods

        /// <summary>
        /// Filter bytes received from the client. Returns the bytes that go to the guest.
        /// </summary>
        /// <param name="data">
        /// The received bytes (CR LF already folded to CR by the caller).
        /// </param>
        /// <returns>
        /// The bytes for the guest; empty when everything was taken by the command line.
        /// </returns>
        public string Filter(string data)
        {
            bool raiseBreak = false;
            StringBuilder? toGuest = null;
            StringBuilder echo = new StringBuilder();

            lock (_lock)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    char c = data[i];
                    if (!_commandMode)
                    {
                        if (c == BreakCharacter)
                        {
                            _commandMode = true;
                            _breakPending = true;
                            _currentLine.Clear();
                            raiseBreak = true;
                            continue;
                        }
                        toGuest ??= new StringBuilder(data.Length);
                        toGuest.Append(c);
                        continue;
                    }

                    // Command mode: build a line.
                    if (c == '\r')
                    {
                        _lines.Enqueue(_currentLine.ToString());
                        _currentLine.Clear();
                        echo.Append("\r\n");
                    }
                    else if (c == (char)8 || c == (char)127)
                    {
                        if (_currentLine.Length > 0)
                        {
                            _currentLine.Length--;
                            echo.Append("\b \b");
                        }
                    }
                    else if (c == '\n' || c == '\0' || c == BreakCharacter)
                    {
                        // LF and NUL follow CR from telnet clients; a second Ctrl-E in command mode
                        // means nothing more than the first one.
                    }
                    else if (c >= ' ')
                    {
                        _currentLine.Append(c);
                        echo.Append(c);
                    }
                }
            }

            if (echo.Length > 0)
                _send(echo.ToString());
            if (raiseBreak)
                OnBreakRequested?.Invoke();

            return toGuest == null ? string.Empty : toGuest.ToString();
        }

        /// <summary>
        /// Take the pending break, if there is one.
        /// </summary>
        /// <returns>
        /// True when a Ctrl-E arrived that nobody has served yet.
        /// </returns>
        public bool TakeBreak()
        {
            lock (_lock)
            {
                bool was = _breakPending;
                _breakPending = false;
                return was;
            }
        }

        /// <summary>
        /// Wait for the next command line typed in command mode.
        /// </summary>
        /// <remarks>
        /// The TCP connection is only serviced from the CPU's clock, and the CPU is stopped while the
        /// command console is open, so the waiting thread services it itself through <paramref name="poll"/>.
        /// </remarks>
        /// <param name="poll">
        /// Services the network once (receive and send).
        /// </param>
        /// <returns>
        /// The line, or null when the client went away.
        /// </returns>
        public string? ReadLine(PollHandler poll)
        {
            while (true)
            {
                lock (_lock)
                {
                    if (_lines.Count > 0)
                        return _lines.Dequeue();
                    if (_hungUp)
                    {
                        _hungUp = false;
                        _commandMode = false;
                        return null;
                    }
                }
                poll();
                System.Threading.Thread.Sleep(10);
            }
        }

        /// <summary>
        /// Takes the next command line typed in command mode, without waiting.
        /// </summary>
        /// <param name="line">The line, or null when the client went away; command mode has ended then.</param>
        /// <returns>False when no line is complete yet.</returns>
        public bool TryReadLine(out string? line)
        {
            lock (_lock)
            {
                if (_lines.TryDequeue(out line)) return true;
                if (!_hungUp) return false;
                _hungUp = false;
                _commandMode = false;
                return true;
            }
        }

        /// <summary>
        /// Put the line in command mode (typed bytes go to the command loop).
        /// </summary>
        public void EnterCommandMode()
        {
            lock (_lock)
            {
                _commandMode = true;
                _currentLine.Clear();
            }
        }

        /// <summary>
        /// Leave command mode: typed bytes go to the guest again. Lines not read yet are dropped.
        /// </summary>
        public void LeaveCommandMode()
        {
            lock (_lock)
            {
                _commandMode = false;
                _currentLine.Clear();
                _lines.Clear();
            }
        }

        /// <summary>
        /// Send text to the client.
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        public void Write(string text)
        {
            _send(text);
        }

        /// <summary>
        /// The client went away. A waiting <see cref="ReadLine"/> returns null.
        /// </summary>
        public void HangUp()
        {
            lock (_lock)
            {
                if (!_commandMode && !_breakPending)
                    return;
                _hungUp = true;
                _breakPending = false;
            }
        }

        #endregion
    }
}
