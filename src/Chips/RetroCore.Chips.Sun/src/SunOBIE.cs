//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Intel;

namespace RetroCore.Chips.Sun.Ethernet
{
    /// <summary>
    /// Raised when the Sun OBIE board's host IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New host IRQ pin state — true = asserted, false = released.</param>
    public delegate void SunOBIEInterruptChanged(bool asserted);

    /// <summary>
    /// Sun Onboard Intel Ethernet (OBIE) board — wraps the Intel 82586 chip.
    /// </summary>
    /// <remarks>
    /// Single 16-bit CSR register at the mapped address. The i82586 does all DMA directly
    /// to system memory (24-bit addresses). The OBIE provides RESET, CA (Channel Attention)
    /// and interrupt gating.
    ///
    /// CSR bits (16-bit big-endian):
    ///
    /// Bit 15 NORESET — 0 = hold chip in reset, 1 = normal (inverted to RESET signal).
    /// Bit 14 NOLOOP  — 0 = loopback, 1 = normal (inverted to LOOP signal).
    /// Bit 13 CA      — Channel Attention pulse to the i82586 (auto-clears).
    /// Bit 12 IE      — Interrupt Enable.
    /// Bit 9  BUSERR  — Bus error (read-only).
    /// Bit 8  INTR    — Interrupt pending from the i82586 (read-only).
    ///
    /// Sun-3 Carrera: OBIO 0x0C0000, IPL 3.
    /// Sun-2 Multibus: MBMEM 0x88000, IPL 3.
    ///
    /// </remarks>
    [Chip(0,
        Name = "Sun OBIE Board",
        Description = "Sun Onboard Intel Ethernet (OBIE) — single 16-bit CSR wrapping the Intel 82586 with RESET / CA / IE gating",
        Manufacturer = "Sun Microsystems",
        PartNumber = "OBIE",
        Year = 1985)]
    [ChipRegisterMap(typeof(SunOBIERegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public class SunOBIE : ChipBase, IMemoryDevice
    {
        // ── CSR bits ──
        const ushort CSR_NORESET = 0x8000;
        const ushort CSR_NOLOOP = 0x4000;
        const ushort CSR_CA = 0x2000;
        const ushort CSR_IE = 0x1000;
        const ushort CSR_BUSERR = 0x0200;
        const ushort CSR_INTR = 0x0100;
        const ushort CSR_RO_MASK = 0x0F00; // read-only bits

        // ── State ──
        readonly Intel82586 _chip;
        ushort _csr;
        bool _irqState;
        bool _chipIntr; // i82586 interrupt state

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        /// <summary>Raised when the board's host-side IRQ output changes state.</summary>
        public event SunOBIEInterruptChanged? OnInterrupt;

        /// <summary>
        /// Construct a Sun OBIE board at the supplied bus address.
        /// </summary>
        /// <param name="startAddress">
        /// First address of the OBIE CSR window (typically <c>0x0C0000</c> on Sun-3 Carrera OBIO
        /// or <c>0x88000</c> on Sun-2 Multibus MBMEM). Defaults to <c>0</c> for tests.
        /// </param>
        /// <param name="length">
        /// Length of the CSR window in bytes — typically <c>2</c> (one 16-bit register).
        /// </param>
        /// <param name="name">
        /// Human-readable instance label (for example <c>"obie"</c>).
        /// </param>
        public SunOBIE(uint startAddress = 0, uint length = 2, string name = "Sun OBIE")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _chip = new Intel82586();
            _chip.OnInterrupt += Chip_OnInterrupt;
            _csr = CSR_NOLOOP; // after reset: only NOLOOP preserved
        }

        /// <summary>
        /// The underlying Intel 82586 chip — exposed for DMA wiring
        /// (<see cref="Intel82586.DmaRead"/> / <see cref="Intel82586.DmaWrite"/>)
        /// and for testing.
        /// </summary>
        public Intel82586 Chip => _chip;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Reassign the board's CSR window after construction. Mirrors the equivalent helper
        /// on the Sun LANCE and Sun-3 SI boards.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <summary>
        /// Read a byte from the OBIE CSR register space.
        /// </summary>
        /// <remarks>
        /// Sun bus is big-endian: even offset returns the CSR MSB, odd offset returns the LSB.
        /// </remarks>
        /// <param name="address">Physical address being read.</param>
        /// <returns>The byte at <paramref name="address"/>, or <c>0xFF</c> outside the CSR.</returns>
        public byte Read(uint address)
        {
            uint offset = address - _startAddress;
            if (offset == 0) return (byte)(_csr >> 8);
            if (offset == 1) return (byte)(_csr & 0xFF);
            return 0xFF;
        }

        /// <summary>
        /// Write a byte to the OBIE CSR register space.
        /// </summary>
        /// <param name="address">Physical address being written.</param>
        /// <param name="value">Byte value to write.</param>
        public void Write(uint address, byte value)
        {
            uint offset = address - _startAddress;
            ushort oldCsr = _csr;
            ushort newCsr;

            if (offset == 0)
                newCsr = (ushort)((value << 8) | (_csr & 0xFF));
            else if (offset == 1)
                newCsr = (ushort)((_csr & 0xFF00) | value);
            else
                return;

            // Read-only bits preserved from old value
            _csr = (ushort)((newCsr & ~CSR_RO_MASK) | (oldCsr & CSR_RO_MASK));

            // NORESET signal (inverted): bit set = chip NOT in reset
            bool wasReset = (oldCsr & CSR_NORESET) == 0;
            bool isReset = (_csr & CSR_NORESET) == 0;
            if (isReset && !wasReset)
                _chip.SignalReset(true);
            else if (!isReset && wasReset)
                _chip.SignalReset(false);

            // CA pulse: if CA bit transitions to set
            if ((_csr & CSR_CA) != 0 && (oldCsr & CSR_CA) == 0)
            {
                _chip.SignalCA();
                // CA is a pulse — clear it after processing
                _csr &= unchecked((ushort)~CSR_CA);
            }

            EvaluateInterrupt();
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        /// <inheritdoc/>
        public override void Reset()
        {
            _csr = CSR_NOLOOP; // only NOLOOP preserved after reset
            _chipIntr = false;
            _irqState = false;
            _chip.Reset();
            OnInterrupt?.Invoke(false);
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            // i82586 is event-driven; no periodic work needed.
            // The wrapper still respects IsEnabled in case future hardware variants
            // gain a periodic poll (housekeeping, link-status sampling).
            if (!IsEnabled) return;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Intel82586 interrupt forwarding
        // ══════════════════════════════════════════════════════════════════

        void Chip_OnInterrupt(bool asserted)
        {
            _chipIntr = asserted;
            if (asserted)
                _csr |= CSR_INTR;
            else
                _csr &= unchecked((ushort)~CSR_INTR);
            EvaluateInterrupt();
        }

        void EvaluateInterrupt()
        {
            bool asserted = (_csr & CSR_IE) != 0 && (_csr & CSR_INTR) != 0;
            if (asserted != _irqState)
            {
                _irqState = asserted;
                OnInterrupt?.Invoke(asserted);
            }
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limitations / legacy preservation notes
// ─────────────────────────────────────────────────────────────────────────
//
// 1. Inherits ChipBase + IMemoryDevice — the legacy base class
//    IOMemoryBase from Emulated.HW.Memory has no NuGet equivalent and
//    the new ChipBase + IMemoryDevice surface fully replaces its
//    Read(uint) / Write(uint, byte) / Reset() / Clock(InterruptInfo) /
//    InterruptAck() contract. The legacy InterruptAck override (which
//    returned the cached IRQ state) is dropped — the new consumer
//    pattern is for the host IRQ source to track its own acknowledge
//    state. OnInterrupt is the only host-side signal.
//
// 2. Tick() is a no-op because the Intel 82586 is purely event-driven:
//    SignalCA() processes one SCB command and ProcessCommandList runs
//    to completion before returning. The legacy Clock(InterruptInfo)
//    was likewise empty. We register the board with the scheduler only
//    for future symmetry with other Sun boards — the underlying chip
//    does no time-based work.
//
// 3. DMA wiring is unchanged. The host machine sets Chip.DmaRead /
//    Chip.DmaWrite on the embedded Intel 82586; the wrapper does not
//    interpose. This matches the legacy behaviour where the Sun-3
//    machine wires i82586 callbacks directly through SunOBIE.Chip.
//    No on-board DMA buffer to expose as a separate IMemoryDevice —
//    the i82586 reads/writes system RAM directly via 24-bit addresses.
//
// 4. The CSR bits (CSR_NORESET, CSR_NOLOOP, CSR_CA, CSR_IE, CSR_BUSERR,
//    CSR_INTR) and the read-only mask (CSR_RO_MASK = 0x0F00) are
//    preserved verbatim from the legacy file. The bit assignments and
//    the inverted-sense semantics of NORESET / NOLOOP come from the
//    Sun OBIE board documentation. The CA pulse auto-clear behaviour is preserved as-is.
//
// 5. There is only ONE 16-bit CSR window. No secondary IMemoryDevice
//    is needed (unlike Sun3SIBoard which has 34 bytes of mixed register
//    surface or SunESPBoard which has a separate DMA gate array). The
//    Intel82586's own minimal 2-byte command-strobe window
//    (IMemoryDevice on the embedded chip) is intentionally NOT
//    re-exposed — the OBIE is the canonical bridge for CA / RESET
//    signalling and the chip's own window is internal scaffolding.
//
// 6. The Intel82586 ctor takes (startAddress, length, name) defaults;
//    SunOBIE constructs the chip with parameterless defaults so the
//    chip's IMemoryDevice window stays at 0 and only the OBIE's CSR
//    window is mapped on the bus. Future work that wants the chip's
//    minimal direct window mapped at a separate base address would
//    add a property exposing it, in the same Path C style as
//    SunESPBoard.DmaRegisters.
