//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Reads one byte of the Macintosh's memory.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>The byte.</returns>
    public delegate byte GuestByteReader(uint address);

    /// <summary>
    /// Writes one byte of the Macintosh's memory.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="value">The byte.</param>
    public delegate void GuestByteWriter(uint address, byte value);

    /// <summary>
    /// The Macintosh's memory as the host side of the floppy driver sees it: bytes, words and long
    /// words, high byte first as on the 68000.
    /// </summary>
    internal sealed class GuestMemory
    {
        private readonly GuestByteReader _read;
        private readonly GuestByteWriter _write;

        /// <summary>
        /// Creates the view on two byte accessors.
        /// </summary>
        /// <param name="read">Reads a byte.</param>
        /// <param name="write">Writes a byte.</param>
        public GuestMemory(GuestByteReader read, GuestByteWriter write)
        {
            _read = read;
            _write = write;
        }

        /// <summary>
        /// Reads a byte.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns>The byte.</returns>
        public byte Read8(uint address) => _read(address);

        /// <summary>
        /// Reads a word.
        /// </summary>
        /// <param name="address">The address of the high byte.</param>
        /// <returns>The word.</returns>
        public ushort Read16(uint address) => (ushort)((_read(address) << 8) | _read(address + 1));

        /// <summary>
        /// Reads a long word.
        /// </summary>
        /// <param name="address">The address of the highest byte.</param>
        /// <returns>The long word.</returns>
        public uint Read32(uint address) => ((uint)Read16(address) << 16) | Read16(address + 2);

        /// <summary>
        /// Writes a byte.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        public void Write8(uint address, byte value) => _write(address, value);

        /// <summary>
        /// Writes a word.
        /// </summary>
        /// <param name="address">The address of the high byte.</param>
        /// <param name="value">The word.</param>
        public void Write16(uint address, ushort value)
        {
            _write(address, (byte)(value >> 8));
            _write(address + 1, (byte)value);
        }

        /// <summary>
        /// Writes a long word.
        /// </summary>
        /// <param name="address">The address of the highest byte.</param>
        /// <param name="value">The long word.</param>
        public void Write32(uint address, uint value)
        {
            Write16(address, (ushort)(value >> 16));
            Write16(address + 2, (ushort)value);
        }

        /// <summary>
        /// Copies bytes out of the Macintosh's memory.
        /// </summary>
        /// <param name="address">Where they start.</param>
        /// <param name="destination">Gets the bytes; its length says how many.</param>
        public void CopyFrom(uint address, System.Span<byte> destination)
        {
            for (int i = 0; i < destination.Length; i++) destination[i] = _read(address + (uint)i);
        }

        /// <summary>
        /// Copies bytes into the Macintosh's memory.
        /// </summary>
        /// <param name="address">Where they go.</param>
        /// <param name="source">The bytes.</param>
        public void CopyTo(uint address, System.ReadOnlySpan<byte> source)
        {
            for (int i = 0; i < source.Length; i++) _write(address + (uint)i, source[i]);
        }
    }
}
