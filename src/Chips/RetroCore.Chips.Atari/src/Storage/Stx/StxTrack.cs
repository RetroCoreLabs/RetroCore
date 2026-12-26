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
    /// One track inside a PASTI (<c>.stx</c>) image: its physical location, its sectors,
    /// and the optional raw track image (the exact MFM byte stream a Read Track command
    /// would return).
    /// </summary>
    /// <remarks>
    /// A track can hold zero sectors (an empty / unformatted track, or a track that only
    /// carries a raw image), a set of "simple" 512-byte sectors with synthesised address
    /// fields, or a set of fully-described sectors (each with its own address field, data,
    /// fuzzy mask and FDC status). The track image, when present, is what reproduces
    /// protections that read the raw track between/around the normal sectors.
    /// </remarks>
    public sealed class StxTrack
    {
        private readonly StxSector[] _sectors;
        private readonly byte[]? _trackImage;

        /// <summary>
        /// Create a parsed track.
        /// </summary>
        /// <param name="trackNumber">Physical track number (0-based).</param>
        /// <param name="side">Head side (0 or 1).</param>
        /// <param name="mfmSize">Number of MFM bytes in the track (from the track header).</param>
        /// <param name="recordType">Record-type byte (unused by the format, preserved for fidelity).</param>
        /// <param name="sectors">The track's sectors (possibly empty).</param>
        /// <param name="trackImage">The raw track image, or <see langword="null"/> when the track has none.</param>
        public StxTrack(int trackNumber, int side, ushort mfmSize, byte recordType,
            StxSector[] sectors, byte[]? trackImage)
        {
            TrackNumber = trackNumber;
            Side = side;
            MfmSize = mfmSize;
            RecordType = recordType;
            _sectors = sectors ?? Array.Empty<StxSector>();
            _trackImage = trackImage;
        }

        /// <summary>Physical track number (0-based).</summary>
        public int TrackNumber { get; }

        /// <summary>Head side (0 or 1).</summary>
        public int Side { get; }

        /// <summary>Number of MFM bytes in this track (track-header field; bits when the track is "simple").</summary>
        public ushort MfmSize { get; }

        /// <summary>Record-type byte from the track header (unused by the format).</summary>
        public byte RecordType { get; }

        /// <summary>Number of sectors in this track.</summary>
        public int SectorCount => _sectors.Length;

        /// <summary><see langword="true"/> when this track carries a raw track image (Read Track data).</summary>
        public bool HasTrackImage => _trackImage != null;

        /// <summary>
        /// The raw track image — the exact byte stream a Read Track command returns — or an
        /// empty span when the track has none.
        /// </summary>
        public ReadOnlySpan<byte> TrackImage => _trackImage is null ? ReadOnlySpan<byte>.Empty : _trackImage;

        /// <summary>
        /// The sector at the given index within this track block.
        /// </summary>
        /// <param name="index">Zero-based sector index (0..<see cref="SectorCount"/>-1).</param>
        /// <returns>The sector at <paramref name="index"/>.</returns>
        public StxSector this[int index] => _sectors[index];

        /// <summary>
        /// Find the first sector in this track whose address field carries the given sector
        /// number, or <see langword="null"/> when there is none.
        /// </summary>
        /// <param name="idSector">The address-field sector number to match.</param>
        /// <returns>The matching <see cref="StxSector"/>, or <see langword="null"/>.</returns>
        public StxSector? FindSectorById(int idSector)
        {
            for (int i = 0; i < _sectors.Length; i++)
            {
                if (_sectors[i].IdSector == idSector) return _sectors[i];
            }
            return null;
        }
    }
}
