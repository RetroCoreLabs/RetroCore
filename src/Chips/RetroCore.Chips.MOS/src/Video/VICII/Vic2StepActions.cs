//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// What a step does besides reading: counters, flip-flops and the comparisons of the border.
    /// </summary>
    [Flags]
    public enum Vic2StepActions : ushort
    {
        /// <summary>
        /// Nothing.
        /// </summary>
        None = 0,

        /// <summary>
        /// First half. The line number goes up by one and is compared with the interrupt line. After the last line it
        /// waits for <see cref="StartFrame"/> ([B] 3.12).
        /// </summary>
        NextLine = 1 << 0,

        /// <summary>
        /// First half, after the last line only: the line number becomes 0 and is compared ([B] 3.12). VCBASE becomes 0,
        /// the refresh counter $FF, and the light pen is free again ([B] 3.7.2 rule 1, 3.13, 3.11).
        /// </summary>
        StartFrame = 1 << 1,

        /// <summary>
        /// First half. VC takes VCBASE and VMLI becomes 0; on a bad line RC becomes 0 ([B] 3.7.2 rule 2).
        /// </summary>
        LoadVideoCounter = 1 << 2,

        /// <summary>
        /// Second half. A write that clears a Y expansion bit now disturbs the count of that sprite
        /// ([B] 3.8.1 rule 7a).
        /// </summary>
        ExpansionWriteDisturbs = 1 << 3,

        /// <summary>
        /// First half. MCBASE takes MC for each sprite whose "advance line" flip-flop is set; at 63 its DMA goes off
        /// ([B] 3.8.1 rule 7).
        /// </summary>
        AdvanceSprites = 1 << 4,

        /// <summary>
        /// First half. The DMA goes on for each sprite that is switched on and whose Y is this line
        /// ([B] 3.8.1 rule 2).
        /// </summary>
        CheckSpriteDma = 1 << 5,

        /// <summary>
        /// Second half. The "advance line" flip-flop turns over for each Y expanded sprite with its DMA on
        /// ([B] 3.8.1 rule 3).
        /// </summary>
        TurnExpansion = 1 << 6,

        /// <summary>
        /// First half. At RC 7 VCBASE takes VC and the chip goes idle; in display state RC goes up by one
        /// ([B] 3.7.2 rule 5).
        /// </summary>
        EndTextLine = 1 << 7,

        /// <summary>
        /// First half. MC takes MCBASE, and the display of each sprite goes on or off ([B] 3.8.1 rule 4).
        /// </summary>
        CheckSpriteDisplay = 1 << 8,

        /// <summary>
        /// Start of the second half, X 24: the left border comparison of 40 columns ([B] 3.9 rules 4 to 6).
        /// </summary>
        LeftBorder40 = 1 << 9,

        /// <summary>
        /// Last dot of the first half, X 31: the left border comparison of 38 columns ([B] 3.9 rules 4 to 6).
        /// </summary>
        LeftBorder38 = 1 << 10,

        /// <summary>
        /// Last dot of the first half, X 335: the right border comparison of 38 columns ([B] 3.9 rule 1).
        /// </summary>
        RightBorder38 = 1 << 11,

        /// <summary>
        /// Start of the second half, X 344: the right border comparison of 40 columns ([B] 3.9 rule 1).
        /// </summary>
        RightBorder40 = 1 << 12,
    }
}
