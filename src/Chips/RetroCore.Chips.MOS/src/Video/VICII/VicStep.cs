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
    /// What the chip reads in the first half of a clock, the half in which it always has the bus ([B] 3.6.2, 3.6.3).
    /// </summary>
    public enum FirstHalf : byte
    {
        /// <summary>
        /// Idle access: a read at $3FFF that nobody needs.
        /// </summary>
        Idle,

        /// <summary>
        /// r-access: one row of the dynamic RAM is refreshed.
        /// </summary>
        Refresh,

        /// <summary>
        /// g-access: the graphics of one column, from the character set or the bitmap.
        /// </summary>
        Graphics,

        /// <summary>
        /// p-access: the pointer to the data of a sprite.
        /// </summary>
        SpritePointer,

        /// <summary>
        /// The second of the three s-accesses of a sprite. An idle access when the DMA of the sprite is off.
        /// </summary>
        SpriteByte2,
    }

    /// <summary>
    /// What the chip reads in the second half of a clock, the half that belongs to the processor unless the chip takes
    /// it ([B] 3.6.2, 3.6.3).
    /// </summary>
    public enum SecondHalf : byte
    {
        /// <summary>
        /// Nothing: the processor has the bus.
        /// </summary>
        Processor,

        /// <summary>
        /// c-access: the character pointer and the colour of one column, on a bad line only.
        /// </summary>
        CharacterPointer,

        /// <summary>
        /// The first of the three s-accesses of a sprite, if its DMA is on.
        /// </summary>
        SpriteByte1,

        /// <summary>
        /// The third of the three s-accesses of a sprite, if its DMA is on.
        /// </summary>
        SpriteByte3,
    }

    /// <summary>
    /// What a step does besides reading: counters, flip-flops and the comparisons of the border.
    /// </summary>
    [Flags]
    public enum StepActions : ushort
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

    /// <summary>
    /// One step of the line: what the chip does in one clock. <see cref="VicLine"/> holds the steps in their order.
    /// </summary>
    public readonly struct VicStep
    {
        /// <summary>
        /// The number of the clock in the line, from 1 ([B] 3.6.3).
        /// </summary>
        public readonly byte Clock;

        /// <summary>
        /// What is read in the first half.
        /// </summary>
        public readonly FirstHalf First;

        /// <summary>
        /// What is read in the second half.
        /// </summary>
        public readonly SecondHalf Second;

        /// <summary>
        /// The sprite these reads are for; 0 if they are for none.
        /// </summary>
        public readonly byte Sprite;

        /// <summary>
        /// The sprites that hold BA low in this clock if their DMA is on, one bit each.
        /// </summary>
        public readonly byte BaForSprites;

        /// <summary>
        /// True if a bad line holds BA low in this clock.
        /// </summary>
        public readonly bool BaForBadLine;

        /// <summary>
        /// The counters, flip-flops and comparisons that move.
        /// </summary>
        public readonly StepActions Actions;

        /// <summary>
        /// X at the first dot of the first half, on the scale of the sprite positions ([B] 3.6.1, 3.6.3).
        /// </summary>
        public readonly ushort FirstX;

        /// <summary>
        /// X at the first dot of the second half.
        /// </summary>
        public readonly ushort SecondX;

        /// <summary>
        /// Makes a step.
        /// </summary>
        /// <param name="clock">
        /// The number of the clock.
        /// </param>
        /// <param name="firstX">
        /// X at the first dot of the first half.
        /// </param>
        /// <param name="secondX">
        /// X at the first dot of the second half.
        /// </param>
        /// <param name="first">
        /// What is read in the first half.
        /// </param>
        /// <param name="second">
        /// What is read in the second half.
        /// </param>
        /// <param name="sprite">
        /// The sprite the reads are for.
        /// </param>
        /// <param name="baForSprites">
        /// The sprites that can hold BA low.
        /// </param>
        /// <param name="baForBadLine">
        /// Whether a bad line can hold BA low.
        /// </param>
        /// <param name="actions">
        /// The counters, flip-flops and comparisons that move.
        /// </param>
        public VicStep(int clock, int firstX, int secondX, FirstHalf first, SecondHalf second, int sprite,
            int baForSprites, bool baForBadLine, StepActions actions)
        {
            Clock = (byte)clock;
            FirstX = (ushort)firstX;
            SecondX = (ushort)secondX;
            First = first;
            Second = second;
            Sprite = (byte)sprite;
            BaForSprites = (byte)baForSprites;
            BaForBadLine = baForBadLine;
            Actions = actions;
        }

        /// <summary>
        /// The step in words, for the debugger.
        /// </summary>
        /// <returns>
        /// The clock, both reads and the actions.
        /// </returns>
        public override string ToString()
        {
            bool forSprite = First == FirstHalf.SpritePointer || First == FirstHalf.SpriteByte2;
            string text = "clock " + Clock + ": " + First + " / " + Second;
            text = forSprite ? text + ", sprite " + Sprite : text;
            return Actions == StepActions.None ? text : text + "; " + Actions;
        }
    }
}
