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
    /// A whole GCR disk: the <see cref="GcrTrack"/>s of both sides, built from a <c>.d64</c> or
    /// <c>.d71</c> image, plus where the head is (track and side). This is the media the real-ROM
    /// 1541 and 1571 drives read and write.
    /// </summary>
    /// <remarks>
    /// <para><b>Per-sector framing</b> is what the drive ROM's format routine writes (1541-II
    /// ROM 251968-03, <c>$FC3F-$FD0C</c>):
    /// SYNC(5×$FF) + header(10 GCR) + header-gap + SYNC(5×$FF) + data(325 GCR) + tail-gap.
    /// The header GCR encodes <c>{$08, hdr-checksum, sector, track}</c> then
    /// <c>{id2, id1, $0F, $0F}</c>; the data GCR encodes <c>{$07, data[0..255], data-checksum,
    /// $00, $00}</c> as 65 four-byte groups.</para>
    ///
    /// <para><b>Track length.</b> Every track holds exactly one turn of the disk at the bit rate
    /// of its speed zone (<see cref="GcrSpeedZone"/>): 7692, 7142, 6666 or 6250 bytes. What the
    /// sectors do not use is gap between them. The length matters for writing: the drive ROM's
    /// format routine times one turn to work out how much gap to leave.</para>
    ///
    /// <para><b>Two sides.</b> A 1571 disk has a second side with its own 35 tracks; its sector
    /// headers carry track numbers 36-70 (seen in the GEOS 1571 driver, <c>drv/drv1571.s</c>
    /// <c>Drv_NewDisk_3</c>: a header track of 36 or more has 35 taken off to get the head
    /// position). Both heads sit on one arm, so there is ONE head position for both sides;
    /// <see cref="SelectSide"/> only chooses which surface is read and written. A single-sided
    /// image gets a second side with no sync marks and no data (all bits 0), made when it is
    /// first selected. All-zero is our choice for "never formatted": a real blank surface gives
    /// noise, which is not modelled.</para>
    ///
    /// <para>Track 1 is index 0; the head's current track is 1-based to match the drive's
    /// physical track numbering.</para>
    /// </remarks>
    public sealed class GcrDisk
    {
        /// <summary>Tracks on one side of a 1571 double-sided disk; the second side's headers start at this + 1.</summary>
        public const int TracksPerSideOfDoubleSidedDisk = 35;

        /// <summary>
        /// The last track the head reaches on every disk. A drive steps a little past track 40; 42 is as far
        /// as the 42-track disk images go. Where the image ends the disk is unformatted.
        /// </summary>
        public const int LastHeadTrack = 42;

        // One turn of the disk in tenths of a degree, the unit of StartAngle.
        private const int FullTurn = 3600;

        // How much later a track begins than the one before it, by speed zone (StartAngle): inside the zone,
        // and at its first track.
        private static readonly int[] s_stepInZone = { 2803, 2417, 2024, 1640 };
        private static readonly int[] s_stepToFirstOfZone = { 800, 2915, 1681, 0 };

        // GCR tracks per side, index = (physical track - 1). Side 1 is null until it is needed.
        private readonly GcrTrack[] _side0;
        private GcrTrack[]? _side1;

        // What a head standing between two tracks finds on side 0: index = the track before it - 1. Null when
        // the disk comes from an image of whole tracks, and null entries where a .g64 file has nothing.
        private readonly GcrTrack?[]? _between;
        private readonly int _trackCount;

        // The side the head reads and writes (0 or 1).
        private int _side;

        // The head's current 1-based track (1..MaxTracks). The stepper moves this.
        private int _currentTrack;

        // The head's position in HALF-TRACKS (0 = track 1, 2 = track 2, …). The 1541/1571 stepper
        // moves one half-track per coil-phase change, and it takes TWO half-steps to cross one full
        // track — so a single half-step must NOT round to a track move on its own. We accumulate
        // half-steps here and derive _currentTrack from it; data lives on the full (even) tracks, and on the
        // odd ones only where _between has it.
        private int _headHalfTrack;

        /// <summary>Construct a single-sided GCR disk from its already-built per-track streams (track 1 = index 0).</summary>
        /// <param name="tracks">The GCR tracks in physical order.</param>
        /// <exception cref="ArgumentNullException"><paramref name="tracks"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="tracks"/> is empty.</exception>
        public GcrDisk(GcrTrack[] tracks)
            : this(tracks, null)
        {
        }

        /// <summary>Construct a GCR disk from the tracks of its first side and, for a double-sided disk, its second side.</summary>
        /// <param name="side0Tracks">The tracks of side 0 in physical order (track 1 = index 0).</param>
        /// <param name="side1Tracks">The tracks of side 1 in the same order, or <c>null</c> for a single-sided disk.</param>
        /// <exception cref="ArgumentNullException"><paramref name="side0Tracks"/> is null.</exception>
        /// <exception cref="ArgumentException">A side is empty, or the two sides differ in track count.</exception>
        public GcrDisk(GcrTrack[] side0Tracks, GcrTrack[]? side1Tracks)
            : this(side0Tracks, side1Tracks, null)
        {
        }

        /// <summary>Construct a GCR disk that can also have data between the tracks of its first side.</summary>
        /// <param name="side0Tracks">The tracks of side 0 in physical order (track 1 = index 0).</param>
        /// <param name="side1Tracks">The tracks of side 1 in the same order, or <c>null</c> for a single-sided disk.</param>
        /// <param name="betweenTracks">
        /// The half tracks of side 0 (track 1.5 = index 0), as many as <paramref name="side0Tracks"/>, or <c>null</c>.
        /// Where there is none, a head between two tracks reads the one with the lower number.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="side0Tracks"/> is null.</exception>
        /// <exception cref="ArgumentException">A side is empty, or the numbers of tracks differ.</exception>
        public GcrDisk(GcrTrack[] side0Tracks, GcrTrack[]? side1Tracks, GcrTrack?[]? betweenTracks)
        {
            ArgumentNullException.ThrowIfNull(side0Tracks);
            if (side0Tracks.Length == 0)
            {
                throw new ArgumentException("a GCR disk must have at least one track", nameof(side0Tracks));
            }
            if (side1Tracks != null && side1Tracks.Length != side0Tracks.Length)
            {
                throw new ArgumentException("both sides must have the same number of tracks", nameof(side1Tracks));
            }
            if (betweenTracks != null && betweenTracks.Length != side0Tracks.Length)
            {
                throw new ArgumentException("there must be as many half tracks as tracks", nameof(betweenTracks));
            }
            _between = betweenTracks;
            _trackCount = side0Tracks.Length;
            _side0 = WithUnformattedRest(side0Tracks);
            _side1 = side1Tracks != null ? WithUnformattedRest(side1Tracks) : null;
            IsDoubleSided = side1Tracks != null;
            _currentTrack = 1;
            _headHalfTrack = 0;   // track 1
        }

        /// <summary>Number of tracks on one side that the image has (typically 35; 40 or 42 for an extended 1541 disk).</summary>
        public int TrackCount => _trackCount;

        /// <summary>True when the disk was built with a real second side (a <c>.d71</c>).</summary>
        public bool IsDoubleSided { get; }

        /// <summary>
        /// True when side 1 has tracks in memory: built from a <c>.d71</c>, or made empty because
        /// the drive selected it.
        /// </summary>
        public bool HasSecondSide => _side1 != null;

        /// <summary>The side the head reads and writes: 0, or 1 for the second side of a 1571 disk.</summary>
        public int Side => _side;

        /// <summary>The head's current 1-based track number (the same for both sides).</summary>
        public int CurrentTrack => _currentTrack;

        /// <summary>The <see cref="GcrTrack"/> the head is currently over, on the selected side.</summary>
        public GcrTrack CurrentTrackData
        {
            get
            {
                if (_side != 0)
                {
                    return SecondSide()[_currentTrack - 1];
                }
                GcrTrack? between = _between != null && (_headHalfTrack & 1) != 0 ? _between[_currentTrack - 1] : null;
                return between ?? _side0[_currentTrack - 1];
            }
        }

        /// <summary>Where the head is, in half tracks from track 1.</summary>
        internal int HeadHalfTrack => _headHalfTrack;

        /// <summary>Get a track of side 0 by 1-based number (1..<see cref="LastHeadTrack"/>).</summary>
        /// <param name="track">1-based track number.</param>
        /// <returns>The GCR track.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="track"/> is out of range.</exception>
        public GcrTrack GetTrack(int track)
        {
            return GetTrack(0, track);
        }

        /// <summary>Get a track by side and 1-based number (1..<see cref="LastHeadTrack"/>).</summary>
        /// <param name="side">0 or 1.</param>
        /// <param name="track">1-based track number on that side.</param>
        /// <returns>The GCR track.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="side"/> or <paramref name="track"/> is out of range.</exception>
        public GcrTrack GetTrack(int side, int track)
        {
            if (side < 0 || side > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(side), side, "a disk has sides 0 and 1");
            }
            if (track < 1 || track > _side0.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(track), track, "track outside disk geometry");
            }
            return side == 0 ? _side0[track - 1] : SecondSide()[track - 1];
        }

        /// <summary>What side 0 has between a track and the next one.</summary>
        /// <param name="track">1-based number of the track before it.</param>
        /// <returns>The half track, or <see langword="null"/> when the disk has none there.</returns>
        public GcrTrack? GetHalfTrackAfter(int track) => _between?[track - 1];

        /// <summary>
        /// Chooses the surface the head reads and writes. The head arm does not move and
        /// the disk keeps its angle.
        /// </summary>
        /// <param name="side">0, or 1 for the second side.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="side"/> is not 0 or 1.</exception>
        public void SelectSide(int side)
        {
            if (side < 0 || side > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(side), side, "a disk has sides 0 and 1");
            }
            if (side == _side)
            {
                return;
            }
            GcrTrack left = CurrentTrackData;
            _side = side;
            CurrentTrackData.ContinueFrom(left);
        }

        /// <summary>
        /// Move the head <paramref name="halfTracks"/> half-tracks (signed: + = toward the
        /// centre / higher track numbers, − = toward the rim). The stepper moves in
        /// half-track increments. Between two tracks the head finds the half track when the disk has
        /// one there, otherwise the track with the lower number. The head clamps at track 1 and <see cref="LastHeadTrack"/>.
        /// The disk keeps its angle.
        /// </summary>
        /// <param name="halfTracks">Signed half-track delta.</param>
        public void StepHalfTracks(int halfTracks)
        {
            // ACCUMULATE half-steps — the head moves one half-track per coil-phase change, and the
            // genuine 1571 ROM seeks by issuing one half-step at a time. Tracking a half-track
            // position and deriving the full track from it means two half-steps cross one full track.
            GcrTrack left = CurrentTrackData;
            _headHalfTrack += halfTracks;

            // Clamp to the physical limits: half-track 0 = track 1 (the rim stop), the inner limit is
            // the last track the head reaches. The 1541 head physically stops at track 1 (the "bump" position).
            int maxHalf = (_side0.Length - 1) * 2;
            if (_headHalfTrack < 0)
            {
                _headHalfTrack = 0;
            }
            else if (_headHalfTrack > maxHalf)
            {
                _headHalfTrack = maxHalf;
            }

            _currentTrack = (_headHalfTrack >> 1) + 1;
            GcrTrack now = CurrentTrackData;
            if (now != left)
            {
                now.ContinueFrom(left);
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
            if (track < 1 || track > _side0.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(track), track, "track outside disk geometry");
            }
            PlaceHead((track - 1) * 2);
        }

        /// <summary>Puts the head of the drive over the disk at a half track, at the start of the track there.</summary>
        /// <param name="halfTrack">Half tracks from track 1.</param>
        internal void PlaceHead(int halfTrack)
        {
            _headHalfTrack = halfTrack;
            _currentTrack = (halfTrack >> 1) + 1;
            CurrentTrackData.ResetHead();
        }

        /// <summary>
        /// The head writes on the track under it at another bit rate than the track has. The whole track takes
        /// the new rate, because one track has one rate here: a format at that rate then fits, and data
        /// that is not written over can no longer be read. On a real disk it still could be.
        /// </summary>
        /// <param name="zone">The speed zone the drive has set, 0-3.</param>
        /// <returns>The track in its new form.</returns>
        public GcrTrack ChangeRate(int zone)
        {
            GcrTrack old = CurrentTrackData;
            GcrTrack track = old.AtOtherRate(GcrSpeedZone.TrackBytes(zone));
            if (old == GetTrack(_side, _currentTrack))
            {
                (_side == 0 ? _side0 : SecondSide())[_currentTrack - 1] = track;
            }
            else
            {
                _between![_currentTrack - 1] = track;
            }
            return track;
        }

        /// <summary>
        /// Build a single track's raw GCR bitstream from a track's worth of raw sectors, for a
        /// track whose header number is also its head position (side 0).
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
            return BuildTrack(track, track, sectorCount, rawSectors, id1, id2);
        }

        /// <summary>
        /// Build a single track's raw GCR bitstream from a track's worth of raw sectors. Each
        /// sector is laid down as SYNC + header + gap + SYNC + data + gap, in physical sector
        /// order. The disk-ID bytes go into every sector's header. The track is exactly one turn
        /// of the disk long at the bit rate of its speed zone; what the sectors do not use is
        /// shared out as gap after each data block (the last sector gets what is left over).
        /// </summary>
        /// <param name="headerTrack">The track number stamped into each header (36-70 on the second side of a 1571 disk).</param>
        /// <param name="physicalTrack">Where the head stands for this track, 1-based (1-35 on either side); it sets the speed zone.</param>
        /// <param name="sectorCount">Number of sectors on this track.</param>
        /// <param name="rawSectors">
        /// The raw sector bytes: <c>rawSectors[s*256 .. s*256+255]</c> is sector <c>s</c>'s
        /// 256-byte content (including its 2-byte T/S link).
        /// </param>
        /// <param name="id1">Disk ID byte 1.</param>
        /// <param name="id2">Disk ID byte 2.</param>
        /// <returns>The track's complete raw GCR byte array.</returns>
        /// <exception cref="ArgumentException">The sectors do not fit on one turn of the disk at this track's bit rate.</exception>
        public static byte[] BuildTrack(int headerTrack, int physicalTrack, int sectorCount, ReadOnlySpan<byte> rawSectors, byte id1, byte id2)
        {
            // Bytes per sector frame without its tail gap: SYNC + 10 (header) + gap + SYNC + 325 (data).
            const int HeaderGcrBytes = 10;   // 2 four-byte groups → 2×5
            const int DataGcrBytes = 325;    // 65 four-byte groups → 65×5
            int perSector = GcrTrack.SyncBytes + HeaderGcrBytes + GcrTrack.HeaderGap
                          + GcrTrack.SyncBytes + DataGcrBytes;

            int trackLength = GcrSpeedZone.TrackBytes(GcrSpeedZone.OfTrack(physicalTrack));
            int gapTotal = trackLength - perSector * sectorCount;
            if (sectorCount <= 0 || gapTotal < GcrTrack.TailGap * sectorCount)
            {
                throw new ArgumentException(
                    $"{sectorCount} sectors do not fit on track {physicalTrack} ({trackLength} bytes a turn)", nameof(sectorCount));
            }
            int tailGap = gapTotal / sectorCount;
            int lastTailGap = gapTotal - tailGap * (sectorCount - 1);

            byte[] trackBytes = new byte[trackLength];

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
                byte trk = (byte)headerTrack;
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
                int gap = s == sectorCount - 1 ? lastTailGap : tailGap;
                for (int i = 0; i < gap; i++)
                {
                    trackBytes[p++] = 0x55;
                }
            }

            return trackBytes;
        }

        /// <summary>
        /// Makes a track that was never formatted: one turn of the disk with every bit 0, so the
        /// drive finds no sync mark on it.
        /// </summary>
        /// <param name="physicalTrack">Where the head stands for this track, 1-based; it sets the length.</param>
        /// <returns>The empty track.</returns>
        public static GcrTrack BuildUnformattedTrack(int physicalTrack)
        {
            return new GcrTrack(new byte[GcrSpeedZone.TrackBytes(GcrSpeedZone.OfTrack(physicalTrack))]);
        }

        /// <summary>
        /// Build a complete GCR disk from a CBM <c>.d64</c> or <c>.d71</c> image. A 35- or
        /// 40- or 42-track image becomes side 0; a 70-track <c>.d71</c> becomes two sides of 35 tracks,
        /// image tracks 36-70 on side 1.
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

            image.GetRawDiskId(out byte id1, out byte id2);

            if (image.IsDoubleSided)
            {
                GcrTrack[] first = BuildSide(image, 0, TracksPerSideOfDoubleSidedDisk, id1, id2);
                GcrTrack[] second = BuildSide(image, TracksPerSideOfDoubleSidedDisk, TracksPerSideOfDoubleSidedDisk, id1, id2);
                return new GcrDisk(first, second);
            }

            return new GcrDisk(BuildSide(image, 0, image.TrackCount, id1, id2));
        }

        /// <summary>
        /// The image track number that a track of this disk is: the head position on side 0, and
        /// the head position plus 35 on side 1 of a double-sided disk.
        /// </summary>
        /// <param name="side">0 or 1.</param>
        /// <param name="physicalTrack">Head position, 1-based.</param>
        /// <returns>The track number used in sector headers and in the image file.</returns>
        public static int ImageTrackNumber(int side, int physicalTrack)
        {
            return side == 0 ? physicalTrack : physicalTrack + TracksPerSideOfDoubleSidedDisk;
        }

        // The second side, made empty (never formatted) the first time it is asked for when the
        // disk was built single-sided.
        private GcrTrack[] SecondSide()
        {
            if (_side1 == null)
            {
                _side1 = WithUnformattedRest(Array.Empty<GcrTrack>());
            }
            return _side1;
        }

        // The tracks of one side and, after them, unformatted ones as far as the head goes.
        private static GcrTrack[] WithUnformattedRest(GcrTrack[] tracks)
        {
            GcrTrack[] all = new GcrTrack[Math.Max(tracks.Length, LastHeadTrack)];
            tracks.CopyTo(all, 0);
            for (int t = tracks.Length + 1; t <= all.Length; t++)
            {
                all[t - 1] = BuildUnformattedTrack(t);
            }
            return all;
        }

        /// <summary>
        /// Where on the turn sector 0 of a track begins, in tenths of a degree after sector 0 of track 1. An
        /// image does not hold it, and tracks that all begin at the same angle are not what a drive makes.
        /// </summary>
        /// <remarks>
        /// Measured: the format command of the 1541-II ROM (251968-03), run in the emulated drive, begins each
        /// track this much later than the one before. The second side of a 1571 disk gets the same angles; it
        /// was not measured.
        /// </remarks>
        /// <param name="physicalTrack">Head position, 1-based.</param>
        /// <returns>0 to 3599.</returns>
        public static int StartAngle(int physicalTrack)
        {
            int angle = 0;
            for (int track = 2; track <= physicalTrack; track++)
            {
                int zone = GcrSpeedZone.OfTrack(track);
                bool firstOfZone = GcrSpeedZone.OfTrack(track - 1) != zone;
                angle += firstOfZone ? s_stepToFirstOfZone[zone] : s_stepInZone[zone];
            }
            return angle % FullTurn;
        }

        // A track turned on the disk, so that what was at its start is at the given angle. By whole bytes: a
        // turn has no byte borders of its own, but the ROMs and this class write whole bytes.
        private static byte[] Turned(byte[] track, int angle)
        {
            int start = track.Length * angle / FullTurn;
            byte[] turned = new byte[track.Length];
            Array.Copy(track, 0, turned, start, track.Length - start);
            Array.Copy(track, track.Length - start, turned, 0, start);
            return turned;
        }

        // Builds the tracks of one side from the image: image tracks firstImageTrack+1 ..
        // firstImageTrack+count at head positions 1..count.
        private static GcrTrack[] BuildSide(CbmDiskImage image, int firstImageTrack, int count, byte id1, byte id2)
        {
            GcrTrack[] tracks = new GcrTrack[count];
            byte[] sectorScratch = new byte[256];
            for (int t = 1; t <= count; t++)
            {
                int imageTrack = firstImageTrack + t;
                int sectors = image.SectorsOnImageTrack(imageTrack);
                byte[] rawSectors = new byte[sectors * 256];
                for (int s = 0; s < sectors; s++)
                {
                    image.ReadRawSector(imageTrack, s, sectorScratch);
                    for (int i = 0; i < 256; i++)
                    {
                        rawSectors[s * 256 + i] = sectorScratch[i];
                    }
                }
                byte[] trackBytes = BuildTrack(imageTrack, t, sectors, rawSectors, id1, id2);
                tracks[t - 1] = new GcrTrack(Turned(trackBytes, StartAngle(t)));
            }
            return tracks;
        }
    }
}
