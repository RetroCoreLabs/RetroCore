//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// One-shot Intel HEX → raw binary converter. Used at ROM bundle / import
    /// time, never at machine runtime — by convention, every <c>ROMs/</c>
    /// folder in this codebase contains only raw <c>.bin</c> images. Vintage
    /// dumps shipped in <see href="https://en.wikipedia.org/wiki/Intel_HEX">
    /// Intel HEX</see> format (e.g. <c>sun3_80_v3.0.3</c>) are converted
    /// up front and the resulting <c>.bin</c> is what ships in
    /// <c>ROMs/</c>.
    /// </summary>
    /// <remarks>
    /// <para>Supports the four record types we actually meet in retro ROM
    /// dumps:</para>
    /// <list type="bullet">
    ///   <item><description><b>00 — Data</b>: address + payload bytes.</description></item>
    ///   <item><description><b>01 — End of File</b>: marks the end of the record stream.</description></item>
    ///   <item><description><b>02 — Extended Segment Address</b>: shifts the next address window by <c>value shifted left by 4</c> (used by Sun's Intel HEX dumps).</description></item>
    ///   <item><description><b>04 — Extended Linear Address</b>: upper 16 bits of the next address window (used by 32-bit ROMs larger than 64 KB).</description></item>
    /// </list>
    /// <para>Records of type 03 (Start Segment Address) and 05 (Start Linear
    /// Address) play no part in the conversion, which only cares about the
    /// data layout; <see cref="IntelHexProgramReader"/> gives the start address.</para>
    /// <para>Gaps between data records are filled with <c>0xFF</c> by
    /// default, matching ROM-dump convention (erased flash reads 0xFF).
    /// Override via <see cref="ConvertToBinary(string,uint,uint,byte)"/>.</para>
    /// <para>Every parser error throws <see cref="FormatException"/> with the
    /// offending line included in the message.</para>
    /// </remarks>
    public static class IntelHexReader
    {
        /// <summary>
        /// Convert Intel HEX text to a raw binary image. The image starts at
        /// the lowest address seen in the records (typically 0) and runs to
        /// the highest address seen + 1 byte. Gaps are filled with
        /// <c>0xFF</c>.
        /// </summary>
        /// <param name="hexText">Full text of the Intel HEX file.</param>
        public static byte[] ConvertToBinary(string hexText)
            => ConvertToBinary(hexText, 0u, 0u, 0xFF);

        /// <summary>
        /// Convert with explicit output-window controls.
        /// </summary>
        /// <param name="hexText">Full text of the Intel HEX file.</param>
        /// <param name="forcedStartAddress">When greater than 0, output starts at this address regardless of the records' lowest address. Bytes below it are clipped.</param>
        /// <param name="forcedEndAddress">When greater than 0, output ends at this address (exclusive). Records past it are clipped.</param>
        /// <param name="gapFillByte">Byte used to fill gaps between data records (default <c>0xFF</c>).</param>
        public static byte[] ConvertToBinary(string hexText, uint forcedStartAddress, uint forcedEndAddress, byte gapFillByte)
        {
            if (hexText == null) throw new ArgumentNullException(nameof(hexText));

            // The parts stay in the order of the file, so a byte that comes twice has its last value.
            // Memory use is proportional to actual data, not to the address span - important because
            // some HEX files span multi-megabyte ranges with most of it empty.
            ProgramImage data = new ProgramImage("Intel HEX");
            ReadRecords(hexText, data);
            uint minAddress = uint.MaxValue;
            uint maxAddress = 0;
            for (int i = 0; i < data.Parts.Count; i++)
            {
                uint first = (uint)data.Parts[i].Address;
                uint last = first + (uint)data.Parts[i].Bytes.Length - 1;
                if (first < minAddress) minAddress = first;
                if (last > maxAddress) maxAddress = last;
            }

            if (minAddress == uint.MaxValue)
                return Array.Empty<byte>();             // No data records at all

            uint start = forcedStartAddress > 0 ? forcedStartAddress : minAddress;
            uint endExclusive = forcedEndAddress > 0 ? forcedEndAddress : (maxAddress + 1);
            if (endExclusive <= start)
                return Array.Empty<byte>();

            byte[] image = new byte[endExclusive - start];
            for (int i = 0; i < image.Length; i++) image[i] = gapFillByte;
            for (int i = 0; i < data.Parts.Count; i++)
            {
                ReadOnlySpan<byte> part = data.Parts[i].Bytes.Span;
                uint first = (uint)data.Parts[i].Address;
                for (int n = 0; n < part.Length; n++)
                {
                    uint address = first + (uint)n;
                    if (address >= start && address < endExclusive) image[address - start] = part[n];
                }
            }
            return image;
        }

        /// <summary>
        /// Reads all records into a program: the data, and the start address when the file has one.
        /// </summary>
        /// <param name="hexText">
        /// The text of the file.
        /// </param>
        /// <param name="image">
        /// The program that the records are added to.
        /// </param>
        internal static void ReadRecords(string hexText, ProgramImage image)
        {
            uint baseAddress = 0;                  // Set by record types 02 / 04
            int lineNum = 0;

            Span<byte> payload = stackalloc byte[255];
            string[] lines = hexText.Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                string line = lines[li].TrimEnd('\r').Trim();
                lineNum = li + 1;
                if (line.Length == 0) continue;
                if (line[0] != ':')
                    throw new FormatException($"line {lineNum}: Intel HEX record must start with ':' (got '{line[0]}')");

                // Smallest valid record: ':' + 2(count) + 4(addr) + 2(type) + 2(checksum) = 11 chars.
                if (line.Length < 11)
                    throw new FormatException($"line {lineNum}: record too short ({line.Length} chars)");

                int count = ParseHexByte(line, 1, lineNum);
                int addr = (ParseHexByte(line, 3, lineNum) << 8) | ParseHexByte(line, 5, lineNum);
                int type = ParseHexByte(line, 7, lineNum);

                int expectedLen = 1 + 2 + 4 + 2 + count * 2 + 2;
                if (line.Length < expectedLen)
                    throw new FormatException($"line {lineNum}: record length {line.Length} < expected {expectedLen} for count={count}");

                // Verify checksum: two's complement of sum of all bytes.
                int sum = count + (addr >> 8) + (addr & 0xFF) + type;
                for (int i = 0; i < count; i++)
                {
                    sum += ParseHexByte(line, 9 + i * 2, lineNum);
                }
                int gotChecksum = ParseHexByte(line, 9 + count * 2, lineNum);
                int wantChecksum = (-sum) & 0xFF;
                if (gotChecksum != wantChecksum)
                    throw new FormatException($"line {lineNum}: checksum mismatch (got 0x{gotChecksum:X2}, want 0x{wantChecksum:X2})");

                switch (type)
                {
                    case 0x00:                      // Data
                    {
                        uint abs = baseAddress + (uint)addr;
                        for (int i = 0; i < count; i++)
                        {
                            payload[i] = (byte)ParseHexByte(line, 9 + i * 2, lineNum);
                        }
                        image.AddLine(abs, payload.Slice(0, count));
                        break;
                    }
                    case 0x01:                      // EOF
                        return;
                    case 0x02:                      // Extended Segment Address (16-bit, << 4)
                    {
                        if (count != 2)
                            throw new FormatException($"line {lineNum}: record type 02 must carry exactly 2 bytes (got {count})");
                        int segment = (ParseHexByte(line, 9, lineNum) << 8) | ParseHexByte(line, 11, lineNum);
                        baseAddress = (uint)segment << 4;
                        break;
                    }
                    case 0x04:                      // Extended Linear Address (upper 16 bits)
                    {
                        if (count != 2)
                            throw new FormatException($"line {lineNum}: record type 04 must carry exactly 2 bytes (got {count})");
                        int upper = (ParseHexByte(line, 9, lineNum) << 8) | ParseHexByte(line, 11, lineNum);
                        baseAddress = (uint)upper << 16;
                        break;
                    }
                    case 0x03:                      // Start Segment Address: CS and IP of the 8086
                    case 0x05:                      // Start Linear Address: 32 bits
                    {
                        if (count != 4)
                            throw new FormatException($"line {lineNum}: record type {type:X2} must carry exactly 4 bytes (got {count})");
                        uint high = (uint)((ParseHexByte(line, 9, lineNum) << 8) | ParseHexByte(line, 11, lineNum));
                        uint low = (uint)((ParseHexByte(line, 13, lineNum) << 8) | ParseHexByte(line, 15, lineNum));
                        image.EntryPoint = type == 0x03 ? (high << 4) + low : (high << 16) | low;
                        image.EntrySegment = type == 0x03 ? (ushort)high : null;
                        break;
                    }
                    default:
                        throw new FormatException($"line {lineNum}: unknown Intel HEX record type 0x{type:X2}");
                }
            }
        }

        /// <summary>
        /// Convenience wrapper: read <paramref name="hexFilePath"/> from disk
        /// and return the converted binary image.
        /// </summary>
        public static byte[] ConvertFile(string hexFilePath)
        {
            string text = File.ReadAllText(hexFilePath);
            return ConvertToBinary(text);
        }

        /// <summary>
        /// Convert <paramref name="hexFilePath"/> on disk and write the
        /// resulting raw bytes to <paramref name="binFilePath"/>. Returns the
        /// converted image so callers don't have to re-read it.
        /// </summary>
        public static byte[] ConvertFileToBin(string hexFilePath, string binFilePath)
        {
            byte[] bytes = ConvertFile(hexFilePath);
            File.WriteAllBytes(binFilePath, bytes);
            return bytes;
        }

        private static int ParseHexByte(string line, int offset, int lineNum)
        {
            if (offset + 1 >= line.Length)
                throw new FormatException($"line {lineNum}: record truncated at offset {offset}");
            if (!byte.TryParse(line.AsSpan(offset, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
                throw new FormatException($"line {lineNum}: invalid hex byte '{line.Substring(offset, 2)}' at offset {offset}");
            return b;
        }
    }
}
