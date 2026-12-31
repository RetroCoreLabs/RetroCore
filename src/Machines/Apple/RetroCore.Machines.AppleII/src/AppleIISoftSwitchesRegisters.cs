//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Apple IIe Technical Reference Manual: tables 2-10 (display switches), 4-6 (bank select switches), 4-7 (auxiliary memory switches), 6-5 (slot ROM switches), 2-11 and 2-12 (annunciators and other I/O)
//   Apple II Reference Manual (1979), tables 5 (screen switches), 10 (input and output) and 22 (built-in I/O locations)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Soft switches and inputs of the Apple II, as offsets from $C000. The names are Apple's.
    /// </summary>
    public enum AppleIISoftSwitch
    {
        /// <summary>
        /// 80STORE off.
        /// </summary>
        [Description("80STORE off: PAGE2 chooses the display page, $C000")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Store80Off = 0x00,

        /// <summary>
        /// 80STORE on.
        /// </summary>
        [Description("80STORE on: PAGE2 chooses main or auxiliary memory, $C001")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Store80On = 0x01,

        /// <summary>
        /// RAMRD off.
        /// </summary>
        [Description("RAMRD off: read main memory $0200-$BFFF, $C002")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        RamReadMain = 0x02,

        /// <summary>
        /// RAMRD on.
        /// </summary>
        [Description("RAMRD on: read auxiliary memory $0200-$BFFF, $C003")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        RamReadAuxiliary = 0x03,

        /// <summary>
        /// RAMWRT off.
        /// </summary>
        [Description("RAMWRT off: write main memory $0200-$BFFF, $C004")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        RamWriteMain = 0x04,

        /// <summary>
        /// RAMWRT on.
        /// </summary>
        [Description("RAMWRT on: write auxiliary memory $0200-$BFFF, $C005")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        RamWriteAuxiliary = 0x05,

        /// <summary>
        /// ROM of the slots at $C100-$C7FF, $C006.
        /// </summary>
        [Description("ROM of the slots at $C100-$C7FF, $C006")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        SlotRoms = 0x06,

        /// <summary>
        /// Built-in ROM at $C100-$CFFF, $C007.
        /// </summary>
        [Description("Built-in ROM at $C100-$CFFF, $C007")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        InternalRom = 0x07,

        /// <summary>
        /// ALTZP off.
        /// </summary>
        [Description("ALTZP off: zero page and stack in main memory, $C008")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ZeroPageMain = 0x08,

        /// <summary>
        /// ALTZP on.
        /// </summary>
        [Description("ALTZP on: zero page and stack in auxiliary memory, $C009")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ZeroPageAuxiliary = 0x09,

        /// <summary>
        /// SLOTC3ROM off.
        /// </summary>
        [Description("SLOTC3ROM off: built-in ROM at $C300, $C00A")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Slot3Internal = 0x0A,

        /// <summary>
        /// SLOTC3ROM on.
        /// </summary>
        [Description("SLOTC3ROM on: ROM of the card in slot 3 at $C300, $C00B")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Slot3Card = 0x0B,

        /// <summary>
        /// 80COL off.
        /// </summary>
        [Description("80COL off: 40 columns, $C00C")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Columns40 = 0x0C,

        /// <summary>
        /// 80COL on.
        /// </summary>
        [Description("80COL on: 80 columns, $C00D")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Columns80 = 0x0D,

        /// <summary>
        /// ALTCHAR off.
        /// </summary>
        [Description("ALTCHAR off: primary character set, $C00E")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        PrimaryCharacters = 0x0E,

        /// <summary>
        /// ALTCHAR on.
        /// </summary>
        [Description("ALTCHAR on: alternate character set, $C00F")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        AlternateCharacters = 0x0F,

        /// <summary>
        /// Reads whether bank 2 at $D000 is chosen, $C011.
        /// </summary>
        [Description("Reads whether bank 2 at $D000 is chosen, $C011")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadBank2 = 0x11,

        /// <summary>
        /// Reads whether $D000-$FFFF reads RAM, $C012.
        /// </summary>
        [Description("Reads whether $D000-$FFFF reads RAM, $C012")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadBankRam = 0x12,

        /// <summary>
        /// Reads RAMRD, $C013.
        /// </summary>
        [Description("Reads RAMRD, $C013")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadRamRead = 0x13,

        /// <summary>
        /// Reads RAMWRT, $C014.
        /// </summary>
        [Description("Reads RAMWRT, $C014")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadRamWrite = 0x14,

        /// <summary>
        /// Reads whether the built-in ROM is at $C100-$CFFF, $C015.
        /// </summary>
        [Description("Reads whether the built-in ROM is at $C100-$CFFF, $C015")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadInternalRom = 0x15,

        /// <summary>
        /// Reads ALTZP, $C016.
        /// </summary>
        [Description("Reads ALTZP, $C016")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadZeroPage = 0x16,

        /// <summary>
        /// Reads SLOTC3ROM, $C017.
        /// </summary>
        [Description("Reads SLOTC3ROM, $C017")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadSlot3 = 0x17,

        /// <summary>
        /// Reads 80STORE, $C018.
        /// </summary>
        [Description("Reads 80STORE, $C018")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadStore80 = 0x18,

        /// <summary>
        /// Reads the vertical blanking, $C019.
        /// </summary>
        [Description("Reads the vertical blanking, $C019: bit 7 is 0 in the blank lines")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadVerticalBlanking = 0x19,

        /// <summary>
        /// Reads TEXT, $C01A.
        /// </summary>
        [Description("Reads TEXT, $C01A")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadText = 0x1A,

        /// <summary>
        /// Reads MIXED, $C01B.
        /// </summary>
        [Description("Reads MIXED, $C01B")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadMixed = 0x1B,

        /// <summary>
        /// Reads PAGE2, $C01C.
        /// </summary>
        [Description("Reads PAGE2, $C01C")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadPage2 = 0x1C,

        /// <summary>
        /// Reads HIRES, $C01D.
        /// </summary>
        [Description("Reads HIRES, $C01D")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadHighResolution = 0x1D,

        /// <summary>
        /// Reads ALTCHAR, $C01E.
        /// </summary>
        [Description("Reads ALTCHAR, $C01E")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        ReadAlternateCharacters = 0x1E,

        /// <summary>
        /// Reads 80COL, $C01F.
        /// </summary>
        [Description("Reads 80COL, $C01F")]
        [ChipRegisterBits(typeof(AppleIISwitchStatusBits), Access = RegisterAccess.ReadOnly)]
        Read80Columns = 0x1F,

        /// <summary>
        /// Any access flips the cassette output, $C020.
        /// </summary>
        [Description("Any access flips the cassette output, $C020")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        CassetteOutput = 0x20,

        /// <summary>
        /// Any access moves the speaker cone, $C030.
        /// </summary>
        [Description("Any access moves the speaker cone, $C030")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Speaker = 0x30,

        /// <summary>
        /// Strobe pulse on the game connector, $C040.
        /// </summary>
        [Description("Strobe pulse on the game connector, $C040; nothing is connected to it here")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Strobe = 0x40,

        /// <summary>
        /// TEXT off.
        /// </summary>
        [Description("TEXT off: graphics, $C050")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Graphics = 0x50,

        /// <summary>
        /// TEXT on.
        /// </summary>
        [Description("TEXT on: text, $C051")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Text = 0x51,

        /// <summary>
        /// MIXED off.
        /// </summary>
        [Description("MIXED off: the whole screen is text or graphics, $C052")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        FullScreen = 0x52,

        /// <summary>
        /// MIXED on.
        /// </summary>
        [Description("MIXED on: four lines of text under the graphics, $C053")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Mixed = 0x53,

        /// <summary>
        /// PAGE2 off.
        /// </summary>
        [Description("PAGE2 off: page 1, $C054")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Page1 = 0x54,

        /// <summary>
        /// PAGE2 on.
        /// </summary>
        [Description("PAGE2 on: page 2, or page 1 in auxiliary memory when 80STORE is on, $C055")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Page2 = 0x55,

        /// <summary>
        /// HIRES off.
        /// </summary>
        [Description("HIRES off: low resolution, $C056")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        LowResolution = 0x56,

        /// <summary>
        /// HIRES on.
        /// </summary>
        [Description("HIRES on: high resolution, $C057")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        HighResolution = 0x57,

        /// <summary>
        /// Annunciator 0 off, $C058.
        /// </summary>
        [Description("Annunciator 0 off, $C058")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator0Off = 0x58,

        /// <summary>
        /// Annunciator 0 on, $C059.
        /// </summary>
        [Description("Annunciator 0 on, $C059")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator0On = 0x59,

        /// <summary>
        /// Annunciator 1 off, $C05A.
        /// </summary>
        [Description("Annunciator 1 off, $C05A")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator1Off = 0x5A,

        /// <summary>
        /// Annunciator 1 on, $C05B.
        /// </summary>
        [Description("Annunciator 1 on, $C05B")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator1On = 0x5B,

        /// <summary>
        /// Annunciator 2 off, $C05C.
        /// </summary>
        [Description("Annunciator 2 off, $C05C")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator2Off = 0x5C,

        /// <summary>
        /// Annunciator 2 on, $C05D.
        /// </summary>
        [Description("Annunciator 2 on, $C05D")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator2On = 0x5D,

        /// <summary>
        /// Annunciator 3 off, or DHIRES on while IOUDIS is on, $C05E.
        /// </summary>
        [Description("Annunciator 3 off, or DHIRES on while IOUDIS is on, $C05E")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator3Off = 0x5E,

        /// <summary>
        /// Annunciator 3 on, or DHIRES off while IOUDIS is on, $C05F.
        /// </summary>
        [Description("Annunciator 3 on, or DHIRES off while IOUDIS is on, $C05F")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Annunciator3On = 0x5F,

        /// <summary>
        /// Cassette input, $C060.
        /// </summary>
        [Description("Cassette input, $C060")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        CassetteInput = 0x60,

        /// <summary>
        /// Push button 0 and the open Apple key, $C061.
        /// </summary>
        [Description("Push button 0 and the open Apple key, $C061")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Button0 = 0x61,

        /// <summary>
        /// Push button 1 and the solid Apple key, $C062.
        /// </summary>
        [Description("Push button 1 and the solid Apple key, $C062")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Button1 = 0x62,

        /// <summary>
        /// Push button 2, $C063.
        /// </summary>
        [Description("Push button 2, $C063")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Button2 = 0x63,

        /// <summary>
        /// Timer of hand control 0, $C064.
        /// </summary>
        [Description("Timer of hand control 0, $C064")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Paddle0 = 0x64,

        /// <summary>
        /// Timer of hand control 1, $C065.
        /// </summary>
        [Description("Timer of hand control 1, $C065")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Paddle1 = 0x65,

        /// <summary>
        /// Timer of hand control 2, $C066.
        /// </summary>
        [Description("Timer of hand control 2, $C066")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Paddle2 = 0x66,

        /// <summary>
        /// Timer of hand control 3, $C067.
        /// </summary>
        [Description("Timer of hand control 3, $C067")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadOnly)]
        Paddle3 = 0x67,

        /// <summary>
        /// Any access starts the four hand control timers, $C070.
        /// </summary>
        [Description("Any access starts the four hand control timers, $C070")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        PaddleTrigger = 0x70,

        /// <summary>
        /// Reads IOUDIS.
        /// </summary>
        [Description("Reads IOUDIS (bit 7 is 1 when it is off) and starts the timers; a write turns IOUDIS on, $C07E")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadHasSideEffects)]
        IouDisable = 0x7E,

        /// <summary>
        /// Reads DHIRES and starts the timers.
        /// </summary>
        [Description("Reads DHIRES and starts the timers; a write turns IOUDIS off, $C07F")]
        [ChipRegisterBits(typeof(AppleIIGameInputBits), Access = RegisterAccess.ReadHasSideEffects)]
        DoubleHighResolution = 0x7F,

        /// <summary>
        /// Bank 2.
        /// </summary>
        [Description("Bank 2: read RAM, no writing, $C080")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank2ReadRam = 0x80,

        /// <summary>
        /// Bank 2.
        /// </summary>
        [Description("Bank 2: read ROM; two reads in a row open the RAM for writing, $C081")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank2ReadRomWriteRam = 0x81,

        /// <summary>
        /// Bank 2.
        /// </summary>
        [Description("Bank 2: read ROM, no writing, $C082")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank2ReadRom = 0x82,

        /// <summary>
        /// Bank 2.
        /// </summary>
        [Description("Bank 2: read RAM; two reads in a row open it for writing, $C083")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank2ReadWriteRam = 0x83,

        /// <summary>
        /// Bank 1.
        /// </summary>
        [Description("Bank 1: read RAM, no writing, $C088")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank1ReadRam = 0x88,

        /// <summary>
        /// Bank 1.
        /// </summary>
        [Description("Bank 1: read ROM; two reads in a row open the RAM for writing, $C089")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank1ReadRomWriteRam = 0x89,

        /// <summary>
        /// Bank 1.
        /// </summary>
        [Description("Bank 1: read ROM, no writing, $C08A")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank1ReadRom = 0x8A,

        /// <summary>
        /// Bank 1.
        /// </summary>
        [Description("Bank 1: read RAM; two reads in a row open it for writing, $C08B")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Bank1ReadWriteRam = 0x8B,
    }

    /// <summary>
    /// Switch status addresses ($C011-$C01F) of a IIe.
    /// </summary>
    [Flags]
    public enum AppleIISwitchStatusBits : byte
    {
        /// <summary>
        /// ASCII code of the last key, bits 0-6.
        /// </summary>
        [Description("ASCII code of the last key, bits 0-6: not part of the switch")]
        KeyboardCharacter = 127 << 0,

        /// <summary>
        /// The switch, bit 7.
        /// </summary>
        [Description("The switch, bit 7: 1 is on")]
        On = 1 << 7,
    }

    /// <summary>
    /// Inputs $C060-$C067 and the switches $C07E and $C07F.
    /// </summary>
    [Flags]
    public enum AppleIIGameInputBits : byte
    {
        /// <summary>
        /// Not driven, bits 0-6.
        /// </summary>
        [Description("Not driven, bits 0-6: the byte the display has just read")]
        NotDriven = 127 << 0,

        /// <summary>
        /// The input, bit 7.
        /// </summary>
        [Description("The input, bit 7")]
        High = 1 << 7,
    }

    /// <summary>
    /// State of all the switches, gathered for the tools; not addresses of the computer.
    /// </summary>
    public enum AppleIISwitchStateRegister
    {
        /// <summary>
        /// Display switches.
        /// </summary>
        [Description("Display switches")]
        [ChipRegisterBits(typeof(AppleIIDisplaySwitchBits), Access = RegisterAccess.ReadOnly)]
        Display = 0,

        /// <summary>
        /// Memory switches.
        /// </summary>
        [Description("Memory switches")]
        [ChipRegisterBits(typeof(AppleIIMemorySwitchBits), Access = RegisterAccess.ReadOnly)]
        Memory = 1,

        /// <summary>
        /// Bank select switches for $D000-$FFFF.
        /// </summary>
        [Description("Bank select switches for $D000-$FFFF")]
        [ChipRegisterBits(typeof(AppleIIBankSwitchBits), Access = RegisterAccess.ReadOnly)]
        BankSelect = 2,

        /// <summary>
        /// Annunciators and IOUDIS.
        /// </summary>
        [Description("Annunciators and IOUDIS")]
        [ChipRegisterBits(typeof(AppleIIOutputSwitchBits), Access = RegisterAccess.ReadOnly)]
        Outputs = 3,
    }

    /// <summary>
    /// Display switches.
    /// </summary>
    [Flags]
    public enum AppleIIDisplaySwitchBits : byte
    {
        /// <summary>
        /// TEXT, bit 0.
        /// </summary>
        [Description("TEXT, bit 0")]
        Text = 1 << 0,

        /// <summary>
        /// MIXED, bit 1.
        /// </summary>
        [Description("MIXED, bit 1")]
        Mixed = 1 << 1,

        /// <summary>
        /// PAGE2, bit 2.
        /// </summary>
        [Description("PAGE2, bit 2")]
        Page2 = 1 << 2,

        /// <summary>
        /// HIRES, bit 3.
        /// </summary>
        [Description("HIRES, bit 3")]
        HighResolution = 1 << 3,

        /// <summary>
        /// 80COL, bit 4.
        /// </summary>
        [Description("80COL, bit 4")]
        Columns80 = 1 << 4,

        /// <summary>
        /// ALTCHAR, bit 5.
        /// </summary>
        [Description("ALTCHAR, bit 5")]
        AlternateCharacters = 1 << 5,

        /// <summary>
        /// DHIRES, bit 6.
        /// </summary>
        [Description("DHIRES, bit 6")]
        DoubleHighResolution = 1 << 6,
    }

    /// <summary>
    /// Memory switches.
    /// </summary>
    [Flags]
    public enum AppleIIMemorySwitchBits : byte
    {
        /// <summary>
        /// 80STORE, bit 0.
        /// </summary>
        [Description("80STORE, bit 0")]
        Store80 = 1 << 0,

        /// <summary>
        /// RAMRD, bit 1.
        /// </summary>
        [Description("RAMRD, bit 1: read auxiliary memory")]
        RamRead = 1 << 1,

        /// <summary>
        /// RAMWRT, bit 2.
        /// </summary>
        [Description("RAMWRT, bit 2: write auxiliary memory")]
        RamWrite = 1 << 2,

        /// <summary>
        /// ALTZP, bit 3.
        /// </summary>
        [Description("ALTZP, bit 3: zero page and stack in auxiliary memory")]
        AlternateZeroPage = 1 << 3,

        /// <summary>
        /// Built-in ROM at $C100-$CFFF, bit 4.
        /// </summary>
        [Description("Built-in ROM at $C100-$CFFF, bit 4")]
        InternalRom = 1 << 4,

        /// <summary>
        /// SLOTC3ROM, bit 5.
        /// </summary>
        [Description("SLOTC3ROM, bit 5: ROM of the card in slot 3")]
        Slot3Rom = 1 << 5,
    }

    /// <summary>
    /// Bank select switches.
    /// </summary>
    [Flags]
    public enum AppleIIBankSwitchBits : byte
    {
        /// <summary>
        /// Bank 2 at $D000, bit 0.
        /// </summary>
        [Description("Bank 2 at $D000, bit 0")]
        Bank2 = 1 << 0,

        /// <summary>
        /// Read RAM, bit 1.
        /// </summary>
        [Description("Read RAM, bit 1")]
        ReadRam = 1 << 1,

        /// <summary>
        /// RAM open for writing, bit 2.
        /// </summary>
        [Description("RAM open for writing, bit 2")]
        WriteRam = 1 << 2,

        /// <summary>
        /// The first of the two reads is done, bit 3.
        /// </summary>
        [Description("The first of the two reads is done, bit 3")]
        FirstReadDone = 1 << 3,
    }

    /// <summary>
    /// Annunciators and IOUDIS.
    /// </summary>
    [Flags]
    public enum AppleIIOutputSwitchBits : byte
    {
        /// <summary>
        /// Annunciator 0, bit 0.
        /// </summary>
        [Description("Annunciator 0, bit 0")]
        Annunciator0 = 1 << 0,

        /// <summary>
        /// Annunciator 2, bit 2.
        /// </summary>
        [Description("Annunciator 2, bit 2")]
        Annunciator2 = 1 << 2,

        /// <summary>
        /// Annunciator 3, bit 3.
        /// </summary>
        [Description("Annunciator 3, bit 3")]
        Annunciator3 = 1 << 3,

        /// <summary>
        /// IOUDIS, bit 4.
        /// </summary>
        [Description("IOUDIS, bit 4: $C05E and $C05F work DHIRES")]
        IouDisable = 1 << 4,
    }
}
