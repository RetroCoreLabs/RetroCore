//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Discovers and exposes the set of machines the runner can attach. Scans
    /// a configurable chain of directories (command-line flag, environment
    /// variable, executable-adjacent folder, user-Documents folder) for DLLs
    /// that contain <c>MachineBase</c>-derived types decorated with
    /// <c>[Machine]</c>, then builds one <see cref="MachineCatalogueEntry"/>
    /// per discovered type.
    ///
    /// <para>The catalogue is consumed by:
    /// <list type="bullet">
    ///   <item><description><c>machine.list</c>, <c>machine.info</c>, <c>machine.start</c> tab completion.</description></item>
    ///   <item><description>The SDL2 runner's startup selection screen.</description></item>
    ///   <item><description>The Avalonia runner's auto-built <c>Machine</c> menu.</description></item>
    ///   <item><description>Scripts that iterate available machines.</description></item>
    /// </list>
    /// </para>
    /// </summary>
    public interface IMachineCatalogue
    {
        /// <summary>Snapshot of the current entry set. Immutable; replaced on rescan.</summary>
        IReadOnlyList<MachineCatalogueEntry> Entries { get; }

        /// <summary>Raised after a rescan that changes the entry set.</summary>
        event CatalogueChanged? OnChanged;

        /// <summary>
        /// Re-walks the configured discovery paths, re-reads <c>[Machine]</c>
        /// attributes, and replaces <see cref="Entries"/> if the set changed.
        /// Fires <see cref="OnChanged"/> when the set differs from the previous
        /// snapshot. Safe to call repeatedly.
        /// </summary>
        void Rescan();

        /// <summary>
        /// Case-insensitive lookup by <see cref="MachineCatalogueEntry.Id"/>.
        /// </summary>
        /// <param name="id">The identifier to find.</param>
        /// <returns>The matching entry or <see langword="null"/>.</returns>
        MachineCatalogueEntry? FindById(string id);

        /// <summary>
        /// Case-insensitive lookup by <see cref="MachineCatalogueEntry.DisplayName"/>.
        /// </summary>
        /// <param name="name">The display name to find.</param>
        /// <returns>The matching entry or <see langword="null"/>.</returns>
        MachineCatalogueEntry? FindByDisplayName(string name);
    }
}
