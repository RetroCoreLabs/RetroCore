//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    // Memory errors reported on the ND-100 bus, and the fetch bit of the parity error status register.
    public partial class CpuND100
    {
        /// <summary>PES bit 14: the bus was granted to a DMA device.</summary>
        private const int PesDma = 1 << 14;

        /// <summary>PES bit 15: an instruction fetch, an EXAM or a DEPO.</summary>
        private const int PesFetch = 1 << 15;

        // The memory cycle under way is an instruction fetch, an EXAM or a DEPO.
        private bool _fetchCycle;

        /// <summary>
        /// A card has ended a memory cycle with BERROR0 and PARERR0 on the bus: fills PES and PEA
        /// and gives the memory parity interrupt.
        /// </summary>
        /// <remarks>
        /// PES bits 13-8 are data lines 21-16 as they stand when the cycle ends, bits 7-0 and PEA are
        /// the address (ND-120 drawing 3202D, sheet 13). The error control register (ECCR) belongs to
        /// the memory cards and does not hold back an error that comes from the bus (PAL 45001B,
        /// PARERR).
        /// </remarks>
        /// <param name="physicalAddress">The word address on the bus.</param>
        /// <param name="errorCode">Data lines 21-16, 1 for a line that is pulled.</param>
        /// <param name="dma">True when a DMA device had the bus, false when the CPU had it.</param>
        public void BusParityError(uint physicalAddress, int errorCode, bool dma)
        {
            int status = (int)((physicalAddress >> 16) & 0xFF) | (errorCode & 0x3F) << 8;
            if (dma)
                status |= PesDma;
            else if (_fetchCycle)
                status |= PesFetch;

            regs.SetPEA((ushort)physicalAddress);
            regs.SetPES((ushort)status);
            InternalInterruptLvl14(InternalInterrupt.MEMORY_PARITY_ERROR, physicalAddress, regs.PC);
        }

        /// <summary>
        /// Reads a word the way EXAM does, as an instruction and at the operator console: a memory
        /// error then has the fetch bit set in PES.
        /// </summary>
        /// <param name="physicalAddress">The word address.</param>
        /// <param name="privileged">True to reach the page tables where they lie over memory.</param>
        /// <returns>The word.</returns>
        public int ExaminePhysicalMemory(uint physicalAddress, bool privileged = false)
        {
            _fetchCycle = true;
            try
            {
                return ReadPhysicalMemory(physicalAddress, privileged);
            }
            finally
            {
                _fetchCycle = false;
            }
        }

        /// <summary>Writes a word the way DEPO does; see <see cref="ExaminePhysicalMemory"/>.</summary>
        /// <param name="physicalAddress">The word address.</param>
        /// <param name="value">The word.</param>
        /// <param name="privileged">True to reach the page tables where they lie over memory.</param>
        public void DepositPhysicalMemory(uint physicalAddress, ushort value, bool privileged = false)
        {
            _fetchCycle = true;
            try
            {
                WritePhysicalMemory(physicalAddress, value, privileged);
            }
            finally
            {
                _fetchCycle = false;
            }
        }
    }
}
