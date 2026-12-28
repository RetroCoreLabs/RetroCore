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
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100
{
    // The drives of the disk, floppy, SCSI and paper tape cards, as this repository's machines tell
    // their drives to a host: one slot for each card, one unit for each drive. machine.slots,
    // machine.mount, machine.unmount and the storage window work through these slots.
    //
    // A file put in by device.attach and one put in by machine.mount are in the same place
    // (StorageManager, under the card's id and the drive number), so each command sees the other's.
    public partial class ND100Machine
    {
        private const string ScsiDiskType = "hdd";
        private const string ScsiTapeType = "tape";

        private static readonly string[] DiskExtensions = { ".img", ".ndfs" };
        private static readonly string[] TapeExtensions = { ".tap" };
        private static readonly string[] PaperTapeExtensions = { ".bpun", ".bin", ".tap" };

        private static readonly StorageDeviceType[] ScsiTypes =
        {
            new StorageDeviceType(ScsiDiskType, "Micropolis disk", MachineMediaType.HardDisks, DiskExtensions),
            new StorageDeviceType(ScsiTapeType, "Tandberg TDC 3600 tape", MachineMediaType.Tapes, TapeExtensions),
        };

        // The cards that have a slot now.
        private readonly List<string> _driveSlots = new List<string>();

        /// <summary>
        /// Makes the list of drives follow the cards in the machine: a card that came gets a slot,
        /// and the slot of a card that is gone is taken away.
        /// </summary>
        /// <remarks>
        /// The slot does not name its card as the owner. The shared base takes a slot's owner for
        /// the card itself, before the list of cards, so after a rebuild of the machine it would
        /// still give the old card. The slot has the same id as the card, and each call finds the
        /// card by that id.
        /// </remarks>
        internal void RefreshDriveSlots()
        {
            for (int i = _driveSlots.Count - 1; i >= 0; i--)
            {
                if (HasController(_driveSlots[i])) continue;
                Storage.UnregisterSlot(_driveSlots[i]);
                _driveSlots.RemoveAt(i);
            }

            IReadOnlyList<string> ids = GetControllerIds();
            for (int i = 0; i < ids.Count; i++)
            {
                if (_driveSlots.Contains(ids[i])) continue;
                if (GetController(ids[i]) is NDBusDeviceBase card) AddDriveSlot(ids[i], card);
            }
        }

        private void AddDriveSlot(string id, NDBusDeviceBase card)
        {
            MachineMediaType media;
            string description;
            string[] extensions;
            StorageDeviceType[]? types = null;
            if (card is NDBusDiscControllerSMD)
            {
                media = MachineMediaType.HardDisks;
                description = "SMD disk card";
                extensions = DiskExtensions;
            }
            else if (card is NDBusDiscControllerHawk)
            {
                media = MachineMediaType.HardDisks;
                description = "Hawk disk card";
                extensions = DiskExtensions;
            }
            else if (card is NDBusDiscControllerWinchester)
            {
                media = MachineMediaType.HardDisks;
                description = "Winchester disk card";
                extensions = DiskExtensions;
            }
            else if (card is NDBusDiscControllerSCSI)
            {
                media = MachineMediaType.HardDisks;
                description = "SCSI card";
                extensions = new[] { DiskExtensions[0], DiskExtensions[1], TapeExtensions[0] };
                types = ScsiTypes;
            }
            else if (card is NDBusFloppyDMA)
            {
                media = MachineMediaType.Disks;
                description = "Floppy card";
                extensions = DiskExtensions;
            }
            else if (card is NDBusPapertapeReader)
            {
                media = MachineMediaType.Tapes;
                description = "Paper tape reader";
                extensions = PaperTapeExtensions;
            }
            else if (card is NDBusPapertapeWriter)
            {
                media = MachineMediaType.Tapes;
                description = "Paper tape punch";
                extensions = PaperTapeExtensions;
            }
            else
            {
                return; // a card with no drives: a terminal line, a network card
            }

            StorageSlotDescriptor slot = new StorageSlotDescriptor(
                id, media, card.MaxDevices, description, extensions,
                unitLabels: DriveNames(id, card), deviceTypes: types);

            Storage.RegisterSlot(
                slot,
                mountHandler: (unit, image, name, readOnly) => MountDriveData(id, unit, image, name, readOnly),
                mountFileHandler: (unit, path, readOnly) => StorageManager.Mount(id, unit, path, readOnly),
                unmountHandler: unit => StorageManager.Unmount(id, unit),
                isMountedHandler: unit => StorageManager.IsMounted(id, unit),
                getMountInfoHandler: unit => DriveInfo(id, unit),
                mountTypedFileHandler: types == null ? null : (unit, path, readOnly, type, model) => MountScsiFile(id, unit, path, readOnly, type),
                suggestDeviceTypeHandler: types == null ? null : ScsiTypeForFile,
                mediaProblemHandler: types == null ? null : (unit, path) => ScsiUnitProblem(id, unit, path));
            _driveSlots.Add(id);
        }

        /// <summary>
        /// The ND names of a card's drives (BD0, BD1, ...), the ones <c>device.attach</c> and
        /// <c>device.boot</c> take. Those commands reach the first card of a kind only, so the
        /// drives of a second one have no name.
        /// </summary>
        private string[]? DriveNames(string id, NDBusDeviceBase card)
        {
            if (string.IsNullOrEmpty(card.DeviceType)) return null;
            if (!string.Equals(ResolveBootDevice(card.DeviceType + "0").controllerId, id, StringComparison.Ordinal)) return null;

            string[] names = new string[card.MaxDevices];
            for (int i = 0; i < names.Length; i++) names[i] = card.DeviceType + i;
            return names;
        }

        private bool MountDriveData(string id, int unit, Stream image, string name, bool readOnly)
        {
            if (GetController(id) is NDBusDiscControllerSCSI scsi
                && !scsi.SetUnitType(unit, ScsiUnitTypeOf(ScsiTypeForFile(name))))
            {
                return false;
            }

            using MemoryStream copy = new MemoryStream();
            image.CopyTo(copy);
            return StorageManager.MountFromData(id, unit, name, copy.ToArray(), readOnly);
        }

        private bool MountScsiFile(string id, int unit, string path, bool readOnly, string type)
        {
            // As device.attach: a unit keeps the type it was first given, and the card says no to another.
            return GetController(id) is NDBusDiscControllerSCSI scsi
                && scsi.SetUnitType(unit, ScsiUnitTypeOf(type))
                && StorageManager.Mount(id, unit, path, readOnly);
        }

        private string? ScsiUnitProblem(string id, int unit, string path)
        {
            if (GetController(id) is not NDBusDiscControllerSCSI scsi) return null;

            NDBusDiscControllerSCSI.ScsiUnitType now = scsi.GetUnitType(unit);
            if (now == NDBusDiscControllerSCSI.ScsiUnitType.None || now == ScsiUnitTypeOf(ScsiTypeForFile(path))) return null;
            return "SCSI unit " + unit + " is already a '" + NDBusDiscControllerSCSI.UnitTypeName(now)
                + "', and a unit keeps the type it was first given. Use another unit for this file.";
        }

        private MountedMediaInfo? DriveInfo(string id, int unit)
        {
            if (!StorageManager.IsMounted(id, unit)) return null;
            DeviceInfo? info = StorageManager.GetDeviceInfo(id, unit);
            if (info == null) return null;

            string? type = GetController(id) is NDBusDiscControllerSCSI scsi
                ? NDBusDiscControllerSCSI.UnitTypeName(scsi.GetUnitType(unit))
                : null;
            return new MountedMediaInfo(id, unit, Path.GetFileName(info.FilePath), info.Size, info.IsReadOnly, type);
        }

        private static string ScsiTypeForFile(string path)
            => path.EndsWith(TapeExtensions[0], StringComparison.OrdinalIgnoreCase) ? ScsiTapeType : ScsiDiskType;

        private static NDBusDiscControllerSCSI.ScsiUnitType ScsiUnitTypeOf(string type)
            => string.Equals(type, ScsiTapeType, StringComparison.OrdinalIgnoreCase)
                ? NDBusDiscControllerSCSI.ScsiUnitType.Tape
                : NDBusDiscControllerSCSI.ScsiUnitType.Hdd;
    }
}
