//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// A terminal on one of the PC/AT's serial ports, for the OS tests: it keeps everything the
    /// port sends and types into the port, the same two things the port's terminal tab does.
    /// </summary>
    internal sealed class SerialTerminal
    {
        /// <summary>Instructions run between two looks at what the port has sent.</summary>
        private const int ChunkInstructions = 4_000_000;

        private readonly IMachineConsole _port;
        private readonly StringBuilder _received = new StringBuilder();
        private readonly object _lock = new object();

        // Where the search for the next expected text starts: the end of what was received when
        // the terminal last typed, so an earlier prompt does not count.
        private int _searchFrom;

        /// <summary>
        /// Starts listening on a port.
        /// </summary>
        /// <param name="port">The serial port's console (tty0 for COM1).</param>
        public SerialTerminal(IMachineConsole port)
        {
            _port = port;
            _port.OnByteOutput += OnByte;
        }

        /// <summary>
        /// Gets everything the port has sent, bit 7 dropped (a 7-bit line with parity sets it).
        /// </summary>
        public string Text
        {
            get
            {
                lock (_lock)
                {
                    return _received.ToString();
                }
            }
        }

        /// <summary>
        /// Types text into the port. The serial line hands it to the machine at the speed the
        /// guest set the port to.
        /// </summary>
        /// <param name="machine">The machine, run a little so the bytes start to arrive.</param>
        /// <param name="text">The text, with <c>\r</c> for Return.</param>
        public void Type(PcAtMachineBase machine, string text)
        {
            lock (_lock)
            {
                _searchFrom = _received.Length;
            }
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(_port.TryWriteByte((byte)text[i]), Is.True, "the port's input queue took the byte");
            }
            machine.Run(ChunkInstructions);
        }

        /// <summary>
        /// Runs the machine until the port has sent the text (after what was there when the
        /// terminal last typed), or fails with what it did send.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="text">The text to wait for.</param>
        /// <param name="maxChunks">How many chunks of instructions to wait at most.</param>
        /// <param name="log">The test's log; the wait is written to it.</param>
        public void WaitFor(PcAtMachineBase machine, string text, int maxChunks, StringBuilder log)
        {
            for (int c = 0; c < maxChunks; c++)
            {
                if (Contains(text))
                {
                    log.Append("---- serial: saw \"").Append(Visible(text)).Append("\"\n");
                    return;
                }
                machine.Run(ChunkInstructions);
            }
            if (Contains(text)) return;

            string all = Text;
            Assert.Fail("the serial port did not send \"" + Visible(text) + "\" in " + maxChunks + " chunks. It sent:\n" + Visible(all));
        }

        private bool Contains(string text)
        {
            lock (_lock)
            {
                string all = _received.ToString();
                return all.IndexOf(text, _searchFrom, System.StringComparison.Ordinal) >= 0;
            }
        }

        private void OnByte(byte b)
        {
            lock (_lock)
            {
                _received.Append((char)(b & 0x7F));
            }
        }

        // Control characters written out, so a failure message shows what came.
        private static string Visible(string text)
        {
            return text.Replace("\r", "<CR>").Replace("\n", "<LF>\n");
        }
    }
}
