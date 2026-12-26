//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// A whole GCR disk: the set of <see cref="GcrTrack"/>s built from a <c>.d64</c> image, plus
    /// the read-head's current track position. This is the media the LLE 1571 drive's read head
    /// rotates over. Only the 1541-format side (tracks 1..35, single density-zone map) is built —
    /// that is the side the genuine 1571 ROM reads as a 1541, and the side the C128 GCR boot uses;
    /// the MFM side (CP/M) is the WD1770's job in a later phase.
    /// </summary>
    /// <remarks>
    /// <para><b>Per-sector framing</b> matches VICE <c>gcr.c:gcr_convert_sector_to_GCR()</c>:
    /// SYNC(5×$FF) + header(10 GCR) + header-gap + SYNC(5×$FF) + data(325 GCR) + tail-gap.
    /// The header GCR encodes <c>{$08, hdr-checksum, sector, track}</c> then
    /// <c>{id2, id1, $0F, $0F}</c>; the data GCR encodes <c>{$07, data[0..255], data-checksum,
    /// $00, $00}</c> as 65 four-byte groups.</para>
    ///
    /// <para>Track 1 is index 0 in <see cref="_tracks"/>; the head's current track is 1-based to
    /// match the drive's physical track numbering.</para>
    /// </remarks>
    public sealed class GcrDisk
    {
        // GCR tracks, index = (track - 1). Single-sided 1541 layout (tracks 1..MaxTracks).
        private readonly GcrTrack[] _tracks;
        private readonly int _trackCount;

        // The head's current 1-based track (1..MaxTracks). The stepper moves this.
        private int _currentTrack;

        // The head's position in HALF-TRACKS (0 = track 1, 2 = track 2, …). The 1541/1571 stepper
        // moves one half-track per coil-phase change, and it takes TWO half-steps to cross one full
        // track — so a single half-step must NOT round to a track move on its own. We accumulate
        // half-steps here and derive _currentTrack from it; data lives only on the full (even) tracks.
        private int _headHalfTrack;

        /// <summary>Construct a GCR disk from its already-built per-track streams (track 1 = index 0).</summary>
        /// <param name="tracks">The GCR tracks in physical order.</param>
        /// <exception cref="ArgumentNullException"><paramref name="tracks"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="tracks"/> is empty.</exception>
        public GcrDisk(GcrTrack[] tracks)
        {
            _tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
            if (_tracks.Length == 0)
            {
                throw new ArgumentException("a GCR disk must have at least one track", nameof(tracks));
            }
            _trackCount = _tracks.Length;
            _currentTrack = 1;
            _headHalfTrack = 0;   // track 1
        }

        /// <summary>Number of GCR tracks built (typically 35 or 40 for a 1541-format disk).</summary>
        public int TrackCount => _trackCount;

        /// <summary>The head's current 1-based track number.</summary>
        public int CurrentTrack => _currentTrack;

        /// <summary>The <see cref="GcrTrack"/> the head is currently over.</summary>
        public GcrTrack CurrentTrackData => _tracks[_currentTrack - 1];

        /// <summary>Get a track by 1-based number (1..<see cref="TrackCount"/>).</summary>
        /// <param name="track">1-based track number.</param>
        /// <returns>The GCR track.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="track"/> is out of range.</exception>
        public GcrTrack GetTrack(int track)
        {
            if (track < 1 || track > _trackCount)
            {
                throw new ArgumentOutOfRangeException(nameof(track), track, "track outside disk geometry");
            }
            return _tracks[track - 1];
        }

        /// <summary>
        /// Move the head <paramref name="halfTracks"/> half-tracks (signed: + = toward the
        /// centre / higher track numbers, − = toward the rim). The 1571 stepper moves in
        /// half-track increments; this drive models full tracks only, so half-track moves round
        /// to the nearest full track and the head clamps at the disk's track limits.
        /// </summary>
        /// <param name="halfTracks">Signed half-track delta.</param>
        public void StepHalfTracks(int halfTracks)
        {
            // ACCUMULATE half-steps — the head moves one half-track per coil-phase change, and the
            // genuine 1571 ROM seeks by issuing one half-step at a time. The previous version did
            // `_currentTrack + halfTracks / 2`, which for a single half-step (±1) truncated to 0 and
            // NEVER moved the head no matter how many single half-steps the ROM issued — so a seek of
            // 17 tracks (34 half-steps) left the head where it started. Tracking a half-track position
            // and deriving the full track from it fixes that: two half-steps cross one full track.
            _headHalfTrack += halfTracks;

            // Clamp to the physical limits: half-track 0 = track 1 (the rim stop), the inner limit is
            // the last built track. The 1541 head physically stops at track 1 (the "bump" position).
            int maxHalf = (_trackCount - 1) * 2;
            if (_headHalfTrack < 0)
            {
                _headHalfTrack = 0;
            }
            else if (_headHalfTrack > maxHalf)
            {
                _headHalfTrack = maxHalf;
            }

            // Data lives only on the full (even half-track) positions; an odd half-track sits between
            // two tracks. We model full tracks, so map the half-track to its nearest full track.
            int newTrack = (_headHalfTrack >> 1) + 1;
            if (newTrack != _currentTrack)
            {
                _currentTrack = newTrack;
                _tracks[_currentTrack - 1].ResetHead();
            }
        }

        /// <summary>
        /// Seek the head directly to a 1-based track (used by tests and the deterministic decode
        /// path). Resets that track's head to the start.
        /// </summary>
        /// <param name="track">Destination 1-based track number.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="track"/> is out of range.</exception>
        public void SeekTrack(int track)
        {
            if (track < 1 || track > _trackCount)
            {
                throw new ArgumentOutOfRangeException(nameof(track), track, "track outside disk geometry");
            }
            _currentTrack = track;
            _headHalfTrack = (track - 1) * 2;   // keep the half-track accumulator in sync
            _tracks[_currentTrack - 1].ResetHead();
        }

        /// <summary>
        /// Build a single track's raw GCR bitstream from a track's worth of raw sectors. Each
        /// sector is laid down as SYNC + header + gap + SYNC + data + gap, in physical sector
        /// order. The disk-ID bytes go into every sector's header.
        /// </summary>
        /// <param name="track">1-based physical track number (stamped into each header).</param>
        /// <param name="sectorCount">Number of sectors on this track.</param>
        /// <param name="rawSectors">
        /// The raw sector bytes: <c>rawSectors[s*256 .. s*256+255]</c> is sector <c>s</c>'s
        /// 256-byte content (including its 2-byte T/S link).
        /// </param>
        /// <param name="id1">Disk ID byte 1.</param>
        /// <param name="id2">Disk ID byte 2.</param>
        /// <returns>The track's complete raw GCR byte array.</returns>
        public static byte[] BuildTrack(int track, int sectorCount, ReadOnlySpan<byte> rawSectors, byte id1, byte id2)
        {
            // Bytes per sector frame: SYNC + 10 (header) + gap + SYNC + 325 (data) + tail gap.
            const int HeaderGcrBytes = 10;   // 2 four-byte groups → 2×5
            const int DataGcrBytes = 325;    // 65 four-byte groups → 65×5
            int perSector = GcrTrack.SyncBytes + HeaderGcrBytes + GcrTrack.HeaderGap
                          + GcrTrack.SyncBytes + DataGcrBytes + GcrTrack.TailGap;

            byte[] trackBytes = new byte[perSector * sectorCount];

            Span<byte> hdr = stackalloc byte[4];
            Span<byte> grp = stackalloc byte[5];
            Span<byte> dataBuf = stackalloc byte[260]; // $07 + 256 + checksum + 2×$00 = 260 (65 groups)

            int p = 0;
            for (int s = 0; s < sectorCount; s++)
            {
                ReadOnlySpan<byte> sectorData = rawSectors.Slice(s * 256, 256);

                // ── SYNC before header ──
                for (int i = 0; i < GcrTrack.SyncBytes; i++)
                {
                    trackBytes[p++] = 0xFF;
                }

                // ── Header block: GCR({$08, checksum, sector, track}) then GCR({id2, id1, $0F, $0F}) ──
                byte sector = (byte)s;
                byte trk = (byte)track;
                hdr[0] = 0x08;
                hdr[1] = GcrCodec.HeaderChecksum(sector, trk, id1, id2);
                hdr[2] = sector;
                hdr[3] = trk;
                GcrCodec.Encode4Bytes(hdr, grp);
                for (int j = 0; j < 5; j++)
                {
                    trackBytes[p++] = grp[j];
                }
                hdr[0] = id2;
                hdr[1] = id1;
                hdr[2] = 0x0F;
                hdr[3] = 0x0F;
                GcrCodec.Encode4Bytes(hdr, grp);
                for (int j = 0; j < 5; j++)
                {
                    trackBytes[p++] = grp[j];
                }

                // ── Header gap ($55 fill) ──
                for (int i = 0; i < GcrTrack.HeaderGap; i++)
                {
                    trackBytes[p++] = 0x55;
                }

                // ── SYNC before data ──
                for (int i = 0; i < GcrTrack.SyncBytes; i++)
                {
                    trackBytes[p++] = 0xFF;
                }

                // ── Data block: {$07, data[0..255], checksum, $00, $00} → 65 GCR groups ──
                dataBuf[0] = 0x07;
                for (int i = 0; i < 256; i++)
                {
                    dataBuf[1 + i] = sectorData[i];
                }
                dataBuf[257] = GcrCodec.DataChecksum(sectorData);
                dataBuf[258] = 0x00;
                dataBuf[259] = 0x00;
                for (int g = 0; g < 65; g++)
                {
                    GcrCodec.Encode4Bytes(dataBuf.Slice(g * 4, 4), grp);
                    for (int j = 0; j < 5; j++)
                    {
                        trackBytes[p++] = grp[j];
                    }
                }

                // ── Inter-sector tail gap ($55 fill) ──
                for (int i = 0; i < GcrTrack.TailGap; i++)
                {
                    trackBytes[p++] = 0x55;
                }
            }

            return trackBytes;
        }

        /// <summary>
        /// Build a complete GCR disk from a CBM <c>.d64</c> image. Tracks 1..35 (or 1..40) are
        /// converted; the double-sided <c>.d71</c> upper side is ignored (the 1571 reads it as a
        /// 1541 here).
        /// </summary>
        /// <param name="image">The parsed CBM disk image.</param>
        /// <returns>A <see cref="GcrDisk"/> with one <see cref="GcrTrack"/> per track.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="image"/> is null.</exception>
        public static GcrDisk FromCbmImage(CbmDiskImage image)
        {
            if (image == null)
            {
                throw new ArgumentNullException(nameof(image));
            }

            // Single-sided 1541-format extent: 35 normally, 40 for an extended image.
            int maxTrack = image.TrackCount >= 40 && image.TrackCount != 70 ? 40 : 35;

            image.GetRawDiskId(out byte id1, out byte id2);

            GcrTrack[] tracks = new GcrTrack[maxTrack];
            byte[] sectorScratch = new byte[256];
            for (int t = 1; t <= maxTrack; t++)
            {
                int sectors = CbmDiskImage.SectorsOnTrack(t);
                byte[] rawSectors = new byte[sectors * 256];
                for (int s = 0; s < sectors; s++)
                {
                    image.ReadRawSector(t, s, sectorScratch);
                    for (int i = 0; i < 256; i++)
                    {
                        rawSectors[s * 256 + i] = sectorScratch[i];
                    }
                }
                byte[] trackBytes = BuildTrack(t, sectors, rawSectors, id1, id2);
                tracks[t - 1] = new GcrTrack(trackBytes);
            }

            return new GcrDisk(tracks);
        }
    }
}
