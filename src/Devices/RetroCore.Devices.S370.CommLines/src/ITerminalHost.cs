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
    /// The person at a start-stop terminal, as the host sees them: a telnet connection
    /// (<see cref="TelnetTerminalPort"/>), or a test. Read on the machine thread only, at the
    /// station's poll times; the connection itself may live on a host thread.
    /// </summary>
    /// <remarks>
    /// Three parts are kept apart (s370-3705-2703-plan.md section 7): the control unit (the 2703's
    /// line), the terminal (<see cref="IStartStopTerminal"/>: what a Teletype or a 2741 does with
    /// keys and line codes) and this, the host connection.
    /// </remarks>
    public interface ITerminalHost
    {
        /// <summary>Gets a value indicating whether somebody is there: the terminal is switched on and its call is up.</summary>
        bool Connected { get; }

        /// <summary>Take the next thing the person did.</summary>
        /// <param name="input">A typed byte 0-255, or <see cref="TerminalInput.Break"/>.</param>
        /// <returns>False when there is nothing.</returns>
        bool TryTake(out int input);

        /// <summary>The terminal printed this (plain text as the person sees it).</summary>
        /// <param name="text">The bytes.</param>
        void Print(ReadOnlySpan<byte> text);

        /// <summary>The line hung up: end the connection.</summary>
        void HangUp();
    }

    /// <summary>Values of <see cref="ITerminalHost.TryTake"/> that are not typed bytes.</summary>
    public static class TerminalInput
    {
        /// <summary>The break or attention key (telnet BREAK or IP).</summary>
        public const int Break = 0x100;
    }

    /// <summary>
    /// What a start-stop terminal does: the keyboard side makes line codes, the printer side takes
    /// them. Line codes are the bits in the order they go on the line, the first after the start bit
    /// in bit 0. Calls come on the machine thread from <see cref="StartStopTerminalStation"/>.
    /// </summary>
    public interface IStartStopTerminal
    {
        /// <summary>Gets the data bits of a character on the line (8 for the Teletype, 7 for the 2741).</summary>
        int DataBits { get; }

        /// <summary>Gets the stop bits it sends (2 for the Teletype, 1 for the 2741).</summary>
        int StopBits { get; }

        /// <summary>The call came up (the terminal switched to communicate).</summary>
        void PowerOn();

        /// <summary>The person did something (a byte, or <see cref="TerminalInput.Break"/>).</summary>
        /// <param name="input">What.</param>
        void Input(int input);

        /// <summary>The next thing to send, if any.</summary>
        /// <param name="code">The line code of a character, or -1 for a held space.</param>
        /// <param name="spaceBits">For a held space: how many bit times.</param>
        /// <returns>False when there is nothing to send.</returns>
        bool TryNextSend(out int code, out int spaceBits);

        /// <summary>A character came in from the line.</summary>
        /// <param name="code">Its line code.</param>
        /// <param name="stopMark">True when the stop bit was a mark; false (with code 0) is a space held for a whole character: a break.</param>
        void Received(int code, bool stopMark);
    }
}
