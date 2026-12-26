//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Console.Output;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace RetroCore.Commands.Console.Spectre
{
    /// <summary>
    /// Rich <see cref="ICommandOutputSink"/> built on <c>Spectre.Console</c>.
    /// Tables render as styled Spectre <c>Table</c>, trees as Spectre
    /// <c>Tree</c>, progress as a formatted progress line. When the
    /// underlying terminal cannot render ANSI (piped output, legacy cmd
    /// without VT100) the sink delegates to <see cref="PlainConsoleOutputSink"/>.
    /// </summary>
    public sealed class SpectreOutputSink : ICommandOutputSink
    {
        private readonly IAnsiConsole _console;
        private readonly PlainConsoleOutputSink _fallback;
        private readonly bool _canStyle;

        /// <summary>Construct the sink.</summary>
        /// <param name="console">Optional Spectre console; defaults to <see cref="AnsiConsole.Console"/>.</param>
        public SpectreOutputSink(IAnsiConsole? console = null)
        {
            _console = console ?? AnsiConsole.Console;
            _canStyle = _console.Profile.Capabilities.Ansi;
            _fallback = new PlainConsoleOutputSink();
        }

        /// <inheritdoc/>
        public void WriteText(string text)
        {
            if (text == null) return;
            _console.Write(text);
        }

        /// <inheritdoc/>
        public void WriteLine(string line)
        {
            _console.WriteLine(line ?? string.Empty);
        }

        /// <inheritdoc/>
        public void WriteError(string message)
        {
            if (_canStyle)
            {
                _console.MarkupLine("[red]Error:[/] " + Markup.Escape(message ?? string.Empty));
                return;
            }
            _fallback.WriteError(message);
        }

        /// <inheritdoc/>
        public void WriteTable(ITableModel table)
        {
            if (table == null) return;
            if (!_canStyle) { _fallback.WriteTable(table); return; }

            Table t = new Table();
            t.Border = TableBorder.Rounded;
            for (int c = 0; c < table.Columns.Count; c++)
            {
                t.AddColumn(new TableColumn("[bold]" + Markup.Escape(table.Columns[c]) + "[/]"));
            }
            int rows = table.RowCount;
            int cols = table.Columns.Count;
            for (int r = 0; r < rows; r++)
            {
                IRenderable[] cells = new IRenderable[cols];
                for (int c = 0; c < cols; c++)
                {
                    string text = table.Cell(r, c) ?? string.Empty;
                    cells[c] = new Markup(Markup.Escape(text));
                }
                t.AddRow(cells);
            }
            _console.Write(t);
        }

        /// <inheritdoc/>
        public void WriteTree(ITreeModel tree)
        {
            if (tree == null || tree.Root == null) return;
            if (!_canStyle) { _fallback.WriteTree(tree); return; }

            Tree root = new Tree(FormatNode(tree.Root));
            for (int i = 0; i < tree.Root.Children.Count; i++)
            {
                AppendNode(root.AddNode(FormatNode(tree.Root.Children[i])), tree.Root.Children[i]);
            }
            _console.Write(root);
        }

        /// <inheritdoc/>
        public void WriteProgress(IProgressModel progress)
        {
            if (progress == null) return;
            if (!_canStyle) { _fallback.WriteProgress(progress); return; }

            string title = Markup.Escape(progress.Title ?? string.Empty);
            string detail = string.IsNullOrEmpty(progress.Detail) ? string.Empty : " " + Markup.Escape(progress.Detail);
            if (progress.IsIndeterminate)
            {
                _console.MarkupLine("[yellow]" + title + "[/] ..." + detail);
            }
            else
            {
                int pct = (int)(progress.Percentage * 100.0 + 0.5);
                _console.MarkupLine("[green]" + title + "[/] [[" + pct + "%]]" + detail);
            }
        }

        private static string FormatNode(ITreeNode node)
        {
            string label = Markup.Escape(node.Label ?? string.Empty);
            string detail = string.IsNullOrEmpty(node.Detail) ? string.Empty : "  [dim]" + Markup.Escape(node.Detail) + "[/]";
            return label + detail;
        }

        private static void AppendNode(TreeNode parent, ITreeNode source)
        {
            for (int i = 0; i < source.Children.Count; i++)
            {
                ITreeNode child = source.Children[i];
                TreeNode treeNode = parent.AddNode(FormatNode(child));
                AppendNode(treeNode, child);
            }
        }
    }
}
