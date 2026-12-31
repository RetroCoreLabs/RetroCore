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
    /// The debugger's view of the microSPARC-II's memory management: the <c>mmu.*</c> commands,
    /// the MMU window and the debug protocol's MMU scope read it here.
    /// </summary>
    /// <remarks>
    /// This chip is on the bus and holds the control space fault registers, so it speaks for the
    /// CPU's MMU as well. Reading here clears nothing and never stops the machine.
    /// </remarks>
    public sealed partial class MicroSparc2ControlSpace : IMmuInspectable, IIndirectRegisterFile
    {
        /// <summary>
        /// The CPU's recent requests to memory, for the debugger. Set by the host machine.
        /// </summary>
        public MicroSparc2MemoryRequests? RecentRequests { get; set; }

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister32"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The registers of the CPU's MMU, which it reaches in address space 4; the number is address bits 12 to 8.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex) => _mmu.PeekRegister(registerIndex);

        /// <inheritdoc/>
        public string MmuName => "microSPARC-II MMU";

        /// <inheritdoc/>
        public bool MmuEnabled => _mmu.IsEnabled;

        /// <inheritdoc/>
        /// <remarks>
        /// The MFSR and MFAR lines show what the record of requests gives now. A load of the
        /// registers also looks at the fetches ahead of that load, so it can stop where these
        /// lines show a value.
        /// </remarks>
        public IReadOnlyList<MmuStatusEntry> GetMmuStatus()
        {
            List<MmuStatusEntry> lines = new List<MmuStatusEntry>(16);
            _mmu.AddStatus(lines);
            lines.Add(new MmuStatusEntry("IOCR", Hex(IoControl)));
            lines.Add(new MmuStatusEntry("IBAR", Hex(IoBaseAddress)));
            lines.Add(new MmuStatusEntry("AFSR", Hex(_afsr | AfsrNoFault)));
            lines.Add(new MmuStatusEntry("AFAR", Hex(_afar)));
            if (RecentRequests != null)
            {
                lines.Add(new MmuStatusEntry("MFSR", FaultRegisterText(forAddress: false)));
                lines.Add(new MmuStatusEntry("MFAR", FaultRegisterText(forAddress: true)));
                RecentRequests.AddStatus(lines);
            }
            return lines;
        }

        /// <inheritdoc/>
        public IReadOnlyList<MmuMappingEntry> GetMmuMappings() => _mmu.Mappings();

        /// <inheritdoc/>
        public bool TryTranslateForDebug(ulong logicalAddress, out MmuTranslationResult result)
        {
            result = _mmu.TranslateForDebug((uint)logicalAddress);
            return result.Mapped;
        }

        private string FaultRegisterText(bool forAddress)
        {
            try
            {
                Sun4mIommu.MemoryRequest last = RecentRequests!.LastRequest(forAddress);
                return Hex(forAddress ? last.PhysicalAddress & MfarMask : MfsrValue(last));
            }
            catch (NotSupportedException ex)
            {
                return "unknown: " + ex.Message;
            }
        }

        private static string Hex(uint value) => "0x" + value.ToString("X8");
    }
}
