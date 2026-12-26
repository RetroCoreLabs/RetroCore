//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Atari.Storage.Stx
{
    /// <summary>
    /// One sector inside a PASTI (<c>.stx</c>) track: its on-disk address field
    /// (track/head/sector/size + CRC), the FDC status the imager recorded, the sector
    /// data, and the optional weak-bit ("fuzzy") mask.
    /// </summary>
    /// <remarks>
    /// The status-flag bits mirror the WD1772 status register, so a faithful read path can
    /// surface the recorded errors (CRC error, record-not-found, deleted-data) exactly as
    /// the protection expects. Bit 7 (fuzzy) and bit 0 (variable bit width) are PASTI
    /// extensions used to reproduce copy protection that a plain sector image cannot.
    /// </remarks>
    public sealed class StxSector
    {
        /// <summary>Status bit 0 — the sector has variable bit width (timing-based protection).</summary>
        public const byte FlagVariableTime = 1 << 0;

        /// <summary>Status bit 3 — CRC error / lost data on this sector (intentional on protected disks).</summary>
        public const byte FlagCrc = 1 << 3;

        /// <summary>Status bit 4 — record not found: the sector has an address field but no data.</summary>
        public const byte FlagRnf = 1 << 4;

        /// <summary>Status bit 5 — deleted-data address mark.</summary>
        public const byte FlagDeleted = 1 << 5;

        /// <summary>Status bit 7 — the sector has weak ("fuzzy") bits that read differently each revolution.</summary>
        public const byte FlagFuzzy = 1 << 7;

        private readonly byte[]? _data;
        private readonly byte[]? _fuzzyMask;
        private byte[]? _timingData;

        /// <summary>
        /// Create a fully-specified sector from its parsed PASTI descriptor.
        /// </summary>
        /// <param name="dataOffset">Offset of the sector data within the track data region.</param>
        /// <param name="bitPosition">Bit position of the address field from the track start.</param>
        /// <param name="readTime">Recorded read time in milliseconds (0 = use the default).</param>
        /// <param name="idTrack">Address-field track number.</param>
        /// <param name="idHead">Address-field head/side.</param>
        /// <param name="idSector">Address-field sector number.</param>
        /// <param name="idSize">Address-field size code (sector size = <c>128 &lt;&lt; (idSize &amp; 3)</c>).</param>
        /// <param name="idCrc">Address-field CRC as recorded in the image.</param>
        /// <param name="fdcStatus">FDC status / flag bits for this sector.</param>
        /// <param name="reserved">Reserved byte (unused, always 0).</param>
        /// <param name="data">Sector data bytes, or <see langword="null"/> for a record-not-found sector.</param>
        /// <param name="fuzzyMask">Weak-bit mask (same length as the data), or <see langword="null"/> when no fuzzy bits.</param>
        public StxSector(
            uint dataOffset, ushort bitPosition, ushort readTime,
            byte idTrack, byte idHead, byte idSector, byte idSize, ushort idCrc,
            byte fdcStatus, byte reserved, byte[]? data, byte[]? fuzzyMask)
        {
            DataOffset = dataOffset;
            BitPosition = bitPosition;
            ReadTime = readTime;
            IdTrack = idTrack;
            IdHead = idHead;
            IdSector = idSector;
            IdSize = idSize;
            IdCrc = idCrc;
            FdcStatus = fdcStatus;
            Reserved = reserved;
            _data = data;
            _fuzzyMask = fuzzyMask;
        }

        /// <summary>
        /// Create a "simple" 512-byte sector with a synthesised address field — the form a
        /// standard formatted track uses when the PASTI track carries no descriptor blocks.
        /// </summary>
        /// <param name="idTrack">Track number for the synthesised address field.</param>
        /// <param name="idHead">Head/side for the synthesised address field.</param>
        /// <param name="idSector">Sector number for the synthesised address field.</param>
        /// <param name="idSize">Size code (2 = 512 bytes).</param>
        /// <param name="data">The 512 sector data bytes.</param>
        /// <returns>A clean, no-error, no-fuzzy sector.</returns>
        public static StxSector CreateSimple(byte idTrack, byte idHead, byte idSector, byte idSize, byte[] data)
        {
            return new StxSector(
                dataOffset: 0, bitPosition: 0, readTime: 0,
                idTrack: idTrack, idHead: idHead, idSector: idSector, idSize: idSize,
                idCrc: 0, fdcStatus: 0, reserved: 0, data: data, fuzzyMask: null);
        }

        /// <summary>Offset of the sector data within the track's data region.</summary>
        public uint DataOffset { get; }

        /// <summary>Bit position of the sector's address field from the start of the track.</summary>
        public ushort BitPosition { get; }

        /// <summary>Recorded read time in milliseconds (0 means use the format default).</summary>
        public ushort ReadTime { get; }

        /// <summary>Address-field track number (may deliberately mismatch the physical track).</summary>
        public byte IdTrack { get; }

        /// <summary>Address-field head/side.</summary>
        public byte IdHead { get; }

        /// <summary>Address-field sector number.</summary>
        public byte IdSector { get; }

        /// <summary>Address-field size code; the data size is <c>128 &lt;&lt; (IdSize &amp; 3)</c>.</summary>
        public byte IdSize { get; }

        /// <summary>Address-field CRC as recorded in the image.</summary>
        public ushort IdCrc { get; }

        /// <summary>FDC status / flag bits recorded for this sector (see the <c>Flag*</c> constants).</summary>
        public byte FdcStatus { get; }

        /// <summary>Reserved descriptor byte (unused, always 0).</summary>
        public byte Reserved { get; }

        /// <summary>The sector data size in bytes, decoded from <see cref="IdSize"/> (128/256/512/1024).</summary>
        public int SectorSize => 128 << (IdSize & 0x03);

        /// <summary><see langword="true"/> when the sector has an address field but no data (record-not-found).</summary>
        public bool IsRecordNotFound => (FdcStatus & FlagRnf) != 0;

        /// <summary><see langword="true"/> when the sector carries an intentional CRC error.</summary>
        public bool HasCrcError => (FdcStatus & FlagCrc) != 0;

        /// <summary><see langword="true"/> when the sector has weak ("fuzzy") bits.</summary>
        public bool HasFuzzyBits => (FdcStatus & FlagFuzzy) != 0 && _fuzzyMask != null;

        /// <summary><see langword="true"/> when the sector uses variable bit width (timing protection).</summary>
        public bool HasVariableTime => (FdcStatus & FlagVariableTime) != 0;

        /// <summary>
        /// The raw sector data, or an empty span for a record-not-found sector. This is the
        /// stored image; <see cref="HasFuzzyBits"/> sectors read differently each revolution
        /// (a read path applies the fuzzy mask — see <see cref="FuzzyMask"/>).
        /// </summary>
        public ReadOnlySpan<byte> Data => _data is null ? ReadOnlySpan<byte>.Empty : _data;

        /// <summary>
        /// The weak-bit mask (same length as <see cref="Data"/>): a 1 bit marks a bit cell
        /// whose value is undefined and may read 0 or 1 on any given revolution. Empty when
        /// the sector has no fuzzy bits.
        /// </summary>
        public ReadOnlySpan<byte> FuzzyMask => _fuzzyMask is null ? ReadOnlySpan<byte>.Empty : _fuzzyMask;

        /// <summary>
        /// The variable-bit-width timing table for this sector (PASTI revision-2 images):
        /// one big-endian 16-bit value per 16 FDC bytes, encoding the read time of each
        /// block (1 unit = 32 FDC cycles @ 8 MHz, plus 28 cycles per block; a standard block
        /// is ~0x7F/0x80). Empty when the sector has no per-sector timing table (a fixed
        /// default table applies on revision-0 images). Currently parsed for fidelity /
        /// diagnostics; a timing-paced read path is a future step.
        /// </summary>
        public ReadOnlySpan<byte> TimingData => _timingData is null ? ReadOnlySpan<byte>.Empty : _timingData;

        /// <summary>Attach the parsed per-sector timing table (set once during image parsing).</summary>
        /// <param name="timing">The timing-table bytes for this sector.</param>
        internal void SetTimingData(byte[] timing) => _timingData = timing;
    }
}
