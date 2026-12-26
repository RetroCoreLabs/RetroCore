//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Console.Output
{
    /// <summary>
    /// Plain-text <see cref="ICommandOutputSink"/> rendered through an
    /// injectable <see cref="TextWriter"/> (defaults to <c>Console.Out</c>).
    /// Tables are rendered as aligned columns, trees with ASCII indentation.
    /// </summary>
    public sealed class PlainConsoleOutputSink : ICommandOutputSink
    {
        private readonly TextWriter _out;
        private readonly TextWriter _err;

        /// <summary>
        /// Construct a sink. Pass <see langword="null"/> writers to use the
        /// process defaults (<c>Console.Out</c> / <c>Console.Error</c>).
        /// </summary>
        /// <param name="stdout">Standard-output writer, or <see langword="null"/>.</param>
        /// <param name="stderr">Standard-error writer, or <see langword="null"/>.</param>
        public PlainConsoleOutputSink(TextWriter? stdout = null, TextWriter? stderr = null)
        {
            _out = stdout ?? System.Console.Out;
            _err = stderr ?? System.Console.Error;
        }

        /// <inheritdoc/>
        public void WriteText(string text)
        {
            if (text != null) _out.Write(text);
        }

        /// <inheritdoc/>
        public void WriteLine(string line)
        {
            _out.WriteLine(line ?? string.Empty);
        }

        /// <inheritdoc/>
        public void WriteError(string message)
        {
            _err.WriteLine("Error: " + (message ?? string.Empty));
        }

        /// <inheritdoc/>
        public void WriteTable(ITableModel table)
        {
            if (table == null) return;

            int cols = table.Columns.Count;
            int rows = table.RowCount;

            int[] widths = new int[cols];
            for (int i = 0; i < cols; i++) widths[i] = table.Columns[i].Length;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    string cell = table.Cell(r, c) ?? string.Empty;
                    if (cell.Length > widths[c]) widths[c] = cell.Length;
                }
            }

            // Header row.
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) sb.Append("  ");
                sb.Append(table.Columns[c].PadRight(widths[c]));
            }
            _out.WriteLine(sb.ToString());

            // Separator.
            sb.Length = 0;
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) sb.Append("  ");
                sb.Append(new string('-', widths[c]));
            }
            _out.WriteLine(sb.ToString());

            // Data rows.
            for (int r = 0; r < rows; r++)
            {
                sb.Length = 0;
                for (int c = 0; c < cols; c++)
                {
                    if (c > 0) sb.Append("  ");
                    string cell = table.Cell(r, c) ?? string.Empty;
                    sb.Append(cell.PadRight(widths[c]));
                }
                _out.WriteLine(sb.ToString());
            }
        }

        /// <inheritdoc/>
        public void WriteTree(ITreeModel tree)
        {
            if (tree == null || tree.Root == null) return;
            WriteNode(tree.Root, prefix: string.Empty, isLast: true, isRoot: true);
        }

        /// <inheritdoc/>
        public void WriteProgress(IProgressModel progress)
        {
            if (progress == null) return;
            if (progress.IsIndeterminate)
            {
                _out.WriteLine(progress.Title + " ...");
            }
            else
            {
                int pct = (int)(progress.Percentage * 100.0 + 0.5);
                string detail = string.IsNullOrEmpty(progress.Detail) ? string.Empty : " (" + progress.Detail + ")";
                _out.WriteLine(progress.Title + " [" + pct + "%]" + detail);
            }
        }

        private void WriteNode(ITreeNode node, string prefix, bool isLast, bool isRoot)
        {
            string line;
            if (isRoot)
            {
                line = node.Label + (string.IsNullOrEmpty(node.Detail) ? string.Empty : "  " + node.Detail);
            }
            else
            {
                string glyph = isLast ? "+-- " : "|-- ";
                line = prefix + glyph + node.Label
                    + (string.IsNullOrEmpty(node.Detail) ? string.Empty : "  " + node.Detail);
            }
            _out.WriteLine(line);

            string childPrefix = isRoot ? string.Empty : prefix + (isLast ? "    " : "|   ");
            int count = node.Children.Count;
            for (int i = 0; i < count; i++)
            {
                WriteNode(node.Children[i], childPrefix, i == count - 1, isRoot: false);
            }
        }
    }
}
