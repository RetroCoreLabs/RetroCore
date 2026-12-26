//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Commands.Abstractions.Models
{
    /// <summary>
    /// Default implementation of <see cref="ITreeModel"/>. Handlers build the
    /// hierarchy with <see cref="TreeNode"/> and wrap the root in this.
    /// </summary>
    public sealed class TreeModel : ITreeModel
    {
        /// <summary>Construct a tree with the given root node.</summary>
        /// <param name="root">Root node (must not be <see langword="null"/>).</param>
        public TreeModel(ITreeNode root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            Root = root;
        }

        /// <inheritdoc/>
        public ITreeNode Root { get; }
    }
}
