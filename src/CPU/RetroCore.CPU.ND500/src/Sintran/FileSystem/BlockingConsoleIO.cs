//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// A blocking console I/O implementation for RetroCore integration.
    ///
    /// Unlike QueuedConsoleIO which returns -1 when no input is available,
    /// this implementation blocks on ReadChar() until input arrives.
    ///
    /// Usage:
    ///   1. Create instance and assign to SintranEmulation.ConsoleIO
    ///   2. Call SendInput() from your keyboard/input handler when user types
    ///   3. Subscribe to OnOutput event to receive output characters
    ///
    /// Example:
    ///   var console = new BlockingConsoleIO();
    ///   cpu.SintranEmulation.ConsoleIO = console;
    ///   console.OnOutput += (ch) => terminal.WriteChar(ch);
    ///
    ///   // In your keyboard handler:
    ///   console.SendInput(keyChar);
    /// </summary>
    public class BlockingConsoleIO : IConsoleIO
    {
        private readonly Queue<int> _inputQueue = new Queue<int>();
        private readonly object _lock = new object();
        private readonly StringBuilder _outputBuffer = new StringBuilder();
        private volatile bool _disposed = false;

        /// <summary>
        /// Event fired when a character is written to the console.
        /// Subscribe to this to route output to your terminal/display.
        /// </summary>
        public event Action<int>? OnOutput;

        /// <summary>
        /// Timeout for blocking read in milliseconds.
        /// Set to -1 for infinite wait.
        /// Set to 0 for non-blocking (returns -1 immediately if no input).
        /// Default: 10ms - allows emulation thread to yield for debugger access
        /// while keeping keyboard input responsive.
        /// Keep this well below debugger's 500ms lock timeout to avoid timing issues.
        /// </summary>
        public int ReadTimeoutMs { get; set; } = 10;

        /// <summary>
        /// Send input character(s) to the console.
        /// Call this from your keyboard/input handler.
        /// </summary>
        public void SendInput(char ch)
        {
            lock (_lock)
            {
                _inputQueue.Enqueue(ch);
                Monitor.Pulse(_lock);
            }
        }

        /// <summary>
        /// Send a string as input (each character queued separately).
        /// </summary>
        public void SendInput(string input)
        {
            if (string.IsNullOrEmpty(input)) return;

            lock (_lock)
            {
                foreach (char c in input)
                {
                    _inputQueue.Enqueue(c);
                }
                Monitor.PulseAll(_lock);
            }
        }

        /// <summary>
        /// Clear any pending input.
        /// </summary>
        public void ClearInput()
        {
            lock (_lock)
            {
                _inputQueue.Clear();
            }
        }

        /// <summary>
        /// Get captured output and clear buffer.
        /// </summary>
        public string GetOutput()
        {
            lock (_lock)
            {
                string result = _outputBuffer.ToString();
                _outputBuffer.Clear();
                return result;
            }
        }

        /// <summary>
        /// Signal that the console should stop blocking.
        /// Call this when stopping the emulator.
        /// </summary>
        public void Shutdown()
        {
            _disposed = true;
            lock (_lock)
            {
                Monitor.PulseAll(_lock);
            }
        }

        #region IConsoleIO Implementation

        /// <inheritdoc/>
        public int ReadChar()
        {
            lock (_lock)
            {
                // If input available, return immediately
                if (_inputQueue.Count > 0)
                {
                    return _inputQueue.Dequeue();
                }

                // Non-blocking mode
                if (ReadTimeoutMs == 0)
                {
                    return -1;
                }

                // Block until input arrives or shutdown
                while (_inputQueue.Count == 0 && !_disposed)
                {
                    if (ReadTimeoutMs < 0)
                    {
                        // Infinite wait
                        Monitor.Wait(_lock);
                    }
                    else
                    {
                        // Timeout wait
                        if (!Monitor.Wait(_lock, ReadTimeoutMs))
                        {
                            return -1;  // Timeout
                        }
                    }
                }

                if (_disposed)
                {
                    return -1;
                }

                return _inputQueue.Count > 0 ? _inputQueue.Dequeue() : -1;
            }
        }

        /// <inheritdoc/>
        public void WriteChar(int ch)
        {
            lock (_lock)
            {
                _outputBuffer.Append((char)ch);
            }

            // Fire event for external output handling
            OnOutput?.Invoke(ch);
        }

        /// <inheritdoc/>
        public bool IsInputAvailable()
        {
            lock (_lock)
            {
                return _inputQueue.Count > 0;
            }
        }

        /// <inheritdoc/>
        public bool IsShutdown => _disposed;

        /// <inheritdoc/>
        /// <remarks>BlockingConsoleIO is interactive - user can type input at any time.</remarks>
        public bool IsInteractive => true;

        /// <inheritdoc/>
        public int InputRemaining
        {
            get
            {
                lock (_lock)
                {
                    return _inputQueue.Count;
                }
            }
        }

        /// <inheritdoc/>
        public int InputUntilBreak
        {
            get
            {
                lock (_lock)
                {
                    // Explicit enumerator rather than foreach, per the project's no-foreach rule.
                    int n = 0;
                    Queue<int>.Enumerator it = _inputQueue.GetEnumerator();
                    while (it.MoveNext())
                    {
                        if (it.Current == 0x0D || it.Current == 0x0A)
                        {
                            return n;
                        }
                        n++;
                    }
                    return 0;
                }
            }
        }

        #endregion
    }
}

#endif
