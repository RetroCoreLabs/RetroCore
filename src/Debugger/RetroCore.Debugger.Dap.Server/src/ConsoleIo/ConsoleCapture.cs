//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;

namespace RetroCore.Debugger.Dap.Server.ConsoleIo
{
    /// <summary>
    /// Keeps what one console of a machine prints, so a debugger client with no screen can read
    /// it (<c>consoleEnable</c>, <c>consoleRead</c>). The newest 8192 bytes are kept; older ones
    /// are overwritten.
    /// </summary>
    /// <remarks>
    /// <para>From the ND-100 machine's debugger file, where this was first written:</para>
    /// Route ND-100 console output into the DAP console ring buffer.
    /// The ConnectionManager already raises OnActiveConsoleOutput for every character the
    /// active console emits - the boot harness uses exactly this event. It was simply never
    /// connected to the DAP side, so "console read" returned empty forever.
    /// <para>Here the session listens to the machine's console port instead.</para>
    /// The console's bytes arrive on the machine's thread and are read on the thread that answers
    /// debugger requests, so both sides take a lock.
    /// </remarks>
    internal sealed class ConsoleCapture
    {
        private const int ConsoleBufferSize = 8192;
        private readonly byte[] _consoleBuffer = new byte[ConsoleBufferSize];
        private readonly object _consoleLock = new object();
        private int _consoleHead;
        private int _consoleTail;

        // Kept so the handler can be detached again; subscribing twice would double every
        // captured character.
        private IMachineConsole? _console;

        /// <summary>Gets a value indicating whether a console's output is being kept.</summary>
        public bool Enabled => _console != null;

        /// <summary>
        /// Starts keeping the output of <paramref name="console"/>. What was kept before is
        /// thrown away. A console that is already being kept is not hooked a second time.
        /// </summary>
        /// <param name="console">The console to listen to.</param>
        public void Enable(IMachineConsole console)
        {
            lock (_consoleLock)
            {
                _consoleHead = 0;
                _consoleTail = 0;
            }
            if (ReferenceEquals(_console, console)) return;   // already hooked
            Disable();
            _console = console;
            console.OnByteOutput += OnConsoleCapturedByte;
        }

        /// <summary>Stops keeping output. What is already kept can still be read.</summary>
        public void Disable()
        {
            IMachineConsole? console = _console;
            if (console == null) return;
            console.OnByteOutput -= OnConsoleCapturedByte;
            _console = null;
        }

        /// <summary>Returns what was kept since the last call, one character per byte, and empties the store.</summary>
        /// <returns>The text; empty when nothing was printed.</returns>
        public string Read()
        {
            lock (_consoleLock)
            {
                if (_consoleHead == _consoleTail)
                {
                    return "";
                }

                int count;
                if (_consoleHead > _consoleTail)
                    count = _consoleHead - _consoleTail;
                else
                    count = ConsoleBufferSize - _consoleTail + _consoleHead;

                char[] chars = new char[count];
                for (int i = 0; i < count; i++)
                {
                    chars[i] = (char)_consoleBuffer[(_consoleTail + i) % ConsoleBufferSize];
                }
                _consoleTail = _consoleHead; // Drain buffer
                return new string(chars);
            }
        }

        // Feed one output character into the console ring buffer.
        private void OnConsoleCapturedByte(byte ch)
        {
            lock (_consoleLock)
            {
                _consoleBuffer[_consoleHead] = ch;
                _consoleHead = (_consoleHead + 1) % ConsoleBufferSize;
                if (_consoleHead == _consoleTail)
                    _consoleTail = (_consoleTail + 1) % ConsoleBufferSize; // Overwrite oldest
            }
        }
    }
}
