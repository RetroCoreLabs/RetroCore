//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Display radix used by Cli commands when rendering integer values.
    /// Session-global preference — set once via <c>set radix VALUE</c>
    /// in the core command module, then honoured by every command that
    /// formats addresses, memory bytes, register values, or chip register
    /// state.
    /// </summary>
    public enum NumericRadix
    {
        /// <summary>Hexadecimal (base 16) — the default.</summary>
        Hex = 0,

        /// <summary>Decimal (base 10).</summary>
        Dec,

        /// <summary>Octal (base 8). Common for ND-100 / PDP-11 work.</summary>
        Oct,

        /// <summary>Binary (base 2) — useful for chip-register bit decode.</summary>
        Bin,
    }
}
