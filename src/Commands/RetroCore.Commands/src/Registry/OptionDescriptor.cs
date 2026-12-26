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
    /// Concrete <see cref="IOptionDescriptor"/> built from an
    /// <see cref="OptAttribute"/> and the reflected CLR parameter metadata.
    /// </summary>
    public sealed class OptionDescriptor : IOptionDescriptor
    {
        private static readonly string[] s_noAliases = Array.Empty<string>();

        /// <summary>Construct an option descriptor.</summary>
        public OptionDescriptor(
            string name,
            string[]? aliases,
            string description,
            ParameterType type,
            Type clrType,
            bool required,
            bool isFlag,
            object? defaultValue,
            CompletionProvider? completions,
            ParameterValidator? validator)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Aliases = aliases ?? s_noAliases;
            Description = description ?? string.Empty;
            Type = type;
            ClrType = clrType ?? throw new ArgumentNullException(nameof(clrType));
            Required = required;
            IsFlag = isFlag;
            DefaultValue = defaultValue;
            Completions = completions;
            Validator = validator;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public IReadOnlyList<string> Aliases { get; }

        /// <inheritdoc/>
        public string Description { get; }

        /// <inheritdoc/>
        public ParameterType Type { get; }

        /// <inheritdoc/>
        public Type ClrType { get; }

        /// <inheritdoc/>
        public bool Required { get; }

        /// <inheritdoc/>
        public bool IsFlag { get; }

        /// <inheritdoc/>
        public object? DefaultValue { get; }

        /// <inheritdoc/>
        public CompletionProvider? Completions { get; }

        /// <inheritdoc/>
        public ParameterValidator? Validator { get; }
    }
}
