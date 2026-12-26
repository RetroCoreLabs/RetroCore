//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Builds the <c>LOAD"$",8</c> directory program — the in-memory BASIC listing
    /// the drive sends back so the guest's <c>LIST</c> shows the disk contents.
    /// </summary>
    /// <remarks>
    /// The program is the classic CBM form: a <c>$0401</c> load address, a reverse
    /// header line carrying the disk name / ID / DOS type, one line per file (its
    /// block count as the line number, the quoted name and the three-letter type),
    /// a "BLOCKS FREE." footer line, and a zero link to terminate.
    /// </remarks>
    public static class CbmDirectory
    {
        private const byte ReverseOn = 0x12;
        private const byte Quote = 0x22;
        private const byte Space = 0x20;

        /// <summary>
        /// Build the directory program bytes for an image.
        /// </summary>
        /// <param name="image">The disk image to list.</param>
        /// <returns>The <c>LOAD"$"</c> program bytes (load address first).</returns>
        public static byte[] Build(IDiskImage image)
        {
            List<byte> p = new List<byte>(256);

            // Load address $0401.
            p.Add(0x01);
            p.Add(0x04);

            // Header line: line number 0, reverse disk name + id + dos type.
            List<byte> header = new List<byte>();
            header.Add(ReverseOn);
            header.Add(Quote);
            AppendPadded(header, image.DiskName, 16);
            header.Add(Quote);
            header.Add(Space);
            AppendAscii(header, image.DiskId);
            header.Add(Space);
            AppendAscii(header, image.DosType);
            EmitLine(p, 0, header);

            // One line per file.
            IReadOnlyList<CbmFileEntry> dir = image.Directory();
            for (int i = 0; i < dir.Count; i++)
            {
                CbmFileEntry entry = dir[i];
                List<byte> text = new List<byte>();
                AppendLeadingSpaces(text, entry.Blocks);
                text.Add(Quote);
                PetsciiHelper.AppendName(entry.Name, text);
                text.Add(Quote);
                // Pad the name field to 16, then the type column.
                for (int s = entry.Name.Length; s < 16; s++)
                {
                    text.Add(Space);
                }
                text.Add(Space);
                text.Add(entry.Closed ? Space : (byte)'*');
                AppendAscii(text, entry.TypeName);
                text.Add(entry.Locked ? (byte)'<' : Space);
                EmitLine(p, entry.Blocks, text);
            }

            // Footer: "BLOCKS FREE."
            List<byte> footer = new List<byte>();
            AppendAscii(footer, "BLOCKS FREE.");
            EmitLine(p, image.BlocksFree, footer);

            // Terminating zero link.
            p.Add(0x00);
            p.Add(0x00);

            return p.ToArray();
        }

        private static void EmitLine(List<byte> p, int lineNumber, List<byte> text)
        {
            // Next-line link (any non-zero address works — the loader relinks).
            p.Add(0x01);
            p.Add(0x01);
            // Line number = the block count (or 0 for the header).
            p.Add((byte)(lineNumber & 0xFF));
            p.Add((byte)((lineNumber >> 8) & 0xFF));
            // Line text + null terminator.
            for (int i = 0; i < text.Count; i++)
            {
                p.Add(text[i]);
            }
            p.Add(0x00);
        }

        private static void AppendLeadingSpaces(List<byte> sink, int blocks)
        {
            // Pad so the opening quote aligns regardless of the line-number width.
            int spaces = blocks < 10 ? 3 : blocks < 100 ? 2 : blocks < 1000 ? 1 : 0;
            for (int i = 0; i < spaces; i++)
            {
                sink.Add(Space);
            }
        }

        private static void AppendPadded(List<byte> sink, string text, int width)
        {
            int len = text.Length > width ? width : text.Length;
            for (int i = 0; i < len; i++)
            {
                sink.Add((byte)(char.ToUpperInvariant(text[i]) & 0xFF));
            }
            for (int i = len; i < width; i++)
            {
                sink.Add(Space);
            }
        }

        private static void AppendAscii(List<byte> sink, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                sink.Add((byte)(char.ToUpperInvariant(text[i]) & 0xFF));
            }
        }
    }
}
