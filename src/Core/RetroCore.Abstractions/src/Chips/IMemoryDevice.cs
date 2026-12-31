//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Interface for memory-mapped devices
    /// </summary>
    public interface IMemoryDevice : IChip
    {
        /// <summary>First physical address owned by this device (inclusive).</summary>
        uint StartAddress { get; }

        /// <summary>Last physical address owned by this device (inclusive).</summary>
        uint EndAddress { get; }

        /// <summary>Total number of bytes mapped by this device.</summary>
        uint Size { get; }

        /// <summary>
        /// True when <paramref name="address"/> is handled by this device.
        /// </summary>
        /// <remarks>
        /// The bus asks once for each address and remembers the answer. A device whose answer can change while it is
        /// on a bus says so through <see cref="IMovableDevice"/>.
        /// </remarks>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// True when a read or write there is for this device, if it is enabled.
        /// </returns>
        bool IsMappedAddress(uint address);

        /// <summary>Read one byte from the given physical address. May mutate chip state when the address falls on a side-effecting register (e.g., a status register that auto-clears on read).</summary>
        byte ReadByte(uint address);

        /// <summary>
        /// Read one byte WITHOUT mutating chip state. Used by debug tooling
        /// (the Cli <c>chip.read</c> browser, register inspectors, snapshot
        /// dumpers) so peeking at a status register doesn't accidentally
        /// clear it. NEVER called on the normal execution/boot path — only by
        /// debug surfaces — so overriding it cannot change emulation behaviour.
        /// <para>Default implementation forwards to <see cref="ReadByte"/>.
        /// MUST be overridden whenever the real <see cref="ReadByte"/> has ANY
        /// side effect — FIFO advance, flag/interrupt clear, register-pointer
        /// move, time refresh, blocking sleep, etc. Before relying on the
        /// default, check the chip's ReadByte for such effects; if present,
        /// override here to return the same value while skipping every
        /// mutation. A register so affected should also be tagged
        /// <c>RegisterAccess.ReadHasSideEffects</c>.</para>
        /// </summary>
        /// <param name="address">Address to peek.</param>
        byte PeekByte(uint address) => ReadByte(address);

        /// <summary>Write one byte to the given physical address.</summary>
        void WriteByte(uint address, byte value);

        /// <summary>
        /// Reads a 2-byte access in one call.
        /// </summary>
        /// <remarks>
        /// The bus calls this only when the device claims both bytes and no other device or RAM
        /// region takes either of them, so the device can answer the access as the one bus cycle
        /// it is. The default reads the two bytes through <see cref="ReadByte"/>, lowest address
        /// first, which is what the bus did before it had this method; a device whose hardware
        /// does something different for a halfword than for two bytes overrides it.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the high byte.
        /// </param>
        /// <returns>
        /// The 2-byte value.
        /// </returns>
        ushort Read16(uint address, bool bigEndian)
        {
            byte b0 = ReadByte(address);
            byte b1 = ReadByte(address + 1);
            return bigEndian ? (ushort)((b0 << 8) | b1) : (ushort)((b1 << 8) | b0);
        }

        /// <summary>
        /// Reads a 4-byte access in one call.
        /// </summary>
        /// <remarks>
        /// Called on the same terms as <see cref="Read16"/>. The default reads the four bytes
        /// through <see cref="ReadByte"/>, lowest address first.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the most significant byte.
        /// </param>
        /// <returns>
        /// The 4-byte value.
        /// </returns>
        uint Read32(uint address, bool bigEndian)
        {
            uint b0 = ReadByte(address);
            uint b1 = ReadByte(address + 1);
            uint b2 = ReadByte(address + 2);
            uint b3 = ReadByte(address + 3);
            return bigEndian ? (b0 << 24) | (b1 << 16) | (b2 << 8) | b3 : (b3 << 24) | (b2 << 16) | (b1 << 8) | b0;
        }

        /// <summary>
        /// Reads two bytes without changing the chip.
        /// </summary>
        /// <remarks>
        /// For debug tools only, as <see cref="PeekByte"/>. The default puts two peeked bytes together. A chip whose
        /// word read is not simply its bytes in a row overrides it.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the high byte.
        /// </param>
        /// <returns>
        /// The 2-byte value.
        /// </returns>
        ushort Peek16(uint address, bool bigEndian)
        {
            byte b0 = PeekByte(address);
            byte b1 = PeekByte(address + 1);
            return bigEndian ? (ushort)((b0 << 8) | b1) : (ushort)((b1 << 8) | b0);
        }

        /// <summary>
        /// Reads four bytes without changing the chip.
        /// </summary>
        /// <remarks>
        /// For debug tools only, as <see cref="PeekByte"/>. The default is two <see cref="Peek16"/>, so a chip with
        /// 16-bit registers needs to override only that one.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the most significant byte.
        /// </param>
        /// <returns>
        /// The 4-byte value.
        /// </returns>
        uint Peek32(uint address, bool bigEndian)
        {
            uint w0 = Peek16(address, bigEndian);
            uint w1 = Peek16(address + 2, bigEndian);
            return bigEndian ? (w0 << 16) | w1 : (w1 << 16) | w0;
        }

        /// <summary>
        /// Writes a 2-byte access in one call.
        /// </summary>
        /// <remarks>
        /// Called on the same terms as <see cref="Read16"/>. The default writes the two bytes
        /// through <see cref="WriteByte"/>, lowest address first.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The 2-byte value.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the high byte.
        /// </param>
        void Write16(uint address, ushort value, bool bigEndian)
        {
            if (bigEndian)
            {
                WriteByte(address, (byte)(value >> 8));
                WriteByte(address + 1, (byte)value);
            }
            else
            {
                WriteByte(address, (byte)value);
                WriteByte(address + 1, (byte)(value >> 8));
            }
        }

        /// <summary>
        /// Writes a 4-byte access in one call.
        /// </summary>
        /// <remarks>
        /// Called on the same terms as <see cref="Read16"/>. The default writes the four bytes
        /// through <see cref="WriteByte"/>, lowest address first.
        /// </remarks>
        /// <param name="address">
        /// The address of the first byte.
        /// </param>
        /// <param name="value">
        /// The 4-byte value.
        /// </param>
        /// <param name="bigEndian">
        /// True when the byte at <paramref name="address"/> is the most significant byte.
        /// </param>
        void Write32(uint address, uint value, bool bigEndian)
        {
            if (bigEndian)
            {
                WriteByte(address, (byte)(value >> 24));
                WriteByte(address + 1, (byte)(value >> 16));
                WriteByte(address + 2, (byte)(value >> 8));
                WriteByte(address + 3, (byte)value);
            }
            else
            {
                WriteByte(address, (byte)value);
                WriteByte(address + 1, (byte)(value >> 8));
                WriteByte(address + 2, (byte)(value >> 16));
                WriteByte(address + 3, (byte)(value >> 24));
            }
        }

        /// <summary>
        /// Architecture-specific memory type code (16-bit integer).
        /// Used to classify memory types (e.g., Local RAM, MPM, PIOC, etc.).
        /// Default: 0 (unknown/unmapped)
        /// </summary>
        ushort MemoryType { get; set; }
    }
}
