//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// One block of a help page: a heading, a paragraph, a list item, a code block or a table.
    /// </summary>
    public sealed class HelpBlock
    {
        private static readonly IReadOnlyList<HelpInline> s_noText = Array.Empty<HelpInline>();

        private static readonly IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpInline>>> s_noRows =
            Array.Empty<IReadOnlyList<IReadOnlyList<HelpInline>>>();

        private HelpBlock(HelpBlockKind kind)
        {
            Kind = kind;
        }

        /// <summary>
        /// Gets what the block is.
        /// </summary>
        public HelpBlockKind Kind { get; }

        /// <summary>
        /// Gets the level of a heading (1 is the largest) or of a list item (0 is the outer list).
        /// </summary>
        public int Level { get; private init; }

        /// <summary>
        /// Gets the number in front of a list item ("2."), or an empty string for a bullet.
        /// </summary>
        public string Number { get; private init; } = string.Empty;

        /// <summary>
        /// Gets the text of a heading, a paragraph or a list item.
        /// </summary>
        public IReadOnlyList<HelpInline> Text { get; private init; } = s_noText;

        /// <summary>
        /// Gets the lines of a code block, joined with line feeds.
        /// </summary>
        public string Code { get; private init; } = string.Empty;

        /// <summary>
        /// Gets the rows of a table, each a list of cells. The first row holds the headings.
        /// </summary>
        public IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpInline>>> Rows { get; private init; } = s_noRows;

        /// <summary>
        /// Makes a heading.
        /// </summary>
        /// <param name="level">1 for the page's own heading, 2 and up below it.</param>
        /// <param name="text">The text.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeHeading(int level, IReadOnlyList<HelpInline> text)
        {
            return new HelpBlock(HelpBlockKind.Heading) { Level = level, Text = text };
        }

        /// <summary>
        /// Makes a heading of plain text.
        /// </summary>
        /// <param name="level">1 for the page's own heading, 2 and up below it.</param>
        /// <param name="text">The text, taken as it stands.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeHeading(int level, string text)
        {
            return MakeHeading(level, Plain(text));
        }

        /// <summary>
        /// Makes a paragraph.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeParagraph(IReadOnlyList<HelpInline> text)
        {
            return new HelpBlock(HelpBlockKind.Paragraph) { Text = text };
        }

        /// <summary>
        /// Makes a paragraph of plain text.
        /// </summary>
        /// <param name="text">The text, taken as it stands.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeParagraph(string text)
        {
            return MakeParagraph(Plain(text));
        }

        /// <summary>
        /// Makes a list item.
        /// </summary>
        /// <param name="level">0 for the outer list, 1 for a list inside it.</param>
        /// <param name="number">The number with its full stop, or an empty string for a bullet.</param>
        /// <param name="text">The text.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeListItem(int level, string number, IReadOnlyList<HelpInline> text)
        {
            return new HelpBlock(HelpBlockKind.ListItem) { Level = level, Number = number, Text = text };
        }

        /// <summary>
        /// Makes a code block.
        /// </summary>
        /// <param name="code">The lines, joined with line feeds.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeCode(string code)
        {
            return new HelpBlock(HelpBlockKind.Code) { Code = code };
        }

        /// <summary>
        /// Makes a table.
        /// </summary>
        /// <param name="rows">The rows, the headings first.</param>
        /// <returns>The block.</returns>
        public static HelpBlock MakeTable(IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpInline>>> rows)
        {
            return new HelpBlock(HelpBlockKind.Table) { Rows = rows };
        }

        /// <summary>
        /// Makes the text of a block from a plain string.
        /// </summary>
        /// <param name="text">The text, taken as it stands.</param>
        /// <returns>The text as one piece.</returns>
        public static IReadOnlyList<HelpInline> Plain(string text)
        {
            return new[] { new HelpInline(HelpInlineKind.Text, text) };
        }
    }
}
