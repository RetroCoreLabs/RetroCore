//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// One step of the line: what the chip does in one clock. <see cref="Vic2Line"/> holds the steps in their order.
    /// </summary>
    public readonly struct Vic2Step
    {
        /// <summary>
        /// The number of the clock in the line, from 1 ([B] 3.6.3).
        /// </summary>
        public readonly byte Clock;

        /// <summary>
        /// What is read in the first half.
        /// </summary>
        public readonly Vic2FirstHalf First;

        /// <summary>
        /// What is read in the second half.
        /// </summary>
        public readonly Vic2SecondHalf Second;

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
        public readonly Vic2StepActions Actions;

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
        public Vic2Step(int clock, int firstX, int secondX, Vic2FirstHalf first, Vic2SecondHalf second, int sprite,
            int baForSprites, bool baForBadLine, Vic2StepActions actions)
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
            bool forSprite = First == Vic2FirstHalf.SpritePointer || First == Vic2FirstHalf.SpriteByte2;
            string text = "clock " + Clock + ": " + First + " / " + Second;
            text = forSprite ? text + ", sprite " + Sprite : text;
            return Actions == Vic2StepActions.None ? text : text + "; " + Actions;
        }
    }
}
