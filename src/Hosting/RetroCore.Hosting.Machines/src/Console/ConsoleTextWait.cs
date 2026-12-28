//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Watches what a console prints until a text shows in it.
    /// </summary>
    /// <remarks>
    /// The console is watched through <see cref="IConsoleOutputActivity"/>, which only observes: no
    /// byte is taken from a terminal on the same console. <see cref="Start"/> and <see cref="Stop"/>
    /// are called on the machine's thread; <see cref="Wait"/> on any other.
    /// </remarks>
    internal sealed class ConsoleTextWait : IDisposable
    {
        private readonly IMachineConsole _console;
        private readonly IConsoleOutputActivity _output;
        private readonly TextFound? _found;
        private readonly ManualResetEventSlim _seen = new ManualResetEventSlim(false);

        // The text in the console's own encoding, letters A to Z made small.
        private readonly byte[] _want;

        // The newest bytes printed, as many as the text has; _next is the place of the oldest one.
        private readonly byte[] _newest;
        private int _next;
        private int _filled;
        private bool _watching;

        /// <summary>
        /// Told, on the machine's thread, that the text has come.
        /// </summary>
        public delegate void TextFound();

        /// <summary>
        /// Initializes a new instance of the <see cref="ConsoleTextWait"/> class.
        /// </summary>
        /// <param name="console">The console.</param>
        /// <param name="output">The same console's output announcement.</param>
        /// <param name="text">The text to wait for; not empty. Upper and lower case A to Z count as the same.</param>
        /// <param name="found">Told once when the text has come, or null.</param>
        public ConsoleTextWait(IMachineConsole console, IConsoleOutputActivity output, string text, TextFound? found)
        {
            ArgumentException.ThrowIfNullOrEmpty(text);
            _console = console;
            _output = output;
            _found = found;
            _want = console.Encoding.GetBytes(text);
            for (int i = 0; i < _want.Length; i++) _want[i] = Small(_want[i]);
            _newest = new byte[_want.Length];
        }

        /// <summary>
        /// Gets a value indicating whether the text has come.
        /// </summary>
        public bool IsFound => _seen.IsSet;

        /// <summary>
        /// Begins to watch.
        /// </summary>
        /// <param name="alsoBefore">True to look first in what the console still holds of what it printed before.</param>
        public void Start(bool alsoBefore)
        {
            if (alsoBefore && _console is IConsoleHistory history) history.ReplayHistory(Take);
            if (IsFound) return;
            _watching = true;
            _output.OnBytesEmitted += OnEmitted;
        }

        /// <summary>
        /// Ends the watching.
        /// </summary>
        public void Stop()
        {
            if (!_watching) return;
            _watching = false;
            _output.OnBytesEmitted -= OnEmitted;
        }

        /// <summary>
        /// Holds the caller until the text has come or the time is up.
        /// </summary>
        /// <param name="milliseconds">The longest time, in real time.</param>
        /// <returns>True when the text has come.</returns>
        public bool Wait(int milliseconds)
        {
            return _seen.Wait(milliseconds);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            _seen.Dispose();
        }

        private static byte Small(byte b)
        {
            return b >= (byte)'A' && b <= (byte)'Z' ? (byte)(b + 32) : b;
        }

        private void OnEmitted(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length && !IsFound; i++) Take(data[i]);
            if (IsFound) Stop();
        }

        // One printed byte. The text is compared as a terminal of the line shows it: on a 7-bit line
        // the parity bit is off.
        private void Take(byte b)
        {
            if (IsFound) return;
            byte shown = Small(ConsoleLineFormats.Of(_console).ToTerminal(b));
            _newest[_next] = shown;
            _next++;
            if (_next == _newest.Length) _next = 0;
            if (_filled < _newest.Length) _filled++;
            if (_filled < _want.Length || shown != _want[_want.Length - 1]) return;

            int at = _next;
            for (int i = 0; i < _want.Length; i++)
            {
                if (_newest[at] != _want[i]) return;
                at++;
                if (at == _newest.Length) at = 0;
            }
            _seen.Set();
            _found?.Invoke();
        }
    }
}
