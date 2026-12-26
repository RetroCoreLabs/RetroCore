//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// What a machine's console port is connected to: a real serial port, a TCP peer, a file, or
    /// nothing.
    /// </summary>
    /// <remarks>
    /// <para>This is the settings form of a transport, the shape a window edits and a config file
    /// stores. The transport itself is built from the spec string this produces, so the window and
    /// <c>console.attach</c> end up in exactly the same place through exactly the same builder and
    /// validator. The spec string is derived and never stored as the truth: a field added later
    /// then costs nothing to read back, where a stored string would have to be re-parsed and could
    /// disagree with itself.</para>
    /// <para>Fields that do not belong to the chosen <see cref="Kind"/> are ignored rather than
    /// cleared, so switching a port to TCP and back does not lose which serial port it had.</para>
    /// </remarks>
    public sealed class PortBinding
    {
        /// <summary>
        /// Nothing is connected. The port is left for <c>console.attach</c>.
        /// </summary>
        public const string KindNone = "none";

        /// <summary>A real serial port of the host computer.</summary>
        public const string KindSerial = "serial";

        /// <summary>A TCP peer this end dials.</summary>
        public const string KindTcpClient = "tcp-client";

        /// <summary>A TCP port this end listens on.</summary>
        public const string KindTcpServer = "tcp-server";

        /// <summary>A file read into the machine.</summary>
        public const string KindFile = "file";

        /// <summary>A file the machine's output is captured to.</summary>
        public const string KindFileWrite = "file-write";

        /// <summary>A Hayes modem the guest dials with AT commands.</summary>
        public const string KindModem = "modem";

        /// <summary>Everything the machine emits is dropped.</summary>
        public const string KindNull = "null";

        /// <summary>The host's own standard input and output.</summary>
        public const string KindStdio = "stdio";

        /// <summary>
        /// Every kind a binding can have, in the order a window should offer them.
        /// </summary>
        public static readonly string[] AllKinds =
        {
            KindNone, KindSerial, KindTcpClient, KindTcpServer, KindFile, KindFileWrite,
            KindModem, KindNull, KindStdio,
        };

        /// <summary>
        /// What this port is connected to: one of the <c>Kind</c> constants. Defaults to
        /// <see cref="KindNone"/>.
        /// </summary>
        public string Kind { get; set; } = KindNone;

        /// <summary>
        /// Serial only: the host's port name, <c>COM11</c> or <c>/dev/ttyUSB0</c>.
        /// </summary>
        public string Device { get; set; } = string.Empty;

        /// <summary>
        /// Serial only: bit rate.
        /// </summary>
        public int Baud { get; set; } = 9600;

        /// <summary>
        /// Serial only: data bits, 5 to 8.
        /// </summary>
        public int DataBits { get; set; } = 8;

        /// <summary>
        /// Serial only: <c>None</c>, <c>Even</c>, <c>Odd</c>, <c>Mark</c> or <c>Space</c>.
        /// </summary>
        public string Parity { get; set; } = "None";

        /// <summary>
        /// Serial only: <c>One</c>, <c>OnePointFive</c> or <c>Two</c>.
        /// </summary>
        public string StopBits { get; set; } = "One";

        /// <summary>
        /// Serial only: <c>none</c>, <c>rtscts</c>, <c>xonxoff</c> or <c>dtr</c>.
        /// </summary>
        public string Flow { get; set; } = "none";

        /// <summary>
        /// TCP client only: the host to dial.
        /// </summary>
        public string Host { get; set; } = string.Empty;

        /// <summary>
        /// TCP only: the port to dial or listen on.
        /// </summary>
        public int TcpPort { get; set; }

        /// <summary>
        /// TCP only: true to carry bytes untouched, with no telnet IAC filtering.
        /// </summary>
        public bool Raw { get; set; }

        /// <summary>
        /// File only: the path.
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// True to attach this binding when the machine starts.
        /// </summary>
        public bool AutoAttach { get; set; } = true;

        /// <summary>
        /// True when the binding connects the port to something.
        /// </summary>
        public bool IsConnected => !string.Equals(Kind, KindNone, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The <c>console.attach</c> spec this binding describes.
        /// </summary>
        /// <returns>
        /// The spec, or an empty string when the binding connects to nothing.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the binding names a kind that does not exist.
        /// </exception>
        public string ToSpec()
        {
            switch ((Kind ?? string.Empty).ToLowerInvariant())
            {
                case KindNone:
                case "":
                    return string.Empty;
                case KindSerial:
                    return SerialSpec();
                case KindTcpClient:
                    return "tcp:client:" + Host + ":" + TcpPort.ToString(CultureInfo.InvariantCulture) + (Raw ? ":raw" : string.Empty);
                case KindTcpServer:
                    return "tcp:server:" + TcpPort.ToString(CultureInfo.InvariantCulture) + (Raw ? ":raw" : string.Empty);
                case KindFile:
                    return "file:" + Path;
                case KindFileWrite:
                    return "file-write:" + Path;
                case KindModem:
                    return "modem";
                case KindNull:
                    return "null";
                case KindStdio:
                    return "stdio";
                default:
                    throw new InvalidOperationException("Unknown port binding kind '" + Kind + "'.");
            }
        }

        /// <summary>
        /// Checks the binding by building the spec and handing it to the same validator
        /// <c>console.attach</c> uses.
        /// </summary>
        /// <param name="error">
        /// What is wrong with it, in the words the CLI would use, or null when it is sound.
        /// </param>
        /// <returns>
        /// True when the binding can be attached.
        /// </returns>
        public bool Validate(out string? error)
        {
            error = null;
            if (!IsConnected)
            {
                return true;
            }
            string spec;
            try
            {
                spec = ToSpec();
            }
            catch (InvalidOperationException ex)
            {
                error = ex.Message;
                return false;
            }
            return ConsoleTransportRegistry.TryParseSpec(spec, out error);
        }

        // Serial keeps its optional tail short: a spec names the format only when it is not 8N1,
        // and the flow control only when there is some, so what this writes for an ordinary line
        // reads exactly like the specs written before either field existed.
        private string SerialSpec()
        {
            string spec = "serial:" + Device + ":" + Baud.ToString(CultureInfo.InvariantCulture);
            string format = DataBits.ToString(CultureInfo.InvariantCulture) + ParityLetter() + StopBitsDigit();
            bool defaultFormat = string.Equals(format, "8N1", StringComparison.OrdinalIgnoreCase);
            bool defaultFlow = string.IsNullOrEmpty(Flow) || string.Equals(Flow, "none", StringComparison.OrdinalIgnoreCase);
            if (defaultFormat && defaultFlow)
            {
                return spec;
            }
            spec += ":" + format;
            if (!defaultFlow)
            {
                spec += ":" + Flow.ToLowerInvariant();
            }
            return spec;
        }

        private char ParityLetter()
        {
            string p = (Parity ?? string.Empty).Trim();
            if (p.Length == 0) return 'N';
            char c = char.ToUpperInvariant(p[0]);
            return c == 'E' || c == 'O' || c == 'M' || c == 'S' ? c : 'N';
        }

        private char StopBitsDigit()
        {
            string s = (StopBits ?? string.Empty).Trim();
            if (s.Equals("Two", StringComparison.OrdinalIgnoreCase) || s == "2") return '2';
            if (s.Equals("OnePointFive", StringComparison.OrdinalIgnoreCase) || s == "1.5") return '5';
            return '1';
        }
    }
}
