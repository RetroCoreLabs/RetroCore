//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Sun;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Register map of the Sun-3 context register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The whole FC=3 type 0x3 window answers with the one context byte, so a
    /// single row at offset 0 (the window start) reads it.
    /// </remarks>
    public enum Sun3ContextRegisterMap
    {
        /// <summary>
        /// The current MMU context number.
        /// </summary>
        [System.ComponentModel.Description("Current MMU context, 0-7 (3 bits; the upper bits are dropped on write)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Context = 0,
    }

    /// <summary>
    /// FC=3 context-register chip wrapper -- exposes the Sun-3 MMU's single
    /// 3-bit context register through the control space (FC=3, register type
    /// 0x3 -- upper 4 bits of the 32-bit address).
    /// </summary>
    /// <remarks>
    /// <para>Per the briefing section "The four FC=3 chip wrappers" and the
    /// legacy <c>MachineSun3Memory.cs:2487-2532</c> dispatch, FC=3 accesses
    /// with the upper 4 bits of the address equal to <c>0x3</c> read/write
    /// the context register. Unlike Sun-2, Sun-3 collapses to a single
    /// context register (no separate user/system contexts).</para>
    ///
    /// <para>The actual state lives on <see cref="Sun3MMU"/>; this wrapper is
    /// a thin <see cref="IMemoryDevice"/> that translates byte reads / writes
    /// at FC=3 address windows beginning <c>0x30000000</c> into
    /// <c>Sun3MMU.Context</c> get / set calls. The MMU's property masks the
    /// value to 3 bits per silicon.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 CONTEXT",
        Description = "Sun-3 MMU context register (FC=3 type 0x3) -- selects one of 8 contexts",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Context register")]
    [ChipRegisterMap(typeof(Sun3ContextRegisterMap))]
    public sealed class Sun3ContextRegister : ChipBase, IMemoryDevice
    {
        // Register type 0x3 lives in the upper-nibble window
        // 0x30000000..0x3FFFFFFF (FC=3 address). The full 28-bit virtual
        // address fits inside that window, so the chip claims any address
        // whose upper 4 bits decode to 0x3.
        private const uint Type3WindowBase = 0x3000_0000u;
        private const uint Type3WindowEnd = 0x3FFF_FFFFu;

        private readonly Sun3MMU _mmu;
        private ushort _memoryType;

        /// <summary>Construct the context-register chip wrapper backed by the supplied <paramref name="mmu"/>.</summary>
        /// <param name="mmu">The MMU instance whose context register this wrapper exposes.</param>
        public Sun3ContextRegister(Sun3MMU mmu)
        {
            _mmu = mmu;
            Name = "Sun-3 CONTEXT";
        }

        /// <inheritdoc/>
        public override void Reset() { /* state lives in Sun3MMU; reset there. */ }

        /// <inheritdoc/>
        public uint StartAddress => Type3WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type3WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type3WindowEnd - Type3WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x3;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _mmu.Context;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _mmu.Context = value;
    }
}
