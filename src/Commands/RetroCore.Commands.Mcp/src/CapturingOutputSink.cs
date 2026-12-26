//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Mcp
{
    /// <summary>
    /// <see cref="ICommandOutputSink"/> that accumulates everything a command
    /// writes into a single text buffer. The MCP <c>cli_run</c> tool runs each
    /// command with one of these so the captured output can be returned to the
    /// LLM verbatim, without disturbing the host's live scrollback.
    /// </summary>
    /// <remarks>
    /// Tables and trees are flattened to plain text — one line per row /
    /// node — because the MCP content channel is text only. The flattening is
    /// deliberately simple (whitespace-joined columns, indented tree depth);
    /// rich rendering belongs to the interactive host, not this capture path.
    /// </remarks>
    public sealed class CapturingOutputSink : ICommandOutputSink
    {
        private readonly StringBuilder _buffer = new StringBuilder();

        /// <summary><see langword="true"/> when <see cref="WriteError"/> was called at least once.</summary>
        public bool HadError { get; private set; }

        /// <summary>The accumulated text, with trailing newline trimmed.</summary>
        /// <returns>Everything written so far.</returns>
        public override string ToString()
        {
            // Trim a single trailing newline so the model isn't handed a blank
            // tail line; preserve internal blank lines.
            int len = _buffer.Length;
            if (len > 0 && _buffer[len - 1] == '\n') len--;
            return _buffer.ToString(0, len);
        }

        /// <inheritdoc/>
        public void WriteText(string text)
        {
            if (!string.IsNullOrEmpty(text)) _buffer.Append(text);
        }

        /// <inheritdoc/>
        public void WriteLine(string line)
        {
            _buffer.Append(line ?? string.Empty).Append('\n');
        }

        /// <inheritdoc/>
        public void WriteError(string message)
        {
            HadError = true;
            _buffer.Append(message ?? string.Empty).Append('\n');
        }

        /// <inheritdoc/>
        public void WriteTable(ITableModel table)
        {
            if (table == null) return;
            int colCount = table.Columns.Count;
            int rowCount = table.RowCount;
            if (colCount == 0) return;

            // Header line.
            for (int c = 0; c < colCount; c++)
            {
                if (c > 0) _buffer.Append("  ");
                _buffer.Append(table.Columns[c] ?? string.Empty);
            }
            _buffer.Append('\n');

            // Data rows.
            for (int r = 0; r < rowCount; r++)
            {
                for (int c = 0; c < colCount; c++)
                {
                    if (c > 0) _buffer.Append("  ");
                    _buffer.Append(table.Cell(r, c) ?? string.Empty);
                }
                _buffer.Append('\n');
            }
        }

        /// <inheritdoc/>
        public void WriteTree(ITreeModel tree)
        {
            if (tree?.Root == null) return;
            WriteTreeNode(tree.Root, 0);
        }

        /// <inheritdoc/>
        public void WriteProgress(IProgressModel progress)
        {
            if (progress == null) return;
            string title = progress.Title ?? "progress";
            if (progress.IsIndeterminate)
            {
                _buffer.Append(title).Append(" …").Append('\n');
            }
            else
            {
                int pct = (int)(progress.Percentage * 100);
                _buffer.Append(title).Append(' ').Append(pct).Append('%').Append('\n');
            }
        }

        private void WriteTreeNode(ITreeNode node, int depth)
        {
            if (node == null) return;
            for (int i = 0; i < depth; i++) _buffer.Append("  ");
            _buffer.Append(node.Label ?? string.Empty).Append('\n');
            for (int i = 0; i < node.Children.Count; i++)
            {
                WriteTreeNode(node.Children[i], depth + 1);
            }
        }
    }
}
