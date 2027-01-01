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
    /// What the debugger sees of the MMU: the five registers, the map of the current context and the way of one address.
    /// Looking changes nothing.
    /// </summary>
    /// <remarks>
    /// Map and translation come from the page tables in memory.
    /// </remarks>
    [Chip(0,
        Name = "SPARC Reference MMU",
        Description = "SPARC Version 8 Reference MMU (Architecture Manual Version 8, Appendix H).",
        PartNumber = "SRMMU")]
    [ChipIndirectRegisterMap(typeof(SrmmuRegister), RegisterWidthBytes = 4)]
    public sealed partial class Srmmu : IChip, IMmuInspectable, IIndirectRegisterFile
    {
        private const uint ControlPartialStoreOrder = 1u << 7; // PSO (V8 page 253)

        private const string PhysicalKind = "physical";

        /// <inheritdoc/>
        public string ChipType => "MMU";

        /// <inheritdoc/>
        /// <remarks>
        /// Says that the part is there, which it always is. <see cref="IsEnabled"/> says whether it translates.
        /// </remarks>
        bool IChip.IsEnabled { get => true; set { } }

        /// <inheritdoc/>
        public string MmuName => "SPARC Reference MMU";

        /// <inheritdoc/>
        public bool MmuEnabled => IsEnabled;

        /// <inheritdoc/>
        /// <remarks>
        /// Bits 7:0 of <see cref="PeekIndirectRegister32"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The number is that of <see cref="SrmmuRegister"/>. The Fault Status Register is not cleared.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex) => RegisterValue((uint)registerIndex);

        /// <inheritdoc/>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(5);
            lines.Add(new MmuStatusEntry("Control", ReferenceMmuText.Hex(ControlRegister)
                + (IsEnabled ? " E" : "") + (NoFault ? " NF" : "")
                + ((ControlRegister & ControlPartialStoreOrder) != 0 ? " PSO" : "")));
            AddStatus(lines);
            return lines;
        }

        /// <summary>
        /// Adds the lines of all registers but the Control Register, which the SuperSPARC has in a form of its own.
        /// </summary>
        /// <param name="lines">
        /// The list they go to.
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
        /// Pages side by side with equal rights are one area. Empty while the MMU is off. R and M are not shown, since they
        /// change from page to page; <see cref="TryTranslateForDebug"/> shows them for one.
        /// </remarks>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
        {
            MmuRunList runs = new MmuRunList();
            if (IsEnabled)
            {
                PhysicalWordRead read = PhysicalPeekUInt32 ?? Reader();
                AddEntry(runs, read, EntryAddress(ContextTablePointer, ContextNumber), 0, 0);
            }
            return runs.ToMappings(ReferenceMmuText.Pte);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// As a load from supervisor data space in the current context.
        /// </remarks>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            if (!Look((uint)logicalAddress, AccessKind.Read, AsiSupervisorData, ContextNumber,
                out uint physical, out int space, out uint pte, out TranslationFault fault))
            {
                result = new MmuTranslationResult(false, 0, "fault", "supervisor load: " + fault);
                return false;
            }
            string detail = IsEnabled ? "PTE " + ReferenceMmuText.Hex(pte) + ", " + ReferenceMmuText.Pte(pte) : "MMU off";
            result = new MmuTranslationResult(true, ((ulong)(uint)space << 32) | physical, PhysicalKind, detail);
            return true;
        }

        // Adds what one table word maps, through the tables below it. False when the list is full.
        private static bool AddEntry(MmuRunList runs, PhysicalWordRead read, ulong address, int level, uint virtualAddr)
        {
            if (address > uint.MaxValue)
            {
                // A table out of reach of the reader: nothing is known of what it maps.
                return true;
            }
            uint entry = read((uint)address);
            uint entryType = entry & EntryTypeMask;
            if (entryType == EntryPte)
            {
                return runs.Add(virtualAddr, (ulong)s_offsetMaskByLevel[level] + 1, PhysicalAddress(entry, level, 0),
                    PhysicalKind, entry & ReferenceMmuText.RunBits);
            }
            if (entryType != EntryPtd || level == PageLevel)
            {
                return true;
            }
            int below = level + 1;
            uint entries = below == 1 ? 256u : 64u;
            uint size = s_offsetMaskByLevel[below] + 1;
            for (uint i = 0; i < entries; i++)
            {
                if (!AddEntry(runs, read, EntryAddress(entry, i), below, virtualAddr + (i * size)))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
