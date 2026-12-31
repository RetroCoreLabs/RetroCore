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
    /// Register map of the Sun-3 bus error register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The whole FC=3 type 0x6 window answers with the one cause byte, so a
    /// single row at offset 0 (the window start) reads it. A live read clears
    /// the byte, so the chip browser peeks by default.
    /// </remarks>
    public enum Sun3BusErrorRegisterMap
    {
        /// <summary>
        /// The latched bus error cause byte.
        /// </summary>
        [System.ComponentModel.Description("Cause of the last bus error; here a read clears it")]
        [ChipRegisterBits(typeof(Sun3BusErrorBits), Access = RegisterAccess.ReadHasSideEffects)]
        Cause = 0,
    }

    /// <summary>
    /// Bus error cause bits, as named by the <c>BUSERR_*</c> constants in
    /// <see cref="Sun3BootTranslator"/> and the Sun-3 machine, and the
    /// watchdog bit described on <see cref="Sun3BusErrorRegister"/>.
    /// </summary>
    /// <remarks>
    /// Bits 1 to 3 are left out: nothing in this code says what they mean.
    /// </remarks>
    [System.Flags]
    public enum Sun3BusErrorBits : byte
    {
        /// <summary>
        /// Bit 0 -- watchdog reset.
        /// </summary>
        [System.ComponentModel.Description("The last restart came from a double fault of the processor")]
        Watchdog = 1 << 0,

        /// <summary>
        /// Bit 4 -- VMEbus error.
        /// </summary>
        [System.ComponentModel.Description("A VME board answered with an error")]
        VmeBusError = 1 << 4,

        /// <summary>
        /// Bit 5 -- timeout.
        /// </summary>
        [System.ComponentModel.Description("Nothing answered at the address")]
        Timeout = 1 << 5,

        /// <summary>
        /// Bit 6 -- protection error.
        /// </summary>
        [System.ComponentModel.Description("The page does not allow this access")]
        ProtectionError = 1 << 6,

        /// <summary>
        /// Bit 7 -- invalid page.
        /// </summary>
        [System.ComponentModel.Description("The page table entry is not valid")]
        Invalid = 1 << 7,

        /// <summary>
        /// The accelerator board was used while switched off.
        /// </summary>
        [System.ComponentModel.Description("The accelerator board was used while switched off")]
        FpaDisabled = 1 << 2,

        /// <summary>
        /// The accelerator board answered with an error.
        /// </summary>
        [System.ComponentModel.Description("The accelerator board answered with an error")]
        FpaError = 1 << 3,
    }

    /// <summary>
    /// Sun-3 Bus Error register -- FC=3 control space, register type
    /// <c>0x6</c> (upper nibble of the 32-bit FC=3 address). 8-bit CSR
    /// recording the most recent bus-error cause; auto-clears on read
    /// AND on any software write per the legacy hardware behaviour.
    /// </summary>
    /// <remarks>
    /// <para>Ported verbatim from <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// line 401 (<c>_busErrReg</c> declaration -- "auto-clears on read/write"),
    /// the FC=3 dispatch at lines 2496-2501 (read), and lines 2568-2569
    /// (write).</para>
    ///
    /// <para>The cold-boot value is <c>0</c>. The Sun-3/60 v3.0.1 PROM
    /// cold-init at PC=0x0FEF0126 reads BUSERR byte and tests bit 0
    /// (BUSERR_WATCHDOG, set by silicon on a hardware watchdog reset
    /// but NOT on first power-on):
    /// <code>
    /// 0fef011e  moves.b (0x60000000).l, D7   ; D7 = BUSERR byte
    /// 0fef0126  btst.l   #0, D7              ; WATCHDOG bit?
    /// 0fef012a  beq.l    0x0FEFAB80          ; if CLEAR -> WARM-RESET path
    /// </code>
    /// Cold-boot (bit 0 == 0) -> branches to the WARM-RESET re-entry path
    /// at 0x0FEFAB80 which runs the SCC self-test and full POST. Bit 0 == 1
    /// would mean "watchdog reset, skip POST" -- that path crashes our MMU
    /// at the very next instruction (MOVEM at 0x0FEF0156 expects mappings
    /// the PROM hasn't programmed yet). Both legacy and new emulators use
    /// reset value 0; verified with the legacy Sun3Boot_FullProgressReport
    /// test (LED reaches 0x0D / 0xF2 / re-init at cycle 30M with VBR
    /// remaining 0 through all of POST, only being set to 0x0FE60C00
    /// after the second cold-init re-entry past "Init continued" at LED 0xF2).</para>
    ///
    /// <para>This chip carries only the byte of state and the auto-clear
    /// semantics. The bus / MMU code can call <see cref="RaiseBusError(byte)"/>
    /// when a fault is detected; the value remains visible until either
    /// the next read (which auto-clears) or the next write (which also
    /// clears, regardless of the value written).</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 BUSERR",
        Description = "Sun-3 bus error register (FC=3 type 0x6) -- cause of the last bus error, cleared on read",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Bus Error register")]
    [ChipRegisterMap(typeof(Sun3BusErrorRegisterMap))]
    public sealed class Sun3BusErrorRegister : ChipBase, IMemoryDevice
    {
        // Register type 0x6 lives in the upper-nibble window
        // 0x60000000..0x6FFFFFFF (FC=3 address). The chip claims any
        // address whose upper 4 bits decode to 0x6.
        private const uint Type6WindowBase = 0x6000_0000u;
        private const uint Type6WindowEnd = 0x6FFF_FFFFu;

        private byte _reg;
        private ushort _memoryType;

        /// <summary>Construct the register in cold-boot state (BUSERR = 0).</summary>
        public Sun3BusErrorRegister()
        {
            Name = "Sun-3 BUSERR";
        }

        /// <summary>Power-on / hardware reset -- back to zero.</summary>
        public override void Reset() => _reg = 0;

        /// <summary>Current latched bus-error byte. Reading via <see cref="ReadByte"/> auto-clears; this property is a non-clearing observer for tests / diagnostics.</summary>
        public byte Register => _reg;

        /// <summary>Latch a bus-error cause from the bus / MMU. The next FC=3 read at register type 6 returns <paramref name="cause"/> and then auto-clears.</summary>
        /// <param name="cause">Bus-error cause byte (silicon-defined bit pattern).</param>
        public void RaiseBusError(byte cause) => _reg = cause;

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => Type6WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type6WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type6WindowEnd - Type6WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x6;

        /// <inheritdoc/>
        /// <remarks>Reads return the latched cause byte AND auto-clear the register, matching the legacy <c>ReadControlSpace</c> case 0x6 at <c>MachineSun3Memory.cs:2496-2501</c>.</remarks>
        public byte ReadByte(uint address) => ReadByteImpl(peek: false);

        /// <summary>
        /// Debug-safe read for the chip browser: returns the latched cause
        /// byte without clearing it.
        /// </summary>
        /// <param name="address">
        /// Any address in the type 0x6 window; the register answers the same at every one.
        /// </param>
        /// <returns>
        /// The same byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address) => ReadByteImpl(peek: true);

        // One read path for both ReadByte and PeekByte; only the auto-clear
        // is skipped on a peek.
        private byte ReadByteImpl(bool peek)
        {
            byte val = _reg;
            if (!peek)
            {
                _reg = 0;
            }
            return val;
        }

        /// <inheritdoc/>
        /// <remarks>Writes clear the register regardless of <paramref name="value"/>, matching the legacy <c>WriteControlSpace</c> case 0x6 at <c>MachineSun3Memory.cs:2568-2569</c>.</remarks>
        public void WriteByte(uint address, byte value) => _reg = 0;

        // ── Wiring notes ────────────────────────────────────────────────
        //
        //  * Sun3BootTranslator calls RaiseBusError(BUSERR_INVALID/0x80) on
        //    PageFault and RaiseBusError(BUSERR_PROTERR/0x40) on
        //    SupervisorViolation / WriteToReadOnly before returning false
        //    from Translate(). Matches legacy MachineSun3Memory.cs:2236.
        //  * The Sun3Machine unmapped-access handler latches the unmapped
        //    causes (BUSERR_TIMEOUT/0x20 for OBMEM, BUSERR_VMEBUSERR/0x10
        //    for VME) directly before throwing BusErrorException. See
        //    Sun3Machine.cs:866-887.
        //  * Required by Sun-3/60 v3.0.1 PROM POST 0xF4 ("PTE invalid /
        //    protection bus error test") -- the test deliberately probes
        //    invalid / protected PTEs and reads FC=3 type 6 to verify the
        //    cause byte matches what silicon presents.
    }
}
