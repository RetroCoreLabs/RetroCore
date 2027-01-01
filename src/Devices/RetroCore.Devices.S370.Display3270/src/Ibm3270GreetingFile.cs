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

            throw new NotImplementedException("to be written from the description of the format above");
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
    }
}
