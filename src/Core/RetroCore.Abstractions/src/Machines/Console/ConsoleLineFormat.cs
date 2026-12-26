//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// The parity a terminal line carries.
    /// </summary>
    public enum ConsoleParity
    {
        /// <summary>
        /// No parity bit.
        /// </summary>
        None,

        /// <summary>
        /// The parity bit makes the count of 1-bits even.
        /// </summary>
        Even,

        /// <summary>
        /// The parity bit makes the count of 1-bits odd.
        /// </summary>
        Odd,

        /// <summary>
        /// The parity bit is always 1.
        /// </summary>
        Mark,

        /// <summary>
        /// The parity bit is always 0.
        /// </summary>
        Space,
    }

    /// <summary>
    /// What a terminal on a console line is set to: data bits and parity, for example 8N1 or 7E1.
    /// </summary>
    /// <remarks>
    /// <para>A machine's serial chip hands the host whole bytes. When the guest talks to a 7-bit
    /// terminal with parity, it computes the parity in software and puts it in bit 7 of every byte
    /// (SunOS getty does this: its login prompt arrives as 7E1, measured 2026-12-10). A real terminal
    /// set to 7E1 checks and drops that bit; a host console that shows all 8 bits shows accented
    /// letters instead. The host's own terminals (the text console, the window terminal, a telnet
    /// client over TCP) use <see cref="ToTerminal"/> on the way out and <see cref="FromTerminal"/> on
    /// the way in, as a real 7E1 terminal would.</para>
    /// <para>A link to a real serial port carries the bytes as they are: the real terminal at the
    /// other end checks the parity itself.</para>
    /// </remarks>
    public readonly struct ConsoleLineFormat : IEquatable<ConsoleLineFormat>
    {
        /// <summary>
        /// Eight data bits, no parity: bytes pass unchanged. The default.
        /// </summary>
        public static readonly ConsoleLineFormat EightNone = new ConsoleLineFormat(8, ConsoleParity.None);

        /// <summary>
        /// Seven data bits, even parity.
        /// </summary>
        public static readonly ConsoleLineFormat SevenEven = new ConsoleLineFormat(7, ConsoleParity.Even);

        /// <summary>
        /// Creates a line format.
        /// </summary>
        /// <param name="dataBits">
        /// 7 or 8.
        /// </param>
        /// <param name="parity">
        /// The parity.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="dataBits"/> is not 7 or 8.
        /// </exception>
        public ConsoleLineFormat(int dataBits, ConsoleParity parity)
        {
            if (dataBits != 7 && dataBits != 8) throw new ArgumentOutOfRangeException(nameof(dataBits), "Only 7 or 8 data bits.");
            DataBits = dataBits;
            Parity = parity;
        }

        /// <summary>
        /// 7 or 8. A default-constructed value reads as 8.
        /// </summary>
        public int DataBits { get; }

        /// <summary>
        /// The parity.
        /// </summary>
        public ConsoleParity Parity { get; }

        /// <summary>
        /// True when bytes need converting: seven data bits, where bit 7 is the parity bit.
        /// </summary>
        public bool IsSevenBit => DataBits == 7;

        /// <summary>
        /// A byte from the machine as a terminal of this format shows it.
        /// </summary>
        /// <param name="b">
        /// The byte the machine sent.
        /// </param>
        /// <returns>
        /// The byte with the parity bit dropped for a 7-bit format, else the byte unchanged.
        /// </returns>
        public byte ToTerminal(byte b)
        {
            return IsSevenBit ? (byte)(b & 0x7F) : b;
        }

        /// <summary>
        /// A character typed on a terminal of this format as it reaches the machine.
        /// </summary>
        /// <param name="b">
        /// The character, 7-bit.
        /// </param>
        /// <returns>
        /// For a 7-bit format the low 7 bits with the parity bit in bit 7; else the byte unchanged.
        /// </returns>
        public byte FromTerminal(byte b)
        {
            if (!IsSevenBit) return b;
            int low = b & 0x7F;
            int ones = System.Numerics.BitOperations.PopCount((uint)low);
            int bit;
            switch (Parity)
            {
                case ConsoleParity.Even: bit = ones & 1; break;
                case ConsoleParity.Odd: bit = (ones & 1) ^ 1; break;
                case ConsoleParity.Mark: bit = 1; break;
                default: bit = 0; break;
            }
            return (byte)(low | (bit << 7));
        }

        /// <summary>
        /// Reads a format written as data bits and a parity letter, with an optional stop-bit digit:
        /// 8N1, 7E1, 7O, 7M1, 7S1.
        /// </summary>
        /// <param name="text">
        /// The text to read.
        /// </param>
        /// <param name="format">
        /// The format read, or <see cref="EightNone"/> when the text is not one.
        /// </param>
        /// <returns>
        /// True when the text is a format.
        /// </returns>
        public static bool TryParse(string? text, out ConsoleLineFormat format)
        {
            format = EightNone;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.Length < 2 || t.Length > 3) return false;
            int bits = t[0] - '0';
            if (bits != 7 && bits != 8) return false;
            ConsoleParity parity;
            switch (char.ToUpperInvariant(t[1]))
            {
                case 'N': parity = ConsoleParity.None; break;
                case 'E': parity = ConsoleParity.Even; break;
                case 'O': parity = ConsoleParity.Odd; break;
                case 'M': parity = ConsoleParity.Mark; break;
                case 'S': parity = ConsoleParity.Space; break;
                default: return false;
            }
            if (t.Length == 3 && t[2] != '1' && t[2] != '2') return false;
            format = new ConsoleLineFormat(bits, parity);
            return true;
        }

        /// <summary>
        /// The format as text, for example 7E1.
        /// </summary>
        /// <returns>
        /// Data bits, parity letter and one stop bit.
        /// </returns>
        public override string ToString()
        {
            char letter;
            switch (Parity)
            {
                case ConsoleParity.Even: letter = 'E'; break;
                case ConsoleParity.Odd: letter = 'O'; break;
                case ConsoleParity.Mark: letter = 'M'; break;
                case ConsoleParity.Space: letter = 'S'; break;
                default: letter = 'N'; break;
            }
            return (DataBits == 7 ? "7" : "8") + letter + "1";
        }

        /// <inheritdoc/>
        public bool Equals(ConsoleLineFormat other)
        {
            return (DataBits == 7) == (other.DataBits == 7) && Parity == other.Parity;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj)
        {
            return obj is ConsoleLineFormat other && Equals(other);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return ((DataBits == 7 ? 7 : 8) * 8) + (int)Parity;
        }
    }

    /// <summary>
    /// A console port that says what terminal its line expects.
    /// </summary>
    /// <remarks>
    /// <para>A port without this interface is 8N1. The machine sets the format it was built for
    /// (the terminal its operating system expects); <c>console.format</c> changes it.</para>
    /// </remarks>
    public interface IConsoleLineFormat
    {
        /// <summary>
        /// The terminal format of the line.
        /// </summary>
        ConsoleLineFormat LineFormat { get; set; }
    }

    /// <summary>
    /// Reads a port's line format.
    /// </summary>
    public static class ConsoleLineFormats
    {
        /// <summary>
        /// The line format of a port.
        /// </summary>
        /// <param name="console">
        /// The port, or null.
        /// </param>
        /// <returns>
        /// The port's format, or <see cref="ConsoleLineFormat.EightNone"/> when it has none.
        /// </returns>
        public static ConsoleLineFormat Of(IMachineConsole? console)
        {
            return console is IConsoleLineFormat f ? f.LineFormat : ConsoleLineFormat.EightNone;
        }
    }
}
