//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// Reads Motorola S-record files: lines of hexadecimal text, each with an address and a check sum.
    /// </summary>
    /// <remarks>
    /// The record types, from Motorola's M68000 Family Programmer's Reference Manual, appendix C:
    ///  - S0: a heading; its text is not used.
    ///  - S1, S2, S3: data with an address of two, three or four bytes.
    ///  - S5: the number of data records so far; it must be right.
    ///  - S7, S8, S9: the end, with the start address in four, three or two bytes.
    /// S6, a count of three bytes, is not in the manual; some tools write it, and it is read as S5 is.
    /// </remarks>
    [ProgramFileFormat("Motorola S-record",
        Extensions = new[] { ".s19", ".s28", ".s37", ".srec", ".mot", ".sx" },
        Processors = new[] { "MC6800", "MC6809", "MC68000", "ND-100" })]
    public sealed class SRecordProgramReader : ProgramFileReader
    {
        /// <inheritdoc/>
        public override bool Recognises(ReadOnlySpan<byte> file)
        {
            ReadOnlySpan<byte> text = file.TrimStart(" \t\r\n"u8);
            return text.Length >= 10 && text[0] == 'S' && text[1] >= '0' && text[1] <= '9'
                && HexText.TryByte(text, 2, out byte count) && count >= 3
                && HexText.TryByte(text, 4, out _) && HexText.TryByte(text, 6, out _) && HexText.TryByte(text, 8, out _);
        }

        /// <inheritdoc/>
        public override ProgramImage Read(byte[] file)
        {
            ArgumentNullException.ThrowIfNull(file);
            ProgramImage image = new ProgramImage(Format.Name);
            Span<byte> record = stackalloc byte[256];
            ReadOnlySpan<byte> rest = file;
            int lineNumber = 0;
            int dataRecords = 0;
            while (!rest.IsEmpty)
            {
                ReadOnlySpan<byte> line = HexText.NextLine(ref rest);
                lineNumber++;
                if (line.IsEmpty) continue;
                if (line[0] != 'S' || line.Length < 4 || line[1] < '0' || line[1] > '9' || line[1] == '4')
                    throw Bad(lineNumber, "not an S-record");

                int type = line[1] - '0';
                if (!HexText.TryByte(line, 2, out byte count)) throw Bad(lineNumber, "the length is not a hexadecimal number");
                int addressBytes = type switch { 2 or 6 or 8 => 3, 3 or 7 => 4, _ => 2 };
                if (count < addressBytes + 1) throw Bad(lineNumber, "too short for its type");
                if (line.Length < 4 + count * 2) throw Bad(lineNumber, "shorter than its length says");

                int sum = count;
                for (int i = 0; i < count; i++)
                {
                    if (!HexText.TryByte(line, 4 + i * 2, out record[i])) throw Bad(lineNumber, "a byte is not a hexadecimal number");
                    sum += record[i];
                }
                // The check byte is the inverse of the sum of all bytes before it, so with it the sum is FF.
                if ((sum & 0xFF) != 0xFF) throw Bad(lineNumber, "wrong check sum");

                uint address = 0;
                for (int i = 0; i < addressBytes; i++) address = (address << 8) | record[i];
                switch (type)
                {
                    case 1:
                    case 2:
                    case 3:
                        image.AddLine(address, record.Slice(addressBytes, count - addressBytes - 1));
                        dataRecords++;
                        break;
                    case 5:
                    case 6:
                        int wanted = type == 5 ? dataRecords & 0xFFFF : dataRecords & 0xFFFFFF;
                        if (address != wanted) throw Bad(lineNumber, "it says " + address + " data records came before it, but " + dataRecords + " did");
                        break;
                    case 7:
                    case 8:
                    case 9:
                        image.EntryPoint = address;
                        return image;
                }
            }
            return image;
        }

        private static FormatException Bad(int line, string why) => new FormatException("line " + line + ": S-record: " + why);
    }
}
