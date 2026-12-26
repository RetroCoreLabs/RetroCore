//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// How the sectors of one track are held in a disc image.
    /// </summary>
    public enum CdTrackFormat
    {
        /// <summary>
        /// A data track of which the image holds only the 2048 bytes of user data of each
        /// sector (an .iso file, or a CUE sheet track of type <c>MODE1/2048</c>). The sync
        /// field, header, EDC and ECC of each sector are not in the image.
        /// </summary>
        Mode1UserData,

        /// <summary>
        /// A data track held as whole 2352-byte sectors (CUE track type <c>MODE1/2352</c>):
        /// sync field, header, user data, EDC, pad and ECC, as on the disc.
        /// </summary>
        Mode1Raw,

        /// <summary>
        /// A data track held as whole 2352-byte Mode 2 sectors (CUE track type
        /// <c>MODE2/2352</c>): sync field, header, then the Mode 2 part of the sector.
        /// </summary>
        Mode2Raw,

        /// <summary>
        /// An audio track (CUE track type <c>AUDIO</c>): 2352 bytes a sector, 588 stereo
        /// samples of 16 bits, left channel first, low byte first (SFF-8020i rev 2.6 Table 101).
        /// </summary>
        Audio,
    }

    /// <summary>
    /// One track of a disc: its number, what kind of sectors it holds, and where it lies.
    /// </summary>
    /// <remarks>
    /// <para>Addresses are logical block addresses: block 0 is MSF 00:02:00, the start of
    /// track 1's data (SFF-8020i rev 2.6 section 8.2). A track runs from its pre-gap (index 0)
    /// through its start (index 1) up to, not including, <see cref="EndLba"/>, which is the
    /// pre-gap of the next track or the lead-out.</para>
    /// <para>The Q sub-channel control nibble (SFF-8020i rev 2.6 Tables 132 and 133): bit 0
    /// pre-emphasis, bit 1 digital copy permitted, bit 2 data track, bit 3 four-channel audio.</para>
    /// </remarks>
    public sealed class CdTrack
    {
        /// <summary>
        /// The control nibble bit that marks a data track (SFF-8020i rev 2.6 Table 132).
        /// </summary>
        public const byte ControlDataTrack = 0x04;

        /// <summary>
        /// Describe a track.
        /// </summary>
        /// <param name="number">
        /// The track number, 1 to 99.
        /// </param>
        /// <param name="format">
        /// What the image holds for each sector of the track.
        /// </param>
        /// <param name="pregapLba">
        /// The first block of the track's pre-gap (index 0); equal to
        /// <paramref name="startLba"/> when the track has no pre-gap.
        /// </param>
        /// <param name="startLba">
        /// The first block of the track's index 1, where the TOC says the track starts.
        /// </param>
        /// <param name="endLba">
        /// The block after the track's last block.
        /// </param>
        /// <param name="control">
        /// The Q sub-channel control nibble (0 to 15). The data bit (bit 2) must be set for a
        /// data track and clear for an audio track.
        /// </param>
        /// <exception cref="ArgumentException">
        /// A number outside 1 to 99, addresses out of order, an empty track, or a control
        /// nibble that does not match the format.
        /// </exception>
        public CdTrack(int number, CdTrackFormat format, uint pregapLba, uint startLba, uint endLba, byte control)
        {
            if (number < 1 || number > 99)
            {
                throw new ArgumentException("A track number must be 1 to 99, not " + number + ".", nameof(number));
            }
            if (pregapLba > startLba || startLba >= endLba)
            {
                throw new ArgumentException(
                    "Track " + number + " has its blocks out of order (pre-gap " + pregapLba + ", start " + startLba + ", end " + endLba + ").",
                    nameof(startLba));
            }
            if (control > 0x0F)
            {
                throw new ArgumentException("A control nibble is 4 bits.", nameof(control));
            }
            bool dataBit = (control & ControlDataTrack) != 0;
            if (dataBit != (format != CdTrackFormat.Audio))
            {
                throw new ArgumentException(
                    "Track " + number + ": the control nibble's data bit does not match the track type.",
                    nameof(control));
            }
            Number = number;
            Format = format;
            PregapLba = pregapLba;
            StartLba = startLba;
            EndLba = endLba;
            Control = control;
        }

        /// <summary>
        /// The track number, 1 to 99.
        /// </summary>
        public int Number { get; }

        /// <summary>
        /// What the image holds for each sector of the track.
        /// </summary>
        public CdTrackFormat Format { get; }

        /// <summary>
        /// The first block of the pre-gap (index 0); equal to <see cref="StartLba"/> when
        /// there is no pre-gap.
        /// </summary>
        public uint PregapLba { get; }

        /// <summary>
        /// The first block of index 1: where the TOC says the track starts.
        /// </summary>
        public uint StartLba { get; }

        /// <summary>
        /// The block after the track's last block.
        /// </summary>
        public uint EndLba { get; }

        /// <summary>
        /// The Q sub-channel control nibble.
        /// </summary>
        public byte Control { get; }

        /// <summary>
        /// <c>true</c> for an audio track.
        /// </summary>
        public bool IsAudio => Format == CdTrackFormat.Audio;

        /// <summary>
        /// <c>true</c> when the image holds the whole 2352 bytes of each sector of the track.
        /// </summary>
        public bool HasRawSectors => Format != CdTrackFormat.Mode1UserData;
    }
}
