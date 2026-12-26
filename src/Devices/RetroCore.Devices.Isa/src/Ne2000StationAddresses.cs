//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Persistence;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The station (MAC) addresses of a machine's NE2000 cards when the ne2000-mac setting is
    /// <c>default</c>: one per card, Novell's prefix 00:00:1B followed by three random bytes,
    /// made once for the machine and kept in its home folder, so every run of that machine has
    /// the same addresses.
    /// </summary>
    /// <remarks>
    /// <para><b>Why random.</b> A real NE2000 has its own address in its PROM, written in the
    /// factory. Ronny's decision of 2026-11-16: the default is Novell's own prefix, 00:00:1B, and
    /// three random bytes, so two machines on one network do not
    /// get the same address, and a second NE2000 in the same machine gets bytes of its own.</para>
    /// <para><b>Where it is kept.</b> The framework keeps the table as non-volatile memory,
    /// the file Nvram/ne2000-mac-ID.bin in the machine's home folder (ID is the machine id), as it keeps the CMOS:
    /// one file per model, written the first time the framework saves non-volatile memory (while
    /// the machine runs, or when it stops). A new table is marked changed
    /// so it is written; a table read back from the file is not.</para>
    /// <para><b>Which card gets which address.</b> Entry 0 goes to the NE2000 in the lowest
    /// numbered slot, entry 1 to the next, and so on, so a card moved to another slot keeps its
    /// address while it stays the first.</para>
    /// </remarks>
    public sealed class Ne2000StationAddresses : IBatteryBackedMemory
    {
        // ── Fields ──

        private readonly byte[] _table = new byte[Entries * AddressBytes];
        private readonly string _nvramId;
        private bool _dirty;

        // ── Constants ──

        /// <summary>
        /// How many addresses the table holds: one per ISA slot of the PC/AT board.
        /// </summary>
        public const int Entries = 8;

        // Novell's three-byte address prefix, 00:00:1B (Ronny's decision of 2026-11-16).
        private static readonly byte[] NovellPrefix = { 0x00, 0x00, 0x1B };

        private const int AddressBytes = 6;

        // ── Delegates ──

        /// <summary>
        /// Called when the table has been read back from the machine's home folder.
        /// </summary>
        public delegate void AddressesLoadedHandler();

        // ── Events ──

        /// <summary>
        /// Raised when the table has been read back from the machine's home folder, so the cards
        /// can take the addresses it holds.
        /// </summary>
        public event AddressesLoadedHandler? Loaded;

        // ── Constructors ──

        /// <summary>
        /// Builds a table of new addresses, each Novell's prefix and three random bytes, every
        /// one different.
        /// </summary>
        /// <param name="nvramId">
        /// The name of the file the framework keeps the table in (without <c>.bin</c>).
        /// </param>
        /// <param name="random">
        /// Where the random bytes come from.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="nvramId"/> or <paramref name="random"/> is null.
        /// </exception>
        public Ne2000StationAddresses(string nvramId, Random random)
        {
            _nvramId = nvramId ?? throw new ArgumentNullException(nameof(nvramId));
            if (random == null) throw new ArgumentNullException(nameof(random));
            Span<byte> tail = stackalloc byte[3];
            for (int i = 0; i < Entries; i++)
            {
                int at = i * AddressBytes;
                do
                {
                    random.NextBytes(tail);
                    _table[at] = NovellPrefix[0];
                    _table[at + 1] = NovellPrefix[1];
                    _table[at + 2] = NovellPrefix[2];
                    _table[at + 3] = tail[0];
                    _table[at + 4] = tail[1];
                    _table[at + 5] = tail[2];
                }
                while (MatchesEarlier(i));
            }
            _dirty = true;
        }

        // ── Properties ──

        /// <inheritdoc/>
        public string NvramId => _nvramId;

        /// <inheritdoc/>
        public int NvramSize => _table.Length;

        /// <inheritdoc/>
        public bool NvramDirty => _dirty;

        // ── Public methods ──

        /// <summary>
        /// Gets one address of the table.
        /// </summary>
        /// <param name="index">
        /// Which NE2000, 0 for the one in the lowest numbered slot.
        /// </param>
        /// <returns>
        /// A new array of the six bytes.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="index"/> is not 0 to <see cref="Entries"/> - 1.
        /// </exception>
        public byte[] Get(int index)
        {
            if (index < 0 || index >= Entries) throw new ArgumentOutOfRangeException(nameof(index));
            byte[] address = new byte[AddressBytes];
            Array.Copy(_table, index * AddressBytes, address, 0, AddressBytes);
            return address;
        }

        /// <summary>
        /// Writes an address as text, six bytes of two hex digits joined by colons.
        /// </summary>
        /// <param name="address">
        /// The six bytes.
        /// </param>
        /// <returns>
        /// For example <c>00:00:1B:3C:9A:07</c>.
        /// </returns>
        public static string Format(byte[] address)
        {
            if (address == null) throw new ArgumentNullException(nameof(address));
            return Convert.ToHexString(address, 0, 1) + ":" + Convert.ToHexString(address, 1, 1) + ":"
                + Convert.ToHexString(address, 2, 1) + ":" + Convert.ToHexString(address, 3, 1) + ":"
                + Convert.ToHexString(address, 4, 1) + ":" + Convert.ToHexString(address, 5, 1);
        }

        /// <inheritdoc/>
        public byte[] GetNvramSnapshot() => (byte[])_table.Clone();

        /// <inheritdoc/>
        /// <remarks>
        /// A file shorter than the table leaves the rest of the new addresses as they are.
        /// </remarks>
        public void LoadNvramSnapshot(ReadOnlySpan<byte> data)
        {
            int count = Math.Min(data.Length, _table.Length);
            data.Slice(0, count).CopyTo(_table);
            Loaded?.Invoke();
        }

        /// <inheritdoc/>
        public void ClearNvramDirty()
        {
            _dirty = false;
        }

        // ── Private methods ──

        // True when entry n has the same address as an earlier entry.
        private bool MatchesEarlier(int n)
        {
            ReadOnlySpan<byte> mine = new ReadOnlySpan<byte>(_table, n * AddressBytes, AddressBytes);
            for (int i = 0; i < n; i++)
            {
                if (mine.SequenceEqual(new ReadOnlySpan<byte>(_table, i * AddressBytes, AddressBytes)))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
