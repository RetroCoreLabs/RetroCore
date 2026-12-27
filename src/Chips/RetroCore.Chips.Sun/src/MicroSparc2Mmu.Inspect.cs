//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The debugger's view of the MMU: its registers, the pages its TLB holds, and one address
    /// translated. Nothing here changes the MMU.
    /// </summary>
    /// <remarks>
    /// Shown through <see cref="MicroSparc2ControlSpace"/>, the chip on the bus, which adds the
    /// fault registers of the control space.
    /// </remarks>
    public sealed partial class MicroSparc2Mmu
    {
        /// <summary>
        /// Adds the registers of Table 19 to a list, read without clearing the fault registers.
        /// </summary>
        /// <param name="lines">
        /// The list.
        /// </param>
        internal void AddStatus(List<MmuStatusEntry> lines)
        {
            lines.Add(new MmuStatusEntry("PCR", Hex(PcrImplVer | ProcessorControl)
                + (IsEnabled ? " EN" : "") + (BootMode ? " BM" : "") + (NoFault ? " NF" : "")
                + (InstructionCacheEnabled ? " IE" : "") + (DataCacheEnabled ? " DE" : "")));
            lines.Add(new MmuStatusEntry("Context table pointer", Hex(ContextTablePointer)));
            lines.Add(new MmuStatusEntry("Context", ContextNumber.ToString()));
            lines.Add(new MmuStatusEntry("SFSR", ReferenceMmuText.FaultStatus(FaultStatus)));
            lines.Add(new MmuStatusEntry("SFAR", Hex(FaultAddress)));
        }

        /// <summary>
        /// The pages the TLB holds, ordered by virtual address. Entries that point to a table
        /// (PTPs) are left out.
        /// </summary>
        /// <returns>
        /// One entry for each valid PTE and IOPTE.
        /// </returns>
        internal List<MmuMappingEntry> Mappings()
        {
            List<MmuMappingEntry> map = new List<MmuMappingEntry>(TlbEntries);
            for (int i = 0; i < TlbEntries; i++)
            {
                ref TlbEntry e = ref _tlb[i];
                if ((e.Upper & UpperValid) == 0 || (e.Lower & LowerPtp) != 0)
                {
                    continue;
                }
                uint level = e.Upper & UpperLevelMask;
                // A level code FindPte refuses is shown as the one page its tag names.
                uint size = level == LevelRegion ? 0x0100_0000u : level == LevelSegment ? 0x0004_0000u : 0x1000u;
                uint va = e.Upper & ~(size - 1);
                uint pa = ((e.Data & PtePpnMask) << 4) & ~(size - 1) & PhysicalMask;
                bool io = (e.Lower & LowerIo) != 0;
                string detail = "entry " + i + ", level code " + level + ", context " + ((e.Upper & UpperContextMask) >> UpperContextShift)
                    + ", " + Permissions(e.Lower);
                // Insertion by virtual address: at most 64 entries.
                int at = map.Count;
                while (at > 0 && map[at - 1].LogicalStart > va) at--;
                map.Insert(at, new MmuMappingEntry(va, va + (size - 1), pa, io ? "I/O TLB" : "TLB", detail));
            }
            return map;
        }

        /// <summary>
        /// Translates an address as a supervisor load in the current context would, from the TLB or
        /// by walking the tables, and changes nothing.
        /// </summary>
        /// <param name="virtualAddress">
        /// The address.
        /// </param>
        /// <returns>
        /// The physical address, or why the load would fault.
        /// </returns>
        internal MmuTranslationResult TranslateForDebug(uint virtualAddress)
        {
            try
            {
                if (TestAddress(virtualAddress, AccessKind.Read, AsiSupervisorData, out uint pa, out _, out TranslationFault fault))
                {
                    return new MmuTranslationResult(true, pa, "physical", IsEnabled ? "supervisor load" : "MMU off");
                }
                return new MmuTranslationResult(false, 0, "fault", "supervisor load: " + fault);
            }
            catch (NotSupportedException ex)
            {
                // A case the manual leaves open stops the machine; the debugger only says so.
                return new MmuTranslationResult(false, 0, "unknown", ex.Message);
            }
        }

        // "U:rwx S:rwx C M", only what is set (Figure 5.36).
        private static string Permissions(uint lower)
        {
            StringBuilder text = new StringBuilder(24);
            text.Append("user ");
            AppendRights(text, lower, LowerUserRead, LowerUserWrite, LowerUserExecute);
            text.Append(", supervisor ");
            AppendRights(text, lower, LowerSupervisorRead, LowerSupervisorWrite, LowerSupervisorExecute);
            if ((lower & LowerModified) != 0) text.Append(", modified");
            return text.ToString();
        }

        private static void AppendRights(StringBuilder text, uint lower, uint read, uint write, uint execute)
        {
            text.Append((lower & read) != 0 ? 'r' : '-');
            text.Append((lower & write) != 0 ? 'w' : '-');
            text.Append((lower & execute) != 0 ? 'x' : '-');
        }

        private static string Hex(uint value) => "0x" + value.ToString("X8");
    }
}
