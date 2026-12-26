//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.Text;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>Gives the value of one <c>$(NAME)</c> variable of a greeting file.</summary>
    /// <param name="name">The name between <c>$(</c> and <c>)</c>, case kept.</param>
    /// <param name="value">The value, when there is one.</param>
    /// <returns>True when the name has a value here.</returns>
    public delegate bool Ibm3270GreetingVariableLookup(string name, out string value);

    /// <summary>
    /// The greeting file TK5 ships (<c>herclogo.txt</c> at the root of the TK5 folder): the picture
    /// a TN3270 client is shown when it connects to a 3270 display station, drawn here the way the
    /// file's own format says.
    /// </summary>
    /// <remarks>
    /// <para>The format (the TK5 distribution's emulator documents it in its README for this file;
    /// read as a spec): one statement per line, the line end taken off. A line that does not start
    /// with <c>@</c> is text. The others are orders, case ignored, the order and its first value
    /// split at a space or tab:</para>
    /// <list type="bullet">
    ///   <item><description><c>@SBA row,column</c> moves the position (both from 0).</description></item>
    ///   <item><description><c>@SF [H][P][I]</c> sets the attribute of the next text: it starts as protected; H
    ///     adds intensified, P protected, I takes protected away.</description></item>
    ///   <item><description><c>@NL</c> goes to column 0 of the next row.</description></item>
    ///   <item><description><c>@ALIGN NONE|LEFT|RIGHT|CENTER</c>: with NONE each text follows on the same row
    ///     (the position moves past the text and one more); otherwise each text is put at column 0,
    ///     against the right edge or in the middle of its row, and the next goes on the next row.</description></item>
    /// </list>
    /// <para>Each text becomes one field: the attribute at the position, the text after it.
    /// <c>$(NAME)</c> in any line is replaced first; a name without a value here stays in the text
    /// as it is written (never blank) and is listed in <see cref="Ibm3270GreetingScreen.Unfilled"/>.
    /// An order the format does not have, or a bad value, stops the file: nothing of it is drawn,
    /// as the format's own reader drops the whole file then.</para>
    /// <para>The row and column are kept in one byte each, as the format's own reader keeps them
    /// (a value above 255 wraps), and CENTER or RIGHT of a text of 80 characters or more leaves
    /// the column at the text's length (RIGHT: at 0), as that reader does.</para>
    /// <para>The file's own information block: TK5's file starts with lines that show the emulator
    /// version, host, processors, LPAR and device number, then switches to <c>@ALIGN LEFT</c> for its
    /// picture. RetroCore shows its own block instead (<see cref="Ibm3270Greeting"/>), so with
    /// <c>skipInfoBlock</c> the text before the first <c>@ALIGN</c> other than NONE is not drawn;
    /// its orders still move the position, so the picture lands on the rows the file puts it on. A
    /// file with no such <c>@ALIGN</c> has no information block and is drawn whole.</para>
    /// </remarks>
    public static class Ibm3270GreetingFile
    {
        /// <summary>The name of the greeting file in a TK5 folder.</summary>
        public const string FileName = "herclogo.txt";

        private const int AlignNone = 0;
        private const int AlignLeft = 1;
        private const int AlignRight = 2;
        private const int AlignCenter = 3;

        /// <summary>
        /// Read a greeting file's lines. The bytes are taken one for one as characters (Latin-1), as
        /// the format's reader takes them; a carriage return before the line end is taken off too.
        /// </summary>
        /// <param name="path">The file.</param>
        /// <returns>The lines.</returns>
        /// <exception cref="System.IO.IOException">The file cannot be read.</exception>
        public static string[] ReadLines(string path) => System.IO.File.ReadAllLines(path, Encoding.Latin1);

        /// <summary>
        /// Draw a greeting file's lines on a greeting screen.
        /// </summary>
        /// <param name="lines">The file's lines, line ends taken off.</param>
        /// <param name="variables">The values of the <c>$(NAME)</c> variables.</param>
        /// <param name="screen">The screen to draw on.</param>
        /// <param name="skipInfoBlock">True to leave out the text before the first <c>@ALIGN</c> other than NONE (see the remarks).</param>
        /// <returns>True when the whole file was taken; false when it stopped at a bad line (nothing drawn, the reason in <see cref="Ibm3270GreetingScreen.Problems"/>).</returns>
        public static bool Draw(string[] lines, Ibm3270GreetingVariableLookup variables, Ibm3270GreetingScreen screen, bool skipInfoBlock)
        {
            ArgumentNullException.ThrowIfNull(lines);
            ArgumentNullException.ThrowIfNull(variables);
            ArgumentNullException.ThrowIfNull(screen);

            // The file is checked whole first: a bad order anywhere means none of it is drawn.
            for (int i = 0; i < lines.Length; i++)
            {
                string line = Resolve(lines[i], variables, null);
                if (line.Length > 0 && line[0] == '@' && !CheckOrder(line, out string error))
                {
                    screen.AddProblem("Greeting file line " + (i + 1).ToString(CultureInfo.InvariantCulture) + ": " + error + "; the file is not drawn.");
                    return false;
                }
            }

            byte attribute = Ibm3270GreetingScreen.Protected;
            int align = AlignNone;
            byte row = 0;
            byte column = 0;
            bool inInfoBlock = skipInfoBlock;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = Resolve(lines[i], variables, inInfoBlock ? null : screen);
                if (line.Length == 0 || line[0] != '@')
                {
                    switch (align)
                    {
                        case AlignLeft:
                            column = 0;
                            break;
                        case AlignRight:
                            column = (byte)line.Length;
                            column = column < Ibm3270GreetingScreen.Columns ? (byte)(Ibm3270GreetingScreen.Columns - column) : (byte)0;
                            break;
                        case AlignCenter:
                            column = (byte)line.Length;
                            if (column < Ibm3270GreetingScreen.Columns)
                            {
                                column = (byte)((Ibm3270GreetingScreen.Columns - column) / 2);
                            }

                            break;
                    }

                    if (!inInfoBlock)
                    {
                        screen.AddField(row, column, attribute, line);
                    }

                    if (align == AlignNone)
                    {
                        // The text and its attribute position.
                        column = (byte)(column + line.Length + 1);
                    }
                    else
                    {
                        column = 0;
                        row++;
                    }

                    continue;
                }

                SplitOrder(line, out string verb, out string rest);
                if (string.Equals(verb, "@SBA", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = rest.IndexOf(',', StringComparison.Ordinal);
                    row = (byte)LeadingNumber(rest.Substring(0, comma));
                    column = (byte)LeadingNumber(rest.Substring(comma + 1));
                }
                else if (string.Equals(verb, "@SF", StringComparison.OrdinalIgnoreCase))
                {
                    attribute = Ibm3270GreetingScreen.Protected;
                    for (int c = 0; c < rest.Length; c++)
                    {
                        char flag = char.ToUpperInvariant(rest[c]);
                        if (flag == 'H') attribute |= 0x08;
                        else if (flag == 'P') attribute |= Ibm3270GreetingScreen.Protected;
                        else attribute &= unchecked((byte)~Ibm3270GreetingScreen.Protected);   // 'I'; CheckOrder took nothing else
                    }
                }
                else if (string.Equals(verb, "@NL", StringComparison.OrdinalIgnoreCase))
                {
                    row++;
                    column = 0;
                }
                else
                {
                    // @ALIGN (CheckOrder took no other verb). No value means NONE.
                    align = AlignNone;
                    if (string.Equals(rest, "LEFT", StringComparison.OrdinalIgnoreCase)) align = AlignLeft;
                    else if (string.Equals(rest, "RIGHT", StringComparison.OrdinalIgnoreCase)) align = AlignRight;
                    else if (string.Equals(rest, "CENTER", StringComparison.OrdinalIgnoreCase)) align = AlignCenter;
                    if (align != AlignNone)
                    {
                        inInfoBlock = false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Replace every <c>$(NAME)</c> in a line by its value; a name without a value stays as it
        /// is written and is noted on the screen (when one is given).
        /// </summary>
        /// <param name="line">The line.</param>
        /// <param name="variables">The values.</param>
        /// <param name="screen">The screen that notes names without a value, or null to note nothing.</param>
        /// <returns>The line with the values in.</returns>
        public static string Resolve(string line, Ibm3270GreetingVariableLookup variables, Ibm3270GreetingScreen? screen)
        {
            int start = line.IndexOf("$(", StringComparison.Ordinal);
            if (start < 0)
            {
                return line;
            }

            StringBuilder text = new StringBuilder(line.Length + 32);
            int from = 0;
            while (start >= 0)
            {
                int end = line.IndexOf(')', start + 2);
                if (end < 0)
                {
                    break;
                }

                text.Append(line, from, start - from);
                string name = line.Substring(start + 2, end - start - 2);
                if (variables(name, out string value))
                {
                    text.Append(value);
                }
                else
                {
                    text.Append(line, start, end - start + 1);
                    screen?.AddUnfilled(name);
                }

                from = end + 1;
                start = line.IndexOf("$(", from, StringComparison.Ordinal);
            }

            text.Append(line, from, line.Length - from);
            return text.ToString();
        }

        /// <summary>Check one order line: a verb the format has, with the values it needs.</summary>
        /// <param name="line">The line, starting with <c>@</c>.</param>
        /// <param name="error">What is wrong.</param>
        /// <returns>True when it is good.</returns>
        private static bool CheckOrder(string line, out string error)
        {
            SplitOrder(line, out string verb, out string rest);
            error = string.Empty;
            if (string.Equals(verb, "@SBA", StringComparison.OrdinalIgnoreCase))
            {
                if (rest.Length == 0)
                {
                    error = "@SBA without its row,column";
                    return false;
                }

                if (rest.IndexOf(',', StringComparison.Ordinal) < 0)
                {
                    error = "@SBA without its column";
                    return false;
                }

                return true;
            }

            if (string.Equals(verb, "@SF", StringComparison.OrdinalIgnoreCase))
            {
                for (int c = 0; c < rest.Length; c++)
                {
                    char flag = char.ToUpperInvariant(rest[c]);
                    if (flag != 'H' && flag != 'P' && flag != 'I')
                    {
                        error = "@SF value '" + rest[c] + "' is not H, P or I";
                        return false;
                    }
                }

                return true;
            }

            if (string.Equals(verb, "@NL", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(verb, "@ALIGN", StringComparison.OrdinalIgnoreCase))
            {
                if (rest.Length == 0
                    || string.Equals(rest, "NONE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rest, "LEFT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rest, "RIGHT", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rest, "CENTER", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                error = "@ALIGN value '" + rest + "' is not NONE, LEFT, RIGHT or CENTER";
                return false;
            }

            error = "'" + verb + "' is not an order of the format (@SBA, @SF, @NL, @ALIGN)";
            return false;
        }

        /// <summary>Split an order line into its verb and first value, at spaces and tabs.</summary>
        /// <param name="line">The line.</param>
        /// <param name="verb">The first word.</param>
        /// <param name="rest">The second word, or empty.</param>
        private static void SplitOrder(string line, out string verb, out string rest)
        {
            int i = 0;
            while (i < line.Length && !IsBlank(line[i])) i++;
            verb = line.Substring(0, i);
            while (i < line.Length && IsBlank(line[i])) i++;
            int start = i;
            while (i < line.Length && !IsBlank(line[i])) i++;
            rest = line.Substring(start, i - start);
        }

        /// <summary>True for a space or a tab.</summary>
        /// <param name="c">The character.</param>
        /// <returns>True for a blank.</returns>
        private static bool IsBlank(char c) => c == ' ' || c == '\t';

        /// <summary>
        /// The number at the start of a text, 0 when there is none: leading blanks skipped, an
        /// optional sign, then digits up to the first other character (how the format's reader
        /// reads its row and column).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The number.</returns>
        private static int LeadingNumber(string text)
        {
            int i = 0;
            while (i < text.Length && IsBlank(text[i])) i++;
            bool negative = false;
            if (i < text.Length && (text[i] == '-' || text[i] == '+'))
            {
                negative = text[i] == '-';
                i++;
            }

            int value = 0;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9' && value < 100000)
            {
                value = (value * 10) + (text[i] - '0');
                i++;
            }

            return negative ? -value : value;
        }
    }
}
