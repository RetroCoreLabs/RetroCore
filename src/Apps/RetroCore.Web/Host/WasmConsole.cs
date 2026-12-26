//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Hosting.Machines.Wasm
{
    /// <summary>
    /// One line of CLI console output, with a kind so the UI can colour it.
    /// </summary>
    public readonly struct ConsoleLine
    {
        /// <summary>The line text.</summary>
        public readonly string Text;

        /// <summary>True when this is an error line.</summary>
        public readonly bool IsError;

        /// <summary>Creates a console line.</summary>
        /// <param name="text">The text.</param>
        /// <param name="isError">Whether it is an error.</param>
        public ConsoleLine(string text, bool isError)
        {
            Text = text;
            IsError = isError;
        }
    }

    /// <summary>
    /// Buffers CLI command output into lines for the browser console panel. Tables and trees are
    /// flattened to plain text (no terminal control codes in a web UI).
    /// </summary>
    public sealed class WasmConsoleSink : ICommandOutputSink
    {
        /// <summary>Bounded scrollback so a chatty command can't grow memory without limit.</summary>
        private const int MaxLines = 2000;

        private readonly List<ConsoleLine> _lines = new List<ConsoleLine>();
        private readonly StringBuilder _pending = new StringBuilder();

        /// <summary>Raised whenever new output is appended (the UI re-renders).</summary>
        public event Action? Changed;

        /// <summary>The buffered console lines (most recent last).</summary>
        public IReadOnlyList<ConsoleLine> Lines => _lines;

        /// <inheritdoc />
        public void WriteText(string text)
        {
            // Accumulate partial text; flush complete lines on newline.
            _pending.Append(text);
            int idx;
            while ((idx = IndexOfNewline(_pending)) >= 0)
            {
                string line = _pending.ToString(0, idx);
                _pending.Remove(0, idx + 1);
                Append(new ConsoleLine(line, false));
            }
            Changed?.Invoke();
        }

        /// <inheritdoc />
        public void WriteLine(string line)
        {
            FlushPending();
            Append(new ConsoleLine(line ?? string.Empty, false));
            Changed?.Invoke();
        }

        /// <inheritdoc />
        public void WriteError(string message)
        {
            FlushPending();
            Append(new ConsoleLine(message ?? string.Empty, true));
            Changed?.Invoke();
        }

        /// <inheritdoc />
        public void WriteTable(ITableModel table)
        {
            if (table == null) { return; }

            // Header.
            StringBuilder header = new StringBuilder();
            for (int c = 0; c < table.Columns.Count; c++)
            {
                if (c > 0) { header.Append("  |  "); }
                header.Append(table.Columns[c]);
            }
            Append(new ConsoleLine(header.ToString(), false));

            // Rows.
            for (int r = 0; r < table.RowCount; r++)
            {
                StringBuilder row = new StringBuilder();
                for (int c = 0; c < table.Columns.Count; c++)
                {
                    if (c > 0) { row.Append("  |  "); }
                    row.Append(table.Cell(r, c));
                }
                Append(new ConsoleLine(row.ToString(), false));
            }
            Changed?.Invoke();
        }

        /// <inheritdoc />
        public void WriteTree(ITreeModel tree)
        {
            if (tree == null || tree.Root == null) { return; }
            WriteTreeNode(tree.Root, 0);
            Changed?.Invoke();
        }

        /// <inheritdoc />
        public void WriteProgress(IProgressModel progress)
        {
            // A web console has no live progress bar; note it once.
            if (progress != null)
            {
                Append(new ConsoleLine("…", false));
                Changed?.Invoke();
            }
        }

        /// <summary>Clears the scrollback.</summary>
        public void Clear()
        {
            _lines.Clear();
            _pending.Clear();
            Changed?.Invoke();
        }

        private void WriteTreeNode(ITreeNode node, int depth)
        {
            Append(new ConsoleLine(new string(' ', depth * 2) + node.Label, false));
            for (int i = 0; i < node.Children.Count; i++)
            {
                WriteTreeNode(node.Children[i], depth + 1);
            }
        }

        private void FlushPending()
        {
            if (_pending.Length > 0)
            {
                Append(new ConsoleLine(_pending.ToString(), false));
                _pending.Clear();
            }
        }

        private void Append(ConsoleLine line)
        {
            _lines.Add(line);
            if (_lines.Count > MaxLines)
            {
                _lines.RemoveRange(0, _lines.Count - MaxLines);
            }
        }

        private static int IndexOfNewline(StringBuilder sb)
        {
            for (int i = 0; i < sb.Length; i++)
            {
                if (sb[i] == '\n') { return i; }
            }
            return -1;
        }
    }

    /// <summary>
    /// Non-interactive prompter for the browser CLI: commands never block to read input — they return
    /// parameter defaults / the default menu choice (invoke commands with explicit arguments instead).
    /// </summary>
    public sealed class WasmNullPrompter : ICommandPrompter
    {
        /// <inheritdoc />
        public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx) => parameter.DefaultValue;

        /// <inheritdoc />
        public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout) => defaultIndex;

        /// <inheritdoc />
        public bool Confirm(string question, bool defaultAnswer) => defaultAnswer;
    }
}
