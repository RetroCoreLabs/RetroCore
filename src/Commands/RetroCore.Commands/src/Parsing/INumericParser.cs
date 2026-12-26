//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Parsing
{
    /// <summary>
    /// Injection point for host-specific integer literal parsing. The default
    /// implementation (<see cref="DefaultNumericParser"/>) recognises decimal,
    /// hex (<c>0x</c>), octal (<c>0o</c> or leading <c>0</c>), and binary
    /// (<c>0b</c>) prefixes. Hosts that need richer syntax (e.g. ND-100 octal
    /// with no prefix) replace this by passing a custom parser to the
    /// <see cref="Binding.CommandBinder"/>.
    /// </summary>
    public interface INumericParser
    {
        /// <summary>
        /// Parse <paramref name="text"/> as a signed 64-bit integer with any
        /// recognised base prefix.
        /// </summary>
        /// <param name="text">Literal text (trimmed).</param>
        /// <param name="value">Parsed value when the method returns <see langword="true"/>.</param>
        /// <param name="error">Error message when the method returns <see langword="false"/>.</param>
        /// <returns><see langword="true"/> on successful parse; otherwise <see langword="false"/>.</returns>
        bool TryParseInt64(string text, out long value, out string? error);
    }
}
