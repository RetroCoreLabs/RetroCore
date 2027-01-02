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
    /// Register map of the Sun-2 user context register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The chip's window starts at FC=3 address 0 and claims every address
    /// whose low 4 bits are 0x7; each such address reads the same context
    /// byte, so the single row at offset 7 reads it.
    /// </remarks>
    public enum Sun2ContextUserRegisterMap
    {
        /// <summary>
        /// The user context number.
        /// </summary>
        [System.ComponentModel.Description("User context, 0-7 (used by FC=1/2 and by SEGMAP/PGMAP accesses; 3 bits, the upper bits are dropped on write)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        ContextUser = 0x07,
    }

    /// <summary>
    /// FC=3 user-mode context register chip wrapper.
    ///
    /// <para>Per <c>Emulated.HW/Sun/MMU/Sun2/HelperEnum.cs:20-33</c>, the
    /// FC=3 byte address with low 4 bits = <c>0x7</c> selects the
    /// <b>context low byte</b> — used by user-mode function codes
    /// (FC=1/2). Distinct from <see cref="Sun2ContextSystemRegister"/>
    /// (FC=5/6); writing to one must NOT touch the other — verified by the
    /// chip-wrapper test fixture.</para>
    /// </summary>
    [Chip(0,
        Name = "Sun-2 CTX-USR",
        Description = "Sun-2 MMU user context register (FC=3, low nibble 0x7) -- context used by user accesses and the map windows",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 Context register (user)")]
    [ChipRegisterMap(typeof(Sun2ContextUserRegisterMap))]
    public sealed class Sun2ContextUserRegister : ChipBase, IMemoryDevice
    {
        private const uint Sun2VaMask = 0x00FF_FFFF;

        private readonly Sun2MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct the user context-register wrapper.</summary>
        public Sun2ContextUserRegister(Sun2MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-2 CTX-USR";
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
        public bool IsMappedAddress(uint address) => (address & 0x0F) == 0x07;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _mmu.ContextUser;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _mmu.ContextUser = value;
    }
}
