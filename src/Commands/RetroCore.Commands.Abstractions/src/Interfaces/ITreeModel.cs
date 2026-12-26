//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Render-agnostic hierarchical data. Used by handlers to emit nested
    /// structures (module catalogs, symbol trees, memory maps) without
    /// knowing how the consuming UI will draw them.
    /// </summary>
    public interface ITreeModel
    {
        /// <summary>The root node of the tree. Must not be <see langword="null"/>.</summary>
        ITreeNode Root { get; }
    }
}
