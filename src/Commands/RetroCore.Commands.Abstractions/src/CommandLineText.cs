//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>Builds command lines from parts that may hold anything, such as a file path.</summary>
    public static class CommandLineText
    {
        /// <summary>
        /// Makes one word of a text on a command line, whatever is in it: in quotes, with <c>\"</c> and
        /// <c>\\</c> as the command parser reads them. A line break becomes a space, because it would end
        /// the command and start another.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The word.</returns>
        public static string Quote(string text)
        {
            return "\"" + OneLine(text).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
        }

        /// <summary>Makes one line of a text: a line break would end the command and start another.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The line.</returns>
        public static string OneLine(string text) => text.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }
}
