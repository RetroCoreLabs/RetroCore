//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.ThreeCom;

namespace RetroCore.Chips.Sun.Ethernet
{
    /// <summary>
    /// Raised when the Sun-2 Multibus 3C400 Ethernet board's host IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New host IRQ pin state — true = asserted, false = released.</param>
    public delegate void EthernetE3C400InterruptChanged(bool asserted);

    /// <summary>
    /// Sun-2 Multibus Ethernet adapter wrapping the 3Com 3C400 chip.
    /// </summary>
    /// <remarks>
    /// Mapped at MBMEM 0xE0000, 8 KB (0x2000 bytes), IPL 3.
    ///
    /// The 3C400 is a memory-mapped controller — no DMA is involved. The CPU reads
    /// and writes the card's CSR, AROM, ARAM and the three packet buffers (TBUF /
    /// ABUF / BBUF) directly through the mapped window. This wrapper merely forwards
    /// every bus access into the embedded <see cref="E3C400"/> silicon and re-raises
    /// the chip's interrupt line to the host.
    ///
    /// Reference: Emulated.HW/Sun/Ethernet/E3C400/EthernetE3C400.cs.
    /// </remarks>
    [Chip(0,
        Name = "Sun-2 3C400 Ethernet Board",
        Description = "Sun-2 Multibus Ethernet adapter — thin wrapper around the 3Com 3C400 chip, 8 KB MBMEM window, IPL 3",
        Manufacturer = "Sun Microsystems",
        PartNumber = "3C400/MBMEM",
        Year = 1983)]
    [ChipRegisterMap(typeof(E3C400Register), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public class EthernetE3C400 : ChipBase, IMemoryDevice
    {
        // ── State ──
        readonly E3C400 _chip;
        bool _irqState;

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        /// <summary>Raised when the board's host-side IRQ output changes state.</summary>
        public event EthernetE3C400InterruptChanged? OnInterrupt;

        /// <summary>
        /// Construct a Sun-2 3C400 Ethernet board at the supplied bus address.
        /// </summary>
        /// <param name="startAddress">
        /// First address of the card's mapped window (typically <c>0xE0000</c> on
        /// Sun-2 Multibus MBMEM). Defaults to <c>0</c> for tests.
        /// </param>
        /// <param name="length">
        /// Length of the mapped window in bytes — typically <c>0x2000</c> (8 KB —
        /// the full 3C400 card memory).
        /// </param>
        /// <param name="name">
        /// Human-readable instance label (for example <c>"e3c400"</c>).
        /// </param>
        /// <param name="macAddress">
        /// Factory MAC address; the first 6 bytes are programmed into the embedded
        /// 3C400's AROM and used as the ARAM default.
        /// </param>
        public EthernetE3C400(uint startAddress, uint length, string name, byte[] macAddress)
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _chip = new E3C400(macAddress);
            _chip.OnInterrupt += Chip_OnInterrupt;
        }

        /// <summary>
        /// The underlying 3Com 3C400 chip — exposed for direct packet injection
        /// in tests (<see cref="E3C400.ReceivePacket"/>) and for DMA-free packet
        /// transmit wiring (<see cref="E3C400.OnPacketTransmit"/>).
        /// </summary>
        public E3C400 Chip => _chip;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Reassign the board's mapped window after construction. Mirrors the
        /// equivalent helper on the Sun LANCE and Sun OBIE boards.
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
        /// Read a byte from the 3C400 card window.
        /// </summary>
        /// <param name="address">Physical address being read.</param>
        /// <returns>The byte placed on the data bus by the chip at the chip-local offset.</returns>
        public byte Read(uint address)
        {
            return _chip.Read((int)(address - _startAddress));
        }

        /// <summary>
        /// Write a byte to the 3C400 card window.
        /// </summary>
        /// <param name="address">Physical address being written.</param>
        /// <param name="value">Byte value to write into the chip-local offset.</param>
        public void Write(uint address, byte value)
        {
            _chip.Write((int)(address - _startAddress), value);
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        /// <inheritdoc/>
        public override void Reset()
        {
            _chip.Reset();
            _irqState = false;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            // No periodic work needed — 3C400 is event-driven (transmit fires on
            // TBSW set, receive fires on E3C400.ReceivePacket). The wrapper still
            // respects IsEnabled in case future hardware variants gain a periodic
            // poll (housekeeping, link-status sampling).
            if (!IsEnabled) return;
        }

        // ══════════════════════════════════════════════════════════════════
        //  E3C400 interrupt forwarding
        // ══════════════════════════════════════════════════════════════════

        void Chip_OnInterrupt(bool asserted)
        {
            _irqState = asserted;
            OnInterrupt?.Invoke(asserted);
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
// 2. Tick() is a no-op because the 3C400 is purely event-driven:
//    transmit fires on the TBSW edge inside the wrapped E3C400 silicon
//    and receive fires on E3C400.ReceivePacket() called from the host
//    network glue. The legacy Clock(InterruptInfo) was likewise empty.
//    We override Tick() only for symmetry with the other Sun Ethernet
//    boards (SunLance / SunOBIE) and so the board can be registered
//    via MachineBuilder.RegisterScheduledChip() if future hardware
//    variants ever need periodic housekeeping.
//
// 3. The 3C400 has NO DMA — all packet buffers live in the chip's
//    8 KB memory and are read/written by the CPU through the mapped
//    window. There is therefore no separate Path C IMemoryDevice for
//    a DMA buffer (unlike Sun3SIBoard / SunESPBoard). The single
//    8 KB window IS the entire chip surface.
//
// 4. The wrapper forwards Reset() to the chip and also clears its
//    own cached _irqState. The chip's Reset() additionally fires
//    OnInterrupt(false), which propagates through Chip_OnInterrupt
//    to the host via the EthernetE3C400.OnInterrupt event — the
//    edge-only filter is implicit because the chip only re-raises
//    OnInterrupt when its own _irqState actually changes.
//
// 5. The legacy constructor signature (startAddress, length, name,
//    macAddress) is preserved verbatim. The embedded E3C400 silicon
//    is constructed with only the MAC address; its own startAddress /
//    length are left at the defaults (0 / 0x2000) because all bus
//    addressing is done by the wrapper before forwarding to
//    chip-local offsets via Read(int) / Write(int, byte).
//
// 6. The "Chip" property type changed from the legacy
//    E3C400Chip (Emulated.HW namespace) to E3C400 (the renamed
//    silicon in Chips.ThreeCom). All legacy callers that referenced
//    EthernetE3C400.Chip need to update their using-directives, but
//    the property name and shape are preserved.
