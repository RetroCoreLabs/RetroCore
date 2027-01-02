//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// One kind of new, empty disk image a drive offers: an id, the name a picker shows, the ending of
    /// the file, its size, whether it is formatted, and which maker writes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A new image file is created at this size and never changes size afterwards. The PC/AT, for
    /// one, offers the drive types of the BIOS it has loaded, so that a new disk is exactly one drive
    /// type and the BIOS sees all of it.
    /// </para>
    /// <para>
    /// A hard disk or a flat floppy file has cylinders, heads and sectors per track, or only a
    /// number of 512-byte sectors. Such a kind is unformatted and is made of zeros
    /// (<see cref="ZerosMaker"/>): the guest formats it with its own tools.
    /// </para>
    /// <para>
    /// A kind that needs more than zeros names its maker and gives the maker what it needs in
    /// <see cref="MakerOption"/>. A formatted disk is made from a layout (<see cref="LayoutMaker"/>):
    /// the option is the id of the layout, and the host hands the maker that knows the layouts to
    /// the call that creates the file (<see cref="IStorageImageMaker"/>). An unformatted disk whose
    /// file is a container, with a header and a block for each track, is not zeros either
    /// (<see cref="DskContainerMaker"/>).
    /// </para>
    /// <para>
    /// Where a drive offers the same disk formatted and unformatted, a list shows the formatted kind
    /// first. The storage slots put the list in that order; a machine declares in any order.
    /// </para>
    /// </remarks>
    public readonly struct StorageImageSize
    {
        // The size in bytes. Kept apart from the sector count because a container file (a header, then
        // a block per track) is not a whole number of 512-byte sectors.
        private readonly long _bytes;

        // The maker; null in a value that was never constructed, which reads as ZerosMaker.
        private readonly string? _maker;

        /// <summary>
        /// Sector size of an image that is counted in sectors, in bytes.
        /// </summary>
        public const int SectorBytes = 512;

        /// <summary>
        /// The maker of a file of zeros of exactly the size, or of the same zeros with a VHD trailer
        /// when a fixed VHD is asked for. The storage slots make it themselves.
        /// </summary>
        public const string ZerosMaker = "zeros";

        /// <summary>
        /// The maker of a formatted disk from a named layout; <see cref="MakerOption"/> is the id of
        /// the layout. The host hands it in as an <see cref="IStorageImageMaker"/>.
        /// </summary>
        public const string LayoutMaker = "layout";

        /// <summary>
        /// The maker of a <c>.dsk</c> container file of a disk that was never formatted: every track has
        /// room for its sectors and lists none. <see cref="MakerOption"/> is four numbers with commas
        /// between them: cylinders, sides, sectors a track has room for, and the size code of a sector
        /// (128 bytes shifted left by it), as in <c>40,1,9,2</c>. The storage slots make it themselves.
        /// </summary>
        public const string DskContainerMaker = "dsk";

        /// <summary>
        /// Creates an unformatted kind that has cylinders, heads and sectors per track, made of zeros.
        /// </summary>
        /// <param name="id">
        /// The stable id a command names (for the PC/AT, the drive type number).
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="cylinders">
        /// Cylinders.
        /// </param>
        /// <param name="heads">
        /// Heads.
        /// </param>
        /// <param name="sectorsPerTrack">
        /// Sectors per track.
        /// </param>
        public StorageImageSize(string id, string displayName, int cylinders, int heads, int sectorsPerTrack)
        {
            Id = id;
            DisplayName = displayName;
            Cylinders = cylinders;
            Heads = heads;
            SectorsPerTrack = sectorsPerTrack;
            SectorCount = (long)cylinders * heads * sectorsPerTrack;
            FileExtension = null;
            IsFormatted = false;
            MakerOption = null;
            _bytes = SectorCount * SectorBytes;
            _maker = ZerosMaker;
        }

        /// <summary>
        /// Creates an unformatted kind for a drive that knows its disk only as a row of sectors (the
        /// CMD HD), made of zeros.
        /// </summary>
        /// <param name="id">
        /// The stable id a command names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="sectorCount">
        /// Sectors on the disk.
        /// </param>
        /// <param name="fileExtension">
        /// The only file name ending the drive takes, with its dot.
        /// </param>
        public StorageImageSize(string id, string displayName, long sectorCount, string fileExtension)
        {
            Id = id;
            DisplayName = displayName;
            Cylinders = 0;
            Heads = 0;
            SectorsPerTrack = 0;
            SectorCount = sectorCount;
            FileExtension = fileExtension;
            IsFormatted = false;
            MakerOption = null;
            _bytes = sectorCount * SectorBytes;
            _maker = ZerosMaker;
        }

        /// <summary>
        /// Creates a kind in full: its size in bytes, whether it is formatted, and the maker that writes it.
        /// </summary>
        /// <param name="id">
        /// The stable id a command names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows. It says whether the disk is formatted when the drive offers both.
        /// </param>
        /// <param name="bytes">
        /// The size of the file in bytes.
        /// </param>
        /// <param name="fileExtension">
        /// The file name ending of the new file, with its dot.
        /// </param>
        /// <param name="formatted">
        /// <c>true</c> for a disk with an empty file system, <c>false</c> for a disk the guest must format.
        /// </param>
        /// <param name="maker">
        /// The maker: <see cref="ZerosMaker"/>, <see cref="LayoutMaker"/>, <see cref="DskContainerMaker"/>,
        /// or the name of another maker.
        /// </param>
        /// <param name="makerOption">
        /// What the maker needs to know, or <c>null</c>; for <see cref="LayoutMaker"/> the id of the layout.
        /// </param>
        public StorageImageSize(string id, string displayName, long bytes, string fileExtension, bool formatted, string maker, string? makerOption)
        {
            Id = id;
            DisplayName = displayName;
            Cylinders = 0;
            Heads = 0;
            SectorsPerTrack = 0;
            SectorCount = bytes / SectorBytes;
            FileExtension = fileExtension;
            IsFormatted = formatted;
            MakerOption = makerOption;
            _bytes = bytes;
            _maker = maker;
        }

        /// <summary>
        /// Gets the stable id a command names.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets what a picker shows.
        /// </summary>
        public string DisplayName { get; }

        /// <summary>
        /// Gets whether the disk has cylinders, heads and sectors per track. Without them the three are 0.
        /// </summary>
        public bool HasGeometry => Cylinders > 0;

        /// <summary>
        /// Gets the cylinders.
        /// </summary>
        public int Cylinders { get; }

        /// <summary>
        /// Gets the heads.
        /// </summary>
        public int Heads { get; }

        /// <summary>
        /// Gets the sectors per track.
        /// </summary>
        public int SectorsPerTrack { get; }

        /// <summary>
        /// Gets the number of whole 512-byte sectors in the file. For a container file, whose size is
        /// not a whole number of sectors, use <see cref="Bytes"/>.
        /// </summary>
        public long SectorCount { get; }

        /// <summary>
        /// Gets the ending the name of the file must have, or null when the drive takes any.
        /// </summary>
        public string? FileExtension { get; }

        /// <summary>
        /// Gets the size of the file in bytes.
        /// </summary>
        public long Bytes => _bytes;

        /// <summary>
        /// Gets whether the new disk holds an empty file system. An unformatted disk is as it comes
        /// from the factory: the guest formats it.
        /// </summary>
        public bool IsFormatted { get; }

        /// <summary>
        /// Gets the maker that writes the file: <see cref="ZerosMaker"/>, <see cref="LayoutMaker"/>,
        /// <see cref="DskContainerMaker"/>, or the name of another maker.
        /// </summary>
        public string Maker => _maker ?? ZerosMaker;

        /// <summary>
        /// Gets what the maker needs to know, or null; for <see cref="LayoutMaker"/> the id of the layout.
        /// </summary>
        public string? MakerOption { get; }

        /// <summary>
        /// Creates an unformatted kind that is zeros of a size in bytes, with a fixed file name ending
        /// (a flat floppy file).
        /// </summary>
        /// <param name="id">
        /// The stable id a command names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="bytes">
        /// The size of the file in bytes.
        /// </param>
        /// <param name="fileExtension">
        /// The file name ending of the new file, with its dot.
        /// </param>
        /// <returns>
        /// The kind.
        /// </returns>
        public static StorageImageSize Unformatted(string id, string displayName, long bytes, string fileExtension)
        {
            return new StorageImageSize(id, displayName, bytes, fileExtension, false, ZerosMaker, null);
        }

        /// <summary>
        /// Creates a formatted kind that is made from a named layout.
        /// </summary>
        /// <param name="id">
        /// The stable id a command names.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="bytes">
        /// The size of the file the layout gives, in bytes. The file is refused when the maker writes another size.
        /// </param>
        /// <param name="fileExtension">
        /// The file name ending of the new file, with its dot.
        /// </param>
        /// <param name="layoutId">
        /// The id of the layout, as the layout maker knows it.
        /// </param>
        /// <returns>
        /// The kind.
        /// </returns>
        public static StorageImageSize FromLayout(string id, string displayName, long bytes, string fileExtension, string layoutId)
        {
            return new StorageImageSize(id, displayName, bytes, fileExtension, true, LayoutMaker, layoutId);
        }
    }
}
