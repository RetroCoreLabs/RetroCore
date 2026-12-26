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
            /// Wire a kind the bay does not natively handle (e.g. the C128 <c>lle1571</c>). Signature is
            /// <c>(deviceNumber, device, info, unit) → handled</c>: the device has already been swapped
            /// onto the bus for the unit and the bay's per-unit metadata reset. Returns <c>true</c> when
            /// the machine recognised and finished wiring it, or <c>false</c> to leave the bay's default
            /// HLE handling in effect.
            /// </summary>
            public Func<int, IECDevice, IecDeviceKindInfo, int, bool>? OnAttachSpecial;

            /// <summary>
            /// Unwind any machine-specific state for a unit when it is detached back to a default HLE
            /// 1541 (the C128 tears down its burst wiring + boot posture here). Signature is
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
            /// </summary>
            public Func<int, string, bool>? MountSpecialUnit;

            /// <summary>
            /// Load image bytes into a special (non-HLE) unit; return <c>true</c> when handled. The bay
            /// records the display name / size itself. Signature is <c>(unit, bytes, name) → ok</c>.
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

        // The printers on the bus as the machine hands them out (the shared list, read again after
        // a printer is attached or detached).
        private readonly PrinterPortList _printerList;
        private readonly string?[] _driveImageNames;
        private readonly long[] _driveImageSizes;
        private readonly IecBusManager _manager;

        /// <summary>
        /// Construct the drive bay: create the HLE drives, add them to the bus, and seed the default
        /// device map (four 1541s).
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
            SpecialHooks? hooks = null)
        {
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

            for (int i = 0; i < driveCount; i++)
            {
                _drives[i] = new IECDiskDrive(firstDevice + i);
                _driveImageSizes[i] = -1;
                _bus.AddDevice(_drives[i]);   // reachable over the real bit-level bus
                _iecAtUnit[i] = _drives[i];
            }

            // Default map = four HLE 1541s (already created above → seed without re-applying).
            _manager = new IecBusManager(ApplyIecAttach, ApplyIecDetach, onChanged);
            for (int i = 0; i < driveCount; i++)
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
        /// <returns><c>true</c> when mounted; <c>false</c> when the unit is invalid or the path could not be read.</returns>
        public bool MountDrive(int unit, string path)
        {
            if (!IsValidUnit(unit))
            {
                return false;
            }

            bool ok;
            if (_hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit) && _hooks.MountSpecialUnit != null)
            {
                // A machine-special unit (C128 LLE 1571): the hook loads the image into the drive;
                // the bay still owns the display name / size so IsMounted / GetMountInfo are uniform.
                ok = _hooks.MountSpecialUnit(unit, path);
            }
            else
            {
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
                _driveImageNames[unit] = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                _driveImageSizes[unit] = Directory.Exists(path) ? -1 : SafeFileLength(path);
            }
            return ok;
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
        /// <returns><c>true</c> when mounted.</returns>
        public bool MountStream(string slotId, int unit, Stream image, string name)
        {
            if (slotId != _slotId || !IsValidUnit(unit))
            {
                return false;
            }
            using MemoryStream ms = new MemoryStream();
            image.CopyTo(ms);
            byte[] bytes = ms.ToArray();

            if (_hooks.IsSpecialUnit != null && _hooks.IsSpecialUnit(unit) && _hooks.MountSpecialStream != null)
            {
                bool special = _hooks.MountSpecialStream(unit, bytes, name);
                if (special)
                {
                    _driveImageNames[unit] = name;
                    _driveImageSizes[unit] = bytes.Length;
                }
                return special;
            }

            _drives[unit].Mount(new CbmDiskImage(bytes));
            _driveImageNames[unit] = name;
            _driveImageSizes[unit] = bytes.Length;
            return _drives[unit].HasDisk;
        }

        /// <summary>Mount a file/folder into a unit (via <see cref="MountDrive(int, string)"/>).</summary>
        /// <param name="slotId">The slot id (must match this bay's slot).</param>
        /// <param name="unit">Drive unit index.</param>
        /// <param name="path">Folder or image path.</param>
        /// <returns><c>true</c> when mounted.</returns>
        public bool MountFile(string slotId, int unit, string path) => slotId == _slotId && MountDrive(unit, path);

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
            return new MountedMediaInfo(_slotId, unit, _driveImageNames[unit] ?? "image", _driveImageSizes[unit], isReadOnly: true);
        }

        /// <summary>The drive-array controller when the slot id matches, else <c>null</c>.</summary>
        /// <param name="slotId">The slot id.</param>
        /// <returns>The drive array or <c>null</c>.</returns>
        public object? GetController(string slotId) => slotId == _slotId ? _drives : null;

        /// <inheritdoc/>
        /// <remarks>The drives are always read as served; the read-only flag does not change what they do.</remarks>
        bool IStorageMountable.Mount(string slotId, int unit, Stream image, string name, bool readOnly)
            => MountStream(slotId, unit, image, name);

        /// <inheritdoc/>
        /// <remarks>The drives are always read as served; the read-only flag does not change what they do.</remarks>
        bool IStorageMountable.MountFile(string slotId, int unit, string path, bool readOnly)
            => MountFile(slotId, unit, path);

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

        /// <summary>Detach the device at an IEC address, restoring the default.</summary>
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
                return false;
            }

            // Swap the live device on the bus for this unit + reset its metadata.
            _bus.RemoveDevice(_iecAtUnit[unit]);
            _bus.AddDevice(device);
            _iecAtUnit[unit] = device;
            _driveImageNames[unit] = null;
            _driveImageSizes[unit] = -1;

            // A machine-special kind (C128 lle1571) is wired by the machine's hook; otherwise the
            // device must be a plain HLE drive, which the bay tracks in its drive array.
            if (_hooks.OnAttachSpecial != null && _hooks.OnAttachSpecial(deviceNumber, device, info, unit))
            {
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

            int unit = deviceNumber - _firstDevice;
            if (!IsValidUnit(unit))
            {
                return false;
            }

            _bus.RemoveDevice(_iecAtUnit[unit]);
            IECDiskDrive fresh = new IECDiskDrive(deviceNumber, DriveModel.Vic1541);
            _bus.AddDevice(fresh);
            _iecAtUnit[unit] = fresh;
            _drives[unit] = fresh;
            _driveImageNames[unit] = null;
            _driveImageSizes[unit] = -1;

            // Let the machine unwind any special (LLE / burst) state it had wired for this unit.
            _hooks.OnDetachUnit?.Invoke(deviceNumber, unit);
            return true;
        }
    }
}
