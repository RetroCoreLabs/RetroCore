//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Binding
{
    /// <summary>
    /// Converts a raw value (string from parser or boxed object from a UI
    /// invocation) to the CLR type expected by a handler parameter.
    /// Implementations are queried in priority order by
    /// <see cref="CommandBinder"/>.
    /// </summary>
    public interface ITypeConverter
    {
        /// <summary>
        /// <see langword="true"/> when this converter produces
        /// <paramref name="clrType"/> values for the given
        /// <paramref name="pt"/>.
        /// </summary>
        /// <param name="pt">Semantic parameter type hint from the descriptor.</param>
        /// <param name="clrType">CLR type expected by the handler parameter.</param>
        bool CanConvert(ParameterType pt, Type clrType);

        /// <summary>
        /// Convert <paramref name="raw"/> to the target type.
        /// </summary>
        /// <param name="raw">Raw input value. For text-parsed invocations this is a <see cref="string"/>; for UI-direct invocations it may already be the target type.</param>
        /// <param name="targetType">CLR type to produce.</param>
        /// <param name="value">Converted value on success.</param>
        /// <param name="error">Diagnostic message on failure.</param>
        /// <returns><see langword="true"/> on successful conversion.</returns>
        bool TryConvert(object? raw, Type targetType, out object? value, out string? error);
    }
}
