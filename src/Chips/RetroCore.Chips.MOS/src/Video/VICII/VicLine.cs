//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using static RetroCore.Chips.MOS.Video.VICII.FirstHalf;
using static RetroCore.Chips.MOS.Video.VICII.SecondHalf;
using static RetroCore.Chips.MOS.Video.VICII.StepActions;

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// One raster line of the chip, step by step: the state machine that drives all other parts.
    /// </summary>
    /// <remarks>
    /// <para>A line of the 6569 has 63 steps, one for each clock. A row of the table is a step: the first dot of each half
    /// on the scale of the sprite positions, what the chip reads in the first half, what it reads in the second half if
    /// it takes it from the processor, what holds BA low, and what else moves. <see cref="Vic2Base"/> carries the steps
    /// out, one in each clock; the parts it drives know nothing of the numbers.</para>
    /// <para>What happens in every clock is not in the rows: the bad line condition is looked at ([B] 3.5), the sprite
    /// positions are compared with the beam ([B] 3.8.1 rule 6), the lines of the border are compared, and collisions are
    /// noted ([B] 3.8.2).</para>
    /// <para>The longer lines of the 6567 and 6572 are in <c>VicLine.Ntsc.cs</c>: the same steps, with every row that
    /// differs from this table marked.</para>
    /// <para>Sources, named in the comments of all files of this chip:</para>
    /// <list type="bullet">
    /// <item><description>[B]: Christian Bauer, "The MOS 6567/6569 video controller (VIC-II) and its application in the
    /// Commodore 64", edition of 29 September 2024, with the paragraph. The steps come from the line diagrams in
    /// 3.6.3.</description></item>
    /// <item><description>[D]: Commodore, "6567 Video Interface Chip Specification Sheet", drawing 318014, with the
    /// sheet.</description></item>
    /// <item><description>[M]: Marko Mäkelä, "The memory accesses of the MOS 6569 VIC-II and MOS 8566
    /// VIC-IIe".</description></item>
    /// <item><description>[T]: the text that comes with a program of the public C64 and C128 test program collections,
    /// with the name of the program.</description></item>
    /// <item><description>[no document]: no document describes this. Check it on a real chip before relying on
    /// it.</description></item>
    /// </list>
    /// </remarks>
    public sealed partial class VicLine
    {
        /// <summary>
        /// The line of the 6569, 8565 and 8566: 63 clocks. X runs from $194 to $1F7 and from $000 to $193.
        /// </summary>
        public static VicLine Clocks63 { get; } = new VicLine(new VicStep[]
        {
            //   clock  X of both halves  first half   second half       BA low for        counters, flip-flops, border comparisons
            Step( 1, 0x194, 0x198, Pointer(3),  SpriteByte1,      Sprites(3, 4),    NextLine),                   // [B 3.12] RASTER +1, compared with the interrupt line
            Step( 2, 0x19C, 0x1A0, Byte2(3),    SpriteByte3,      Sprites(3, 4, 5), StartFrame),                 // [B 3.12, 3.7.2 rule 1, 3.13, 3.11] after the last line only
            Step( 3, 0x1A4, 0x1A8, Pointer(4),  SpriteByte1,      Sprites(4, 5),    None),
            Step( 4, 0x1AC, 0x1B0, Byte2(4),    SpriteByte3,      Sprites(4, 5, 6), None),
            Step( 5, 0x1B4, 0x1B8, Pointer(5),  SpriteByte1,      Sprites(5, 6),    None),
            Step( 6, 0x1BC, 0x1C0, Byte2(5),    SpriteByte3,      Sprites(5, 6, 7), None),
            Step( 7, 0x1C4, 0x1C8, Pointer(6),  SpriteByte1,      Sprites(6, 7),    None),
            Step( 8, 0x1CC, 0x1D0, Byte2(6),    SpriteByte3,      Sprites(6, 7),    None),
            Step( 9, 0x1D4, 0x1D8, Pointer(7),  SpriteByte1,      Sprites(7),       None),
            Step(10, 0x1DC, 0x1E0, Byte2(7),    SpriteByte3,      Sprites(7),       None),
            Step(11, 0x1E4, 0x1E8, Refresh,     Processor,        Nobody,           None),                       // [B 3.13] refresh, 5 times
            Step(12, 0x1EC, 0x1F0, Refresh,     Processor,        BadLine,          None),                       // [B 3.7.2 rule 3] BA for the character pointers
            Step(13, 0x1F4, 0x000, Refresh,     Processor,        BadLine,          None),
            Step(14, 0x004, 0x008, Refresh,     Processor,        BadLine,          LoadVideoCounter),           // [B 3.7.2 rule 2] VC, VMLI, RC
            Step(15, 0x00C, 0x010, Refresh,     CharacterPointer, BadLine,          ExpansionWriteDisturbs),     // [B 3.7.2 rule 3] column 0; [B 3.8.1 rule 7a]
            Step(16, 0x014, 0x018, Graphics,    CharacterPointer, BadLine,          AdvanceSprites | LeftBorder40), // [B 3.7.2 rule 4] column 0; [B 3.8.1 rule 7]; [B 3.9] X 24
            Step(17, 0x01C, 0x020, Graphics,    CharacterPointer, BadLine,          LeftBorder38),               // [B 3.9] X 31
            Step(18, 0x024, 0x028, Graphics,    CharacterPointer, BadLine,          None),
            Step(19, 0x02C, 0x030, Graphics,    CharacterPointer, BadLine,          None),
            Step(20, 0x034, 0x038, Graphics,    CharacterPointer, BadLine,          None),
            Step(21, 0x03C, 0x040, Graphics,    CharacterPointer, BadLine,          None),
            Step(22, 0x044, 0x048, Graphics,    CharacterPointer, BadLine,          None),
            Step(23, 0x04C, 0x050, Graphics,    CharacterPointer, BadLine,          None),
            Step(24, 0x054, 0x058, Graphics,    CharacterPointer, BadLine,          None),
            Step(25, 0x05C, 0x060, Graphics,    CharacterPointer, BadLine,          None),
            Step(26, 0x064, 0x068, Graphics,    CharacterPointer, BadLine,          None),
            Step(27, 0x06C, 0x070, Graphics,    CharacterPointer, BadLine,          None),
            Step(28, 0x074, 0x078, Graphics,    CharacterPointer, BadLine,          None),
            Step(29, 0x07C, 0x080, Graphics,    CharacterPointer, BadLine,          None),
            Step(30, 0x084, 0x088, Graphics,    CharacterPointer, BadLine,          None),
            Step(31, 0x08C, 0x090, Graphics,    CharacterPointer, BadLine,          None),
            Step(32, 0x094, 0x098, Graphics,    CharacterPointer, BadLine,          None),
            Step(33, 0x09C, 0x0A0, Graphics,    CharacterPointer, BadLine,          None),
            Step(34, 0x0A4, 0x0A8, Graphics,    CharacterPointer, BadLine,          None),
            Step(35, 0x0AC, 0x0B0, Graphics,    CharacterPointer, BadLine,          None),
            Step(36, 0x0B4, 0x0B8, Graphics,    CharacterPointer, BadLine,          None),
            Step(37, 0x0BC, 0x0C0, Graphics,    CharacterPointer, BadLine,          None),
            Step(38, 0x0C4, 0x0C8, Graphics,    CharacterPointer, BadLine,          None),
            Step(39, 0x0CC, 0x0D0, Graphics,    CharacterPointer, BadLine,          None),
            Step(40, 0x0D4, 0x0D8, Graphics,    CharacterPointer, BadLine,          None),
            Step(41, 0x0DC, 0x0E0, Graphics,    CharacterPointer, BadLine,          None),
            Step(42, 0x0E4, 0x0E8, Graphics,    CharacterPointer, BadLine,          None),
            Step(43, 0x0EC, 0x0F0, Graphics,    CharacterPointer, BadLine,          None),
            Step(44, 0x0F4, 0x0F8, Graphics,    CharacterPointer, BadLine,          None),
            Step(45, 0x0FC, 0x100, Graphics,    CharacterPointer, BadLine,          None),
            Step(46, 0x104, 0x108, Graphics,    CharacterPointer, BadLine,          None),
            Step(47, 0x10C, 0x110, Graphics,    CharacterPointer, BadLine,          None),
            Step(48, 0x114, 0x118, Graphics,    CharacterPointer, BadLine,          None),
            Step(49, 0x11C, 0x120, Graphics,    CharacterPointer, BadLine,          None),
            Step(50, 0x124, 0x128, Graphics,    CharacterPointer, BadLine,          None),
            Step(51, 0x12C, 0x130, Graphics,    CharacterPointer, BadLine,          None),
            Step(52, 0x134, 0x138, Graphics,    CharacterPointer, BadLine,          None),
            Step(53, 0x13C, 0x140, Graphics,    CharacterPointer, BadLine,          None),
            Step(54, 0x144, 0x148, Graphics,    CharacterPointer, BadLine,          None),                       // [B 3.7.2 rule 3] the last character pointer
            Step(55, 0x14C, 0x150, Graphics,    Processor,        Sprites(0),       CheckSpriteDma | RightBorder38), // the last graphics; [B 3.8.1 rule 2]; [B 3.9] X 335
            Step(56, 0x154, 0x158, Idle,        Processor,        Sprites(0),       CheckSpriteDma | TurnExpansion | RightBorder40), // [B 3.8.1 rules 2, 3]; [B 3.9] X 344
            Step(57, 0x15C, 0x160, Idle,        Processor,        Sprites(0, 1),    None),
            Step(58, 0x164, 0x168, Pointer(0),  SpriteByte1,      Sprites(0, 1),    EndTextLine | CheckSpriteDisplay), // [B 3.7.2 rule 5]; [B 3.8.1 rule 4]
            Step(59, 0x16C, 0x170, Byte2(0),    SpriteByte3,      Sprites(0, 1, 2), None),
            Step(60, 0x174, 0x178, Pointer(1),  SpriteByte1,      Sprites(1, 2),    None),
            Step(61, 0x17C, 0x180, Byte2(1),    SpriteByte3,      Sprites(1, 2, 3), None),
            Step(62, 0x184, 0x188, Pointer(2),  SpriteByte1,      Sprites(2, 3),    None),
            Step(63, 0x18C, 0x190, Byte2(2),    SpriteByte3,      Sprites(2, 3, 4), None),
        });

        /// <summary>
        /// Says that the beam is never at an X.
        /// </summary>
        public const int NoPlace = -1;

        private const int XValues = 512;
        private const int DotsInHalf = 4;

        private readonly VicStep[] _steps;
        private readonly short[] _placeOfX = new short[XValues];

        private VicLine(VicStep[] steps)
        {
            _steps = steps;
            FindPlaces();
        }

        /// <summary>
        /// Number of clocks in the line.
        /// </summary>
        public int Clocks => _steps.Length;

        /// <summary>
        /// The steps, in their order; the step of clock n is at n - 1.
        /// </summary>
        public ReadOnlySpan<VicStep> Steps => _steps;

        /// <summary>
        /// The steps as the array the chip runs on.
        /// </summary>
        internal VicStep[] StepArray => _steps;

        /// <summary>
        /// Gives the place in the line at which the beam reaches an X.
        /// </summary>
        /// <remarks>
        /// The picture comes out of the chip in cells of eight dots. The cell of clock n begins with the second half of
        /// clock n - 1 and ends with the first half of clock n, so the cell of clock 17 holds X 24 to 31.
        /// </remarks>
        /// <param name="x">
        /// The X, 0 to 511.
        /// </param>
        /// <returns>
        /// Eight times (n - 1) plus the dot in the cell of clock n, or <see cref="NoPlace"/> if the beam is never there.
        /// </returns>
        public int PlaceOfX(int x) => _placeOfX[x & (XValues - 1)];

        // Walks along the line as the X counter does. It counts up dot by dot and takes the X of the next half where
        // that differs. Two halves in a row with the same X in the table mean that the counter stands still for the
        // first of them. The first dot with an X is the one that counts: a sprite starts once in a line.
        private void FindPlaces()
        {
            Array.Fill(_placeOfX, (short)NoPlace);
            for (int half = 0; half < 2 * _steps.Length; half++)
            {
                // A cell begins with the second half of the clock before.
                int cell = half / 2;
                bool second = (half & 1) == 0;
                int before = cell == 0 ? _steps.Length - 1 : cell - 1;
                int x = second ? _steps[before].SecondX : _steps[cell].FirstX;
                int next = second ? _steps[cell].FirstX : _steps[cell].SecondX;
                for (int dot = 0; dot < DotsInHalf; dot++)
                {
                    int now = next == x ? x : x + dot;
                    if (_placeOfX[now] == NoPlace)
                    {
                        _placeOfX[now] = (short)((8 * cell) + (second ? 0 : DotsInHalf) + dot);
                    }
                }
            }
        }

        // The words of the table.
        private const int BadLine = 1 << 8;
        private const int Nobody = 0;

        private readonly struct FirstRead
        {
            internal readonly FirstHalf What;
            internal readonly int Sprite;

            internal FirstRead(FirstHalf what, int sprite)
            {
                What = what;
                Sprite = sprite;
            }

            public static implicit operator FirstRead(FirstHalf what) => new FirstRead(what, 0);
        }

        private static FirstRead Pointer(int sprite) => new FirstRead(SpritePointer, sprite);

        private static FirstRead Byte2(int sprite) => new FirstRead(SpriteByte2, sprite);

        private static int Sprites(int sprite) => 1 << sprite;

        private static int Sprites(int sprite, int second) => (1 << sprite) | (1 << second);

        private static int Sprites(int sprite, int second, int third) => (1 << sprite) | (1 << second) | (1 << third);

        private static VicStep Step(int clock, int firstX, int secondX, FirstRead first, SecondHalf second, int baLowFor,
            StepActions actions)
        {
            return new VicStep(clock, firstX, secondX, first.What, second, first.Sprite, baLowFor & 0xFF,
                (baLowFor & BadLine) != 0, actions);
        }
    }
}
