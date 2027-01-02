//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

/*
 * +----------------------------------------------------------------------------------+
 * | PIN ASSIGNMENT MC6883 / SN74LS783                                                |
 * | 40-pin LSTTL device                                                              |
 * +----------------------------------------------------------------------------------+
 *
 *                    +-------+
 *          A11  1 ---|       |--- 40  Vcc
 *          A10  2 ---|       |--- 39  A12
 *           A9  3 ---|       |--- 38  A13
 *           A8  4 ---|       |--- 37  A14
 *        OscIn  5 ---|       |--- 36  A15
 *       OscOut  6 ---|       |--- 35  R6 (RAST)
 *         VClk  7 ---|       |--- 34  Z6
 *          DA0  8 ---|       |--- 33  Z5
 *           HS  9 ---|       |--- 32  Z4
 *           WE 10 ---|       |--- 31  Z3
 *          CAS 11 ---|       |--- 30  Z2
 *         RAS0 12 ---|       |--- 29  Z1
 *            Q 13 ---|       |--- 28  Z0
 *            E 14 ---|       |--- 27  S0
 *          R/W 15 ---|       |--- 26  S1
 *           A0 16 ---|       |--- 25  S2
 *           A1 17 ---|       |--- 24  A7
 *           A2 18 ---|       |--- 23  A6
 *           A3 19 ---|       |--- 22  A5
 *          Gnd 20 ---|       |--- 21  A4
 *                    +-------+
 *
 * +----------------------------------------------------------------------------------+
 * | CONFIGURATION REGISTER (MEMORY-MAPPED $FFC0-$FFDF)                              |
 * +----------------------------------------------------------------------------------+
 *
 * The SAM has no data bus connection. Configuration is done via write operations
 * to specific addresses, where even addresses clear bits and odd addresses set bits:
 *
 *   $FFC0/FFC1 - V0 (VDG mode bit 0)
 *   $FFC2/FFC3 - V1 (VDG mode bit 1)
 *   $FFC4/FFC5 - V2 (VDG mode bit 2)
 *   $FFC6/FFC7 through $FFD2/FFD3 - F0-F6 (display offset, 7 bits)
 *   $FFD4/FFD5 - P1 (page select for Dragon64 RAM banking)
 *   $FFD6/FFD7 - R0 (MPU rate bit 0)
 *   $FFD8/FFD9 - R1 (MPU rate bit 1)
 *   $FFDA/FFDB - M0 (memory size bit 0)
 *   $FFDC/FFDD - M1 (memory size bit 1)
 *   $FFDE/FFDF - TY (map type: 0=32K mode, 1=64K mode)
 *
 * This address-based configuration allows atomic bit operations without
 * read-modify-write cycles, simplifying software and improving performance.
 *
 * +------------------------------------------------------------------------------------+
 * | Bit  | CLR/SET Address | Name | Effect                                             |
 * +------+-----------------+------+----------------------------------------------------|
 * |  0   | $FFC0 / $FFC1   |  V0  | VDG mode mirror bit 0                              |
 * |      |                 |      | Drives SAM internal VDG fetch pattern              |
 * |      |                 |      | (Z0-Z7 multiplexing, RAS/CAS cadence)              |
 * +------+-----------------+------+----------------------------------------------------|
 * |  1   | $FFC2 / $FFC3   |  V1  | VDG mode mirror bit 1                              |
 * |      |                 |      | Together with V0/V2, selects VDG display mode      |
 * +------+-----------------+------+----------------------------------------------------|
 * |  2   | $FFC4 / $FFC5   |  V2  | VDG mode mirror bit 2                              |
 * |      |                 |      | Controls graphics vs. alphanumeric modes           |
 * +------+-----------------+------+----------------------------------------------------|
 * | 3-9  | $FFC6 / $FFC7   | F0-6 | Display base address (7 bits)                      |
 * |      |  through        |      | VRAM base = (F[6:0] × 512) bytes                   |
 * |      | $FFD2 / $FFD3   |      | Allows display memory anywhere in 64K address space|
 * |      |                 |      | Default Dragon: F=2 → $0400 (1024 bytes)           |
 * +------+-----------------+------+----------------------------------------------------|
 * |  10  | $FFD4 / $FFD5   |  P   | Page bit (Dragon64 RAM banking)                    |
 * |      |                 |      | Used as substitute address line per TY bit         |
 * |      |                 |      | Selects Page 0 (lower 32K) or Page 1 (upper 32K)   |
 * +------+-----------------+------+----------------------------------------------------|
 * | 11-12| $FFD6 / $FFD7   | R0-1 | CPU clock rate control (with R1):                  |
 * |      | $FFD8 / $FFD9   |      |   R1=0, R0=0 : Slow, address-dependent (~0.895 MHz)|
 * |      |                 |      |   R1=0, R0=1 : Fast, address-dependent (~1.79 MHz) |
 * |      |                 |      |   R1=1, R0=0 : Slow, constant (~0.895 MHz)         |
 * |      |                 |      |   R1=1, R0=1 : Fast, constant (~1.79 MHz)          |
 * |      |                 |      | Address-dependent: speed varies based on address   |
 * +------+-----------------+------+----------------------------------------------------|
 * | 13-14| $FFDA / $FFDB   | M0-1 | Memory size configuration:                         |
 * |      | $FFDC / $FFDD   |      |   M1=0, M0=0 : 4K DRAM                             |
 * |      |                 |      |   M1=0, M0=1 : 16K DRAM (most common)              |
 * |      |                 |      |   M1=1, M0=0 : 64K DRAM                            |
 * |      |                 |      |   M1=1, M0=1 : Static RAM mode                     |
 * |      |                 |      | Controls RAS0/RAS1 assertion and refresh pattern   |
 * +------+-----------------+------+----------------------------------------------------|
 * |  15  | $FFDE / $FFDF   |  TY  | Map type (memory configuration):                   |
 * |      |                 |      |   TY=0 : 32K mode (ROM at $8000-$BFFF)             |
 * |      |                 |      |            RAM at $0000-$7FFF, I/O at $FF00-$FFDF  |
 * |      |                 |      |   TY=1 : 64K mode (ROM at $C000-$FEFF)             |
 * |      |                 |      |            RAM at $0000-$BFFF, I/O at $FF00-$FFDF  |
 * |      |                 |      | Changes S0/S1/S2 device select decoding            |
 * +------------------------------------------------------------------------------------+
 *
 * REFERENCES:
 * [1] https://www.bighole.nl/pub/mirror/homepage.ntlworld.com/kryten_droid/coco/coco_tm_s3.htm
 *     Color Computer Technical Reference Manual section 3
 * [2] https://www.lomont.org/software/misc/coco/Lomont_CoCoHardware.pdf
 *     Color Computer 1/2/3 Hardware Programming
 * [3] https://datasheet.octopart.com/SN74LS783N-Motorola-datasheet-180798537.pdf
 *     SN74LS783/MC6883 SN74LS785 Datasheet
 */


