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
    /// The debugger's view of the MMU: the context and error registers, the pages the current
    /// context maps, and one address translated. Nothing here changes the MMU.
    /// </summary>
    /// <remarks>
    /// The physical addresses are those inside the page's type; the type is in the kind column.
    /// </remarks>
    [Chip(0,
        Name = "Sun-4c MMU",
        Description = "Sun-4c segment map and page map.",
        Manufacturer = "Sun Microsystems")]
    [ChipIndirectRegisterMap(typeof(Sun4cMmuRegister), RegisterWidthBytes = 4)]
    public sealed partial class Sun4cMMU : IChip, IMmuInspectable, IIndirectRegisterFile
    {
        private const uint RunBits = (uint)(Sun4cPteBits.Write | Sun4cPteBits.System | Sun4cPteBits.NonCacheable);

        // Indexed by the page type.
        private static readonly string[] s_typeNames = { "type 0 memory", "type 1 I/O", "type 2", "type 3" };

        /// <inheritdoc/>
        public string Name { get; set; } = "Sun-4c MMU";

        /// <inheritdoc/>
        public string ChipType => "MMU";

        /// <inheritdoc/>
        public bool IsEnabled { get => true; set { } }

        /// <summary>
        /// The system enable register of the machine, shown among the registers of the MMU, or null when the machine has
        /// not handed it over. It is on no bus of its own.
        /// </summary>
        public Sun4cSystemEnable? SystemEnable { get; set; }

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister32"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The registers of control space: 0x00 to 0x14 the error registers, 0x30 the context, 0x40 the system enable
        /// register. A program's read of an error register clears it; this does not.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex)
        {
            switch ((Sun4cMmuRegister)registerIndex)
            {
                case Sun4cMmuRegister.SyncError:
                    return _errors.SyncError;
                case Sun4cMmuRegister.SyncErrorAddress:
                    return _errors.SyncErrorVa;
                case Sun4cMmuRegister.AsyncError:
                    return _errors.AsyncError;
                case Sun4cMmuRegister.AsyncErrorAddress:
                    return _errors.AsyncErrorVa;
                case Sun4cMmuRegister.AsyncData1:
                    return _errors.AsyncData1;
                case Sun4cMmuRegister.AsyncData2:
                    return _errors.AsyncData2;
                case Sun4cMmuRegister.Context:
                    return Context;
                case Sun4cMmuRegister.SystemEnable:
                    return SystemEnable?.Register
                        ?? throw new NotSupportedException("The machine has not handed its system enable register to the MMU.");
                default:
                    return 0;
            }
        }

        /// <inheritdoc/>
        public string MmuName => "Sun-4c MMU";

        /// <inheritdoc/>
        /// <remarks>
        /// The maps are always used. In boot state only supervisor instruction fetches pass them by.
        /// </remarks>
        public bool MmuEnabled => true;

        /// <inheritdoc/>
        /// <remarks>
        /// The error registers are shown without the clearing a guest's read does.
        /// </remarks>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(6);
            lines.Add(new MmuStatusEntry("Context", _context + " of " + _contextCount));
            lines.Add(new MmuStatusEntry("Boot state", _bootState ? "yes: supervisor fetches go to the EPROM" : "no"));
            lines.Add(new MmuStatusEntry("SER", ReferenceMmuText.Hex(_errors.SyncError) + " " + (Sun4cSyncErrorBits)_errors.SyncError));
            lines.Add(new MmuStatusEntry("SEVAR", ReferenceMmuText.Hex(_errors.SyncErrorVa)));
            lines.Add(new MmuStatusEntry("ASER", ReferenceMmuText.Hex(_errors.AsyncError)));
            lines.Add(new MmuStatusEntry("ASEVAR", ReferenceMmuText.Hex(_errors.AsyncErrorVa)));
            return lines;
        }

        /// <inheritdoc/>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings()
        {
            MmuRunList runs = new MmuRunList();
            for (uint segment = 0; segment < SegmentsPerContext; segment++)
            {
                // VA31:29 are equal, so the upper half of the segments lies at the top (CS p29).
                uint va = (segment << SegmentSizeLog2) | (segment >= SegmentsPerContext / 2 ? 0xC000_0000u : 0u);
                uint first = PageMapIndex(_context, va);
                for (uint page = 0; page < PagesPerPmeg; page++, va += PageSize)
                {
                    uint pte = _pagemap[first + page];
                    if ((pte & (uint)Sun4cPteBits.Valid) == 0) continue;
                    uint physical = PhysicalAddress(pte, va, out int type);
                    if (!runs.Add(va, PageSize, physical, s_typeNames[type], pte & RunBits)) return runs.ToMappings(Describe);
                }
            }
            return runs.ToMappings(Describe);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// As a supervisor load in the current context would be translated.
        /// </remarks>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            uint va = (uint)logicalAddress;
            // Walk notes that the last translation was not the CPU's; put back what it was.
            bool wasCpuAccess = _lastWasCpuAccess;
            bool mapped = Walk(va, AccessKind.Read, AsiSupervisorData, _context, isCpuAccess: false,
                out uint physical, out int type, out TranslationFault fault);
            _lastWasCpuAccess = wasCpuAccess;
            if (!mapped)
            {
                result = new MmuTranslationResult(false, 0, "fault", "supervisor load: " + fault);
                return false;
            }
            uint index = PageMapIndex(_context, va);
            uint pte = _pagemap[index];
            result = new MmuTranslationResult(true, physical, s_typeNames[type],
                "PMEG " + (index / PagesPerPmeg) + ", PTE " + ReferenceMmuText.Hex(pte) + ", " + Describe(pte));
            return true;
        }

        private static string Describe(uint pte)
        {
            bool system = (pte & (uint)Sun4cPteBits.System) != 0;
            string rights = (pte & (uint)Sun4cPteBits.Write) != 0 ? "rw" : "r-";
            return "user " + (system ? "--" : rights) + ", supervisor " + rights
                + ((pte & (uint)Sun4cPteBits.NonCacheable) != 0 ? ", not cacheable" : "")
                + ((pte & (uint)Sun4cPteBits.Ref) != 0 ? ", referenced" : "")
                + ((pte & (uint)Sun4cPteBits.Mod) != 0 ? ", modified" : "");
        }
    }
}
