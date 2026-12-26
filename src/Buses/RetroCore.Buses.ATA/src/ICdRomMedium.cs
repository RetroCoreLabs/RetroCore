//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// A CD in the drive: its tracks, how many blocks it holds, and the contents of any one
    /// of its sectors.
    /// </summary>
    /// <remarks>
    /// <para>A plain image (an .iso file) holds only the 2048 bytes of user data of each
    /// sector. It does not hold the 12-byte sync field, the 4-byte header, the EDC and ECC
    /// bytes, the sub-channel data or the table of contents that a real disc carries
    /// (SFF-8020i rev 2.6 section 8.2 and Figure 11 give the full 2352-byte sector). Such an
    /// image is taken as a single-session disc with ONE data track, track 1, recorded in
    /// CD-ROM data Mode 1, whose first block is logical block 0 at MSF 00:02:00 and whose
    /// lead-out starts at logical block <see cref="BlockCount"/>. That is the layout of an
    /// ordinary ISO 9660 data CD; it is a reading of what the image is, not something the
    /// image file says. The default members of this interface describe exactly that disc, so
    /// a medium that is one such track needs only <see cref="BlockCount"/> and
    /// <see cref="ReadBlock"/>.</para>
    /// <para>A disc of several tracks (a CUE sheet with its BIN files) lists its tracks
    /// through <see cref="TrackCount"/> and <see cref="GetTrack"/>, and gives the whole
    /// 2352-byte sectors of its raw tracks through <see cref="ReadRawSector"/>.</para>
    /// </remarks>
    public interface ICdRomMedium
    {
        /// <summary>
        /// The number of blocks on the disc: the logical block address where the lead-out
        /// starts. Blocks 0 to one less than this are on the disc.
        /// </summary>
        uint BlockCount { get; }

        /// <summary>
        /// The number of tracks, 1 to 99. The default is 1: the one data track of a plain image.
        /// </summary>
        int TrackCount => 1;

        /// <summary>
        /// One track of the disc, in order: index 0 is the first track.
        /// </summary>
        /// <param name="index">
        /// 0 to one less than <see cref="TrackCount"/>.
        /// </param>
        /// <returns>
        /// The track. The default is track 1, a Mode 1 data track of user data only that
        /// covers the whole disc and has no pre-gap.
        /// </returns>
        CdTrack GetTrack(int index)
        {
            if (index != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "This disc has one track.");
            }
            return new CdTrack(1, CdTrackFormat.Mode1UserData, 0, 0, BlockCount, CdTrack.ControlDataTrack);
        }

        /// <summary>
        /// Read the 2048 bytes of user data of one block of a track the image holds as user
        /// data only (<see cref="CdTrackFormat.Mode1UserData"/>).
        /// </summary>
        /// <param name="lba">
        /// The logical block address, less than <see cref="BlockCount"/>.
        /// </param>
        /// <param name="destination">
        /// Where the bytes go; at least 2048 bytes long.
        /// </param>
        void ReadBlock(uint lba, Span<byte> destination);

        /// <summary>
        /// Read the whole 2352 bytes of one sector of a track the image holds as raw sectors
        /// (every format but <see cref="CdTrackFormat.Mode1UserData"/>).
        /// </summary>
        /// <param name="lba">
        /// The logical block address, less than <see cref="BlockCount"/>.
        /// </param>
        /// <param name="destination">
        /// Where the bytes go; at least 2352 bytes long.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The block is in a track whose image holds user data only (the default: a plain
        /// image has no raw sectors).
        /// </exception>
        void ReadRawSector(uint lba, Span<byte> destination)
        {
            throw new InvalidOperationException("This disc image holds only the user data of its sectors, not whole sectors.");
        }
    }
}
