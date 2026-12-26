//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Turns a run of traced console bytes into one fixed-width text line: port, direction, hex
    /// bytes, printable text.
    /// </summary>
    /// <remarks>
    /// One line looks like this for a five-byte run on a port called ttya:
    /// <code>
    /// ttya      TX  48 65 6C 6C 6F                                  |Hello           |
    /// </code>
    /// The hex column is always <see cref="ConsoleByteTrace.MaxRunLength"/> cells wide so lines
    /// align in a monospaced list, and bytes outside the printable ASCII range show as a dot.
    /// Every front end that shows a byte trace uses this, so a trace saved from the desktop reads
    /// the same as one printed by the CLI.
    /// </remarks>
    public static class ConsoleTraceFormatter
    {
        /// <summary>
        /// The width the port name is padded to.
        /// </summary>
        public const int NameWidth = 8;

        /// <summary>
        /// Names a direction the way the console commands do: TX is what the machine sends, RX is
        /// what it receives.
        /// </summary>
        /// <param name="direction">
        /// The direction to name.
        /// </param>
        /// <returns>
        /// <c>TX</c> for machine to host, <c>RX</c> for host to machine.
        /// </returns>
        public static string DirectionLabel(ConsoleTraceDirection direction)
        {
            return direction == ConsoleTraceDirection.MachineToHost ? "TX" : "RX";
        }

        /// <summary>
        /// Formats one run as a trace line.
        /// </summary>
        /// <param name="portName">
        /// The port the bytes belong to.
        /// </param>
        /// <param name="direction">
        /// Which way the bytes travelled.
        /// </param>
        /// <param name="bytes">
        /// The bytes, at most <see cref="ConsoleByteTrace.MaxRunLength"/> of them; a longer span is
        /// cut to that length.
        /// </param>
        /// <returns>
        /// The line, without a line terminator.
        /// </returns>
        public static string FormatLine(string portName, ConsoleTraceDirection direction, ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length > ConsoleByteTrace.MaxRunLength)
            {
                bytes = bytes.Slice(0, ConsoleByteTrace.MaxRunLength);
            }

            StringBuilder sb = new StringBuilder(NameWidth + 6 + ConsoleByteTrace.MaxRunLength * 4 + 4);
            sb.Append(portName);
            for (int i = portName.Length; i < NameWidth; i++)
            {
                sb.Append(' ');
            }
            sb.Append("  ").Append(DirectionLabel(direction)).Append("  ");

            for (int i = 0; i < ConsoleByteTrace.MaxRunLength; i++)
            {
                if (i < bytes.Length)
                {
                    sb.Append(MemoryDumpFormatter.FormatUnit(bytes[i], 8, NumberBase.Hex));
                }
                else
                {
                    sb.Append("  ");
                }
                sb.Append(' ');
            }

            sb.Append('|');
            for (int i = 0; i < ConsoleByteTrace.MaxRunLength; i++)
            {
                if (i < bytes.Length)
                {
                    byte b = bytes[i];
                    sb.Append(b >= 0x20 && b <= 0x7E ? (char)b : '.');
                }
                else
                {
                    sb.Append(' ');
                }
            }
            sb.Append('|');
            return sb.ToString();
        }
    }
}
