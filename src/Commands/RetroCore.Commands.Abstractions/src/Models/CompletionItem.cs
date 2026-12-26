//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// One completion candidate returned by
    /// <see cref="ICommandDispatcher.GetCompletions"/>. Immutable value;
    /// consumers (line editors, overlay pickers) never mutate.
    /// </summary>
    public sealed class CompletionItem
    {
        /// <summary>Text inserted when the candidate is accepted.</summary>
        public string Label { get; }

        /// <summary>
        /// Optional detail shown alongside the label in a completion picker
        /// (for example a parameter description or owning module name).
        /// </summary>
        public string? Detail { get; }

        /// <summary>Relevance score used for ordering; higher means more relevant.</summary>
        public int Score { get; }

        /// <summary>Construct a completion item.</summary>
        /// <param name="label">Text inserted on accept.</param>
        /// <param name="detail">Optional detail description.</param>
        /// <param name="score">Relevance score; defaults to 0.</param>
        public CompletionItem(string label, string? detail = null, int score = 0)
        {
            Label = label;
            Detail = detail;
            Score = score;
        }
    }
}
