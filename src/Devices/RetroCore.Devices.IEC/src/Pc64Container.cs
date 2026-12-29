//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Helpers for the PC64 single-file container (<c>.P00</c>/<c>.S00</c>/<c>.U00</c>/
    /// <c>.R00</c>/<c>.D00</c>) — the wrapper old PC emulators used to store one
    /// Commodore file as one host file while preserving its real CBM name and type.
    /// </summary>
    /// <remarks>
    /// Layout (26-byte header, then the file data):
    ///  - bytes 0-7   — signature <c>"C64File"</c> + a <c>$00</c>.
    ///  - bytes 8-23  — the original 16-character CBM name, <c>$00</c>-padded.
    ///  - byte 24     — REL record size (0 for other types).
    ///  - byte 25     — reserved.
    ///
    /// For a PRG the data after the header begins with the usual 2-byte load address,
    /// so stripping the header yields exactly the bytes of a plain <c>.prg</c>. The
    /// file type is carried by the extension letter, not the header, so
    /// <see cref="TryGetTypeFromExtension"/> resolves it separately.
    /// </remarks>
    public static class Pc64Container
    {
        /// <summary>The fixed size of the PC64 header in bytes.</summary>
        public const int HeaderSize = 26;

        private const int NameOffset = 8;
        private const int NameLength = 16;

        // "C64File\0".
        private static readonly byte[] Signature = { 0x43, 0x36, 0x34, 0x46, 0x69, 0x6C, 0x65, 0x00 };

        /// <summary>
        /// Tests whether <paramref name="data"/> begins with a valid PC64 header (the
        /// <c>C64File</c> signature and at least a full header).
        /// </summary>
        /// <param name="data">The candidate bytes (a whole file or just its header).</param>
        /// <returns><c>true</c> when the bytes are a PC64 container.</returns>
        public static bool IsContainer(byte[]? data)
        {
            if (data == null || data.Length < HeaderSize)
            {
                return false;
            }
            for (int i = 0; i < Signature.Length; i++)
            {
                if (data[i] != Signature[i])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Reads the embedded CBM file name from a PC64 header.
        /// </summary>
        /// <param name="data">The container bytes (at least <see cref="HeaderSize"/>).</param>
        /// <returns>The embedded name, or an empty string when the bytes are not a container.</returns>
        public static string ReadName(byte[]? data)
        {
            if (!IsContainer(data))
            {
                return string.Empty;
            }

            // 16-byte name padded with $00 (or $A0 shifted-space). Stop at the first
            // padding byte and keep the PETSCII codes verbatim.
            StringBuilder sb = new StringBuilder(NameLength);
            for (int i = 0; i < NameLength; i++)
            {
                byte b = data![NameOffset + i];
                if (b == 0x00 || b == 0xA0)
                {
                    break;
                }
                sb.Append((char)b);
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Returns the file data with the PC64 header removed, or the input unchanged
        /// when it is not a container.
        /// </summary>
        /// <param name="data">The container bytes.</param>
        /// <returns>The raw CBM file bytes (for a PRG: load address + program).</returns>
        public static byte[] StripHeader(byte[] data)
        {
            if (!IsContainer(data))
            {
                return data;
            }
            if (data.Length <= HeaderSize)
            {
                return Array.Empty<byte>();
            }

            byte[] payload = new byte[data.Length - HeaderSize];
            Array.Copy(data, HeaderSize, payload, 0, payload.Length);
            return payload;
        }

        /// <summary>Puts the PC64 header in front of a file.</summary>
        /// <param name="name">The CBM name; characters after the 16th are left out.</param>
        /// <param name="data">The raw CBM file bytes.</param>
        /// <returns>The bytes of the container file.</returns>
        public static byte[] Wrap(string name, byte[] data)
        {
            byte[] container = new byte[HeaderSize + data.Length];
            Array.Copy(Signature, container, Signature.Length);
            for (int i = 0; i < NameLength && i < name.Length; i++)
            {
                container[NameOffset + i] = (byte)name[i];
            }
            Array.Copy(data, 0, container, HeaderSize, data.Length);
            return container;
        }

        /// <summary>The letter a file type has in a PC64 extension.</summary>
        /// <param name="type">The CBM file type.</param>
        /// <returns>P, S, U, R or D.</returns>
        public static char LetterOf(CbmFileType type)
        {
            switch (type)
            {
                case CbmFileType.PRG: return 'P';
                case CbmFileType.SEQ: return 'S';
                case CbmFileType.USR: return 'U';
                case CbmFileType.REL: return 'R';
                default: return 'D';
            }
        }

        /// <summary>
        /// Maps a PC64 file extension to its CBM type — a type letter (P/S/U/R/D)
        /// followed by a two-digit index, for example <c>.P00</c> or <c>.s12</c>.
        /// </summary>
        /// <param name="extension">The extension including the leading dot.</param>
        /// <param name="type">On success, the CBM file type.</param>
        /// <returns><c>true</c> when the extension is a PC64 container extension.</returns>
        public static bool TryGetTypeFromExtension(string? extension, out CbmFileType type)
        {
            type = CbmFileType.PRG;
            if (extension == null || extension.Length != 4 || extension[0] != '.')
            {
                return false;
            }
            if (!char.IsDigit(extension[2]) || !char.IsDigit(extension[3]))
            {
                return false;
            }

            switch (char.ToUpperInvariant(extension[1]))
            {
                case 'P': type = CbmFileType.PRG; return true;
                case 'S': type = CbmFileType.SEQ; return true;
                case 'U': type = CbmFileType.USR; return true;
                case 'R': type = CbmFileType.REL; return true;
                case 'D': type = CbmFileType.DEL; return true;
                default: return false;
            }
        }
    }
}
