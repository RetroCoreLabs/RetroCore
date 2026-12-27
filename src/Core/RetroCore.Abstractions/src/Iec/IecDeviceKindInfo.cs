//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Iec
{
    /// <summary>
    /// Broad category of a Commodore IEC serial-bus device — decides whether it
    /// occupies a storage slot (a drive) or a character-device channel (a printer).
    /// </summary>
    public enum IecDeviceCategory
    {
        /// <summary>A disk drive (1541 / 1571 / 1581 / directory floppy). Occupies a storage slot.</summary>
        Drive,

        /// <summary>A printer (MPS-801 / MPS-803). A character device, NOT storage.</summary>
        Printer
    }

    /// <summary>
    /// Neutral descriptor of one selectable IEC device kind (e.g. a 1541 drive, a
    /// genuine-ROM 1571, an MPS-803 printer). Lives in Abstractions so host UIs
    /// and the CLI can present the catalogue without a dependency on the concrete
    /// device implementations in <c>Devices.IEC</c>.
    /// </summary>
    /// <remarks>
    /// The catalogue that lists these is <c>IecDeviceFactory.Catalogue</c> in
    /// <c>Devices.IEC</c>; the factory maps a <see cref="KindId"/> to the concrete
    /// device class. Address ranges reflect the real bus: disk drives answer #8-#11, a CMD HD
    /// #8-#30, printers #4-#7.
    /// </remarks>
    public sealed class IecDeviceKindInfo
    {
        /// <summary>
        /// Initializes a new <see cref="IecDeviceKindInfo"/>.
        /// </summary>
        /// <param name="kindId">Stable lowercase id, for example <c>1541</c> or <c>lle1571</c>.</param>
        /// <param name="displayName">Human-readable name for menus and listings.</param>
        /// <param name="category">Whether this kind is a drive or a printer.</param>
        /// <param name="minAddress">Lowest valid IEC device number for this kind.</param>
        /// <param name="maxAddress">Highest valid IEC device number for this kind.</param>
        /// <param name="fileExtensions">Accepted image extensions (drives), or an empty array (printers).</param>
        /// <param name="supportsFolderMount">Whether a host folder can be mounted as a disk.</param>
        /// <param name="hasRemovableDisk">False for a drive whose disk is part of it (the CMD HD).</param>
        public IecDeviceKindInfo(
            string kindId,
            string displayName,
            IecDeviceCategory category,
            int minAddress,
            int maxAddress,
            string[] fileExtensions,
            bool supportsFolderMount,
            bool hasRemovableDisk = true)
        {
            KindId = kindId;
            DisplayName = displayName;
            Category = category;
            MinAddress = minAddress;
            MaxAddress = maxAddress;
            FileExtensions = fileExtensions;
            SupportsFolderMount = supportsFolderMount;
            HasRemovableDisk = hasRemovableDisk && category == IecDeviceCategory.Drive;
        }

        /// <summary>Stable lowercase id — <c>1541</c>, <c>1571</c>, <c>1581</c>, <c>lle1571</c>, <c>dir</c>, <c>printer-mps803</c>.</summary>
        public string KindId { get; }

        /// <summary>Human-readable name for menus and listings.</summary>
        public string DisplayName { get; }

        /// <summary>Whether this kind occupies a storage slot (drive) or a character channel (printer).</summary>
        public IecDeviceCategory Category { get; }

        /// <summary>Lowest valid IEC device number (drives 8, printers 4).</summary>
        public int MinAddress { get; }

        /// <summary>Highest valid IEC device number (disk drives 11, the CMD HD 30, printers 7).</summary>
        public int MaxAddress { get; }

        /// <summary>Accepted image file extensions for a drive, or an empty array for a printer.</summary>
        public string[] FileExtensions { get; }

        /// <summary>Whether a host folder can be mounted as a disk (folder-as-disk).</summary>
        public bool SupportsFolderMount { get; }

        /// <summary>
        /// Whether a disk can be put in and taken out: true for the disk drives, false for a printer
        /// and for a drive whose disk is part of it (the CMD HD).
        /// </summary>
        public bool HasRemovableDisk { get; }

        /// <summary>Whether <paramref name="deviceNumber"/> is within this kind's valid address range.</summary>
        /// <param name="deviceNumber">The candidate IEC device number.</param>
        /// <returns><c>true</c> when the number is between <see cref="MinAddress"/> and <see cref="MaxAddress"/> inclusive.</returns>
        public bool AllowsAddress(int deviceNumber)
        {
            return deviceNumber >= MinAddress && deviceNumber <= MaxAddress;
        }
    }
}
