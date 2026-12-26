//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroIO.Protocols.Tn3270;
using ScreenModel = RetroIO.Protocols.Tn3270.Display3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// Turns the printer buffer into printed text by the 3270 data stream mode printout rules of a
    /// 3287 on a 3274 (GA23-0061-2 pages 2-22 to 2-24; GA23-0059-4 Table 8-1). The text uses
    /// line feed for each line feed of the printer, form feed (U+000C) for a skip to the next form,
    /// and carriage return (U+000D) for a CR order, after which the next characters print over
    /// the same line.
    /// </summary>
    /// <remarks>
    /// The printer state that lasts from one printout to the next is whether the form stands at its
    /// first line: "The 3287 and 3289 will not skip a blank form" (page 2-24), so a valid FF there
    /// does not skip.
    /// </remarks>
    public sealed class Ibm3287Printout
    {
        /// <summary>The NL order, X'15'.</summary>
        public const byte NewLine = 0x15;

        /// <summary>The EM order, X'19'.</summary>
        public const byte EndOfMessage = 0x19;

        /// <summary>The FF order, X'0C'.</summary>
        public const byte FormFeed = 0x0C;

        /// <summary>The CR order, X'0D'.</summary>
        public const byte CarriageReturn = 0x0D;

        private readonly StringBuilder _text = new StringBuilder();

        // The form stands at its first print line ("forms must be loaded in the printer and
        // aligned to the print line where skipping should stop", page 2-24).
        private bool _atTopOfForm = true;

        /// <summary>
        /// Print the whole buffer as the WCC asks and return the text of that printout.
        /// </summary>
        /// <param name="buffer">The printer buffer.</param>
        /// <param name="wcc">The WCC of the write that started the printout; bits 2-3 give the format.</param>
        /// <param name="maxPrintPosition">The line length of an unformatted printout (132 or the operator's value).</param>
        /// <returns>The printed text.</returns>
        public string Print(ScreenModel buffer, byte wcc, int maxPrintPosition)
        {
            _text.Clear();

            // WCC bits 2 and 3 (X'30'): 00 unformatted, 01 = 40, 10 = 64, 11 = 80 positions per line
            // (GA23-0059-4 Table 8-1; GA23-0061-2 page 2-20 gives 40, 64 or 80).
            int format = (wcc >> 4) & 0x03;
            if (format == 0)
            {
                PrintUnformatted(buffer, maxPrintPosition);
            }
            else
            {
                PrintFormatted(buffer, format == 1 ? 40 : format == 2 ? 64 : 80);
            }

            return _text.ToString();
        }

        /// <summary>
        /// Formatted printout (page 2-23): the buffer is scanned one line of the format length at
        /// a time; a line feed after each printed line; nulls, attribute positions and characters
        /// of nonprint fields print as spaces inside a line, and a line made only of them is not
        /// printed and gets no line feed. NL, EM and CR are not executed and print as spaces
        /// (page 2-22: "by the 3230, 3262, 3268, 3287, and 3289 printers as a space character").
        /// </summary>
        /// <param name="buffer">The buffer.</param>
        /// <param name="length">The line length, 40, 64 or 80.</param>
        private void PrintFormatted(ScreenModel buffer, int length)
        {
            int size = buffer.Size;
            for (int start = 0; start < size; start += length)
            {
                int end = start + length < size ? start + length : size;
                bool onlyBlank = true;
                for (int a = start; a < end; a++)
                {
                    if (!IsBlank(buffer, a))
                    {
                        onlyBlank = false;
                        break;
                    }
                }

                if (onlyBlank)
                {
                    continue;
                }

                for (int a = start; a < end; a++)
                {
                    byte b = buffer.GetByte(a);
                    if (a == start && b == FormFeed && !buffer.IsFieldAttribute(a))
                    {
                        // A valid FF: in the first print position of a line, in a print or nonprint
                        // field; the form skips and the position prints as a space (page 2-23).
                        SkipToNextForm();
                        _text.Append(' ');
                        continue;
                    }

                    _text.Append(IsBlank(buffer, a) ? ' ' : Graphic(b));
                }

                LineFeed();
            }
        }

        /// <summary>
        /// Unformatted printout (pages 2-22, 2-23): from buffer location 0 to the end of the buffer
        /// or a valid EM; NL starts a new line; a line that reaches the maximum print position goes
        /// on to the next line by itself, and an NL right after that gives a second line feed (the
        /// 3287 "will perform two NL functions"); CR goes back to the left margin; at the end a
        /// final line feed, except when the EM stood in the first print position.
        /// </summary>
        /// <param name="buffer">The buffer.</param>
        /// <param name="maxPrintPosition">The line length.</param>
        /// <remarks>
        /// Nulls and attribute positions: page 2-23 says how they print only for a formatted
        /// printout. Here they print as spaces, and no line is left out; page 2-23's "continues
        /// until the last position of the buffer is printed" is read literally.
        /// </remarks>
        private void PrintUnformatted(ScreenModel buffer, int maxPrintPosition)
        {
            int size = buffer.Size;
            int column = 0;
            for (int a = 0; a < size; a++)
            {
                byte b = buffer.GetByte(a);
                bool attribute = buffer.IsFieldAttribute(a);

                // "The NL order is not executed when located in a nondisplay/nonprint field; it is
                // treated as an alphanumeric character and printed as a space" (page 2-22); the
                // same for EM and CR.
                bool order = !attribute && !InNonprintField(buffer, a);
                if (order && b == EndOfMessage)
                {
                    if (column != 0)
                    {
                        LineFeed();
                    }

                    return;
                }

                if (order && b == NewLine)
                {
                    LineFeed();
                    column = 0;
                    continue;
                }

                if (order && b == CarriageReturn)
                {
                    // CR: the next print position is the leftmost of the current line (page 2-23).
                    _text.Append('\r');
                    column = 0;
                    continue;
                }

                if (!attribute && b == FormFeed && column == 0)
                {
                    // A valid FF in the first print position, print or nonprint field (page 2-23).
                    SkipToNextForm();
                    _text.Append(' ');
                }
                else
                {
                    _text.Append(IsBlank(buffer, a) || b == FormFeed ? ' ' : Graphic(b));
                }

                column++;
                if (column == maxPrintPosition)
                {
                    // No NL before the end of the line: the printer does one itself (page 2-22).
                    LineFeed();
                    column = 0;
                }
            }

            // "At the end of each printout, a final line feed is executed so that the printer is
            // ready to start the next printout" (page 2-23).
            LineFeed();
        }

        /// <summary>A line feed: the form no longer stands at its first line.</summary>
        private void LineFeed()
        {
            _text.Append('\n');
            _atTopOfForm = false;
        }

        /// <summary>A valid FF: skip to the next form, unless the form is already at its first line.</summary>
        private void SkipToNextForm()
        {
            if (!_atTopOfForm)
            {
                _text.Append('\f');
                _atTopOfForm = true;
            }
        }

        /// <summary>
        /// True for a position that prints as a space and can make a line vanish on a formatted
        /// printout: a null, an attribute position, or any character in a nonprint field (page 2-23).
        /// </summary>
        /// <param name="buffer">The buffer.</param>
        /// <param name="address">The buffer address.</param>
        /// <returns>True for such a position.</returns>
        private static bool IsBlank(ScreenModel buffer, int address) =>
            buffer.IsFieldAttribute(address) || buffer.GetByte(address) == 0 || InNonprintField(buffer, address);

        /// <summary>True when the position is in a field whose attribute says nondisplay (nonprint).</summary>
        /// <param name="buffer">The buffer.</param>
        /// <param name="address">The buffer address.</param>
        /// <returns>True inside a nonprint field.</returns>
        private static bool InNonprintField(ScreenModel buffer, int address)
        {
            int fa = buffer.GetFieldAttributeFor(address);
            return fa >= 0 && (buffer.GetByte(fa) & FieldAttribute.DisplayMask) == FieldAttribute.NonDisplay;
        }

        /// <summary>The character for a buffer byte in code page 037; a byte with no character prints as a space.</summary>
        /// <param name="value">The byte.</param>
        /// <returns>The character.</returns>
        private static char Graphic(byte value)
        {
            char c = CodePage.Cp037.ToUnicode(value);
            return c == '\0' ? ' ' : c;
        }
    }
}
