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
    /// The debugger's view of the MMU: MCNTL and ACTION here, the rest from the reference MMU that
    /// walks the tables. Nothing here changes the MMU.
    /// </summary>
    [Chip(0,
        Name = "SuperSPARC MMU",
        Description = "MMU of the SuperSPARC (Viking) processor, TMS390Z50.",
        Manufacturer = "Texas Instruments",
        PartNumber = "TMS390Z50")]
    public sealed partial class SuperSparcMmu : IChip, IMmuInspectable
    {
        /// <inheritdoc/>
        public string Name { get; set; } = "SuperSPARC MMU";

        /// <inheritdoc/>
        public string ChipType => "MMU";

        /// <inheritdoc/>
        /// <remarks>
        /// The part is always there; whether it translates is <see cref="MmuEnabled"/>.
        /// </remarks>
        bool IChip.IsEnabled { get => true; set { } }

        /// <inheritdoc/>
        public string MmuName => "SuperSPARC MMU";

        /// <inheritdoc/>
        public bool MmuEnabled => _walker.IsEnabled;

        /// <inheritdoc/>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(6);
            lines.Add(new MmuStatusEntry("MCNTL", ReferenceMmuText.Hex(Control)
                + (MmuEnabled ? " EN" : "") + (BootMode ? " BT" : "") + ((_control & McntlNoFault) != 0 ? " NF" : "")
                + (InstructionCacheEnabled ? " IE" : "") + (DataCacheEnabled ? " DE" : "")
                + (StoreBufferEnabled ? " SB" : "") + (SnoopEnabled ? " SE" : "")
                + (AlternateCacheable ? " AC" : "") + (_mbusMode ? " MB" : "")));
            _walker.AddStatus(lines);
            lines.Add(new MmuStatusEntry("ACTION", ReferenceMmuText.Hex(_action)));
            return lines;
        }

        /// <inheritdoc/>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings() => _walker.GetMmuMappings();

        /// <inheritdoc/>
        /// <remarks>
        /// As a supervisor load would be translated. Boot mode does not matter to one (Viking
        /// manual, page 55).
        /// </remarks>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
            => _walker.TryTranslateForDebug(logicalAddress, out result);
    }
}
