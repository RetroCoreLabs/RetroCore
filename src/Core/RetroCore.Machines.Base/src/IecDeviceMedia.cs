//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// What is in a device on a serial bus: its disk, and where the machine keeps that disk's place.
    /// One answer for the devices window, the serial bus window and the commands.
    /// </summary>
    public sealed class IecDeviceMedia
    {
        private IecDeviceMedia(IecDeviceKindInfo? kind)
        {
            Kind = kind;
            Text = string.Empty;
        }

        /// <summary>Gets what sort of device it is, or null when the machine does not list its kind.</summary>
        public IecDeviceKindInfo? Kind { get; }

        /// <summary>Gets whether a disk can be put into it.</summary>
        public bool TakesDisk => Kind != null && Kind.HasRemovableDisk;

        /// <summary>Gets whether a disk is in it.</summary>
        public bool IsMounted { get; private set; }

        /// <summary>Gets the disk's name, or in words why there is none.</summary>
        public string Text { get; private set; }

        /// <summary>Gets the storage slot of the machine's drives, or null when it has none.</summary>
        public string? SlotId { get; private set; }

        /// <summary>Gets the drive's place in that slot.</summary>
        public int Unit { get; private set; }

        /// <summary>Reads what is in a device.</summary>
        /// <param name="bus">The machine, for its kinds of devices.</param>
        /// <param name="storage">The machine, for its disks; null when it takes none.</param>
        /// <param name="device">The device.</param>
        /// <returns>What is in it.</returns>
        public static IecDeviceMedia Of(IIecBusMachine bus, IStorageMountable? storage, IecDeviceSlotInfo device)
        {
            // The device KIND says what sits here, not the number: a CMD HD is a drive on any number
            // from 8 to 30, with a disk of its own that is never put in or taken out.
            IecDeviceMedia media = new IecDeviceMedia(FindKind(bus, device.KindId))
            {
                SlotId = FindDiskSlot(storage),
                Unit = device.DeviceNumber - 8,
            };
            if (!media.TakesDisk)
            {
                bool isDrive = media.Kind != null && media.Kind.Category == IecDeviceCategory.Drive;
                media.Text = isDrive ? "its own hard disk, nothing to mount" : "captured output";
                return media;
            }
            MountedMediaInfo? mounted = media.SlotId != null ? storage!.GetMountInfo(media.SlotId, media.Unit) : null;
            media.IsMounted = mounted.HasValue;
            media.Text = mounted.HasValue ? mounted.Value.Name : "(empty)";
            return media;
        }

        private static IecDeviceKindInfo? FindKind(IIecBusMachine bus, string kindId)
        {
            IReadOnlyList<IecDeviceKindInfo> kinds = bus.AvailableIecKinds;
            for (int i = 0; i < kinds.Count; i++)
            {
                if (string.Equals(kinds[i].KindId, kindId, StringComparison.Ordinal))
                {
                    return kinds[i];
                }
            }
            return null;
        }

        private static string? FindDiskSlot(IStorageMountable? storage)
        {
            if (storage == null)
            {
                return null;
            }
            IReadOnlyList<StorageSlotDescriptor> slots = storage.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].MediaCategory == MachineMediaType.Disks)
                {
                    return slots[i].SlotId;
                }
            }
            return null;
        }
    }
}
