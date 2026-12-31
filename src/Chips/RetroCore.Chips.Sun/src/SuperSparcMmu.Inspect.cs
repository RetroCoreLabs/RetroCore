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
    [ChipIndirectRegisterMap(typeof(SuperSparcMmuRegister), RegisterWidthBytes = 4)]
    public sealed partial class SuperSparcMmu : IChip, IMmuInspectable, IIndirectRegisterFile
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
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister32"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// Numbers below 0x20 are those of address space 4. 0x20 to 0x27 are the two halves of the four breakpoint
        /// registers of address space 0x38, 0x28 is the ACTION register of address space 0x4C.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex)
        {
            const int FirstBreakpoint = 0x20;
            const int ActionRegister = 0x28;
            if (registerIndex == ActionRegister)
            {
                return ReadActionRegister();
            }
            if (registerIndex >= FirstBreakpoint && registerIndex < FirstBreakpoint + _breakpoint.Length)
            {
                // A load of the status half clears it (ReadBreakpointRegister); this does not.
                return _breakpoint[registerIndex - FirstBreakpoint];
            }
            if (registerIndex == RegFaultStatus)
            {
                // A load clears it.
                return _walker.FaultStatus;
            }
            return ReadRegister((uint)registerIndex << 8);
        }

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
