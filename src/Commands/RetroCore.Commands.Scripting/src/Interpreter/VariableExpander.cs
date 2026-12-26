//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// Expands <c>%NAME%</c> occurrences in script text using a
    /// case-insensitive variable dictionary. Unknown names pass through
    /// unchanged so typos are visible to the user rather than silently
    /// resolving to empty.
    /// </summary>
    public static class VariableExpander
    {
        /// <summary>
        /// Return <paramref name="source"/> with every <c>%NAME%</c>
        /// occurrence replaced by the value from <paramref name="variables"/>.
        /// </summary>
        /// <param name="source">Text to expand.</param>
        /// <param name="variables">Case-insensitive variable map.</param>
        public static string Expand(string source, IReadOnlyDictionary<string, string> variables)
        {
            if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
            if (source.IndexOf('%') < 0) return source;

            StringBuilder sb = new StringBuilder(source.Length);
            int i = 0;
            while (i < source.Length)
            {
                char c = source[i];
                if (c != '%') { sb.Append(c); i++; continue; }

                int end = source.IndexOf('%', i + 1);
                if (end < 0)
                {
                    // Unmatched '%' — emit as-is.
                    sb.Append(source, i, source.Length - i);
                    break;
                }

                string name = source.Substring(i + 1, end - i - 1);
                if (name.Length == 0)
                {
                    // "%%" — emit one '%' and continue.
                    sb.Append('%');
                    i = end + 1;
                    continue;
                }

                if (variables.TryGetValue(name, out string? value))
                {
                    sb.Append(value);
                }
                else
                {
                    // Unknown name — pass through unchanged.
                    sb.Append(source, i, end - i + 1);
                }
                i = end + 1;
            }
            return sb.ToString();
        }
    }
}
