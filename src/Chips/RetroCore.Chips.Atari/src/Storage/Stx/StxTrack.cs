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
    /// One side of one track of a Pasti (<c>.stx</c>) image: its sectors and, when the image has it, all that the
    /// disk controller's Read Track command gives.
    /// </summary>
    /// <remarks>
    /// J.-L. Guérin, "Pasti File Documentation" V0.5, section 2.2.
    /// </remarks>
    public sealed class StxTrack
    {
        private readonly StxSector[] _sectors;
        private readonly byte[]? _trackImage;

        /// <summary>
        /// Makes a track.
        /// </summary>
        /// <param name="trackNumber">Track, 0 to 127.</param>
        /// <param name="side">Side, 0 or 1.</param>
        /// <param name="mfmSize">The length field of the track descriptor.</param>
        /// <param name="recordType">The type field of the track descriptor.</param>
        /// <param name="sectors">The sectors in the order of the file.</param>
        /// <param name="trackImage">The bytes of a Read Track command, or null when the file has none.</param>
        public StxTrack(int trackNumber, int side, ushort mfmSize, byte recordType, StxSector[] sectors, byte[]? trackImage)
        {
            ArgumentNullException.ThrowIfNull(sectors);
            TrackNumber = trackNumber;
            Side = side;
            MfmSize = mfmSize;
            RecordType = recordType;
            _sectors = sectors;
            _trackImage = trackImage;
        }

        /// <summary>The track the head stands on, 0 to 127.</summary>
        public int TrackNumber { get; }

        /// <summary>The side, 0 or 1.</summary>
        public int Side { get; }

        /// <summary>
        /// The length field of the track descriptor, usually about 6250 bytes. The length of
        /// <see cref="TrackImage"/> may differ, and counts for Read Track (section 2.2.4.1.2).
        /// </summary>
        public ushort MfmSize { get; }

        /// <summary>
        /// The type field of the track descriptor. Guérin calls it unused; Putnik gives 0 for a track image read
        /// by a WD1772 and CCh for one read by the Discovery Cartridge.
        /// </summary>
        public byte RecordType { get; }

        /// <summary>Number of sectors; 0 for a track that is empty or not formatted.</summary>
        public int SectorCount => _sectors.Length;

        /// <summary>The file has the bytes of a Read Track command for this track.</summary>
        public bool HasTrackImage => _trackImage != null;

        /// <summary>
        /// What Read Track gives from one index pulse to the next, without the header in front of it in the file.
        /// Empty when the file has none.
        /// </summary>
        public ReadOnlySpan<byte> TrackImage => _trackImage;

        /// <summary>A sector by its place in the file.</summary>
        /// <param name="index">0 to <see cref="SectorCount"/> - 1.</param>
        /// <returns>The sector.</returns>
        public StxSector this[int index] => _sectors[index];

        /// <summary>
        /// Finds a sector by the number in its address field.
        /// </summary>
        /// <param name="idSector">The sector number.</param>
        /// <returns>The first one in the file with this number, or null. A track may have several.</returns>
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
