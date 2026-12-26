//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.CommLines
{
    /// <summary>
    /// A Teletype Model 33 on a TWX line: the eight-level data interchange code at 110 bits a
    /// second, one start bit and two stop bits (GA27-2703-2 page 44, "Telegraph Terminal Control
    /// Type II"). Level 1 goes on the line first.
    /// </summary>
    /// <remarks>
    /// <para>Levels 1 to 7 are the seven bits of the character, level 1 the low-order one. Level 8:
    /// the 2703 OEM information A27-3012-0 Figure 2-37 (page 2-53) gives the special characters
    /// WRU, XON, XOFF and EOT with level 8 a one (mark), and delete as all marks; this terminal sends
    /// level 8 as a mark for every character so the 2703 recognizes them. The same figure gives ACK
    /// with level 8 a zero, which this terminal therefore never sends as the figure has it; the 2703
    /// component description (GA27-2703-2, 1970) no longer lists ACK.</para>
    /// <para>Half-duplex "local copy": what is typed is printed by the terminal itself, so it goes
    /// back to the person at once. Received characters print their seven bits; NUL and DEL print
    /// nothing. The break key holds the line at space for <see cref="BreakBits"/> bit times, a chosen
    /// length (two characters).</para>
    /// <para>No character clean-up: lower case goes out as lower case (s370-3705-2703-plan.md section 7:
    /// clean-up is a setting of the terminal, off by default; none is built).</para>
    /// </remarks>
    public sealed class Teletype33Terminal : IStartStopTerminal
    {
        /// <summary>Bit times of space for the break key: two characters of eleven bits (a chosen value).</summary>
        public const int BreakBits = 22;

        /// <summary>Level 8 of every character sent: a mark (A27-3012-0 Figure 2-37).</summary>
        private const int Level8 = 0x80;

        private readonly ITerminalHost _host;
        private readonly int[] _queue = new int[256];
        private readonly byte[] _print = new byte[1];
        private int _head;
        private int _count;

        /// <summary>Make the terminal.</summary>
        /// <param name="host">Where it prints.</param>
        public Teletype33Terminal(ITerminalHost host)
        {
            ArgumentNullException.ThrowIfNull(host);
            _host = host;
        }

        /// <inheritdoc/>
        public int DataBits => 8;

        /// <inheritdoc/>
        public int StopBits => 2;

        /// <inheritdoc/>
        public void PowerOn()
        {
            _head = 0;
            _count = 0;
        }

        /// <inheritdoc/>
        public void Input(int input)
        {
            // Keys typed faster than the line runs wait in the terminal; past 256 they are lost,
            // as keys pressed on a busy machine would be.
            if (_count == _queue.Length) return;
            _queue[(_head + _count) % _queue.Length] = input;
            _count++;
            if (input != TerminalInput.Break) Print((byte)(input & 0x7F));
        }

        /// <inheritdoc/>
        public bool TryNextSend(out int code, out int spaceBits)
        {
            code = 0;
            spaceBits = 0;
            if (_count == 0) return false;
            int input = _queue[_head];
            _head = (_head + 1) % _queue.Length;
            _count--;
            if (input == TerminalInput.Break)
            {
                code = -1;
                spaceBits = BreakBits;
                return true;
            }

            code = (input & 0x7F) | Level8;
            return true;
        }

        /// <inheritdoc/>
        public void Received(int code, bool stopMark)
        {
            byte c = (byte)(code & 0x7F);
            if (c == 0x00 || c == 0x7F) return;
            Print(c);
        }

        private void Print(byte c)
        {
            _print[0] = c;
            _host.Print(_print);
        }
    }
}
