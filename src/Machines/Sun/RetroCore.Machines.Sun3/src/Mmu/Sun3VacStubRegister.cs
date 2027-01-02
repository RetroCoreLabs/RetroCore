//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Register map of the Sun-3 VAC and Block Copy stub for the Cli chip
    /// browser -- one row per FC=3 register type the stub covers.
    /// </summary>
    /// <remarks>
    /// The stub's window starts at <c>0x80000000</c>, so each register type
    /// sits <c>0x10000000</c> further on. Every row reads 0 because the cache
    /// is not modelled.
    /// </remarks>
    public enum Sun3VacStubRegisterMap
    {
        /// <summary>
        /// FC=3 type 0x8 -- VAC tags.
        /// </summary>
        [System.ComponentModel.Description("VAC tags (type 0x8) -- not modelled, reads 0, writes dropped")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VacTags = 0x0000_0000,

        /// <summary>
        /// FC=3 type 0x9 -- VAC data.
        /// </summary>
        [System.ComponentModel.Description("VAC data (type 0x9) -- not modelled, reads 0, writes dropped")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VacData = 0x1000_0000,

        /// <summary>
        /// FC=3 type 0xA -- VAC flush.
        /// </summary>
        [System.ComponentModel.Description("VAC flush (type 0xA) -- not modelled, reads 0, writes dropped")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        VacFlush = 0x2000_0000,

        /// <summary>
        /// FC=3 type 0xB -- block copy.
        /// </summary>
        [System.ComponentModel.Description("Block copy (type 0xB) -- not modelled, reads 0, writes dropped")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        BlockCopy = 0x3000_0000,
    }

    /// <summary>
    /// Sun-3 VAC (Virtual Address Cache) + Block Copy stub -- FC=3 control
    /// space, register types <c>0x8</c> (VAC Tags), <c>0x9</c> (VAC Data),
    /// <c>0xA</c> (VAC Flush), and <c>0xB</c> (Block Copy). The Sun-3
    /// emulator does not model the virtual-address cache; the stub returns
    /// <c>0</c> on every read and silently accepts every write so PROM
    /// cache-management accesses don't bus-error.
    /// </summary>
    /// <remarks>
    /// <para>Verbatim port of legacy
    /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c> lines
    /// 2506-2510 (read) and 2581-2585 (write):</para>
    /// <code>
    /// case 0x8: // VAC Tags -- not emulated (no cache), return 0
    /// case 0x9: // VAC Data -- not emulated (no cache), return 0
    /// case 0xA: // VAC Flush -- not emulated (no cache), return 0
    /// case 0xB: // Block Copy -- not emulated, return 0
    ///     return 0;
    /// </code>
    /// <para>Without this chip wrapper the FC=3 dispatch lands on the
    /// default ControlSpace policy which returns <c>0xFF</c>; some PROM
    /// code paths BTST the read result and take wrong branches on the
    /// non-zero result. Implements fix <b>C2b.2</b> from
    /// <c>src/docs/worklogs/2026-05-17_Sun3_Legacy_vs_New_Diff.md</c>.</para>
    ///
    /// <para>The chip claims any FC=3 address whose upper 4 bits decode to
    /// <c>0x8</c>, <c>0x9</c>, <c>0xA</c>, or <c>0xB</c> -- four
    /// non-contiguous upper-nibble windows handled by a single
    /// <see cref="IsMappedAddress"/> predicate. Reads return <c>0</c>,
    /// writes are dropped.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 VAC/BlockCopy stub",
        Description = "Sun-3 VAC tags/data/flush and block copy (FC=3 types 0x8-0xB) -- not modelled; reads 0, writes dropped",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 VAC and Block Copy")]
    [ChipRegisterMap(typeof(Sun3VacStubRegisterMap))]
    public sealed class Sun3VacStubRegister : ChipBase, IMemoryDevice
    {
        // Combined window 0x80000000..0xBFFFFFFF -- the IsMappedAddress
        // predicate filters to exactly the four upper-nibble windows
        // (regtypes 0x8, 0x9, 0xA, 0xB).
        private const uint WindowBase = 0x8000_0000u;
        private const uint WindowEnd = 0xBFFF_FFFFu;

        private ushort _memoryType;

        /// <summary>Construct the stub. Has no state -- reads always return 0, writes are dropped.</summary>
        public Sun3VacStubRegister()
        {
            Name = "Sun-3 VAC/BlockCopy stub";
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // No state.
        }

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => WindowEnd;

        /// <inheritdoc/>
        public uint Size => WindowEnd - WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when the upper 4 bits of <paramref name="address"/> decode to
        /// <c>0x8</c>, <c>0x9</c>, <c>0xA</c>, or <c>0xB</c> -- the four
        /// FC=3 register types covered by this stub.
        /// </summary>
        public bool IsMappedAddress(uint address)
        {
            uint regType = (address >> 28) & 0xF;
            return regType == 0x8 || regType == 0x9 || regType == 0xA || regType == 0xB;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Silently accept -- matches legacy MachineSun3Memory.cs:2581-2585.
        }
    }
}
