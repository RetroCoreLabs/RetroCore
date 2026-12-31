//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Amd;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Ethernet
{
    /// <summary>
    /// Raised when the SunLance board IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New host IRQ pin state — true = asserted, false = released.</param>
    public delegate void SunLanceInterruptChanged(bool asserted);

    /// <summary>
    /// Bus-visible byte map of the Sun LANCE window for the Cli chip browser:
    /// the 16-bit RDP at offset 0 and the 16-bit RAP at offset 2, each with
    /// its high byte first (big-endian Sun bus).
    /// </summary>
    /// <remarks>
    /// These four bytes are flat bus ports, so a flat map is right here. The
    /// CSRs behind the RDP are reached indirectly (RAP picks the CSR) and are
    /// described by the indirect map on <see cref="Am7990Lance"/>. A read of
    /// RDP or RAP changes nothing in the chip.
    /// </remarks>
    public enum SunLanceRegister
    {
        /// <summary>
        /// Offset 0 -- RDP high byte.
        /// </summary>
        [System.ComponentModel.Description("RDP high byte -- bits 15-8 of the CSR that RAP selects")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RdpHigh = 0,

        /// <summary>
        /// Offset 1 -- RDP low byte.
        /// </summary>
        [System.ComponentModel.Description("RDP low byte -- bits 7-0 of the CSR that RAP selects; a write here commits the 16-bit CSR write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RdpLow = 1,

        /// <summary>
        /// Offset 2 -- RAP high byte.
        /// </summary>
        [System.ComponentModel.Description("RAP high byte -- register address port, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RapHigh = 2,

        /// <summary>
        /// Offset 3 -- RAP low byte.
        /// </summary>
        [System.ComponentModel.Description("RAP low byte -- the CSR number (0-3) that RDP reaches; a write here commits the 16-bit RAP write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        RapLow = 3,
    }

    /// <summary>
    /// Sun-3/60 (and Sun-4) onboard LANCE Ethernet adapter wrapping the AMD
    /// <see cref="Am7990Lance"/> chip.
    /// </summary>
    /// <remarks>
    /// Mapped at OBIO 0x120000, 4 bytes (RDP at +0, RAP at +2), IPL 3.
    ///
    /// The Sun-3 bus is big-endian: CPU writes MSB to even address, LSB to odd.
    /// The <see cref="Am7990Lance"/> uses little-endian byte latching (even=LSB,
    /// odd=MSB). This wrapper performs big-endian → little-endian conversion by
    /// latching the MSB (even byte) and feeding both bytes to the Am7990 in LE
    /// order when the LSB (odd byte) arrives.
    ///
    /// </remarks>
    [Chip(0,
        Name = "Sun LANCE",
        Description = "Sun-3/Sun-4 onboard LANCE Ethernet — big-endian wrapper around AMD Am7990",
        Manufacturer = "Sun Microsystems",
        PartNumber = "LANCE/OBIO",
        Year = 1986)]
    [ChipRegisterMap(typeof(SunLanceWideRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(CSRAddress), RegisterWidthBytes = 2)]
    public class SunLance : ChipBase, IMemoryDevice, IWakeableDevice, IIndirectRegisterFile
    {
        // ── State ──
        readonly Am7990Lance _lance;
        bool _irqState;

        // Big-endian latch: Sun CPU writes MSB first (even), then LSB (odd).
        // We latch MSB and feed Am7990 in LE order (low then high) when LSB arrives.
        byte _rdpLatchHi;
        bool _rdpLatchValid;
        byte _rapLatchHi;
        bool _rapLatchValid;

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        /// <summary>Raised when the board's host-side IRQ output changes state.</summary>
        public event SunLanceInterruptChanged? OnInterrupt;

        /// <summary>
        /// Construct a Sun LANCE board at the supplied bus address.
        /// </summary>
        /// <param name="startAddress">
        /// First address of the LANCE register window (typically <c>0x120000</c>
        /// on Sun-3/60 OBIO). Defaults to <c>0</c> for tests.
        /// </param>
        /// <param name="length">
        /// Length of the register window in bytes — typically <c>4</c>
        /// (RDP at +0, RAP at +2).
        /// </param>
        /// <param name="name">
        /// Human-readable instance label (e.g., <c>"lance"</c>).
        /// </param>
        public SunLance(uint startAddress = 0, uint length = 4, string name = "Sun LANCE")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _lance = new Am7990Lance(startAddress, length, name);
            _lance.OnLANCEIRQ += OnLanceIrqTransition;
        }

        /// <summary>
        /// The underlying <see cref="Am7990Lance"/> chip — exposed for DMA
        /// wiring (<see cref="Am7990Lance.DmaIn"/> /
        /// <see cref="Am7990Lance.DmaOut"/>) and for testing.
        /// </summary>
        public Am7990Lance Chip => _lance;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Reassign the chip's MMIO window after construction. Mirrors the
        /// equivalent helper on the Sun-3 SI board.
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
        /// Read a byte from the LANCE register space.
        /// </summary>
        /// <remarks>
        /// Sun-3 big-endian: even address returns MSB, odd returns LSB.
        /// Am7990 internally returns: even=LSB, odd=MSB. So Sun even maps to
        /// Am7990 odd (high) and Sun odd maps to Am7990 even (low).
        /// </remarks>
        public byte Read(uint address)
        {
            // Read the full 16-bit value via Am7990 (read even addr gives low byte)
            // We need to return big-endian: even=MSB, odd=LSB
            // Am7990 Read at even addr → low byte, odd addr → high byte
            // So: Sun even → Am7990 odd (high), Sun odd → Am7990 even (low)
            return _lance.Read(SwapLane(address));
        }

        private static uint SwapLane(uint address) => (address & 1) == 0 ? address | 1 : address & ~1u;

        /// <summary>
        /// Write a byte to the LANCE register space.
        /// </summary>
        /// <remarks>
        /// Sun-3 big-endian: even address = MSB (written first by CPU),
        /// odd address = LSB (written second, triggers the 16-bit register
        /// write). We latch the MSB and feed Am7990 in LE order when LSB
        /// arrives.
        /// </remarks>
        public void Write(uint address, byte value)
        {
            int offset = (int)(address - _startAddress);
            bool isRDP = (offset & ~1) == 0; // offsets 0,1 = RDP
            // offsets 2,3 = RAP

            if ((address & 1) == 0)
            {
                // Even address = MSB (big-endian first byte). Latch it.
                if (isRDP)
                {
                    _rdpLatchHi = value;
                    _rdpLatchValid = true;
                }
                else
                {
                    _rapLatchHi = value;
                    _rapLatchValid = true;
                }
            }
            else
            {
                // Odd address = LSB (big-endian second byte). Combine and write LE to Am7990.
                // Am7990 expects: write even (low byte) then odd (high byte).
                byte loByte = value;                  // LSB from Sun
                byte hiByte;

                if (isRDP)
                {
                    hiByte = _rdpLatchValid ? _rdpLatchHi : (byte)0;
                    _rdpLatchValid = false;
                }
                else
                {
                    hiByte = _rapLatchValid ? _rapLatchHi : (byte)0;
                    _rapLatchValid = false;
                }

                // Feed Am7990 in LE order: even addr = low byte, then odd addr = high byte
                uint baseAddr = (uint)(address - _startAddress) & ~1u;
                uint absBase = _startAddress + baseAddr;
                _lance.Write(absBase, loByte);      // even = low byte (triggers latch)
                _lance.Write(absBase | 1, hiByte);  // odd = high byte (triggers write)
            }
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read(address);

        /// <summary>
        /// Reads a byte for a debugger, through the peek of the Am7990.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address) => _lance.PeekByte(SwapLane(address));

        /// <inheritdoc/>
        /// <remarks>
        /// The low byte of <see cref="PeekIndirectRegister16"/>.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// Reads a CSR of the Am7990 without going through its address port.
        /// </summary>
        /// <param name="channel">
        /// Always 0.
        /// </param>
        /// <param name="registerIndex">
        /// The CSR number.
        /// </param>
        /// <returns>
        /// The value of the CSR.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex) => _lance.PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(address, value);

        /// <inheritdoc/>
        public override void Reset()
        {
            _lance.Reset();
            _irqState = false;
            _rdpLatchValid = false;
            _rapLatchValid = false;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            if (!IsEnabled) return;
            _lance.Tick();
        }

        /// <summary>
        /// The chip clocks the call stands for, passed to the Am7990, which sleeps between its
        /// work (<see cref="Am7990Lance.ClocksUntilWork"/>).
        /// </summary>
        /// <param name="tick">
        /// The scheduler's tick.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!IsEnabled) return;
            _lance.Clock(in tick);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _lance.AttachWake(wake, clockHz);

        /// <inheritdoc/>
        public void AttachHostWake(DeviceWake hostWake) => _lance.AttachHostWake(hostWake);

        /// <summary>
        /// The Am7990's answer; a disabled wrapper answers 0, as it may be enabled again with
        /// nothing to wake it.
        /// </summary>
        /// <returns>
        /// The chip clocks to skip.
        /// </returns>
        public long ClocksUntilWork() => IsEnabled ? _lance.ClocksUntilWork() : 0;

        /// <summary>
        /// Handler for the Am7990's interrupt-line transition event. The
        /// Am7990 fires its event on every assert/deassert; we re-query the
        /// chip's IRQ state and only forward state transitions to the host.
        /// </summary>
        void OnLanceIrqTransition()
        {
            bool asserted = _lance.IsInterruptActive;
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
//    Read(uint) / Write(uint, byte) / Reset() / Clock() / InterruptAck()
//    contract. The legacy InterruptAck override (which returned the
//    cached IRQ state) is dropped — the new consumer pattern is for
//    the host IRQ source to track its own acknowledge state.
//
// 2. Tick() forwards to the embedded Am7990's Tick(). The Am7990 has
//    its own internal scheduler-driven Tick() for draining the pcap RX
//    queue and polling the TX ring; the legacy Clock(InterruptInfo)
//    has been replaced by parameterless Tick() per ChipBase contract.
//    The legacy SunLance.Clock simply forwarded to _lance.Clock; this
//    port preserves that 1:1 forwarding semantics.
//
// 3. DMA wiring is unchanged. The host machine sets
//    Chip.DmaIn / Chip.DmaOut on the embedded Am7990; the wrapper
//    does not interpose. This matches the legacy behaviour where the
//    Sun-3 machine wires Am7990 callbacks directly through
//    SunLance.Chip.
//
// 4. The big-endian byte latch (_rdpLatchHi / _rapLatchHi / _*LatchValid)
//    is preserved verbatim from the legacy SunLance. The Am7990 chip
//    itself has its own little-endian latch internally; SunLance sits
//    "on top" of that and presents the CPU's BE byte order to the bus.
//    A single 16-bit register write therefore costs two byte writes
//    on the SunLance surface and two byte writes on the underlying
//    Am7990 — preserved as-is from the legacy emulator.
//
// 5. The address-mirroring path in Am7990 (EF01xx folded down to
//    EF00xx) is invisible here — the SunLance window is only 4 bytes
//    wide, so the offset is always < 0x100. Should the Sun machine
//    ever map a larger window, the underlying Am7990 will continue to
//    do the fold per its legacy contract.
//
// 6. The wrapper does NOT inherit from Am7990Lance (composition, not
//    inheritance), so the Am7990's public surface
//    (DmaIn / DmaOut / OnPacketTransmit / OnLANCEIRQ /
//    IsInterruptActive / EnqueueReceivedPacket / etc.) is reached via
//    the Chip property rather than appearing on SunLance directly.
//    This matches the legacy SunLance shape, which also kept the
//    Am7990 instance as a private field and only re-exposed Chip.
