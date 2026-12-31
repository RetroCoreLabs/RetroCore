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
    /// Register map of the Sun-2 bus-error latch for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The 16-bit latch sits at FC=3 byte addresses 0x0C (high byte) and
    /// 0x0D (low byte); the chip's window starts at 0x0C, so the rows are
    /// offsets 0 and 1. A live read of the low byte clears the whole latch,
    /// so the chip browser peeks by default.
    /// </remarks>
    public enum Sun2BusErrRegisterMap
    {
        /// <summary>
        /// High byte of the latch.
        /// </summary>
        [System.ComponentModel.Description("Bus error latch, high byte (FC=3 0x0C) -- reading it does not clear the latch")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        High = 0,

        /// <summary>
        /// Low byte of the latch -- the cause byte.
        /// </summary>
        [System.ComponentModel.Description("Bus error cause, low byte (FC=3 0x0D) -- reading it clears the whole latch")]
        [ChipRegisterBits(typeof(Sun2BusErrBits), Access = RegisterAccess.ReadHasSideEffects)]
        Low = 1,
    }

    /// <summary>
    /// Bus-error cause bits in the low byte of the latch, as named by the
    /// <c>BusErr*</c> constants in the Sun-2 machine (from the legacy
    /// <c>SUN2_BUSERROR</c> flags).
    /// </summary>
    /// <remarks>
    /// Only the two bits the machine names as constants are listed; nothing
    /// in this code names the others.
    /// </remarks>
    [System.Flags]
    public enum Sun2BusErrBits : byte
    {
        /// <summary>
        /// Bit 2 -- bus timeout.
        /// </summary>
        [System.ComponentModel.Description("TIMEOUT: nothing answered at the address")]
        Timeout = 1 << 2,

        /// <summary>
        /// Bit 7 -- the cause bits are valid.
        /// </summary>
        [System.ComponentModel.Description("VALID: the cause bits in this byte are meaningful")]
        Valid = 1 << 7,
    }

    /// <summary>
    /// Sun-2 FC=3 bus-error latch. Captured by hardware on every bus-fault
    /// (timeout, invalid PMEG, write-to-read-only, etc.) and read by the
    /// 68010's exception handler to identify the failure mode. Per the
    /// legacy <c>SunDevices.cs:73-79</c>, reading the low byte
    /// auto-clears the latch.
    ///
    /// <para>Address decoded from <c>SunDevices.cs:258-264</c> in the legacy
    /// emulator (BUSERR = 6 in ((addr right-shifted by 1) AND 7) → byte addresses
    /// 0xC / 0xD inside the FC=3 control space).</para>
    /// </summary>
    [Chip(0,
        Name = "Sun-2 BUSERR",
        Description = "Sun-2 bus error latch (FC=3 0x0C/0x0D) -- cause of the last bus error, cleared by reading the low byte",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 Bus Error register")]
    [ChipRegisterMap(typeof(Sun2BusErrWideRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun2BusErrRegister : ChipBase, IMemoryDevice
    {
        // FC=3 byte addresses for the bus-err register (legacy: (addr>>1)&7 == 6).
        private const uint AddrHi = 0x0C;
        private const uint AddrLo = 0x0D;

        private ushort _value;
        private ushort _memoryType;

        /// <summary>Construct a power-on-cleared bus-error latch.</summary>
        public Sun2BusErrRegister()
        {
            Name = "Sun-2 BUSERR";
        }

        /// <summary>Raw 16-bit latch value. Hardware sets bits on faults; test code can pre-load via this accessor.</summary>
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
        public byte ReadByte(uint address) => ReadByteImpl(address, peek: false);

        /// <summary>
        /// Debug-safe read for the chip browser: returns the latch byte
        /// without clearing the latch.
        /// </summary>
        /// <param name="address">
        /// 0x0C for the high byte, 0x0D for the low byte.
        /// </param>
        /// <returns>
        /// The same byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address) => ReadByteImpl(address, peek: true);

        // One read path for both ReadByte and PeekByte; only the clear after
        // a low-byte read is skipped on a peek.
        private byte ReadByteImpl(uint address, bool peek)
        {
            byte b;
            if (address == AddrHi)
            {
                b = (byte)(_value >> 8);
            }
            else
            {
                b = (byte)(_value & 0xFF);
                // Per legacy SunDevices.cs:73-79 — clear the latch after the
                // low byte is read so the next fault can latch fresh state.
                if (!peek)
                {
                    _value = 0;
                }
            }
            return b;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address == AddrHi) _value = (ushort)((_value & 0x00FF) | (value << 8));
            else _value = (ushort)((_value & 0xFF00) | value);
        }
    }
}
