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
        // The lowest number of a disk drive on the serial bus, and how many numbers the machines keep
        // a disk for: 8 to 11.
        private const int FirstDrive = 8;
        private const int DrivesOnEveryMachine = 4;

        private IecDeviceMedia(IecDeviceKindInfo? kind)
        {
            Kind = kind;
            Text = string.Empty;
        }

        /// <summary>Gets what sort of device it is, or null when the machine does not list its kind.</summary>
        public IecDeviceKindInfo? Kind { get; }

        /// <summary>
        /// Gets whether a disk can be put into it: a drive on a number the machine keeps a disk for. A
        /// CMD HD can sit on a higher number, where there is no place for its disk file.
        /// </summary>
        public bool TakesDisk { get; private set; }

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
            // from 8 to 30.
            StorageSlotDescriptor? slot = FindDiskSlot(storage);
            IecDeviceMedia media = new IecDeviceMedia(FindKind(bus, device.KindId))
            {
                SlotId = slot?.SlotId,
                Unit = device.DeviceNumber - FirstDrive,
            };
            if (media.Kind == null || media.Kind.Category != IecDeviceCategory.Drive)
            {
                media.Text = "captured output";
                return media;
            }
            // A machine that lists no slot still lets its built-in drives be asked: they are empty then.
            int places = slot?.MaxUnits ?? DrivesOnEveryMachine;
            if (media.Unit >= places)
            {
                media.Text = "no disk file on this number; attach the drive on a number from "
                    + FirstDrive + " to " + (FirstDrive + places - 1);
                return media;
            }
            media.TakesDisk = true;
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

        private static StorageSlotDescriptor? FindDiskSlot(IStorageMountable? storage)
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
                    return slots[i];
                }
            }
            return null;
        }
    }
}
