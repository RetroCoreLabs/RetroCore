//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// Gives the value of one <c>$(NAME)</c> variable of a greeting file.
    /// </summary>
    /// <param name="name">
    /// The name between <c>$(</c> and <c>)</c>, case kept.
    /// </param>
    /// <param name="value">
    /// The value, when there is one.
    /// </param>
    /// <returns>
    /// True when the name has a value here.
    /// </returns>
    public delegate bool Ibm3270GreetingVariableLookup(string name, out string value);

    /// <summary>
    /// The greeting file TK5 ships (<c>herclogo.txt</c> at the root of the TK5 folder): the picture
    /// a TN3270 client is shown when it connects to a 3270 display station.
    /// </summary>
    /// <remarks>
    /// <para>The format: one statement per line, the line end taken off. A line that does not start
    /// with <c>@</c> is text. The others are orders, case ignored, the order and its first value
    /// split at a space or tab:</para>
    ///  - <c>@SBA row,column</c> moves the position (both from 0).
    ///  - <c>@SF [H][P][I]</c> sets the attribute of the next text: it starts as protected; H
    ///    adds intensified, P protected, I takes protected away. It holds until the next <c>@SF</c>.
    ///  - <c>@NL</c> goes to column 0 of the next row.
    ///  - <c>@ALIGN NONE|LEFT|RIGHT|CENTER</c>: with NONE each text follows on the same row
    ///    (the position moves past the text and one more); otherwise each text is put at column 0,
    ///    against the right edge or in the middle of its row, and the next goes on the next row.
    /// <para>Each text becomes one field: the attribute at the position, the text after it.
    /// <c>$(NAME)</c> in any line is replaced first; a name without a value here stays in the text
    /// as it is written (never blank) and is listed in <see cref="Ibm3270GreetingScreen.Unfilled"/>.
    /// An order the format does not have, or a bad value, stops the file: nothing of it is drawn.</para>
    /// <para>What the format does not say, and what is done here:</para>
    ///  - A text whose position is below the last row or right of the last column is left out
    ///    and listed in <see cref="Ibm3270GreetingScreen.Problems"/>; the rest of the file is drawn. In
    ///    the screen's buffer the column after the last is the first of the next row, so the text would
    ///    come out in a place the file did not ask for.
    ///  - A text longer than its row is cut at the row's end, for the same reason. It is
    ///    listed too, unless only blanks are lost.
    ///  - <c>@ALIGN RIGHT</c> puts the attribute as many columns from the right edge as the
    ///    text is long. The attribute takes a column itself, so the last character stands in the first
    ///    column of the next row, or is cut on the last row.
    ///  - A text too long to be put in the middle or at the right starts at column 0.
    ///  - Anything after <c>@NL</c> on its line is not looked at; more than the one value after
    ///    another order is a bad value.
    /// <para>The file's own information block: TK5's file starts with lines that show the emulator
    /// version, host, processors, LPAR and device number, then switches to <c>@ALIGN LEFT</c> for its
    /// picture. RetroCore shows its own block instead (<see cref="Ibm3270Greeting"/>), so with
    /// <c>skipInfoBlock</c> the text before the first <c>@ALIGN</c> other than NONE is not drawn;
    /// its orders still move the position, so the picture lands on the rows the file puts it on. A
    /// file with no such <c>@ALIGN</c> has no information block and is drawn whole.</para>
    /// </remarks>
    public static class Ibm3270GreetingFile
    {
        /// <summary>
        /// The name of the greeting file in a TK5 folder.
        /// </summary>
        public const string FileName = "herclogo.txt";

        /// <summary>
        /// Read a greeting file's lines. The bytes are taken one for one as characters (Latin-1); a
        /// carriage return before the line end is taken off too.
        /// </summary>
        /// <param name="path">
        /// The file.
        /// </param>
        /// <returns>
        /// The lines.
        /// </returns>
        /// <exception cref="System.IO.IOException">
        /// The file cannot be read.
        /// </exception>
        public static string[] ReadLines(string path) => System.IO.File.ReadAllLines(path, Encoding.Latin1);

        /// <summary>
        /// Draw a greeting file's lines on a greeting screen.
        /// </summary>
        /// <param name="lines">
        /// The file's lines, line ends taken off.
        /// </param>
        /// <param name="variables">
        /// The values of the <c>$(NAME)</c> variables.
        /// </param>
        /// <param name="screen">
        /// The screen to draw on.
        /// </param>
        /// <param name="skipInfoBlock">
        /// True to leave out the text before the first <c>@ALIGN</c> other than NONE (see the remarks).
        /// </param>
        /// <returns>
        /// True when the whole file was taken; false when it stopped at a bad line (nothing drawn, the reason in <see cref="Ibm3270GreetingScreen.Problems"/>).
        /// </returns>
        public static bool Draw(string[] lines, Ibm3270GreetingVariableLookup variables, Ibm3270GreetingScreen screen, bool skipInfoBlock)
        {
            ArgumentNullException.ThrowIfNull(lines);
            ArgumentNullException.ThrowIfNull(variables);
            ArgumentNullException.ThrowIfNull(screen);

            // All lines are read before anything is drawn, so that a bad line leaves the screen as it was.
            List<Step> steps = new List<Step>(lines.Length);
            int firstShown = 0;
            bool aligned = false;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!TryRead(lines[i], variables, screen, out Step step))
                {
                    screen.AddProblem("The greeting file is not drawn: line " + (i + 1).ToString(CultureInfo.InvariantCulture)
                        + " is not an order of its format with a good value: '" + lines[i] + "'.");
                    return false;
                }

                if (skipInfoBlock && !aligned && step.Kind == StepKind.Align && step.Align != Alignment.None)
                {
                    aligned = true;
                    firstShown = i;
                }

                steps.Add(step);
            }

            DrawSteps(steps, firstShown, variables, screen);
            return true;
        }

        /// <summary>
        /// Replace every <c>$(NAME)</c> in a line by its value; a name without a value stays as it
        /// is written and is noted on the screen (when one is given).
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="variables">
        /// The values.
        /// </param>
        /// <param name="screen">
        /// The screen that notes names without a value, or null to note nothing.
        /// </param>
        /// <returns>
        /// The line with the values in.
        /// </returns>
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

        /// <summary>
        /// Read one line.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="variables">
        /// The values of the variables.
        /// </param>
        /// <param name="screen">
        /// The screen that notes the names without a value in an order.
        /// </param>
        /// <param name="step">
        /// What the line asks for.
        /// </param>
        /// <returns>
        /// False when the line is an order that the format does not have, or has a bad value.
        /// </returns>
        private static bool TryRead(string line, Ibm3270GreetingVariableLookup variables, Ibm3270GreetingScreen screen, out Step step)
        {
            step = new Step { Kind = StepKind.Text, Text = line };
            if (!Resolve(line, variables, null).StartsWith('@'))
            {
                // Its variables are filled in when it is drawn: one that is not drawn asks for none.
                return true;
            }

            string order = Resolve(line, variables, screen);
            int split = order.AsSpan().IndexOfAny(' ', '\t');
            string name = split < 0 ? order : order.Substring(0, split);
            string value = split < 0 ? string.Empty : order.Substring(split).Trim();
            switch (name.ToUpperInvariant())
            {
                case "@SBA":
                    step.Kind = StepKind.Position;
                    return TryReadPosition(value, out step.Row, out step.Column);
                case "@SF":
                    step.Kind = StepKind.Attribute;
                    return TryReadAttribute(value, out step.Attribute);
                case "@NL":
                    step.Kind = StepKind.NewLine;
                    return true;
                case "@ALIGN":
                    step.Kind = StepKind.Align;
                    return TryReadAlignment(value, out step.Align);
                default:
                    return false;
            }
        }

        /// <summary>
        /// Read <c>row,column</c>. Whether it is on the screen is seen when a text is drawn there.
        /// </summary>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="row">
        /// The row.
        /// </param>
        /// <param name="column">
        /// The column.
        /// </param>
        /// <returns>
        /// False when it is not two numbers from 0 up.
        /// </returns>
        private static bool TryReadPosition(string value, out int row, out int column)
        {
            row = 0;
            column = 0;
            const NumberStyles Digits = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
            int comma = value.IndexOf(',', StringComparison.Ordinal);
            return comma > 0
                && int.TryParse(value.AsSpan(0, comma), Digits, CultureInfo.InvariantCulture, out row)
                && int.TryParse(value.AsSpan(comma + 1), Digits, CultureInfo.InvariantCulture, out column);
        }

        /// <summary>
        /// Read the letters of <c>@SF</c>, in the order they stand.
        /// </summary>
        /// <param name="value">
        /// The letters, or nothing.
        /// </param>
        /// <param name="attribute">
        /// The field attribute.
        /// </param>
        /// <returns>
        /// False when there is another letter.
        /// </returns>
        private static bool TryReadAttribute(string value, out byte attribute)
        {
            const byte Bright = Ibm3270GreetingScreen.ProtectedBright & ~Ibm3270GreetingScreen.Protected;
            attribute = Ibm3270GreetingScreen.Protected;
            for (int i = 0; i < value.Length; i++)
            {
                switch (char.ToUpperInvariant(value[i]))
                {
                    case 'H':
                        attribute |= Bright;
                        break;
                    case 'P':
                        attribute |= Ibm3270GreetingScreen.Protected;
                        break;
                    case 'I':
                        attribute &= unchecked((byte)~Ibm3270GreetingScreen.Protected);
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Read the word of <c>@ALIGN</c>.
        /// </summary>
        /// <param name="value">
        /// The word.
        /// </param>
        /// <param name="align">
        /// Where the next texts go.
        /// </param>
        /// <returns>
        /// False when it is another word, or none.
        /// </returns>
        private static bool TryReadAlignment(string value, out Alignment align)
        {
            align = Alignment.None;
            switch (value.ToUpperInvariant())
            {
                case "NONE":
                    return true;
                case "LEFT":
                    align = Alignment.Left;
                    return true;
                case "RIGHT":
                    align = Alignment.Right;
                    return true;
                case "CENTER":
                    align = Alignment.Center;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Follow the steps of a file and add its texts to the screen.
        /// </summary>
        /// <param name="steps">
        /// The steps.
        /// </param>
        /// <param name="firstShown">
        /// The first step whose text is drawn; a text before it only moves the position.
        /// </param>
        /// <param name="variables">
        /// The values of the variables.
        /// </param>
        /// <param name="screen">
        /// The screen.
        /// </param>
        private static void DrawSteps(List<Step> steps, int firstShown, Ibm3270GreetingVariableLookup variables, Ibm3270GreetingScreen screen)
        {
            int row = 0;
            int column = 0;
            byte attribute = Ibm3270GreetingScreen.Protected;
            Alignment align = Alignment.None;
            for (int i = 0; i < steps.Count; i++)
            {
                Step step = steps[i];
                switch (step.Kind)
                {
                    case StepKind.Position:
                        row = step.Row;
                        column = step.Column;
                        break;
                    case StepKind.Attribute:
                        attribute = step.Attribute;
                        break;
                    case StepKind.NewLine:
                        row = RowAfter(row);
                        column = 0;
                        break;
                    case StepKind.Align:
                        align = step.Align;
                        break;
                    default:
                        bool shown = i >= firstShown;
                        string text = Resolve(step.Text, variables, shown ? screen : null);
                        if (align != Alignment.None)
                        {
                            column = AlignedColumn(align, text.Length);
                        }

                        if (shown)
                        {
                            AddText(screen, row, column, attribute, text, align);
                        }

                        if (align != Alignment.None)
                        {
                            row = RowAfter(row);
                            column = 0;
                        }
                        else if (column < Ibm3270GreetingScreen.Columns)
                        {
                            // The attribute takes one position, the text the rest.
                            column += text.Length + 1;
                        }

                        break;
                }
            }
        }

        /// <summary>
        /// The next row. Below the screen it stays where it is, so that no file can make the number run over.
        /// </summary>
        /// <param name="row">
        /// The row.
        /// </param>
        /// <returns>
        /// The row after it.
        /// </returns>
        private static int RowAfter(int row) => row < Ibm3270GreetingScreen.Rows ? row + 1 : row;

        /// <summary>
        /// The column of the attribute of a text that is put left, right or in the middle.
        /// </summary>
        /// <param name="align">
        /// Where the text goes.
        /// </param>
        /// <param name="length">
        /// The length of the text.
        /// </param>
        /// <returns>
        /// The column.
        /// </returns>
        private static int AlignedColumn(Alignment align, int length)
        {
            int free = Math.Max(0, Ibm3270GreetingScreen.Columns - length);
            switch (align)
            {
                case Alignment.Right:
                    // An empty text still needs a column for its attribute.
                    return Math.Min(free, Ibm3270GreetingScreen.Columns - 1);
                case Alignment.Center:
                    return free / 2;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Add one text as a field, kept on its row (see the remarks of the class).
        /// </summary>
        /// <param name="screen">
        /// The screen.
        /// </param>
        /// <param name="row">
        /// The row.
        /// </param>
        /// <param name="column">
        /// The column of the attribute.
        /// </param>
        /// <param name="attribute">
        /// The attribute.
        /// </param>
        /// <param name="text">
        /// The text.
        /// </param>
        /// <param name="align">
        /// How the text was put there.
        /// </param>
        private static void AddText(Ibm3270GreetingScreen screen, int row, int column, byte attribute, string text, Alignment align)
        {
            if (row >= Ibm3270GreetingScreen.Rows || column >= Ibm3270GreetingScreen.Columns)
            {
                screen.AddProblem("A text of the greeting file at row " + row.ToString(CultureInfo.InvariantCulture) + ", column "
                    + column.ToString(CultureInfo.InvariantCulture) + " is outside the 24 by 80 screen and is left out: '" + text + "'.");
                return;
            }

            int room = Ibm3270GreetingScreen.Columns - column - 1;
            if (align == Alignment.Right && row < Ibm3270GreetingScreen.Rows - 1)
            {
                room++;
            }

            if (text.Length > room)
            {
                if (!text.AsSpan(room).IsWhiteSpace())
                {
                    screen.AddProblem("A text of the greeting file is too long for row " + row.ToString(CultureInfo.InvariantCulture)
                        + " and is cut there: '" + text + "'.");
                }

                text = text.Substring(0, room);
            }

            screen.AddField(row, column, attribute, text);
        }

        /// <summary>
        /// What a line of the file asks for.
        /// </summary>
        private enum StepKind
        {
            /// <summary>
            /// Draw a text.
            /// </summary>
            Text,

            /// <summary>
            /// Move the position.
            /// </summary>
            Position,

            /// <summary>
            /// Change the field attribute.
            /// </summary>
            Attribute,

            /// <summary>
            /// Go to the next row.
            /// </summary>
            NewLine,

            /// <summary>
            /// Change where texts are put on their row.
            /// </summary>
            Align,
        }

        /// <summary>
        /// Where a text is put on its row.
        /// </summary>
        private enum Alignment
        {
            /// <summary>
            /// At the position.
            /// </summary>
            None,

            /// <summary>
            /// At column 0.
            /// </summary>
            Left,

            /// <summary>
            /// Against the right edge.
            /// </summary>
            Right,

            /// <summary>
            /// In the middle.
            /// </summary>
            Center,
        }

        /// <summary>
        /// One line of the file, read. Only the fields of its kind are used.
        /// </summary>
        private struct Step
        {
            /// <summary>
            /// What the line asks for.
            /// </summary>
            public StepKind Kind;

            /// <summary>
            /// The text, its variables not filled in yet.
            /// </summary>
            public string Text;

            /// <summary>
            /// The row to go to.
            /// </summary>
            public int Row;

            /// <summary>
            /// The column to go to.
            /// </summary>
            public int Column;

            /// <summary>
            /// The field attribute.
            /// </summary>
            public byte Attribute;

            /// <summary>
            /// Where texts are put from here on.
            /// </summary>
            public Alignment Align;
        }
    }
}
