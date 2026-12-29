//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Common;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The reusable IEC drive bay shared by every Commodore machine (C64 / C128 / Commodore
    /// LCD): it owns the four HLE disk drives (device numbers 8..11), the IEC printers (4..7),
    /// the <see cref="IecBusManager"/> device-slot map and the mounted-image metadata, all on a
    /// bus the machine supplies. A machine composes one of these and forwards its
    /// <see cref="IIecBusMachine"/> / <see cref="IPrinterMachine"/> / <see cref="IStorageMountable"/>
    /// members to it, so the identical glue lives in exactly one place.
    /// </summary>
    /// <remarks>
    /// The bay natively handles plain HLE drives and printers. A machine with a kind that needs
    /// bespoke wiring (the C128's genuine-ROM <c>lle1571</c> over burst) supplies the optional
    /// <see cref="SpecialHooks"/> so its specialization composes in without the bay knowing about
    /// burst, Z80-first boot, or CIA cross-wiring. Machines that only run HLE (C64, Commodore LCD)
    /// pass <c>null</c> hooks and simply exclude the kinds they do not support.
    /// </remarks>
    public sealed class IecDriveBay : IStorageMountable
    {
        /// <summary>
        /// Machine-supplied hooks for kinds / units the bay does not natively handle. Every hook is
        /// optional; a machine that only runs plain HLE drives passes <c>null</c> for the whole set.
        /// </summary>
        public sealed class SpecialHooks
        {
            /// <summary>
            /// Wire a kind the bay does not natively handle (e.g. the C128 <c>lle1571</c>). Also
            /// called for a drive on a device number above the bay's units (the CMD HD), with the
            /// number's place counted from the first device as the unit; false then refuses the
            /// attach. Signature is
            /// <c>(deviceNumber, device, info, unit) → handled</c>: the device has already been swapped
            /// onto the bus for the unit and the bay's per-unit metadata reset. Returns <c>true</c> when
            /// the machine recognised and finished wiring it, or <c>false</c> to leave the bay's default
            /// HLE handling in effect.
            /// </summary>
            public Func<int, IECDevice, IecDeviceKindInfo, int, bool>? OnAttachSpecial;

            /// <summary>
            /// Unwind any machine-specific state for a unit when its device is detached and the
            /// number becomes empty (the C128 tears down its burst wiring + boot posture here). Also
            /// called for a number above the bay's units. Signature is
            /// <c>(deviceNumber, unit)</c>.
            /// </summary>
            public Action<int, int>? OnDetachUnit;

            /// <summary>
            /// True when a unit currently holds a machine-special device (e.g. an LLE drive) whose
            /// mounts must route through <see cref="MountSpecialUnit"/> instead of the bay's plain HLE
            /// mount. Signature is <c>(unit) → isSpecial</c>.
            /// </summary>
            public Func<int, bool>? IsSpecialUnit;

            /// <summary>
            /// Load an image file/folder into a special (non-HLE) unit; return <c>true</c> when handled.
            /// The bay records the display name / size itself. Signature is <c>(unit, path) → ok</c>.
            /// Whether the disk is to be write protected is asked of the bay
            /// (<see cref="IsWriteProtected"/>), which holds the caller's read-only flag.
            /// </summary>
            public Func<int, string, bool>? MountSpecialUnit;

            /// <summary>
            /// Load image bytes into a special (non-HLE) unit; return <c>true</c> when handled. The bay
            /// records the display name / size itself. Signature is <c>(unit, bytes, name) → ok</c>.
            /// Such a disk has no file behind it, so what the drive wrote would be lost when the
            /// disk is taken out: the hook must mount it write protected, and the bay reports it
            /// read-only.
            /// </summary>
            public Func<int, byte[], string, bool>? MountSpecialStream;

            /// <summary>Eject the media from a special (non-HLE) unit; return <c>true</c> when handled. Signature is <c>(unit) → ok</c>.</summary>
            public Func<int, bool>? UnmountSpecialUnit;
        }

        private readonly IECBus _bus;
        private readonly int _firstDevice;
        private readonly int _driveCount;
        private readonly string _slotId;
        private readonly string _slotDescription;
        private readonly string[] _fileExtensions;
        private readonly Func<IReadOnlyList<IecDeviceKindInfo>> _availableKinds;
        private readonly Action _onChanged;
        private readonly PrinterListChangedHandler _onPrintersChanged;
        private readonly SpecialHooks _hooks;

        private readonly IECDiskDrive[] _drives;
        private readonly IECDevice[] _iecAtUnit;
        private readonly SortedDictionary<int, IECPrinter> _printersByDev = new SortedDictionary<int, IECPrinter>();
        // Drives on device numbers above the bay's units, by device number (see AttachAboveTheUnits).
        private readonly Dictionary<int, IECDevice> _aboveUnitsByDev = new Dictionary<int, IECDevice>();

        // The printers on the bus as the machine hands them out (the shared list, read again after
        // a printer is attached or detached).
        private readonly PrinterPortList _printerList;
        private readonly string?[] _driveImageNames;
        private readonly long[] _driveImageSizes;
        // Special (real-ROM) units only: the disk in the unit is write protected, because the
        // caller mounted it read-only or because it has no file to write to.
        private readonly bool[] _driveWriteProtected;
        // The device number of the unit holds no device (it was detached): nothing of the unit
        // is on the bus and nothing can be mounted there until a device is attached again.
        private readonly bool[] _unitEmpty;
        private readonly IecBusManager _manager;

        /// <summary>
        /// Construct the drive bay: create the HLE drives, add them to the bus, and seed the default
        /// device map (a 1541 on every unit, or on the first <paramref name="drivesAtStart"/>
        /// units only).
        /// </summary>
        /// <param name="bus">The IEC bus the drives + printers live on (the machine bridges its CIA/VIA to it).</param>
        /// <param name="firstDevice">The device number of unit 0 (8 on every Commodore machine).</param>
        /// <param name="driveCount">The number of drive bays (4: devices 8..11).</param>
        /// <param name="slotId">The <see cref="IStorageMountable"/> slot id (e.g. <c>"drive"</c>).</param>
        /// <param name="slotDescription">Human-readable slot description for the host UI.</param>
        /// <param name="fileExtensions">Accepted disk-image extensions (e.g. <c>.d64/.d71/.d81</c>).</param>
        /// <param name="availableKinds">Supplies the kinds this machine offers (the C64/CLCD exclude the burst-only lle1571).</param>
        /// <param name="onChanged">Raised after an attach/detach so the host re-persists + refreshes.</param>
        /// <param name="onPrintersChanged">Raised when the printer set changes.</param>
        /// <param name="hooks">Optional machine-specific wiring hooks, or <c>null</c> for plain HLE.</param>
        /// <param name="drivesAtStart">
        /// How many units hold a drive when the bay is made, counted from the first; the other
        /// units start empty, exactly as after a detach (nothing answers on that device number
        /// until a device is attached). Negative, the default, means every unit.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="drivesAtStart"/> is larger than <paramref name="driveCount"/>.
        /// </exception>
        public IecDriveBay(
            IECBus bus,
            int firstDevice,
            int driveCount,
            string slotId,
            string slotDescription,
            string[] fileExtensions,
            Func<IReadOnlyList<IecDeviceKindInfo>> availableKinds,
            Action onChanged,
            PrinterListChangedHandler onPrintersChanged,
            SpecialHooks? hooks = null,
            int drivesAtStart = -1)
        {
            if (drivesAtStart > driveCount) throw new ArgumentOutOfRangeException(nameof(drivesAtStart), "more drives at the start than the bay has units");
            int seeded = drivesAtStart < 0 ? driveCount : drivesAtStart;
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _firstDevice = firstDevice;
            _driveCount = driveCount;
            _slotId = slotId;
            _slotDescription = slotDescription;
            _fileExtensions = fileExtensions;
            _availableKinds = availableKinds ?? throw new ArgumentNullException(nameof(availableKinds));
            _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
            _onPrintersChanged = onPrintersChanged ?? throw new ArgumentNullException(nameof(onPrintersChanged));
            _hooks = hooks ?? new SpecialHooks();
            _printerList = new PrinterPortList(CollectPrinters);

            _drives = new IECDiskDrive[driveCount];
            _iecAtUnit = new IECDevice[driveCount];
            _driveImageNames = new string?[driveCount];
            _driveImageSizes = new long[driveCount];
            _driveWriteProtected = new bool[driveCount];
            _unitEmpty = new bool[driveCount];

            for (int i = 0; i < driveCount; i++)
            {
                _drives[i] = new IECDiskDrive(firstDevice + i);
                _driveImageSizes[i] = -1;
                _iecAtUnit[i] = _drives[i];
                if (i < seeded)
                {
                    _bus.AddDevice(_drives[i]);   // reachable over the real bit-level bus
                }
                else
                {
                    // An empty unit, the same state ApplyIecDetach leaves: the drive object is
                    // not on the bus and is there only so the drive array never holds null.
                    _unitEmpty[i] = true;
                }
            }

            // Default map = an HLE 1541 on each unit that starts with a drive (already created
            // above → seed without re-applying). An empty unit has no entry in the map.
            _manager = new IecBusManager(ApplyIecAttach, ApplyIecDetach, onChanged);
            for (int i = 0; i < seeded; i++)
            {
                _manager.SeedDefault(firstDevice + i, IecDeviceFactory.Kind1541);
            }
        }

        /// <summary>The number of drive bays (devices 8..11).</summary>
        public int DriveCount => _driveCount;

        /// <summary>The device number for a unit (unit 0 → device 8), or -1 for an invalid unit.</summary>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>The device number, or -1.</returns>
        public int DeviceNumberForUnit(int unit) => IsValidUnit(unit) ? _firstDevice + unit : -1;

        /// <summary>The live HLE drive at a unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>The drive, or <c>null</c> for an invalid unit.</returns>
        public IECDiskDrive? GetDrive(int unit) => IsValidUnit(unit) ? _drives[unit] : null;

        /// <summary>The backing HLE drive array (for KERNAL-trap fast-path access).</summary>
        public IECDiskDrive[] Drives => _drives;

        /// <summary>The device-slot manager (kind-per-address).</summary>
        public IecBusManager Manager => _manager;

        /// <summary>True when a unit index is in range.</summary>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>Whether the unit is valid.</returns>
        public bool IsValidUnit(int unit) => unit >= 0 && unit < _driveCount;

        // ── Disk mounting ──

        /// <summary>
        /// Mount a disk image or a host folder into a unit. A special (LLE) unit is routed through the
        /// machine's mount hook; a plain HLE unit is served by the drive itself.
        /// </summary>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="path">Folder or disk-image path.</param>
        /// <param name="readOnly">
        /// Mount the disk write protected: neither a special (real-ROM) unit nor a built-in drive
        /// then writes to it.
        /// </param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the unit is invalid or the path could not be read.</returns>
        public bool MountDrive(int unit, string path, bool readOnly = false)
        {
            if (!IsValidUnit(unit) || _unitEmpty[unit])
            {
                return false;
            }
            string? problem = DriveProblem(unit, path);
            if (problem != null)
            {
                Logger.Log("Device " + (_firstDevice + unit) + " did not take " + path + ": " + problem, Logger.LogLevel.Warning);
                return false;
            }

            bool ok;
            if (_hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit) && _hooks.MountSpecialUnit != null)
            {
                // A machine-special unit (C128 real-ROM drive): the hook loads the image into the
                // drive; the bay still owns the display name / size so IsMounted / GetMountInfo
                // are uniform. The flag is set first: the hook reads it through IsWriteProtected.
                _driveWriteProtected[unit] = readOnly;
                ok = _hooks.MountSpecialUnit(unit, path);
            }
            else
            {
                // A built-in drive writes its disk on SAVE: the flag is its write-protect switch.
                _driveWriteProtected[unit] = readOnly;
                _drives[unit].WriteProtected = readOnly;
                try
                {
                    _drives[unit].Mount(path);
                }
                catch (IOException)
                {
                    return false;
                }
                catch (UnauthorizedAccessException)
                {
                    return false;
                }
                ok = _drives[unit].HasDisk;
            }

            if (ok)
            {
                NoteDisk(unit, path);
            }
            return ok;
        }

        /// <summary>
        /// Records that the disk in a special (real-ROM) unit is now kept in another file: a
        /// real-ROM 1571 that wrote side two of a disk from a <c>.d64</c> file goes on with a
        /// new <c>.d71</c> file. The unit's shown name and size follow the new file.
        /// </summary>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="path">The file the disk is kept in from now on.</param>
        public void NoteMountedFileChanged(int unit, string path)
        {
            if (!IsValidUnit(unit) || _driveImageNames[unit] == null)
            {
                return;
            }
            _driveImageNames[unit] = Path.GetFileName(path);
            _driveImageSizes[unit] = SafeFileLength(path);
        }

        /// <summary>Mount a pre-built disk image into a unit (HLE units only).</summary>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="image">The image to serve, or <c>null</c> to unmount.</param>
        /// <param name="name">Display name for the mounted image.</param>
        public void MountDrive(int unit, IDiskImage? image, string name = "image")
        {
            if (!IsValidUnit(unit))
            {
                return;
            }
            _drives[unit].Mount(image);
            _driveWriteProtected[unit] = false;
            _drives[unit].WriteProtected = false;
            _driveImageNames[unit] = image == null ? null : name;
            _driveImageSizes[unit] = -1;
        }

        /// <summary>True when the unit currently has a disk (HLE) or special image mounted.</summary>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>Whether media is mounted.</returns>
        public bool IsMounted(int unit)
        {
            if (!IsValidUnit(unit))
            {
                return false;
            }
            if (_hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit))
            {
                return _driveImageNames[unit] != null;
            }
            return _drives[unit].HasDisk;
        }

        // Why the drive in a unit cannot use a file, or null when neither file kind stands in the way.
        private string? DriveProblem(int unit, string path)
        {
            return CmdHdDiskImage.Problem(_iecAtUnit[unit], path)
                ?? (G64Disk.HasItsName(path) ? G64Disk.Problem(_iecAtUnit[unit], path) : null);
        }

        // Notes what is shown about the disk now in a unit.
        private void NoteDisk(int unit, string path)
        {
            _driveImageNames[unit] = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            _driveImageSizes[unit] = Directory.Exists(path) ? -1 : SafeFileLength(path);
        }

        private static long SafeFileLength(string path)
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch (IOException)
            {
                return -1;
            }
        }

        // ── IStorageMountable surface ──
        // The bay implements the storage contract so a machine registers it into its own storage
        // registry with one call (MachineBase.Storage.RegisterSlots(bay)); the machine then answers
        // storage through MachineBase like every other machine. The members below that already
        // match the contract serve it directly; the four that differ are the explicit forwarders
        // at the end of this region.

        /// <summary>Build the single storage-slot descriptor for the drive bays.</summary>
        /// <returns>The storage-slot descriptor list.</returns>
        public IReadOnlyList<StorageSlotDescriptor> GetStorageSlots()
        {
            string[] labels = new string[_driveCount];
            for (int i = 0; i < _driveCount; i++)
            {
                labels[i] = "Device " + (_firstDevice + i);
            }

            return new[]
            {
                new StorageSlotDescriptor(_slotId, MachineMediaType.Disks, _driveCount,
                    _slotDescription, _fileExtensions, _drives, labels, supportsFolderMount: true)
            };
        }

        /// <summary>Mount from a stream (parsed as a CBM image) into an HLE unit.</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="image">The image stream.</param>
        /// <param name="name">Display name.</param>
        /// <param name="readOnly">
        /// Mount the disk write protected. A special (real-ROM) unit gets a write-protected
        /// disk whatever this says. A built-in drive goes by it: writable, a SAVE changes the
        /// disk in memory only, as there is no file behind the bytes.
        /// </param>
        /// <returns><c>true</c> when mounted.</returns>
        public bool MountStream(string slotId, int unit, Stream image, string name, bool readOnly = false)
        {
            if (slotId != _slotId || !IsValidUnit(unit) || _unitEmpty[unit])
            {
                return false;
            }
            using MemoryStream ms = new MemoryStream();
            image.CopyTo(ms);
            byte[] bytes = ms.ToArray();
            if (G64Disk.IsG64(bytes) && _iecAtUnit[unit] is not LleGcrDriveBoard)
            {
                Logger.Log("Device " + (_firstDevice + unit) + " did not take " + name + ": " + G64Disk.Problem(null, name), Logger.LogLevel.Warning);
                return false;
            }

            if (_hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit) && _hooks.MountSpecialStream != null)
            {
                // No file behind the bytes: write protected (see the hook's own comment).
                _driveWriteProtected[unit] = true;
                bool special = _hooks.MountSpecialStream(unit, bytes, name);
                if (special)
                {
                    _driveImageNames[unit] = name;
                    _driveImageSizes[unit] = bytes.Length;
                }
                return special;
            }

            _drives[unit].Mount(new CbmDiskImage(bytes));
            _driveWriteProtected[unit] = readOnly;
            _drives[unit].WriteProtected = readOnly;
            _driveImageNames[unit] = name;
            _driveImageSizes[unit] = bytes.Length;
            return _drives[unit].HasDisk;
        }

        /// <summary>Mount a file/folder into a unit (via <see cref="MountDrive(int, string, bool)"/>).</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="path">Folder or image path.</param>
        /// <param name="readOnly">Mount the disk write protected (see <see cref="MountDrive(int, string, bool)"/>).</param>
        /// <returns><c>true</c> when mounted.</returns>
        public bool MountFile(string slotId, int unit, string path, bool readOnly = false) => slotId == _slotId && MountDrive(unit, path, readOnly);

        /// <summary>
        /// Why the drive in a unit cannot use a file: a <c>.g64</c> needs a real-ROM 1541 or 1571, a
        /// <c>.dhd</c> a CMD HD, and a CMD HD takes nothing else.
        /// </summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="path">The file.</param>
        /// <returns>The reason, in words for the user, or <c>null</c> when none is known.</returns>
        public string? MediaProblem(string slotId, int unit, string path)
        {
            return slotId == _slotId && IsValidUnit(unit) && !_unitEmpty[unit] ? DriveProblem(unit, path) : null;
        }

        /// <summary>The sizes of a new, empty disk file the drive in a unit takes: a CMD HD has some, a floppy drive none.</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>The sizes; empty when the drive offers none.</returns>
        public IReadOnlyList<StorageImageSize> GetImageSizes(string slotId, int unit)
        {
            return slotId == _slotId && IsValidUnit(unit) && _iecAtUnit[unit] is CmdHdDrive
                ? CmdHdDiskImage.NewDiskSizes
                : Array.Empty<StorageImageSize>();
        }

        /// <summary>
        /// Whether the disk in a unit was mounted write protected: mounted read-only, or, in a
        /// special (real-ROM) unit, mounted from bytes with no file to write to.
        /// </summary>
        /// <param name="unit">Drive unit index.</param>
        /// <returns><c>true</c> when the drive must refuse to write.</returns>
        public bool IsWriteProtected(int unit) => IsValidUnit(unit) && _driveWriteProtected[unit];

        /// <summary>Unmount an HLE unit.</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <returns><c>true</c> when a disk was ejected.</returns>
        public bool Unmount(string slotId, int unit)
        {
            if (slotId != _slotId || !IsValidUnit(unit))
            {
                return false;
            }

            // A special (LLE) unit: eject through the machine's hook; the bay clears its metadata.
            if (_hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit))
            {
                if (_driveImageNames[unit] == null || _hooks.UnmountSpecialUnit == null || !_hooks.UnmountSpecialUnit(unit))
                {
                    return false;
                }
                _driveImageNames[unit] = null;
                _driveImageSizes[unit] = -1;
                return true;
            }

            if (!_drives[unit].HasDisk)
            {
                return false;
            }
            _drives[unit].Mount((IDiskImage?)null);
            _driveWriteProtected[unit] = false;
            _drives[unit].WriteProtected = false;
            _driveImageNames[unit] = null;
            _driveImageSizes[unit] = -1;
            return true;
        }

        /// <summary>True when the slot + unit currently has media mounted.</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>Whether media is mounted.</returns>
        public bool IsMounted(string slotId, int unit) => slotId == _slotId && IsMounted(unit);

        /// <summary>Describe the media mounted in a unit, or <c>null</c> when empty.</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>The mount info, or <c>null</c>.</returns>
        public MountedMediaInfo? GetMountInfo(string slotId, int unit)
        {
            if (slotId != _slotId || !IsValidUnit(unit) || !IsMounted(unit))
            {
                return null;
            }
            // Read-only means: the drive does not write this disk. A special (real-ROM) unit
            // writes to the image file unless the disk is write protected. A built-in drive
            // writes on SAVE unless it refuses to (IECDiskDrive.RefusesWrites: the write-protect
            // switch, an image kind that cannot be written, a file marked read-only).
            // A disk mounted from bytes into a built-in drive (no file behind it) is writable
            // unless it was mounted read-only: a SAVE then changes the disk in memory only.
            // Kept on purpose (Ronny, 2026-12-27): a host without files, such as the web
            // program, needs SAVE to work that way.
            bool special = _hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit);
            // A CMD HD opens a file it may not write for reading only.
            bool readOnlyFile = _iecAtUnit[unit] is CmdHdDrive { Image.IsReadOnly: true };
            return new MountedMediaInfo(_slotId, unit, _driveImageNames[unit] ?? "image", _driveImageSizes[unit],
                isReadOnly: special ? _driveWriteProtected[unit] || readOnlyFile : _drives[unit].RefusesWrites);
        }

        /// <summary>The drive-array controller when the slot id matches, else <c>null</c>.</summary>
        /// <param name="slotId">The slot id.</param>
        /// <returns>The drive array or <c>null</c>.</returns>
        public object? GetController(string slotId) => slotId == _slotId ? _drives : null;

        /// <inheritdoc/>
        /// <remarks>
        /// A special (real-ROM) unit gets a write-protected disk whatever the flag says: a stream
        /// has no file to write to. A built-in drive goes by the flag.
        /// </remarks>
        bool IStorageMountable.Mount(string slotId, int unit, Stream image, string name, bool readOnly)
            => MountStream(slotId, unit, image, name, readOnly);

        /// <inheritdoc/>
        /// <remarks>
        /// A read-only mount is a write-protected disk, in a special (real-ROM) unit and in a
        /// built-in drive alike; otherwise the drive writes into the file.
        /// </remarks>
        bool IStorageMountable.MountFile(string slotId, int unit, string path, bool readOnly)
            => MountFile(slotId, unit, path, readOnly);

        /// <inheritdoc/>
        /// <remarks>
        /// Always 0: the bay does not scan folders. The machine's storage registry does, by the
        /// shared naming rule (<c>Disk0.d64</c> and so on), once the bay is registered into it.
        /// </remarks>
        int IStorageMountable.AutoMount(string mediaDirectory) => 0;

        // ── IIecBusMachine surface ──

        /// <summary>The kinds this machine offers (as supplied at construction).</summary>
        public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds => _availableKinds();

        /// <summary>The current bus occupants as slot info (address, kind, display name).</summary>
        public IReadOnlyList<IecDeviceSlotInfo> IecDevices
        {
            get
            {
                IReadOnlyList<KeyValuePair<int, string>> map = _manager.Devices;
                List<IecDeviceSlotInfo> list = new List<IecDeviceSlotInfo>(map.Count);
                for (int i = 0; i < map.Count; i++)
                {
                    string display = IecDeviceFactory.TryGetKind(map[i].Value, out IecDeviceKindInfo? k) && k != null
                        ? k.DisplayName
                        : map[i].Value;
                    list.Add(new IecDeviceSlotInfo(map[i].Key, map[i].Value, display));
                }
                return list;
            }
        }

        /// <summary>Attach a device kind at an IEC address.</summary>
        /// <param name="deviceNumber">Target IEC device number.</param>
        /// <param name="kindId">The kind id.</param>
        /// <returns><c>true</c> when attached.</returns>
        public bool AttachIecDevice(int deviceNumber, string kindId) => _manager.Attach(deviceNumber, kindId, IecDeviceOptions.None);

        /// <summary>
        /// Attach a device kind at an IEC address with options: the ROM bytes of a real-ROM
        /// drive (so a caller that holds them needs no file in the data folder), the folder of
        /// the directory drive, the disk file of the CMD HD.
        /// </summary>
        /// <param name="deviceNumber">Target IEC device number.</param>
        /// <param name="kindId">The kind id.</param>
        /// <param name="options">The options of the kind.</param>
        /// <returns><c>true</c> when attached.</returns>
        public bool AttachIecDevice(int deviceNumber, string kindId, IecDeviceOptions options) => _manager.Attach(deviceNumber, kindId, options);

        /// <summary>
        /// Detach the device at an IEC address. The number is empty afterwards: nothing answers
        /// there on the bus until a device is attached again (also a plain 1541, by its kind).
        /// </summary>
        /// <param name="deviceNumber">The device number.</param>
        /// <returns><c>true</c> when detached.</returns>
        public bool DetachIecDevice(int deviceNumber) => _manager.Detach(deviceNumber);

        /// <summary>Serialize the device map for host persistence.</summary>
        /// <param name="writer">The persisted-state sink.</param>
        public void WriteState(IMachineStateWriter writer) => _manager.WriteState(writer);

        /// <summary>Restore the device map, re-attaching non-default entries.</summary>
        /// <param name="reader">The persisted-state source.</param>
        public void ReadState(IMachineStateReader reader) => _manager.ReadState(reader, null);

        // ── IPrinterMachine surface ──

        /// <summary>
        /// The printers on the bus (may be empty), ascending by address: the same objects as
        /// <see cref="PrinterPorts"/>, so the printer window draws their pages as on every machine.
        /// </summary>
        public IReadOnlyList<IPrinterDevice> Printers => _printerList.Printers;

        /// <summary>
        /// Gets the printers behind the IEC printers on the bus (may be empty), ascending by address,
        /// for setting up their outputs.
        /// </summary>
        public IReadOnlyList<PortPrinter> PrinterPorts => _printerList.PrinterPorts;

        // ── IecBusManager apply/detach (the shared hardware side) ──

        private bool ApplyIecAttach(int deviceNumber, string kindId, IECDevice device, IecDeviceKindInfo info)
        {
            // Printers (devices 4..7) are captured character devices, not storage.
            if (info.Category == IecDeviceCategory.Printer)
            {
                if (device is not IECPrinter printer)
                {
                    return false;
                }
                if (_printersByDev.TryGetValue(deviceNumber, out IECPrinter? existing))
                {
                    // The printer taken off ends its print job, so its outputs get all of it.
                    existing.Printer.Flush();
                    _bus.RemoveDevice(existing);
                }
                _bus.AddDevice(printer);
                _printersByDev[deviceNumber] = printer;
                _printerList.Changed();
                _onPrintersChanged();
                return true;
            }

            int unit = deviceNumber - _firstDevice;
            if (!IsValidUnit(unit))
            {
                return AttachAboveTheUnits(deviceNumber, device, info, unit);
            }

            // Swap the live device on the bus for this unit + reset its metadata. (After a
            // detach the unit's drive object is not on the bus; RemoveDevice then does nothing.)
            _unitEmpty[unit] = false;
            _bus.RemoveDevice(_iecAtUnit[unit]);
            _bus.AddDevice(device);
            _iecAtUnit[unit] = device;
            _driveImageNames[unit] = null;
            _driveImageSizes[unit] = -1;
            _driveWriteProtected[unit] = false;

            // A machine-special kind (C128 lle1571) is wired by the machine's hook; otherwise the
            // device must be a plain HLE drive, which the bay tracks in its drive array.
            if (_hooks.OnAttachSpecial != null && _hooks.OnAttachSpecial(deviceNumber, device, info, unit))
            {
                if (device is CmdHdDrive { Image.FilePath: string diskFile })
                {
                    // The options of the attach named the disk file: it is in the drive already.
                    NoteDisk(unit, diskFile);
                }
                return true;
            }
            if (device is IECDiskDrive hle)
            {
                _drives[unit] = hle;
                return true;
            }
            // Not a printer, not special-handled, not an HLE drive → reject.
            return false;
        }

        // The printers behind the IEC printers on the bus, ascending by address.
        private void CollectPrinters(List<PortPrinter> into)
        {
            SortedDictionary<int, IECPrinter>.ValueCollection.Enumerator e = _printersByDev.Values.GetEnumerator();
            while (e.MoveNext())
            {
                into.Add(e.Current.Printer);
            }
        }

        // A drive on a device number above the bay's units (the CMD HD, up to 30). The bay has
        // no plain drive and no mounting for such a number, so only a device the machine's
        // hook wires can go there. The hook gets the number's place counted from the first
        // device like a unit (device 12 = 4), which is past the bay's own units.
        private bool AttachAboveTheUnits(int deviceNumber, IECDevice device, IecDeviceKindInfo info, int place)
        {
            if (place < 0 || info.Category != IecDeviceCategory.Drive || _hooks.OnAttachSpecial == null)
            {
                return false;
            }
            if (_aboveUnitsByDev.ContainsKey(deviceNumber))
            {
                DetachAboveTheUnits(deviceNumber);
            }
            _bus.AddDevice(device);
            if (!_hooks.OnAttachSpecial(deviceNumber, device, info, place))
            {
                _bus.RemoveDevice(device);
                return false;
            }
            _aboveUnitsByDev[deviceNumber] = device;
            return true;
        }

        private void DetachAboveTheUnits(int deviceNumber)
        {
            _bus.RemoveDevice(_aboveUnitsByDev[deviceNumber]);
            _aboveUnitsByDev.Remove(deviceNumber);
            _hooks.OnDetachUnit?.Invoke(deviceNumber, deviceNumber - _firstDevice);
        }

        private bool ApplyIecDetach(int deviceNumber, string kindId)
        {
            // Printer addresses (4..7) first.
            if (_printersByDev.TryGetValue(deviceNumber, out IECPrinter? printer))
            {
                // The printer taken off ends its print job, so its outputs get all of it.
                printer.Printer.Flush();
                _bus.RemoveDevice(printer);
                _printersByDev.Remove(deviceNumber);
                _printerList.Changed();
                _onPrintersChanged();
                return true;
            }

            if (_aboveUnitsByDev.ContainsKey(deviceNumber))
            {
                DetachAboveTheUnits(deviceNumber);
                return true;
            }

            int unit = deviceNumber - _firstDevice;
            if (!IsValidUnit(unit))
            {
                return false;
            }

            // The number is empty from here on: nothing of this unit stays on the bus, so the
            // machine gets no answer there ("device not present"), as the device map says.
            // The unit keeps a drive object that is NOT on the bus, only so that the drive
            // array never holds null; it has no disk, and Mount refuses an empty number.
            _bus.RemoveDevice(_iecAtUnit[unit]);
            IECDiskDrive fresh = new IECDiskDrive(deviceNumber, DriveModel.Vic1541);
            _iecAtUnit[unit] = fresh;
            _unitEmpty[unit] = true;
            _drives[unit] = fresh;
            _driveImageNames[unit] = null;
            _driveImageSizes[unit] = -1;
            _driveWriteProtected[unit] = false;

            // Let the machine unwind any special (LLE / burst) state it had wired for this unit.
            _hooks.OnDetachUnit?.Invoke(deviceNumber, unit);
            return true;
        }
    }
}
