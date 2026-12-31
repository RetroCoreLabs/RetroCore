//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The debugger's view of the MMU: its registers, the pages the tables of the current context
    /// map, and one address translated. Nothing here changes the MMU.
    /// </summary>
    /// <remarks>
    /// The map comes from the page tables in memory. The table of recent translations this class
    /// keeps is there for speed only and is not a part of the chip, so it is not shown.
    /// </remarks>
    [Chip(0,
        Name = "SPARC Reference MMU",
        Description = "SPARC Version 8 Reference MMU (Architecture Manual Version 8, Appendix H).",
        PartNumber = "SRMMU")]
    [ChipIndirectRegisterMap(typeof(SrmmuRegister), RegisterWidthBytes = 4)]
    public sealed partial class Srmmu : IChip, IMmuInspectable, IIndirectRegisterFile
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
        /// <remarks>
        /// A load of the fault status register clears it; this does not.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex)
        {
            const int FaultStatusRegister = 3;
            return registerIndex == FaultStatusRegister ? FaultStatus : ReadControlRegister((uint)registerIndex << 8);
        }

        /// <inheritdoc/>
        public string MmuName => "SPARC Reference MMU";

        /// <inheritdoc/>
        public bool MmuEnabled => IsEnabled;

        /// <inheritdoc/>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(5);
            lines.Add(new MmuStatusEntry("Control", ReferenceMmuText.Hex(ControlRegister)
                + (IsEnabled ? " E" : "") + (NoFault ? " NF" : "")));
            AddStatus(lines);
            return lines;
        }

        /// <summary>
        /// Adds every register but the control register, read without clearing the fault status.
        /// </summary>
        /// <param name="lines">
        /// The list.
        /// </param>
        internal void AddStatus(List<MmuStatusEntry> lines)
        {
            lines.Add(new MmuStatusEntry("Context table pointer", ReferenceMmuText.Hex(ContextTablePointer)));
            lines.Add(new MmuStatusEntry("Context", ContextNumber.ToString()));
            lines.Add(new MmuStatusEntry("SFSR", ReferenceMmuText.FaultStatus(FaultStatus)));
            lines.Add(new MmuStatusEntry("SFAR", ReferenceMmuText.Hex(FaultAddress)));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Empty while the MMU is off. The referenced and modified bits are left out: they differ
        /// from page to page, and <see cref="TryTranslateForDebug"/> shows them.
        /// </remarks>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
        {
            MmuRunList runs = new MmuRunList();
            if (IsEnabled && PhysicalReadUInt32 != null)
            {
                uint root = PeekTableEntry((ContextTablePointer << 4) + (ContextNumber << 2));
                AddMappings(runs, root, 0, 0);
            }
            return runs.ToMappings(ReferenceMmuText.Pte);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// As a supervisor load in the current context would be translated.
        /// </remarks>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            if (!Walk((uint)logicalAddress, AccessKind.Read, AsiSupervisorData, (int)ContextNumber, live: false,
                out uint low, out int space, out TranslationFault fault, out _, out uint pte, out _))
            {
                result = new MmuTranslationResult(false, 0, "fault", "supervisor load: " + fault);
                return false;
            }
            result = new MmuTranslationResult(true, ((ulong)(uint)space << 32) | low, "physical",
                IsEnabled ? "PTE " + ReferenceMmuText.Hex(pte) + ", " + ReferenceMmuText.Pte(pte) : "MMU off");
            return true;
        }

        // One entry of the table at a level (0 is the context table) that covers va, and everything
        // below it. False when the list is full.
        private bool AddMappings(MmuRunList runs, uint entry, uint va, int level)
        {
            int type = (int)(entry & EntryTypeMask);
            if (type == EntryPte)
            {
                ulong size = level == 0 ? 1ul << 32 : level == 1 ? 1ul << 24 : level == 2 ? 1ul << 18 : 1ul << 12;
                ulong physical = ((ulong)(entry & PteAddrMask) << 4) & ~(size - 1);
                return runs.Add(va, size, physical, "physical", entry & ReferenceMmuText.RunBits);
            }
            if (type != EntryPde || level == 3) return true;

            int next = level + 1;
            int shift = next == 1 ? 24 : next == 2 ? 18 : 12;
            uint entries = next == 1 ? 256u : 64u;
            for (uint i = 0; i < entries; i++)
            {
                uint nextVa = va | (i << shift);
                if (!AddMappings(runs, PeekTableEntry(NextEntryAddress(entry, nextVa, next)), nextVa, next)) return false;
            }
            return true;
        }
    }
}
