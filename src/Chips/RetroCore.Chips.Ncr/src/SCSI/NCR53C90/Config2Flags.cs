//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29 to 34 and 39 to 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 12 to 31
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13 to 35
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Bits of configuration register 2 (address 0B; not on the first 53C90).
    /// </summary>
    /// <remarks>
    /// 53C90A manual page 22 (bits 4 to 0); 53C94 data sheet pages 25 and 26 (all bits).
    /// </remarks>
    [Flags]
    public enum Config2Flags : byte
    {
        /// <summary>
        /// The parity bit of a DMA write comes from the host.
        /// </summary>
        DataParity = 0x01,

        /// <summary>
        /// The parity bit of a register write comes from the host.
        /// </summary>
        RegisterParity = 0x02,

        /// <summary>
        /// Target: a parity error stops a receive command.
        /// </summary>
        AbortOnParityError = 0x04,

        /// <summary>
        /// SCSI-2: three message bytes at selection, group 2 commands of ten bytes.
        /// </summary>
        SCSI2FeaturesEnable = 0x08,

        /// <summary>
        /// The DMA request output is switched off.
        /// </summary>
        TriStateDMARequest = 0x10,

        /// <summary>
        /// 53C94: byte control of the 16-bit DMA bus.
        /// </summary>
        SelectByteOrder = 0x20,

        /// <summary>
        /// 53C94: the phase bits of the status register are held from the end of a command
        /// until the interrupt register is read.
        /// </summary>
        LatchSCSIPhase = 0x40,

        /// <summary>
        /// 53C94: keep one FIFO place free for a 16-bit DMA transfer that starts on an odd address.
        /// </summary>
        DataAlignmentEnable = 0x80,
    }
}
