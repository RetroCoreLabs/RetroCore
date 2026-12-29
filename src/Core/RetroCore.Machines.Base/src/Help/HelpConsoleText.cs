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
    /// Writes a help page as plain text for the console.
    /// </summary>
    public static class HelpConsoleText
    {
        /// <summary>
        /// The longest line, except in a code block: it fits a terminal of 80 columns.
        /// </summary>
        public const int Width = 78;

        private const string ColumnGap = "  ";

        // A column is not made narrower than this, however wide the others are.
        private const int NarrowestColumn = 8;

        /// <summary>
        /// Writes a page.
        /// </summary>
        /// <param name="blocks">The blocks of the page.</param>
        /// <param name="machineId">The machine's id for the commands that open another chapter, or empty for the running machine.</param>
        /// <returns>The lines, without an empty one at the start or the end.</returns>
        public static IReadOnlyList<string> Write(IReadOnlyList<HelpBlock> blocks, string machineId = "")
        {
            List<string> lines = new List<string>();
            for (int i = 0; i < blocks.Count; i++)
            {
                HelpBlock block = blocks[i];

                // The items of one list stand together; everything else has an empty line in front.
                bool isNextItem = block.Kind == HelpBlockKind.ListItem && i > 0 && blocks[i - 1].Kind == HelpBlockKind.ListItem;
                if (i > 0 && !isNextItem) lines.Add(string.Empty);
                WriteBlock(lines, block, machineId);
            }

            return lines;
        }

        /// <summary>
        /// Gives the text of a paragraph, a list item, a heading or a cell without its marks.
        /// </summary>
        /// <param name="text">The pieces.</param>
        /// <param name="machineId">The machine's id for the commands that open another chapter, or empty for the running machine.</param>
        /// <returns>The text; the address of a web link follows its words in brackets.</returns>
        public static string PlainText(IReadOnlyList<HelpInline> text, string machineId = "")
        {
            StringBuilder plain = new StringBuilder();
            for (int i = 0; i < text.Count; i++)
            {
                HelpInline piece = text[i];
                if (piece.Kind == HelpInlineKind.Picture) plain.Append("Picture: ");
                plain.Append(piece.Text);
                if (piece.Kind != HelpInlineKind.Link && piece.Kind != HelpInlineKind.Picture) continue;

                // A chapter is read with a command, a web page with its address. A link inside the page needs neither.
                MachineHelpChapter? chapter = MachineHelpChapters.FromLink(piece.Target);
                if (chapter != null) plain.Append(" (machine.help ").Append(machineId.Length == 0 ? string.Empty : machineId + " ").Append(chapter.Key).Append(')');
                else if (piece.Target.Contains("://", StringComparison.Ordinal) && piece.Target != piece.Text) plain.Append(" (").Append(piece.Target).Append(')');
            }

            return plain.ToString();
        }

        private static void WriteBlock(List<string> lines, HelpBlock block, string machineId)
        {
            switch (block.Kind)
            {
                case HelpBlockKind.Heading:
                    string heading = PlainText(block.Text, machineId);
                    lines.Add(heading);
                    if (block.Level <= 2) lines.Add(new string(block.Level == 1 ? '=' : '-', heading.Length));
                    break;
                case HelpBlockKind.ListItem:
                    string mark = new string(' ', 1 + (block.Level * 3)) + (block.Number.Length == 0 ? "- " : block.Number + " ");
                    AddWrapped(lines, mark, PlainText(block.Text, machineId));
                    break;
                case HelpBlockKind.Code:
                    string[] code = block.Code.Split('\n');
                    for (int i = 0; i < code.Length; i++) lines.Add(("    " + code[i]).TrimEnd());
                    break;
                case HelpBlockKind.Table:
                    WriteTable(lines, block, machineId);
                    break;
                default:
                    AddWrapped(lines, string.Empty, PlainText(block.Text, machineId));
                    break;
            }
        }

        private static void AddWrapped(List<string> lines, string first, string text)
        {
            List<string> wrapped = Wrap(text, Width - first.Length);
            string next = new string(' ', first.Length);
            for (int i = 0; i < wrapped.Count; i++) lines.Add((i == 0 ? first : next) + wrapped[i]);
        }

        // Breaks at spaces. A word longer than the line stands alone on one, whole: a cut address does not work.
        private static List<string> Wrap(string text, int width)
        {
            List<string> lines = new List<string>();
            string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            StringBuilder line = new StringBuilder();
            for (int i = 0; i < words.Length; i++)
            {
                if (line.Length > 0 && line.Length + 1 + words[i].Length > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                if (line.Length > 0) line.Append(' ');
                line.Append(words[i]);
            }

            if (line.Length > 0 || lines.Count == 0) lines.Add(line.ToString());
            return lines;
        }

        private static void WriteTable(List<string> lines, HelpBlock table, string machineId)
        {
            int columns = table.Rows.Count == 0 ? 0 : table.Rows[0].Count;
            if (columns == 0) return;
            int[] widths = ColumnWidths(table, columns, machineId);
            for (int r = 0; r < table.Rows.Count; r++)
            {
                List<string>[] cells = new List<string>[columns];
                int height = 1;
                for (int c = 0; c < columns; c++)
                {
                    cells[c] = Wrap(PlainText(table.Rows[r][c], machineId), widths[c]);
                    height = Math.Max(height, cells[c].Count);
                }

                for (int h = 0; h < height; h++)
                {
                    StringBuilder line = new StringBuilder();
                    for (int c = 0; c < columns; c++)
                    {
                        if (c > 0) line.Append(ColumnGap);
                        line.Append((h < cells[c].Count ? cells[c][h] : string.Empty).PadRight(widths[c]));
                    }

                    lines.Add(line.ToString().TrimEnd());
                }

                if (r == 0) lines.Add(Ruler(widths));
            }
        }

        private static string Ruler(int[] widths)
        {
            StringBuilder ruler = new StringBuilder();
            for (int c = 0; c < widths.Length; c++)
            {
                if (c > 0) ruler.Append(ColumnGap);
                ruler.Append('-', widths[c]);
            }

            return ruler.ToString();
        }

        // Each column as wide as its longest cell; while the row is too long, the widest column gives way.
        private static int[] ColumnWidths(HelpBlock table, int columns, string machineId)
        {
            int[] widths = new int[columns];
            int total = ColumnGap.Length * (columns - 1);
            for (int c = 0; c < columns; c++)
            {
                for (int r = 0; r < table.Rows.Count; r++) widths[c] = Math.Max(widths[c], PlainText(table.Rows[r][c], machineId).Length);
                total += widths[c];
            }

            while (total > Width)
            {
                int widest = 0;
                for (int c = 1; c < columns; c++)
                {
                    if (widths[c] > widths[widest]) widest = c;
                }

                if (widths[widest] <= NarrowestColumn) break;
                widths[widest]--;
                total--;
            }

            return widths;
        }
    }
}
