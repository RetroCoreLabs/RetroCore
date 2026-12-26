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
    /// What the VIC-II does in one clock cycle of a raster line, apart from the sprite accesses.
    /// </summary>
    [Flags]
    public enum VicCycleEvents : ushort
    {
        /// <summary>Nothing beyond what every cycle does.</summary>
        None = 0,

        /// <summary>A g-access in the first half of the cycle.</summary>
        GraphicsAccess = 1 << 0,

        /// <summary>A c-access in the second half of the cycle, when the line is a Bad Line.</summary>
        MatrixAccess = 1 << 1,

        /// <summary>BA is low in this cycle when the line is a Bad Line.</summary>
        MatrixBusRequest = 1 << 2,

        /// <summary>VC is loaded from VCBASE, VMLI is cleared, and RC too on a Bad Line.</summary>
        LoadVideoCounter = 1 << 3,

        /// <summary>RC counts, and the display goes idle after row 7.</summary>
        CountRow = 1 << 4,

        /// <summary>The sprite Y positions are compared to switch sprite DMA on.</summary>
        SpriteDmaCheck = 1 << 5,

        /// <summary>The expansion flip-flops of the Y-expanded sprites change over.</summary>
        SpriteExpansion = 1 << 6,

        /// <summary>MC is loaded from MCBASE and the sprite display is switched on or off.</summary>
        SpriteDisplayCheck = 1 << 7,

        /// <summary>MCBASE is loaded from MC, and sprite DMA ends when it is 63.</summary>
        SpriteDataBase = 1 << 8,

        /// <summary>
        /// Clearing a Y-expansion bit in this cycle disturbs the load of MCBASE in the next one.
        /// </summary>
        SpriteCrunch = 1 << 9,

        /// <summary>A refresh access in the first half of the cycle.</summary>
        RefreshAccess = 1 << 10
    }

    /// <summary>
    /// The fixed work of every clock cycle in a raster line, for one VIC-II variant.
    /// </summary>
    /// <remarks>
    /// Source: the timing diagrams of "vic-ii.txt" 3.6.3, with the rules of 3.7.2 (VC and RC) and
    /// 3.8.1 (sprites). Cycles are numbered from 1 as in those diagrams, so index 0 is unused.
    /// </remarks>
    public sealed class VicCycleTable
    {
        private const int FirstMatrixAccess = 15;
        private const int LastMatrixAccess = 54;

        // BA goes low three cycles before the first access that takes the second half of a cycle.
        private const int BusRequestLead = 3;

        /// <summary>Events per cycle.</summary>
        public readonly VicCycleEvents[] Events;

        /// <summary>
        /// The sprite whose pointer is read in the first half of the cycle and whose first data
        /// byte is read in the second half, or -1.
        /// </summary>
        public readonly sbyte[] PointerSprite;

        /// <summary>
        /// The sprite whose second and third data bytes are read in the cycle, or -1.
        /// </summary>
        public readonly sbyte[] DataSprite;

        /// <summary>Sprites (one bit each) that hold BA low in the cycle while their DMA is on.</summary>
        public readonly byte[] SpriteBusRequest;

        /// <summary>
        /// X coordinate of the first of the 8 dots of the cycle, on the scale of the sprite X
        /// registers. A sprite register write reaches these dots as "vic-ii.txt" 3.8.1 describes.
        /// </summary>
        public readonly ushort[] FirstDotX;

        /// <summary>
        /// Initializes a new instance of the <see cref="VicCycleTable"/> class.
        /// </summary>
        /// <param name="cyclesPerLine">63 for the 6569, 65 for the 6567R8.</param>
        /// <param name="sprite0Cycle">The cycle of the pointer access of sprite 0.</param>
        public VicCycleTable(int cyclesPerLine, int sprite0Cycle)
        {
            Events = new VicCycleEvents[cyclesPerLine + 1];
            PointerSprite = new sbyte[cyclesPerLine + 1];
            DataSprite = new sbyte[cyclesPerLine + 1];
            SpriteBusRequest = new byte[cyclesPerLine + 1];
            FirstDotX = new ushort[cyclesPerLine + 1];

            for (int cycle = 0; cycle <= cyclesPerLine; cycle++)
            {
                PointerSprite[cycle] = -1;
                DataSprite[cycle] = -1;
            }

            for (int cycle = FirstMatrixAccess; cycle <= LastMatrixAccess; cycle++)
            {
                Events[cycle] |= VicCycleEvents.MatrixAccess;
                Events[cycle + 1] |= VicCycleEvents.GraphicsAccess;
            }
            for (int cycle = FirstMatrixAccess - BusRequestLead; cycle <= LastMatrixAccess; cycle++)
            {
                Events[cycle] |= VicCycleEvents.MatrixBusRequest;
            }

            for (int cycle = 11; cycle <= 15; cycle++)
            {
                Events[cycle] |= VicCycleEvents.RefreshAccess;
            }
            Events[14] |= VicCycleEvents.LoadVideoCounter;
            Events[15] |= VicCycleEvents.SpriteCrunch;
            Events[16] |= VicCycleEvents.SpriteDataBase;
            Events[56] |= VicCycleEvents.SpriteExpansion;
            Events[58] |= VicCycleEvents.CountRow;
            Events[sprite0Cycle - 3] |= VicCycleEvents.SpriteDmaCheck;
            Events[sprite0Cycle - 2] |= VicCycleEvents.SpriteDmaCheck;
            Events[sprite0Cycle] |= VicCycleEvents.SpriteDisplayCheck;

            for (int sprite = 0; sprite < VicConstants.NUM_MOBS; sprite++)
            {
                int pointer = sprite0Cycle + (sprite * 2);
                PointerSprite[Wrap(pointer, cyclesPerLine)] = (sbyte)sprite;
                DataSprite[Wrap(pointer + 1, cyclesPerLine)] = (sbyte)sprite;
                for (int cycle = pointer - BusRequestLead; cycle <= pointer + 1; cycle++)
                {
                    SpriteBusRequest[Wrap(cycle, cyclesPerLine)] |= (byte)(1 << sprite);
                }
            }

            // Cycle 14 holds X 0, and cycles 1-13 the last coordinates before it. The 6567R8 has
            // 65 * 8 = 520 dots for 512 coordinates; its counter stands still for the 8 dots of
            // cycle 63.
            for (int cycle = 1; cycle <= cyclesPerLine; cycle++)
            {
                int x = (cycle - 14) * 8;
                if (cycle < 14)
                {
                    x += cyclesPerLine == 65 ? 512 : 504;
                }
                else if (cyclesPerLine == 65 && cycle >= 63)
                {
                    x -= 8;
                }
                FirstDotX[cycle] = (ushort)x;
            }
        }

        private static int Wrap(int cycle, int cyclesPerLine)
        {
            return cycle > cyclesPerLine ? cycle - cyclesPerLine : cycle;
        }
    }
}
