//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Common.Format
{
    /// <summary>
    /// Reads Intel HEX files as a program: what goes where, and the start address if the file has one.
    /// </summary>
    /// <remarks>
    /// The records are read by <see cref="IntelHexReader"/>, which also makes one flat block of them for a ROM.
    /// </remarks>
    [ProgramFileFormat("Intel HEX",
        Extensions = new[] { ".hex", ".ihx", ".ihex" },
        Processors = new[] { "8080", "Z80", "8051", "x86", "ND-100" })]
    public sealed class IntelHexProgramReader : ProgramFileReader
    {
        /// <inheritdoc/>
        public override bool Recognises(ReadOnlySpan<byte> file)
        {
            ReadOnlySpan<byte> text = file.TrimStart(" \t\r\n"u8);
            return text.Length >= 11 && text[0] == ':'
                && HexText.TryByte(text, 1, out _) && HexText.TryByte(text, 3, out _) && HexText.TryByte(text, 5, out _)
                && HexText.TryByte(text, 7, out byte type) && type <= 5;
        }

        /// <inheritdoc/>
        public override ProgramImage Read(byte[] file)
        {
            ArgumentNullException.ThrowIfNull(file);
            ProgramImage image = new ProgramImage(Format.Name);
            IntelHexReader.ReadRecords(Encoding.Latin1.GetString(file), image);
            return image;
        }
    }
}
