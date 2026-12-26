//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// Minimal reader for UEF (Unified Emulator Format) cassette images — extracts
    /// the framed data bytes from the tape-data chunks.
    /// </summary>
    /// <remarks>
    /// UEF files are usually gzip-compressed. After decompression the format is a
    /// 12-byte header (<c>"UEF File!"</c> + NUL + minor/major version) followed by
    /// chunks of <c>id (2, LE) + length (4, LE) + data</c>.
    ///
    /// For high-level cassette emulation we only need the byte stream, which lives in:
    ///  - chunk <c>&amp;0100</c> "implicit start/stop bit tape data block" — the data
    ///    bytes are taken verbatim.
    ///  - chunk <c>&amp;0104</c> "defined tape format data block" — the first three
    ///    bytes are the format descriptor (data bits / parity / stop bits); the rest
    ///    are the data bytes.
    ///
    /// Tone / gap chunks (<c>&amp;0110</c>, <c>&amp;0111</c>, <c>&amp;0112</c>,
    /// <c>&amp;0116</c>, …) carry no data and are skipped — the HLE cassette inserts
    /// its own inter-block pacing.
    /// </remarks>
    public static class UefParser
    {
        private const int ChunkImplicitData = 0x0100;
        private const int ChunkDefinedData = 0x0104;

        /// <summary>
        /// Parse a UEF image (optionally gzip-compressed) and return the concatenated
        /// tape data bytes.
        /// </summary>
        /// <param name="raw">The raw UEF file contents.</param>
        /// <returns>The framed data bytes carried by the tape-data chunks.</returns>
        /// <exception cref="ArgumentException">Thrown when the data is not a UEF file.</exception>
        public static byte[] Parse(byte[] raw)
        {
            byte[] data = MaybeDecompress(raw);

            if (data.Length < 12 ||
                data[0] != 'U' || data[1] != 'E' || data[2] != 'F' || data[3] != ' ' ||
                data[4] != 'F' || data[5] != 'i' || data[6] != 'l' || data[7] != 'e' || data[8] != '!')
                throw new ArgumentException("Not a UEF file (missing 'UEF File!' signature).", nameof(raw));

            List<byte> output = new List<byte>(data.Length);
            int pos = 12;   // skip header (9-byte signature + NUL + 2 version bytes)

            while (pos + 6 <= data.Length)
            {
                int id = data[pos] | (data[pos + 1] << 8);
                long len = (uint)(data[pos + 2] | (data[pos + 3] << 8) | (data[pos + 4] << 16) | (data[pos + 5] << 24));
                pos += 6;
                if (pos + len > data.Length) break;   // truncated chunk

                int start = pos;
                int count = (int)len;
                switch (id)
                {
                    case ChunkImplicitData:
                        for (int i = 0; i < count; i++) output.Add(data[start + i]);
                        break;
                    case ChunkDefinedData:
                        // First 3 bytes are the format descriptor — the data follows.
                        for (int i = 3; i < count; i++) output.Add(data[start + i]);
                        break;
                    default:
                        break;   // tone / gap / metadata chunks carry no tape bytes
                }
                pos += count;
            }

            return output.ToArray();
        }

        /// <summary>Gunzip the data when it carries the gzip magic; otherwise return it unchanged.</summary>
        private static byte[] MaybeDecompress(byte[] raw)
        {
            if (raw.Length < 2 || raw[0] != 0x1F || raw[1] != 0x8B)
                return raw;

            using MemoryStream input = new MemoryStream(raw);
            using GZipStream gz = new GZipStream(input, CompressionMode.Decompress);
            using MemoryStream output = new MemoryStream();
            gz.CopyTo(output);
            return output.ToArray();
        }
    }
}
