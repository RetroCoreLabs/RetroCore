//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if !BROWSER
using System;
using System.IO.Ports;

namespace RetroCore.Transports.Tcp
{
    /// <summary>
    /// The three-character line format of a host serial port, "8N1" or "7E1" style: data bits,
    /// parity letter (N, E, O, M, S) and stop bits (1, 2, or 1.5 written as "5").
    /// </summary>
    /// <remarks>
    /// The emulated UART only moves bytes over a transport, so the format of the real port is the
    /// only place parity and word length exist. A far end that talks 7E1 while the port is open as
    /// 8N1 delivers every byte with its parity bit in bit 7 and rejects every byte we send.
    /// </remarks>
    public static class SerialLineFormat
    {
        /// <summary>
        /// The format used when none is given.
        /// </summary>
        public const string Default = "8N1";

        /// <summary>
        /// Parses a format such as "8N1" or "7E1".
        /// </summary>
        /// <param name="text">
        /// Data bits (5 to 8), a parity letter (N none, E even, O odd, M mark, S space) and stop bits
        /// (1 or 2, or 5 for one and a half). Case does not matter.
        /// </param>
        /// <param name="parity">
        /// The parity scheme.
        /// </param>
        /// <param name="dataBits">
        /// Data bits per frame.
        /// </param>
        /// <param name="stopBits">
        /// Stop bits per frame.
        /// </param>
        /// <returns>
        /// True when <paramref name="text"/> is a valid format.
        /// </returns>
        public static bool TryParse(string? text, out Parity parity, out int dataBits, out StopBits stopBits)
        {
            parity = Parity.None;
            dataBits = 8;
            stopBits = StopBits.One;
            if (text == null)
            {
                return false;
            }
            string t = text.Trim().ToUpperInvariant();
            if (t.Length != 3)
            {
                return false;
            }

            int bits = t[0] - '0';
            if (bits < 5 || bits > 8)
            {
                return false;
            }

            Parity p;
            switch (t[1])
            {
                case 'N': p = Parity.None; break;
                case 'E': p = Parity.Even; break;
                case 'O': p = Parity.Odd; break;
                case 'M': p = Parity.Mark; break;
                case 'S': p = Parity.Space; break;
                default: return false;
            }

            StopBits s;
            switch (t[2])
            {
                case '1': s = StopBits.One; break;
                case '2': s = StopBits.Two; break;
                case '5': s = StopBits.OnePointFive; break;
                default: return false;
            }

            parity = p;
            dataBits = bits;
            stopBits = s;
            return true;
        }

        /// <summary>
        /// Reads a flow-control word from a serial spec.
        /// </summary>
        /// <param name="text">
        /// One of "none", "rtscts", "xonxoff" or "dtr", in any case.
        /// </param>
        /// <param name="handshake">
        /// The scheme the word names, or <see cref="Handshake.None"/> when it names none.
        /// </param>
        /// <returns>
        /// True when the word is one of the four.
        /// </returns>
        /// <remarks>
        /// A serial line that names no flow control means none, which is what every spec written
        /// before this field existed means, so the default has to stay <see cref="Handshake.None"/>.
        /// "dtr" is the machine's own signal rather than a scheme the Windows driver knows, so it
        /// maps to none here; the machine reads its own DTR pin and decides for itself.
        /// </remarks>
        public static bool TryParseFlow(string? text, out Handshake handshake)
        {
            handshake = Handshake.None;
            string t = (text ?? string.Empty).Trim();
            if (t.Length == 0 || t.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;
            if (t.Equals("rtscts", StringComparison.OrdinalIgnoreCase)) { handshake = Handshake.RequestToSend; return true; }
            if (t.Equals("xonxoff", StringComparison.OrdinalIgnoreCase)) { handshake = Handshake.XOnXOff; return true; }
            if (t.Equals("dtr", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// Writes a flow-control word for a serial spec.
        /// </summary>
        /// <param name="handshake">
        /// The scheme.
        /// </param>
        /// <returns>
        /// For example "rtscts". <see cref="Handshake.None"/> gives "none".
        /// </returns>
        public static string FormatFlow(Handshake handshake)
        {
            switch (handshake)
            {
                case Handshake.RequestToSend: return "rtscts";
                case Handshake.XOnXOff: return "xonxoff";
                case Handshake.RequestToSendXOnXOff: return "rtscts";
                default: return "none";
            }
        }

        /// <summary>
        /// The three-character text for a format.
        /// </summary>
        /// <param name="parity">
        /// The parity scheme.
        /// </param>
        /// <param name="dataBits">
        /// Data bits per frame.
        /// </param>
        /// <param name="stopBits">
        /// Stop bits per frame.
        /// </param>
        /// <returns>
        /// For example "7E1".
        /// </returns>
        public static string Format(Parity parity, int dataBits, StopBits stopBits)
        {
            char p;
            switch (parity)
            {
                case Parity.Even: p = 'E'; break;
                case Parity.Odd: p = 'O'; break;
                case Parity.Mark: p = 'M'; break;
                case Parity.Space: p = 'S'; break;
                default: p = 'N'; break;
            }
            char s;
            switch (stopBits)
            {
                case StopBits.Two: s = '2'; break;
                case StopBits.OnePointFive: s = '5'; break;
                default: s = '1'; break;
            }
            return new string(new[] { (char)('0' + dataBits), p, s });
        }
    }
}
#endif
