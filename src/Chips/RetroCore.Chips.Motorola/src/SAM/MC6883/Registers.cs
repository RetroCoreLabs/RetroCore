//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Motorola.SAM.MC6883
{
    /// <summary>
    /// SAM internal register state
    /// 16-bit configuration register split across 32 memory-mapped addresses
    /// </summary>
    public class SAMRegisters
    {
        /// <summary>
        /// VDG Display Mode (V2, V1, V0) - 3 bits
        /// Controls MC6847 display mode selection
        /// </summary>
        public VdgMode VdgMode { get; set; }

        /// <summary>
        /// Display Offset (F6-F0) - 7 bits
        /// Specifies video memory start address in 512-byte pages
        /// Address = DisplayOffset × 512
        /// </summary>
        public DisplayOffset DisplayOffset { get; set; }

        /// <summary>
        /// Page Select bit - Dragon64 RAM banking
        /// Maps upper 32K RAM to $0000-$7FFF when set
        /// </summary>
        public PageSelect PageSelect { get; set; }

        /// <summary>
        /// MPU Rate (R1, R0) - 2 bits
        /// Controls CPU clock speed (÷16 or ÷8) and address dependency
        /// </summary>
        public MpuRate MpuRate { get; set; }

        /// <summary>
        /// Memory Size (M1, M0) - 2 bits
        /// Configures DRAM size: 4K, 16K, 64K, or Static mode
        /// </summary>
        public MemorySize MemorySize { get; set; }

        /// <summary>
        /// Memory Map Type - 1 bit
        /// 0 = 32K mode (ROM at $8000-$BFFF)
        /// 1 = 64K mode (ROM at $C000-$FEFF)
        /// </summary>
        public MapType MapType { get; set; }

        /// <summary>
        /// Get display memory start address calculated from offset
        /// </summary>
        public ushort GetDisplayAddress()
        {
            return (ushort)((byte)DisplayOffset * 512);
        }

        /// <summary>
        /// Check if in 32K memory map mode
        /// </summary>
        public bool Is32KMode()
        {
            return MapType == MapType.Normal;
        }

        /// <summary>
        /// Check if in 64K memory map mode
        /// </summary>
        public bool Is64KMode()
        {
            return MapType == MapType.Alternate;
        }
    }
}
