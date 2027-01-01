//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// The inside of the chip at one moment, for the debugger. Taking it changes nothing.
    /// </summary>
    public readonly struct Vic2State
    {
        /// <summary>
        /// The step of the line that was done last.
        /// </summary>
        public Vic2Step Step { get; init; }

        /// <summary>
        /// The line number RASTER.
        /// </summary>
        public int RasterLine { get; init; }

        /// <summary>
        /// The line that asks for an interrupt.
        /// </summary>
        public int InterruptLine { get; init; }

        /// <summary>
        /// The bad line condition ([B] 3.5).
        /// </summary>
        public bool BadLine { get; init; }

        /// <summary>
        /// True in display state, false in idle state ([B] 3.7.1).
        /// </summary>
        public bool DisplayState { get; init; }

        /// <summary>
        /// VC ([B] 3.7.2).
        /// </summary>
        public int Vc { get; init; }

        /// <summary>
        /// VCBASE ([B] 3.7.2).
        /// </summary>
        public int VcBase { get; init; }

        /// <summary>
        /// RC ([B] 3.7.2).
        /// </summary>
        public int Rc { get; init; }

        /// <summary>
        /// VMLI ([B] 3.7.2).
        /// </summary>
        public int Vmli { get; init; }

        /// <summary>
        /// The bits left in the shift register of the graphics ([B] 3.7.3).
        /// </summary>
        public int GraphicsShiftRegister { get; init; }

        /// <summary>
        /// True while BA is low ([B] 2.4.3).
        /// </summary>
        public bool BaLow { get; init; }

        /// <summary>
        /// True if AEC stayed low in the second half of the clock: the chip had the bus ([B] 2.4.3).
        /// </summary>
        public bool AecLow { get; init; }

        /// <summary>
        /// The main border flip-flop ([B] 3.9).
        /// </summary>
        public bool MainBorder { get; init; }

        /// <summary>
        /// The vertical border flip-flop ([B] 3.9).
        /// </summary>
        public bool VerticalBorder { get; init; }

        /// <summary>
        /// The sprites with their DMA on, one bit each ([B] 3.8.1).
        /// </summary>
        public int SpriteDma { get; init; }

        /// <summary>
        /// The sprites with their display on, one bit each ([B] 3.8.1).
        /// </summary>
        public int SpriteDisplay { get; init; }

        /// <summary>
        /// The sprites whose shift register runs, one bit each ([B] 3.8.1).
        /// </summary>
        public int SpritesRunning { get; init; }

        /// <summary>
        /// The "advance line" flip-flops of the Y expansion, one bit each ([B] 3.8.1).
        /// </summary>
        public int SpriteAdvanceLine { get; init; }
    }
}
