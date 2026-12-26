//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Transports.Modem
{
    /// <summary>
    /// One parsed AT command from a Hayes command line.
    /// </summary>
    /// <remarks>
    /// <para>A Hayes command line begins with <c>AT</c> and may contain
    /// one or more commands run together — e.g. <c>ATE0Q0V1</c>. This
    /// record represents one such command after the leading <c>AT</c> has
    /// been consumed.</para>
    ///
    /// <para><b>Catalogue of supported commands</b> (ported from
    /// <c>modem_process_cmd()</c> in
    /// <c>~/repos/tiki100/src/devices/serial/serial_net.c</c>):</para>
    /// <list type="table">
    ///   <listheader>
    ///     <term>Command</term>
    ///     <description>Effect</description>
    ///   </listheader>
    ///   <item><term><c>Z</c></term><description>Reset modem to power-on defaults.</description></item>
    ///   <item><term><c>E0</c> / <c>E1</c></term><description>Local echo off / on.</description></item>
    ///   <item><term><c>H</c> / <c>H0</c></term><description>Hang up (drop carrier).</description></item>
    ///   <item><term><c>O</c></term><description>Return to data mode from command mode.</description></item>
    ///   <item><term><c>A</c></term><description>Answer an incoming call.</description></item>
    ///   <item><term><c>D</c> [T|P] <c>NUMBER</c></term><description>Dial — parameter is the destination string.</description></item>
    ///   <item><term><c>I</c> 0..4</term><description>Information query (firmware version, IP, status).</description></item>
    ///   <item><term><c>+SERVER</c> <c>=on|off</c></term><description>Enable / disable the server-side listen mode.</description></item>
    ///   <item><term><c>+TELNET</c> <c>=on|off</c></term><description>Toggle telnet IAC filtering on the inbound stream.</description></item>
    ///   <item><term><c>+PORT</c> <c>=N</c></term><description>Set the server listen port.</description></item>
    ///   <item><term><c>+IP?</c></term><description>Query local IP address.</description></item>
    ///   <item><term><c>+STATUS?</c></term><description>Query modem status.</description></item>
    /// </list>
    /// <para>The empty command (<c>Command='\0'</c>) is the no-op
    /// <c>AT</c> bareword — the modem replies <c>OK</c> to confirm it is
    /// alive.</para>
    /// </remarks>
    /// <param name="Command">Single-character command letter (Z, E, H, O, A, D, I) or <c>'+'</c> for extension commands. <c>'\0'</c> when the line was just bare <c>AT</c>.</param>
    /// <param name="Parameter">Numeric / string parameter as written by the guest (no normalisation). Empty when the command takes none.</param>
    /// <param name="Extension">Extension name when <see cref="Command"/> is <c>'+'</c> — e.g. <c>"SERVER"</c>, <c>"TELNET"</c>, <c>"PORT"</c>, <c>"IP?"</c>, <c>"STATUS?"</c>. Empty otherwise.</param>
    public readonly record struct AtCommand(char Command, string Parameter, string Extension);

    /// <summary>
    /// Hayes-style AT command parser. Tokenises a complete command line
    /// (the bytes between the leading <c>AT</c> and the terminating
    /// <c>CR</c>) into one <see cref="AtCommand"/>.
    /// </summary>
    /// <remarks>
    /// <para>Behaviour mirrors <c>modem_process_cmd()</c> in
    /// <c>~/repos/tiki100/src/devices/serial/serial_net.c</c>: command
    /// letter is upper-cased, parameter is taken verbatim (case preserved
    /// for dial strings + extension values), CR / LF / trailing space
    /// stripped, leading whitespace skipped. Multi-command lines
    /// (<c>ATE0Q0V1</c>) are NOT supported — the C reference doesn't
    /// support them either.</para>
    /// </remarks>
    public sealed class HayesAtParser
    {
        /// <summary>
        /// Parse one AT command line. The caller must have already
        /// stripped the leading <c>AT</c> prefix; for convenience this
        /// parser also tolerates an <c>AT</c> prefix being present.
        /// </summary>
        /// <param name="line">Bytes between the leading <c>AT</c> and the terminating <c>CR</c>.</param>
        /// <returns>The parsed command. Returns <c>AtCommand('\0', "", "")</c> for a bare <c>AT</c> / empty line.</returns>
        public AtCommand ParseLine(ReadOnlySpan<byte> line)
        {
            int i = 0;
            int end = line.Length;

            // Skip leading whitespace.
            while (i < end && (line[i] == (byte)' ' || line[i] == (byte)'\t')) i++;

            // Tolerate an optional "AT" prefix even though the contract
            // says the caller strips it.
            if (end - i >= 2
                && (line[i] == (byte)'A' || line[i] == (byte)'a')
                && (line[i + 1] == (byte)'T' || line[i + 1] == (byte)'t'))
            {
                i += 2;
            }

            // Strip trailing CR / LF / space.
            while (end > i && (line[end - 1] == (byte)'\r' || line[end - 1] == (byte)'\n' || line[end - 1] == (byte)' '))
            {
                end--;
            }

            if (i >= end)
            {
                return new AtCommand('\0', string.Empty, string.Empty);
            }

            byte first = line[i];
            if (first == (byte)'+')
            {
                i++;
                int extStart = i;
                while (i < end && line[i] != (byte)'=') i++;
                string extension = i > extStart ? Encoding.ASCII.GetString(line.Slice(extStart, i - extStart)) : string.Empty;
                string parameter = string.Empty;
                if (i < end && line[i] == (byte)'=')
                {
                    i++;
                    if (i < end) parameter = Encoding.ASCII.GetString(line.Slice(i, end - i));
                }
                return new AtCommand('+', parameter, extension);
            }

            char cmd = (char)first;
            if (cmd >= 'a' && cmd <= 'z') cmd = (char)(cmd - 32);
            i++;
            string param = i < end ? Encoding.ASCII.GetString(line.Slice(i, end - i)) : string.Empty;
            return new AtCommand(cmd, param, string.Empty);
        }
    }
}
