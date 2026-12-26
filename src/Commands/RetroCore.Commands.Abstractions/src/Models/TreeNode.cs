//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions.Models
{
    /// <summary>
    /// Default implementation of <see cref="ITreeNode"/> — mutable during
    /// construction, effectively immutable once handed to a sink.
    /// </summary>
    public sealed class TreeNode : ITreeNode
    {
        private static readonly ITreeNode[] s_noChildren = Array.Empty<ITreeNode>();

        private List<ITreeNode>? _children;

        /// <summary>Construct a leaf node.</summary>
        /// <param name="label">Display label.</param>
        /// <param name="detail">Optional detail text.</param>
        public TreeNode(string label, string detail = "")
        {
            if (label == null) throw new ArgumentNullException(nameof(label));
            if (detail == null) throw new ArgumentNullException(nameof(detail));
            Label = label;
            Detail = detail;
        }

        /// <inheritdoc/>
        public string Label { get; }

        /// <inheritdoc/>
        public string Detail { get; }

        /// <inheritdoc/>
        public IReadOnlyList<ITreeNode> Children
            => _children == null ? (IReadOnlyList<ITreeNode>)s_noChildren : _children;

        /// <summary>Append a child node.</summary>
        /// <param name="child">The node to append.</param>
        /// <returns>The appended node, for fluent chaining.</returns>
        public ITreeNode AddChild(ITreeNode child)
        {
            if (child == null) throw new ArgumentNullException(nameof(child));
            if (_children == null) _children = new List<ITreeNode>();
            _children.Add(child);
            return child;
        }

        /// <summary>Append a new <see cref="TreeNode"/> child.</summary>
        /// <param name="label">Display label of the new child.</param>
        /// <param name="detail">Optional detail text.</param>
        /// <returns>The new child, for fluent chaining.</returns>
        public TreeNode AddChild(string label, string detail = "")
        {
            TreeNode node = new TreeNode(label, detail);
            AddChild((ITreeNode)node);
            return node;
        }
    }
}
