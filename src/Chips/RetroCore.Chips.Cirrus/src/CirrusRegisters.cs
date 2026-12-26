//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Register names, indexes and bit meanings: Cirrus Logic, CL-GD542X Technical Reference Manual,
// January 1994, chapter 9 (Extension Registers), pages 9-5 to 9-73.
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The CL-GD542X's extension registers in the Sequencer (index through 3C4h, data 3C5h).
    /// </summary>
    /// <remarks>
    /// All but SR6 are reachable only while the extensions are unlocked (SR6, manual 9-5).
    /// </remarks>
    public enum CirrusSequencerRegister
    {
        /// <summary>SR6 — unlock all extensions: write 12h (pattern xxx1x010) to unlock; reads 12h unlocked, 0Fh locked (9-5).</summary>
        [Description("Unlock all extensions (write 12h; reads 12h unlocked, 0Fh locked)")]
        UnlockAllExtensions = 0x06,

        /// <summary>SR7 — extended sequencer mode: bit 0 packed 256-colour, bits 2:1 CRTC clock divider, bits 7:4 linear window (9-6).</summary>
        [Description("Extended sequencer mode (packed 256-colour, clock divider, linear window)")]
        [ChipRegisterBits(typeof(CirrusExtendedSequencerModeBits), Access = RegisterAccess.ReadWrite)]
        ExtendedSequencerMode = 0x07,

        /// <summary>SR8 — EEPROM control (9-8).</summary>
        [Description("EEPROM control")]
        EepromControl = 0x08,

        /// <summary>SR9 — scratch pad 0, for the Cirrus BIOS (9-10).</summary>
        [Description("Scratch pad 0 (BIOS)")]
        ScratchPad0 = 0x09,

        /// <summary>SRA — scratch pad 1, for the Cirrus BIOS (9-10).</summary>
        [Description("Scratch pad 1 (BIOS)")]
        ScratchPad1 = 0x0A,

        /// <summary>SRB — VCLK0 numerator (9-11).</summary>
        [Description("VCLK0 numerator")]
        Vclk0Numerator = 0x0B,

        /// <summary>SRC — VCLK1 numerator (9-11).</summary>
        [Description("VCLK1 numerator")]
        Vclk1Numerator = 0x0C,

        /// <summary>SRD — VCLK2 numerator (9-11).</summary>
        [Description("VCLK2 numerator")]
        Vclk2Numerator = 0x0D,

        /// <summary>SRE — VCLK3 numerator (9-11).</summary>
        [Description("VCLK3 numerator")]
        Vclk3Numerator = 0x0E,

        /// <summary>SRF — DRAM control: bank select, FIFO, data bus width; bits 2:0 read-only from the configuration pins (9-12).</summary>
        [Description("DRAM control (bus width = memory size; bits 2:0 read-only)")]
        DramControl = 0x0F,

        /// <summary>SR10 — graphics cursor X position, bits 10:3 (bits 2:0 from index bits 7:5) (9-14).</summary>
        [Description("Graphics cursor X position [10:3]")]
        CursorX = 0x10,

        /// <summary>SR11 — graphics cursor Y position, bits 10:3 (bits 2:0 from index bits 7:5) (9-15).</summary>
        [Description("Graphics cursor Y position [10:3]")]
        CursorY = 0x11,

        /// <summary>SR12 — graphics cursor attributes: enable, extended DAC colours, 64x64 size, overscan protect (9-16).</summary>
        [Description("Graphics cursor attributes")]
        [ChipRegisterBits(typeof(CirrusCursorAttributeBits), Access = RegisterAccess.ReadWrite)]
        CursorAttributes = 0x12,

        /// <summary>SR13 — graphics cursor pattern select (9-17).</summary>
        [Description("Graphics cursor pattern select")]
        CursorPatternSelect = 0x13,

        /// <summary>SR14 — scratch pad 2, for the Cirrus BIOS (9-18).</summary>
        [Description("Scratch pad 2 (BIOS)")]
        ScratchPad2 = 0x14,

        /// <summary>SR15 — scratch pad 3, for the Cirrus BIOS (9-18).</summary>
        [Description("Scratch pad 3 (BIOS)")]
        ScratchPad3 = 0x15,

        /// <summary>SR16 — performance tuning (local bus wait states, FIFO threshold) (9-19).</summary>
        [Description("Performance tuning")]
        PerformanceTuning = 0x16,

        /// <summary>SR17 — configuration readback: bits 5:3 the bus type (111 = ISA), bit 0 DAC write shadowing (9-21).</summary>
        [Description("Configuration readback (bus type) and extended control")]
        ConfigurationReadback = 0x17,

        /// <summary>SR18 — signature generator control (9-22).</summary>
        [Description("Signature generator control")]
        SignatureControl = 0x18,

        /// <summary>SR19 — signature generator result, low byte (9-24).</summary>
        [Description("Signature generator result low")]
        SignatureLow = 0x19,

        /// <summary>SR1A — signature generator result, high byte (9-25).</summary>
        [Description("Signature generator result high")]
        SignatureHigh = 0x1A,

        /// <summary>SR1B — VCLK0 denominator and post scalar (9-26).</summary>
        [Description("VCLK0 denominator and post scalar")]
        Vclk0Denominator = 0x1B,

        /// <summary>SR1C — VCLK1 denominator and post scalar (9-26).</summary>
        [Description("VCLK1 denominator and post scalar")]
        Vclk1Denominator = 0x1C,

        /// <summary>SR1D — VCLK2 denominator and post scalar (9-26).</summary>
        [Description("VCLK2 denominator and post scalar")]
        Vclk2Denominator = 0x1D,

        /// <summary>SR1E — VCLK3 denominator and post scalar (9-26).</summary>
        [Description("VCLK3 denominator and post scalar")]
        Vclk3Denominator = 0x1E,

        /// <summary>SR1F — BIOS ROM write enable and MCLK select (9-27).</summary>
        [Description("BIOS ROM write enable and MCLK frequency")]
        McLkSelect = 0x1F,
    }

    /// <summary>
    /// The bits of SR7, the extended sequencer mode register (manual 9-6).
    /// </summary>
    [Flags]
    public enum CirrusExtendedSequencerModeBits : byte
    {
        /// <summary>No bit set: a standard VGA.</summary>
        None = 0x00,

        /// <summary>Bit 0 — high-resolution 256-colour mode: eight pixels per character clock and true packed-pixel addressing.</summary>
        [Description("High-resolution packed 256-colour")]
        PackedPixel = 0x01,

        /// <summary>Bits 2:1 — CRTC character clock divider: 00 normal, 01 clock/2 for 16-bit pixels, 10 clock/3 for 24-bit pixels, 11 16-bit pixels at pixel rate.</summary>
        [Description("CRTC character clock divider")]
        ClockDividerMask = 0x06,

        /// <summary>Bits 7:4 — linear window: 0000 = VGA window only; else the 1 MB the chip answers in (address bits 23:20).</summary>
        [Description("Linear window segment (address bits 23:20)")]
        LinearSegmentMask = 0xF0,
    }

    /// <summary>
    /// The bits of SR12, the graphics cursor attributes register (manual 9-16).
    /// </summary>
    [Flags]
    public enum CirrusCursorAttributeBits : byte
    {
        /// <summary>No bit set: the cursor is off and the DAC is VGA-compatible.</summary>
        None = 0x00,

        /// <summary>Bit 0 — the graphics cursor is shown.</summary>
        [Description("Graphics cursor enable")]
        Enable = 0x01,

        /// <summary>Bit 1 — DAC entries 256, 257 and 258 are reached as entries x0h, xFh and x2h.</summary>
        [Description("Access to the DAC's extra colours")]
        ExtraDacColours = 0x02,

        /// <summary>Bit 2 — 64 x 64 cursor (clear: 32 x 32).</summary>
        [Description("64 x 64 cursor size")]
        Size64 = 0x04,

        /// <summary>Bit 7 — the border is drawn in DAC entry 258.</summary>
        [Description("Overscan colour protect")]
        OverscanProtect = 0x80,
    }

    /// <summary>
    /// The CL-GD542X's extension registers in the Graphics Controller (index through 3CEh, data
    /// 3CFh).
    /// </summary>
    public enum CirrusGraphicsRegister
    {
        /// <summary>GR9 — offset register 0: the bank added to the CPU address (9-29).</summary>
        [Description("Offset register 0 (bank)")]
        Offset0 = 0x09,

        /// <summary>GRA — offset register 1: the bank for A8000h-AFFFFh in dual-bank mode (9-31).</summary>
        [Description("Offset register 1 (second bank)")]
        Offset1 = 0x0A,

        /// <summary>GRB — graphics controller mode extensions (9-32).</summary>
        [Description("Graphics controller mode extensions")]
        [ChipRegisterBits(typeof(CirrusModeExtensionBits), Access = RegisterAccess.ReadWrite)]
        ModeExtensions = 0x0B,

        /// <summary>GRC — colour key compare (9-34).</summary>
        [Description("Colour key compare")]
        ColourKey = 0x0C,

        /// <summary>GRD — colour key compare mask (9-35).</summary>
        [Description("Colour key compare mask")]
        ColourKeyMask = 0x0D,

        /// <summary>GRE — miscellaneous control (9-36).</summary>
        [Description("Miscellaneous control")]
        MiscellaneousControl = 0x0E,

        /// <summary>GR10 — 16-bit pixel background colour, high byte (9-37).</summary>
        [Description("16-bit background colour high byte")]
        BackgroundHigh = 0x10,

        /// <summary>GR11 — 16-bit pixel foreground colour, high byte (9-38).</summary>
        [Description("16-bit foreground colour high byte")]
        ForegroundHigh = 0x11,

        /// <summary>GR20 — BitBLT width, low byte (9-39).</summary>
        [Description("BLT width low")]
        BltWidthLow = 0x20,

        /// <summary>GR21 — BitBLT width, high bits (9-40).</summary>
        [Description("BLT width high")]
        BltWidthHigh = 0x21,

        /// <summary>GR22 — BitBLT height, low byte (9-41).</summary>
        [Description("BLT height low")]
        BltHeightLow = 0x22,

        /// <summary>GR23 — BitBLT height, high bits (9-42).</summary>
        [Description("BLT height high")]
        BltHeightHigh = 0x23,

        /// <summary>GR24 — BitBLT destination pitch, low byte (9-43).</summary>
        [Description("BLT destination pitch low")]
        BltDestinationPitchLow = 0x24,

        /// <summary>GR25 — BitBLT destination pitch, high bits (9-44).</summary>
        [Description("BLT destination pitch high")]
        BltDestinationPitchHigh = 0x25,

        /// <summary>GR26 — BitBLT source pitch, low byte (9-45).</summary>
        [Description("BLT source pitch low")]
        BltSourcePitchLow = 0x26,

        /// <summary>GR27 — BitBLT source pitch, high bits (9-46).</summary>
        [Description("BLT source pitch high")]
        BltSourcePitchHigh = 0x27,

        /// <summary>GR28 — BitBLT destination start, low byte (9-47).</summary>
        [Description("BLT destination start low")]
        BltDestinationLow = 0x28,

        /// <summary>GR29 — BitBLT destination start, middle byte (9-48).</summary>
        [Description("BLT destination start middle")]
        BltDestinationMiddle = 0x29,

        /// <summary>GR2A — BitBLT destination start, high bits (9-49).</summary>
        [Description("BLT destination start high")]
        BltDestinationHigh = 0x2A,

        /// <summary>GR2C — BitBLT source start, low byte (9-50).</summary>
        [Description("BLT source start low")]
        BltSourceLow = 0x2C,

        /// <summary>GR2D — BitBLT source start, middle byte (9-51).</summary>
        [Description("BLT source start middle")]
        BltSourceMiddle = 0x2D,

        /// <summary>GR2E — BitBLT source start, high bits (9-52).</summary>
        [Description("BLT source start high")]
        BltSourceHigh = 0x2E,

        /// <summary>GR30 — BitBLT mode (9-54).</summary>
        [Description("BLT mode")]
        BltMode = 0x30,

        /// <summary>GR31 — BitBLT start and status (9-57).</summary>
        [Description("BLT start / status")]
        BltStartStatus = 0x31,

        /// <summary>GR32 — BitBLT raster operation (9-58).</summary>
        [Description("BLT raster operation")]
        BltRasterOperation = 0x32,

        /// <summary>GR34 — BitBLT transparent colour, low byte (9-60).</summary>
        [Description("BLT transparent colour low")]
        BltTransparentLow = 0x34,

        /// <summary>GR35 — BitBLT transparent colour, high byte (9-61).</summary>
        [Description("BLT transparent colour high")]
        BltTransparentHigh = 0x35,

        /// <summary>GR38 — BitBLT transparent colour mask, low byte (9-62).</summary>
        [Description("BLT transparent colour mask low")]
        BltTransparentMaskLow = 0x38,

        /// <summary>GR39 — BitBLT transparent colour mask, high byte (9-63).</summary>
        [Description("BLT transparent colour mask high")]
        BltTransparentMaskHigh = 0x39,
    }

    /// <summary>
    /// The bits of GRB, the graphics controller mode extensions register (manual 9-32).
    /// </summary>
    [Flags]
    public enum CirrusModeExtensionBits : byte
    {
        /// <summary>No bit set.</summary>
        None = 0x00,

        /// <summary>Bit 0 — dual bank: CPU address bit 15 picks offset register 0 or 1.</summary>
        [Description("Offset register 1 enabled (dual bank)")]
        DualBank = 0x01,

        /// <summary>Bit 1 — BY8 addressing.</summary>
        [Description("BY8 addressing")]
        By8Addressing = 0x02,

        /// <summary>Bit 2 — extended write modes 4 and 5, 8-bit SR2/GR0/GR1.</summary>
        [Description("Extended write modes")]
        ExtendedWriteModes = 0x04,

        /// <summary>Bit 3 — eight-byte data latches.</summary>
        [Description("Eight-byte data latches")]
        EightByteLatches = 0x08,

        /// <summary>Bit 4 — enhanced writes for 16-bit pixels (BY16).</summary>
        [Description("Enhanced 16-bit pixel writes")]
        EnhancedWrites16 = 0x10,

        /// <summary>Bit 5 — offset granularity 16 KB (offset bits 6:0 added to address bits 20:14).</summary>
        [Description("16 KB offset granularity")]
        Granularity16K = 0x20,
    }

    /// <summary>
    /// The CL-GD542X's extension registers in the CRT controller (index through 3B4h/3D4h, data
    /// 3B5h/3D5h).
    /// </summary>
    public enum CirrusCrtcRegister
    {
        /// <summary>CR19 — interlace end (9-64).</summary>
        [Description("Interlace end")]
        InterlaceEnd = 0x19,

        /// <summary>CR1A — miscellaneous control: interlace, double-buffered start, blank-end overflow (9-65).</summary>
        [Description("Miscellaneous control (interlace, overflow)")]
        MiscellaneousControl = 0x1A,

        /// <summary>CR1B — extended display controls: start address bits 16-18, offset bit 8, extended address wrap (9-67).</summary>
        [Description("Extended display controls (start address 16-18, offset 8, wrap)")]
        [ChipRegisterBits(typeof(CirrusExtendedDisplayBits), Access = RegisterAccess.ReadWrite)]
        ExtendedDisplayControls = 0x1B,

        /// <summary>CR25 — part status, read-only, factory use (9-70).</summary>
        [Description("Part status (read-only)")]
        PartStatus = 0x25,

        /// <summary>CR27 — chip ID, read-only: bits 7:2 = 100110 for the CL-GD5428 (9-71).</summary>
        [Description("Chip ID (read-only)")]
        ChipId = 0x27,
    }

    /// <summary>
    /// The bits of CR1B, the extended display controls register (manual 9-67).
    /// </summary>
    [Flags]
    public enum CirrusExtendedDisplayBits : byte
    {
        /// <summary>No bit set.</summary>
        None = 0x00,

        /// <summary>Bit 0 — display start address bit 16.</summary>
        [Description("Start address bit 16")]
        StartAddress16 = 0x01,

        /// <summary>Bit 1 — extended address wrap: the display memory address wraps at the whole memory, not at 256 KB.</summary>
        [Description("Extended address wrap")]
        ExtendedWrap = 0x02,

        /// <summary>Bit 2 — display start address bit 17.</summary>
        [Description("Start address bit 17")]
        StartAddress17 = 0x04,

        /// <summary>Bit 3 — display start address bit 18.</summary>
        [Description("Start address bit 18")]
        StartAddress18 = 0x08,

        /// <summary>Bit 4 — offset register (CR13) bit 8.</summary>
        [Description("Offset bit 8")]
        Offset8 = 0x10,

        /// <summary>Bit 5 — blanking control.</summary>
        [Description("Blanking control")]
        BlankingControl = 0x20,

        /// <summary>Bit 6 — text mode fast-page font fetch.</summary>
        [Description("Text mode fast-page")]
        TextFastPage = 0x40,

        /// <summary>Bit 7 — blank end extensions enabled.</summary>
        [Description("Blank end extensions")]
        BlankEndExtensions = 0x80,
    }
}
