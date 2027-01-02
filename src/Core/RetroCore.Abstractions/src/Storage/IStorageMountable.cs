//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Uniform storage-mount interface for machines. Implemented by any
    /// machine that can accept disk images, tape images, or other removable
    /// media. Generic runners and host UIs call this interface without
    /// knowing the machine's internal chip wiring.
    /// </summary>
    /// <remarks>
    /// <para><b>Design principle:</b> the machine is the integration layer.
    /// Chips keep their heterogeneous mount APIs (e.g. <c>WD17XXFDC.InsertFloppyFile</c>,
    /// <c>WD1010HDC.attachPhysicalDisc</c>). The machine registers each chip's
    /// storage slot with a <c>StorageSlotRegistry</c> and translates uniform
    /// <see cref="Mount"/>/<see cref="MountFile(string, int, string, bool)"/> calls into chip-specific
    /// operations.</para>
    ///
    /// <para><b>CLI standardisation:</b> the <c>StorageArgParser</c> in
    /// <c>Machines.Base</c> parses <c>--mount slot:unit=path</c> flags and
    /// calls this interface. Machines that implement <c>IConfigurableMachine</c>
    /// can delegate storage-related args to the parser.</para>
    /// </remarks>
    public interface IStorageMountable
    {
        /// <summary>Enumerate all storage slots the machine exposes. Each slot describes a controller or device bay that accepts media images.</summary>
        IReadOnlyList<StorageSlotDescriptor> GetStorageSlots();

        /// <summary>Mount a media image from a caller-owned <see cref="Stream"/>. The machine does NOT take ownership of the stream — the caller must keep it alive for the lifetime of the mount.</summary>
        /// <param name="slotId">Slot identifier (e.g. <c>"floppy"</c>, <c>"hdd"</c>).</param>
        /// <param name="unit">Unit number within the slot (0-based).</param>
        /// <param name="image">Stream containing the disk image data.</param>
        /// <param name="name">Display name for the mounted image.</param>
        /// <param name="readOnly">Whether to mount read-only.</param>
        /// <returns><c>true</c> if mounted successfully.</returns>
        bool Mount(string slotId, int unit, Stream image, string name, bool readOnly);

        /// <summary>Mount a media image from a file path. The machine opens and manages the file internally.</summary>
        /// <param name="slotId">Slot identifier.</param>
        /// <param name="unit">Unit number within the slot (0-based).</param>
        /// <param name="path">Absolute or relative path to the image file.</param>
        /// <param name="readOnly">Whether to mount read-only. When <c>true</c>, the machine may load the file into memory and close it immediately.</param>
        /// <returns><c>true</c> if mounted successfully.</returns>
        bool MountFile(string slotId, int unit, string path, bool readOnly);

        /// <summary>
        /// Mount a media image from a file path into a unit that holds a device of the chosen
        /// type, for slots that list <see cref="StorageSlotDescriptor.DeviceTypes"/> (a SCSI
        /// target can be a hard disk, a tape drive or a CD-ROM).
        /// </summary>
        /// <param name="slotId">Slot identifier.</param>
        /// <param name="unit">Unit number within the slot (0-based).</param>
        /// <param name="path">Path to the image file.</param>
        /// <param name="readOnly">Whether to mount read-only.</param>
        /// <param name="deviceType">
        /// Id of one of the slot's <see cref="StorageDeviceType"/>s, or <c>null</c> to let the
        /// machine choose from the file (<see cref="SuggestDeviceType"/>).
        /// </param>
        /// <returns><c>true</c> if mounted successfully.</returns>
        /// <remarks>
        /// The default implementation serves machines without typed slots: a <c>null</c> type
        /// is an ordinary <see cref="MountFile(string, int, string, bool)"/>, and any named type
        /// is refused because such a slot has no device types.
        /// </remarks>
        bool MountFile(string slotId, int unit, string path, bool readOnly, string? deviceType)
            => deviceType == null && MountFile(slotId, unit, path, readOnly);

        /// <summary>
        /// Mounts a media image into a unit that holds a device of the chosen type and is the chosen
        /// drive model, for slots whose device types list <see cref="StorageDeviceType.Models"/>.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot, 0-based.
        /// </param>
        /// <param name="path">
        /// Path to the image file.
        /// </param>
        /// <param name="readOnly">
        /// Whether to mount read-only.
        /// </param>
        /// <param name="deviceType">
        /// Id of one of the slot's device types, or <c>null</c> to let the machine choose from the file.
        /// </param>
        /// <param name="driveModel">
        /// Id of one of the device type's drive models, or <c>null</c> for the type's default model.
        /// </param>
        /// <returns>
        /// <c>true</c> when mounted.
        /// </returns>
        /// <remarks>
        /// The default implementation serves machines whose device types have no models: a
        /// <c>null</c> model is the typed mount, and any named model is refused.
        /// </remarks>
        bool MountFile(string slotId, int unit, string path, bool readOnly, string? deviceType, string? driveModel)
            => driveModel == null && MountFile(slotId, unit, path, readOnly, deviceType);

        /// <summary>
        /// Describes the device a unit holds right now as label and value pairs: what the guest sees
        /// when it asks the drive who it is (vendor, product, geometry, protocol quirks).
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot, 0-based.
        /// </param>
        /// <returns>
        /// The pairs, or <c>null</c> when the slot has nothing to say about its units.
        /// </returns>
        IReadOnlyList<KeyValuePair<string, string>>? DescribeUnit(string slotId, int unit) => null;

        /// <summary>
        /// The device type a file would be mounted as when the caller does not choose one, for a
        /// slot with <see cref="StorageSlotDescriptor.DeviceTypes"/>.
        /// </summary>
        /// <param name="slotId">Slot identifier.</param>
        /// <param name="path">Path to the image file.</param>
        /// <returns>A device type id, or <c>null</c> when the slot has no device types.</returns>
        string? SuggestDeviceType(string slotId, string path) => null;

        /// <summary>
        /// Says, before a mount, why a file cannot go into a unit; <c>null</c> when it can.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot, 0-based.
        /// </param>
        /// <param name="path">
        /// Path to the image file.
        /// </param>
        /// <returns>
        /// One or two plain sentences for the user naming what is wrong and what would work, or
        /// <c>null</c> when the machine sees no reason to refuse the file.
        /// </returns>
        /// <remarks>
        /// A host asks this for every file it offers in a mount dialog, so an image the drive
        /// cannot read is marked and kept out of the drive instead of being mounted and then
        /// read by the guest as "not a disk". The Macintosh 128K and 512K answer here for an 800K
        /// image: their single-sided drive reads 400K disks only. The answer is advice, not a
        /// promise: a later <see cref="MountFile(string, int, string, bool)"/> may still refuse the file
        /// for a reason only the open file shows. The default sees no problem with any file.
        /// </remarks>
        string? MediaProblem(string slotId, int unit, string path) => null;

        /// <summary>
        /// Says, before a mount as a chosen kind of device, why a file cannot go into a unit;
        /// <c>null</c> when it can.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot, 0-based.
        /// </param>
        /// <param name="path">
        /// Path to the image file.
        /// </param>
        /// <param name="deviceType">
        /// Id of one of the slot's <see cref="StorageDeviceType"/>s, or <c>null</c> to let the machine
        /// choose from the file, as the mount itself does.
        /// </param>
        /// <returns>
        /// The reason in plain sentences, or <c>null</c>.
        /// </returns>
        string? MediaProblem(string slotId, int unit, string path, string? deviceType) => MediaProblem(slotId, unit, path);

        /// <summary>
        /// A warning about the media now in a unit, for the user to see after a mount that worked;
        /// <c>null</c> when there is nothing to say.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot, 0-based.
        /// </param>
        /// <returns>
        /// One or two plain sentences, or <c>null</c>.
        /// </returns>
        /// <remarks>
        /// Unlike <see cref="MediaProblem(string, int, string)"/>, which keeps a file out of the drive,
        /// this is about a file the machine took but cannot use in full. The PC/AT answers here for a
        /// hard disk file that matches no drive type exactly: the drive is given the smallest type that
        /// holds the file, and the part of that drive the file does not hold cannot be written. A host
        /// shows the answer next to the drive straight after the mount. The default has nothing to say.
        /// </remarks>
        string? MountNote(string slotId, int unit) => null;

        /// <summary>
        /// The kinds of new, empty disk image a unit of <paramref name="slotId"/> offers, the formatted kinds first.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <returns>
        /// The kinds; empty when the unit offers none (the default).
        /// </returns>
        /// <remarks>
        /// A new image is created as one of these kinds and never changes size afterwards. The PC/AT
        /// offers the drive types of the BIOS it has loaded. A floppy drive can offer the same disk
        /// formatted and unformatted.
        /// </remarks>
        IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit) => System.Array.Empty<StorageImageSize>();

        /// <summary>
        /// Creates a new, empty disk image file as exactly one of the kinds <see cref="GetImageSizes"/>
        /// lists that is made of zeros, raw or as a fixed VHD. The file is not mounted, and an existing
        /// file is never overwritten.
        /// </summary>
        /// <remarks>
        /// A kind that needs another maker is refused here: use the overload that takes the maker.
        /// </remarks>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <param name="sizeId">
        /// The id of one of the listed sizes.
        /// </param>
        /// <param name="path">
        /// The new file.
        /// </param>
        /// <param name="vhd">
        /// <c>true</c> for a fixed VHD (the disk bytes, then a 512-byte trailer with the geometry), <c>false</c> for a raw image.
        /// </param>
        /// <param name="problem">
        /// Why nothing was created, in plain words.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was created. The default creates nothing.
        /// </returns>
        bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, out string? problem)
        {
            problem = "this machine offers no sizes for a new disk";
            return false;
        }

        /// <summary>
        /// Creates a new, empty disk image file as exactly one of the kinds <see cref="GetImageSizes"/>
        /// lists. The file is not mounted, and an existing file is never overwritten.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <param name="sizeId">
        /// The id of one of the listed kinds.
        /// </param>
        /// <param name="path">
        /// The new file.
        /// </param>
        /// <param name="vhd">
        /// <c>true</c> for a fixed VHD (the disk bytes, then a 512-byte trailer with the geometry), <c>false</c> for a raw image.
        /// </param>
        /// <param name="maker">
        /// The host's maker for the kinds that are not made of zeros, or <c>null</c> when the host has none.
        /// </param>
        /// <param name="problem">
        /// Why nothing was created, in plain words.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was created. The default leaves the maker out and asks
        /// <see cref="CreateImage(string, int, string, string, bool, out string)"/>.
        /// </returns>
        bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, IStorageImageMaker? maker, out string? problem)
        {
            return CreateImage(slotId, unit, sizeId, path, vhd, out problem);
        }

        /// <summary>Unmount the media at the specified slot and unit. Returns <c>false</c> if nothing was mounted.</summary>
        bool Unmount(string slotId, int unit);

        /// <summary>Check whether a unit is currently mounted.</summary>
        bool IsMounted(string slotId, int unit);

        /// <summary>Get information about the currently mounted media, or <c>null</c> if nothing is mounted at this slot/unit.</summary>
        MountedMediaInfo? GetMountInfo(string slotId, int unit);

        /// <summary>
        /// Return the controller chip / object that owns
        /// <paramref name="slotId"/>, or <c>null</c> when the slot has no
        /// owning chip or no slot of that id is registered. Mirrors the
        /// legacy <c>MachineBase.GetController(controllerId)</c> surface
        /// from <c>Emulated.HW</c>: caller can downcast to the chip type
        /// it knows (e.g. <c>SunESPBoard</c>) for introspection that the
        /// uniform mount/unmount API doesn't cover.
        /// </summary>
        /// <param name="slotId">Slot identifier (e.g. <c>"scsi0"</c>, <c>"floppy0"</c>).</param>
        object? GetController(string slotId) => null;

        /// <summary>
        /// Auto-mount media from a directory using the machine's conventions.
        /// Scans subdirectories declared by <c>MediaDirectoryAttribute</c> for
        /// files matching the slot's <see cref="StorageSlotDescriptor.FileExtensions"/>
        /// and mounts them by convention (e.g. <c>Disk0.dsk</c> → unit 0).
        /// </summary>
        /// <param name="mediaDirectory">Root directory containing media subdirectories.</param>
        /// <returns>Number of images successfully mounted.</returns>
        int AutoMount(string mediaDirectory);
    }
}
