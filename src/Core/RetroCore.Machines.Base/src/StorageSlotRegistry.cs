//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Lists the kinds of new, empty disk image a unit offers, in any order; <c>null</c> or empty when it offers none.
    /// </summary>
    /// <param name="unit">
    /// Unit number (0-based).
    /// </param>
    /// <returns>
    /// The kinds, or <c>null</c>.
    /// </returns>
    public delegate IReadOnlyList<StorageImageSize>? StorageImageSizesHandler(int unit);

    /// <summary>Named delegate for stream-based mount operations. The machine registers one per slot.</summary>
    /// <param name="unit">Unit number (0-based).</param>
    /// <param name="image">Stream containing the image data.</param>
    /// <param name="name">Display name.</param>
    /// <param name="readOnly">Whether to mount read-only.</param>
    /// <returns><c>true</c> if mounted successfully.</returns>
    public delegate bool StorageMountHandler(int unit, Stream image, string name, bool readOnly);

    /// <summary>Named delegate for file-path-based mount operations (optional override).</summary>
    public delegate bool StorageMountFileHandler(int unit, string path, bool readOnly);

    /// <summary>Named delegate for file-path mounts into a unit that holds a device of a chosen type.</summary>
    /// <param name="unit">Unit number (0-based).</param>
    /// <param name="path">Image file path.</param>
    /// <param name="readOnly">Whether to mount read-only.</param>
    /// <param name="deviceType">Id of one of the slot's <see cref="StorageDeviceType"/>s, already checked against the descriptor.</param>
    /// <param name="driveModel">
    /// Id of one of that type's <see cref="StorageDriveModel"/>s, already checked and defaulted
    /// against the descriptor, or <c>null</c> when the type has no models.
    /// </param>
    /// <returns><c>true</c> if mounted successfully.</returns>
    public delegate bool StorageMountTypedFileHandler(int unit, string path, bool readOnly, string deviceType, string? driveModel);

    /// <summary>
    /// Named delegate that describes the device a unit holds as label and value pairs.
    /// </summary>
    /// <param name="unit">
    /// Unit number, 0-based.
    /// </param>
    /// <returns>
    /// The pairs, or <c>null</c> when the unit holds nothing to describe.
    /// </returns>
    public delegate IReadOnlyList<KeyValuePair<string, string>>? StorageDescribeUnitHandler(int unit);

    /// <summary>Named delegate that picks the device type for a file when the caller did not choose one.</summary>
    /// <param name="path">Image file path.</param>
    /// <returns>Id of one of the slot's <see cref="StorageDeviceType"/>s.</returns>
    public delegate string StorageSuggestDeviceTypeHandler(string path);

    /// <summary>
    /// Named delegate that says, before a mount, why a file cannot go into a unit; <c>null</c> when it can.
    /// </summary>
    /// <param name="unit">
    /// Unit number within the slot, 0-based.
    /// </param>
    /// <param name="path">
    /// Path to the image file.
    /// </param>
    /// <returns>
    /// Plain sentences for the user, or <c>null</c> when the file is fine for this unit.
    /// </returns>
    public delegate string? StorageMediaProblemHandler(int unit, string path);

    /// <summary>
    /// Named delegate that gives a warning about the media now in a unit; <c>null</c> when there is none.
    /// </summary>
    /// <param name="unit">
    /// Unit number within the slot, 0-based.
    /// </param>
    /// <returns>
    /// Plain sentences for the user, or <c>null</c>.
    /// </returns>
    public delegate string? StorageMountNoteHandler(int unit);

    /// <summary>Named delegate for unmount operations.</summary>
    public delegate bool StorageUnmountHandler(int unit);

    /// <summary>Named delegate for mount-state queries.</summary>
    public delegate bool StorageIsMountedHandler(int unit);

    /// <summary>Named delegate for mount-info queries.</summary>
    public delegate MountedMediaInfo? StorageGetMountInfoHandler(int unit);

    /// <summary>
    /// Composable helper that manages storage slot registration and dispatch.
    /// Machines create a <see cref="StorageSlotRegistry"/> in their constructor,
    /// register each storage controller's slot with its mount/unmount delegates,
    /// and then delegate <see cref="IStorageMountable"/> methods to this registry.
    /// </summary>
    /// <remarks>
    /// <para>The registry owns no file handles — it dispatches to the machine's
    /// delegates which in turn call the chip-specific mount APIs. When a
    /// <see cref="StorageMountFileHandler"/> is not provided, the default
    /// implementation opens a <see cref="FileStream"/> and calls the
    /// stream-based handler.</para>
    /// </remarks>
    public sealed class StorageSlotRegistry
    {
        // Why the last image this registry tried to open could not be opened, and which image (MediaProblem).
        private string? _lastOpenProblemPath;
        private string? _lastOpenProblem;

        private readonly List<SlotEntry> _slots = new();

        /// <summary>
        /// Raised whenever the slot set or a mount changes — after a successful
        /// <see cref="RegisterSlot"/>, <see cref="UnregisterSlot"/>,
        /// <see cref="Mount"/>, <see cref="MountFile(string, int, string, bool)"/>, or <see cref="Unmount"/>.
        /// </summary>
        /// <remarks>
        /// <c>MachineBase</c> subscribes to this and re-raises it through its own
        /// <see cref="RetroCore.Abstractions.Storage.IStorageChangeNotifier"/>
        /// surface so hosts (the Avalonia <c>StorageWindow</c>, the CLI) can auto-refresh.
        /// The signal carries no payload — subscribers re-query the registry, which is
        /// authoritative.
        /// </remarks>
        public event StorageChangedHandler? StorageChanged;

        /// <summary>
        /// The machine class these slots belong to, or <c>null</c> when the registry stands alone (a unit test).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The folder rule reads the machine's <see cref="MediaDirectoryAttribute"/> declarations through it:
        /// a file in the machine's floppy folder never goes into a hard-disk drive, and a file in its
        /// hard-disk folder never goes into a floppy drive. <c>MachineBase</c> sets it in its constructor.
        /// </para>
        /// <para>
        /// Why the rule exists (2026-11-03): a floppy image in the PC/AT floppy folder was mounted as a hard
        /// disk, and the hard-disk code made the file ten megabytes long. The original floppy was gone until
        /// it was copied back from the source archive.
        /// </para>
        /// </remarks>
        public Type? MachineType { get; set; }

        /// <summary>Raise <see cref="StorageChanged"/> — invoked internally after every mutating operation.</summary>
        private void RaiseChanged()
        {
            StorageChanged?.Invoke();
        }

        /// <summary>
        /// Register a storage slot with its mount/unmount/query handlers.
        /// </summary>
        /// <param name="descriptor">Slot metadata (ID, category, max units, extensions).</param>
        /// <param name="mountHandler">Stream-based mount delegate (required).</param>
        /// <param name="mountFileHandler">File-path mount delegate (optional — default opens FileStream and calls <paramref name="mountHandler"/>).</param>
        /// <param name="unmountHandler">Unmount delegate (optional).</param>
        /// <param name="isMountedHandler">Mount-state query delegate (optional).</param>
        /// <param name="getMountInfoHandler">Mount-info query delegate (optional).</param>
        /// <param name="mountTypedFileHandler">
        /// File-path mount delegate that also takes the device type, for a slot whose descriptor
        /// lists <see cref="StorageSlotDescriptor.DeviceTypes"/>. Required for such a slot; when
        /// present, every file mount (typed or not) goes through it.
        /// </param>
        /// <param name="suggestDeviceTypeHandler">
        /// Picks the device type for a file when the caller did not choose one. Optional; without
        /// it the slot's first device type is used.
        /// </param>
        /// <param name="mediaProblemHandler">
        /// Says, before a mount, why a file cannot go into a unit (optional; a host asks it for every
        /// file it offers, see <see cref="MediaProblem(string, int, string)"/>). Without one every file is fine.
        /// </param>
        /// <param name="describeUnitHandler">
        /// Describes the device a unit holds, for a details view. Optional.
        /// </param>
        public void RegisterSlot(
            StorageSlotDescriptor descriptor,
            StorageMountHandler mountHandler,
            StorageMountFileHandler? mountFileHandler = null,
            StorageUnmountHandler? unmountHandler = null,
            StorageIsMountedHandler? isMountedHandler = null,
            StorageGetMountInfoHandler? getMountInfoHandler = null,
            StorageMountTypedFileHandler? mountTypedFileHandler = null,
            StorageSuggestDeviceTypeHandler? suggestDeviceTypeHandler = null,
            StorageDescribeUnitHandler? describeUnitHandler = null,
            StorageMediaProblemHandler? mediaProblemHandler = null)
        {
            if (descriptor.HasDeviceTypes && mountTypedFileHandler == null)
            {
                throw new ArgumentException(
                    "Slot '" + descriptor.SlotId + "' lists device types, so it needs a typed mount handler.",
                    nameof(mountTypedFileHandler));
            }

            _slots.Add(new SlotEntry
            {
                Descriptor = descriptor,
                MountStream = mountHandler,
                MountFile = mountFileHandler,
                MountTypedFile = mountTypedFileHandler,
                SuggestDeviceType = suggestDeviceTypeHandler,
                Unmount = unmountHandler,
                IsMounted = isMountedHandler,
                GetMountInfo = getMountInfoHandler,
                DescribeUnit = describeUnitHandler,
                MediaProblem = mediaProblemHandler,
                TrackedInfo = new MountedMediaInfo?[descriptor.MaxUnits],
                OwnedFiles = new FileStream?[descriptor.MaxUnits]
            });
            Logger.Log($"[Storage] Registered slot '{descriptor.SlotId}' ({descriptor.MediaCategory}, {descriptor.MaxUnits} units): {descriptor.Description}", Logger.LogLevel.Device);
            RaiseChanged();   // dynamic slot appeared — notify open views (IEC hot-attach)
        }

        /// <summary>
        /// Registers every slot a device bank describes, with each handler forwarding to that bank.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the one way a machine exposes storage that a separate component owns (the
        /// Commodore IEC drive bay, shared by the C64, the C128 and the Commodore LCD). The component
        /// implements <see cref="IStorageMountable"/>; the machine calls this once after building
        /// it. From then on the machine answers storage through <c>MachineBase</c> exactly like a
        /// machine that registered its slots by hand: the same slot list whatever type a caller
        /// holds the machine as, the same file checks, the same mount tracking and the same
        /// change signal.
        /// </para>
        /// <para>
        /// A slot id that is already registered is replaced, so calling this again after the
        /// component is rebuilt does not leave two slots behind. Folder mounts reach the component
        /// when its descriptor sets <see cref="StorageSlotDescriptor.SupportsFolderMount"/>; typed
        /// mounts reach it when the descriptor lists device types.
        /// </para>
        /// </remarks>
        /// <param name="provider">The component that owns the slots.</param>
        public void RegisterSlots(IStorageMountable provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }
            IReadOnlyList<StorageSlotDescriptor> slots = provider.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                StorageSlotDescriptor descriptor = slots[i];
                string id = descriptor.SlotId;
                UnregisterSlot(id);
                RegisterSlot(
                    descriptor,
                    mountHandler: (unit, image, name, readOnly) => provider.Mount(id, unit, image, name, readOnly),
                    mountFileHandler: (unit, path, readOnly) => provider.MountFile(id, unit, path, readOnly),
                    unmountHandler: unit => provider.Unmount(id, unit),
                    isMountedHandler: unit => provider.IsMounted(id, unit),
                    getMountInfoHandler: unit => provider.GetMountInfo(id, unit),
                    mountTypedFileHandler: descriptor.HasDeviceTypes
                        ? (unit, path, readOnly, deviceType, driveModel) => provider.MountFile(id, unit, path, readOnly, deviceType, driveModel)
                        : null,
                    suggestDeviceTypeHandler: descriptor.HasDeviceTypes
                        ? path => provider.SuggestDeviceType(id, path) ?? descriptor.DeviceTypes![0].Id
                        : null,
                    describeUnitHandler: unit => provider.DescribeUnit(id, unit),
                    mediaProblemHandler: (unit, path) => provider.MediaProblem(id, unit, path));
                // Asked each time: which sizes a unit offers follows the drive that is in it now.
                SetImageSizes(id, unit => provider.GetImageSizes(id, unit));
            }
        }

        /// <summary>
        /// Remove a slot previously registered via <see cref="RegisterSlot"/>. Returns
        /// <c>true</c> if the slot existed and was removed. Intended for the
        /// expansion-card teardown path — an <see cref="Expansion.IExpansionCard"/>
        /// that added slots during <c>Install</c> calls this in its <c>Uninstall</c>
        /// to drop them again.
        ///
        /// <para><b>Motherboard slots stay for the machine's lifetime:</b> use this
        /// only for slots added dynamically by an expansion card. Normal
        /// fixed-hardware slots should never be unregistered.</para>
        ///
        /// <para><b>Mounted media is NOT auto-unmounted.</b> If the slot has a unit
        /// mounted, the caller should <see cref="Unmount"/> it first (or accept that
        /// the underlying stream stays open until the image is GC'd). The registry
        /// has no file handles of its own.</para>
        /// </summary>
        /// <param name="slotId">Case-insensitive slot identifier.</param>
        /// <returns><c>true</c> if the slot existed and was removed.</returns>
        public bool UnregisterSlot(string slotId)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (string.Equals(_slots[i].Descriptor.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
                {
                    StorageSlotDescriptor removed = _slots[i].Descriptor;
                    // Files this registry opened for the slot's units are closed with the slot.
                    for (int u = 0; u < removed.MaxUnits; u++)
                    {
                        CloseOwnedFile(_slots[i], u);
                    }
                    _slots.RemoveAt(i);
                    Logger.Log($"[Storage] Unregistered slot '{removed.SlotId}' ({removed.MediaCategory})", Logger.LogLevel.Device);
                    RaiseChanged();   // dynamic slot removed — notify open views (IEC hot-detach)
                    return true;
                }
            }
            return false;
        }

        /// <summary>Get all registered slot descriptors.</summary>
        public IReadOnlyList<StorageSlotDescriptor> GetSlots()
        {
            StorageSlotDescriptor[] result = new StorageSlotDescriptor[_slots.Count];
            for (int i = 0; i < _slots.Count; i++)
                result[i] = _slots[i].Descriptor;
            return result;
        }

        /// <summary>Mount a media image from a Stream.</summary>
        public bool Mount(string slotId, int unit, Stream image, string name, bool readOnly)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return false;
            if (unit < 0 || unit >= entry.Descriptor.MaxUnits) return false;
            bool result = entry.MountStream(unit, image, name, readOnly);
            if (result)
            {
                // The new media replaced whatever the unit held, so a file this registry opened for
                // the old media is closed. The caller's stream stays the caller's.
                CloseOwnedFile(entry, unit);
                long size = 0;
                try { if (image.CanSeek) size = image.Length; } catch { }
                // A stream carries no file to judge, so on a slot with device types a stream
                // mount is the slot's first device type; the machine's stream handler mounts
                // that type.
                string? streamType = entry.Descriptor.HasDeviceTypes ? entry.Descriptor.DeviceTypes![0].Id : null;
                if (entry.TrackedInfo != null)
                    entry.TrackedInfo[unit] = new MountedMediaInfo(slotId, unit, name, size, readOnly, streamType);
                Logger.Log($"[Storage] Mounted {slotId}:{unit} '{name}' (stream, {(readOnly ? "RO" : "RW")})", Logger.LogLevel.Machine);
                RaiseChanged();
            }
            return result;
        }

        /// <summary>Mount a media image from a file path.</summary>
        /// <remarks>On a slot with device types the machine picks the type from the file.</remarks>
        public bool MountFile(string slotId, int unit, string path, bool readOnly)
            => MountFile(slotId, unit, path, readOnly, null);

        /// <summary>
        /// Says, before a mount, why a file cannot go into a unit of <paramref name="slotId"/>;
        /// <c>null</c> when it can, when the slot has no such check, or when the slot is unknown.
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
        /// The slot's plain-words reason, or <c>null</c>.
        /// </returns>
        public string? MediaProblem(string slotId, int unit, string path)
            => MediaProblem(slotId, unit, path, null);

        /// <summary>
        /// Says, before a mount as a chosen kind of device, why a file cannot go into a unit of
        /// <paramref name="slotId"/>; the same rule <see cref="MountFile(string, int, string, bool, string, string)"/> uses.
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
        /// Id of one of the slot's device types, or <c>null</c> to take the one the file suggests.
        /// </param>
        /// <returns>
        /// The slot's plain-words reason, or <c>null</c>.
        /// </returns>
        public string? MediaProblem(string slotId, int unit, string path, string? deviceType)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null || unit < 0 || unit >= entry.Descriptor.MaxUnits) return null;

            // The folder rule first: it holds for every slot, whatever the machine checks itself.
            string? folderProblem = WrongFolderProblem(entry, SlotCategoryFor(entry, deviceType ?? SuggestDeviceType(slotId, path)), path);
            if (folderProblem != null) return folderProblem;

            // The image could not be opened the last time it was tried (another writer has it).
            if (_lastOpenProblem != null && string.Equals(_lastOpenProblemPath, path, StringComparison.Ordinal)) return _lastOpenProblem;

            if (entry.MediaProblem == null) return null;
            return entry.MediaProblem(unit, path);
        }

        /// <summary>
        /// The device type a file would be mounted as on <paramref name="slotId"/> when the caller
        /// does not choose one; <c>null</c> for a slot without device types.
        /// </summary>
        /// <param name="slotId">Slot identifier.</param>
        /// <param name="path">Image file path.</param>
        /// <returns>A device type id, or <c>null</c>.</returns>
        public string? SuggestDeviceType(string slotId, string path)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null || !entry.Descriptor.HasDeviceTypes) return null;
            if (entry.SuggestDeviceType != null) return entry.SuggestDeviceType(path);
            return entry.Descriptor.DeviceTypes![0].Id;
        }

        /// <summary>
        /// Gives a slot the list of kinds of new disk image its units offer, for
        /// <see cref="CreateImage(string, int, string, string, bool, IStorageImageMaker, out string)"/>.
        /// </summary>
        /// <remarks>
        /// A machine calls this next to the call that registers the slot. A kind is a size of
        /// unformatted hard disk, an unformatted floppy, or a formatted disk from a layout; see
        /// <see cref="StorageImageSize"/>.
        /// </remarks>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="handler">
        /// Lists the kinds for a unit; asked each time, so it can follow a BIOS loaded after the slot was made.
        /// </param>
        /// <returns>
        /// <c>true</c> when the slot exists.
        /// </returns>
        public bool SetImageSizes(string slotId, StorageImageSizesHandler handler)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return false;
            entry.ImageSizes = handler ?? throw new ArgumentNullException(nameof(handler));
            return true;
        }

        /// <summary>
        /// Gives <paramref name="slotId"/> a warning about the media in a unit, for the user to see after a mount.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="handler">
        /// Gives the warning for a unit, or <c>null</c> when there is none.
        /// </param>
        /// <returns>
        /// <c>true</c> when the slot exists.
        /// </returns>
        public bool SetMountNote(string slotId, StorageMountNoteHandler handler)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return false;
            entry.MountNote = handler ?? throw new ArgumentNullException(nameof(handler));
            return true;
        }

        /// <summary>
        /// The warning about the media in a unit of <paramref name="slotId"/>; <c>null</c> when there is
        /// none, when the slot gives none, or when the slot is unknown.
        /// </summary>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <returns>
        /// The warning, or <c>null</c>.
        /// </returns>
        public string? MountNote(string slotId, int unit)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null || entry.MountNote == null || unit < 0 || unit >= entry.Descriptor.MaxUnits) return null;
            return entry.MountNote(unit);
        }

        /// <summary>
        /// The kinds of new, empty disk image a unit of <paramref name="slotId"/> offers; empty when it
        /// offers none or the slot is unknown.
        /// </summary>
        /// <remarks>
        /// The formatted kinds come first, then the unformatted ones; within each group the order is
        /// the machine's own. Every list a user sees, in a window or from a command, is this list.
        /// </remarks>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <returns>
        /// The kinds.
        /// </returns>
        public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null || entry.ImageSizes == null || unit < 0 || unit >= entry.Descriptor.MaxUnits)
            {
                return Array.Empty<StorageImageSize>();
            }
            return FormattedFirst(entry.ImageSizes(unit) ?? Array.Empty<StorageImageSize>());
        }

        /// <summary>
        /// Creates a new, empty disk image file as exactly one of the kinds a unit offers that is made
        /// of zeros. The file is made at its full size at once and is never grown afterwards. It is not mounted.
        /// </summary>
        /// <remarks>
        /// The same as <see cref="CreateImage(string, int, string, string, bool, IStorageImageMaker, out string)"/>
        /// with no maker from the host: a kind that needs one is refused.
        /// </remarks>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <param name="sizeId">
        /// The id of one of the kinds <see cref="GetImageSizes"/> lists, matched ignoring case.
        /// </param>
        /// <param name="path">
        /// The new file.
        /// </param>
        /// <param name="vhd">
        /// <c>true</c> for a fixed VHD, <c>false</c> for a raw image.
        /// </param>
        /// <param name="problem">
        /// Why nothing was created, in plain words, when the result is <c>false</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was created.
        /// </returns>
        public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, out string? problem)
        {
            return CreateImage(slotId, unit, sizeId, path, vhd, null, out problem);
        }

        /// <summary>
        /// Creates a new, empty disk image file as exactly one of the kinds a unit offers. The file is
        /// made at its full size at once and is never grown afterwards. It is not mounted.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Who writes the file follows the kind's maker (<see cref="StorageImageSize.Maker"/>):
        ///  - <see cref="StorageImageSize.ZerosMaker"/>: this class. A raw image holds the disk's bytes, all zero, and nothing else. A fixed VHD holds the same bytes followed by a 512-byte trailer that records the size and geometry (see <see cref="FixedVhd"/>).
        ///  - <see cref="StorageImageSize.DskContainerMaker"/>: this class too. The file is the <c>.dsk</c> container of a disk that was never formatted (see <see cref="CpcDiskImage.NewUnformatted"/>).
        ///  - every other maker: <paramref name="maker"/>, which the host hands in. The file must come out at exactly the size the kind declares, or it is taken away again.
        /// </para>
        /// <para>
        /// The checks are the same for every maker. The folder rule holds here too: a new hard disk
        /// is not created in the floppy folder. An existing file is never overwritten.
        /// </para>
        /// </remarks>
        /// <param name="slotId">
        /// Slot identifier.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <param name="sizeId">
        /// The id of one of the kinds <see cref="GetImageSizes"/> lists, matched ignoring case.
        /// </param>
        /// <param name="path">
        /// The new file.
        /// </param>
        /// <param name="vhd">
        /// <c>true</c> for a fixed VHD, <c>false</c> for a raw image. Only a kind of zeros with cylinders, heads and sectors can be a VHD.
        /// </param>
        /// <param name="maker">
        /// The host's maker for the kinds that are not made of zeros, or <c>null</c> when the host has none.
        /// </param>
        /// <param name="problem">
        /// Why nothing was created, in plain words, when the result is <c>false</c>.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was created.
        /// </returns>
        public bool CreateImage(string slotId, int unit, string sizeId, string path, bool vhd, IStorageImageMaker? maker, out string? problem)
        {
            problem = null;
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null)
            {
                problem = $"there is no slot '{slotId}'";
                return false;
            }

            IReadOnlyList<StorageImageSize> sizes = GetImageSizes(slotId, unit);
            if (sizes.Count == 0)
            {
                problem = $"{entry.Descriptor.Description} offers no sizes for a new disk";
                return false;
            }

            int found = -1;
            for (int i = 0; i < sizes.Count; i++)
            {
                if (string.Equals(sizes[i].Id, sizeId, StringComparison.OrdinalIgnoreCase)) { found = i; break; }
            }
            if (found < 0)
            {
                problem = $"{entry.Descriptor.Description} has no disk size '{sizeId}'";
                return false;
            }
            StorageImageSize size = sizes[found];
            if (size.FileExtension != null && !path.EndsWith(size.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                problem = $"the name of a new disk for this drive must end in {size.FileExtension}";
                return false;
            }
            bool zeros = size.Maker == StorageImageSize.ZerosMaker;
            if (vhd && (!zeros || !size.HasGeometry))
            {
                problem = "this drive takes no VHD file";
                return false;
            }
            bool container = size.Maker == StorageImageSize.DskContainerMaker;
            byte[] containerFile = Array.Empty<byte>();
            if (container && (!CpcDiskImage.TryNewUnformatted(in size, out containerFile) || containerFile.Length != size.Bytes))
            {
                // A fault of the program too: the numbers the machine declares give no file, or a
                // file of another size than it declares.
                problem = $"this program cannot make '{size.DisplayName}' (maker '{size.Maker}', '{size.MakerOption}')";
                return false;
            }
            if (!zeros && !container && (maker == null || !maker.Knows(in size)))
            {
                // A fault of the program, not of the user: the machine declares a kind that the host's
                // maker does not have. The test over all machines holds that this cannot happen there.
                problem = $"this program cannot make '{size.DisplayName}' (maker '{size.Maker}', '{size.MakerOption}')";
                return false;
            }

            string? wrongFolder = WrongFolderProblem(entry, entry.Descriptor.MediaCategory, path);
            if (wrongFolder != null)
            {
                problem = wrongFolder;
                return false;
            }
            if (File.Exists(path) || Directory.Exists(path))
            {
                problem = $"'{path}' already exists, and an existing file is never overwritten";
                return false;
            }

            try
            {
                string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                if (container)
                {
                    using FileStream fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    fs.Write(containerFile, 0, containerFile.Length);
                }
                else if (!zeros)
                {
                    if (!MakeWithHostMaker(maker!, in size, path, out problem))
                    {
                        return false;
                    }
                }
                else if (vhd)
                {
                    FixedVhd.Create(path, size.Cylinders, size.Heads, size.SectorsPerTrack);
                }
                else
                {
                    using FileStream fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    fs.SetLength(size.Bytes);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                problem = $"the file could not be created: {ex.Message}";
                return false;
            }

            Logger.Log($"[Storage] Created {(!zeros ? (size.IsFormatted ? "formatted" : "unformatted") : vhd ? "fixed VHD" : "raw")} disk '{path}': {size.DisplayName}, "
                + (size.HasGeometry ? $"{size.Cylinders} cylinders, {size.Heads} heads, {size.SectorsPerTrack} sectors per track, " : string.Empty)
                + $"{size.Bytes} bytes", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Mount a media image from a file path, into a unit holding a device of
        /// <paramref name="deviceType"/> on a slot with device types.
        /// </summary>
        /// <param name="slotId">Slot identifier.</param>
        /// <param name="unit">Unit number.</param>
        /// <param name="path">Image file path.</param>
        /// <param name="readOnly">Whether to mount read-only.</param>
        /// <param name="deviceType">Device type id, or <c>null</c> to let the machine choose from the file. Must be <c>null</c> on a slot without device types.</param>
        /// <returns><c>true</c> if mounted successfully.</returns>
        public bool MountFile(string slotId, int unit, string path, bool readOnly, string? deviceType)
            => MountFile(slotId, unit, path, readOnly, deviceType, null);

        /// <summary>
        /// Mounts a file into a unit as the chosen device type and drive model. The type is checked
        /// against the slot's device types and the model against that type's models; a <c>null</c>
        /// model becomes the type's default model.
        /// </summary>
        /// <param name="slotId">
        /// The slot.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <param name="path">
        /// Image file path.
        /// </param>
        /// <param name="readOnly">
        /// Whether to mount read-only.
        /// </param>
        /// <param name="deviceType">
        /// A device type id, or <c>null</c> to pick one from the file.
        /// </param>
        /// <param name="driveModel">
        /// A drive model id of that type, or <c>null</c> for the type's default.
        /// </param>
        /// <returns>
        /// <c>true</c> when mounted.
        /// </returns>
        public bool MountFile(string slotId, int unit, string path, bool readOnly, string? deviceType, string? driveModel)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return false;
            if (unit < 0 || unit >= entry.Descriptor.MaxUnits) return false;

            string? chosenType = null;
            string? chosenModel = null;
            if (entry.Descriptor.HasDeviceTypes)
            {
                chosenType = deviceType ?? SuggestDeviceType(slotId, path);
                if (chosenType == null || !entry.Descriptor.TryGetDeviceType(chosenType, out StorageDeviceType known))
                {
                    Logger.Log($"[Storage] Slot '{slotId}' has no device type '{chosenType}'.", Logger.LogLevel.Warning);
                    return false;
                }

                chosenType = known.Id;
                if (known.HasModels)
                {
                    chosenModel = driveModel ?? known.DefaultModelId;
                    if (chosenModel == null || !known.TryGetModel(chosenModel, out StorageDriveModel knownModel))
                    {
                        Logger.Log($"[Storage] Device type '{chosenType}' on slot '{slotId}' has no drive model '{chosenModel}'.", Logger.LogLevel.Warning);
                        return false;
                    }
                    chosenModel = knownModel.Id;
                }
                else if (driveModel != null)
                {
                    Logger.Log($"[Storage] Device type '{chosenType}' on slot '{slotId}' has no drive models; '{driveModel}' cannot be chosen.", Logger.LogLevel.Warning);
                    return false;
                }
            }
            else if (deviceType != null || driveModel != null)
            {
                Logger.Log($"[Storage] Slot '{slotId}' has no device types; '{deviceType ?? driveModel}' cannot be chosen.", Logger.LogLevel.Warning);
                return false;
            }

            // The folder rule: a file in the floppy folder never goes into a hard-disk drive, and the other
            // way round. The drive kind is the chosen device type's (a SCSI unit can be a disk, a tape or a
            // CD-ROM), or the slot's own when it has no device types.
            string? wrongFolder = WrongFolderProblem(entry, SlotCategoryFor(entry, chosenType), path);
            if (wrongFolder != null)
            {
                Logger.Log($"[Storage] Mount refused: {wrongFolder}", Logger.LogLevel.Warning);
                return false;
            }

            // A slot that takes folders (the Commodore drives serve a host folder as a disk) accepts an
            // existing folder, and only through the machine's file handler: a folder has no stream.
            bool isFolder = entry.Descriptor.SupportsFolderMount && entry.MountFile != null && Directory.Exists(path);
            // A slot that records (a cassette) may be pointed at a file that does not exist yet; its machine creates
            // the file on the first write. Every other slot needs the file to exist.
            bool newFile = !isFolder && !File.Exists(path);
            if (newFile && !(entry.Descriptor.AllowsNewFile && entry.MountFile != null))
            {
                Logger.Log($"[Storage] File not found: {path}", Logger.LogLevel.Warning);
                return false;
            }

            bool result;
            FileStream? opened = null;
            if (chosenType != null)
            {
                result = entry.MountTypedFile!(unit, path, readOnly, chosenType, chosenModel);
            }
            else if (entry.MountFile != null)
            {
                result = entry.MountFile(unit, path, readOnly);
            }
            else
            {
                // The slot takes streams only, so the registry opens the file and OWNS that stream: a
                // handler may copy the bytes out or keep reading the stream later, so it cannot be
                // closed here. It is closed when the unit is ejected, when other media goes into the
                // unit, or when the slot is removed. Before 2026-10-31 it was never closed, so an
                // ejected tape or disk stayed locked on the host until the process ended.
                // A read-only mount must not refuse to share with a process that has the image open
                // for writing (the RetroCore desktop app while the tests run, for one); a writable
                // mount keeps other writers out: the one-writer rule of DiskImageFile, which also
                // locks the image on Linux. A refusal is kept for MediaProblem, so the reason reaches
                // the person instead of only the log.
                FileStream fs;
                try
                {
                    fs = DiskImageFile.Open(path, readOnly);
                }
                catch (DiskImageInUseException ex)
                {
                    _lastOpenProblemPath = path;
                    _lastOpenProblem = ex.Message;
                    Logger.Log($"[Storage] Mount refused: {ex.Message}", Logger.LogLevel.Warning);
                    return false;
                }
                result = entry.MountStream(unit, fs, Path.GetFileName(path), readOnly);
                if (result) opened = fs;
                else fs.Dispose();
            }

            if (result)
            {
                CloseOwnedFile(entry, unit);
                if (opened != null && entry.OwnedFiles != null)
                {
                    entry.OwnedFiles[unit] = opened;
                }
                // Record the mount in the registry's own tracking so
                // IsMounted / GetMountInfo work even when the machine
                // hasn't supplied query-side handlers.
                long size = 0;
                try { if (!newFile && !isFolder) size = new FileInfo(path).Length; } catch { }
                if (entry.TrackedInfo != null)
                    entry.TrackedInfo[unit] = new MountedMediaInfo(slotId, unit, Path.GetFileName(path), size, readOnly, chosenType, chosenModel);
                Logger.Log($"[Storage] Mounted {slotId}:{unit} '{Path.GetFileName(path)}' ({(readOnly ? "RO" : "RW")}"
                    + (chosenType != null ? ", " + chosenType : string.Empty)
                    + (chosenModel != null ? " " + chosenModel : string.Empty) + ")", Logger.LogLevel.Machine);
                RaiseChanged();
            }
            return result;
        }

        /// <summary>Unmount the media at the specified slot and unit.</summary>
        public bool Unmount(string slotId, int unit)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return false;
            bool result = entry.Unmount != null ? entry.Unmount(unit) : true;
            if (result && entry.TrackedInfo != null && unit >= 0 && unit < entry.TrackedInfo.Length)
                entry.TrackedInfo[unit] = null;
            if (result)
                CloseOwnedFile(entry, unit);
            if (result)
                RaiseChanged();
            return result;
        }

        /// <summary>Check whether a unit is currently mounted.</summary>
        public bool IsMounted(string slotId, int unit)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return false;
            // Prefer the machine's custom handler when supplied — it
            // reflects the true hardware state (e.g. floppy-motor ready).
            // Fall back to the registry's own tracking otherwise.
            if (entry.IsMounted != null) return entry.IsMounted(unit);
            if (entry.TrackedInfo != null && unit >= 0 && unit < entry.TrackedInfo.Length)
                return entry.TrackedInfo[unit].HasValue;
            return false;
        }

        /// <summary>Get mount info for a specific unit.</summary>
        public MountedMediaInfo? GetMountInfo(string slotId, int unit)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null) return null;
            if (entry.GetMountInfo != null) return entry.GetMountInfo(unit);
            if (entry.TrackedInfo != null && unit >= 0 && unit < entry.TrackedInfo.Length)
                return entry.TrackedInfo[unit];
            return null;
        }

        /// <summary>
        /// Describes the device a unit holds, through the slot's describe handler.
        /// </summary>
        /// <param name="slotId">
        /// The slot.
        /// </param>
        /// <param name="unit">
        /// Unit number, 0-based.
        /// </param>
        /// <returns>
        /// Label and value pairs, or <c>null</c> when the slot has no describe handler or the unit
        /// holds nothing to describe.
        /// </returns>
        public IReadOnlyList<KeyValuePair<string, string>>? DescribeUnit(string slotId, int unit)
        {
            SlotEntry? entry = FindSlot(slotId);
            if (entry == null || entry.DescribeUnit == null) return null;
            if (unit < 0 || unit >= entry.Descriptor.MaxUnits) return null;
            return entry.DescribeUnit(unit);
        }

        /// <summary>
        /// Return the controller chip / object behind <paramref name="slotId"/>
        /// (the <see cref="StorageSlotDescriptor.Controller"/> field on the
        /// descriptor the machine registered). <c>null</c> when no such slot
        /// exists or the descriptor declared no controller back-reference.
        /// Mirrors the legacy <c>MachineBase.GetController(controllerId)</c>
        /// surface in <c>Emulated.HW</c>.
        /// </summary>
        public object? GetController(string slotId)
        {
            SlotEntry? entry = FindSlot(slotId);
            return entry?.Descriptor.Controller;
        }

        /// <summary>Auto-mounts every recognised file under <paramref name="mediaDirectory"/> into the matching storage slot.</summary>
        /// <remarks>
        /// Reads <see cref="MediaDirectoryAttribute"/> declarations off <paramref name="machineType"/> to know
        /// which subfolders to scan, then picks files whose name matches the slot's unit-numbered convention
        /// (<c>Disk0.dsk</c>, <c>HD1.img</c>, etc.) and whose extension is in the slot's allowed list. Missing
        /// folders are silently skipped — the method returns 0 instead of throwing.
        /// </remarks>
        /// <param name="mediaDirectory">Absolute path to the machine's media root (typically resolved via <c>RetroCorePaths.GetMachineMediaRoot</c>).</param>
        /// <param name="machineType">Concrete machine type whose <see cref="MediaDirectoryAttribute"/>s drive folder discovery.</param>
        /// <returns>Number of files successfully mounted across all slots.</returns>
        public int AutoMount(string mediaDirectory, Type machineType)
        {
            if (!Directory.Exists(mediaDirectory)) return 0;

            int mounted = 0;
            MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(machineType);

            for (int s = 0; s < _slots.Count; s++)
            {
                SlotEntry entry = _slots[s];
                StorageSlotDescriptor desc = entry.Descriptor;

                string? subDir = FindMediaSubDir(attrs, desc.MediaCategory);
                if (subDir == null) continue;

                string fullDir = Path.Combine(mediaDirectory, subDir);
                if (!Directory.Exists(fullDir)) continue;

                for (int unit = 0; unit < desc.MaxUnits; unit++)
                {
                    for (int ext = 0; ext < desc.FileExtensions.Length; ext++)
                    {
                        string[] prefixes = GetConventionPrefixes(desc.MediaCategory);
                        for (int p = 0; p < prefixes.Length; p++)
                        {
                            string fileName = $"{prefixes[p]}{unit}{desc.FileExtensions[ext]}";
                            string filePath = Path.Combine(fullDir, fileName);
                            if (File.Exists(filePath))
                            {
                                bool ok = MountFile(desc.SlotId, unit, filePath, readOnly: false);
                                if (ok) mounted++;
                                break;
                            }
                        }
                    }
                }
            }

            return mounted;
        }

        private SlotEntry? FindSlot(string slotId)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (string.Equals(_slots[i].Descriptor.SlotId, slotId, StringComparison.OrdinalIgnoreCase))
                    return _slots[i];
            }
            return null;
        }

        // The drive kind a mount goes into: the device type's when one is chosen, else the slot's.
        private static MachineMediaType SlotCategoryFor(SlotEntry entry, string? deviceType)
        {
            if (deviceType != null && entry.Descriptor.TryGetDeviceType(deviceType, out StorageDeviceType known))
            {
                return known.MediaCategory;
            }
            return entry.Descriptor.MediaCategory;
        }

        // The media kinds the folder rule keeps apart. Each one is a different kind of drive, and an image
        // made for one is not an image for another.
        private static bool IsDriveMedia(MachineMediaType type)
        {
            switch (type)
            {
                case MachineMediaType.Disks:
                case MachineMediaType.HardDisks:
                case MachineMediaType.OpticalDisks:
                case MachineMediaType.Tapes:
                    return true;
                default:
                    return false;
            }
        }

        // Plain words for a media kind, for the refusal text.
        private static string DriveMediaWords(MachineMediaType type)
        {
            switch (type)
            {
                case MachineMediaType.Disks: return "floppy disks";
                case MachineMediaType.HardDisks: return "hard disks";
                case MachineMediaType.OpticalDisks: return "CD-ROMs";
                case MachineMediaType.Tapes: return "tapes";
                default: return type.ToString();
            }
        }

        /// <summary>
        /// Says why a file may not go into a drive of <paramref name="category"/> because of the folder it
        /// is in; <c>null</c> when the folder is right, or is not one of the machine's media folders.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The folder is the one right after the last <c>Media</c> folder in the path (any case, so a
        /// repository's <c>media/Disks</c> test folder counts too). It is looked up in the machine's
        /// <see cref="MediaDirectoryAttribute"/> declarations, longest folder path first, so a machine that
        /// declares <c>Drives/8</c> or a folder of its own naming is read correctly. A folder the machine
        /// does not declare falls back to the standard names, which are the media type names
        /// (<c>Disks</c>, <c>HardDisks</c>, <c>OpticalDisks</c>, <c>Tapes</c>).
        /// </para>
        /// <para>
        /// A file outside any <c>Media</c> folder (a download folder, a temporary copy) is not checked:
        /// nothing says what it is.
        /// </para>
        /// </remarks>
        /// <param name="entry">
        /// The slot.
        /// </param>
        /// <param name="category">
        /// The kind of drive the file would go into.
        /// </param>
        /// <param name="path">
        /// The file or folder being mounted.
        /// </param>
        /// <returns>
        /// The reason in plain words, or <c>null</c>.
        /// </returns>
        private string? WrongFolderProblem(SlotEntry entry, MachineMediaType category, string path)
        {
            if (!IsDriveMedia(category) || string.IsNullOrEmpty(path)) return null;

            string full;
            try { full = Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                // A path the host cannot even resolve is refused later as "file not found"; no folder to judge.
                return null;
            }

            // The folders of the path. A mounted folder (the Commodore drives serve one) is itself a folder of
            // the path; for a file, only the folders that hold it count.
            string? holder = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(holder)) return null;
            string[] parts = holder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);

            int media = -1;
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                if (string.Equals(parts[i], "Media", StringComparison.OrdinalIgnoreCase)) { media = i; break; }
            }
            if (media < 0 || media == parts.Length - 1) return null;

            // Which media kind the machine declares for the folder the file is in. The longest declared
            // folder path that matches wins; when two declarations of that length name different kinds, a
            // drive of either kind is allowed (that is the machine's own declaration, not this rule's call).
            bool found = false;
            bool allowed = false;
            int bestLength = 0;
            MachineMediaType folderType = category;
            string folderName = parts[media + 1];
            if (MachineType != null)
            {
                MediaDirectoryAttribute[] attrs = MediaDirectoryAttribute.ForMachine(MachineType);
                for (int a = 0; a < attrs.Length; a++)
                {
                    if (!IsDriveMedia(attrs[a].MediaType) || string.IsNullOrEmpty(attrs[a].SubPath)) continue;
                    string[] sub = attrs[a].SubPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                    if (sub.Length == 0 || media + sub.Length >= parts.Length) continue;
                    bool match = true;
                    for (int k = 0; k < sub.Length; k++)
                    {
                        if (!string.Equals(parts[media + 1 + k], sub[k], StringComparison.OrdinalIgnoreCase)) { match = false; break; }
                    }
                    if (!match || sub.Length < bestLength) continue;
                    if (sub.Length > bestLength)
                    {
                        bestLength = sub.Length;
                        allowed = false;
                    }
                    found = true;
                    if (attrs[a].MediaType == category) allowed = true;
                    else if (!allowed) folderType = attrs[a].MediaType;
                }
            }

            if (!found)
            {
                // Not declared by the machine: the standard folder names are the media type names. A number
                // is not a name (Enum.TryParse would read "3" as the fourth media type).
                if (int.TryParse(folderName, out _)
                    || !Enum.TryParse(folderName, true, out MachineMediaType standard) || !IsDriveMedia(standard))
                {
                    return null;
                }
                if (standard == category) return null;
                folderType = standard;
            }
            else if (allowed)
            {
                return null;
            }

            return $"'{Path.GetFileName(full)}' is in the '{folderName}' folder, which holds {DriveMediaWords(folderType)}, "
                + $"so it cannot go into {entry.Descriptor.Description} (a drive for {DriveMediaWords(category)}). "
                + $"If the file really is one of the {DriveMediaWords(category)}, move it to that folder first.";
        }

        // The list with the formatted kinds first and the unformatted ones after them, each group in
        // the order the machine gave (Ronny, 2 January 2027: "Both, formatted first"). A list that is
        // already in that order, which every list of hard disk sizes is, comes back as it is.
        private static IReadOnlyList<StorageImageSize> FormattedFirst(IReadOnlyList<StorageImageSize> kinds)
        {
            bool unformattedSeen = false;
            bool outOfOrder = false;
            for (int i = 0; i < kinds.Count; i++)
            {
                if (!kinds[i].IsFormatted)
                {
                    unformattedSeen = true;
                }
                else if (unformattedSeen)
                {
                    outOfOrder = true;
                    break;
                }
            }
            if (!outOfOrder) return kinds;

            StorageImageSize[] ordered = new StorageImageSize[kinds.Count];
            int next = 0;
            for (int i = 0; i < kinds.Count; i++)
            {
                if (kinds[i].IsFormatted) ordered[next++] = kinds[i];
            }
            for (int i = 0; i < kinds.Count; i++)
            {
                if (!kinds[i].IsFormatted) ordered[next++] = kinds[i];
            }
            return ordered;
        }

        // Lets the host's maker fill a new file. The file is made here with CreateNew, so it is this
        // call's own file; when the maker fails, or writes another size than the kind declares, the
        // file is taken away again and nothing half-made is left for a drive to mount.
        private static bool MakeWithHostMaker(IStorageImageMaker maker, in StorageImageSize kind, string path, out string? problem)
        {
            bool made;
            long written;
            using (FileStream fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                made = maker.Make(in kind, fs, out problem);
                fs.Flush();
                written = fs.Length;
            }
            if (made && written != kind.Bytes)
            {
                made = false;
                problem = $"the maker wrote {written} bytes for '{kind.DisplayName}', which is declared as {kind.Bytes} bytes";
            }
            if (!made)
            {
                File.Delete(path);
                problem ??= "the maker gave no reason";
            }
            return made;
        }

        private static string? FindMediaSubDir(MediaDirectoryAttribute[] attrs, MachineMediaType category)
        {
            for (int i = 0; i < attrs.Length; i++)
            {
                if (attrs[i].MediaType == category)
                    return attrs[i].SubPath;
            }
            return null;
        }

        private static string[] GetConventionPrefixes(MachineMediaType category)
        {
            switch (category)
            {
                case MachineMediaType.Disks: return new[] { "Disk", "Floppy", "FD" };
                case MachineMediaType.HardDisks: return new[] { "HD", "HDD", "HardDisk" };
                case MachineMediaType.Tapes: return new[] { "Tape", "MT" };
                case MachineMediaType.OpticalDisks: return new[] { "CD", "DVD", "Disc" };
                case MachineMediaType.Cartridges: return new[] { "Cart", "Cartridge" };
                default: return new[] { "Media" };
            }
        }

        // Close and forget the file this registry opened for a unit, if it opened one.
        private static void CloseOwnedFile(SlotEntry entry, int unit)
        {
            FileStream?[]? owned = entry.OwnedFiles;
            if (owned == null || unit < 0 || unit >= owned.Length || owned[unit] == null)
            {
                return;
            }
            owned[unit]!.Dispose();
            owned[unit] = null;
        }

        private sealed class SlotEntry
        {
            public StorageSlotDescriptor Descriptor;
            public StorageMountHandler MountStream = null!;
            public StorageMountFileHandler? MountFile;
            public StorageMountTypedFileHandler? MountTypedFile;
            public StorageSuggestDeviceTypeHandler? SuggestDeviceType;
            public StorageUnmountHandler? Unmount;
            public StorageIsMountedHandler? IsMounted;
            public StorageGetMountInfoHandler? GetMountInfo;
            public StorageDescribeUnitHandler? DescribeUnit;
            public StorageMediaProblemHandler? MediaProblem;
            public StorageImageSizesHandler? ImageSizes;
            public StorageMountNoteHandler? MountNote;

            // Auto-tracked mount state — used as fallback when the slot
            // doesn't supply IsMounted / GetMountInfo handlers. Populated
            // by Mount / MountFile after the custom mount delegate
            // succeeds, cleared by Unmount. Most machines don't bother
            // writing the query handlers because the file-name / size
            // info the registry captures is already correct.
            public MountedMediaInfo?[]? TrackedInfo;

            // The file stream the registry opened for each unit when the slot takes streams only
            // (MountFile with no file handler). Owned here; see CloseOwnedFile.
            public FileStream?[]? OwnedFiles;
        }
    }
}
