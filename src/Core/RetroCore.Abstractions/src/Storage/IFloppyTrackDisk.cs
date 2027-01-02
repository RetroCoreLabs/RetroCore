//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// One sector of a floppy disk track as the controller finds it: the four bytes of its ID field, the two status
    /// bytes a read of it ends with, and how many data bytes the disk holds for it.
    /// </summary>
    /// <remarks>
    /// The ID field of a sector on a disk in the IBM formats holds C, H, R and N; a controller compares them with the
    /// values of its command. They need not be the place of the sector: a disk can carry any four bytes there.
    /// </remarks>
    public readonly struct FloppySectorId
    {
        /// <summary>
        /// Makes the description of a sector.
        /// </summary>
        /// <param name="cylinder">
        /// C of the ID field.
        /// </param>
        /// <param name="head">
        /// H of the ID field.
        /// </param>
        /// <param name="sector">
        /// R of the ID field.
        /// </param>
        /// <param name="sizeCode">
        /// N of the ID field.
        /// </param>
        /// <param name="status1">
        /// The error bits of status register 1 a read of the sector ends with.
        /// </param>
        /// <param name="status2">
        /// The error and mark bits of status register 2 a read of the sector ends with.
        /// </param>
        /// <param name="dataLength">
        /// The number of data bytes the disk holds for the sector.
        /// </param>
        public FloppySectorId(byte cylinder, byte head, byte sector, byte sizeCode, byte status1, byte status2, int dataLength)
        {
            Cylinder = cylinder;
            Head = head;
            Sector = sector;
            SizeCode = sizeCode;
            Status1 = status1;
            Status2 = status2;
            DataLength = dataLength;
        }

        /// <summary>
        /// Gets C, the cylinder number written in the ID field.
        /// </summary>
        public byte Cylinder { get; }

        /// <summary>
        /// Gets H, the head number written in the ID field.
        /// </summary>
        public byte Head { get; }

        /// <summary>
        /// Gets R, the sector number written in the ID field.
        /// </summary>
        public byte Sector { get; }

        /// <summary>
        /// Gets N, the size code written in the ID field: the sector has 128 bytes shifted left N times.
        /// </summary>
        public byte SizeCode { get; }

        /// <summary>
        /// Gets the bits of status register 1 a read of the sector ends with: bit 5 a checksum error, bit 2 no data,
        /// bit 0 a missing address mark.
        /// </summary>
        public byte Status1 { get; }

        /// <summary>
        /// Gets the bits of status register 2 a read of the sector ends with: bit 6 a deleted data mark, bit 5 a
        /// checksum error in the data, bit 0 a missing data mark.
        /// </summary>
        public byte Status2 { get; }

        /// <summary>
        /// Gets the number of data bytes the disk holds for the sector.
        /// </summary>
        public int DataLength { get; }

        /// <summary>
        /// Gets the number of data bytes a sector with this size code has: 128 shifted left by N, with N taken as three
        /// bits.
        /// </summary>
        /// <remarks>
        /// "It is assumed that sector sizes are defined as 3 bits only, so that a sector size of N="8" is equivalent to
        /// N="0"" (Extended DSK image definition, Rev. 5).
        /// </remarks>
        public int Size => 128 << (SizeCode & 7);
    }

    /// <summary>
    /// A floppy disk as a disk controller sees it: tracks, each a row of sectors with an ID field, in the order they
    /// pass the head. A track without sectors is not formatted.
    /// </summary>
    /// <remarks>
    /// This is for disk images that keep the ID fields, and with them sectors of odd numbers and sizes, tracks that
    /// differ from each other, tracks that are not formatted and sectors that read with an error. A plain image, which
    /// is only the data of the sectors in order, needs none of it.
    /// </remarks>
    public interface IFloppyTrackDisk
    {
        /// <summary>
        /// Gets the number of cylinders the image describes.
        /// </summary>
        int Cylinders { get; }

        /// <summary>
        /// Gets the number of sides the image describes, 1 or 2.
        /// </summary>
        int Sides { get; }

        /// <summary>
        /// Gets a value indicating whether the disk is write-protected.
        /// </summary>
        bool IsWriteProtected { get; }

        /// <summary>
        /// Says how many sectors a track has.
        /// </summary>
        /// <param name="cylinder">
        /// The cylinder the head stands on.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <returns>
        /// The number of sectors; 0 when the track is not formatted or not on the disk.
        /// </returns>
        int SectorCount(int cylinder, int side);

        /// <summary>
        /// Says how long the gap after each sector of a track is.
        /// </summary>
        /// <param name="cylinder">
        /// The cylinder the head stands on.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <returns>
        /// The length of gap 3 in bytes; 0 when it is not known.
        /// </returns>
        int Gap3Length(int cylinder, int side);

        /// <summary>
        /// Gives the ID field and the status of a sector.
        /// </summary>
        /// <param name="cylinder">
        /// The cylinder the head stands on.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <param name="index">
        /// The place of the sector on the track, from 0, in the order the sectors pass the head.
        /// </param>
        /// <returns>
        /// The sector.
        /// </returns>
        FloppySectorId SectorId(int cylinder, int side, int index);

        /// <summary>
        /// Reads the data of a sector.
        /// </summary>
        /// <param name="cylinder">
        /// The cylinder the head stands on.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <param name="index">
        /// The place of the sector on the track, from 0.
        /// </param>
        /// <param name="buffer">
        /// Takes the data.
        /// </param>
        /// <returns>
        /// The number of bytes put into <paramref name="buffer"/>: what the disk holds for the sector, and no more
        /// than the buffer has room for.
        /// </returns>
        int ReadSector(int cylinder, int side, int index, byte[] buffer);

        /// <summary>
        /// Writes the data of a sector. A sector that is written has no error left, and it has a deleted data mark or
        /// not as the write says.
        /// </summary>
        /// <param name="cylinder">
        /// The cylinder the head stands on.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <param name="index">
        /// The place of the sector on the track, from 0.
        /// </param>
        /// <param name="data">
        /// The data.
        /// </param>
        /// <param name="count">
        /// The number of bytes of <paramref name="data"/> to write.
        /// </param>
        /// <param name="deleted">
        /// Whether the sector gets a deleted data mark.
        /// </param>
        /// <returns>
        /// <c>true</c> when the sector was written; <c>false</c> when the disk is write-protected or the sector is not
        /// there.
        /// </returns>
        bool WriteSector(int cylinder, int side, int index, byte[] data, int count, bool deleted);

        /// <summary>
        /// Formats a track: the sectors it had are gone, and it gets the sectors given, each full of one byte.
        /// </summary>
        /// <param name="cylinder">
        /// The cylinder the head stands on.
        /// </param>
        /// <param name="side">
        /// The side, 0 or 1.
        /// </param>
        /// <param name="sectors">
        /// The ID fields of the new sectors, in the order they are written.
        /// </param>
        /// <param name="count">
        /// The number of sectors of <paramref name="sectors"/> to use.
        /// </param>
        /// <param name="gap3">
        /// The length of the gap after each sector.
        /// </param>
        /// <param name="fill">
        /// The byte every data byte gets.
        /// </param>
        /// <returns>
        /// <c>true</c> when the track was formatted; <c>false</c> when the disk is write-protected or the image has no
        /// room for such a track.
        /// </returns>
        bool FormatTrack(int cylinder, int side, FloppySectorId[] sectors, int count, byte gap3, byte fill);
    }
}
