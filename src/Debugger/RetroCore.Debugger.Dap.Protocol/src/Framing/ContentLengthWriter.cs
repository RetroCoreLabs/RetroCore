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
    /// Writes a DAP message body to a <see cref="Stream"/> using Content-Length
    /// framing. Counterpart to <see cref="ContentLengthReader"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Header bytes (the ASCII <c>Content-Length</c> line and the blank separator)
    /// are produced without allocating a temporary string when possible, by
    /// formatting directly into a stack-allocated span.
    /// </para>
    /// <para>
    /// Callers may call <see cref="Write(Stream, ReadOnlySpan{byte})"/>
    /// multiple times on the same stream; each call emits one complete message.
    /// </para>
    /// </remarks>
    public static class ContentLengthWriter
    {
        private static readonly byte[] s_contentLengthPrefix = Encoding.ASCII.GetBytes("Content-Length: ");
        private static readonly byte[] s_crlfCrlf = new byte[] { (byte)'\r', (byte)'\n', (byte)'\r', (byte)'\n' };

        /// <summary>
        /// Write <paramref name="body"/> to <paramref name="stream"/> prefixed with
        /// the Content-Length header.
        /// </summary>
        public static void Write(Stream stream, ReadOnlySpan<byte> body)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            // "Content-Length: " + N + "\r\n\r\n"
            Span<byte> numBuf = stackalloc byte[16];
            int numLen = WriteAsciiInt(body.Length, numBuf);

            stream.Write(s_contentLengthPrefix, 0, s_contentLengthPrefix.Length);
            stream.Write(numBuf.Slice(0, numLen));
            stream.Write(s_crlfCrlf, 0, s_crlfCrlf.Length);
            stream.Write(body);
        }

        /// <summary>Overload for callers that already have a <see cref="byte"/> array.</summary>
        public static void Write(Stream stream, byte[] body)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            Write(stream, new ReadOnlySpan<byte>(body));
        }

        private static int WriteAsciiInt(int value, Span<byte> dest)
        {
            // value is a byte count — always non-negative, always fits in int.
            if (value == 0)
            {
                dest[0] = (byte)'0';
                return 1;
            }

            int len = 0;
            int v = value;
            while (v > 0)
            {
                v /= 10;
                len++;
            }
            int write = value;
            for (int i = len - 1; i >= 0; i--)
            {
                dest[i] = (byte)('0' + (write % 10));
                write /= 10;
            }
            return len;
        }
    }
}