namespace RetroCore.Chips.Motorola.SAM.MC6883
{
    /// <summary>
    /// Raised every time a SAM configuration-register bit flips, carrying the new
    /// register snapshot. The Dragon machine subscribes to this event to toggle
    /// ROM/cartridge overlays on the canonical <c>SystemBus</c> (via
    /// <c>InstallOverlay</c> + <c>SetOverlayEnabled</c>) — the SAM itself no
    /// longer performs address decoding, in keeping with the "canonical bus only"
    /// migration rule.
    /// </summary>
    /// <param name="samRegisters">Current register state (by reference — treat as read-only).</param>
    public delegate void SAMRegistersUpdatedHandler(SAMRegisters samRegisters);

    /// <summary>
    /// MC6883 (SN74LS783) / SN74LS785 SYNCHRONOUS ADDRESS MULTIPLEXER
    ///
    /// SAM (MC6883 / SN74LS783) AT A GLANCE:
    /// Roles: Generates CPU clocks (E, Q), multiplexes CPU/VDG/refresh access to DRAM (Z0–Z7, RAS0/1, CAS, WE),
    /// provides device-select lines (S0–S2), provides the VDG reference clock (VClk) and synchronizes to the VDG
    /// (MC6847) using DA0 and HS, and implements 64 KB address mapping (paging, ROM/RAM map types).
    ///
    /// The SN74LS783/MC6883 and SN74LS785 bring together the MC6809E (MPU), the MC6847 (Color Video Display Generator)
    /// and dynamic RAM to form a highly effective, compact and cost effective computer and display system.
    ///
    /// FEATURES:
    /// - MC6809E, MC6800, MC6801E, MC68000 and MC6847 (VDG) Compatible
    /// - Transparent MPU/VDG/Refresh
    /// - RAM size - 4K, 8K, 16K, 32K or 64K Bytes (Dynamic or Static)
    /// - Addressing Range - 96K Bytes
    /// - Single Crystal Provides All Timing
    /// - Register Programmable:
    ///   * VDG Addressing Modes
    ///   * VDG Offset (0 to 64K)
    ///   * RAM Size
    ///   * Page Switch
    ///   * MPU Rate (Crystal / 16 or / 8)
    ///   * MPU Rate (Address Dependent or Independent)
    /// - System "Device Selects" Decoded On Chip
    ///
    /// PRIMARY FUNCTIONS:
    /// The SAM performs the following critical functions:
    /// • Clock generation and synchronization for the 6809E CPU and 6847 VDG
    /// • Up to 64K Dynamic Random Access Memory (DRAM) control and refresh
    /// • Device selection based on CPU memory address to determine if the CPU access is to DRAM, ROM, PIA, etc.
    /// • Duplication of the VDG address counter to "feed" the VDG the data it is expecting
    /// • Divides the internal 4x NTSC freq (14.31818MHz for NTSC) by 4, passes it to the VDG for its own
    ///   internal timing (3.579545MHz for NTSC)
    /// • Divides the master clock by 16 (or 8 in certain cases) for the two phase CPU clock - in NTSC
    ///   this is 0.89MHz (or 1.8MHz if div by 8)
    ///
    /// REGISTER CONFIGURATION:
    /// The SAM's 16-bit configuration register is spread across 32 memory addresses ($FFC0-$FFDF).
    /// Writing to even addresses sets that register bit to 0; writing to odd addresses sets it to 1.
    /// This unusual addressing scheme allows single-write bit manipulation without read-modify-write cycles.
    ///
    /// IMPLEMENTATION NOTES (NuGet port):
    /// The NuGet <c>MC6883SAM</c> ships as an <see cref="IMemoryDevice"/> that only manages its
    /// register state and raises <see cref="OnUpdateRegisters"/> whenever the state changes.
    /// Legacy <c>DecodeAddress</c>/<c>RegisterDevice</c>/<c>SetCartridgePresent</c> surfaces
    /// have moved to the Dragon machine, which reacts to the SAM's events by toggling ROM /
    /// cartridge overlays on the canonical <c>SystemBus</c>. This keeps the chip itself free of
    /// any dependency on a specific bus implementation and avoids the forbidden
    /// <c>DecoderBasedSystemBus</c> pattern (see the audit table in <c>MEMORY.md</c>).
    ///
    /// CLOCK TIMING (NTSC):
    /// Master Crystal: 14.31818MHz (4x NTSC color subcarrier frequency)
    /// VDG Clock: 3.579545MHz (14.31818MHz ÷ 4)
    /// CPU Clock (normal): 0.894886MHz (14.31818MHz ÷ 16)
    /// CPU Clock (fast): 1.789773MHz (14.31818MHz ÷ 8)
    ///
    /// REFERENCES:
    /// http://www.6809.org.uk/dragon/hardware.shtml#sam
    /// https://archive.worldofdragon.org/index.php?title=SN74LS783
    /// </summary>
    // Cli chip-browser decoration (retrocore-chip-cli-decoration skill):
    //
    // The SAM's "16-bit configuration register" is packed into 32 byte addresses
    // ($FFC0..$FFDF) using a clear-on-even / set-on-odd write scheme. Real-silicon
    // reads return whatever is on the data bus (typically 0) — the SAM has no
    // data-bus connection.
    //
    // [ChipRegisterMap(typeof(MC6883Register))] points at a LOGICAL register
    // view that the chip browser uses via PeekByte (below). chip.read SAM VdgMode
    // returns the current VDG mode field synthesized from SAMRegisters — meaningful
    // and bit-decoded via the [ChipRegisterBits(typeof(VdgMode))] attribute on the
    // register-enum value. Writes are flagged ReadOnly because a chip.write SAM
    // VdgMode 5 would address $FFC0, which on real silicon ONLY clears V0 — the
    // user almost certainly didn't mean that. For honest bit-level writes use the
    // raw address: chip.write SAM 0x01 0 sets V0; chip.write SAM 0x00 0 clears V0.
    //
    // chip.read --live returns 0 (or whatever ReadByte gives back). The peek path
    // is the useful one for debugger inspection.
    [Chip(14_318_180,
        Name = "MC6883 SAM",
        Description = "Synchronous Address Multiplexer — clock generation, DRAM refresh, address decoding for Dragon 32/64 and CoCo",
        Manufacturer = "Motorola",
        PartNumber = "MC6883",
        Year = 1981)]
    [ChipRegisterMap(typeof(MC6883Register))]
    public class MC6883SAM : ChipBase, IMemoryDevice, IBankController
    {

