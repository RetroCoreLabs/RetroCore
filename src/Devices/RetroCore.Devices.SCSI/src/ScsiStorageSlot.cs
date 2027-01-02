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
using RetroCore.Buses.SCSI;
using RetroCore.Common;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// The one storage slot behind a SCSI host adapter: every target ID is a unit that can be a hard
    /// disk, a tape drive or a CD-ROM, each of one of the drive models the presets know, and media
    /// goes into the drive through the machine's storage manager.
    /// </summary>
    /// <remarks>
    /// A machine builds one of these around its host adapter and hands the handlers to its storage
    /// slot registry; the handlers have the shapes the registry's delegates expect, so the machine
    /// passes method groups. The slot keeps, per target, which device type and drive model the
    /// target is, creates the SCSI device from the preset the model names when a mount asks for a
    /// type or model the target is not yet, and refuses to change a target that still has media.
    /// Media mounting itself is the machine's storage manager, reached through three small
    /// delegates, so this package stays free of the machine tier.
    ///
    /// The drive models offered for a type are every preset of that SCSI device type, and the
    /// default for each type is what the machine's PROM and OS expect: a Sun-2 needs the Adaptec
    /// ACB-4000 behaviour for SunOS, a Sun-3 or Sun-4 the Sun3Disk identity.
    /// </remarks>
    public sealed class ScsiStorageSlot
    {
        /// <summary>
        /// The device type id of a hard disk target.
        /// </summary>
        public const string DiskType = "disk";

        /// <summary>
        /// The device type id of a tape drive target.
        /// </summary>
        public const string TapeType = "tape";

        /// <summary>
        /// The device type id of a CD-ROM target.
        /// </summary>
        public const string CdromType = "cdrom";

        /// <summary>
        /// The image extensions a hard disk target accepts.
        /// </summary>
        public static readonly string[] DiskExtensions = { ".img", ".dsk", ".hdd", ".hda", ".hdf" };

        /// <summary>
        /// The image extensions a tape target accepts.
        /// </summary>
        public static readonly string[] TapeExtensions = { ".tap", ".cptp", ".tpc", ".tape" };

        /// <summary>
        /// The image extensions a CD-ROM target accepts.
        /// </summary>
        public static readonly string[] CdromExtensions = { ".iso", ".cdr", ".toast" };

        private readonly ISCSIHostAdapter _adapter;
        private readonly string _controllerId;
        private readonly int _targetCount;
        private readonly int _hostId;
        private readonly string _logTag;
        private readonly MediaFileMount _mountFile;
        private readonly MediaDataMount _mountData;
        private readonly MediaUnmount _unmount;
        private readonly ConfigAdjust? _adjust;
        private readonly StorageDeviceType[] _deviceTypes;
        private readonly string[] _allExtensions;
        private readonly string[] _unitLabels;
        // The device type and drive model on each target ID, or null for an ID with no device yet.
        private readonly string?[] _targetType;
        private readonly string?[] _targetModel;

        // Whether media is mounted at each target ID. Kept here because an unmounted target keeps
        // its device on the bus (a real drive with no medium still answers selection), so the bus
        // alone cannot say.
        private readonly bool[] _mounted;

        /// <summary>
        /// Mounts a media file into the storage manager's block store for one target.
        /// </summary>
        /// <param name="controllerId">
        /// The controller the target belongs to.
        /// </param>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <param name="readOnly">
        /// Whether writes are refused.
        /// </param>
        /// <returns>
        /// <c>true</c> when mounted.
        /// </returns>
        public delegate bool MediaFileMount(string controllerId, int unit, string path, bool readOnly);

        /// <summary>
        /// Mounts in-memory media into the storage manager's block store for one target.
        /// </summary>
        /// <param name="controllerId">
        /// The controller the target belongs to.
        /// </param>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <param name="name">
        /// A display name for the media.
        /// </param>
        /// <param name="data">
        /// The image bytes.
        /// </param>
        /// <param name="readOnly">
        /// Whether writes are refused.
        /// </param>
        /// <returns>
        /// <c>true</c> when mounted.
        /// </returns>
        public delegate bool MediaDataMount(string controllerId, int unit, string name, byte[] data, bool readOnly);

        /// <summary>
        /// Takes the media out of one target's block store.
        /// </summary>
        /// <param name="controllerId">
        /// The controller the target belongs to.
        /// </param>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <returns>
        /// <c>true</c> when something was unmounted.
        /// </returns>
        public delegate bool MediaUnmount(string controllerId, int unit);

        /// <summary>
        /// Lets the machine change a preset before the device is created from it: the SPARCstation
        /// LX wants 512-byte CD-ROM sectors, for example.
        /// </summary>
        /// <param name="deviceType">
        /// The device type the config is for.
        /// </param>
        /// <param name="config">
        /// The config to adjust in place.
        /// </param>
        public delegate void ConfigAdjust(string deviceType, SCSIDeviceConfig config);

        /// <summary>
        /// Builds the slot around a host adapter.
        /// </summary>
        /// <param name="adapter">
        /// The SCSI host adapter whose targets are the units.
        /// </param>
        /// <param name="controllerId">
        /// The controller id the storage manager knows the adapter by.
        /// </param>
        /// <param name="targetCount">
        /// How many target IDs the slot exposes as units, from 0.
        /// </param>
        /// <param name="hostId">
        /// The adapter's own ID, which can never hold a device, or -1 when it is outside the units.
        /// </param>
        /// <param name="logTag">
        /// The machine's log prefix, such as <c>Sun3</c>.
        /// </param>
        /// <param name="mountFile">
        /// The storage manager's file mount.
        /// </param>
        /// <param name="mountData">
        /// The storage manager's in-memory mount.
        /// </param>
        /// <param name="unmount">
        /// The storage manager's unmount.
        /// </param>
        /// <param name="defaultDiskModel">
        /// The preset a hard disk target is by default.
        /// </param>
        /// <param name="defaultTapeModel">
        /// The preset a tape target is by default, or <c>null</c> when the slot offers no tapes.
        /// </param>
        /// <param name="defaultCdromModel">
        /// The preset a CD-ROM target is by default, or <c>null</c> when the slot offers no CD-ROMs.
        /// </param>
        /// <param name="adjust">
        /// A per-machine change to each preset before the device is created, or <c>null</c>.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when a default model is not a preset of its device type.
        /// </exception>
        public ScsiStorageSlot(
            ISCSIHostAdapter adapter,
            string controllerId,
            int targetCount,
            int hostId,
            string logTag,
            MediaFileMount mountFile,
            MediaDataMount mountData,
            MediaUnmount unmount,
            string defaultDiskModel,
            string? defaultTapeModel,
            string? defaultCdromModel,
            ConfigAdjust? adjust = null)
        {
            _adapter = adapter;
            _controllerId = controllerId;
            _targetCount = targetCount;
            _hostId = hostId;
            _logTag = logTag;
            _mountFile = mountFile;
            _mountData = mountData;
            _unmount = unmount;
            _adjust = adjust;
            _targetType = new string?[targetCount];
            _targetModel = new string?[targetCount];
            _mounted = new bool[targetCount];

            // The device factories register on first use of this package; test runners may load
            // assemblies lazily, so make sure each factory the slot can need exists before the first
            // mount creates a target. The calls are idempotent.
            SCSIConfigurableHDDRegistration.Register();
            if (defaultTapeModel != null)
            {
                SCSITapeRegistration.Register();
            }
            if (defaultCdromModel != null)
            {
                SCSICDROMRegistration.Register();
            }

            List<StorageDeviceType> types = new List<StorageDeviceType>(3);
            List<string> extensions = new List<string>();
            types.Add(BuildType(DiskType, "Hard disk", MachineMediaType.HardDisks, DiskExtensions, SCSIDeviceType.HardDisk, defaultDiskModel));
            extensions.AddRange(DiskExtensions);
            if (defaultTapeModel != null)
            {
                types.Add(BuildType(TapeType, "QIC tape", MachineMediaType.Tapes, TapeExtensions, SCSIDeviceType.Tape, defaultTapeModel));
                extensions.AddRange(TapeExtensions);
            }
            if (defaultCdromModel != null)
            {
                types.Add(BuildType(CdromType, "CD-ROM", MachineMediaType.OpticalDisks, CdromExtensions, SCSIDeviceType.CDROM, defaultCdromModel));
                extensions.AddRange(CdromExtensions);
            }
            _deviceTypes = types.ToArray();
            _allExtensions = extensions.ToArray();

            _unitLabels = new string[targetCount];
            for (int i = 0; i < targetCount; i++)
            {
                _unitLabels[i] = "target " + i;
            }
        }

        /// <summary>
        /// Gets the device types the slot offers, each with its drive models and default.
        /// </summary>
        public StorageDeviceType[] DeviceTypes
        {
            get { return _deviceTypes; }
        }

        /// <summary>
        /// Gets every image extension any of the device types accepts.
        /// </summary>
        public string[] AllExtensions
        {
            get { return _allExtensions; }
        }

        /// <summary>
        /// Gets the number of target IDs the slot exposes as units.
        /// </summary>
        public int TargetCount
        {
            get { return _targetCount; }
        }

        /// <summary>
        /// Builds the slot descriptor to register, with the adapter as the slot's controller.
        /// </summary>
        /// <param name="slotId">
        /// The slot id mounts name.
        /// </param>
        /// <param name="description">
        /// What the slot is, for the storage views and <c>machine.slots</c>.
        /// </param>
        /// <returns>
        /// The descriptor.
        /// </returns>
        public StorageSlotDescriptor Descriptor(string slotId, string description)
        {
            return new StorageSlotDescriptor(
                slotId: slotId,
                mediaCategory: MachineMediaType.HardDisks,
                maxUnits: _targetCount,
                description: description,
                fileExtensions: _allExtensions,
                controller: _adapter,
                unitLabels: _unitLabels,
                deviceTypes: _deviceTypes);
        }

        /// <summary>
        /// Says which device type a target is now.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <returns>
        /// The device type id, or <c>null</c> when the target holds no device.
        /// </returns>
        public string? TargetDeviceType(int unit)
        {
            return unit >= 0 && unit < _targetCount ? _targetType[unit] : null;
        }

        /// <summary>
        /// Says which drive model a target is now.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <returns>
        /// The drive model id, or <c>null</c> when the target holds no device.
        /// </returns>
        public string? TargetDriveModel(int unit)
        {
            return unit >= 0 && unit < _targetCount ? _targetModel[unit] : null;
        }

        /// <summary>
        /// Picks the device type for a file nobody chose one for: by extension, then by the CPTP
        /// tape header, else a disk.
        /// </summary>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <returns>
        /// A device type id the slot offers.
        /// </returns>
        public string SuggestDeviceType(string path)
        {
            string ext = Path.GetExtension(path);
            if (Offers(CdromType) && HasExtension(CdromExtensions, ext)) return CdromType;
            if (Offers(TapeType) && (HasExtension(TapeExtensions, ext) || StartsWithTapeHeader(path))) return TapeType;
            return DiskType;
        }

        /// <summary>
        /// Mounts in-memory media into a target as a hard disk of the default model.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <param name="image">
        /// The image; copied, the caller keeps the stream.
        /// </param>
        /// <param name="name">
        /// A display name for the media.
        /// </param>
        /// <param name="readOnly">
        /// Whether writes are refused.
        /// </param>
        /// <returns>
        /// <c>true</c> when mounted.
        /// </returns>
        public bool MountStream(int unit, Stream image, string name, bool readOnly)
        {
            if (image == null) return false;
            if (!EnsureTarget(unit, DiskType, null)) return false;

            byte[] bytes;
            if (image is MemoryStream ms)
            {
                bytes = ms.ToArray();
            }
            else
            {
                using MemoryStream tmp = new MemoryStream();
                image.CopyTo(tmp);
                bytes = tmp.ToArray();
            }
            if (!_mountData(_controllerId, unit, name ?? "hdd" + unit, bytes, readOnly)) return false;
            _mounted[unit] = true;
            return true;
        }

        /// <summary>
        /// Mounts a media file into a target as the chosen device type and drive model.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <param name="path">
        /// The image file.
        /// </param>
        /// <param name="readOnly">
        /// Whether writes are refused.
        /// </param>
        /// <param name="deviceType">
        /// One of the slot's device type ids.
        /// </param>
        /// <param name="driveModel">
        /// One of that type's drive model ids, or <c>null</c> for the type's default.
        /// </param>
        /// <returns>
        /// <c>true</c> when mounted.
        /// </returns>
        public bool MountFile(int unit, string path, bool readOnly, string deviceType, string? driveModel)
        {
            if (!File.Exists(path)) return false;
            if (!EnsureTarget(unit, deviceType, driveModel)) return false;
            if (!_mountFile(_controllerId, unit, path, readOnly)) return false;
            _mounted[unit] = true;
            return true;
        }

        /// <summary>
        /// Takes the media out of a target. A tape or CD-ROM drive stays on the bus, so the guest sees an
        /// empty drive, as a real drive with no medium still answers selection.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <returns>
        /// <c>true</c> when media was mounted.
        /// </returns>
        /// <remarks>
        /// A hard disk has no removable medium, so taking its image away takes the drive off the bus too.
        /// </remarks>
        public bool Unmount(int unit)
        {
            if (!IsMounted(unit)) return false;
            _unmount(_controllerId, unit);
            _mounted[unit] = false;
            if (string.Equals(_targetType[unit], DiskType, StringComparison.Ordinal))
            {
                _adapter.RemoveSCSIDevice(unit);
                _targetType[unit] = null;
                _targetModel[unit] = null;
            }
            return true;
        }

        /// <summary>
        /// Says whether a target has media.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <returns>
        /// <c>true</c> when media is mounted.
        /// </returns>
        public bool IsMounted(int unit)
        {
            return unit >= 0 && unit < _targetCount && _mounted[unit];
        }

        /// <summary>
        /// Describes the device on a target: its type and model, then every configuration value the
        /// device reports, which is what the guest sees when it asks the drive who it is.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <returns>
        /// Label and value pairs, or <c>null</c> when the target holds no device.
        /// </returns>
        public IReadOnlyList<KeyValuePair<string, string>>? Describe(int unit)
        {
            if (unit < 0 || unit >= _targetCount || _targetType[unit] == null) return null;

            List<KeyValuePair<string, string>> pairs = new List<KeyValuePair<string, string>>();
            pairs.Add(new KeyValuePair<string, string>("Device type", _targetType[unit]!));
            pairs.Add(new KeyValuePair<string, string>("Drive model", _targetModel[unit] ?? string.Empty));
            if (_adapter.GetSCSIDevice(unit) is ISCSIConfigurable configurable)
            {
                string[] keys = configurable.GetConfigKeys();
                for (int i = 0; i < keys.Length; i++)
                {
                    pairs.Add(new KeyValuePair<string, string>(keys[i], configurable.GetConfigValue(keys[i])));
                }
            }
            return pairs;
        }

        // ── Private methods ──

        /// <summary>
        /// Builds one device type from every preset of a SCSI device type.
        /// </summary>
        /// <param name="id">
        /// The device type id.
        /// </param>
        /// <param name="displayName">
        /// What a picker shows.
        /// </param>
        /// <param name="category">
        /// The media folder the type's images come from.
        /// </param>
        /// <param name="extensions">
        /// The image extensions the type accepts.
        /// </param>
        /// <param name="scsiType">
        /// The SCSI device type whose presets become the drive models.
        /// </param>
        /// <param name="defaultModel">
        /// The preset the type is by default.
        /// </param>
        /// <returns>
        /// The device type.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="defaultModel"/> is not a preset of <paramref name="scsiType"/>.
        /// </exception>
        private static StorageDeviceType BuildType(string id, string displayName, MachineMediaType category, string[] extensions, SCSIDeviceType scsiType, string defaultModel)
        {
            string[] names = SCSIDevicePresets.GetPresetNames();
            List<StorageDriveModel> models = new List<StorageDriveModel>(names.Length);
            bool defaultFound = false;
            for (int i = 0; i < names.Length; i++)
            {
                SCSIDeviceConfig? preset = SCSIDevicePresets.GetPreset(names[i]);
                if (preset == null || preset.DeviceType != scsiType) continue;
                models.Add(new StorageDriveModel(
                    names[i],
                    names[i] + " — " + preset.Vendor.Trim() + " " + preset.Product.Trim(),
                    preset.Cylinders + " cylinders, " + preset.Heads + " heads, " + preset.SectorsPerTrack
                        + " sectors per track, " + preset.SectorBytes + "-byte sectors"
                        + (preset.CapacityFromImage ? "; capacity follows the image" : string.Empty)));
                if (string.Equals(names[i], defaultModel, StringComparison.OrdinalIgnoreCase))
                {
                    defaultFound = true;
                    defaultModel = names[i];
                }
            }
            if (!defaultFound)
            {
                throw new ArgumentException("'" + defaultModel + "' is not a " + scsiType + " preset.", nameof(defaultModel));
            }
            return new StorageDeviceType(id, displayName, category, extensions, models.ToArray(), defaultModel);
        }

        /// <summary>
        /// Makes a target the device the mount asks for, creating it from the preset when the target
        /// holds nothing or holds a different type or model.
        /// </summary>
        /// <param name="unit">
        /// The target ID.
        /// </param>
        /// <param name="deviceType">
        /// The device type id.
        /// </param>
        /// <param name="driveModel">
        /// The drive model id, or <c>null</c> for the type's default.
        /// </param>
        /// <returns>
        /// <c>false</c> when the target is out of range, is the host adapter, still has media, or the
        /// type or model is unknown.
        /// </returns>
        private bool EnsureTarget(int unit, string deviceType, string? driveModel)
        {
            if (unit < 0 || unit >= _targetCount) return false;
            if (unit == _hostId) return false;

            StorageDeviceType type = default;
            bool typeFound = false;
            for (int i = 0; i < _deviceTypes.Length; i++)
            {
                if (string.Equals(_deviceTypes[i].Id, deviceType, StringComparison.OrdinalIgnoreCase))
                {
                    type = _deviceTypes[i];
                    typeFound = true;
                    break;
                }
            }
            if (!typeFound) return false;

            string modelId = driveModel ?? type.DefaultModelId!;
            if (!type.TryGetModel(modelId, out StorageDriveModel model)) return false;

            // A target with media keeps it until it is ejected: no second mount on top of it, even
            // of the same kind of device. The Sun-3 storage tests pin this.
            if (_mounted[unit])
            {
                Logger.Log("[" + _logTag + "] SCSI target " + unit + " still has media mounted; eject it first.", Logger.LogLevel.Error);
                return false;
            }

            bool sameType = string.Equals(_targetType[unit], type.Id, StringComparison.Ordinal);
            bool sameModel = string.Equals(_targetModel[unit], model.Id, StringComparison.Ordinal);
            if (sameType && sameModel) return true;

            SCSIDeviceConfig? config = SCSIDevicePresets.GetPreset(model.Id);
            if (config == null) return false;
            _adjust?.Invoke(type.Id, config);

            // Some adapters keep a device already on the ID when asked to create another (the Sun-3
            // SI board's CreateSCSIDevice does), so a target whose type or model changes loses its
            // old device first.
            _adapter.RemoveSCSIDevice(unit);
            _adapter.CreateSCSIDevice(unit, config);
            _targetType[unit] = type.Id;
            _targetModel[unit] = model.Id;
            return true;
        }

        private bool Offers(string deviceType)
        {
            for (int i = 0; i < _deviceTypes.Length; i++)
            {
                if (string.Equals(_deviceTypes[i].Id, deviceType, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool HasExtension(string[] list, string ext)
        {
            for (int i = 0; i < list.Length; i++)
            {
                if (string.Equals(list[i], ext, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// Says whether a file starts with the <c>CPTP:</c> tape container header, so a tape image
        /// is recognised whatever its name. The SunOS install tapes in use are CPTP files with no
        /// extension (for example <c>sunos403-1</c>).
        /// </summary>
        /// <param name="path">
        /// The file to look at.
        /// </param>
        /// <returns>
        /// <c>true</c> when the first five bytes are the header.
        /// </returns>
        private static bool StartsWithTapeHeader(string path)
        {
            try
            {
                using FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Span<byte> head = stackalloc byte[5];
                int read = fs.Read(head);
                return read == 5 && head[0] == (byte)'C' && head[1] == (byte)'P' && head[2] == (byte)'T'
                    && head[3] == (byte)'P' && head[4] == (byte)':';
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
