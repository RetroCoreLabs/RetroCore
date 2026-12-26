//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Coarse classification of a machine console port. Drives default
    /// renderer / transport picks and informs Cli command output (e.g.
    /// <c>console.list</c> shows the kind so the user can tell a teletype
    /// from a high-speed HDLC stream at a glance).
    /// </summary>
    /// <remarks>
    /// <para>The kind is metadata only — it does not change the
    /// <see cref="IMachineConsole"/> surface. A teletype and an HDLC port
    /// expose the same byte-stream API; the difference is the expected
    /// rendering / framing.</para>
    /// </remarks>
    public enum ConsoleKind
    {
        /// <summary>Unknown / unclassified. Default when nothing else fits.</summary>
        Unknown = 0,

        /// <summary>
        /// Glass / paper teletype attached to a UART. Single channel,
        /// asynchronous, character-at-a-time. Apple I, Tiki-100 serial port,
        /// ND-100 console terminal, CP/M BDOS console all map here.
        /// </summary>
        Teletype = 1,

        /// <summary>
        /// Generic RS-232-style serial line — same byte shape as
        /// <see cref="Teletype"/>, but the host typically wants modem
        /// control signals (DTR/RTS/DCD) exposed via <see cref="ISerialPort"/>.
        /// </summary>
        Serial = 2,

        /// <summary>
        /// HDLC framed serial — byte-stream API, but consumers know the
        /// bytes form HDLC frames with CRC and bit-stuffing. ND-100 modem
        /// link, X.25 connections.
        /// </summary>
        Hdlc = 3,

        /// <summary>
        /// CP/M BDOS console — the machine intercepts BDOS function 1 / 2 /
        /// 6 / 9 / 10 and exposes the resulting byte stream. No UART chip
        /// involved; the port is a software synthesis above the CPU.
        /// </summary>
        BdosTrap = 4,

        /// <summary>
        /// Printer port — output-only by convention. <see cref="IMachineConsole.TryWriteByte"/>
        /// returns <c>false</c> on instances of this kind.
        /// </summary>
        Printer = 5,
    }
}
