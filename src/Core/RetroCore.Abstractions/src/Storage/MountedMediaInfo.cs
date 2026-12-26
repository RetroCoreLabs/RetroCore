//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Information about a currently mounted media image in a storage slot.
    /// Returned by <see cref="IStorageMountable.GetMountInfo"/>.
    /// </summary>
    public readonly struct MountedMediaInfo
    {
        /// <summary>The slot this media is mounted in.</summary>
        public string SlotId { get; }

        /// <summary>Unit number within the slot (0-based).</summary>
        public int Unit { get; }

        /// <summary>Display name — typically the filename or a virtual name for in-memory images.</summary>
        public string Name { get; }

        /// <summary>Size of the mounted image in bytes, or <c>-1</c> if unknown.</summary>
        public long SizeBytes { get; }

        /// <summary>Whether the image was mounted read-only.</summary>
        public bool IsReadOnly { get; }

        /// <summary>
        /// Id of the device type the unit holds (see <see cref="StorageDeviceType"/>), or
        /// <c>null</c> for a slot whose units are all one kind of device.
        /// </summary>
        public string? DeviceType { get; }

        /// <summary>
        /// Id of the drive model the unit is (see <see cref="StorageDriveModel"/>), or <c>null</c>
        /// when the device type has no models.
        /// </summary>
        public string? DriveModel { get; }

        /// <summary>
        /// Creates a mounted-media info entry.
        /// </summary>
        /// <param name="slotId">
        /// The slot this media is mounted in.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot, 0-based.
        /// </param>
        /// <param name="name">
        /// Display name, typically the file name.
        /// </param>
        /// <param name="sizeBytes">
        /// Size of the image in bytes, or -1 when unknown.
        /// </param>
        /// <param name="isReadOnly">
        /// Whether the image was mounted read-only.
        /// </param>
        /// <param name="deviceType">
        /// The device type id the unit holds, or <c>null</c>.
        /// </param>
        /// <param name="driveModel">
        /// The drive model id the unit is, or <c>null</c>.
        /// </param>
        public MountedMediaInfo(string slotId, int unit, string name, long sizeBytes, bool isReadOnly, string? deviceType = null, string? driveModel = null)
        {
            DeviceType = deviceType;
            DriveModel = driveModel;
            SlotId = slotId;
            Unit = unit;
            Name = name;
            SizeBytes = sizeBytes;
            IsReadOnly = isReadOnly;
        }
    }
}
