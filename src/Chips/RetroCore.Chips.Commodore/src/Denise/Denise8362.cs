//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Agnus;

namespace RetroCore.Chips.Commodore.Denise
{
    /// <summary>
    /// Denise 8362, the picture chip of the original chip set: turns bitplane words into dots and dots
    /// into colours, lays the eight sprites over or under them and notes what touches what.
    /// </summary>
    /// <remarks>
    /// One <see cref="TwelveBitDenise.Tick"/> is one colour clock: two low resolution or four high resolution dots.
    /// Sources: Amiga Hardware Reference Manual, chapters 3, 4 and 7 and appendix A.
    /// </remarks>
    [Chip(7093790,
        Name = "Denise 8362",
        Description = "Amiga video, original chip set",
        Manufacturer = "Commodore",
        PartNumber = "8362",
        Year = 1985)]
    [ChipIndirectRegisterMap(typeof(DeniseRegister), RegisterWidthBytes = 2)]
    public sealed class Denise8362 : TwelveBitDenise
    {
        /// <summary>
        /// Creates the chip.
        /// </summary>
        /// <param name="beam">
        /// The beam position from Agnus.
        /// </param>
        public Denise8362(AmigaBeam beam) : base("Denise 8362", beam, halfSpriteDots: false)
        {
            Reset();
        }

        private protected override bool IsSuperHigh => false;

        private protected override bool HasOwnBlank => false;
    }
}
