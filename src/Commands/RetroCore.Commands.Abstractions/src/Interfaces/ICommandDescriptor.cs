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
    /// Descriptor for one command — everything a UI or help system needs to
    /// present, complete, and invoke it without calling the handler directly.
    /// Produced by the runtime at registration time from the
    /// <see cref="CommandAttribute"/> metadata and the handler method signature.
    /// </summary>
    public interface ICommandDescriptor
    {
        /// <summary>Dotted command path (e.g. <c>mount.list</c>).</summary>
        string Path { get; }

        /// <summary>Short description.</summary>
        string Description { get; }

        /// <summary>Category key used for grouping in help and UI menus.</summary>
        string? Category { get; }

        /// <summary>Long-form help text (plain). May be empty.</summary>
        string? DetailedHelp { get; }

        /// <summary>Alternative command paths that resolve to the same handler.</summary>
        IReadOnlyList<string> Aliases { get; }

        /// <summary>Positional arguments in declaration order.</summary>
        IReadOnlyList<IParameterDescriptor> Parameters { get; }

        /// <summary>Named options. Order is stable but display-order-only.</summary>
        IReadOnlyList<IOptionDescriptor> Options { get; }

        /// <summary>Name of the owning module.</summary>
        string ModuleName { get; }

        /// <summary><see langword="true"/> when the command is hidden from help and UI menus.</summary>
        bool Hidden { get; }

        /// <summary>
        /// <see langword="true"/> when invocation must be marshalled onto the
        /// host's machine thread via
        /// <see cref="ICommandContext.InvokeOnMachineThread"/>.
        /// </summary>
        bool RequiresMachineThread { get; }
    }
}
