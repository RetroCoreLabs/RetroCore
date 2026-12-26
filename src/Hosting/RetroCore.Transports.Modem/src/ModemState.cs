//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Transports.Modem
{
    /// <summary>
    /// Operating mode of a <see cref="HayesModemTransport"/>. Mirrors the
    /// Hayes Smartmodem state machine documented in
    /// <c>~/repos/tiki100/src/devices/serial/serial_net.c</c>.
    /// </summary>
    /// <remarks>
    /// <para>Mode transitions:</para>
    /// <list type="bullet">
    ///   <item><description><c>CommandMode → ConnectingMode</c> on <c>ATD</c> (dial).</description></item>
    ///   <item><description><c>ConnectingMode → DataMode</c> when the inner transport reaches <c>ConsoleTransportState.Open</c>.</description></item>
    ///   <item><description><c>ConnectingMode → CommandMode</c> on dial failure (emits <c>NO CARRIER</c>).</description></item>
    ///   <item><description><c>DataMode → CommandMode</c> on <c>+++</c> escape sequence with guard time.</description></item>
    ///   <item><description><c>CommandMode → RingingMode → DataMode</c> for inbound calls (server mode + <c>ATA</c> answer).</description></item>
    /// </list>
    /// </remarks>
    public enum ModemState
    {
        /// <summary>Modem is parsing AT commands. Bytes from the machine are accumulated into a command line until <c>CR</c>.</summary>
        CommandMode = 0,

        /// <summary>Modem is in transparent data pass-through — bytes flow freely between the machine port and the inner transport.</summary>
        DataMode = 1,

        /// <summary>An inbound call is signalling — <c>RING</c> messages are being emitted to the machine. <c>ATA</c> picks up.</summary>
        RingingMode = 2,

        /// <summary>An outbound <c>ATD</c> dial is in flight. The inner transport is opening. <c>CONNECT</c> or <c>NO CARRIER</c> follows.</summary>
        ConnectingMode = 3,
    }
}
