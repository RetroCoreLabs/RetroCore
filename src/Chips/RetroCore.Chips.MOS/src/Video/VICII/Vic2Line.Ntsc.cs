//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using static RetroCore.Chips.MOS.Video.VICII.Vic2FirstHalf;
using static RetroCore.Chips.MOS.Video.VICII.Vic2SecondHalf;
using static RetroCore.Chips.MOS.Video.VICII.Vic2StepActions;

namespace RetroCore.Chips.MOS.Video.VICII
{
    // The longer lines. A star marks each row whose reads, BA or actions are not those of the 6569 at the same clock.
    //
    // What moves:                        6569 (63)    6567R56A (64)    6567R8, 8562, 6572 (65)
    //   idle reads after the graphics     56, 57       56-58            56-58
    //   sprites 0, 1, 2                   58-63        59-64            59-64
    //   sprite 3                          1, 2         1, 2             65, 1
    //   sprites 4-7                       3-10         3-10             2-9
    //   idle read before the refresh      -            -                10
    //   check for the sprite DMA          55, 56       56, 57           56, 57
    //   check for the sprite display      58           58               59
    //
    // [B] 3.8.1 gives the clocks of the sprite steps for the 6569 only. No document gives those of the longer lines: the
    // two checks stand here where they fit the BA of sprite 0 in the diagrams of [B] 3.6.3. That VC is loaded in clock 14
    // and RC counts in clock 58 there too is also [no document].
    public sealed partial class Vic2Line
    {
        /// <summary>
        /// The line of the 6567R56A: 64 clocks, one idle read more after the graphics. X runs through all 512 values.
        /// </summary>
        public static Vic2Line Clocks64 { get; } = new Vic2Line(new Vic2Step[]
        {
            //   clock  X of both halves  first half   second half       BA low for        counters, flip-flops, border comparisons
            Step( 1, 0x19C, 0x1A0, Pointer(3),  SpriteByte1,      Sprites(3, 4),    NextLine),                   // [B 3.12] RASTER +1, compared with the interrupt line
            Step( 2, 0x1A4, 0x1A8, Byte2(3),    SpriteByte3,      Sprites(3, 4, 5), StartFrame),                 // [B 3.12, 3.7.2 rule 1, 3.13, 3.11] after the last line only
            Step( 3, 0x1AC, 0x1B0, Pointer(4),  SpriteByte1,      Sprites(4, 5),    None),
            Step( 4, 0x1B4, 0x1B8, Byte2(4),    SpriteByte3,      Sprites(4, 5, 6), None),
            Step( 5, 0x1BC, 0x1C0, Pointer(5),  SpriteByte1,      Sprites(5, 6),    None),
            Step( 6, 0x1C4, 0x1C8, Byte2(5),    SpriteByte3,      Sprites(5, 6, 7), None),
            Step( 7, 0x1CC, 0x1D0, Pointer(6),  SpriteByte1,      Sprites(6, 7),    None),
            Step( 8, 0x1D4, 0x1D8, Byte2(6),    SpriteByte3,      Sprites(6, 7),    None),
            Step( 9, 0x1DC, 0x1E0, Pointer(7),  SpriteByte1,      Sprites(7),       None),
            Step(10, 0x1E4, 0x1E8, Byte2(7),    SpriteByte3,      Sprites(7),       None),
            Step(11, 0x1EC, 0x1F0, Refresh,     Processor,        Nobody,           None),                       // [B 3.13] refresh, 5 times
            Step(12, 0x1F4, 0x1F8, Refresh,     Processor,        BadLine,          None),                       // [B 3.7.2 rule 3] BA for the character pointers
            Step(13, 0x1FC, 0x000, Refresh,     Processor,        BadLine,          None),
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
            Step(55, 0x14C, 0x150, Graphics,    Processor,        Nobody,           RightBorder38),              // * the last graphics; [B 3.9] X 335
            Step(56, 0x154, 0x158, Idle,        Processor,        Sprites(0),       CheckSpriteDma | TurnExpansion | RightBorder40), // [B 3.8.1 rules 2, 3]; [B 3.9] X 344
            Step(57, 0x15C, 0x160, Idle,        Processor,        Sprites(0),       CheckSpriteDma),             // * [B 3.8.1 rule 2]
            Step(58, 0x164, 0x168, Idle,        Processor,        Sprites(0, 1),    EndTextLine | CheckSpriteDisplay), // * [B 3.7.2 rule 5]; [B 3.8.1 rule 4]
            Step(59, 0x16C, 0x170, Pointer(0),  SpriteByte1,      Sprites(0, 1),    None),                       // *
            Step(60, 0x174, 0x178, Byte2(0),    SpriteByte3,      Sprites(0, 1, 2), None),                       // *
            Step(61, 0x17C, 0x180, Pointer(1),  SpriteByte1,      Sprites(1, 2),    None),                       // *
            Step(62, 0x184, 0x188, Byte2(1),    SpriteByte3,      Sprites(1, 2, 3), None),                       // *
            Step(63, 0x18C, 0x190, Pointer(2),  SpriteByte1,      Sprites(2, 3),    None),                       // *
            Step(64, 0x194, 0x198, Byte2(2),    SpriteByte3,      Sprites(2, 3, 4), None),                       // *
        });

