//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Machines.Base.Help
{
    /// <summary>
    /// Reads the part of Markdown the machine help uses.
    /// </summary>
    /// <remarks>
    /// Headings with <c>#</c>, paragraphs, bullet and numbered lists, tables, fenced code blocks, bold, italic,
    /// inline code, links and pictures. An HTML comment is left out, as GitHub does. Anything else is read as
    /// ordinary text, so a page never fails to open.
    /// </remarks>
    public static class HelpMarkdownReader
    {
        // From this many spaces in front, a list item belongs to a list inside another one: "- " is two characters wide.
        private const int InnerListIndent = 2;

        /// <summary>
        /// Reads a page.
        /// </summary>
        /// <param name="markdown">The Markdown text.</param>
        /// <returns>The blocks, top to bottom.</returns>
        public static IReadOnlyList<HelpBlock> Read(string markdown)
        {
            string[] lines = (markdown ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            List<HelpBlock> blocks = new List<HelpBlock>();
            int at = 0;
            while (at < lines.Length)
            {
                string line = lines[at];
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || IsComment(trimmed))
                {
                    at++;
                }
                else if (IsFence(trimmed))
                {
                    at = ReadCode(lines, at, blocks);
                }
                else if (HeadingLevel(trimmed) is int level and > 0)
                {
                    blocks.Add(HelpBlock.MakeHeading(level, ReadInlines(trimmed.Substring(level).Trim())));
                    at++;
                }
                else if (trimmed[0] == '|')
                {
                    at = ReadTable(lines, at, blocks);
                }
                else
                {
                    at = ReadText(lines, at, blocks);
                }
            }

            return blocks;
        }

        /// <summary>
        /// Reads the bold, italic, code, link and picture marks of one text.
        /// </summary>
        /// <param name="text">The text of a paragraph, a list item, a heading or a table cell.</param>
        /// <returns>The pieces, left to right.</returns>
        public static IReadOnlyList<HelpInline> ReadInlines(string text)
        {
            List<HelpInline> pieces = new List<HelpInline>();
            StringBuilder plain = new StringBuilder();
            int at = 0;
            while (at < text.Length)
            {
                if (text[at] == '\\' && at + 1 < text.Length && (char.IsPunctuation(text[at + 1]) || char.IsSymbol(text[at + 1])))
                {
                    plain.Append(text[at + 1]);
                    at += 2;
                    continue;
                }

                HelpInline? piece = ReadMark(text, at, out int length);
                if (length == 0)
                {
                    plain.Append(text[at]);
                    at++;
                    continue;
                }

                if (piece != null)
                {
                    AddPlain(pieces, plain);
                    pieces.Add(piece);
                }

                at += length;
            }

            AddPlain(pieces, plain);
            return pieces;
        }

        /// <summary>
        /// Says whether a line starts or ends a code block.
        /// </summary>
        /// <param name="line">The line without the spaces in front.</param>
        /// <returns><see langword="true"/> when it does.</returns>
        internal static bool IsFence(string line)
        {
            return line.StartsWith("```", StringComparison.Ordinal);
        }

        private static void AddPlain(List<HelpInline> pieces, StringBuilder plain)
        {
            if (plain.Length == 0) return;
            pieces.Add(new HelpInline(HelpInlineKind.Text, plain.ToString()));
            plain.Clear();
        }

        // One mark at a place in the text. Length 0: no mark there. A null piece with a length: something left out.
        private static HelpInline? ReadMark(string text, int at, out int length)
        {
            length = 0;
            switch (text[at])
            {
                case '<':
                    if (string.CompareOrdinal(text, at, "<!--", 0, 4) == 0)
                    {
                        int end = text.IndexOf("-->", at, StringComparison.Ordinal);
                        if (end >= 0) length = end + 3 - at;
                    }

                    return null;
                case '`':
                    return Enclosed(text, at, "`", HelpInlineKind.Code, out length);
                case '*':
                    HelpInline? bold = Enclosed(text, at, "**", HelpInlineKind.Bold, out length);
                    return bold ?? Enclosed(text, at, "*", HelpInlineKind.Italic, out length);
                case '!':
                    return at + 1 < text.Length && text[at + 1] == '[' ? Link(text, at, 1, HelpInlineKind.Picture, out length) : null;
                case '[':
                    return Link(text, at, 0, HelpInlineKind.Link, out length);
                default:
                    return null;
            }
        }

        private static HelpInline? Enclosed(string text, int at, string mark, HelpInlineKind kind, out int length)
        {
            length = 0;
            if (string.CompareOrdinal(text, at, mark, 0, mark.Length) != 0) return null;
            int start = at + mark.Length;
            if (start >= text.Length || (kind != HelpInlineKind.Code && text[start] == ' ')) return null;
            int end = text.IndexOf(mark, start, StringComparison.Ordinal);
            if (end <= start) return null;
            length = end + mark.Length - at;
            string inside = text.Substring(start, end - start);
            return new HelpInline(kind, kind == HelpInlineKind.Code ? inside : PlainText(inside));
        }

        private static HelpInline? Link(string text, int at, int skip, HelpInlineKind kind, out int length)
        {
            length = 0;
            int middle = text.IndexOf("](", at, StringComparison.Ordinal);
            if (middle < 0) return null;
            int end = text.IndexOf(')', middle);
            if (end < 0) return null;
            length = end + 1 - at;
            int start = at + skip + 1;
            return new HelpInline(kind, PlainText(text.Substring(start, middle - start)), text.Substring(middle + 2, end - middle - 2));
        }

        // Marks inside a bold text or a link: only their text is kept ("**the `ok` prompt**").
        private static string PlainText(string text)
        {
            return text.Replace("`", string.Empty, StringComparison.Ordinal);
        }

        private static bool IsComment(string trimmed)
        {
            return trimmed.StartsWith("<!--", StringComparison.Ordinal)
                && trimmed.IndexOf("-->", StringComparison.Ordinal) == trimmed.Length - 3;
        }

        private static int HeadingLevel(string trimmed)
        {
            int level = 0;
            while (level < trimmed.Length && trimmed[level] == '#') level++;
            return level > 0 && level < trimmed.Length && trimmed[level] == ' ' ? level : 0;
        }

        private static int Indent(string line)
        {
            int spaces = 0;
            while (spaces < line.Length && line[spaces] == ' ') spaces++;
            return spaces;
        }

        private static int ReadCode(string[] lines, int at, List<HelpBlock> blocks)
        {
            // A code block inside a list item stands as deep as the item's text; that depth is not part of the code.
            int indent = Indent(lines[at]);
            StringBuilder code = new StringBuilder();
            at++;
            bool first = true;
            while (at < lines.Length && !IsFence(lines[at].Trim()))
            {
                if (!first) code.Append('\n');
                first = false;
                code.Append(lines[at].Substring(Math.Min(indent, Indent(lines[at]))));
                at++;
            }

            blocks.Add(HelpBlock.MakeCode(code.ToString()));
            return at + 1;
        }

        private static int ReadTable(string[] lines, int at, List<HelpBlock> blocks)
        {
            List<IReadOnlyList<IReadOnlyList<HelpInline>>> rows = new List<IReadOnlyList<IReadOnlyList<HelpInline>>>();
            int columns = 0;
            while (at < lines.Length && lines[at].TrimStart().StartsWith('|'))
            {
                List<string> cells = SplitRow(lines[at].Trim());
                if (rows.Count != 1 || !IsRuler(cells))
                {
                    if (rows.Count == 0) columns = cells.Count;
                    List<IReadOnlyList<HelpInline>> row = new List<IReadOnlyList<HelpInline>>(columns);
                    for (int i = 0; i < columns; i++)
                    {
                        row.Add(ReadInlines(i < cells.Count ? cells[i] : string.Empty));
                    }

                    rows.Add(row);
                }

                at++;
            }

            blocks.Add(HelpBlock.MakeTable(rows));
            return at;
        }

        private static List<string> SplitRow(string row)
        {
            List<string> cells = new List<string>();
            StringBuilder cell = new StringBuilder();
            for (int i = 1; i < row.Length; i++)
            {
                if (row[i] == '\\' && i + 1 < row.Length && row[i + 1] == '|')
                {
                    cell.Append('|');
                    i++;
                }
                else if (row[i] == '|')
                {
                    cells.Add(cell.ToString().Trim());
                    cell.Clear();
                }
                else
                {
                    cell.Append(row[i]);
                }
            }

            // A row may leave out its last bar.
            if (cell.ToString().Trim().Length > 0) cells.Add(cell.ToString().Trim());
            return cells;
        }

        // The line of dashes under the headings.
        private static bool IsRuler(List<string> cells)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i].Trim('-', ':', ' ').Length > 0) return false;
            }

            return true;
        }

        // A paragraph or a list item, with the lines that carry on with it.
        private static int ReadText(string[] lines, int at, List<HelpBlock> blocks)
        {
            string first = lines[at];
            bool isItem = TryReadItem(first, out string number, out string rest);
            StringBuilder text = new StringBuilder(isItem ? rest : first.Trim());
            at++;
            while (at < lines.Length && CarriesOn(lines[at]))
            {
                text.Append(' ').Append(lines[at].Trim());
                at++;
            }

            IReadOnlyList<HelpInline> inlines = ReadInlines(text.ToString());
            blocks.Add(isItem
                ? HelpBlock.MakeListItem(Indent(first) >= InnerListIndent ? 1 : 0, number, inlines)
                : HelpBlock.MakeParagraph(inlines));
            return at;
        }

        private static bool CarriesOn(string line)
        {
            string trimmed = line.Trim();
            return trimmed.Length > 0 && !IsFence(trimmed) && trimmed[0] != '|' && HeadingLevel(trimmed) == 0
                && !IsComment(trimmed) && !TryReadItem(line, out _, out _);
        }

        private static bool TryReadItem(string line, out string number, out string rest)
        {
            number = string.Empty;
            rest = string.Empty;
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                rest = trimmed.Substring(2).Trim();
                return true;
            }

            int digits = 0;
            while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits])) digits++;
            if (digits == 0 || digits > 3 || digits + 1 >= trimmed.Length || trimmed[digits] != '.' || trimmed[digits + 1] != ' ') return false;
            number = trimmed.Substring(0, digits + 1);
            rest = trimmed.Substring(digits + 2).Trim();
            return true;
        }
    }
}
