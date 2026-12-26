//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Sinclair
{
    /// <summary>
    /// ULA timing / decoding variant. Selects the per-line and per-frame T-state
    /// geometry that differs between the original 48K machine and the 128K family.
    /// </summary>
    /// <remarks>
    /// Frame geometry (PAL):
    ///  - <see cref="Ula48K"/>:  224 T-states/line x 312 lines = 69888 T-states/frame -> 3_500_000 / 69888 ~= 50.08 Hz.
    ///  - <see cref="Ula128K"/>: 228 T-states/line x 311 lines = 70908 T-states/frame -> 3_546_900 / 70908 ~= 50.02 Hz.
    ///
    /// Sources (preserved from the legacy port, Chips/Screen.cs:21-35):
    ///  - http://rk.nvg.ntnu.no/sinclair/faq/tech_48.html#48K
    ///  - http://rk.nvg.ntnu.no/sinclair/faq/tech_128.html
    /// </remarks>
    public enum UlaVariant
    {
        /// <summary>48K timing: 224 T-states per line, 312 lines, 69888 T-states per frame.</summary>
        Ula48K,

        /// <summary>128K timing: 228 T-states per line, 311 lines, 70908 T-states per frame.</summary>
        Ula128K
    }
}
