//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

using RetroCore.Commands.Abstractions;

namespace RetroCore.Desktop.Hosting
{
    /// <summary>
    /// Receives one line of command output, classified for styling by the UI.
    /// </summary>
    /// <param name="line">
    /// The text of the line (without a trailing newline).
    /// </param>
    /// <param name="isError">
    /// <c>true</c> when the line is an error the UI should highlight.
    /// </param>
    public delegate void OutputLineEmitted(string line, bool isError);

    /// <summary>
    /// Command output sink that turns every CLI write into discrete UI lines.
    /// </summary>
    /// <remarks>
    /// The same command registry drives both the menus and the embedded console (Phase 7), so all
    /// of their output funnels through this sink. Tables, trees, and progress are flattened to
    /// plain text lines here; a richer console renderer can subscribe to <see cref="LineEmitted"/>
    /// later without changing any command code. Partial <see cref="WriteText"/> fragments are
    /// buffered until a newline arrives so callers that stream characters still produce whole lines.
    /// </remarks>
    public sealed class RetroCoreOutputSink : ICommandOutputSink
    {
        /// <summary>Accumulates <see cref="WriteText"/> fragments until a newline completes a line.</summary>
        private readonly StringBuilder _pending = new StringBuilder();

        /// <summary>
        /// Raised once per completed output line.
        /// </summary>
        public event OutputLineEmitted? LineEmitted;

        /// <summary>
        /// Writes text without a trailing newline, buffering until a line completes.
        /// </summary>
        /// <param name="text">
        /// The text fragment to emit.
        /// </param>
        public void WriteText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            // Split on newlines so partial writes still surface as whole lines.
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    _pending.Append(text, start, i - start);
                    FlushPending(false);
                    start = i + 1;
                }
            }

            if (start < text.Length)
            {
                _pending.Append(text, start, text.Length - start);
            }
        }

        /// <summary>
        /// Writes a complete line.
        /// </summary>
        /// <param name="line">
        /// The line to emit.
        /// </param>
        public void WriteLine(string line)
        {
            _pending.Append(line);
            FlushPending(false);
        }

        /// <summary>
        /// Writes an error line the UI highlights distinctly.
        /// </summary>
        /// <param name="message">
        /// The error message.
        /// </param>
        public void WriteError(string message)
        {
            // Flush any partial standard-output line first so ordering is preserved.
            if (_pending.Length > 0)
            {
                FlushPending(false);
            }

            LineEmitted?.Invoke(message, true);
        }

        /// <summary>
        /// Writes a table as aligned plain-text rows.
        /// </summary>
        /// <param name="table">
        /// The table model to flatten.
        /// </param>
        public void WriteTable(ITableModel table)
        {
            int columnCount = table.Columns.Count;
            if (columnCount == 0)
            {
                return;
            }

            // Measure column widths so the text table lines up.
            int[] widths = new int[columnCount];
            for (int c = 0; c < columnCount; c++)
            {
                widths[c] = table.Columns[c].Length;
            }

            for (int r = 0; r < table.RowCount; r++)
            {
                for (int c = 0; c < columnCount; c++)
                {
                    int len = table.Cell(r, c).Length;
                    if (len > widths[c])
                    {
                        widths[c] = len;
                    }
                }
            }

            WriteLine(FormatRow(table.Columns, widths, columnCount, ColumnAccessorHeader, table));
            for (int r = 0; r < table.RowCount; r++)
            {
                WriteLine(FormatRow(table.Columns, widths, columnCount, r, table));
            }
        }

        /// <summary>
        /// Writes a tree as indented plain-text lines.
        /// </summary>
        /// <param name="tree">
        /// The tree model to flatten.
        /// </param>
        public void WriteTree(ITreeModel tree)
        {
            WriteTreeNode(tree.Root, 0);
        }

        /// <summary>
        /// Writes a progress update as a single descriptive line.
        /// </summary>
        /// <param name="progress">
        /// The progress model to render.
        /// </param>
        public void WriteProgress(IProgressModel progress)
        {
            string percent = progress.IsIndeterminate ? "..." : ((int)progress.Percentage).ToString() + "%";
            WriteLine(progress.Title + " " + percent + (string.IsNullOrEmpty(progress.Detail) ? string.Empty : " — " + progress.Detail));
        }

        /// <summary>
        /// Sentinel row index meaning "render the header row" in <see cref="FormatRow"/>.
        /// </summary>
        private const int ColumnAccessorHeader = -1;

        /// <summary>
        /// Formats one table row (or the header) padded to the measured column widths.
        /// </summary>
        /// <param name="columns">
        /// Column headers.
        /// </param>
        /// <param name="widths">
        /// Measured per-column widths.
        /// </param>
        /// <param name="columnCount">
        /// Number of columns.
        /// </param>
        /// <param name="row">
        /// Row index, or <see cref="ColumnAccessorHeader"/> for the header row.
        /// </param>
        /// <param name="table">
        /// The source table for cell lookups.
        /// </param>
        /// <returns>
        /// The formatted, space-separated row text.
        /// </returns>
        private static string FormatRow(IReadOnlyList<string> columns, int[] widths, int columnCount, int row, ITableModel table)
        {
            StringBuilder builder = new StringBuilder();
            for (int c = 0; c < columnCount; c++)
            {
                if (c > 0)
                {
                    builder.Append("  ");
                }

                string value = row == ColumnAccessorHeader ? columns[c] : table.Cell(row, c);
                builder.Append(value);
                int pad = widths[c] - value.Length;
                for (int p = 0; p < pad; p++)
                {
                    builder.Append(' ');
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Recursively writes a tree node and its children with indentation.
        /// </summary>
        /// <param name="node">
        /// The node to render.
        /// </param>
        /// <param name="depth">
        /// Current indentation depth.
        /// </param>
        private void WriteTreeNode(ITreeNode node, int depth)
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < depth; i++)
            {
                builder.Append("  ");
            }

            builder.Append(node.Label);
            if (!string.IsNullOrEmpty(node.Detail))
            {
                builder.Append("  ");
                builder.Append(node.Detail);
            }

            WriteLine(builder.ToString());

            IReadOnlyList<ITreeNode> children = node.Children;
            for (int i = 0; i < children.Count; i++)
            {
                WriteTreeNode(children[i], depth + 1);
            }
        }

        /// <summary>
        /// Emits the buffered line and clears the buffer.
        /// </summary>
        /// <param name="isError">
        /// Whether the line is an error.
        /// </param>
        private void FlushPending(bool isError)
        {
            string line = _pending.ToString();
            _pending.Clear();
            LineEmitted?.Invoke(line, isError);
        }
    }
}
