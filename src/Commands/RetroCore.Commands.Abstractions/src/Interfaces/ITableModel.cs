//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Render-agnostic tabular data. Handlers produce a table model; sinks
    /// render it in their native control (aligned text, Spectre
    /// <c>Table</c>, <c>DataGrid</c>, an HTML table element, etc.).
    /// </summary>
    /// <remarks>
    /// Cells are accessed by row and column index. Use
    /// <see cref="Models.TableModel"/> for the default implementation.
    /// </remarks>
    public interface ITableModel
    {
        /// <summary>Column headers in display order.</summary>
        IReadOnlyList<string> Columns { get; }

        /// <summary>Total number of rows.</summary>
        int RowCount { get; }

        /// <summary>
        /// Return the cell value at the requested row and column, formatted as
        /// a string. Implementations choose whether to pre-materialize or
        /// compute lazily.
        /// </summary>
        /// <param name="row">Zero-based row index (0..<see cref="RowCount"/>-1).</param>
        /// <param name="column">Zero-based column index (0..<see cref="Columns"/>.Count-1).</param>
        string Cell(int row, int column);
    }
}
