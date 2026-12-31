//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.ATA;
using RetroCore.Devices.ATA;
using RetroCore.Machines.Amiga.Ide;
using RetroCore.Machines.Amiga.Storage;

namespace RetroCore.Machines.Amiga
{
    // An IDE port like the A600's, off unless the option --ide=on is given. No Amiga 500 left the
    // factory with one; boards for the processor's socket add it. Kickstart's driver asks for two things
    // only, seen in the code of 3.1.4 for the A500 and A600: Gayle's identity at $DE1000 in place of the
    // repeat of the custom chip registers, and the port at $DA0000.
    public abstract partial class AmigaMachineBase
    {
        private const string IdeSlot = "ide";
        private const string IdeOption = "--ide=";
        private const string CdRomSlot = "cdrom";
        private const string CdRomOption = "--cdrom=";

        // The drive of the option --cdrom, as slave: the hard disk that the machine starts from is the master.
        private const int CdRomUnit = 1;

        private readonly CdRomTray _cdRom = new CdRomTray("Amiga");

        // For each drive what Kickstart cannot read of its disk, in words for the user, or null.
        private readonly string?[] _unreadEnds = new string?[2];

        internal IAmigaIdePort Ide => _board.Ide;

        internal AtapiCdRomDevice? CdRomDrive => _cdRom.Drive;

        private void ConnectIde()
        {
            _board.Ide.IsEnabled = false;
            _board.Ide.OnInterruptChanged += asserted => SetPortsSource(PortsSources.Ide, asserted);
        }

        // Nothing to clock until the port is fitted.
        private void RegisterIdeClocks()
        {
        }

        // The RESET line of the board.
        private void ResetIde() => _board.Ide.Reset();

        // True when the option was for this part and the machine must start again.
        private bool TakeIdeOption(string option)
        {
            if (!option.StartsWith(IdeOption, StringComparison.Ordinal)) return false;
            string value = option.Substring(IdeOption.Length).Trim();
            bool on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!on && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--ide must be on or off, not " + value, nameof(option));
            FitIdePort(on);
            return true;
        }

        private void FitIdePort(bool on)
        {
            if (on == _board.Ide.IsEnabled) return;
            _board.Ide.IsEnabled = on;
            if (on)
            {
                RegisterDeviceByFrequency(_board.Ide.Bus, AtaBus.ClockHz, "IDE channel");
                RegisterIdeDiskSlot(2, "IDE hard disks (master, slave)");
                return;
            }
            for (int unit = 0; unit < 2; unit++) Storage.Unmount(IdeSlot, unit);
            Storage.UnregisterSlot(IdeSlot);
            DeviceScheduler!.UnregisterDevice(_board.Ide.Bus);
            _board.Ide.Reset();
        }

        private void RegisterIdeDiskSlot(int drives, string label)
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor(IdeSlot, MachineMediaType.HardDisks, drives, label, AmigaHardDiskImage.Extensions),
                mountHandler: MountIdeDisk,
                mountFileHandler: MountIdeDiskFile,
                unmountHandler: UnmountIdeDisk,
                isMountedHandler: unit => _board.Ide.Bus.HasDevice(unit));
            Storage.SetMountNote(IdeSlot, unit => _unreadEnds[unit]);
        }

        // True when the option was for this part and the machine must start again.
        private bool TakeCdRomOption(string option)
        {
            if (!option.StartsWith(CdRomOption, StringComparison.Ordinal)) return false;
            string value = option.Substring(CdRomOption.Length).Trim();
            bool on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!on && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("--cdrom must be on or off, not " + value, nameof(option));
            FitCdRomDrive(on);
            return true;
        }

        // The cable has two places. With the CD drive on it there is room for one hard disk.
        private void FitCdRomDrive(bool on)
        {
            if (on == (_cdRom.Drive != null)) return;
            if (on && _board.Ide.Bus.HasDevice(CdRomUnit))
                throw new ArgumentException("The CD drive takes the place of the second IDE hard disk. Take that disk out first.", nameof(on));
            Storage.UnregisterSlot(IdeSlot);
            if (!on)
            {
                Storage.UnregisterSlot(CdRomSlot);
                _cdRom.Remove();
                RegisterIdeDiskSlot(2, "IDE hard disks (master, slave)");
                return;
            }
            _cdRom.Fit(_board.Ide.Bus, CdRomUnit);
            RegisterIdeDiskSlot(1, "IDE hard disk (master)");
            Storage.RegisterSlot(
                new StorageSlotDescriptor(CdRomSlot, MachineMediaType.OpticalDisks, 1, "IDE CD drive (slave)", CdRomImage.FileExtensions),
                mountHandler: (unit, image, name, readOnly) => _cdRom.InsertStream(image, name),
                mountFileHandler: (unit, path, readOnly) => _cdRom.InsertFile(path),
                unmountHandler: unit => _cdRom.Eject(),
                isMountedHandler: unit => _cdRom.HasDisc,
                mediaProblemHandler: (unit, path) => CdRomImage.Problem(path));
        }

        private static string IdeController(int unit) => IdeSlot + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Kept in memory: what the machine writes is gone with the disk.
        private bool MountIdeDisk(int unit, Stream image, string name, bool readOnly)
        {
            using MemoryStream copy = new MemoryStream();
            image.CopyTo(copy);
            return AmigaHardDiskImage.TryGetDiskBytes(copy, name, out long diskBytes)
                && AttachIdeDisk(unit, diskBytes)
                && KeepOrDetach(unit, StorageManager.MountFromData(IdeController(unit), 0, name, copy.ToArray(), readOnly));
        }

        // The file itself is the disk, so writes stay.
        private bool MountIdeDiskFile(int unit, string path, bool readOnly)
        {
            long diskBytes;
            using (FileStream probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (!AmigaHardDiskImage.TryGetDiskBytes(probe, Path.GetFileName(path), out diskBytes)) return false;
            }
            return AttachIdeDisk(unit, diskBytes)
                && KeepOrDetach(unit, StorageManager.Mount(IdeController(unit), 0, path, readOnly));
        }

        private bool AttachIdeDisk(int unit, long diskBytes)
        {
            UnmountIdeDisk(unit);
            AtaDiskConfig config = AtaDiskConfig.FromBytes(diskBytes, model: "RETROCORE IDE");
            AtaHardDisk disk = new AtaHardDisk(config, deviceId: unit);
            if (!AddController(IdeController(unit), disk)) return false;
            _board.Ide.Bus.AttachDevice(disk, unit);
            _unreadEnds[unit] = AmigaHardDiskImage.UnreadEndNote(diskBytes, config);
            return true;
        }

        private bool KeepOrDetach(int unit, bool mounted)
        {
            if (!mounted) UnmountIdeDisk(unit);
            return mounted;
        }

        private bool UnmountIdeDisk(int unit)
        {
            StorageManager.Unmount(IdeController(unit), 0);
            RemoveController(IdeController(unit));
            _board.Ide.Bus.DetachDevice(unit);
            _unreadEnds[unit] = null;
            return true;
        }
    }
}
