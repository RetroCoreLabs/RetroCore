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
    /// Register map of the Sun-3 user DVMA enable register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The whole FC=3 type 0x5 window answers with the one byte, so a single
    /// row at offset 0 (the window start) reads it. No bit table: this code
    /// does not say which bit enables which context.
    /// </remarks>
    public enum Sun3UdvmaRegisterMap
    {
        /// <summary>
        /// The 8-bit user DVMA enable byte.
        /// </summary>
        [System.ComponentModel.Description("User DVMA enable -- which user contexts may do DVMA (stored only; the MMU does not check it)")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UserDvmaEnable = 0,
    }

    /// <summary>
    /// Sun-3 User DVMA enable register -- FC=3 control space, register
    /// type <c>0x5</c> (upper nibble of the 32-bit FC=3 address). 8-bit
    /// register selecting which user contexts are allowed to perform DVMA
    /// transfers.
    /// </summary>
    /// <remarks>
    /// <para>Ported verbatim from <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// line 403 (<c>_udvmaReg</c> declaration), the FC=3 dispatch at line
    /// 2493 (read returns the byte directly), and lines 2564-2566 (write
    /// stores the byte verbatim).</para>
    ///
    /// <para>The legacy emulator never inspects this byte itself -- it
    /// simply records what the PROM wrote so subsequent reads round-trip.
    /// The cold-boot value is 0 (no user contexts have DVMA enabled),
    /// matching the real-silicon power-on convention.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 UDVMA",
        Description = "Sun-3 user DVMA enable register (FC=3 type 0x5) -- which user contexts may do DVMA",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 User DVMA Enable register")]
    [ChipRegisterMap(typeof(Sun3UdvmaRegisterMap))]
    public sealed class Sun3UdvmaRegister : ChipBase, IMemoryDevice
    {
        // Register type 0x5 lives in the upper-nibble window
        // 0x50000000..0x5FFFFFFF (FC=3 address). The chip claims any
        // address whose upper 4 bits decode to 0x5.
        private const uint Type5WindowBase = 0x5000_0000u;
        private const uint Type5WindowEnd = 0x5FFF_FFFFu;

        private byte _reg;
        private ushort _memoryType;

        /// <summary>Construct the register in cold-boot state (UDVMA = 0).</summary>
        public Sun3UdvmaRegister()
        {
            Name = "Sun-3 UDVMA";
        }

        /// <summary>Power-on / hardware reset -- back to zero.</summary>
        public override void Reset() => _reg = 0;

        /// <summary>Current 8-bit UDVMA enable byte.</summary>
        public byte Register => _reg;

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => Type5WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type5WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type5WindowEnd - Type5WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x5;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _reg;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _reg = value;

        // ── Known limitations / legacy preservation notes ────────────────
        //
        //  * The Sun-3 MMU implementation in Chips.Sun does not currently
        //    consult this byte when deciding whether to permit DVMA from a
        //    given user context. Real silicon gates DVMA via UDVMA bits;
        //    the legacy emulator did not enforce this either (the byte was
        //    write-once / read-back without functional effect). Wiring the
        //    enforcement lands alongside the DMA controller port that
        //    actually drives user-context DVMA.
    }
}
