//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// Sun-2 FC=3 diagnostic register — a single byte the boot PROM toggles
    /// during POST as a heartbeat. On real hardware this drives the
    /// front-panel diagnostic LEDs; we model it as a simple latch so PROM
    /// writes don't bus-error.
    ///
    /// <para>Address (A3-A1 = 101 chooses the diagnostic register, Sun-2 Architecture
    /// Manual, pages 4 and 5 → byte addresses
    /// 0xA / 0xB inside the FC=3 control space). Stored as a single
    /// 16-bit register; the high byte is at 0xA, low at 0xB.</para>
    /// </summary>
    [Chip(0,
        Name = "Sun-2 DIAG",
        Description = "Sun-2 diagnostic register (FC=3 0x0A/0x0B) -- drives the front-panel diagnostic LEDs during POST",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 Diagnostic register")]
    [ChipRegisterMap(typeof(Sun2DiagWideRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun2DiagRegister : ChipBase, IMemoryDevice
    {
        // FC=3 byte addresses for the diag register (A3-A1 = 101).
        private const uint AddrHi = 0x0A;
        private const uint AddrLo = 0x0B;

        private ushort _value;
        private ushort _memoryType;

        /// <summary>Construct a power-on-cleared diagnostic register.</summary>
        public Sun2DiagRegister()
        {
            Name = "Sun-2 DIAG";
        }

        /// <summary>Raw 16-bit register value. Test/diagnostic accessor.</summary>
        public ushort Value
        {
            get => _value;
            set => _value = value;
        }

        /// <inheritdoc/>
        public override void Reset() => _value = 0;

        /// <inheritdoc/>
        public uint StartAddress => AddrHi;
        /// <inheritdoc/>
        public uint EndAddress => AddrLo;
        /// <inheritdoc/>
        public uint Size => 2;
        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == AddrHi || address == AddrLo;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (address == AddrHi) return (byte)(_value >> 8);
            return (byte)(_value & 0xFF);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address == AddrHi) _value = (ushort)((_value & 0x00FF) | (value << 8));
            else _value = (ushort)((_value & 0xFF00) | value);
        }
    }
}
