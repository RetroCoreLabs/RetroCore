//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;
using RetroCore.Machines.Amiga.Floppy;
using RetroIO.Storage.Formats.Images;

namespace RetroCore.Machines.Amiga
{
    // The floppy drives.
    public abstract partial class AmigaMachineBase
    {
        /// <summary>
        /// The storage slot of the floppy drives; the unit is the number of the drive, 0 for DF0.
        /// </summary>
        public const string FloppySlot = "floppy0";

        /// <summary>
        /// The option with the number of floppy drives.
        /// </summary>
        public const string FloppyDrivesOption = "floppy-drives";

        private static readonly string[] s_driveNames = { "DF0:", "DF1:", "DF2:", "DF3:" };

        private AmigaFloppyCable _floppy = null!;

        internal AmigaFloppyDrive Drive0 => _floppy.Drive(0);

        internal AmigaFloppyCable Floppy => _floppy;

        private void ConnectFloppy()
        {
            _floppy = new AmigaFloppyCable(_board.Paula, _board.CiaB, ShowDriveLight, () => (DeviceScheduler?.CurrentTick ?? 0) * 2 / _model.ClocksPerColorClock, _model.InsideDriveHasIdentity);
            RegisterFloppySlot();
        }

        private void RegisterFloppyClocks() => RegisterDeviceByFrequency(_floppy, PalClockHz / AmigaFloppyCable.CpuClocksPerCell, "Floppy drives");

        // The RESET line of the board: all motors stop.
        private void ResetFloppy() => _floppy.Reset();

        // Bits 5 to 2 of CIA-A port A.
        private byte DriveStatusLines() => _floppy.StatusLines();

        // CIA-B port B.
        private void SetDriveControlLines(byte lines) => _floppy.SetControlLines(lines);

        // True when the option was for this part and the machine must start again: the system looks for
        // drives only when it starts.
        private bool TakeFloppyOption(string option)
        {
            const string name = "--" + FloppyDrivesOption + "=";
            if (!option.StartsWith(name, StringComparison.Ordinal)) return false;
            string text = option.Substring(name.Length).Trim();
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 1 || count > AmigaFloppyCable.MostDrives)
                throw new ArgumentException("--" + FloppyDrivesOption + " must be 1, 2, 3 or 4, not " + text + ".", nameof(option));
            // The disks stay in the drives when nothing changes.
            if (count == _floppy.DriveCount) return false;
            Storage.UnregisterSlot(FloppySlot);
            _floppy.SetDriveCount(count);
            RegisterFloppySlot();
            return true;
        }

        private void RegisterFloppySlot()
        {
            string[] names = new string[_floppy.DriveCount];
            Array.Copy(s_driveNames, names, names.Length);
            Storage.RegisterSlot(
                new StorageSlotDescriptor(FloppySlot, MachineMediaType.Disks, names.Length, "Amiga floppy drive",
                    new[] { ".adf" }, unitLabels: names),
                mountHandler: InsertDisk,
                unmountHandler: EjectDisk,
                isMountedHandler: unit => _floppy.Drive(unit).HasDisk,
                mediaProblemHandler: FindDiskProblem);
        }

        private bool InsertDisk(int unit, Stream image, string name, bool readOnly)
        {
            string? problem = OpenDisk(image, readOnly, out AdfTrackImage? disk);
            if (disk == null)
            {
                Logger.Log("[Amiga] " + name + " does not go in " + s_driveNames[unit] + " " + problem, Logger.LogLevel.Warning);
                return false;
            }
            _floppy.CatchUp();
            _floppy.Drive(unit).Insert(disk);
            return true;
        }

        private bool EjectDisk(int unit)
        {
            _floppy.CatchUp();
            _floppy.Drive(unit).Eject();
            return true;
        }

        private static string? FindDiskProblem(int unit, string path)
        {
            try
            {
                using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return OpenDisk(file, true, out _);
            }
            catch (IOException ex)
            {
                return ex.Message;
            }
        }

        // The disk, or why it does not fit. A double density drive cannot read a disk with 22 sectors on
        // a track: only a high density drive turns it at half speed.
        private static string? OpenDisk(Stream image, bool readOnly, out AdfTrackImage? disk)
        {
            disk = null;
            AdfTrackImage opened;
            try
            {
                opened = new AdfTrackImage(image, readOnly);
            }
            catch (InvalidDataException ex)
            {
                return ex.Message + ".";
            }
            if (opened.IsHighDensity) return "This is a high density disk, and the drive is double density (880 KB).";
            disk = opened;
            return null;
        }

        // The light of a drive follows its motor.
        private void ShowDriveLight(int drive, bool on) => StorageManager.SetDriveActive(FloppySlot, drive, on);
    }
}
