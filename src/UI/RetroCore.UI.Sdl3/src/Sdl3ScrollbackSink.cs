//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.UI.TextOverlay;

namespace RetroCore.UI.Sdl3
{
    /// <summary>
    /// <see cref="ICommandOutputSink"/> that appends every write into a
    /// <see cref="ScrollbackBuffer"/>, tagging lines by source. Pair with
    /// <see cref="Sdl3OverlayState.Scrollback"/> so the runner's renderer
    /// has a single source of truth for what to draw.
    /// </summary>
    /// <remarks>
    /// Tables and trees are not graphical here — they're flattened into a
    /// simple text representation, one line per row, prefixed with the column
    /// header on the first line. Rich rendering is the runner's job; this
    /// sink's goal is "don't lose information".
    /// </remarks>
    public sealed class Sdl3ScrollbackSink : ICommandOutputSink
    {
        private readonly ScrollbackBuffer _buffer;

        /// <summary>Construct a sink.</summary>
        /// <param name="buffer">Scrollback buffer to append into.</param>
        public Sdl3ScrollbackSink(ScrollbackBuffer buffer)
        {
            _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
        }

        /// <summary>Backing scrollback buffer — exposed so tests and the renderer can iterate it.</summary>
        public ScrollbackBuffer Buffer => _buffer;

        /// <inheritdoc/>
        public void WriteText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            AppendLines(text, ScrollbackLineKind.CommandOutput);
        }

        /// <inheritdoc/>
        public void WriteLine(string line)
        {
            _buffer.Append(line ?? string.Empty, ScrollbackLineKind.CommandOutput);
        }

        /// <inheritdoc/>
        public void WriteError(string message)
        {
            _buffer.Append(message ?? string.Empty, ScrollbackLineKind.CommandError);
        }

        /// <inheritdoc/>
        public void WriteTable(ITableModel table)
        {
            if (table == null) return;

            int colCount = table.Columns.Count;
            int rowCount = table.RowCount;
            if (colCount == 0) return;

            // Pass 1: compute each column's width as the max of header +
            // every cell. Without this the header + underline span the
            // header widths but data cells are joined with a fixed "  "
            // gap — short cells leave the next column mis-aligned.
            int[] widths = new int[colCount];
            for (int c = 0; c < colCount; c++)
            {
                string head = table.Columns[c] ?? string.Empty;
                int max = head.Length;
                for (int r = 0; r < rowCount; r++)
                {
                    string cell = table.Cell(r, c) ?? string.Empty;
                    if (cell.Length > max) max = cell.Length;
                }
                widths[c] = max;
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();

            // Header row — pad every cell to the column width.
            for (int c = 0; c < colCount; c++)
            {
                if (c > 0) sb.Append("  ");
                AppendPadded(sb, table.Columns[c] ?? string.Empty, widths[c], c == colCount - 1);
            }
            _buffer.Append(sb.ToString(), ScrollbackLineKind.CommandOutput);

            // Underline — dashes spanning each column's width.
            sb.Clear();
            for (int c = 0; c < colCount; c++)
            {
                if (c > 0) sb.Append("  ");
                for (int i = 0; i < widths[c]; i++) sb.Append('-');
            }
            _buffer.Append(sb.ToString(), ScrollbackLineKind.CommandOutput);

            // Data rows — same padding rule.
            for (int r = 0; r < rowCount; r++)
            {
                sb.Clear();
                for (int c = 0; c < colCount; c++)
                {
                    if (c > 0) sb.Append("  ");
                    AppendPadded(sb, table.Cell(r, c) ?? string.Empty, widths[c], c == colCount - 1);
                }
                _buffer.Append(sb.ToString(), ScrollbackLineKind.CommandOutput);
            }
        }

        private static void AppendPadded(System.Text.StringBuilder sb, string value, int width, bool lastColumn)
        {
            sb.Append(value);
            // Don't right-pad the last column — saves a few chars of width
            // and avoids trailing whitespace on every row.
            if (!lastColumn)
            {
                int pad = width - value.Length;
                for (int i = 0; i < pad; i++) sb.Append(' ');
            }
        }

        /// <inheritdoc/>
        public void WriteTree(ITreeModel tree)
        {
            if (tree == null || tree.Root == null) return;
            WriteTreeNode(tree.Root, 0);
        }

        /// <inheritdoc/>
        public void WriteProgress(IProgressModel progress)
        {
            if (progress == null) return;
            string line = progress.IsIndeterminate
                ? (progress.Title ?? "progress") + " …"
                : (progress.Title ?? "progress") + " "
                    + ((int)(progress.Percentage * 100)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
            _buffer.Append(line, ScrollbackLineKind.CommandOutput);
        }

        /// <summary>Append a user-typed line as an echo (for transcript visibility).</summary>
        /// <param name="line">The line the user submitted.</param>
        public void AppendUserEcho(string line)
        {
            _buffer.Append(line ?? string.Empty, ScrollbackLineKind.UserEcho);
        }

        private void AppendLines(string text, ScrollbackLineKind kind)
        {
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    int endExclusive = i;
                    if (endExclusive > start && text[endExclusive - 1] == '\r') endExclusive--;
                    _buffer.Append(text.Substring(start, endExclusive - start), kind);
                    start = i + 1;
                }
            }
            if (start < text.Length)
            {
                _buffer.Append(text.Substring(start), kind);
            }
        }

        private void WriteTreeNode(ITreeNode node, int depth)
        {
            if (node == null) return;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < depth; i++) sb.Append("  ");
            sb.Append(node.Label ?? string.Empty);
            _buffer.Append(sb.ToString(), ScrollbackLineKind.CommandOutput);
            for (int i = 0; i < node.Children.Count; i++)
            {
                WriteTreeNode(node.Children[i], depth + 1);
            }
        }
    }
}