        /// <summary>Raised when a register-bit write changes the internal state.</summary>
        public event SAMRegistersUpdatedHandler? OnUpdateRegisters;

        private readonly SAMRegisters regs = new SAMRegisters();

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// Get current SAM register state for banking logic
        /// </summary>
        public SAMRegisters GetRegisters()
        {
            return regs;
        }

        /// <summary>Construct the SAM mapped at <paramref name="startAddress"/>..<paramref name="startAddress"/>+<paramref name="length"/>-1 (typically $FFC0-$FFDF, length 0x20).</summary>
        /// <param name="startAddress">Base address of the SAM register block.</param>
        /// <param name="length">Number of bytes claimed by the chip — pass 0x20 for the full 32-register SAM decode.</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public MC6883SAM(uint startAddress, uint length, string name = "MC6883SAM")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            Reset();
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // Initialize SAM to Dragon 32/64 power-on defaults
            regs.VdgMode = VdgMode.AlphaSemigraphics4;         // Alphanumeric mode (V2=V1=V0=0)
            regs.DisplayOffset = (DisplayOffset)(2);            // Dragon text page at $0400 (2 × 512)
            regs.PageSelect = PageSelect.Page0;                 // Page 0 (lower 32K RAM)
            regs.MpuRate = MpuRate.SlowAddressDependent;        // Normal speed, address-dependent (R1=R0=0)
            regs.MemorySize = MemorySize.Size16K;               // 16K DRAM chips (M1=0, M0=1)
            regs.MapType = MapType.Normal;                        // 32K mode (ROM at $8000-$BFFF, TY=0) or TY=1
        }

        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        #region Read and Write SAM Configuration Registers

