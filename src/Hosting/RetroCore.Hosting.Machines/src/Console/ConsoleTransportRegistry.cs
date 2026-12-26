//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Transports.Modem;
using RetroCore.Transports.Tcp;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Host-side FACTORY that turns a textual transport spec
    /// (<c>tcp:listen:2323</c>, <c>tcp:connect:host:23</c>, <c>null</c>,
    /// <c>stdio</c>) into a concrete <see cref="IConsoleTransport"/>. This is the
    /// one place that references the transport packages; the per-machine
    /// <see cref="RetroCore.Machines.Base.Console.CharacterDeviceManager"/>
    /// owns the attached-transport state (it deals only in the interface).
    /// </summary>
    /// <remarks>
    /// <para>A single port may have multiple transports attached at once
    /// — a Vt100 renderer in the host window AND a TCP listen socket
    /// relaying the same byte stream to a remote telnet client both
    /// subscribe to <see cref="IMachineConsole.OnByteOutput"/>.</para>
    /// <para>One instance per <c>retrocore-cli</c> process, registered in
    /// <c>ExtraServices</c> so <see cref="ConsoleCommandModule"/> can resolve it
    /// via ctor injection. It is stateless.</para>
    /// </remarks>
    public sealed class ConsoleTransportRegistry
    {
        /// <summary>
        /// Build a transport from a textual spec. The caller attaches it to a port
        /// through the machine's character-device manager.
        /// </summary>
        /// <param name="spec">Transport spec — see <see cref="TryParseSpec"/> for grammar.</param>
        /// <returns>The newly-created transport (not yet attached).</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="spec"/> doesn't parse.</exception>
        public IConsoleTransport Build(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec)) throw new ArgumentException("Transport spec is empty.", nameof(spec));
            return BuildTransport(spec, null);
        }

        /// <summary>
        /// Build a transport from a textual spec for one machine: a <c>modem</c> gets the machine's
        /// phone book (<see cref="RetroCore.Machines.Base.Console.CharacterDeviceManager.ModemPhoneBook"/>),
        /// so a listed number dialled through it calls the listed host and port, as the machine's own
        /// serial modems do.
        /// </summary>
        /// <param name="spec">Transport spec — see <see cref="TryParseSpec"/> for grammar.</param>
        /// <param name="devices">The machine's character devices, or null for no machine (no phone book).</param>
        /// <returns>The newly-created transport (not yet attached).</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="spec"/> doesn't parse.</exception>
        public IConsoleTransport Build(string spec, RetroCore.Machines.Base.Console.CharacterDeviceManager? devices)
        {
            if (string.IsNullOrWhiteSpace(spec)) throw new ArgumentException("Transport spec is empty.", nameof(spec));
            return BuildTransport(spec, devices?.ModemPhoneBook);
        }

        /// <summary>
        /// Parses a transport spec without instantiating. Useful for
        /// <c>kb.help</c>-style validation. Grammar:
        /// </summary>
        /// <remarks>
        /// Grammar:
        ///  - <c>tcp:server:PORT</c> (alias <c>tcp:listen:PORT</c>) — bind a TCP SERVER and accept an inbound client.
        ///  - <c>tcp:client:HOST:PORT</c> (alias <c>tcp:connect:HOST:PORT</c>) — dial out to a TCP peer with backoff.
        ///  - <c>serial:PORT[:BAUD[:FORMAT[:FLOW]]]</c> — a real host serial port (Windows COMn / Linux /dev/tty*). FORMAT is 8N1 style; FLOW is none, rtscts, xonxoff or dtr.
        ///  - <c>file:PATH</c> / <c>file-write:PATH</c> — stream a file in (e.g. a cassette) / capture output to a file.
        ///  - <c>modem</c> — a Hayes "WiFi modem"; the guest dials / answers over TCP with AT commands.
        ///  - <c>null</c> — drop every emitted byte (a sink to satisfy back-pressure).
        ///  - <c>stdio</c> — pipe to host <c>Console.In</c> / <c>Out</c> (mostly for tests).
        /// Appending <c>:raw</c> to a <c>tcp:*</c> spec disables RFC 854 telnet IAC filtering for binary 8-bit streams.
        /// </remarks>
        /// <param name="spec">Spec string.</param>
        /// <param name="error">Human-readable error message when the spec is malformed.</param>
        /// <returns><c>true</c> when the spec parses cleanly.</returns>
        public static bool TryParseSpec(string spec, out string? error)
        {
            try
            {
                IConsoleTransport probe = BuildTransport(spec, null);
                _ = probe.Name;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        // The flow-control field is one of four words. A baud is digits and a format is three
        // characters with a letter in the middle, so matching the words exactly is what keeps
        // "serial:COM7:19200" meaning what it has always meant.
        private static bool IsFlowWord(string text)
        {
            return text.Equals("none", StringComparison.OrdinalIgnoreCase)
                || text.Equals("rtscts", StringComparison.OrdinalIgnoreCase)
                || text.Equals("xonxoff", StringComparison.OrdinalIgnoreCase)
                || text.Equals("dtr", StringComparison.OrdinalIgnoreCase);
        }

        private static IConsoleTransport BuildTransport(string spec, ModemPhoneBook? phoneBook)
        {
            string trimmed = spec.Trim();
            if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            {
                return new NullTransport();
            }
            if (string.Equals(trimmed, "stdio", StringComparison.OrdinalIgnoreCase))
            {
                return new StdInOutTransport();
            }

            // modem — a Hayes "WiFi modem". Starts on a NullTransport carrier; the guest drives it
            // with AT commands: ATD<host>[:<port>] dials out (builds a TCP carrier), ATA / AT+SERVER
            // answer an incoming TCP connection. The modem owns its TCP carriers internally.
            if (string.Equals(trimmed, "modem", StringComparison.OrdinalIgnoreCase))
            {
                return new HayesModemTransport(new NullTransport(), phoneBook);
            }

            // file:<path> (stream a file IN — e.g. a cassette .tap) / file-write:<path> (capture
            // device output to a file). Matched before the ':'-split below because a Windows path
            // contains drive-letter colons (C:\…); take everything after the prefix as the path.
            if (trimmed.StartsWith("file-write:", StringComparison.OrdinalIgnoreCase))
            {
                return new FileTransport(trimmed.Substring("file-write:".Length), write: true);
            }
            if (trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                return new FileTransport(trimmed.Substring("file:".Length), write: false);
            }

            // serial:<port>[:<baud>] — a REAL host serial port (COM3 / /dev/ttyUSB0). The baud is
            // the OPTIONAL trailing numeric segment, taken via LastIndexOf so a Windows COMn or a
            // Linux /dev path (no embedded colon) parses cleanly; defaults to 9600.
            if (trimmed.StartsWith("serial:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = trimmed.Substring("serial:".Length);
                if (rest.Length == 0) throw new ArgumentException("serial expects 'serial:<port>[:<baud>[:<format>[:<flow>]]]'.", nameof(spec));
                string portName = rest;
                int baud = 9600;
                System.IO.Ports.Parity parity = System.IO.Ports.Parity.None;
                int dataBits = 8;
                System.IO.Ports.StopBits stopBits = System.IO.Ports.StopBits.One;
                System.IO.Ports.Handshake handshake = System.IO.Ports.Handshake.None;

                // Optional trailing flow control, a word rather than a number or a three-character
                // format, so it can never be mistaken for either. A spec that names no flow control
                // means none, which is what every spec written before this field existed means.
                int flowColon = rest.LastIndexOf(':');
                if (flowColon > 0)
                {
                    string flowTail = rest.Substring(flowColon + 1);
                    if (IsFlowWord(flowTail))
                    {
                        SerialLineFormat.TryParseFlow(flowTail, out handshake);
                        rest = rest.Substring(0, flowColon);
                        portName = rest;
                    }
                    else if (flowTail.Length > 0 && !char.IsDigit(flowTail[0]) && flowTail.Length != 3)
                    {
                        // A trailing word that is not a baud and not a format can only have been
                        // meant as flow control, so say what the four words are rather than let it
                        // fall through and fail as a port name.
                        throw new ArgumentException("serial flow control '" + flowTail + "' is not none, rtscts, xonxoff or dtr.", nameof(spec));
                    }
                }

                // Optional trailing line format, "7E1" style (a letter in the middle, so it can never
                // be mistaken for the baud number that may precede it).
                int lastColon = rest.LastIndexOf(':');
                if (lastColon > 0)
                {
                    string tail = rest.Substring(lastColon + 1);
                    if (tail.Length == 3 && !char.IsDigit(tail[1]))
                    {
                        if (!SerialLineFormat.TryParse(tail, out parity, out dataBits, out stopBits))
                        {
                            throw new ArgumentException("serial line format '" + tail + "' is not <data bits><parity><stop bits>, e.g. 8N1 or 7E1.", nameof(spec));
                        }
                        rest = rest.Substring(0, lastColon);
                        portName = rest;
                        lastColon = rest.LastIndexOf(':');
                    }
                }
                if (lastColon > 0 && int.TryParse(rest.Substring(lastColon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedBaud))
                {
                    portName = rest.Substring(0, lastColon);
                    baud = parsedBaud;
                }
                return new SerialPortTransport(portName, baud, parity, dataBits, stopBits, handshake);
            }

            // TCP SERVER:  tcp:server:<port>[:raw]          (alias: tcp:listen:…)  — bind + accept a client
            // TCP CLIENT:  tcp:client:<host>:<port>[:raw]   (alias: tcp:connect:…) — dial out to a peer
            string[] parts = trimmed.Split(':');
            if (parts.Length >= 3 && string.Equals(parts[0], "tcp", StringComparison.OrdinalIgnoreCase))
            {
                bool raw = string.Equals(parts[parts.Length - 1], "raw", StringComparison.OrdinalIgnoreCase);
                bool stripIac = !raw;
                int trailing = raw ? 1 : 0;

                // Server: listen on a local port for an inbound connection.
                if (string.Equals(parts[1], "server", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parts[1], "listen", StringComparison.OrdinalIgnoreCase))
                {
                    if (parts.Length - trailing != 3) throw new ArgumentException("tcp server expects 'tcp:server:<port>[:raw]'.", nameof(spec));
                    int port = int.Parse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture);
                    return new TcpListenTransport(port, stripIac);
                }
                // Client: dial out to a remote host:port.
                if (string.Equals(parts[1], "client", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(parts[1], "connect", StringComparison.OrdinalIgnoreCase))
                {
                    if (parts.Length - trailing != 4) throw new ArgumentException("tcp client expects 'tcp:client:<host>:<port>[:raw]'.", nameof(spec));
                    string host = parts[2];
                    int port = int.Parse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture);
                    return new TcpConnectTransport(host, port, stripIac);
                }
            }

            throw new ArgumentException("Unknown transport spec '" + spec + "'. Supported: tcp:server:<port>[:raw], tcp:client:<host>:<port>[:raw] (aka tcp:listen / tcp:connect), serial:<port>[:<baud>], file:<path>, file-write:<path>, modem, null, stdio.", nameof(spec));
        }
    }
}
