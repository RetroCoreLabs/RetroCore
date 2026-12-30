//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga
{
    // The A590 hard disk unit in the expansion slot, off unless an option fits it.
    public abstract partial class AmigaMachineBase
    {
        private const string A590Slot = "a590";
        private const string A590Option = "--a590=";
        private const string A590MemoryOption = "--a590ram=";
        private const string ScsiSlot = "scsi";

        // The plain disk of the shared SCSI presets: its size comes from the image.
        private const string PlainDisk = "GenericDisk";

        private A590Board? _a590;
        private FastMemoryCard? _a590Memory;
        private RomSlotResult? _a590Rom;
        private int _a590Kilobytes;

        internal A590Board? A590 => _a590;

        internal AutoconfigChain Expansion => _board.Expansion;

        // Nothing is connected or clocked until the unit is fitted.
        private void ConnectScsi()
        {
        }

        private void RegisterScsiClocks()
        {
        }

        // The RESET line of the board: every card in the slot loses its address.
        private void ResetScsi() => _board.Expansion.Reset();

        private void PowerOnScsi() => _a590Memory?.PowerOff();

        // True when the option was for this part and the machine must start again.
        private bool TakeScsiOption(string option)
        {
            if (option.StartsWith(A590Option, StringComparison.Ordinal))
            {
                ChooseA590(option.Substring(A590Option.Length).Trim());
                return true;
            }
            if (!option.StartsWith(A590MemoryOption, StringComparison.Ordinal)) return false;
            string size = option.Substring(A590MemoryOption.Length).Trim();
            if (size != "0" && size != "512" && size != "1024" && size != "2048")
                throw new ArgumentException("--a590ram must be 0, 512, 1024 or 2048, not " + size, nameof(option));
            _a590Kilobytes = int.Parse(size, System.Globalization.CultureInfo.InvariantCulture);
            FillExpansionSlot();
            return true;
        }

        private void ChooseA590(string value)
        {
            if (string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                RemoveA590();
                return;
            }
            bool usual = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!usual && !IsKnownA590Rom(value))
                throw new ArgumentException("--a590 must be off, on or the version of a boot ROM, not " + value, nameof(value));
            // Without a ROM the unit is there but Kickstart cannot start from it; the ROM report says so.
            _a590Rom = FindRom(A590Slot, usual ? RomVariantCatalogue.DefaultChoice : value);
            ReportRoms();
            if (_a590 == null) FitA590();
            FillExpansionSlot();
        }

        private bool IsKnownA590Rom(string version)
        {
            MachineRomVariantAttribute[] known = RomVariantCatalogue.KnownVariants(GetType(), A590Slot);
            for (int i = 0; i < known.Length; i++)
            {
                if (string.Equals(known[i].Id, version, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void FitA590()
        {
            A590Board unit = new A590Board(_board.Bus);
            _a590 = unit;
            unit.OnInterruptChanged += asserted => SetPortsSource(PortsSources.Scsi, asserted);
            RegisterDeviceByFrequency(unit, A590Board.ScsiClockHz, "A590");
            AddController(ScsiSlot, unit);
            ScsiStorageSlot disks = new ScsiStorageSlot(
                unit, ScsiSlot, A590Board.DiskAddresses, -1, "Amiga",
                StorageManager.Mount, StorageManager.MountFromData, StorageManager.Unmount,
                PlainDisk, null, null);
            Storage.RegisterSlot(
                disks.Descriptor(ScsiSlot, "A590 SCSI disks; unit = SCSI address, 0 to 6"),
                mountHandler: disks.MountStream,
                unmountHandler: disks.Unmount,
                isMountedHandler: disks.IsMounted,
                mountTypedFileHandler: disks.MountFile,
                suggestDeviceTypeHandler: disks.SuggestDeviceType,
                describeUnitHandler: disks.Describe);
            DebugBuses.Register("SCSI", BusKind.Scsi, unit.Bus);
        }

        private void RemoveA590()
        {
            if (_a590 == null) return;
            // First out of the slot: that takes its memory off the bus and its interrupt off the wire.
            A590Board unit = _a590;
            _a590 = null;
            _a590Rom = null;
            FillExpansionSlot();
            ReportRoms();
            for (int id = 0; id < A590Board.DiskAddresses; id++) Storage.Unmount(ScsiSlot, id);
            Storage.UnregisterSlot(ScsiSlot);
            RemoveController(ScsiSlot);
            DebugBuses.Remove(unit.Bus);
            DeviceScheduler!.UnregisterDevice(unit);
        }

        // The memory sockets are in the unit, so without the unit there is no memory. Kickstart sees the
        // memory as a second card behind the controller.
        private void FillExpansionSlot()
        {
            _a590Memory = _a590 != null && _a590Kilobytes != 0
                ? new FastMemoryCard(_board.Bus, "A590 memory", _a590Kilobytes * 1024, A590Board.MemoryProduct)
                : null;
            if (_a590 == null)
            {
                _board.Expansion.SetCards();
                return;
            }
            _a590.SetRom(_a590Rom != null && _a590Rom.IsSatisfied ? _a590Rom.Data : Array.Empty<byte>(), _a590Memory != null);
            if (_a590Memory == null) _board.Expansion.SetCards(_a590);
            else _board.Expansion.SetCards(_a590, _a590Memory);
        }
    }
}