        /// <summary>
        /// Read SAM register - SAM registers are write-only, reads return 0
        /// </summary>
        public byte ReadByte(uint address)
        {
            // SAM registers are write-only on real hardware — reads return 0.
            return 0x00;
        }

        /// <summary>
        /// Debug-safe peek — returns the logical SAM register field value
        /// for the addresses corresponding to <see cref="MC6883Register"/>
        /// entries. Used by the Cli <c>chip.read</c> / <c>chip.dump</c>
        /// commands so the debugger sees meaningful chip state instead of
        /// the always-zero real-silicon read.
        /// </summary>
        /// <param name="address">Memory-mapped address to peek.</param>
        /// <returns>Synthesized logical field value, or 0 for addresses
        /// outside the recognised <see cref="MC6883Register"/> set.</returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _startAddress;
            switch ((MC6883Register)offset)
            {
                case MC6883Register.VdgMode: return (byte)regs.VdgMode;
                case MC6883Register.DisplayOffset: return (byte)regs.DisplayOffset;
                case MC6883Register.PageSelect: return (byte)regs.PageSelect;
                case MC6883Register.MpuRate: return (byte)regs.MpuRate;
                case MC6883Register.MemorySize: return (byte)regs.MemorySize;
                case MC6883Register.MapType: return (byte)regs.MapType;
                default:
                    // Addresses inside $FFC0..$FFDF but NOT mapped to a
                    // MC6883Register field (the per-bit clear/set
                    // addresses) — match real-silicon behaviour and
                    // return 0.
                    return 0x00;
            }
        }

        /// <summary>
        /// Write SAM configuration register
        /// Even addresses clear bits, odd addresses set bits
        /// </summary>
        public void WriteByte(uint address, byte value)
        {
            vReg register = (vReg)(address - _startAddress);

            switch (register)
            {
                // VDG mode
                case vReg.VDG_Bit_V0_Clear:
                    regs.VdgMode &= ~VdgMode.V0;
                    break;

                case vReg.VDG_Bit_V0_Set:
                    regs.VdgMode |= VdgMode.V0;
                    break;

                case vReg.VDG_Bit_V1_Clear:
                    regs.VdgMode &= ~VdgMode.V1;
                    break;

                case vReg.VDG_Bit_V1_Set:
                    regs.VdgMode |= VdgMode.V1;
                    break;

                case vReg.VDG_Bit_V2_Clear:
                    regs.VdgMode &= ~VdgMode.V2;
                    break;

                case vReg.VDG_Bit_V2_Set:
                    regs.VdgMode |= VdgMode.V2;
                    break;

                // Display Offset
                case vReg.SAM_Display_offset_F0_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F0;
                    break;

                case vReg.SAM_Display_offset_F0_Set:
                    regs.DisplayOffset |= DisplayOffset.F0;
                    break;

                case vReg.SAM_Display_offset_F1_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F1;
                    break;

                case vReg.SAM_Display_offset_F1_Set:
                    regs.DisplayOffset |= DisplayOffset.F1;
                    break;

                case vReg.SAM_Display_offset_F2_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F2;
                    break;

                case vReg.SAM_Display_offset_F2_Set:
                    regs.DisplayOffset |= DisplayOffset.F2;
                    break;

                case vReg.SAM_Display_offset_F3_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F3;
                    break;

                case vReg.SAM_Display_offset_F3_Set:
                    regs.DisplayOffset |= DisplayOffset.F3;
                    break;

                case vReg.SAM_Display_offset_F4_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F4;
                    break;

                case vReg.SAM_Display_offset_F4_Set:
                    regs.DisplayOffset |= DisplayOffset.F4;
                    break;

                case vReg.SAM_Display_offset_F5_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F5;
                    break;

                case vReg.SAM_Display_offset_F5_Set:
                    regs.DisplayOffset |= DisplayOffset.F5;
                    break;

                case vReg.SAM_Display_offset_F6_Clear:
                    regs.DisplayOffset &= ~DisplayOffset.F6;
                    break;

                case vReg.SAM_Display_offset_F6_Set:
                    regs.DisplayOffset |= DisplayOffset.F6;
                    break;

                // Page #1 bit - Dragon64 upper 32K RAM mapping
                case vReg.SAM_Page_1bit_Clear:
                    regs.PageSelect = PageSelect.Page0;
                    break;
                case vReg.SAM_Page_1bit_Set:
                    regs.PageSelect = PageSelect.UpperRam;
                    break;

                // MPU Rate control - CPU clock speed selection
                case vReg.MPU_Rate_Bit_R0_Clear:
                    regs.MpuRate &= ~MpuRate.R0;
                    break;
                case vReg.MPU_Rate_Bit_R0_Set:
                    regs.MpuRate |= MpuRate.R0;
                    break;
                case vReg.MPU_Rate_Bit_R1_Clear:
                    regs.MpuRate &= ~MpuRate.R1;
                    break;
                case vReg.MPU_Rate_Bit_R1_Set:
                    regs.MpuRate |= MpuRate.R1;
                    break;

                // Memory size select - DRAM configuration
                case vReg.SAM_Memory_Size_select_M0_Clear:
                    regs.MemorySize &= ~MemorySize.M0;
                    break;
                case vReg.SAM_Memory_Size_select_M0_Set:
                    regs.MemorySize |= MemorySize.M0;
                    break;
                case vReg.SAM_Memory_Size_select_M1_Clear:
                    regs.MemorySize &= ~MemorySize.M1;
                    break;
                case vReg.SAM_Memory_Size_select_M1_Set:
                    regs.MemorySize |= MemorySize.M1;
                    break;

                // Memory map type - ROM/RAM configuration
                case vReg.SAM_Map_Type_Clear:
                    regs.MapType = MapType.Normal;  // Clear bit - 32K mode (ROM at $8000)
                    break;
                case vReg.SAM_Map_Type_Set:
                    regs.MapType = MapType.Alternate;  // Set bit - 64K mode (ROM at $C000)
                    break;

                default:
                    break;
            }

            // Notify VDG and other components of register changes
            OnUpdateRegisters?.Invoke(regs);
        }

        /// <summary>
        /// Force the memory-map mode (32K vs 64K) directly — used by the debugger
        /// and by test helpers. Raises <see cref="OnUpdateRegisters"/> so bus overlays
        /// stay in sync.
        /// </summary>
        /// <param name="mapType">New map-type value.</param>
        public void SetMapMode(MapType mapType)
        {
            regs.MapType = mapType;
            OnUpdateRegisters?.Invoke(regs);
        }

        #endregion Read and Write SAM Configuration Registers

        // ── IBankController ───────────────────────────────────────────────────

        /// <summary>
        /// IBankController.GetActiveBankForRegion - returns current bank for ROM banking.
        /// Dragon 32/64 has only one banking region, so <paramref name="regionName"/> is ignored.
        /// Bank 0 = 32K mode (ROM at $8000-$BFFF + vectors), Bank 1 = 64K mode (ROM at $C000-$FFFF).
        /// </summary>
        public int GetActiveBankForRegion(string regionName) => (int)regs.MapType;

        /// <summary>
        /// IBankController.SetActiveBankForRegion - debug method to force specific bank active.
        /// Dragon 32/64 has only one banking region, so <paramref name="regionName"/> is ignored.
        /// Bank 0 = 32K mode, Bank 1 = 64K mode.
        /// </summary>
        public void SetActiveBankForRegion(string regionName, int bankId)
        {
            regs.MapType = (MapType)bankId;
            OnUpdateRegisters?.Invoke(regs);
        }
    }
}
