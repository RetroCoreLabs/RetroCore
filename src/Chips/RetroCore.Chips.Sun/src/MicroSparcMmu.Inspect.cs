//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The debugger's view of the MMU: its registers, the pages its TLB holds, and one address
    /// translated. Nothing here changes the MMU.
    /// </summary>
    [Chip(0,
        Name = "microSPARC MMU",
        Description = "MMU of the microSPARC processor, TMS390S10.",
        Manufacturer = "Texas Instruments",
        PartNumber = "TMS390S10")]
    [ChipIndirectRegisterMap(typeof(MicroSparcMmuRegister), RegisterWidthBytes = 4)]
    public sealed partial class MicroSparcMmu : IChip, IMmuInspectable, IIndirectRegisterFile
    {
        /// <inheritdoc/>
        public string ChipType => "MMU";

        /// <inheritdoc/>
        /// <remarks>
        /// The part is always there; whether it translates is <see cref="IsEnabled"/>.
        /// </remarks>
        bool IChip.IsEnabled { get => true; set { } }

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister32"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        public uint PeekIndirectRegister32(int channel, int registerIndex) => PeekRegister(registerIndex);

        /// <inheritdoc/>
        public string MmuName => "microSPARC MMU";

        /// <inheritdoc/>
        public bool MmuEnabled => IsEnabled;

        /// <inheritdoc/>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(6);
            lines.Add(new MmuStatusEntry("PCR", ReferenceMmuText.Hex(PcrImplVer | ProcessorControl)
                + (IsEnabled ? " EN" : "") + (BootMode ? " BM" : "") + (NoFault ? " NF" : "")
                + (InstructionCacheEnabled ? " IE" : "") + ((ProcessorControl & PcrDataCache) != 0 ? " DE" : "")));
            lines.Add(new MmuStatusEntry("Context table pointer", ReferenceMmuText.Hex(ContextTablePointer)));
            lines.Add(new MmuStatusEntry("Context", ContextNumber.ToString()));
            lines.Add(new MmuStatusEntry("SFSR", ReferenceMmuText.FaultStatus(FaultStatus)));
            lines.Add(new MmuStatusEntry("SFAR", ReferenceMmuText.Hex(FaultAddress)));
            lines.Add(new MmuStatusEntry("TLB replacement counter", ReplacementCounter + (ReplacementCounterDisabled ? " TCD" : "")));
            return lines;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// One entry for each page in the TLB, ordered by virtual address. Entries that point to a
        /// table are left out.
        /// </remarks>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
        {
            List<MmuMappingEntry> map = new List<MmuMappingEntry>(TlbEntries);
            for (int i = 0; i < TlbEntries; i++)
            {
                uint tag = _tlb[i].Tag;
                uint level = LevelOf(tag);
                if (level == LevelNone || (tag & (TagPtp | TagIo)) != 0) continue;
                uint size = level == LevelRegion ? 0x0100_0000u : level == LevelSegment ? 0x0004_0000u : 0x1000u;
                uint va = tag & ~(size - 1);
                string detail = "entry " + i + ", context " + ((tag & TagContextMask) >> TagContextShift)
                    + ", " + ReferenceMmuText.Pte(_tlb[i].Data);
                // Insertion by virtual address: at most 32 entries.
                int at = map.Count;
                while (at > 0 && map[at - 1].LogicalStart > va) at--;
                map.Insert(at, new MmuMappingEntry(va, va + (size - 1), PhysicalAddress(_tlb[i].Data, level, va), "TLB", detail));
            }
            return map;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// As a supervisor load in the current context would be translated, from the TLB or by
        /// walking the tables.
        /// </remarks>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            uint va = (uint)logicalAddress;
            try
            {
                if (!TestAddress(va, AccessKind.Read, AsiSupervisorData, out uint pa, out _, out TranslationFault fault))
                {
                    result = new MmuTranslationResult(false, 0, "fault", "supervisor load: " + fault);
                    return false;
                }
                string detail = TestPte(va, AsiSupervisorData, out uint pte, out bool inTlb)
                    ? "PTE " + ReferenceMmuText.Hex(pte) + ", " + ReferenceMmuText.Pte(pte) + (inTlb ? ", in the TLB" : "")
                    : "MMU off";
                result = new MmuTranslationResult(true, pa, "physical", detail);
                return true;
            }
            catch (NotSupportedException ex)
            {
                // A case the guide leaves open stops the machine; the debugger only says so.
                result = new MmuTranslationResult(false, 0, "unknown", ex.Message);
                return false;
            }
        }
    }
}
