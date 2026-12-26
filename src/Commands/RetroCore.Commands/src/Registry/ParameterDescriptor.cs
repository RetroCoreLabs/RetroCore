//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Registry
{
    /// <summary>
    /// Concrete <see cref="IParameterDescriptor"/> built from a
    /// <see cref="ArgAttribute"/> and the reflected CLR parameter metadata.
    /// Immutable once constructed.
    /// </summary>
    public sealed class ParameterDescriptor : IParameterDescriptor
    {
        /// <summary>Construct a parameter descriptor.</summary>
        public ParameterDescriptor(
            string name,
            string description,
            ParameterType type,
            Type clrType,
            int position,
            bool required,
            object? defaultValue,
            CompletionProvider? completions,
            ParameterValidator? validator)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? string.Empty;
            Type = type;
            ClrType = clrType ?? throw new ArgumentNullException(nameof(clrType));
            Position = position;
            Required = required;
            DefaultValue = defaultValue;
            Completions = completions;
            Validator = validator;
        }

        /// <inheritdoc/>
        public string Name { get; }

        /// <inheritdoc/>
        public string Description { get; }

        /// <inheritdoc/>
        public ParameterType Type { get; }

        /// <inheritdoc/>
        public Type ClrType { get; }

        /// <inheritdoc/>
        public int Position { get; }

        /// <inheritdoc/>
        public bool Required { get; }

        /// <inheritdoc/>
        public object? DefaultValue { get; }

        /// <inheritdoc/>
        public CompletionProvider? Completions { get; }

        /// <inheritdoc/>
        public ParameterValidator? Validator { get; }

        /// <inheritdoc/>
        public bool IsRest { get; init; }
    }
}
