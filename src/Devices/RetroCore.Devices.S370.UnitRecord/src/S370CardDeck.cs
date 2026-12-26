//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// Turns host files into 80-column card images and back. A card image is 80 EBCDIC bytes:
    /// what the 2540 reader puts in its buffer in Data Mode 1, one byte per column.
    /// </summary>
    /// <remarks>
    /// GA24-3312-9 page 20 "Data Mode 1 is used when translating the Extended BCD Card Code to and
    /// from the 8-bit EBCD Interchange Code". Every one of the 256 EBCDIC codes has a card code,
    /// so a deck held as EBCDIC images can be any deck that reads without a validity check.
    /// <para>A card can also be held in card image form (<see cref="CardImageBytes"/> bytes,
    /// GA21-9124-5 page 8 "Card Image Coding", the same as GA24-3312-9 page 20): two bytes a
    /// column, the odd byte rows 12, 11, 0, 1, 2, 3 in bits 2-7, the even byte rows 4-9 in bits
    /// 2-7, bits 0 and 1 zero. Such a card is read in data mode 2 on a 3505. Turning one form
    /// into the other uses the card code table <see cref="S370CardCode"/> (GX20-1850-3 panels
    /// 9-12); a card image column with an invalid punch pattern read in data mode 1 gives data
    /// check, and X'00' is sent for it (CHOSEN, see <see cref="S370CardCode.TryFromCardImage"/>).</para>
    /// </remarks>
    public static class S370CardDeck
    {
        /// <summary>
        /// Columns on a card.
        /// </summary>
        public const int Columns = 80;

        /// <summary>
        /// Bytes in a card held in card image form (data mode 2): two per column.
        /// </summary>
        public const int CardImageBytes = 160;

        /// <summary>
        /// Read a host text file as a deck: one line per card, translated to EBCDIC with
        /// <paramref name="codePage"/>, filled to 80 columns with blanks.
        /// </summary>
        /// <param name="path">
        /// The host file (UTF-8 or plain ASCII text).
        /// </param>
        /// <param name="codePage">
        /// The code page for the translation.
        /// </param>
        /// <returns>
        /// The cards in order.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when a line is longer than 80 characters or holds a character the code page
        /// cannot translate. A card has 80 columns; cutting the line would lose data silently.
        /// </exception>
        public static List<byte[]> FromTextFile(string path, S370CodePage codePage)
        {
            ArgumentNullException.ThrowIfNull(path);
            return FromText(File.ReadAllText(path, Encoding.UTF8), codePage);
        }

        /// <summary>
        /// Turn host text into a deck: one line per card (CR LF, LF or CR end a line).
        /// </summary>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="codePage">
        /// The code page for the translation.
        /// </param>
        /// <returns>
        /// The cards in order.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when a line is longer than 80 characters or holds a character the code page
        /// cannot translate.
        /// </exception>
        public static List<byte[]> FromText(string text, S370CodePage codePage)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(codePage);
            var cards = new List<byte[]>();
            int lineStart = 0;
            int lineNumber = 1;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\r' || c == '\n')
                {
                    cards.Add(MakeCard(text, lineStart, i - lineStart, codePage, lineNumber));
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    i++;
                    lineStart = i;
                    lineNumber++;
                    continue;
                }

                i++;
            }

            // A last line without an end of line is still a card; an empty tail is not.
            if (lineStart < text.Length)
            {
                cards.Add(MakeCard(text, lineStart, text.Length - lineStart, codePage, lineNumber));
            }

            return cards;
        }

        /// <summary>
        /// Read a host binary file of 160-byte card images in the data mode 2 layout (two bytes a
        /// column, six rows each in bits 2-7, GA21-9124-5 page 8).
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        /// <returns>
        /// The cards in order, 160 bytes each.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file length is not a whole number of cards, or a byte has bit 0 or 1
        /// set (there are only six rows in a half column).
        /// </exception>
        public static List<byte[]> FromCardImageFile(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            byte[] all = File.ReadAllBytes(path);
            if (all.Length % CardImageBytes != 0)
            {
                throw new InvalidDataException("Card image file " + path + " is " + all.Length + " bytes, not a whole number of 160-byte card images.");
            }

            for (int i = 0; i < all.Length; i++)
            {
                if ((all[i] & 0xC0) != 0)
                {
                    throw new InvalidDataException("Card image file " + path + " byte " + i + " is X'" + all[i].ToString("X2") + "': bits 0 and 1 must be zero (six rows a byte).");
                }
            }

            var cards = new List<byte[]>(all.Length / CardImageBytes);
            for (int at = 0; at < all.Length; at += CardImageBytes)
            {
                byte[] card = new byte[CardImageBytes];
                Array.Copy(all, at, card, 0, CardImageBytes);
                cards.Add(card);
            }

            return cards;
        }

        /// <summary>
        /// Read a host binary file of 80-byte EBCDIC card images.
        /// </summary>
        /// <param name="path">
        /// The host file.
        /// </param>
        /// <returns>
        /// The cards in order.
        /// </returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the file length is not a whole number of cards.
        /// </exception>
        public static List<byte[]> FromBinaryFile(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            byte[] all = File.ReadAllBytes(path);
            if (all.Length % Columns != 0)
            {
                throw new InvalidDataException("Card image file " + path + " is " + all.Length + " bytes, not a whole number of 80-byte cards.");
            }

            var cards = new List<byte[]>(all.Length / Columns);
            for (int at = 0; at < all.Length; at += Columns)
            {
                byte[] card = new byte[Columns];
                Array.Copy(all, at, card, 0, Columns);
                cards.Add(card);
            }

            return cards;
        }

        /// <summary>
        /// One line of text as one card.
        /// </summary>
        /// <param name="text">
        /// The whole text.
        /// </param>
        /// <param name="start">
        /// Index of the line's first character.
        /// </param>
        /// <param name="length">
        /// Characters in the line.
        /// </param>
        /// <param name="codePage">
        /// The code page.
        /// </param>
        /// <param name="lineNumber">
        /// The line number, for the error message.
        /// </param>
        /// <returns>
        /// The card image.
        /// </returns>
        private static byte[] MakeCard(string text, int start, int length, S370CodePage codePage, int lineNumber)
        {
            if (length > Columns)
            {
                throw new InvalidDataException("Line " + lineNumber + " has " + length + " characters; a card has 80 columns.");
            }

            byte[] card = new byte[Columns];
            byte space = codePage.Space;
            for (int col = 0; col < Columns; col++)
            {
                card[col] = space;
            }

            for (int k = 0; k < length; k++)
            {
                char c = text[start + k];
                if (!codePage.TryFromUnicode(c, out byte e))
                {
                    throw new InvalidDataException("Line " + lineNumber + " column " + (k + 1) + ": code page " + codePage.CodePage + " has no code for U+" + ((int)c).ToString("X4") + ".");
                }

                card[k] = e;
            }

            return card;
        }
    }
}
