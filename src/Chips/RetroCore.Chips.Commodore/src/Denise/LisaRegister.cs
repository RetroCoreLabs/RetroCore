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
    /// The registers of Lisa. The number of each is its offset from $DFF000.
    /// </summary>
    /// <remarks>
    /// Amiga Hardware Reference Manual, appendix A (register summary) and appendix B (registers in address order). The
    /// registers of the advanced chip set: AA chip set specification.
    /// </remarks>
    public enum LisaRegister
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
        /// Kind of chip: the low byte is $F8 for Lisa.
        /// </summary>
        [Description("Kind of chip: the low byte is $F8 for Lisa")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        LISAID = 0x7C,

        /// <summary>
        /// Display window: left edge. Write only; shows what the chip holds; Alice has the lines.
        /// </summary>
        [Description("Display window: left edge. Write only; shows what the chip holds; Alice has the lines")]
        [ChipRegisterBits(typeof(DeniseWindowColumnBits), Access = RegisterAccess.WriteOnly)]
        DIWSTRT = 0x8E,

        /// <summary>
        /// Display window: right edge. Write only; shows what the chip holds; Alice has the lines.
        /// </summary>
        [Description("Display window: right edge. Write only; shows what the chip holds; Alice has the lines")]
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
        [ChipRegisterBits(typeof(AmigaPlaneControl0AgaBits), Access = RegisterAccess.WriteOnly)]
        BPLCON0 = 0x100,

        /// <summary>
        /// Horizontal scroll of the two playfields. Write only; shows what the chip holds.
        /// </summary>
        [Description("Horizontal scroll of the two playfields. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(LisaScrollBits), Access = RegisterAccess.WriteOnly)]
        BPLCON1 = 0x102,

        /// <summary>
        /// What is in front: playfields and sprites. Write only; shows what the chip holds.
        /// </summary>
        [Description("What is in front: playfields and sprites. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(LisaPriorityBits), Access = RegisterAccess.WriteOnly)]
        BPLCON2 = 0x104,

        /// <summary>
        /// Colour bank, sprite resolution, border. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour bank, sprite resolution, border. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(LisaPlaneControl3Bits), Access = RegisterAccess.WriteOnly)]
        BPLCON3 = 0x106,

        /// <summary>
        /// Colours of the sprites, and a mask on the plane colours. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colours of the sprites, and a mask on the plane colours. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(LisaPlaneControl4Bits), Access = RegisterAccess.WriteOnly)]
        BPLCON4 = 0x10C,

        /// <summary>
        /// Planes 7 and 8 for a touch. Write only; shows what the chip holds.
        /// </summary>
        [Description("Planes 7 and 8 for a touch. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(LisaCollisionControl2Bits), Access = RegisterAccess.WriteOnly)]
        CLXCON2 = 0x10E,

        /// <summary>
        /// Bitplane 1: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 1: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL1DAT = 0x110,

        /// <summary>
        /// Bitplane 2: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 2: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL2DAT = 0x112,

        /// <summary>
        /// Bitplane 3: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 3: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL3DAT = 0x114,

        /// <summary>
        /// Bitplane 4: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 4: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL4DAT = 0x116,

        /// <summary>
        /// Bitplane 5: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 5: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL5DAT = 0x118,

        /// <summary>
        /// Bitplane 6: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 6: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL6DAT = 0x11A,

        /// <summary>
        /// Bitplane 7: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 7: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL7DAT = 0x11C,

        /// <summary>
        /// Bitplane 8: the first 16 dots of the word held. Write only; shows what the chip holds.
        /// </summary>
        [Description("Bitplane 8: the first 16 dots of the word held. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        BPL8DAT = 0x11E,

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
        /// Colour 0 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 0 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR00 = 0x180,

        /// <summary>
        /// Colour 1 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 1 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR01 = 0x182,

        /// <summary>
        /// Colour 2 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 2 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR02 = 0x184,

        /// <summary>
        /// Colour 3 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 3 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR03 = 0x186,

        /// <summary>
        /// Colour 4 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 4 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR04 = 0x188,

        /// <summary>
        /// Colour 5 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 5 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR05 = 0x18A,

        /// <summary>
        /// Colour 6 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 6 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR06 = 0x18C,

        /// <summary>
        /// Colour 7 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 7 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR07 = 0x18E,

        /// <summary>
        /// Colour 8 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 8 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR08 = 0x190,

        /// <summary>
        /// Colour 9 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 9 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR09 = 0x192,

        /// <summary>
        /// Colour 10 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 10 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR10 = 0x194,

        /// <summary>
        /// Colour 11 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 11 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR11 = 0x196,

        /// <summary>
        /// Colour 12 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 12 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR12 = 0x198,

        /// <summary>
        /// Colour 13 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 13 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR13 = 0x19A,

        /// <summary>
        /// Colour 14 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 14 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR14 = 0x19C,

        /// <summary>
        /// Colour 15 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 15 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR15 = 0x19E,

        /// <summary>
        /// Colour 16 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 16 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR16 = 0x1A0,

        /// <summary>
        /// Colour 17 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 17 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR17 = 0x1A2,

        /// <summary>
        /// Colour 18 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 18 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR18 = 0x1A4,

        /// <summary>
        /// Colour 19 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 19 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR19 = 0x1A6,

        /// <summary>
        /// Colour 20 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 20 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR20 = 0x1A8,

        /// <summary>
        /// Colour 21 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 21 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR21 = 0x1AA,

        /// <summary>
        /// Colour 22 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 22 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR22 = 0x1AC,

        /// <summary>
        /// Colour 23 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 23 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR23 = 0x1AE,

        /// <summary>
        /// Colour 24 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 24 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR24 = 0x1B0,

        /// <summary>
        /// Colour 25 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 25 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR25 = 0x1B2,

        /// <summary>
        /// Colour 26 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 26 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR26 = 0x1B4,

        /// <summary>
        /// Colour 27 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 27 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR27 = 0x1B6,

        /// <summary>
        /// Colour 28 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 28 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR28 = 0x1B8,

        /// <summary>
        /// Colour 29 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 29 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR29 = 0x1BA,

        /// <summary>
        /// Colour 30 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 30 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR30 = 0x1BC,

        /// <summary>
        /// Colour 31 of the bank in BPLCON3. Write only; shows what the chip holds.
        /// </summary>
        [Description("Colour 31 of the bank in BPLCON3. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(DeniseColorBits), Access = RegisterAccess.WriteOnly)]
        COLOR31 = 0x1BE,

        /// <summary>
        /// Clock at which the blank of a line begins; used when BPLCON3 says so. Write only; shows what the chip holds.
        /// </summary>
        [Description("Clock at which the blank of a line begins; used when BPLCON3 says so. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        HBSTRT = 0x1C4,

        /// <summary>
        /// Clock at which the blank of a line ends; used when BPLCON3 says so. Write only; shows what the chip holds.
        /// </summary>
        [Description("Clock at which the blank of a line ends; used when BPLCON3 says so. Write only; shows what the chip holds")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        HBSTOP = 0x1C6,

        /// <summary>
        /// Display window: the high bits. Write only; shows what the chip holds.
        /// </summary>
        [Description("Display window: the high bits. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaWindowHighBits), Access = RegisterAccess.WriteOnly)]
        DIWHIGH = 0x1E4,

        /// <summary>
        /// Width of the bitplane and sprite fetches. Write only; shows what the chip holds.
        /// </summary>
        [Description("Width of the bitplane and sprite fetches. Write only; shows what the chip holds")]
        [ChipRegisterBits(typeof(AmigaFetchModeBits), Access = RegisterAccess.WriteOnly)]
        FMODE = 0x1FC,
    }

    /// <summary>
    /// BPLCON1 of the advanced chip set.
    /// </summary>
    [Flags]
    public enum LisaScrollBits : ushort
    {
        /// <summary>
        /// Playfield 1 moved right, bits 5 to 2, in low resolution dots.
        /// </summary>
        [Description("Playfield 1 moved right, bits 5 to 2, in low resolution dots")]
        PF1H = 0x000F,

        /// <summary>
        /// Playfield 2 moved right, bits 5 to 2, in low resolution dots.
        /// </summary>
        [Description("Playfield 2 moved right, bits 5 to 2, in low resolution dots")]
        PF2H = 0x00F0,

        /// <summary>
        /// Playfield 1: steps of 35 ns, bits 1 and 0.
        /// </summary>
        [Description("Playfield 1: steps of 35 ns, bits 1 and 0")]
        PF1Fine = 0x0300,

        /// <summary>
        /// Playfield 1: steps of 16 low resolution dots, bits 7 and 6.
        /// </summary>
        [Description("Playfield 1: steps of 16 low resolution dots, bits 7 and 6")]
        PF1High = 0x0C00,

        /// <summary>
        /// Playfield 2: steps of 35 ns, bits 1 and 0.
        /// </summary>
        [Description("Playfield 2: steps of 35 ns, bits 1 and 0")]
        PF2Fine = 0x3000,

        /// <summary>
        /// Playfield 2: steps of 16 low resolution dots, bits 7 and 6.
        /// </summary>
        [Description("Playfield 2: steps of 16 low resolution dots, bits 7 and 6")]
        PF2High = 0xC000,
    }

    /// <summary>
    /// BPLCON2 of the advanced chip set. Not listed: the genlock bits 14 to 10, which are not built.
    /// </summary>
    [Flags]
    public enum LisaPriorityBits : ushort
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

        /// <summary>
        /// The colour registers can be read.
        /// </summary>
        [Description("The colour registers can be read")]
        RDRAM = 1 << 8,

        /// <summary>
        /// Six planes do not give half-bright colours.
        /// </summary>
        [Description("Six planes do not give half-bright colours")]
        KILLEHB = 1 << 9,
    }

    /// <summary>
    /// BPLCON3.
    /// </summary>
    [Flags]
    public enum LisaPlaneControl3Bits : ushort
    {
        /// <summary>
        /// HBSTRT and HBSTOP give the blank of a line.
        /// </summary>
        [Description("HBSTRT and HBSTOP give the blank of a line")]
        EXTBLKEN = 1 << 0,

        /// <summary>
        /// Sprites are seen in the border.
        /// </summary>
        [Description("Sprites are seen in the border")]
        BRDSPRT = 1 << 1,

        /// <summary>
        /// The border is black.
        /// </summary>
        [Description("The border is black")]
        BRDRBLNK = 1 << 5,

        /// <summary>
        /// Width of a sprite dot: 0 = as on the older chips, 1 = 140 ns, 2 = 70 ns, 3 = 35 ns.
        /// </summary>
        [Description("Width of a sprite dot: 0 = as on the older chips, 1 = 140 ns, 2 = 70 ns, 3 = 35 ns")]
        SPRES = 0x00C0,

        /// <summary>
        /// Colour writes go to the low half of each colour part.
        /// </summary>
        [Description("Colour writes go to the low half of each colour part")]
        LOCT = 1 << 9,

        /// <summary>
        /// What is added to the colours of playfield 2.
        /// </summary>
        [Description("What is added to the colours of playfield 2")]
        PF2OF = 0x1C00,

        /// <summary>
        /// Which 32 of the 256 colours the colour registers show.
        /// </summary>
        [Description("Which 32 of the 256 colours the colour registers show")]
        BANK = 0xE000,
    }

    /// <summary>
    /// BPLCON4.
    /// </summary>
    [Flags]
    public enum LisaPlaneControl4Bits : ushort
    {
        /// <summary>
        /// Odd sprites: high four bits of the colour number.
        /// </summary>
        [Description("Odd sprites: high four bits of the colour number")]
        OSPRM = 0x000F,

        /// <summary>
        /// Even sprites: high four bits of the colour number.
        /// </summary>
        [Description("Even sprites: high four bits of the colour number")]
        ESPRM = 0x00F0,

        /// <summary>
        /// Turns bits of the colour number of the planes round.
        /// </summary>
        [Description("Turns bits of the colour number of the planes round")]
        BPLAM = 0xFF00,
    }

    /// <summary>
    /// CLXCON2.
    /// </summary>
    [Flags]
    public enum LisaCollisionControl2Bits : ushort
    {
        /// <summary>
        /// The value plane 7 must have for a touch.
        /// </summary>
        [Description("The value plane 7 must have for a touch")]
        MVBP7 = 1 << 0,

        /// <summary>
        /// The value plane 8 must have for a touch.
        /// </summary>
        [Description("The value plane 8 must have for a touch")]
        MVBP8 = 1 << 1,

        /// <summary>
        /// Plane 7 counts.
        /// </summary>
        [Description("Plane 7 counts")]
        ENBP7 = 1 << 6,

        /// <summary>
        /// Plane 8 counts.
        /// </summary>
        [Description("Plane 8 counts")]
        ENBP8 = 1 << 7,
    }
}
