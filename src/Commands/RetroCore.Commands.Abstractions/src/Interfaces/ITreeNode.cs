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
    /// A single node in a render-agnostic tree. Nodes are immutable values
    /// from the sink's perspective.
    /// </summary>
    public interface ITreeNode
    {
        /// <summary>Display label for this node.</summary>
        string Label { get; }

        /// <summary>
        /// Optional detail text shown alongside the label (e.g. module
        /// description, command summary). May be empty.
        /// </summary>
        string Detail { get; }

        /// <summary>Child nodes in display order. Empty for leaves.</summary>
        IReadOnlyList<ITreeNode> Children { get; }
    }
}