        /// <summary>
        /// The line of the 6567R8, 8562 and 6572: 65 clocks. The line has 520 dots and X only 512 values, so the counter
        /// stands still for eight dots.
        /// </summary>
        /// <remarks>
        /// [B] 3.6.3 shows $18C in four halves in a row, one more than fits. Here the counter stands at $18C in the two
        /// halves of clock 63 and goes on from there in clock 64; that the first of the four, in clock 62, is $188 and not
        /// $18C is [no document].
        /// </remarks>
        public static Vic2Line Clocks65 { get; } = new Vic2Line(new Vic2Step[]
        {
            //   clock  X of both halves  first half   second half       BA low for        counters, flip-flops, border comparisons
            Step( 1, 0x19C, 0x1A0, Byte2(3),    SpriteByte3,      Sprites(3, 4, 5), NextLine),                   // * [B 3.12] RASTER +1, compared with the interrupt line
            Step( 2, 0x1A4, 0x1A8, Pointer(4),  SpriteByte1,      Sprites(4, 5),    StartFrame),                 // * [B 3.12, 3.7.2 rule 1, 3.13, 3.11] after the last line only
            Step( 3, 0x1AC, 0x1B0, Byte2(4),    SpriteByte3,      Sprites(4, 5, 6), None),                       // *
            Step( 4, 0x1B4, 0x1B8, Pointer(5),  SpriteByte1,      Sprites(5, 6),    None),                       // *
            Step( 5, 0x1BC, 0x1C0, Byte2(5),    SpriteByte3,      Sprites(5, 6, 7), None),                       // *
            Step( 6, 0x1C4, 0x1C8, Pointer(6),  SpriteByte1,      Sprites(6, 7),    None),                       // *
            Step( 7, 0x1CC, 0x1D0, Byte2(6),    SpriteByte3,      Sprites(6, 7),    None),                       // *
            Step( 8, 0x1D4, 0x1D8, Pointer(7),  SpriteByte1,      Sprites(7),       None),                       // *
            Step( 9, 0x1DC, 0x1E0, Byte2(7),    SpriteByte3,      Sprites(7),       None),                       // *
            Step(10, 0x1E4, 0x1E8, Idle,        Processor,        Nobody,           None),                       // *
            Step(11, 0x1EC, 0x1F0, Refresh,     Processor,        Nobody,           None),                       // [B 3.13] refresh, 5 times
            Step(12, 0x1F4, 0x1F8, Refresh,     Processor,        BadLine,          None),                       // [B 3.7.2 rule 3] BA for the character pointers
            Step(13, 0x1FC, 0x000, Refresh,     Processor,        BadLine,          None),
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
            Step(55, 0x14C, 0x150, Graphics,    Processor,        Nobody,           RightBorder38),              // * the last graphics; [B 3.9] X 335
            Step(56, 0x154, 0x158, Idle,        Processor,        Sprites(0),       CheckSpriteDma | TurnExpansion | RightBorder40), // [B 3.8.1 rules 2, 3]; [B 3.9] X 344
            Step(57, 0x15C, 0x160, Idle,        Processor,        Sprites(0),       CheckSpriteDma),             // * [B 3.8.1 rule 2]
            Step(58, 0x164, 0x168, Idle,        Processor,        Sprites(0, 1),    EndTextLine),                // * [B 3.7.2 rule 5]
            Step(59, 0x16C, 0x170, Pointer(0),  SpriteByte1,      Sprites(0, 1),    CheckSpriteDisplay),         // * [B 3.8.1 rule 4]
            Step(60, 0x174, 0x178, Byte2(0),    SpriteByte3,      Sprites(0, 1, 2), None),                       // *
            Step(61, 0x17C, 0x180, Pointer(1),  SpriteByte1,      Sprites(1, 2),    None),                       // *
            Step(62, 0x184, 0x188, Byte2(1),    SpriteByte3,      Sprites(1, 2, 3), None),                       // *
            Step(63, 0x18C, 0x18C, Pointer(2),  SpriteByte1,      Sprites(2, 3),    None),                       // *
            Step(64, 0x18C, 0x190, Byte2(2),    SpriteByte3,      Sprites(2, 3, 4), None),                       // *
            Step(65, 0x194, 0x198, Pointer(3),  SpriteByte1,      Sprites(3, 4),    None),                       // *
        });
    }
}
