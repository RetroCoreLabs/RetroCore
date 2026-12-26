//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;

namespace RetroCore.Debugger.Dap.Protocol.Framing
{
    /// <summary>
    /// Reads a single DAP message body off a <see cref="Stream"/> using the
    /// Content-Length framing the DAP spec borrows from JSON-RPC / LSP:
    /// <code>
    /// Content-Length: 119\r\n
    /// \r\n
    /// {"seq":1,"type":"request","command":"initialize",...}
    /// </code>
    /// </summary>
    /// <remarks>
    /// <para>
    /// Blocking API — returns when exactly one message has been read, throws on
    /// malformed headers or stream EOF. Callers wanting non-blocking behaviour
    /// should wrap this in a dedicated read pump thread.
    /// </para>
    /// <para>
    /// Headers are parsed case-insensitively per HTTP conventions. Only the
    /// <c>Content-Length</c> header is required; other headers (if any) are
    /// tolerated and discarded. The body is read exactly <c>Content-Length</c>
    /// bytes regardless of trailing whitespace.
    /// </para>
    /// </remarks>
    public static class ContentLengthReader
    {
        private const string ContentLengthHeader = "Content-Length";

        /// <summary>
        /// Read a single Content-Length-framed message from <paramref name="stream"/>.
        /// Returns the raw JSON body bytes (caller is responsible for deserialising).
        /// </summary>
        /// <param name="stream">Readable stream positioned at the start of a message.</param>
        /// <returns>The body bytes — exactly <c>Content-Length</c> long.</returns>
        /// <exception cref="IOException">The stream ended mid-header or mid-body, or a header line was malformed.</exception>
        public static byte[] Read(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            int contentLength = -1;

            while (true)
            {
                string? line = ReadHeaderLine(stream);
                if (line == null) throw new IOException("Stream ended while reading DAP headers.");
                if (line.Length == 0) break;

                int colon = line.IndexOf(':');
                if (colon <= 0) throw new IOException("Malformed DAP header line (missing colon): " + line);

                string name = line.Substring(0, colon).Trim();
                string valueText = line.Substring(colon + 1).Trim();

                if (string.Equals(name, ContentLengthHeader, StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(valueText, out contentLength) || contentLength < 0)
                    {
                        throw new IOException("Malformed Content-Length: " + valueText);
                    }
                }
                // Unknown headers are tolerated per the spec.
            }

            if (contentLength < 0)
            {
                throw new IOException("DAP header block ended without a Content-Length.");
            }

            return ReadExactly(stream, contentLength);
        }

        private static string? ReadHeaderLine(Stream stream)
        {
            StringBuilder sb = new StringBuilder(64);
            int prev = -1;

            while (true)
            {
                int b = stream.ReadByte();
                if (b < 0)
                {
                    if (sb.Length == 0 && prev < 0) return null;
                    throw new IOException("Stream ended mid-header.");
                }

                if (prev == '\r' && b == '\n')
                {
                    // sb currently ends with '\r' — drop it.
                    sb.Length--;
                    return sb.ToString();
                }
                sb.Append((char)b);
                prev = b;
            }
        }

        private static byte[] ReadExactly(Stream stream, int count)
        {
            byte[] buf = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int n = stream.Read(buf, offset, count - offset);
                if (n <= 0) throw new IOException("Stream ended mid-body.");
                offset += n;
            }
            return buf;
        }
    }
}
