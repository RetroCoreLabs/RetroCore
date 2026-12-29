//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Help
{
    /// <summary>
    /// Makes help texts fit: one short line for a list, whole lines of a given width for a page.
    /// </summary>
    public static class HelpText
    {
        // A first sentence shorter than this says too little alone ("Tape: ...").
        private const int ShortestSentence = 12;

        /// <summary>
        /// Gives the first sentence of a description, cut at a word when it is still too long.
        /// </summary>
        /// <param name="description">The whole description.</param>
        /// <param name="width">The most characters.</param>
        /// <returns>One line of at most <paramref name="width"/> characters.</returns>
        public static string Short(string? description, int width)
        {
            string text = (description ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            int brackets = 0;
            for (int i = 0; i < text.Length - 1; i++)
            {
                if (text[i] == '(') brackets++;
                else if (text[i] == ')') brackets--;
                if (i < ShortestSentence || brackets > 0) continue;
                if (text[i + 1] != ' ' || (text[i] != '.' && text[i] != ':' && text[i] != ';')) continue;
                if (text[i] == '.' && IsShortForm(text, i)) continue;
                text = text.Substring(0, i);
                break;
            }

            text = text.TrimEnd('.');
            if (text.Length <= width) return text;
            if (width <= 3) return text.Substring(0, Math.Max(0, width));
            int cut = text.LastIndexOf(' ', width - 3);
            return text.Substring(0, cut > 0 ? cut : width - 3) + "...";
        }

        /// <summary>
        /// Breaks a text into lines no wider than a width, at the spaces between words.
        /// </summary>
        /// <remarks>
        /// A line's own indent is kept on the lines that follow it. A word wider than the width is cut.
        /// </remarks>
        /// <param name="text">The text, with its own line ends.</param>
        /// <param name="width">The most characters in a line.</param>
        /// <returns>The lines.</returns>
        public static List<string> Wrap(string text, int width)
        {
            ArgumentNullException.ThrowIfNull(text);
            if (width < 10) width = 10;
            List<string> lines = new List<string>();
            string[] source = text.Replace("\r", string.Empty, StringComparison.Ordinal).TrimEnd('\n').Split('\n');
            for (int i = 0; i < source.Length; i++) WrapLine(source[i].TrimEnd(), width, lines);
            return lines;
        }

        private static void WrapLine(string line, int width, List<string> lines)
        {
            int indent = 0;
            while (indent < line.Length && line[indent] == ' ') indent++;
            string margin = indent < width / 2 ? new string(' ', indent) : string.Empty;
            while (line.Length > width)
            {
                int cut = line.LastIndexOf(' ', width);
                if (cut <= margin.Length) cut = width;
                lines.Add(line.Substring(0, cut).TrimEnd());
                line = margin + line.Substring(cut).TrimStart();
            }

            lines.Add(line);
        }

        // "e.g." and "i.e." end no sentence.
        private static bool IsShortForm(string text, int dot)
        {
            return dot >= 2 && text[dot - 2] == '.';
        }
    }
}
