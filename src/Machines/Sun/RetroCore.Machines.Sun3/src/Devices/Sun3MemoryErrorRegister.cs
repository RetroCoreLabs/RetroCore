//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// Register map of the Sun-3 memory error register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// Offsets match <see cref="Sun3MemoryErrorRegister.OFF_CSR"/> and
    /// <see cref="Sun3MemoryErrorRegister.OFF_VADDR"/>. Offsets 1 to 3 read 0
    /// and have no row.
    /// </remarks>
    public enum Sun3MemoryErrorRegisterMap
    {
        /// <summary>
        /// Offset 0 -- control and status byte.
        /// </summary>
        [System.ComponentModel.Description("CSR -- parity error flags and parity enables; INT_ACTIVE and the lane bits keep their value on writes")]
        [ChipRegisterBits(typeof(Sun3MemoryErrorBits), Access = RegisterAccess.ReadWrite)]
        Csr = 0,

        /// <summary>
        /// Offset 4 -- fault virtual address, byte 0.
        /// </summary>
        [System.ComponentModel.Description("Fault virtual address, bits 31-24. Writing any address byte clears the error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FaultAddress0 = 4,

        /// <summary>
        /// Offset 5 -- fault virtual address, byte 1.
        /// </summary>
        [System.ComponentModel.Description("Fault virtual address, bits 23-16. Writing any address byte clears the error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FaultAddress1 = 5,

        /// <summary>
        /// Offset 6 -- fault virtual address, byte 2.
        /// </summary>
        [System.ComponentModel.Description("Fault virtual address, bits 15-8. Writing any address byte clears the error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FaultAddress2 = 6,

        /// <summary>
        /// Offset 7 -- fault virtual address, byte 3.
        /// </summary>
        [System.ComponentModel.Description("Fault virtual address, bits 7-0. Writing any address byte clears the error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FaultAddress3 = 7,
    }

    /// <summary>
    /// Bits of the Sun-3 memory error CSR, as named by the
    /// <see cref="Sun3MemoryErrorRegister"/> <c>MEMERR_*</c> constants.
    /// </summary>
    /// <remarks>
    /// The bit positions follow the constants, which is what the emulator
    /// does. The prose bit list on <see cref="Sun3MemoryErrorRegister"/> has
    /// PAR_ENABLE and PAR_TEST the other way round.
    /// </remarks>
    [System.Flags]
    public enum Sun3MemoryErrorBits : byte
    {
        /// <summary>
        /// Bit 0 -- parity error in byte lane 3.
        /// </summary>
        [System.ComponentModel.Description("Parity error in byte lane 3 (physical address AND 3 = 3)")]
        Lane3Error = 1 << 0,

        /// <summary>
        /// Bit 1 -- parity error in byte lane 2.
        /// </summary>
        [System.ComponentModel.Description("Parity error in byte lane 2 (physical address AND 3 = 2)")]
        Lane2Error = 1 << 1,

        /// <summary>
        /// Bit 2 -- parity error in byte lane 1.
        /// </summary>
        [System.ComponentModel.Description("Parity error in byte lane 1 (physical address AND 3 = 1)")]
        Lane1Error = 1 << 2,

        /// <summary>
        /// Bit 3 -- parity error in byte lane 0.
        /// </summary>
        [System.ComponentModel.Description("Parity error in byte lane 0 (physical address AND 3 = 0)")]
        Lane0Error = 1 << 3,

        /// <summary>
        /// Bit 4 -- parity checking enabled.
        /// </summary>
        [System.ComponentModel.Description("PAR_ENABLE: parity checking enabled")]
        ParityEnable = 1 << 4,

        /// <summary>
        /// Bit 5 -- parity test mode.
        /// </summary>
        [System.ComponentModel.Description("PAR_TEST: parity test mode -- the next RAM write stores bad parity")]
        ParityTest = 1 << 5,

        /// <summary>
        /// Bit 6 -- parity error interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("ENABLE_INT: a parity error raises the level 7 interrupt")]
        EnableInterrupt = 1 << 6,

        /// <summary>
        /// Bit 7 -- parity error latched.
        /// </summary>
        [System.ComponentModel.Description("INT_ACTIVE: a parity error is latched (read-only; cleared by writing a fault address byte)")]
        InterruptActive = 1 << 7,
    }

    /// <summary>
    /// Sun-3 Memory Error register at OBIO <c>0x080000</c>. The PROM NMI
    /// handler reads this at VA <c>0x0FE08000</c> (OBIO 0x080000) on every
    /// clock NMI to check for parity / bus errors. This minimal stub holds
    /// the 8-bit CSR + the latched fault virtual address (32 bits, exposed
    /// as four byte-addressable cells at offset <c>+0x04..+0x07</c>) so the
    /// PROM's read-back doesn't bus-error.
    /// </summary>
    /// <remarks>
    /// <para>Lifted from <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>
    /// lines 421-433 (the <c>_memErrCSR</c> + <c>_memErrVAddr</c> fields)
    /// and the OBIO mapping at line 233 (<c>OBIO_MEMERR = 0x080000</c>).</para>
    ///
    /// <para>Bit layout (legacy <c>MachineSun3Memory.cs</c> constants):</para>
    /// <list type="bullet">
    ///   <item><description>Bit 7 <c>MEMERR_INT_ACTIVE</c> -- parity error interrupt asserted (read-only sticky -- cleared by writing the CSR with this bit).</description></item>
    ///   <item><description>Bit 6 <c>MEMERR_ENABLE_INT</c> -- enable parity-error interrupts.</description></item>
    ///   <item><description>Bit 5 <c>MEMERR_PAR_ENABLE</c> -- enable parity checking.</description></item>
    ///   <item><description>Bit 4 <c>MEMERR_PAR_TEST</c> -- force parity test mode.</description></item>
    ///   <item><description>Bits 3..0 -- per-byte-lane parity-error indicators (which of the 4 bytes in the 32-bit word faulted).</description></item>
    /// </list>
    ///
    /// <para>For boot-to-POST this stub only needs to satisfy reads: the
    /// register starts at 0 (no parity error pending), reads return 0, writes
    /// silently update the byte. No interrupt is ever raised. Full parity
    /// emulation lands in a follow-up commit alongside RAM-test wiring.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 MEMERR",
        Description = "Sun-3 memory error register (OBIO 0x080000) -- parity error CSR and the fault virtual address",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Memory Error register")]
    [ChipRegisterMap(typeof(Sun3MemoryErrorWideRegister), ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun3MemoryErrorRegister : ChipBase, IMemoryDevice
    {
        /// <summary>OBIO base for the Memory Error register (Sun-3).</summary>
        public const uint OBIO_BASE = 0x0008_0000u;

        /// <summary>Byte offset of the CSR within the register window.</summary>
        public const uint OFF_CSR = 0;

        /// <summary>Byte offset of the latched fault virtual address (big-endian, 4 bytes).</summary>
        public const uint OFF_VADDR = 4;

        /// <summary>Register-window size in bytes (CSR + 4-byte fault address).</summary>
        public const uint SIZE = 8;

        /// <summary>Bit 7 -- parity error interrupt active (read-only sticky; cleared by VAddr write or CSR write bit 7).</summary>
        public const byte MEMERR_INT_ACTIVE = 0x80;

        /// <summary>Bit 6 -- enable parity-error interrupts.</summary>
        public const byte MEMERR_ENABLE_INT = 0x40;

        /// <summary>Bit 5 -- force parity-test mode.</summary>
        public const byte MEMERR_PAR_TEST = 0x20;

        /// <summary>Bit 4 -- enable parity checking.</summary>
        public const byte MEMERR_PAR_ENABLE = 0x10;

        /// <summary>Bits 3..0 -- per-byte-lane parity error mask.</summary>
        public const byte MEMERR_ERR_MASK = 0x0F;

        /// <summary>Read-only bits (preserved across CSR writes): <see cref="MEMERR_INT_ACTIVE"/> | <see cref="MEMERR_ERR_MASK"/>.</summary>
        public const byte MEMERR_RO_BITS = MEMERR_INT_ACTIVE | MEMERR_ERR_MASK;

        private byte _csr;
        private uint _vaddr;
        private ushort _memoryType;
        private bool _parityTestWritten;

        // ── Hot-path gates ───────────────────────────────────────────────
        //
        // Two public fields the Sun3BootTranslator reads on every OBMEM
        // access. Both are false in the 99.99% case (POST 0xF0 is the only
        // PROM stage that arms parity), so the translator's check is a
        // single field load + branch-not-taken with zero further work.
        //
        // Public fields rather than properties so .NET 9's RyuJIT can fold
        // the load into the translator's inlined hot path without going
        // through a get-accessor.
        //
        // - ParityTestArmed: CSR bit 5 (MEMERR_PAR_TEST) is set, so the
        //   next OBMEM RAM write should flip _parityTestWritten = true.
        //   Mirrors the legacy guard at MachineSun3Memory.cs:2384.
        //
        // - ParityCheckArmed: _parityTestWritten && PAR_ENABLE && !INT_ACTIVE
        //   -- the three-condition gate from legacy MachineSun3Memory.cs:2258.
        //   When true, the next OBMEM RAM read latches a parity error.

        /// <summary>Hot-path gate: <c>true</c> when the PROM has set MEMERR_PAR_TEST (bit 5). The Sun3BootTranslator checks this on every OBMEM RAM write; when set, it calls <see cref="NotifyObmemRamWrite"/> to record that a tagged-bad-parity write happened.</summary>
        public bool ParityTestArmed;

        /// <summary>Hot-path gate: <c>true</c> when all three legacy conditions hold -- parity-test write has happened AND parity checking is enabled AND no error is currently latched. The Sun3BootTranslator checks this on every OBMEM RAM read; when set, the next read triggers <see cref="TriggerParityError"/> and latches the fault.</summary>
        public bool ParityCheckArmed;

        /// <summary>
        /// Delegate raised when the parity-error interrupt-active state
        /// transitions. The Sun-3 machine subscribes to forward the new
        /// state to the interrupt aggregator at IPL 7.
        /// </summary>
        /// <param name="asserted">True when the parity-error IRQ line just went high; false when it cleared.</param>
        public delegate void InterruptChangedHandler(bool asserted);

        /// <summary>
        /// Fires when the parity-error interrupt transitions. Verbatim port
        /// of the legacy <c>OnDeviceInterrupt(7, true/false)</c> wiring at
        /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs</c>:
        /// <list type="bullet">
        ///   <item><description>Line 2265 -- asserts on parity-test write detection.</description></item>
        ///   <item><description>Line 2668 -- deasserts on any VAddr write (offset +4..+7).</description></item>
        /// </list>
        /// Edge-triggered: only fires when the asserted state actually changes.
        /// </summary>
        public event InterruptChangedHandler? OnInterruptChanged;

        private bool _intAsserted;

        /// <summary>Construct the register in cold-boot state (CSR = 0, fault VA = 0).</summary>
        public Sun3MemoryErrorRegister()
        {
            Name = "Sun-3 MEMERR";
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _csr = 0;
            _vaddr = 0;
            _parityTestWritten = false;
            // Mirrors legacy MachineSun3Memory.cs:1565-1567 (_memErrCSR / _memErrVAddr cleared).
            // Re-evaluate so a previously-asserted IRQ drops back to deasserted.
            RecomputeGates();
            EvaluateInterrupt();
        }

        /// <summary>Current CSR byte. Test code reads this to verify parity-state without going through the bus.</summary>
        public byte Csr => _csr;

        /// <summary>Latched fault virtual address (only meaningful when bit 7 of <see cref="Csr"/> is set).</summary>
        public uint FaultVAddr => _vaddr;

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => OBIO_BASE;

        /// <inheritdoc/>
        public uint EndAddress => OBIO_BASE + SIZE - 1;

        /// <inheritdoc/>
        public uint Size => SIZE;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= OBIO_BASE && address < OBIO_BASE + SIZE;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - OBIO_BASE;
            return offset switch
            {
                OFF_CSR => _csr,
                OFF_VADDR + 0 => (byte)(_vaddr >> 24),
                OFF_VADDR + 1 => (byte)(_vaddr >> 16),
                OFF_VADDR + 2 => (byte)(_vaddr >> 8),
                OFF_VADDR + 3 => (byte)_vaddr,
                _ => 0,
            };
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - OBIO_BASE;
            if (offset == OFF_CSR)
            {
                // Verbatim port of legacy MachineSun3Memory.cs:2661 --
                //   _memErrCSR = (_memErrCSR & MEMERR_RO_BITS) | (value & ~MEMERR_RO_BITS);
                // Read-only bits (INT_ACTIVE | ERR_MASK) survive software
                // writes; only software-writable bits (ENABLE_INT, PAR_TEST,
                // PAR_ENABLE) take the new value. The ack-on-write-bit-7
                // path documented in legacy line 2375 is NOT what the OBIO
                // CSR write does on Sun-3 -- that was a stale assumption.
                _csr = (byte)((_csr & MEMERR_RO_BITS) | (value & unchecked((byte)~MEMERR_RO_BITS)));
                RecomputeGates();
                EvaluateInterrupt();
                return;
            }
            if (offset >= OFF_VADDR && offset <= OFF_VADDR + 3)
            {
                // C2e.1: writing any VAddr byte unlatches the parity error.
                // Verbatim port of legacy MachineSun3Memory.cs:2663-2669:
                //   _memErrCSR &= ~(MEMERR_INT_ACTIVE | MEMERR_ERR_MASK);
                //   _memErrVAddr = 0;
                //   _parityTestWritten = false;
                //   OnDeviceInterrupt(7, false);
                // The deassert is mandatory: without it the IPL 7 NMI line
                // stays asserted forever after a parity event, and the next
                // instruction-boundary IACK re-takes the same NMI.
                _csr &= unchecked((byte)~(MEMERR_INT_ACTIVE | MEMERR_ERR_MASK));
                _vaddr = 0;
                _parityTestWritten = false;
                RecomputeGates();
                EvaluateInterrupt();
                return;
            }
            // Other offsets are not defined on real silicon -- silently ignore.
        }

        // ── Translator-driven parity injection (called from hot path) ───

        /// <summary>
        /// Called by <see cref="Mmu.Sun3BootTranslator"/> when an OBMEM RAM
        /// write happens while <see cref="ParityTestArmed"/> is set. Records
        /// that the PROM has now written a "bad parity" location so the next
        /// matching read will latch. Mirrors legacy
        /// <c>MachineSun3Memory.cs:2384-2385</c>:
        /// <code>if ((_memErrCSR AND MEMERR_PAR_TEST) != 0) _parityTestWritten = true;</code>
        /// </summary>
        public void NotifyObmemRamWrite()
        {
            if (_parityTestWritten)
                return;
            _parityTestWritten = true;
            RecomputeGates();
        }

        /// <summary>
        /// Called by <see cref="Mmu.Sun3BootTranslator"/> when an OBMEM RAM
        /// read happens while <see cref="ParityCheckArmed"/> is set. Latches
        /// <see cref="MEMERR_INT_ACTIVE"/> plus the per-byte-lane bit derived
        /// from the physical address, saves the virtual address, and asserts
        /// the IPL 7 NMI if <see cref="MEMERR_ENABLE_INT"/> is set. Mirrors
        /// legacy <c>MachineSun3Memory.cs:2261-2266</c>.
        /// </summary>
        /// <param name="virtualAddress">Virtual address the CPU presented for the read; latched into the fault VA register exactly as legacy does (not the post-MMU physical address).</param>
        /// <param name="physicalAddress">Post-MMU physical address; only its low 2 bits are used to compute the per-byte-lane bit (0x08 right-shifted by (pa AND 3)).</param>
        public void TriggerParityError(uint virtualAddress, uint physicalAddress)
        {
            byte laneErr = (byte)(0x08 >> (int)(physicalAddress & 3));
            _csr |= (byte)(MEMERR_INT_ACTIVE | laneErr);
            _vaddr = virtualAddress;
            RecomputeGates();
            EvaluateInterrupt();
        }

        /// <summary>
        /// Recompute <see cref="ParityTestArmed"/> and <see cref="ParityCheckArmed"/>
        /// from the current CSR / <c>_parityTestWritten</c> state. Called from
        /// every state-changing path (Reset, CSR write, VAddr write, parity-test
        /// notification, parity-error trigger) so the hot-path gates are always
        /// in sync without the translator ever having to evaluate the
        /// three-condition expression itself.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RecomputeGates()
        {
            ParityTestArmed = (_csr & MEMERR_PAR_TEST) != 0;
            ParityCheckArmed = _parityTestWritten
                            && (_csr & MEMERR_PAR_ENABLE) != 0
                            && (_csr & MEMERR_INT_ACTIVE) == 0;
        }

        // ── Internal interrupt evaluation ────────────────────────────────

        /// <summary>
        /// Re-evaluate whether the parity-error interrupt line should be
        /// asserted, and fire <see cref="OnInterruptChanged"/> on a genuine
        /// edge. The line goes high when <see cref="MEMERR_INT_ACTIVE"/>
        /// AND <see cref="MEMERR_ENABLE_INT"/> are both set -- matching
        /// legacy <c>MachineSun3Memory.cs:2264</c>
        /// (if ((_memErrCSR AND MEMERR_ENABLE_INT) != 0)) at the assert
        /// site, with the deassert site at line 2668 dropping the line by
        /// clearing INT_ACTIVE.
        /// </summary>
        private void EvaluateInterrupt()
        {
            bool asserted = (_csr & MEMERR_INT_ACTIVE) != 0
                         && (_csr & MEMERR_ENABLE_INT) != 0;
            if (asserted != _intAsserted)
            {
                _intAsserted = asserted;
                OnInterruptChanged?.Invoke(asserted);
            }
        }
    }
}
