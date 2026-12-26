//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Tiki100.Video
{
    /// <summary>
    /// Graphics control register (port 0x0C–0x0F, WRITE-ONLY).
    /// <para>
    /// Controls video resolution mode, palette slot selection, and palette write trigger.
    /// The register is write-only; reads return 0xFF (data bus pull-up).
    /// </para>
    /// <para>Soft copy maintained by system software at memory address $F04D.</para>
    /// <para>
    /// IMPORTANT: Mode 00 (Hold) is NOT a resolution mode — it freezes the current pixel output.
    /// The pixel shifter does not mask values in 1bpp/2bpp modes; all values pass through
    /// as mod 16 to the palette selector. Software must set palette slots in matching groups:
    ///   1bpp: odd/even slots identical.
    ///   2bpp: groups of 4 (0=4=8=12, 1=5=9=13, etc).
    /// </para>
    /// <para>
    /// Timing: Allow at least 800ns between clearing bit 7 and changing the palette slot
    /// or palette data register. Do not change slot/data while bit 7 is set.
    /// Bit 7 is NOT automatically cleared after a palette write.
    /// </para>
    /// </summary>
    [System.Flags]
    public enum GraphicsRegister : byte
    {
        /// <summary>No bits set (Hold mode, palette slot 0, no palette write).</summary>
        None = 0,

        // --- Bits 0–3: Palette slot selection (mask 0x0F) ---

        /// <summary>Palette slot bit 0.</summary>
        PaletteSlotBit0 = 1 << 0,

        /// <summary>Palette slot bit 1.</summary>
        PaletteSlotBit1 = 1 << 1,

        /// <summary>Palette slot bit 2.</summary>
        PaletteSlotBit2 = 1 << 2,

        /// <summary>Palette slot bit 3.</summary>
        PaletteSlotBit3 = 1 << 3,

        /// <summary>Mask for palette slot number (bits 0–3). Values 0–15 select one of 16 palette entries.</summary>
        PaletteSlotMask = PaletteSlotBit0 | PaletteSlotBit1 | PaletteSlotBit2 | PaletteSlotBit3,

        // --- Bits 4–5: Graphics mode (mask 0x30) ---

        /// <summary>
        /// Graphics mode: Hold current pixel (bits 4–5 = 00).
        /// This is NOT a resolution mode — the display freezes on the last output pixel.
        /// </summary>
        ModeHold = 0,

        /// <summary>
        /// Graphics mode: 1024×256 at 1 bit per pixel (bits 4–5 = 01).
        /// 2 colours from 256-colour palette. Odd/even palette slots must be set identically.
        /// </summary>
        ModeHiRes = 1 << 4,

        /// <summary>
        /// Graphics mode: 512×256 at 2 bits per pixel (bits 4–5 = 10).
        /// 4 colours from 256-colour palette. Every 4th palette slot must match (0=4=8=12, etc).
        /// </summary>
        ModeMedRes = 1 << 5,

        /// <summary>
        /// Graphics mode: 256×256 at 4 bits per pixel (bits 4–5 = 11).
        /// 16 colours from 256-colour palette. All 16 slots independently usable.
        /// </summary>
        ModeLoRes = (1 << 4) | (1 << 5),

        /// <summary>Mask for graphics mode field (bits 4–5).</summary>
        ModeMask = (1 << 4) | (1 << 5),

        // --- Bit 6: Unused ---

        // --- Bit 7: Palette write trigger ---

        /// <summary>
        /// Palette write trigger (bit 7). When set, the colour in the palette data register
        /// is written to the selected palette slot before the next scanline.
        /// This bit is NOT automatically cleared after the write completes.
        /// </summary>
        PaletteWrite = 1 << 7
    }

    /// <summary>
    /// Palette colour register (port 0x14–0x15, WRITE-ONLY).
    /// <para>
    /// Defines the colour to be written to a palette slot. Uses NEGATIVE (inverted) logic:
    /// a bit value of 0 means MAXIMUM intensity, 1 means MINIMUM intensity.
    /// The actual colour is obtained by bitwise inverting the register value before extracting RGB.
    /// </para>
    /// <para>
    /// Colour depth: Red = 3 bits (8 levels), Green = 3 bits (8 levels), Blue = 2 bits (4 levels).
    /// Total palette: 8 × 8 × 4 = 256 possible colours.
    /// </para>
    /// <para>
    /// Load colour data into this register first, then set bit 7 of the Graphics Register
    /// to trigger the palette write.
    /// </para>
    /// </summary>
    [System.Flags]
    public enum PaletteColor : byte
    {
        /// <summary>All bits zero = inverted white (maximum R, G, B after inversion).</summary>
        None = 0,

        // --- Bits 0–1: /Blue intensity (2 bits, 4 levels) ---

        /// <summary>Inverted blue intensity bit 0.</summary>
        InvBlueBit0 = 1 << 0,

        /// <summary>Inverted blue intensity bit 1.</summary>
        InvBlueBit1 = 1 << 1,

        /// <summary>Mask for inverted blue intensity (bits 0–1).</summary>
        InvBlueMask = InvBlueBit0 | InvBlueBit1,

        // --- Bits 2–4: /Green intensity (3 bits, 8 levels) ---

        /// <summary>Inverted green intensity bit 0.</summary>
        InvGreenBit0 = 1 << 2,

        /// <summary>Inverted green intensity bit 1.</summary>
        InvGreenBit1 = 1 << 3,

        /// <summary>Inverted green intensity bit 2.</summary>
        InvGreenBit2 = 1 << 4,

        /// <summary>Mask for inverted green intensity (bits 2–4).</summary>
        InvGreenMask = InvGreenBit0 | InvGreenBit1 | InvGreenBit2,

        // --- Bits 5–7: /Red intensity (3 bits, 8 levels) ---

        /// <summary>Inverted red intensity bit 0.</summary>
        InvRedBit0 = 1 << 5,

        /// <summary>Inverted red intensity bit 1.</summary>
        InvRedBit1 = 1 << 6,

        /// <summary>Inverted red intensity bit 2.</summary>
        InvRedBit2 = 1 << 7,

        /// <summary>Mask for inverted red intensity (bits 5–7).</summary>
        InvRedMask = InvRedBit0 | InvRedBit1 | InvRedBit2
    }

    /// <summary>
    /// System control register (port 0x1C–0x1F, WRITE-ONLY).
    /// <para>
    /// Controls memory page mapping, floppy drive selection, density, motor, and keyboard LEDs.
    /// The register is write-only; reads return 0xFF (data bus pull-up).
    /// </para>
    /// <para>Soft copy maintained by system software at memory address $FFC8.</para>
    /// <para>
    /// CRITICAL: Bits 2–3 form a 2-bit PAGE CONTROL field (not independent bits):
    /// <list type="bullet">
    ///   <item>00 = ROM at 0000–3FFF, RAM at 4000–FFFF</item>
    ///   <item>01 = RAM at 0000–FFFF (all RAM)</item>
    ///   <item>10 = ROM at 0000–3FFF, split VRAM at 4000–BFFF, RAM at C000–FFFF</item>
    ///   <item>11 = VRAM at 0000–7FFF, RAM at 8000–FFFF</item>
    /// </list>
    /// Mode 10 uses a split VRAM layout: second half at 4000–7FFF, first half at 8000–BFFF.
    /// </para>
    /// </summary>
    [System.Flags]
    public enum SystemRegister : byte
    {
        /// <summary>No bits set (drive 0 not selected, ROM+RAM mode, double density, motor off, LEDs on).</summary>
        None = 0,

        // --- Bit 0: Floppy drive 0 select ---

        /// <summary>Select floppy disk drive 0 (bit 0). 0 = not selected, 1 = selected.</summary>
        DriveSelect0 = 1 << 0,

        // --- Bit 1: Floppy drive 1 select ---

        /// <summary>Select floppy disk drive 1 (bit 1). 0 = not selected, 1 = selected.</summary>
        DriveSelect1 = 1 << 1,

        // --- Bits 2–3: Page control (2-bit field, mask 0x0C) ---

        /// <summary>
        /// Page control: ROM at 0000–3FFF, RAM at 4000–FFFF (bits 2–3 = 00).
        /// Default/boot mode with ROM overlay enabled.
        /// </summary>
        PageRomRam = 0,

        /// <summary>
        /// Page control: All RAM at 0000–FFFF (bits 2–3 = 01).
        /// ROM disabled, VRAM not mapped. Bit 2 = ROME signal (active LOW).
        /// </summary>
        PageAllRam = 1 << 2,

        /// <summary>
        /// Page control: ROM at 0000–3FFF, split VRAM at 4000–BFFF, RAM at C000–FFFF (bits 2–3 = 10).
        /// VRAM second half at 4000–7FFF, first half at 8000–BFFF.
        /// Bit 3 = VIRE signal (active HIGH).
        /// </summary>
        PageRomSplitVram = 1 << 3,

        /// <summary>
        /// Page control: VRAM at 0000–7FFF, RAM at 8000–FFFF (bits 2–3 = 11).
        /// Full 32 KB VRAM mapped linearly. ROM disabled.
        /// </summary>
        PageVramRam = (1 << 2) | (1 << 3),

        /// <summary>Mask for page control field (bits 2–3).</summary>
        PageControlMask = (1 << 2) | (1 << 3),

        // --- Bit 4: Floppy density select ---

        /// <summary>Floppy density select (bit 4). 0 = Double Density (MFM), 1 = Single Density (FM).</summary>
        SingleDensity = 1 << 4,

        // --- Bit 5: "Lock" key LED (ACTIVE LOW) ---

        /// <summary>"Lock" key LED control (bit 5). ACTIVE LOW: 0 = LED ON, 1 = LED OFF. Signal: LMP0.</summary>
        LockLED = 1 << 5,

        // --- Bit 6: Floppy motor control ---

        /// <summary>Floppy disk drive motor (bit 6). 0 = motor OFF, 1 = motor ON. Signal: MOTON.</summary>
        FloppyMotor = 1 << 6,

        // --- Bit 7: "Grafikk" key LED (ACTIVE LOW) ---

        /// <summary>"Grafikk" key LED control (bit 7). ACTIVE LOW: 0 = LED ON, 1 = LED OFF. Signal: LMP1.</summary>
        GrafikkLED = 1 << 7
    }
}
