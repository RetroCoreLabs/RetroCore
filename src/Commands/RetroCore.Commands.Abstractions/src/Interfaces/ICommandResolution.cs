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
    /// Outcome of resolving a command path against the active module set.
    /// Lets UIs distinguish &quot;unknown command&quot; from &quot;known but
    /// inactive in this context&quot; so they can prompt the user with the
    /// right next action.
    /// </summary>
    public interface ICommandResolution
    {
        /// <summary>The descriptor if found, otherwise <see langword="null"/>.</summary>
        ICommandDescriptor? Descriptor { get; }

        /// <summary><see langword="true"/> when the command was found and is currently active.</summary>
        bool IsActive { get; }

        /// <summary>
        /// Human-readable reason why the command is inactive when
        /// applicable (for example &quot;Requires ND500 context&quot;).
        /// <see langword="null"/> when <see cref="IsActive"/> is <see langword="true"/>.
        /// </summary>
        string? InactiveReason { get; }

        /// <summary>
        /// Suggested alternative command paths when the name was not found.
        /// Empty when <see cref="Descriptor"/> is non-<see langword="null"/>.
        /// </summary>
        IReadOnlyList<string> Suggestions { get; }
    }
}
