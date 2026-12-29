//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// The text console of a program started with no window: the machine's console on the host's
    /// own terminal, and the command line one key away.
    /// </summary>
    /// <remarks>
    /// <para>Two modes:</para>
    ///  - machine: every key goes to the machine's console as the byte a terminal sends, and
    ///    everything the machine writes to that console goes to the host's terminal as it is, so
    ///    the host's terminal is the machine's terminal.
    ///  - command: a cli> prompt; a line runs as a command and its output is printed.
    /// <para>F12 switches between them (the same key as in the window); Escape also leaves the
    /// command line. Ctrl+] (telnet's key) is not used: on a Nordic keyboard it is Ctrl+AltGr+9
    /// (Ronny, 2026-12-10), so it goes to the machine like any other key. While the command line is open the machine's output is held and printed when the
    /// machine gets the terminal back, up to <see cref="HeldOutputLimit"/> bytes.</para>
    /// <para>Threads: <see cref="KeyPressed"/> may be called from a key-reading thread, and the
    /// machine writes its console bytes on the machine thread; both only queue. Everything else
    /// happens in <see cref="Pump"/>, on the host's main thread, which is the only thread that
    /// writes to the terminal.</para>
    /// <para>Which console: the host's console rule picks it (the machine's primary console, from
    /// <see cref="IConsoleHost"/>), never a per-machine list in this class.</para>
    /// </remarks>
    public sealed class TextConsoleSession
    {
        // ── Fields ──

        private readonly TextWriter _out;
        private readonly ConsolePicker _pickConsole;
        private readonly ConsoleKeySender _sendKey;
        private readonly CommandLineRunner _runCommand;
        private readonly CommandOutputReader _readCommandOutput;
        private readonly ConcurrentQueue<ConsoleKeyInfo> _keys = new ConcurrentQueue<ConsoleKeyInfo>();
        // Held by Pump and by a chooser (WaitForKey / WriteText), so text from both never mixes.
        // A Monitor lock, so a chooser run by a command inside Pump (same thread) takes it again.
        private readonly object _outLock = new object();
        // Machine output: a ring with one writer (the machine thread) and one reader (Pump). The
        // writer only moves _written, the reader only moves _read; each reads the other's count
        // with Volatile, so no lock is needed. Free space is the ring size less (_written - _read).
        private readonly byte[] _machineOutput = new byte[HeldOutputLimit];
        private readonly List<string> _commandLines = new List<string>();
        private readonly StringBuilder _line = new StringBuilder();
        private readonly ConsoleByteOutput _onByte;
        private IMachineConsole? _console;
        // What stands on the next command line before anything is typed (a command chosen in the help).
        private string _nextLine = string.Empty;
        private bool _commandMode;
        private long _written;
        private long _read;
        private long _dropped;
        // True while a chooser (a script menu) takes the keys itself: Pump then leaves them alone.
        private volatile bool _keysForChooser;

        // ── Constants ──

        /// <summary>
        /// The most machine output held while the command line is open; more is dropped and counted.
        /// </summary>
        public const int HeldOutputLimit = 1024 * 1024;

        /// <summary>
        /// The key that switches between the machine and the command line: F12, as in the window.
        /// </summary>
        public const ConsoleKey SwitchKey = ConsoleKey.F12;

        /// <summary>
        /// The command-line prompt.
        /// </summary>
        public const string Prompt = "cli> ";

        /// <summary>
        /// How often a chooser waiting for a key looks at the key queue, in milliseconds.
        /// </summary>
        public const int ChooserPollMs = 20;

        // ── Delegates ──

        /// <summary>
        /// Gives the console the machine's terminal is connected to now, or null.
        /// </summary>
        /// <returns>
        /// The console, or null when no machine with a console is attached.
        /// </returns>
        public delegate IMachineConsole? ConsolePicker();

        /// <summary>
        /// Sends one typed character to a console (on the machine thread, through the host's input queue).
        /// </summary>
        /// <param name="console">
        /// The console the character is for.
        /// </param>
        /// <param name="character">
        /// The character, a byte below 0x80.
        /// </param>
        public delegate void ConsoleKeySender(IMachineConsole console, char character);

        /// <summary>
        /// Runs one command line.
        /// </summary>
        /// <param name="line">
        /// The line as typed.
        /// </param>
        public delegate void CommandLineRunner(string line);

        /// <summary>
        /// Adds the command output written since the last call, one entry per line.
        /// </summary>
        /// <param name="lines">
        /// The list the new lines are added to.
        /// </param>
        public delegate void CommandOutputReader(List<string> lines);

        // ── Constructors ──

        /// <summary>
        /// Builds the session.
        /// </summary>
        /// <param name="output">
        /// The host's terminal.
        /// </param>
        /// <param name="pickConsole">
        /// Gives the machine's console now.
        /// </param>
        /// <param name="sendKey">
        /// Sends a typed character to the console.
        /// </param>
        /// <param name="runCommand">
        /// Runs a command line.
        /// </param>
        /// <param name="readCommandOutput">
        /// Gives the command output written since the last call.
        /// </param>
        public TextConsoleSession(
            TextWriter output,
            ConsolePicker pickConsole,
            ConsoleKeySender sendKey,
            CommandLineRunner runCommand,
            CommandOutputReader readCommandOutput)
        {
            _out = output ?? throw new ArgumentNullException(nameof(output));
            _pickConsole = pickConsole ?? throw new ArgumentNullException(nameof(pickConsole));
            _sendKey = sendKey ?? throw new ArgumentNullException(nameof(sendKey));
            _runCommand = runCommand ?? throw new ArgumentNullException(nameof(runCommand));
            _readCommandOutput = readCommandOutput ?? throw new ArgumentNullException(nameof(readCommandOutput));
            _onByte = OnMachineByte;
        }

        // ── Properties ──

        /// <summary>
        /// Gets whether the command line has the terminal (otherwise the machine has it).
        /// </summary>
        public bool InCommandMode => _commandMode;

        /// <summary>
        /// Gets the console the terminal is connected to, or null.
        /// </summary>
        public IMachineConsole? Console => _console;

        /// <summary>
        /// Gets or sets whether the program is stopping (set by the host when a command such as
        /// exit asks it to); no prompt is printed after that.
        /// </summary>
        public bool Stopped { get; set; }

        /// <summary>
        /// Gets how many machine output bytes were dropped because the command line was open too long.
        /// </summary>
        public long DroppedBytes => System.Threading.Interlocked.Read(ref _dropped);

        // ── Public methods ──

        /// <summary>
        /// Queues one key the user pressed. Safe from any thread.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        public void KeyPressed(ConsoleKeyInfo key)
        {
            _keys.Enqueue(key);
        }

        /// <summary>
        /// Opens the command line, as the switch key does.
        /// </summary>
        public void OpenCommandLine()
        {
            if (_commandMode) return;
            _commandMode = true;
            _line.Clear();
            _out.Write("\r\n" + Prompt);
            _out.Flush();
        }

        /// <summary>
        /// Puts a text on the next command line, to be finished or deleted by the user. For a command
        /// that is running from the command line now.
        /// </summary>
        /// <param name="text">
        /// The text, such as "device.attach ".
        /// </param>
        public void FillNextLine(string text)
        {
            _nextLine = text ?? string.Empty;
        }

        /// <summary>
        /// Does one pass: follows the console, handles the queued keys, and prints the machine's
        /// and the commands' output. Call often from the host's main thread.
        /// </summary>
        public void Pump()
        {
            lock (_outLock)
            {
                FollowConsole();
                while (!_keysForChooser && _keys.TryDequeue(out ConsoleKeyInfo key))
                {
                    if (_commandMode) CommandKey(key);
                    else MachineKey(key);
                }
                PrintCommandOutput();
                if (!_commandMode) PrintMachineOutput();
                _out.Flush();
            }
        }

        /// <summary>
        /// Waits for the next key and takes it for a chooser (a script menu), not for the machine
        /// or the command line.
        /// </summary>
        /// <remarks>
        /// Works when called from a command that Pump is running (the keys still arrive from the
        /// reader thread into the queue) and from another thread (Pump leaves the keys alone while
        /// a chooser waits). The command's output gathered so far is printed first, so the menu text
        /// comes after it.
        /// </remarks>
        /// <param name="timeout">
        /// How long to wait, or null to wait until a key comes or the session stops.
        /// </param>
        /// <returns>
        /// The key, or null when the time ran out or the session stopped.
        /// </returns>
        public ConsoleKeyInfo? WaitForKey(TimeSpan? timeout)
        {
            long deadline = timeout.HasValue ? DateTime.UtcNow.Ticks + timeout.Value.Ticks : long.MaxValue;
            lock (_outLock)
            {
                _keysForChooser = true;
                try
                {
                    PrintCommandOutput();
                    _out.Flush();
                    while (!Stopped)
                    {
                        if (_keys.TryDequeue(out ConsoleKeyInfo key)) return key;
                        if (DateTime.UtcNow.Ticks >= deadline) return null;
                        Thread.Sleep(ChooserPollMs);
                    }
                    return null;
                }
                finally
                {
                    _keysForChooser = false;
                }
            }
        }

        /// <summary>
        /// Prints text for a chooser (a script menu) straight to the terminal.
        /// </summary>
        /// <param name="text">
        /// The text, with its own line ends.
        /// </param>
        public void WriteText(string text)
        {
            lock (_outLock)
            {
                PrintCommandOutput();
                _out.Write(text);
                _out.Flush();
            }
        }

        /// <summary>
        /// Lets go of the console. Call when the host stops.
        /// </summary>
        public void Close()
        {
            if (_console != null) _console.OnByteOutput -= _onByte;
            _console = null;
        }

        /// <summary>
        /// Gives the bytes a terminal sends for a key, for the machine's console.
        /// </summary>
        /// <remarks>
        /// A key with a character sends that character (Enter is CR, Ctrl+C is 0x03). Keys with no
        /// character send the VT100 sequences most consoles expect: the arrows, Home, End, Insert,
        /// Delete, Page Up and Page Down. Other keys send nothing.
        /// </remarks>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <returns>
        /// The text to send; empty for a key that sends nothing.
        /// </returns>
        public static string KeyToTerminal(ConsoleKeyInfo key)
        {
            if (key.KeyChar != '\0' && key.KeyChar < 0x80) return key.KeyChar.ToString();
            if (key.KeyChar == '\0' && key.Key == ConsoleKey.Spacebar
                && (key.Modifiers & ConsoleModifiers.Control) != 0)
            {
                return "\0";   // Ctrl+Space: NUL, as a terminal sends it
            }
            switch (key.Key)
            {
                case ConsoleKey.UpArrow: return "\u001B[A";
                case ConsoleKey.DownArrow: return "\u001B[B";
                case ConsoleKey.RightArrow: return "\u001B[C";
                case ConsoleKey.LeftArrow: return "\u001B[D";
                case ConsoleKey.Home: return "\u001B[H";
                case ConsoleKey.End: return "\u001B[F";
                case ConsoleKey.Insert: return "\u001B[2~";
                case ConsoleKey.Delete: return "\u001B[3~";
                case ConsoleKey.PageUp: return "\u001B[5~";
                case ConsoleKey.PageDown: return "\u001B[6~";
                default: return string.Empty;
            }
        }

        // ── Private methods ──

        private static bool IsSwitch(ConsoleKeyInfo key)
        {
            return key.Key == SwitchKey;
        }

        private void FollowConsole()
        {
            IMachineConsole? now = _pickConsole();
            if (ReferenceEquals(now, _console)) return;
            if (_console != null) _console.OnByteOutput -= _onByte;
            _console = now;
            if (_console != null) _console.OnByteOutput += _onByte;
        }

        private void OnMachineByte(byte b)
        {
            // On the machine thread: only queue. While the command line is open the bytes are held,
            // up to the limit.
            // The host's terminal shows the byte as a terminal of the line's format would: on a 7-bit
            // line the parity bit is dropped (SunOS sends its login prompt as 7E1).
            b = ConsoleLineFormats.Of(_console).ToTerminal(b);
            long written = _written;
            if (written - System.Threading.Volatile.Read(ref _read) >= HeldOutputLimit)
            {
                System.Threading.Interlocked.Increment(ref _dropped);
                return;
            }
            _machineOutput[(int)(written % HeldOutputLimit)] = b;
            System.Threading.Volatile.Write(ref _written, written + 1);
        }

        private void MachineKey(ConsoleKeyInfo key)
        {
            if (IsSwitch(key))
            {
                OpenCommandLine();
                return;
            }
            IMachineConsole? console = _console;
            if (console == null) return;
            string text = KeyToTerminal(key);
            for (int i = 0; i < text.Length; i++)
            {
                _sendKey(console, text[i]);
            }
        }

        private void CommandKey(ConsoleKeyInfo key)
        {
            if (IsSwitch(key) || key.Key == ConsoleKey.Escape)
            {
                LeaveCommandLine();
                return;
            }
            if (key.Key == ConsoleKey.Enter || key.KeyChar == '\r' || key.KeyChar == '\n')
            {
                string line = _line.ToString();
                _line.Clear();
                _out.Write("\r\n");
                if (line.Trim().Length > 0)
                {
                    _runCommand(line);
                    PrintCommandOutput();
                }
                if (_commandMode && !Stopped)
                {
                    _line.Append(_nextLine);
                    _out.Write(Prompt + _nextLine);
                }

                _nextLine = string.Empty;
                return;
            }
            if (key.Key == ConsoleKey.Backspace || key.KeyChar == '\b' || key.KeyChar == '\u007F')
            {
                if (_line.Length > 0)
                {
                    _line.Length--;
                    _out.Write("\b \b");
                }
                return;
            }
            if (key.KeyChar >= ' ' && key.KeyChar != '\u007F')
            {
                _line.Append(key.KeyChar);
                _out.Write(key.KeyChar);
            }
        }

        private void LeaveCommandLine()
        {
            _commandMode = false;
            _line.Clear();
            _out.Write("\r\n");
            long dropped = System.Threading.Interlocked.Exchange(ref _dropped, 0);
            if (dropped > 0)
            {
                _out.Write("[retrocore-cli] " + dropped + " bytes of machine output were dropped while the command line was open.\r\n");
            }
        }

        private void PrintCommandOutput()
        {
            _commandLines.Clear();
            _readCommandOutput(_commandLines);
            if (_commandLines.Count == 0) return;
            for (int i = 0; i < _commandLines.Count; i++)
            {
                _out.Write(_commandLines[i]);
                _out.Write("\r\n");
            }
        }

        private void PrintMachineOutput()
        {
            long read = _read;
            long written = System.Threading.Volatile.Read(ref _written);
            while (read < written)
            {
                _out.Write((char)_machineOutput[(int)(read % HeldOutputLimit)]);
                read++;
            }
            System.Threading.Volatile.Write(ref _read, read);
        }
    }
}
