//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The identification header at the start of a BBC Micro paged (sideways) ROM image.
    /// </summary>
    /// <remarks>
    /// Layout from the BBC Microcomputer Advanced User Guide, chapter 15 "Paged ROMs". Offsets are
    /// from the start of the image, which the machine maps at <c>0x8000</c>:
    ///  - 00-02 JMP language entry.
    ///  - 03-05 JMP service entry.
    ///  - 06 ROM type byte.
    ///  - 07 copyright offset pointer (nn): the offset of the zero byte before the copyright message.
    ///  - 08 binary version number, ignored by the operating system.
    ///  - 09.. title string.
    ///  - vv.. optional version string, preceded by a zero byte.
    ///  - nn..nn+3 a zero byte, then '(' 'C' ')'; the copyright message runs from nn+1 to the next zero byte.
    ///
    /// The guide states that the copyright string is essential: the operating system recognises a
    /// ROM by it and ignores a ROM without it. <see cref="HasCopyrightMarker"/> reports that check.
    ///
    /// ROM type byte bits named by the guide: bit 7 = has a service entry, bit 6 = has a language
    /// entry offered for selection on a hard reset, bit 5 = a second processor relocation address
    /// follows the copyright message, bit 4 = Electron soft-key expansion (not used on the BBC
    /// Micro), bit 1 = must be set. That paragraph of the guide does not name the other low bits, so
    /// they are only shown in the raw byte.
    /// </remarks>
    public sealed class SidewaysRomHeader
    {
        /// <summary>
        /// Offset of the ROM type byte.
        /// </summary>
        public const int TypeOffset = 6;

        /// <summary>
        /// Offset of the copyright offset pointer.
        /// </summary>
        public const int CopyrightPointerOffset = 7;

        /// <summary>
        /// Offset of the binary version number.
        /// </summary>
        public const int VersionOffset = 8;

        /// <summary>
        /// Offset where the title string starts.
        /// </summary>
        public const int TitleOffset = 9;

        /// <summary>
        /// Type byte bit 7: the ROM has a service entry.
        /// </summary>
        public const byte TypeServiceEntry = 1 << 7;

        /// <summary>
        /// Type byte bit 6: the ROM has a language entry offered on a hard reset.
        /// </summary>
        public const byte TypeLanguageEntry = 1 << 6;

        /// <summary>
        /// Type byte bit 5: a second processor relocation address is provided.
        /// </summary>
        public const byte TypeTubeRelocation = 1 << 5;

        /// <summary>
        /// Type byte bit 1: must be set in every ROM.
        /// </summary>
        public const byte TypeRequiredBit = 1 << 1;

        /// <summary>
        /// Longest text taken from the header, so a damaged image cannot flood the display.
        /// </summary>
        private const int MaxTextLength = 64;

        /// <summary>
        /// Initializes a new <see cref="SidewaysRomHeader"/> from parsed fields.
        /// </summary>
        /// <param name="type">
        /// The ROM type byte.
        /// </param>
        /// <param name="version">
        /// The binary version number.
        /// </param>
        /// <param name="title">
        /// The title string.
        /// </param>
        /// <param name="versionText">
        /// The optional version string, or an empty string.
        /// </param>
        /// <param name="copyright">
        /// The copyright message starting with "(C)", or an empty string when the marker is missing.
        /// </param>
        /// <param name="hasCopyrightMarker">
        /// Whether the zero byte and "(C)" marker are at the copyright offset.
        /// </param>
        private SidewaysRomHeader(byte type, byte version, string title, string versionText, string copyright, bool hasCopyrightMarker)
        {
            Type = type;
            Version = version;
            Title = title;
            VersionText = versionText;
            Copyright = copyright;
            HasCopyrightMarker = hasCopyrightMarker;
        }

        /// <summary>
        /// Gets the ROM type byte (offset 6).
        /// </summary>
        public byte Type { get; }

        /// <summary>
        /// Gets the binary version number (offset 8).
        /// </summary>
        public byte Version { get; }

        /// <summary>
        /// Gets the title string.
        /// </summary>
        public string Title { get; }

        /// <summary>
        /// Gets the optional version string, or an empty string when the ROM has none.
        /// </summary>
        public string VersionText { get; }

        /// <summary>
        /// Gets the copyright message, beginning with "(C)", or an empty string.
        /// </summary>
        public string Copyright { get; }

        /// <summary>
        /// Gets a value indicating whether the zero byte and "(C)" marker are where the copyright pointer says.
        /// When it is not, the operating system ignores the ROM.
        /// </summary>
        public bool HasCopyrightMarker { get; }

        /// <summary>
        /// Gets a value indicating whether type bit 7 (service entry) is set.
        /// </summary>
        public bool HasServiceEntry => (Type & TypeServiceEntry) != 0;

        /// <summary>
        /// Gets a value indicating whether type bit 6 (language entry) is set.
        /// </summary>
        public bool HasLanguageEntry => (Type & TypeLanguageEntry) != 0;

        /// <summary>
        /// Gets a value indicating whether type bit 5 (second processor relocation address) is set.
        /// </summary>
        public bool HasTubeRelocation => (Type & TypeTubeRelocation) != 0;

        /// <summary>
        /// Reads the header from <paramref name="image"/>.
        /// </summary>
        /// <param name="image">
        /// The ROM image, starting at the byte mapped at <c>0x8000</c>.
        /// </param>
        /// <returns>
        /// The header, or <c>null</c> when <paramref name="image"/> is too short to hold one.
        /// </returns>
        public static SidewaysRomHeader? Read(byte[]? image)
        {
            if (image == null || image.Length <= TitleOffset)
            {
                return null;
            }

            byte type = image[TypeOffset];
            int copyrightAt = image[CopyrightPointerOffset];
            byte version = image[VersionOffset];

            // The title runs from offset 9 up to the first zero byte.
            int titleEnd = FindZero(image, TitleOffset);
            string title = Ascii(image, TitleOffset, titleEnd);

            bool hasMarker = copyrightAt + 3 < image.Length
                && image[copyrightAt] == 0x00
                && image[copyrightAt + 1] == (byte)'('
                && image[copyrightAt + 2] == (byte)'C'
                && image[copyrightAt + 3] == (byte)')';

            // The optional version string sits between the zero after the title and the copyright
            // marker. It exists only when that zero comes before the copyright pointer.
            string versionText = string.Empty;
            if (hasMarker && titleEnd < copyrightAt)
            {
                int versionEnd = FindZero(image, titleEnd + 1);
                if (versionEnd <= copyrightAt)
                {
                    versionText = Ascii(image, titleEnd + 1, versionEnd);
                }
            }

            string copyright = string.Empty;
            if (hasMarker)
            {
                copyright = Ascii(image, copyrightAt + 1, FindZero(image, copyrightAt + 1));
            }

            return new SidewaysRomHeader(type, version, title, versionText, copyright, hasMarker);
        }

        /// <summary>
        /// Finds the next zero byte.
        /// </summary>
        /// <param name="image">
        /// The ROM image.
        /// </param>
        /// <param name="start">
        /// Where to start looking.
        /// </param>
        /// <returns>
        /// The index of the zero byte, or the length of <paramref name="image"/> when there is none.
        /// </returns>
        private static int FindZero(byte[] image, int start)
        {
            for (int i = start; i < image.Length; i++)
            {
                if (image[i] == 0)
                {
                    return i;
                }
            }
            return image.Length;
        }

        /// <summary>
        /// Copies printable ASCII bytes into a string, showing anything else as a dot.
        /// </summary>
        /// <param name="image">
        /// The ROM image.
        /// </param>
        /// <param name="start">
        /// First byte.
        /// </param>
        /// <param name="end">
        /// One past the last byte.
        /// </param>
        /// <returns>
        /// The text, cut to <see cref="MaxTextLength"/> characters.
        /// </returns>
        private static string Ascii(byte[] image, int start, int end)
        {
            if (end - start > MaxTextLength)
            {
                end = start + MaxTextLength;
            }

            StringBuilder sb = new StringBuilder(end > start ? end - start : 0);
            for (int i = start; i < end; i++)
            {
                byte b = image[i];
                sb.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
            }
            return sb.ToString();
        }
    }
}
