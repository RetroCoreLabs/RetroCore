//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// Bit-flags for modifier keys held during a <see cref="HostKey"/> event.
    /// Matches the modifier set every major UI toolkit reports so the mapping
    /// from SDL_Keymod / Avalonia KeyModifiers / ConsoleModifiers is a direct
    /// flag-by-flag translation.
    /// </summary>
    [Flags]
    public enum KeyModifiers
    {
        /// <summary>No modifier pressed.</summary>
        None = 0,
        /// <summary>Either Shift key held.</summary>
        Shift = 1 << 0,
        /// <summary>Either Control key held.</summary>
        Control = 1 << 1,
        /// <summary>Left Alt held (Alt on ANSI layouts).</summary>
        Alt = 1 << 2,
        /// <summary>Right Alt held — AltGr on Nordic/European layouts, distinct from <see cref="Alt"/>.</summary>
        AltGr = 1 << 3,
        /// <summary>Windows / Super / Meta key held.</summary>
        Meta = 1 << 4,
        /// <summary>Caps Lock latched.</summary>
        CapsLock = 1 << 5,
        /// <summary>Num Lock latched.</summary>
        NumLock = 1 << 6,
        /// <summary>Scroll Lock latched.</summary>
        ScrollLock = 1 << 7
    }
}
