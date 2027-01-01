//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Denise
{
    /// <summary>
    /// The registers of Denise. The number of each is its offset from $DFF000.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix A (register summary) and appendix B (registers in address order).
    /// </remarks>
    public enum DeniseRegister
    {
        /// <summary>
        /// Port 1 (mouse): movement counters.
        /// </summary>
        [Description("Port 1 (mouse): movement counters")]
        [ChipRegisterBits(typeof(DenisePortCounterBits), Access = RegisterAccess.ReadOnly)]
        JOY0DAT = 0x0A,

        /// <summary>
        /// Port 2 (joystick): movement counters, or the joystick switches.
        /// </summary>
        [Description("Port 2 (joystick): movement counters, or the joystick switches")]
        [ChipRegisterBits(typeof(DenisePortCounterBits), Access = RegisterAccess.ReadOnly)]
        JOY1DAT = 0x0C,

        /// <summary>
        /// What has touched what. Reading clears it.
        /// </summary>
        [Description("What has touched what. Reading clears it")]
        [ChipRegisterBits(typeof(DeniseCollisionBits), Access = RegisterAccess.ReadHasSideEffects)]
        CLXDAT = 0x0E,

        /// <summary>
        /// Display window: left edge. Write only; shows what the chip holds; Agnus has the lines.
        /// </summary>
        [Description("Display window: left edge. Write only; shows what the chip holds; Agnus has the lines")]
        [ChipRegisterBits(typeof(DeniseWindowColumnBits), Access = RegisterAccess.WriteOnly)]
        DIWSTRT = 0x8E,

        /// <summary>
        /// Display window: right edge. Write only; shows what the chip holds; Agnus has the lines.
        /// </summary>
        [Description("Display window: right edge. Write only; shows what the chip holds; Agnus has the lines")]
        [ChipRegisterBits(typeof(DeniseWindowColumnBits), Access = RegisterAccess.WriteOnly)]
        DIWSTOP = 0x90,

        /// <summary>
        /// Which planes and sprites count for a touch. Write only; shows what the chip holds.
        /// </summary>
        [Description("Which planes and sprites count for a touch. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseCollisionControlBits), Access = RegisterAccess.WriteOnly)]
        CLXCON = 0x98,

        /// <summary>
        /// Bitplanes: how many, resolution, colour mode. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplanes: how many, resolution, colour mode. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaPlaneControl0Bits), Access = RegisterAccess.WriteOnly)]
        BPLCON0 = 0x100,

        /// <summary>
        /// Horizontal scroll of the two playfields. Write only; shows what the chip holds.
        /// </summary>
        [Description("Horizontal scroll of the two playfields. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseScrollBits), Access = RegisterAccess.WriteOnly)]
        BPLCON1 = 0x102,

        /// <summary>
        /// What is in front: playfields and sprites. Write only; shows what the chip holds.
        /// </summary>
        [Description("What is in front: playfields and sprites. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DenisePriorityBits), Access = RegisterAccess.WriteOnly)]
        BPLCON2 = 0x104,

        /// <summary>
        /// Bitplane 1: the 16 dots held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 1: the 16 dots held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL1DAT = 0x110,

        /// <summary>
        /// Bitplane 2: the 16 dots held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 2: the 16 dots held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL2DAT = 0x112,

        /// <summary>
        /// Bitplane 3: the 16 dots held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 3: the 16 dots held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL3DAT = 0x114,

        /// <summary>
        /// Bitplane 4: the 16 dots held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 4: the 16 dots held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL4DAT = 0x116,

        /// <summary>
        /// Bitplane 5: the 16 dots held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 5: the 16 dots held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL5DAT = 0x118,

        /// <summary>
        /// Bitplane 6: the 16 dots held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 6: the 16 dots held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL6DAT = 0x11A,

        /// <summary>
        /// Sprite 0: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 0: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR0POS = 0x140,

        /// <summary>
        /// Sprite 0: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 0: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR0CTL = 0x142,

        /// <summary>
        /// Sprite 0: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 0: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR0DATA = 0x144,

        /// <summary>
        /// Sprite 0: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 0: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR0DATB = 0x146,

        /// <summary>
        /// Sprite 1: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 1: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR1POS = 0x148,

        /// <summary>
        /// Sprite 1: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 1: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR1CTL = 0x14A,

        /// <summary>
        /// Sprite 1: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 1: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR1DATA = 0x14C,

        /// <summary>
        /// Sprite 1: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 1: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR1DATB = 0x14E,

        /// <summary>
        /// Sprite 2: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 2: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR2POS = 0x150,

        /// <summary>
        /// Sprite 2: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 2: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR2CTL = 0x152,

        /// <summary>
        /// Sprite 2: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 2: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR2DATA = 0x154,

        /// <summary>
        /// Sprite 2: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 2: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR2DATB = 0x156,

        /// <summary>
        /// Sprite 3: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 3: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR3POS = 0x158,

        /// <summary>
        /// Sprite 3: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 3: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR3CTL = 0x15A,

        /// <summary>
        /// Sprite 3: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 3: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR3DATA = 0x15C,

        /// <summary>
        /// Sprite 3: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 3: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR3DATB = 0x15E,

        /// <summary>
        /// Sprite 4: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 4: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR4POS = 0x160,

        /// <summary>
        /// Sprite 4: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 4: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR4CTL = 0x162,

        /// <summary>
        /// Sprite 4: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 4: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR4DATA = 0x164,

        /// <summary>
        /// Sprite 4: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 4: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR4DATB = 0x166,

        /// <summary>
        /// Sprite 5: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 5: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR5POS = 0x168,

        /// <summary>
        /// Sprite 5: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 5: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR5CTL = 0x16A,

        /// <summary>
        /// Sprite 5: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 5: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR5DATA = 0x16C,

        /// <summary>
        /// Sprite 5: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 5: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR5DATB = 0x16E,

        /// <summary>
        /// Sprite 6: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 6: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR6POS = 0x170,

        /// <summary>
        /// Sprite 6: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 6: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR6CTL = 0x172,

        /// <summary>
        /// Sprite 6: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 6: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR6DATA = 0x174,

        /// <summary>
        /// Sprite 6: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 6: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR6DATB = 0x176,

        /// <summary>
        /// Sprite 7: where it begins. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 7: where it begins. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpritePositionBits), Access = RegisterAccess.WriteOnly)]
        SPR7POS = 0x178,

        /// <summary>
        /// Sprite 7: where it ends, joined or not. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 7: where it ends, joined or not. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaSpriteControlBits), Access = RegisterAccess.WriteOnly)]
        SPR7CTL = 0x17A,

        /// <summary>
        /// Sprite 7: low bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 7: low bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR7DATA = 0x17C,

        /// <summary>
        /// Sprite 7: high bit of the first 16 dots. Write only; shows what the chip holds.
        /// </summary>
        [Description("Sprite 7: high bit of the first 16 dots. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SPR7DATB = 0x17E,

        /// <summary>
        /// Colour 0. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 0. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR00 = 0x180,

        /// <summary>
        /// Colour 1. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 1. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR01 = 0x182,

        /// <summary>
        /// Colour 2. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 2. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR02 = 0x184,

        /// <summary>
        /// Colour 3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR03 = 0x186,

        /// <summary>
        /// Colour 4. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 4. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR04 = 0x188,

        /// <summary>
        /// Colour 5. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 5. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR05 = 0x18A,

        /// <summary>
        /// Colour 6. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 6. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR06 = 0x18C,

        /// <summary>
        /// Colour 7. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 7. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR07 = 0x18E,

        /// <summary>
        /// Colour 8. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 8. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR08 = 0x190,

        /// <summary>
        /// Colour 9. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 9. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR09 = 0x192,

        /// <summary>
        /// Colour 10. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 10. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR10 = 0x194,

        /// <summary>
        /// Colour 11. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 11. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR11 = 0x196,

        /// <summary>
        /// Colour 12. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 12. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR12 = 0x198,

        /// <summary>
        /// Colour 13. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 13. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR13 = 0x19A,

        /// <summary>
        /// Colour 14. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 14. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR14 = 0x19C,

        /// <summary>
        /// Colour 15. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 15. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR15 = 0x19E,

        /// <summary>
        /// Colour 16. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 16. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR16 = 0x1A0,

        /// <summary>
        /// Colour 17. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 17. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR17 = 0x1A2,

        /// <summary>
        /// Colour 18. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 18. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR18 = 0x1A4,

        /// <summary>
        /// Colour 19. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 19. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR19 = 0x1A6,

        /// <summary>
        /// Colour 20. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 20. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR20 = 0x1A8,

        /// <summary>
        /// Colour 21. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 21. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR21 = 0x1AA,

        /// <summary>
        /// Colour 22. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 22. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR22 = 0x1AC,

        /// <summary>
        /// Colour 23. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 23. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR23 = 0x1AE,

        /// <summary>
        /// Colour 24. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 24. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR24 = 0x1B0,

        /// <summary>
        /// Colour 25. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 25. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR25 = 0x1B2,

        /// <summary>
        /// Colour 26. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 26. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR26 = 0x1B4,

        /// <summary>
        /// Colour 27. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 27. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR27 = 0x1B6,

        /// <summary>
        /// Colour 28. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 28. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR28 = 0x1B8,

        /// <summary>
        /// Colour 29. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 29. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR29 = 0x1BA,

        /// <summary>
        /// Colour 30. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 30. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR30 = 0x1BC,

        /// <summary>
        /// Colour 31. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 31. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR31 = 0x1BE,
    }

    /// <summary>
    /// JOY0DAT and JOY1DAT.
    /// </summary>
    [Flags]
    public enum DenisePortCounterBits : ushort
    {
        /// <summary>
        /// Mouse: horizontal counter. Joystick: bit 1 = right, bit 0 with bit 1 turned round = back.
        /// </summary>
        [Description("Mouse: horizontal counter. Joystick: bit 1 = right, bit 0 with bit 1 turned round = back")]
        Horizontal = 0x00FF,

        /// <summary>
        /// Mouse: vertical counter. Joystick: bit 9 = left, bit 8 with bit 9 turned round = forward.
        /// </summary>
        [Description("Mouse: vertical counter. Joystick: bit 9 = left, bit 8 with bit 9 turned round = forward")]
        Vertical = 0xFF00,
    }

    /// <summary>
    /// CLXDAT.
    /// </summary>
    [Flags]
    public enum DeniseCollisionBits : ushort
    {
        /// <summary>
        /// Odd planes and even planes.
        /// </summary>
        [Description("Odd planes and even planes")]
        PF1_PF2 = 1 << 0,

        /// <summary>
        /// Odd planes and sprite 0 or 1.
        /// </summary>
        [Description("Odd planes and sprite 0 or 1")]
        PF1_SP0 = 1 << 1,

        /// <summary>
        /// Odd planes and sprite 2 or 3.
        /// </summary>
        [Description("Odd planes and sprite 2 or 3")]
        PF1_SP2 = 1 << 2,

        /// <summary>
        /// Odd planes and sprite 4 or 5.
        /// </summary>
        [Description("Odd planes and sprite 4 or 5")]
        PF1_SP4 = 1 << 3,

        /// <summary>
        /// Odd planes and sprite 6 or 7.
        /// </summary>
        [Description("Odd planes and sprite 6 or 7")]
        PF1_SP6 = 1 << 4,

        /// <summary>
        /// Even planes and sprite 0 or 1.
        /// </summary>
        [Description("Even planes and sprite 0 or 1")]
        PF2_SP0 = 1 << 5,

        /// <summary>
        /// Even planes and sprite 2 or 3.
        /// </summary>
        [Description("Even planes and sprite 2 or 3")]
        PF2_SP2 = 1 << 6,

        /// <summary>
        /// Even planes and sprite 4 or 5.
        /// </summary>
        [Description("Even planes and sprite 4 or 5")]
        PF2_SP4 = 1 << 7,

        /// <summary>
        /// Even planes and sprite 6 or 7.
        /// </summary>
        [Description("Even planes and sprite 6 or 7")]
        PF2_SP6 = 1 << 8,

        /// <summary>
        /// Sprites 0 or 1 and 2 or 3.
        /// </summary>
        [Description("Sprites 0 or 1 and 2 or 3")]
        SP0_SP2 = 1 << 9,

        /// <summary>
        /// Sprites 0 or 1 and 4 or 5.
        /// </summary>
        [Description("Sprites 0 or 1 and 4 or 5")]
        SP0_SP4 = 1 << 10,

        /// <summary>
        /// Sprites 0 or 1 and 6 or 7.
        /// </summary>
        [Description("Sprites 0 or 1 and 6 or 7")]
        SP0_SP6 = 1 << 11,

        /// <summary>
        /// Sprites 2 or 3 and 4 or 5.
        /// </summary>
        [Description("Sprites 2 or 3 and 4 or 5")]
        SP2_SP4 = 1 << 12,

        /// <summary>
        /// Sprites 2 or 3 and 6 or 7.
        /// </summary>
        [Description("Sprites 2 or 3 and 6 or 7")]
        SP2_SP6 = 1 << 13,

        /// <summary>
        /// Sprites 4 or 5 and 6 or 7.
        /// </summary>
        [Description("Sprites 4 or 5 and 6 or 7")]
        SP4_SP6 = 1 << 14,
    }

    /// <summary>
    /// The part of DIWSTRT and DIWSTOP that Denise uses.
    /// </summary>
    [Flags]
    public enum DeniseWindowColumnBits : ushort
    {
        /// <summary>
        /// Column, bits 7 to 0.
        /// </summary>
        [Description("Column, bits 7 to 0")]
        Column = 0x00FF,
    }

    /// <summary>
    /// CLXCON.
    /// </summary>
    [Flags]
    public enum DeniseCollisionControlBits : ushort
    {
        /// <summary>
        /// The value each plane 6 to 1 must have for a touch.
        /// </summary>
        [Description("The value each plane 6 to 1 must have for a touch")]
        Match = 0x003F,

        /// <summary>
        /// Which planes 6 to 1 count.
        /// </summary>
        [Description("Which planes 6 to 1 count")]
        EnablePlanes = 0x0FC0,

        /// <summary>
        /// Sprite 1 counts with sprite 0.
        /// </summary>
        [Description("Sprite 1 counts with sprite 0")]
        ENSP1 = 1 << 12,

        /// <summary>
        /// Sprite 3 counts with sprite 2.
        /// </summary>
        [Description("Sprite 3 counts with sprite 2")]
        ENSP3 = 1 << 13,

        /// <summary>
        /// Sprite 5 counts with sprite 4.
        /// </summary>
        [Description("Sprite 5 counts with sprite 4")]
        ENSP5 = 1 << 14,

        /// <summary>
        /// Sprite 7 counts with sprite 6.
        /// </summary>
        [Description("Sprite 7 counts with sprite 6")]
        ENSP7 = 1 << 15,
    }

    /// <summary>
    /// BPLCON1.
    /// </summary>
    [Flags]
    public enum DeniseScrollBits : ushort
    {
        /// <summary>
        /// Playfield 1 (odd planes) moved right, in dots.
        /// </summary>
        [Description("Playfield 1 (odd planes) moved right, in dots")]
        PF1H = 0x000F,

        /// <summary>
        /// Playfield 2 (even planes) moved right, in dots.
        /// </summary>
        [Description("Playfield 2 (even planes) moved right, in dots")]
        PF2H = 0x00F0,
    }

    /// <summary>
    /// BPLCON2.
    /// </summary>
    [Flags]
    public enum DenisePriorityBits : ushort
    {
        /// <summary>
        /// Playfield 1: in front of it are this many sprite pairs.
        /// </summary>
        [Description("Playfield 1: in front of it are this many sprite pairs")]
        PF1P = 0x0007,

        /// <summary>
        /// Playfield 2: in front of it are this many sprite pairs.
        /// </summary>
        [Description("Playfield 2: in front of it are this many sprite pairs")]
        PF2P = 0x0038,

        /// <summary>
        /// Playfield 2 is in front of playfield 1.
        /// </summary>
        [Description("Playfield 2 is in front of playfield 1")]
        PF2PRI = 1 << 6,
    }

    /// <summary>
    /// A colour register.
    /// </summary>
    [Flags]
    public enum DeniseColorBits : ushort
    {
        /// <summary>
        /// Blue, 0 to 15.
        /// </summary>
        [Description("Blue, 0 to 15")]
        Blue = 0x000F,

        /// <summary>
        /// Green, 0 to 15.
        /// </summary>
        [Description("Green, 0 to 15")]
        Green = 0x00F0,

        /// <summary>
        /// Red, 0 to 15.
        /// </summary>
        [Description("Red, 0 to 15")]
        Red = 0x0F00,
    }
}
