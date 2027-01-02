//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// Register map of the Sun-2 supervisor context register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The chip's window starts at FC=3 address 0 and claims every address
    /// whose low 4 bits are 0x6; each such address reads the same context
    /// byte, so the single row at offset 6 reads it.
    /// </remarks>
    public enum Sun2ContextSystemRegisterMap
    {
        /// <summary>
        /// The supervisor context number.
        /// </summary>
        [System.ComponentModel.Description("Supervisor context, 0-7 (used by FC=5/6; 3 bits, the upper bits are dropped on write)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ContextSystem = 0x06,
    }

    /// <summary>
    /// FC=3 supervisor-mode context register chip wrapper.
    ///
    /// <para>Per <c>Emulated.HW/Sun/MMU/Sun2/HelperEnum.cs:20-33</c>, the
    /// FC=3 byte address with low 4 bits = <c>0x6</c> selects the
    /// <b>context high byte</b> — used by supervisor function codes (FC=5/6).
    /// Sun-2 hardware has TWO context registers (user / system); this
    /// wrapper handles only <c>ContextSystem</c>. Distinct from Sun-3,
    /// which collapsed to a single context register.</para>
    /// </summary>
    [Chip(0,
        Name = "Sun-2 CTX-SYS",
        Description = "Sun-2 MMU supervisor context register (FC=3, low nibble 0x6) -- context used by supervisor accesses",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 Context register (system)")]
    [ChipRegisterMap(typeof(Sun2ContextSystemRegisterMap))]
    public sealed class Sun2ContextSystemRegister : ChipBase, IMemoryDevice
    {
        private const uint Sun2VaMask = 0x00FF_FFFF;

        private readonly Sun2MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct the supervisor context-register wrapper.</summary>
        public Sun2ContextSystemRegister(Sun2MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-2 CTX-SYS";
        }

        /// <inheritdoc/>
        public override void Reset() { /* state lives in Sun2MMU; reset there. */ }

        /// <inheritdoc/>
        public uint StartAddress => 0;
        /// <inheritdoc/>
        public uint EndAddress => Sun2VaMask;
        /// <inheritdoc/>
        public uint Size => Sun2VaMask + 1;
        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => (address & 0x0F) == 0x06;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _mmu.ContextSystem;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _mmu.ContextSystem = value;
    }
}
