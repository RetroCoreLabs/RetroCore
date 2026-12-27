//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System.Collections.Generic;
using System.Text;

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// Test helper: A console I/O implementation that uses queued input/output.
    ///
    /// Allows tests to queue input strings and capture output without
    /// depending on actual console I/O.
    ///
    /// Usage:
    ///   var console = new QueuedConsoleIO();
    ///   console.QueueInput("HELP\r\n");
    ///   // ... run MON call that reads from console ...
    ///   string output = console.GetOutput();
    /// </summary>
    public class QueuedConsoleIO : IConsoleIO
    {
        private readonly Queue<int> _inputQueue = new Queue<int>();
        private readonly StringBuilder _outputBuffer = new StringBuilder();

        /// <summary>
        /// Queue a string as input. Each character will be returned
        /// by ReadChar() in order.
        /// </summary>
        public void QueueInput(string input)
        {
            foreach (char c in input)
            {
                _inputQueue.Enqueue(c);
            }
        }

        /// <summary>
        /// Queue a single character as input.
        /// </summary>
        public void QueueInputChar(int ch)
        {
            _inputQueue.Enqueue(ch);
        }

        /// <summary>
        /// Clear all queued input.
        /// </summary>
        public void ClearInput()
        {
            _inputQueue.Clear();
        }

        /// <summary>
        /// Get the captured output and clear the buffer.
        /// </summary>
        public string GetOutput()
        {
            string result = _outputBuffer.ToString();
            _outputBuffer.Clear();
            return result;
        }

        /// <summary>
        /// Get the captured output without clearing.
        /// </summary>
        public string PeekOutput()
        {
            return _outputBuffer.ToString();
        }

        /// <summary>
        /// Clear the output buffer.
        /// </summary>
        public void ClearOutput()
        {
            _outputBuffer.Clear();
        }

        /// <summary>
        /// Reset both input queue and output buffer.
        /// </summary>
        public void Reset()
        {
            _inputQueue.Clear();
            _outputBuffer.Clear();
        }

        /// <summary>
        /// Get the number of characters remaining in the input queue.
        /// </summary>
        public int InputQueueLength => _inputQueue.Count;

        #region IConsoleIO Implementation

        /// <inheritdoc/>
        public int ReadChar()
        {
            if (_inputQueue.Count > 0)
            {
                return _inputQueue.Dequeue();
            }
            return -1;  // EOF
        }

        /// <inheritdoc/>
        public void WriteChar(int ch)
        {
            _outputBuffer.Append((char)ch);
        }

        /// <inheritdoc/>
        public bool IsInputAvailable()
        {
            return _inputQueue.Count > 0;
        }

        /// <inheritdoc/>
        /// <remarks>QueuedConsoleIO never shuts down - used for testing.</remarks>
        public bool IsShutdown => false;

        /// <inheritdoc/>
        /// <remarks>QueuedConsoleIO is not interactive - used for testing with pre-queued input.</remarks>
        public bool IsInteractive => false;

        /// <inheritdoc/>
        public int InputRemaining => _inputQueue.Count;

        /// <inheritdoc/>
        public int InputUntilBreak
        {
            get
            {
                // Count up to (not including) the first break character. 0 when the queue holds
                // no break yet - the manual's contract, not "same as InputRemaining".
                // Explicit enumerator rather than foreach, per the project's no-foreach rule, and
                // no ToArray() so the poll does not allocate.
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

        #endregion
    }
}

#endif
