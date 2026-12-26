//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Registry
{
    /// <summary>
    /// Concrete <see cref="ICommandDescriptor"/> built from a
    /// <see cref="CommandAttribute"/> and the reflected method signature.
    /// Immutable; reused across invocations.
    /// </summary>
    public sealed class CommandDescriptor : ICommandDescriptor
    {
        private static readonly string[] s_noAliases = Array.Empty<string>();

        /// <summary>Construct a command descriptor.</summary>
        public CommandDescriptor(
            string path,
            string description,
            string? category,
            string? detailedHelp,
            string[]? aliases,
            IReadOnlyList<IParameterDescriptor> parameters,
            IReadOnlyList<IOptionDescriptor> options,
            string moduleName,
            bool hidden,
            bool requiresMachineThread)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Description = description ?? string.Empty;
            Category = category;
            DetailedHelp = detailedHelp;
            Aliases = aliases ?? s_noAliases;
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
            Options = options ?? throw new ArgumentNullException(nameof(options));
            ModuleName = moduleName ?? throw new ArgumentNullException(nameof(moduleName));
            Hidden = hidden;
            RequiresMachineThread = requiresMachineThread;
        }

        /// <inheritdoc/>
        public string Path { get; }

        /// <inheritdoc/>
        public string Description { get; }

        /// <inheritdoc/>
        public string? Category { get; }

        /// <inheritdoc/>
        public string? DetailedHelp { get; }

        /// <inheritdoc/>
        public IReadOnlyList<string> Aliases { get; }

        /// <inheritdoc/>
        public IReadOnlyList<IParameterDescriptor> Parameters { get; }

        /// <inheritdoc/>
        public IReadOnlyList<IOptionDescriptor> Options { get; }

        /// <inheritdoc/>
        public string ModuleName { get; }

        /// <inheritdoc/>
        public bool Hidden { get; }

        /// <inheritdoc/>
        public bool RequiresMachineThread { get; }
    }
}
