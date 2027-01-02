//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.NorskData.OBCON;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// The two-byte ACCP status word at <c>0x00660000</c> (high) /
    /// <c>0x00660001</c> (low).
    /// </summary>
    /// <remarks>
    /// <para>
    /// This replaces the static stub overrides that used to serve these two bytes.
    /// It has to be live rather than fixed because <b>bit 2 of the low byte is the
    /// OCTObus receive-available flag</b>, and that now tracks the real
    /// <see cref="NDOBCON"/> FIFO: a stub returning a constant would either claim a
    /// frame is always waiting (so the guest reads an empty FIFO) or never (so an
    /// auto-reply is never collected).
    /// </para>
    /// <para>
    /// Every other bit is a fixed handshake level composed by the machine — see
    /// <see cref="AccpTransactionStatus"/> and <see cref="AccpHandshakeStatus"/> for
    /// which bits must be high, which must stay low, and why.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "ACCP-STATUS-66",
        Description = "ACCP status word at 0x660000 — six firmware spin loops read these two bytes",
        Manufacturer = "Norsk Data",
        PartNumber = "ND-324716",
        Year = 1986)]
    [ChipRegisterMap(typeof(AccpStatusRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class AccpStatusPort : IMemoryDevice
    {
        private readonly NDOBCON _obcon;
        private readonly byte _highBits;
        private readonly byte _lowBits;
        private readonly uint _start;
        private ushort _memoryType;

        /// <summary>Creates the status port.</summary>
        /// <param name="obcon">Controller whose receive FIFO drives the receive-available bit.</param>
        /// <param name="address">Address of the high byte (the ACCP uses 0x00660000).</param>
        /// <param name="highBits">Fixed bits for the high byte.</param>
        /// <param name="lowBits">Fixed bits for the low byte, excluding receive-available.</param>
        public AccpStatusPort(NDOBCON obcon, uint address, AccpTransactionStatus highBits, AccpHandshakeStatus lowBits)
        {
            _obcon = obcon;
            _start = address;
            _highBits = (byte)highBits;
            _lowBits = (byte)lowBits;
        }

        /// <summary>Gets the display name.</summary>
        public string Name => "ACCP-STATUS-66";

        /// <summary>Gets the chip-type tag used by diagnostics.</summary>
        public string ChipType => "AccpStatusPort";

        /// <summary>Gets or sets whether the port answers.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>No state to reset — the value is computed on every read.</summary>
        public void Reset() { }

        /// <summary>Gets the first address of the status word.</summary>
        public uint StartAddress => _start;

        /// <summary>Gets the last address of the status word.</summary>
        public uint EndAddress => _start + 1;

        /// <summary>Gets the size in bytes (always 2).</summary>
        public uint Size => 2;

        /// <summary>Determines whether <paramref name="address"/> is one of the two status bytes.</summary>
        /// <param name="address">Bus address to test.</param>
        /// <returns><see langword="true"/> when the address is in range.</returns>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _start + 1;

        /// <summary>Gets or sets the memory-type tag.</summary>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Live contributor to the HIGH status byte, OR-ed into the fixed bits on every read.
        /// Defaults to <see cref="AccpNoStatusBits.Instance"/>, which contributes nothing - so a
        /// card with no ND-5000 attached reads exactly as it always did.
        /// <para>
        /// This exists for bit 0, "control-store operation OK". That bit must be EARNED by a real
        /// ND-5000 accepting a microword; holding it high in a stub would make the microprogram
        /// selftests print success for hardware that is not there. See
        /// <see cref="Nd5000ControlStoreLink"/>, which supplies it.
        /// </para>
        /// </summary>
        public IAccpStatusBitSource LiveHighBits { get; set; } = AccpNoStatusBits.Instance;

        /// <summary>Reads a status byte, composing the live receive-available bit into the low one.</summary>
        /// <param name="address">Bus address of the byte.</param>
        /// <returns>The composed status byte.</returns>
        public byte ReadByte(uint address)
        {
            if (address == _start) return (byte)(_highBits | LiveHighBits.HighBits);

            byte value = _lowBits;
            if (_obcon.ReceiveAvailable) value |= (byte)AccpHandshakeStatus.OctobusRxAvailable;
            return value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public byte PeekByte(uint address) => ReadByte(address);

        /// <summary>Status is read-only; writes are discarded.</summary>
        /// <param name="address">Ignored.</param>
        /// <param name="value">Ignored.</param>
        public void WriteByte(uint address, byte value) { }
    }
}
