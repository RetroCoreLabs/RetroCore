//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Intelx86;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The clocks a 486 bus cycle to memory takes on the board with the Chips and Technologies CS4031
    /// chipset, from the chipset's DRAM timing register (index 10h) as it stands at that moment.
    /// </summary>
    /// <remarks>
    /// <para>Source: CS4031 data sheet, revision 1.0, May 1993. Page 33, index 10h: a burst read is 3-2-2-2 or
    /// 4-3-3-3 clocks in the open DRAM page, a write 2 clocks plus 0 or 1 wait state. Pages 63 and 64, the
    /// timing diagrams: a read or write outside the open page takes the RAS precharge time and the
    /// RAS-to-CAS time more ("page-miss read, 3 added TCLKs" with 2 and 1), and with no page open only
    /// the RAS-to-CAS time.</para>
    /// <para>Pages: 2 KB on 256K chips and 4 KB on 1M and 4M chips (page 65). Page 59: page mode "simply means
    /// keeping RAS low", and two banks can have a page open at the same time when they have separate CAS
    /// lines; banks 0 and 2 share CAS3-0#, banks 1 and 3 share CAS7-4# (page 20).</para>
    /// <para>Refresh costs nothing here: "DRAM refresh cycles are then placed between other DRAM activity"
    /// (page 48). Whether a refresh closes the open page the data sheet does not say; it is taken not to.</para>
    /// <para><b>Not modelled:</b> a cycle that goes to the ISA bus (the VGA memory, a ROM that is not
    /// shadowed) takes many clocks more than the 2 of the shortest cycle that is charged here (BUGS.md,
    /// "PC/AT 486 CS4031 board"). That the chipset holds KEN# off for such a cycle is taken, not read.</para>
    /// </remarks>
    public sealed class Cs4031MemoryBusTiming : IMemoryBusTiming
    {
        // The shortest cycle of the 486's bus, "2-1-2" in Intel's words.
        private static readonly MemoryReadCycle IsaRead = new MemoryReadCycle(2, 1, Cacheable: false);
        private const int IsaWriteClocks = 2;

        private readonly Cs4031Chipset _chipset;

        // The page open in the banks of CAS3-0# and in those of CAS7-4#.
        private readonly int[] _openPages = new int[2];

        /// <summary>
        /// Time the board's memory cycles by its chipset.
        /// </summary>
        /// <param name="chipset">
        /// The chipset whose registers set the DRAM cycle.
        /// </param>
        public Cs4031MemoryBusTiming(Cs4031Chipset chipset)
        {
            _chipset = chipset;
            Array.Fill(_openPages, Cs4031Chipset.NoDramPage);
        }

        /// <inheritdoc/>
        public MemoryReadCycle ReadCycle(uint address)
        {
            int page = _chipset.DramPageOfRead(address, out bool cacheable);
            if (page == Cs4031Chipset.NoDramPage) return IsaRead;

            int timing = _chipset.PeekRegister((int)Cs4031Register.DramTiming);
            int slow = timing & 0x01;
            int rasToCas = 1 + ((timing >> 2) & 1);
            return new MemoryReadCycle(3 + slow + OpenPage(page, timing, rasToCas), 2 + slow, cacheable);
        }

        /// <inheritdoc/>
        public int WriteClocks(uint address)
        {
            int page = _chipset.DramPageOfWrite(address);
            if (page == Cs4031Chipset.NoDramPage) return IsaWriteClocks;

            int timing = _chipset.PeekRegister((int)Cs4031Register.DramTiming);
            int rasToCas = 1 + ((timing >> 3) & 1);
            return 2 + ((timing >> 4) & 1) + OpenPage(page, timing, rasToCas);
        }

        // The clocks to open the page, 0 when it is open already.
        private int OpenPage(int page, int timing, int rasToCas)
        {
            ref int open = ref _openPages[Cs4031Chipset.CasGroupOfPage(page)];
            if (open == page) return 0;
            int precharge = open == Cs4031Chipset.NoDramPage ? 0 : 2 + ((timing >> 5) & 1);
            open = page;
            return precharge + rasToCas;
        }
    }
}
