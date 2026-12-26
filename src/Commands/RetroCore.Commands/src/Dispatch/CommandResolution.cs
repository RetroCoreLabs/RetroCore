//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Dispatch
{
    /// <summary>
    /// Immutable concrete <see cref="ICommandResolution"/>.
    /// </summary>
    public sealed class CommandResolution : ICommandResolution
    {
        private static readonly string[] s_noSuggestions = Array.Empty<string>();

        /// <summary>Construct a resolution.</summary>
        public CommandResolution(
            ICommandDescriptor? descriptor,
            bool isActive,
            string? inactiveReason,
            IReadOnlyList<string>? suggestions)
        {
            Descriptor = descriptor;
            IsActive = isActive;
            InactiveReason = inactiveReason;
            Suggestions = suggestions ?? s_noSuggestions;
        }

        /// <inheritdoc/>
        public ICommandDescriptor? Descriptor { get; }

        /// <inheritdoc/>
        public bool IsActive { get; }

        /// <inheritdoc/>
        public string? InactiveReason { get; }

        /// <inheritdoc/>
        public IReadOnlyList<string> Suggestions { get; }

        /// <summary>Build a resolution indicating the command does not exist.</summary>
        /// <param name="suggestions">Optional fuzzy-match suggestions.</param>
        public static CommandResolution NotFound(IReadOnlyList<string>? suggestions)
            => new CommandResolution(null, false, null, suggestions);

        /// <summary>Build a resolution indicating the command is active.</summary>
        /// <param name="descriptor">The resolved descriptor.</param>
        public static CommandResolution Active(ICommandDescriptor descriptor)
            => new CommandResolution(descriptor, true, null, null);

        /// <summary>Build a resolution indicating the command is known but inactive.</summary>
        /// <param name="descriptor">The resolved descriptor.</param>
        /// <param name="reason">Human-readable reason.</param>
        public static CommandResolution Inactive(ICommandDescriptor descriptor, string reason)
            => new CommandResolution(descriptor, false, reason, null);
    }
}
