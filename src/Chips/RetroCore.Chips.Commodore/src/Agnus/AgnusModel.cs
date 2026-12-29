//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Agnus
{
    // What one kind of Agnus has that another does not. Sources: Amiga Hardware Reference Manual, appendix C;
    // AA chip set specification.
    internal sealed class AgnusModel
    {
        // The address bits the pointer registers have.
        public uint PointerMask { get; init; }

        // Bits 14-8 of VPOSR.
        public int Identity { get; init; }

        // The registers and the finer steps that came with the enhanced chip set.
        public bool Enhanced { get; init; }

        // FMODE: fetches of 32 and 64 bits, and eight planes.
        public bool WideFetches { get; init; }
    }
}
