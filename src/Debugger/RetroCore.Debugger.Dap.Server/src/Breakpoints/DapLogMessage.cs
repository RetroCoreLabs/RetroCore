//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Common;

namespace RetroCore.Debugger.Dap.Server.Breakpoints
{
    /// <summary>
    /// The message of a break point that writes a line instead of stopping the machine.
    /// </summary>
    /// <remarks>
    /// <para>The text is sent as it is, except for the parts in curly brackets: each is an
    /// expression in the language of break point conditions
    /// (<see cref="DapConditionExpression"/>) and is replaced by its value, written as
    /// <c>0x</c> and sixteen-based digits (a negative value as a ten-based number).
    /// <c>at {PC}: A={A} word={[0x700]}</c> gives <c>at 0x601: A=0x3 word=0x12</c>.</para>
    /// <para>The text is read once, when the break point is set: an opening bracket without
    /// its closing one, empty brackets and an expression that cannot be read are refused then.
    /// A closing bracket on its own is ordinary text. There is no way to write an opening
    /// curly bracket as text.</para>
    /// <para>A part that cannot be worked out when the line is written (memory with no page
    /// behind it, a division by zero) is written as the expression and the reason, in
    /// brackets, and the rest of the line is written as usual.</para>
    /// </remarks>
    public sealed class DapLogMessage
    {
        // The line in order: _texts[i] is followed by the value of _expressions[i] when that
        // is not null.
        private readonly string[] _texts;
        private readonly DapConditionExpression?[] _expressions;

        private DapLogMessage(string text, string[] texts, DapConditionExpression?[] expressions)
        {
            Text = text;
            _texts = texts;
            _expressions = expressions;
        }

        /// <summary>The message as the client wrote it.</summary>
        public string Text { get; }

        /// <summary>Reads a message text.</summary>
        /// <param name="text">The message, with expressions in curly brackets.</param>
        /// <param name="message">Receives the message.</param>
        /// <param name="error">Receives what is wrong with the text.</param>
        /// <returns><see langword="false"/> when the text cannot be read.</returns>
        public static bool TryParse(string text, out DapLogMessage? message, out string error)
        {
            return TryParse(text, true, null, out message, out error);
        }

        /// <summary>Reads a message text for one machine.</summary>
        /// <param name="text">The message, with expressions in curly brackets.</param>
        /// <param name="countsInEights">True on a machine where a zero in front makes a number eight-based.</param>
        /// <param name="registers">Knows the register names, or null.</param>
        /// <param name="message">Receives the message.</param>
        /// <param name="error">Receives what is wrong with the text.</param>
        /// <returns><see langword="false"/> when the text cannot be read.</returns>
        public static bool TryParse(string text, bool countsInEights, IConditionValues? registers, out DapLogMessage? message, out string error)
        {
            message = null;
            error = "";
            List<string> texts = new List<string>();
            List<DapConditionExpression?> expressions = new List<DapConditionExpression?>();

            int position = 0;
            while (position < text.Length)
            {
                int open = text.IndexOf('{', position);
                if (open < 0)
                {
                    texts.Add(text.Substring(position));
                    expressions.Add(null);
                    position = text.Length;
                    break;
                }

                int close = text.IndexOf('}', open + 1);
                if (close < 0)
                {
                    error = "a '{' at position " + (open + 1).ToString(CultureInfo.InvariantCulture) + " has no '}' after it";
                    return false;
                }

                string inner = text.Substring(open + 1, close - open - 1);
                if (inner.Trim().Length == 0)
                {
                    error = "empty brackets at position " + (open + 1).ToString(CultureInfo.InvariantCulture);
                    return false;
                }
                if (!DapConditionExpression.TryParse(inner, countsInEights, registers, out DapConditionExpression? expression, out string problem))
                {
                    error = "'{" + inner + "}': " + problem;
                    return false;
                }

                texts.Add(text.Substring(position, open - position));
                expressions.Add(expression);
                position = close + 1;
            }

            message = new DapLogMessage(text, texts.ToArray(), expressions.ToArray());
            return true;
        }

        /// <summary>Adds the register names the expressions of the message use.</summary>
        /// <param name="names">The list to add to.</param>
        public void AddRegisterNames(List<string> names)
        {
            for (int i = 0; i < _expressions.Length; i++)
            {
                _expressions[i]?.AddRegisterNames(names);
            }
        }

        /// <summary>Writes the line with the values of now.</summary>
        /// <param name="values">Where the expressions read registers and memory.</param>
        /// <param name="shown">The number base the values are written in.</param>
        /// <returns>The line, without a line end.</returns>
        public string Format(IConditionValues values, NumberBase shown = NumberBase.Hex)
        {
            StringBuilder line = new StringBuilder(Text.Length + 16);
            for (int i = 0; i < _texts.Length; i++)
            {
                line.Append(_texts[i]);
                DapConditionExpression? expression = _expressions[i];
                if (expression == null)
                {
                    continue;
                }

                if (expression.TryEvaluate(values, out long value, out string problem))
                {
                    if (value < 0)
                    {
                        line.Append(value.ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        line.Append(NumberText.Format((ulong)value, shown));
                    }
                }
                else
                {
                    line.Append('{').Append(expression.Text).Append(": ").Append(problem).Append('}');
                }
            }
            return line.ToString();
        }
    }
}
