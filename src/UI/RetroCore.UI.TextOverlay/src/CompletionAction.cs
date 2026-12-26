//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.UI.TextOverlay
{
    /// <summary>
    /// Callback the <see cref="LineEditorState"/> invokes on Tab.
    /// Returns completion candidates for the word at <paramref name="caret"/>.
    /// </summary>
    /// <param name="text">The current editor text.</param>
    /// <param name="caret">Zero-based caret position.</param>
    /// <returns>Completion labels; never <see langword="null"/> (return empty when nothing matches).</returns>
    public delegate IReadOnlyList<string> OverlayCompleter(string text, int caret);

    /// <summary>
    /// Result of <see cref="LineEditorState.TryComplete"/>. Tells the renderer
    /// whether anything changed and whether a candidate list should be shown.
    /// </summary>
    public enum CompletionActionKind
    {
        /// <summary>No candidates — nothing to show.</summary>
        None = 0,

        /// <summary>The editor text was replaced in place (single candidate, or longest-common-prefix extension).</summary>
        Replaced = 1,

        /// <summary>Multiple candidates with nothing to extend — the host should render the list below the editor line.</summary>
        ShowList = 2,
    }

    /// <summary>
    /// Outcome of a Tab completion. <see cref="Kind"/> tells the host whether
    /// the editor state changed and whether to display the candidate list.
    /// </summary>
    public readonly struct CompletionAction
    {
        /// <summary>No-op result.</summary>
        public static readonly CompletionAction NoneResult = new CompletionAction(CompletionActionKind.None, Array.Empty<string>());

        private CompletionAction(CompletionActionKind kind, IReadOnlyList<string> candidates)
        {
            Kind = kind;
            Candidates = candidates;
        }

        /// <summary>What the editor did with the completion attempt.</summary>
        public CompletionActionKind Kind { get; }

        /// <summary>
        /// Full candidate list from the completer. Always populated when
        /// <see cref="Kind"/> is <see cref="CompletionActionKind.ShowList"/>;
        /// also populated (usually one entry) when
        /// <see cref="CompletionActionKind.Replaced"/> — so the host can
        /// display a single-match confirmation. Empty for
        /// <see cref="CompletionActionKind.None"/>.
        /// </summary>
        public IReadOnlyList<string> Candidates { get; }

        internal static CompletionAction Replaced(IReadOnlyList<string> candidates) =>
            new CompletionAction(CompletionActionKind.Replaced, candidates);

        internal static CompletionAction ShowList(IReadOnlyList<string> candidates) =>
            new CompletionAction(CompletionActionKind.ShowList, candidates);
    }
}
