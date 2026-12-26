//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Motorola.SAM.MC6883
{
    /// <summary>
    /// SAM register addresses - mapped at $FFC0-$FFDF
    /// Even addresses clear bits, odd addresses set bits
    /// </summary>
    public enum vReg
    {
        /// <summary>$FFC0 — clear V0 (VDG mode bit 0).</summary>
        VDG_Bit_V0_Clear,
        /// <summary>$FFC1 — set V0 (VDG mode bit 0).</summary>
        VDG_Bit_V0_Set,
        /// <summary>$FFC2 — clear V1 (VDG mode bit 1).</summary>
        VDG_Bit_V1_Clear,
        /// <summary>$FFC3 — set V1 (VDG mode bit 1).</summary>
        VDG_Bit_V1_Set,
        /// <summary>$FFC4 — clear V2 (VDG mode bit 2).</summary>
        VDG_Bit_V2_Clear,
        /// <summary>$FFC5 — set V2 (VDG mode bit 2).</summary>
        VDG_Bit_V2_Set,

        /// <summary>$FFC6 — clear F0 (display-offset bit 0, 512 bytes).</summary>
        SAM_Display_offset_F0_Clear,
        /// <summary>$FFC7 — set F0.</summary>
        SAM_Display_offset_F0_Set,
        /// <summary>$FFC8 — clear F1.</summary>
        SAM_Display_offset_F1_Clear,
        /// <summary>$FFC9 — set F1.</summary>
        SAM_Display_offset_F1_Set,
        /// <summary>$FFCA — clear F2.</summary>
        SAM_Display_offset_F2_Clear,
        /// <summary>$FFCB — set F2.</summary>
        SAM_Display_offset_F2_Set,
        /// <summary>$FFCC — clear F3.</summary>
        SAM_Display_offset_F3_Clear,
        /// <summary>$FFCD — set F3.</summary>
        SAM_Display_offset_F3_Set,
        /// <summary>$FFCE — clear F4.</summary>
        SAM_Display_offset_F4_Clear,
        /// <summary>$FFCF — set F4.</summary>
        SAM_Display_offset_F4_Set,
        /// <summary>$FFD0 — clear F5.</summary>
        SAM_Display_offset_F5_Clear,
        /// <summary>$FFD1 — set F5.</summary>
        SAM_Display_offset_F5_Set,
        /// <summary>$FFD2 — clear F6.</summary>
        SAM_Display_offset_F6_Clear,
        /// <summary>$FFD3 — set F6.</summary>
        SAM_Display_offset_F6_Set,

        /// <summary>$FFD4 — clear P (Dragon 64 RAM page select).</summary>
        SAM_Page_1bit_Clear,
        /// <summary>$FFD5 — set P.</summary>
        SAM_Page_1bit_Set,

        /// <summary>$FFD6 — clear R0 (MPU rate bit 0).</summary>
        MPU_Rate_Bit_R0_Clear,
        /// <summary>$FFD7 — set R0.</summary>
        MPU_Rate_Bit_R0_Set,
        /// <summary>$FFD8 — clear R1 (MPU rate bit 1).</summary>
        MPU_Rate_Bit_R1_Clear,
        /// <summary>$FFD9 — set R1.</summary>
        MPU_Rate_Bit_R1_Set,

        /// <summary>$FFDA — clear M0 (memory size bit 0).</summary>
        SAM_Memory_Size_select_M0_Clear,
        /// <summary>$FFDB — set M0.</summary>
        SAM_Memory_Size_select_M0_Set,
        /// <summary>$FFDC — clear M1 (memory size bit 1).</summary>
        SAM_Memory_Size_select_M1_Clear,
        /// <summary>$FFDD — set M1.</summary>
        SAM_Memory_Size_select_M1_Set,

        /// <summary>$FFDE — clear TY (map type) — 32K mode, ROM at $8000-$BFFF.</summary>
        SAM_Map_Type_Clear,
        /// <summary>$FFDF — set TY — 64K mode, ROM at $C000-$FEFF.</summary>
        SAM_Map_Type_Set
    }

    /// <summary>
    /// VDG Display Mode bits (V2, V1, V0)
    /// Controls MC6847 display mode
    /// </summary>
    [Flags]
    public enum VdgMode : byte
    {
        /// <summary>VDG Mode bit 0.</summary>
        V0 = 1 << 0,
        /// <summary>VDG Mode bit 1.</summary>
        V1 = 1 << 1,
        /// <summary>VDG Mode bit 2.</summary>
        V2 = 1 << 2,

        /// <summary>Internal Alphanumeric/Semigraphics 4 (V2=V1=V0=0).</summary>
        AlphaSemigraphics4 = 0,
        /// <summary>External Alphanumeric/Semigraphics 6.</summary>
        AlphaSemigraphics6 = V0,
        /// <summary>Internal Semigraphics 4.</summary>
        Semigraphics4 = V1,
        /// <summary>External Semigraphics 6.</summary>
        Semigraphics6 = V1 | V0,
        /// <summary>Graphics 64x64 Color (G1C).</summary>
        GraphicsG1C = V2,
        /// <summary>Graphics 128x64 Resolution (R1).</summary>
        GraphicsR1 = V2 | V0,
        /// <summary>Graphics 128x64 Color (G1R).</summary>
        GraphicsG1R = V2 | V1,
        /// <summary>Graphics 128x96 Resolution (R2).</summary>
        GraphicsR2 = V2 | V1 | V0
    }

    /// <summary>
    /// Display offset bits (F6-F0)
    /// 7-bit value specifying display memory start address in 512-byte pages
    /// Display address = F6-F0 × 512 bytes
    /// </summary>
    [Flags]
    public enum DisplayOffset : byte
    {
        /// <summary>Display offset bit 0 — +512 bytes.</summary>
        F0 = 1 << 0,
        /// <summary>Display offset bit 1 — +1 KB.</summary>
        F1 = 1 << 1,
        /// <summary>Display offset bit 2 — +2 KB.</summary>
        F2 = 1 << 2,
        /// <summary>Display offset bit 3 — +4 KB.</summary>
        F3 = 1 << 3,
        /// <summary>Display offset bit 4 — +8 KB.</summary>
        F4 = 1 << 4,
        /// <summary>Display offset bit 5 — +16 KB.</summary>
        F5 = 1 << 5,
        /// <summary>Display offset bit 6 — +32 KB.</summary>
        F6 = 1 << 6
    }

    /// <summary>
    /// MPU Rate control bits (R1, R0)
    /// Controls CPU clock speed and address dependency
    /// </summary>
    [Flags]
    public enum MpuRate : byte
    {
        /// <summary>Rate bit 0 — divide by 16 (slow) vs 8 (fast).</summary>
        R0 = 1 << 0,
        /// <summary>Rate bit 1 — address dependent vs address independent.</summary>
        R1 = 1 << 1,

        /// <summary>Divide by 16, address dependent — default.</summary>
        SlowAddressDependent = 0,
        /// <summary>Divide by 8, address dependent.</summary>
        FastAddressDependent = R0,
        /// <summary>Divide by 16, address independent.</summary>
        SlowAddressIndependent = R1,
        /// <summary>Divide by 8, address independent.</summary>
        FastAddressIndependent = R1 | R0
    }

    /// <summary>
    /// Memory Size select bits (M1, M0)
    /// Configures DRAM size and refresh pattern
    /// </summary>
    [Flags]
    public enum MemorySize : byte
    {
        /// <summary>Memory size bit 0.</summary>
        M0 = 1 << 0,
        /// <summary>Memory size bit 1.</summary>
        M1 = 1 << 1,

        /// <summary>4 KB DRAM (M1=0, M0=0).</summary>
        Size4K = 0,
        /// <summary>16 KB DRAM (M1=0, M0=1) — default Dragon configuration.</summary>
        Size16K = M0,
        /// <summary>64 KB DRAM (M1=1, M0=0).</summary>
        Size64K = M1,
        /// <summary>Static RAM mode (M1=1, M0=1) — no refresh required.</summary>
        Static = M1 | M0
    }

    /// <summary>
    /// Memory Map "TYPE bit" (TY).
    /// Controls ROM/RAM address mapping
    /// </summary>
    public enum MapType : byte
    {
        /// <summary>TY=0 — 32K mode. ROM at $8000-$BFFF, RAM at $0000-$7FFF.</summary>
        Normal = 0,
        /// <summary>TY=1 — 64K mode. ROM relocates to $C000-$FEFF, full 64 KB RAM addressable.</summary>
        Alternate = 1,
    }

    /// <summary>
    /// Cli chip-browser logical-register view of the SAM. The SAM's 16-bit
    /// configuration register is packed into 32 byte addresses
    /// (<c>$FFC0..$FFDF</c>) using a clear-on-even / set-on-odd scheme —
    /// there is no flat byte-mapped register layout, and real-silicon
    /// reads return whatever is on the data bus (typically 0). This enum
    /// exposes the SAM's <b>logical</b> fields at the lowest "clear"
    /// address for each field so the Cli <c>chip.read</c> / <c>chip.dump</c>
    /// commands can peek the field's current value via
    /// <c>MC6883SAM.PeekByte</c>. Writes through <c>chip.write</c> are
    /// flagged ReadOnly because writing a multi-bit field at a single
    /// SAM address would only flip ONE bit on real silicon (the one
    /// matching that address's even/odd parity) — for honest writes use
    /// the bit-pair addresses directly via <c>chip.write SAM 0x00 0</c>
    /// (clears V0) / <c>chip.write SAM 0x01 0</c> (sets V0).
    /// </summary>
    public enum MC6883Register
    {
        /// <summary>VDG display mode (3 bits, V0/V1/V2) at $FFC0..$FFC5.</summary>
        [System.ComponentModel.Description("VDG display mode (V0/V1/V2 — 3 bits). 0=A/S4, 1=A/S6, 2=S4, 3=S6, 4=G1C, 5=R1, 6=G1R, 7=R2.")]
        [ChipRegisterBits(typeof(VdgMode), Access = RegisterAccess.ReadOnly)]
        VdgMode = 0,

        /// <summary>Display offset (7 bits, F0-F6) at $FFC6..$FFD3. Each unit = 512 bytes of video RAM base.</summary>
        [System.ComponentModel.Description("Display offset (F0-F6 — 7 bits). Video RAM base = value × 512 bytes.")]
        [ChipRegisterBits(typeof(DisplayOffset), Access = RegisterAccess.ReadOnly)]
        DisplayOffset = 6,

        /// <summary>Page select (1 bit, P) at $FFD4/$FFD5. Dragon-64 RAM banking.</summary>
        [System.ComponentModel.Description("Page select (P — 1 bit). 0=lower 32 KB visible, 1=upper 32 KB visible (Dragon 64 banking).")]
        [ChipRegisterBits(typeof(PageSelect), Access = RegisterAccess.ReadOnly)]
        PageSelect = 20,

        /// <summary>MPU rate (2 bits, R0/R1) at $FFD6..$FFD9. Selects slow / fast and address-dependent / independent.</summary>
        [System.ComponentModel.Description("MPU rate (R0/R1 — 2 bits). 0=slow addr-dep, 1=fast addr-dep, 2=slow addr-indep, 3=fast addr-indep.")]
        [ChipRegisterBits(typeof(MpuRate), Access = RegisterAccess.ReadOnly)]
        MpuRate = 22,

        /// <summary>Memory size (2 bits, M0/M1) at $FFDA..$FFDD.</summary>
        [System.ComponentModel.Description("Memory size (M0/M1 — 2 bits). 0=4K, 1=16K (Dragon default), 2=64K, 3=Static.")]
        [ChipRegisterBits(typeof(MemorySize), Access = RegisterAccess.ReadOnly)]
        MemorySize = 26,

        /// <summary>Map type (1 bit, TY) at $FFDE/$FFDF.</summary>
        [System.ComponentModel.Description("Map type (TY — 1 bit). 0=32K mode (ROM at $8000-$BFFF), 1=64K mode (ROM at $C000-$FEFF).")]
        // No [ChipRegisterBits] — MapType is a value enum, not [Flags]. chip.read
        // shows the raw value (0 or 1); use the description to interpret.
        MapType = 30,
    }

    /// <summary>
    /// Page bit (Dragon64)
    /// Controls upper 32K RAM banking
    /// </summary>
    [Flags]
    public enum PageSelect : byte
    {
        /// <summary>Bit 0 placeholder — selects lower 32 KB RAM (default).</summary>
        None = 1 << 0,
        /// <summary>Page-1 bit — selects upper 32 KB RAM (Dragon 64).</summary>
        Page1 = 1 << 1,

        /// <summary>Page 0 — lower 32 KB RAM visible at $0000-$7FFF.</summary>
        Page0 = None,
        /// <summary>Upper 32 KB RAM mapped to $0000-$7FFF.</summary>
        UpperRam = Page1
    }

    /// <summary>
    /// Logical device identifiers the Dragon bus can route memory accesses to.
    /// Consumed by the machine's overlay-toggle logic (SAM → bus overlays)
    /// rather than by the SAM itself — the enum lives in the chip package for
    /// co-location with the SAM register semantics.
    /// </summary>
    public enum SAMDeviceKey
    {
        /// <summary>Main system RAM ($0000-$7FFF on Dragon 32, $0000-$FFFF on Dragon 64).</summary>
        MainRAM,
        /// <summary>Extended BASIC ROM at $8000-$9FFF (32K mode).</summary>
        ExtendedBasicROM,
        /// <summary>Color BASIC ROM at $A000-$BFFF (32K mode).</summary>
        ColorBasicROM,
        /// <summary>Relocated 64K-mode BASIC ROM at $C000-$FEFF.</summary>
        BasicROM64K,
        /// <summary>Cartridge ROM slot at $C000-$FEFF (32K mode, when a cartridge is inserted).</summary>
        Cartridge,
        /// <summary>I/O region at $FF00-$FFFF — PIAs, ACIA, disk controller, SAM registers, reset vectors.</summary>
        IO_Devices
    }
}
