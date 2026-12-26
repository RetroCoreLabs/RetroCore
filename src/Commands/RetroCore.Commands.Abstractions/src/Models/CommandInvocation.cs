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
    /// Default immutable implementation of <see cref="ICommandInvocation"/>.
    /// Used by UI adapters that build an invocation from form values and by
    /// the runtime's text parser.
    /// </summary>
    public sealed class CommandInvocation : ICommandInvocation
    {
        private static readonly object?[] s_emptyArgs = Array.Empty<object?>();
        private static readonly Dictionary<string, object?> s_emptyOpts = new Dictionary<string, object?>(0);

        private readonly object?[] _arguments;
        private readonly IReadOnlyDictionary<string, object?> _options;

        /// <summary>
        /// Construct an invocation.
        /// </summary>
        /// <param name="commandPath">Dotted command path.</param>
        /// <param name="arguments">Positional arguments; <see langword="null"/> treated as empty.</param>
        /// <param name="options">Options map; <see langword="null"/> treated as empty.</param>
        /// <param name="source">Origin of the invocation.</param>
        public CommandInvocation(
            string commandPath,
            object?[]? arguments,
            IReadOnlyDictionary<string, object?>? options,
            CommandInvocationSource source)
        {
            if (commandPath == null) throw new ArgumentNullException(nameof(commandPath));
            CommandPath = commandPath;
            _arguments = arguments ?? s_emptyArgs;
            _options = options ?? s_emptyOpts;
            Source = source;
        }

        /// <inheritdoc/>
        public string CommandPath { get; }

        /// <inheritdoc/>
        public IReadOnlyList<object?> Arguments => _arguments;

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, object?> Options => _options;

        /// <inheritdoc/>
        public CommandInvocationSource Source { get; }
    }
}
