//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia.Controls;
using Avalonia.LogicalTree;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Finds controls in a window's logical tree, for window tests.
    /// </summary>
    /// <remarks>
    /// The one tree walk the UI tests share, so a test asserts on what a window actually shows
    /// (its text, its buttons) without each test file carrying its own copy of the walk.
    /// </remarks>
    internal static class LogicalTreeSearch
    {
        /// <summary>
        /// Collects every control of type <typeparamref name="T"/> under <paramref name="root"/>, in tree order.
        /// </summary>
        /// <typeparam name="T">
        /// The control type to collect.
        /// </typeparam>
        /// <param name="root">
        /// Where to start walking.
        /// </param>
        /// <param name="found">
        /// The list the matches are appended to.
        /// </param>
        /// <remarks>
        /// Each control is listed once. A control can sit in two logical-children lists: a tab
        /// control lists the selected tab's page as its own child as well as the tab's (its
        /// selected-content presenter adds it there), so a plain walk listed every control of the
        /// open page twice.
        /// </remarks>
        public static void Collect<T>(ILogical root, List<T> found)
            where T : class
        {
            Collect(root, found, new HashSet<ILogical>(ReferenceEqualityComparer.Instance));
        }

        /// <summary>
        /// Finds the first text block showing exactly <paramref name="text"/>.
        /// </summary>
        /// <param name="root">
        /// Where to start walking.
        /// </param>
        /// <param name="text">
        /// The exact text.
        /// </param>
        /// <returns>
        /// The text block, or <c>null</c> when none shows <paramref name="text"/>.
        /// </returns>
        public static TextBlock? FindText(ILogical root, string text)
        {
            List<TextBlock> all = new List<TextBlock>();
            Collect(root, all);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Text == text)
                {
                    return all[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Collects the buttons whose caption equals <paramref name="caption"/>.
        /// </summary>
        /// <param name="root">
        /// Where to start walking.
        /// </param>
        /// <param name="caption">
        /// The exact button caption.
        /// </param>
        /// <returns>
        /// The matching buttons, in tree order.
        /// </returns>
        public static List<Button> ButtonsCaptioned(ILogical root, string caption)
        {
            List<Button> all = new List<Button>();
            Collect(root, all);

            List<Button> hits = new List<Button>();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Content is string text && text == caption)
                {
                    hits.Add(all[i]);
                }
            }
            return hits;
        }

        // The walk, visiting each control once.
        private static void Collect<T>(ILogical root, List<T> found, HashSet<ILogical> seen)
            where T : class
        {
            if (!seen.Add(root))
            {
                return;
            }
            if (root is T match)
            {
                found.Add(match);
            }

            IReadOnlyList<ILogical> children = root.LogicalChildren;
            for (int i = 0; i < children.Count; i++)
            {
                Collect(children[i], found, seen);
            }
        }
    }
}
