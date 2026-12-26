//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Renders structured command output. Each UI adapter implements this
    /// natively: plain console writes aligned text; Spectre.Console writes
    /// styled tables; Terminal.Gui writes to a <c>TableView</c>; Avalonia
    /// binds to a <c>DataGrid</c>; Blazor emits HTML.
    /// </summary>
    /// <remarks>
    /// Handlers must never write to <c>System.Console</c> directly — always
    /// route through the sink so output works uniformly in headless, captured,
    /// and UI-native scenarios.
    /// </remarks>
    public interface ICommandOutputSink
    {
        /// <summary>Write text without a trailing newline.</summary>
        /// <param name="text">The text to emit.</param>
        void WriteText(string text);

        /// <summary>Write a single line (newline appended).</summary>
        /// <param name="line">The line to emit.</param>
        void WriteLine(string line);

        /// <summary>
        /// Report an error. UIs typically style this distinctly (red in an
        /// ANSI terminal, an error dialog in Avalonia, an alert banner in
        /// Blazor).
        /// </summary>
        /// <param name="message">The error message.</param>
        void WriteError(string message);

        /// <summary>
        /// Render a table. Each UI chooses its native tabular control.
        /// </summary>
        /// <param name="table">The table model to render.</param>
        void WriteTable(ITableModel table);

        /// <summary>
        /// Render a tree. Each UI chooses its native tree control.
        /// </summary>
        /// <param name="tree">The tree model to render.</param>
        void WriteTree(ITreeModel tree);

        /// <summary>
        /// Report progress. Called repeatedly as the operation advances; UIs
        /// update a single progress line rather than appending.
        /// </summary>
        /// <param name="progress">The current progress state.</param>
        void WriteProgress(IProgressModel progress);
    }
}
