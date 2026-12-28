//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// Where a board puts the DMA2 part (<see cref="Sun4mDma2"/>): the SCSI DMA port, the ESP,
    /// the LANCE and the parallel port.
    /// </summary>
    /// <remarks>
    /// The Ethernet channel registers are always 0x10 above the SCSI DMA registers (NCR89C100
    /// Table 3-1), so they are not part of the map. The addresses are PA[31:0]; the machine
    /// installs the part in the physical space its board has it in.
    /// </remarks>
    public sealed class Sun4mDma2Addresses
    {
        /// <summary>
        /// The 4 MB of the internal ID register, or null when the board does not show it here.
        /// </summary>
        public uint? Id { get; init; }

        /// <summary>
        /// The SCSI DMA registers, D_CSR first.
        /// </summary>
        public required uint ScsiDma { get; init; }

        /// <summary>
        /// The NCR 53C90 ESP SCSI controller.
        /// </summary>
        public required uint Esp { get; init; }

        /// <summary>
        /// The Am7990 LANCE Ethernet controller.
        /// </summary>
        public required uint Lance { get; init; }

        /// <summary>
        /// The parallel port registers (P_CSR first).
        /// </summary>
        public required uint ParallelPort { get; init; }

        /// <summary>
        /// The DMA2 Ethernet channel registers (E_CSR), 0x10 above the SCSI DMA registers.
        /// </summary>
        public uint EnetChannel => ScsiDma + 0x10;

        /// <summary>
        /// The NCR89C100 in SBus slot 4 of the SPARCstation LX, SS4 and SS5, from 0x70000000.
        /// </summary>
        /// <remarks>
        /// NCR89C100 Table 2-7; espdma@5,8400000, esp@5,8800000, ledma@5,8400010 and le@5,8c00000
        /// in a real SS5's OpenBoot device tree, where the PROM's slot 5 is PA 0x70000000; the
        /// parallel port at slot 4 + 0xC800000 (Table 2-7).
        /// </remarks>
        public static Sun4mDma2Addresses SlotFour { get; } = new Sun4mDma2Addresses
        {
            ScsiDma = 0x7840_0000u,
            Esp = 0x7880_0000u,
            Lance = 0x78C0_0000u,
            ParallelPort = 0x7C80_0000u,
        };

        /// <summary>
        /// The on-board SBus devices of the SPARCstation 10 and 20: SBus slot 15, PA 0xE_F0000000
        /// (the addresses here are PA[31:0] in space 0xE).
        /// </summary>
        /// <remarks>
        /// The SS20 prtconf of the kernel.org prtconfs tree (git.kernel.org davem/prtconfs.git,
        /// file ss20): the sbus node's ranges map slot 0xF to PA 0xE_F0000000, and its children are
        /// espdma reg 0xF.00400000, esp 0xF.00800000, ledma 0xF.00400010, le 0xF.00C00000 and
        /// SUNW,bpp 0xF.04800000. The SS10 prtconf of the same tree has the same espdma, esp,
        /// ledma and le, and the real SS10 and SS20 boot logs print "dma0 at sbus0 slot 15 offset
        /// 0x400000: rev 2" (the DMA2 device ID) and "esp0 ... offset 0x800000 ... 40MHz".
        /// ASSUMPTION: the SUNW,bpp registers are those of the NCR89C100 parallel port; no SS20
        /// document says so (Sun-4m BUGS.md row "Sun-4m SS20 on the real Sun PROM").
        /// </remarks>
        public static Sun4mDma2Addresses Ss10Ss20SlotF { get; } = new Sun4mDma2Addresses
        {
            Id = 0xF000_0000u,
            ScsiDma = 0xF040_0000u,
            Esp = 0xF080_0000u,
            Lance = 0xF0C0_0000u,
            ParallelPort = 0xF480_0000u,
        };
    }
}
