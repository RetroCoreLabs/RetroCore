//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// An EBCDIC code page for the host side of the unit-record devices: card decks typed as host
    /// text, and printer and punch output written as host text.
    /// </summary>
    /// <remarks>
    /// <para>The guest only ever sees EBCDIC bytes; this class is the host's choice of how to
    /// show them. The tables are built once from the .NET code-page encodings (037 US/Canada is
    /// the default; 1047, 500, 1140 and the other IBM EBCDIC pages work the same way).</para>
    /// <para>EBCDIC codes that the code page maps to a control character are written to host text
    /// as a space: the printer prints some unspecified graphic for them (GA24-3312-9 page 34,
    /// "If an undefined-graphic bit pattern is sent ... some graphic will generally be printed,
    /// but the actual graphic that will be printed is not specified"). That space is a chosen
    /// host value, not the printer's.</para>
    /// </remarks>
    public sealed class S370CodePage
    {
        private static readonly object s_providerLock = new object();
        private static bool s_providerRegistered;

        // EBCDIC byte to Unicode character.
        private readonly char[] _toUnicode = new char[256];

        // Unicode character (below U+0100) to EBCDIC byte, or -1 when the page has none.
        private readonly short[] _fromLatin1 = new short[256];

        /// <summary>
        /// The standard US/Canada EBCDIC code page.
        /// </summary>
        public const int Ibm037 = 37;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370CodePage"/> class.
        /// </summary>
        /// <param name="codePage">
        /// The code page number, for example 37 or 1047.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="codePage"/> is not a single-byte code page.
        /// </exception>
        public S370CodePage(int codePage)
        {
            EnsureProvider();
            Encoding encoding = Encoding.GetEncoding(codePage);
            if (!encoding.IsSingleByte)
            {
                throw new ArgumentException("Code page " + codePage + " is not a single-byte code page.", nameof(codePage));
            }

            CodePage = codePage;
            for (int i = 0; i < 256; i++)
            {
                _fromLatin1[i] = -1;
            }

            byte[] one = new byte[1];
            char[] chars = new char[2];
            for (int b = 0; b < 256; b++)
            {
                one[0] = (byte)b;
                int n = encoding.GetChars(one, 0, 1, chars, 0);
                char c = n == 1 ? chars[0] : '�';
                _toUnicode[b] = c;
                if (c < 256 && _fromLatin1[c] < 0)
                {
                    _fromLatin1[c] = (short)b;
                }
            }
        }

        /// <summary>
        /// Gets the code page 037 table, shared.
        /// </summary>
        public static S370CodePage Default { get; } = new S370CodePage(Ibm037);

        /// <summary>
        /// Gets the code page number.
        /// </summary>
        public int CodePage { get; }

        /// <summary>
        /// Gets the EBCDIC code of the space character in this code page.
        /// </summary>
        public byte Space => (byte)_fromLatin1[' '];

        /// <summary>
        /// Translate one EBCDIC byte to its Unicode character.
        /// </summary>
        /// <param name="ebcdic">
        /// The EBCDIC code.
        /// </param>
        /// <returns>
        /// The character.
        /// </returns>
        public char ToUnicode(byte ebcdic) => _toUnicode[ebcdic];

        /// <summary>
        /// Translate one EBCDIC byte to a character that can stand in host text: control codes
        /// become a space (see the class remarks).
        /// </summary>
        /// <param name="ebcdic">
        /// The EBCDIC code.
        /// </param>
        /// <returns>
        /// The printable character.
        /// </returns>
        public char ToPrintable(byte ebcdic)
        {
            char c = _toUnicode[ebcdic];
            if (c < ' ' || (c >= '\u007F' && c < ' ') || c == '�')
            {
                return ' ';
            }

            return c;
        }

        /// <summary>
        /// Translate one Unicode character to EBCDIC.
        /// </summary>
        /// <param name="c">
        /// The character.
        /// </param>
        /// <param name="ebcdic">
        /// The EBCDIC code, or 0 when the page has none.
        /// </param>
        /// <returns>
        /// False when the code page has no code for <paramref name="c"/>.
        /// </returns>
        public bool TryFromUnicode(char c, out byte ebcdic)
        {
            if (c < 256 && _fromLatin1[c] >= 0)
            {
                ebcdic = (byte)_fromLatin1[c];
                return true;
            }

            ebcdic = 0;
            return false;
        }

        /// <summary>
        /// Make the IBM code pages available; .NET only has them after the provider is registered.
        /// </summary>
        private static void EnsureProvider()
        {
            lock (s_providerLock)
            {
                if (!s_providerRegistered)
                {
                    Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                    s_providerRegistered = true;
                }
            }
        }
    }
}
