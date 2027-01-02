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
    /// Register map of the Sun-3 diagnostic LED register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The whole FC=3 type 0x7 window answers with the one LED byte, so a
    /// single row at offset 0 (the window start) reads it.
    /// </remarks>
    public enum Sun3DiagLedRegisterMap
    {
        /// <summary>
        /// The 8-bit LED byte.
        /// </summary>
        [System.ComponentModel.Description("Eight lights on the board; the real register can only be written")]
        [ChipRegisterBits(typeof(Sun3DiagLedBits), Access = RegisterAccess.ReadWrite)]
        Leds = 0,
    }

    /// <summary>
    /// Sun-3 Diagnostic LED register -- FC=3 control space, register type
    /// <c>0x7</c> (upper nibble of the 32-bit FC=3 address). Front-panel
    /// 8-bit LED display the PROM POST writes the current test number to.
    /// </summary>
    /// <remarks>
    /// <para>Lifted from <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// line 1175 (the <c>_diagReg</c> field + <c>DiagRegister</c> property).
    /// The PROM POST dispatcher (<c>0x0FEFBABC</c>) writes the active test
    /// number here before running the test; on failure the LED holds the
    /// number of the test that failed.</para>
    ///
    /// <para>This is a write-mostly register on real silicon -- the PROM
    /// never reads it back. The wrapper still implements <see cref="ReadByte"/>
    /// (returning the last value written) so the bus surface is uniform.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 DIAG_LED",
        Description = "Sun-3 diagnostic LED register (FC=3 type 0x7) -- front-panel LEDs showing the POST test number",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Diagnostic register")]
    [ChipRegisterMap(typeof(Sun3DiagLedRegisterMap))]
    public sealed class Sun3DiagLedRegister : ChipBase, IMemoryDevice
    {
        private const uint Type7WindowBase = 0x7000_0000u;
        private const uint Type7WindowEnd = 0x7FFF_FFFFu;

        private byte _reg;
        private ushort _memoryType;

        /// <summary>Construct the register in cold-boot state (LED = 0).</summary>
        public Sun3DiagLedRegister()
        {
            Name = "Sun-3 DIAG_LED";
        }

        /// <inheritdoc/>
        public override void Reset() => _reg = 0;

        /// <summary>Last POST test number written to the diagnostic LED. Tests assert on this to verify POST progress.</summary>
        public byte Register => _reg;

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => Type7WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type7WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type7WindowEnd - Type7WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x7;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _reg;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => _reg = value;
    }
}
