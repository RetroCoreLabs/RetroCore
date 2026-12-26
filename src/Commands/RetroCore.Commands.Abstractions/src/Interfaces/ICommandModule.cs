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
    /// A logical grouping of commands the runtime discovers and activates as a
    /// unit. Most modules are plain classes decorated with
    /// <see cref="CommandModuleAttribute"/>; the runtime wraps them as
    /// <see cref="ICommandModule"/> internally.
    /// </summary>
    /// <remarks>
    /// Consumers who want full control — dynamic module activation beyond the
    /// attribute flags, runtime-generated commands, or proxying a legacy
    /// command surface — can implement this interface directly and register
    /// the instance with the runtime.
    /// </remarks>
    public interface ICommandModule
    {
        /// <summary>Human-readable module name.</summary>
        string Name { get; }

        /// <summary>Short description shown in help listings.</summary>
        string Description { get; }

        /// <summary>Optional category key (overrides command-level category when set).</summary>
        string? Category { get; }

        /// <summary>Commands this module contributes.</summary>
        IReadOnlyList<ICommandDescriptor> Commands { get; }

        /// <summary>
        /// Evaluate whether the module should be active in <paramref name="ctx"/>.
        /// The registry calls this on every context change; inactive modules
        /// disappear from help, completion, and dispatch.
        /// </summary>
        /// <param name="ctx">The current command context.</param>
        bool IsActive(ICommandContext ctx);
    }
}
