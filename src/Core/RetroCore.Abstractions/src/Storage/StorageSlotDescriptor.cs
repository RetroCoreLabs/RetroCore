//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Describes one storage slot that a machine exposes — e.g. a floppy
    /// controller with 2 drive bays, or a SCSI bus with 7 target IDs.
    /// </summary>
    /// <remarks>
    /// <para>Host UIs enumerate <see cref="IStorageMountable.GetStorageSlots"/>
    /// to build mount dialogs without knowing the machine's internals.</para>
    /// </remarks>
    public readonly struct StorageSlotDescriptor
    {
        /// <summary>Stable identifier for this slot (e.g. <c>"floppy"</c>, <c>"hdd"</c>, <c>"scsi"</c>). Used in CLI flags and mount routing.</summary>
        public string SlotId { get; }

        /// <summary>What kind of media this slot accepts.</summary>
        public MachineMediaType MediaCategory { get; }

        /// <summary>Maximum number of units (drives / targets) this slot supports. Units are numbered <c>0</c>..<c>MaxUnits-1</c>.</summary>
        public int MaxUnits { get; }

        /// <summary>Human-readable description for UI labels (e.g. <c>"WD1797 floppy controller"</c>).</summary>
        public string Description { get; }

        /// <summary>File extensions this slot accepts, including the dot (e.g. <c>".dsk"</c>, <c>".img"</c>). Used for file-open dialogs and auto-mount filtering.</summary>
        public string[] FileExtensions { get; }

        /// <summary>
        /// Optional back-reference to the controller chip / object that owns
        /// this slot (e.g. the <c>SunESPBoard</c> behind <c>"scsi0"</c>, the
        /// <c>WD1797</c> behind <c>"floppy0"</c>). Host UIs / CLI commands
        /// use this to surface controller identity and call back into the
        /// chip for introspection ("which physical controller is slot X?").
        /// Mirrors the legacy <c>MachineBase.GetController(controllerId)</c>
        /// surface from <c>Emulated.HW</c>. <c>null</c> for slots that have
        /// no single owning chip (e.g. composite slot served by a mount
        /// handler closure with no underlying device).
        /// </summary>
        public object? Controller { get; }

        /// <summary>
        /// Optional friendly per-unit labels (e.g. <c>"Device 8"</c>..<c>"Device 11"</c>
        /// for the C64's drives). When supplied, host UIs show these instead of the
        /// generic <c>"unit N"</c>. <c>null</c> — or any unit beyond the array — falls
        /// back to the generic label. See <see cref="LabelForUnit"/>.
        /// </summary>
        public string[]? UnitLabels { get; }

        /// <summary>
        /// Whether this slot can also mount a host folder as a disk (the C64's
        /// folder-as-disk: every file in the folder becomes a directory entry). Host
        /// UIs offer a folder picker in addition to the file picker when this is set.
        /// The same <see cref="IStorageMountable.MountFile(string, int, string, bool)"/> call is used — the path
        /// is simply a directory.
        /// </summary>
        public bool SupportsFolderMount { get; }

        /// <summary>
        /// Whether this slot can be pointed at a file that does not exist yet (a blank cassette to record on). The
        /// machine creates the file when it first writes to it. Host UIs offer a save-file picker for a new file when
        /// this is set, and <see cref="IStorageMountable.MountFile(string, int, string, bool)"/> passes a missing path on to the machine instead
        /// of refusing it.
        /// </summary>
        public bool AllowsNewFile { get; }

        /// <summary>
        /// The kinds of device one unit of this slot can hold, for a slot whose units are bus
        /// addresses that take any device (a SCSI target can be a hard disk, a tape drive or a
        /// CD-ROM). <c>null</c> for a slot whose units are all the same kind of device. The type
        /// is chosen per unit when media is mounted; see <see cref="StorageDeviceType"/>.
        /// </summary>
        public StorageDeviceType[]? DeviceTypes { get; }

        /// <summary>True when each unit holds a device of a type chosen at mount time.</summary>
        public bool HasDeviceTypes => DeviceTypes != null && DeviceTypes.Length > 0;

        /// <summary>Create a storage slot descriptor.</summary>
        public StorageSlotDescriptor(string slotId, MachineMediaType mediaCategory, int maxUnits, string description, string[] fileExtensions, object? controller = null, string[]? unitLabels = null, bool supportsFolderMount = false, bool allowsNewFile = false, StorageDeviceType[]? deviceTypes = null)
        {
            DeviceTypes = deviceTypes;
            AllowsNewFile = allowsNewFile;
            SlotId = slotId;
            MediaCategory = mediaCategory;
            MaxUnits = maxUnits;
            Description = description;
            FileExtensions = fileExtensions;
            Controller = controller;
            UnitLabels = unitLabels;
            SupportsFolderMount = supportsFolderMount;
        }

        /// <summary>
        /// The display label for a unit — the matching <see cref="UnitLabels"/> entry
        /// when present, otherwise the generic <c>"unit N"</c>.
        /// </summary>
        /// <param name="unit">Zero-based unit index.</param>
        /// <returns>A human-readable label for the unit.</returns>
        public string LabelForUnit(int unit)
        {
            if (UnitLabels != null && unit >= 0 && unit < UnitLabels.Length && !string.IsNullOrEmpty(UnitLabels[unit]))
            {
                return UnitLabels[unit];
            }
            return "unit " + unit;
        }

        /// <summary>
        /// The kinds of media a unit of this slot takes: the media folders to look in for its files.
        /// </summary>
        /// <param name="deviceType">
        /// Id of the chosen device type, or null when none is chosen.
        /// </param>
        /// <returns>
        /// The chosen type's kind alone; without a type the slot's own kind first (it is what a file
        /// nobody can place is taken as), then each other kind its device types take, once.
        /// </returns>
        public MachineMediaType[] MediaCategoriesFor(string? deviceType)
        {
            if (deviceType != null && TryGetDeviceType(deviceType, out StorageDeviceType chosen))
            {
                return new[] { chosen.MediaCategory };
            }
            List<MachineMediaType> kinds = new List<MachineMediaType> { MediaCategory };
            for (int i = 0; DeviceTypes != null && i < DeviceTypes.Length; i++)
            {
                if (!kinds.Contains(DeviceTypes[i].MediaCategory)) kinds.Add(DeviceTypes[i].MediaCategory);
            }
            return kinds.ToArray();
        }

        /// <summary>Find a device type of this slot by id (case-insensitive).</summary>
        /// <param name="id">Device type id.</param>
        /// <param name="deviceType">The matching type, when found.</param>
        /// <returns><c>true</c> when the slot has a device type with that id.</returns>
        public bool TryGetDeviceType(string id, out StorageDeviceType deviceType)
        {
            if (DeviceTypes != null)
            {
                for (int i = 0; i < DeviceTypes.Length; i++)
                {
                    if (string.Equals(DeviceTypes[i].Id, id, System.StringComparison.OrdinalIgnoreCase))
                    {
                        deviceType = DeviceTypes[i];
                        return true;
                    }
                }
            }

            deviceType = default;
            return false;
        }
    }
}
