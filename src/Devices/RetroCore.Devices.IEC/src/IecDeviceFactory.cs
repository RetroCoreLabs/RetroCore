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
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// Per-kind options a caller supplies when creating an IEC device. Which
    /// fields matter depends on the kind: <c>lle1571</c> reads <see cref="RomBytes"/>,
    /// the <c>dir</c> directory floppy reads <see cref="FolderPath"/>; the plain HLE
    /// drives ignore both (a disk image is mounted afterwards through the storage path).
    /// </summary>
    public sealed class IecDeviceOptions
    {
        /// <summary>Shared empty options — no ROM, no folder.</summary>
        public static readonly IecDeviceOptions None = new IecDeviceOptions();

        /// <summary>
        /// The 32 KB genuine 1571 ROM for the <c>lle1571</c> kind. When <c>null</c>
        /// the factory auto-resolves it from the drive media folder
        /// (<see cref="Lle1571Drive.ResolveDefaultRom"/>), and refuses to build the drive
        /// when no good ROM file is there.
        /// </summary>
        public byte[]? RomBytes { get; set; }

        /// <summary>The host folder to serve as a disk for the <c>dir</c> kind, or <c>null</c> to leave it empty.</summary>
        public string? FolderPath { get; set; }

        /// <summary>The disk file of the <c>cmdhd</c> kind (.dhd), or null for a drive with no disk.</summary>
        public string? HardDiskPath { get; set; }

        /// <summary>
        /// Size of a new disk file for the <c>cmdhd</c> kind: "HD-20", "HD-40", "HD-100" or
        /// "HD-200". Only used when <see cref="HardDiskPath"/> names a file that is not there
        /// yet; null or another text gives an HD-200.
        /// </summary>
        public string? HardDiskModel { get; set; }
    }

    /// <summary>
    /// Selects and constructs a concrete Commodore IEC device from a stable kind id.
    /// The single place that knows the concrete device classes; the catalogue it
    /// exposes is described by neutral <see cref="IecDeviceKindInfo"/> POCOs so hosts
    /// and the CLI can present the choices without depending on these classes.
    /// </summary>
    /// <remarks>
    /// Each kind is one <see cref="IecDeviceKind"/> entry (descriptor + create function) made by
    /// one method in this class and listed once; the catalogue, the lookup by id, the burst
    /// question and <see cref="Create"/> all read that list. Adding a kind is one such method
    /// and one line in the list.
    ///
    /// Kinds: <c>1541</c>, <c>1571</c>, <c>1581</c> (HLE <see cref="IECDiskDrive"/> by
    /// <see cref="DriveModel"/>); <c>lle1571</c> (the genuine-ROM <see cref="Lle1571Drive"/>
    /// used for C128 CP/M over burst); <c>dir</c> (a 1541 pointed at a host folder); and
    /// <c>printer-mps803</c> (an <see cref="IECPrinter"/>). Drives answer #8-#11, printers #4-#7.
    /// </remarks>
    public static class IecDeviceFactory
    {
        // Kind ids — the stable strings the CLI / config persist.
        /// <summary>Kind id for the HLE 1541 drive.</summary>
        public const string Kind1541 = "1541";
        /// <summary>Kind id for the HLE 1571 drive.</summary>
        public const string Kind1571 = "1571";
        /// <summary>Kind id for the HLE 1581 drive.</summary>
        public const string Kind1581 = "1581";
        /// <summary>Kind id for the genuine-ROM (LLE) 1571 drive.</summary>
        public const string KindLle1571 = "lle1571";
        /// <summary>
        /// Kind id of the real-ROM 1581: the drive's own processor runs the 1581 ROM on a
        /// <c>.d81</c> image.
        /// </summary>
        public const string KindLle1581 = "lle1581";

        /// <summary>Kind id for the genuine-ROM (LLE) 1541 drive.</summary>
        public const string KindLle1541 = "lle1541";
        /// <summary>
        /// Kind id of the CMD HD hard drive: the drive's own processor runs its boot ROM on a
        /// hard disk file (.dhd).
        /// </summary>
        public const string KindCmdHd = "cmdhd";
        /// <summary>Kind id for the directory (folder-as-disk) drive.</summary>
        public const string KindDir = "dir";
        /// <summary>Kind id for the MPS-803 printer.</summary>
        public const string KindPrinterMps803 = "printer-mps803";

        private const int DriveMinAddress = 8;
        private const int DriveMaxAddress = 11;

        /// <summary>
        /// The highest device number a drive kind can be given: 30, the number the CMD HD
        /// answers as from its boot ROM (CMD HD manual, "default device number"; the serial
        /// bus has no device above 30). The floppy drives stop at 11.
        /// </summary>
        public const int HighestDriveAddress = 30;
        private const int PrinterMinAddress = 4;
        private const int PrinterMaxAddress = 7;

        private static readonly string[] DiskExts1541 = { ".d64" };
        private static readonly string[] DiskExts1571 = { ".d64", ".d71" };
        // The real-ROM drives also read raw tracks (.g64); the built-in drives work with files and sectors only.
        private static readonly string[] DiskExtsLle1541 = { ".d64", ".g64" };
        private static readonly string[] DiskExtsLle1571 = { ".d64", ".d71", ".g64" };
        private static readonly string[] DiskExts1581 = { ".d81" };
        private static readonly string[] DiskExtsAll = { ".d64", ".d71", ".d81" };
        private static readonly string[] DiskExtsCmdHd = { ".dhd" };
        private static readonly string[] NoExts = Array.Empty<string>();

        // Every kind, one entry each, in the order the user is shown them. An entry is complete:
        // its descriptor and its create function come from one method below. To add a kind,
        // write such a method and add it to this list.
        private static readonly IecDeviceKind[] s_kinds =
        {
            Hle1541Kind(),
            Hle1571Kind(),
            Hle1581Kind(),
            Lle1571Kind(),
            Lle1581Kind(),
            Lle1541Kind(),
            CmdHdKind(),
            DirectoryKind(),
            PrinterMps803Kind(),
        };

        // The descriptors of s_kinds, same order: what hosts and the CLI list.
        private static readonly IecDeviceKindInfo[] s_catalogue = BuildCatalogue(s_kinds);

        /// <summary>The full catalogue of selectable IEC device kinds.</summary>
        public static IReadOnlyList<IecDeviceKindInfo> Catalogue => s_catalogue;

        /// <summary>
        /// Look up a kind by its id (case-insensitive).
        /// </summary>
        /// <param name="kindId">The kind id to find.</param>
        /// <param name="info">Receives the descriptor when found.</param>
        /// <returns><c>true</c> when a kind with that id exists.</returns>
        public static bool TryGetKind(string kindId, out IecDeviceKindInfo? info)
        {
            IecDeviceKind? kind = FindKind(kindId);
            info = kind?.Info;
            return kind != null;
        }

        /// <summary>
        /// Whether the device produced by <paramref name="kindId"/> reports that it
        /// needs the C128 burst (fast-serial) cross-wiring to function — true only
        /// for <c>lle1571</c> today (the kind's entry says so). The machine consults this when attaching so it wires
        /// the CIA1 fast-serial path only when a genuine 1571 is present.
        /// </summary>
        /// <param name="kindId">The kind id.</param>
        /// <returns><c>true</c> for a kind that needs it, <c>false</c> otherwise and for an unknown id.</returns>
        public static bool NeedsBurstWiring(string kindId)
        {
            IecDeviceKind? kind = FindKind(kindId);
            return kind != null && kind.NeedsBurstWiring;
        }

        /// <summary>
        /// Whether a kind is a real-ROM drive (<c>lle1541</c>, <c>lle1571</c>, <c>lle1581</c>, <c>cmdhd</c>): a drive with its
        /// own processor running the drive's ROM. Such a drive needs a machine that mounts disks
        /// into it and lets the KERNAL talk to it over the bus (today the C128); a machine that
        /// cannot leaves these kinds out of the list it offers.
        /// </summary>
        /// <param name="kindId">The kind id; letter case does not matter.</param>
        /// <returns><c>true</c> for a real-ROM drive kind, <c>false</c> otherwise and for an unknown id.</returns>
        public static bool IsRealRomDrive(string kindId)
        {
            return string.Equals(kindId, KindLle1541, StringComparison.OrdinalIgnoreCase)
                || string.Equals(kindId, KindLle1571, StringComparison.OrdinalIgnoreCase)
                || string.Equals(kindId, KindLle1581, StringComparison.OrdinalIgnoreCase)
                || string.Equals(kindId, KindCmdHd, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Construct the concrete IEC device for <paramref name="kindId"/> at
        /// <paramref name="deviceNumber"/>.
        /// </summary>
        /// <param name="kindId">One of the catalogue kind ids.</param>
        /// <param name="deviceNumber">IEC device number (drives 8-11, printers 4-7).</param>
        /// <param name="options">Per-kind options (ROM bytes, folder path). Pass <see cref="IecDeviceOptions.None"/> when not needed.</param>
        /// <returns>The constructed device, ready to add to an <see cref="IECBus"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="kindId"/> is not a known kind.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="deviceNumber"/> is outside the kind's valid address range.</exception>
        /// <exception cref="FileNotFoundException">
        /// Thrown for <c>lle1571</c> when no ROM bytes were handed in and no good ROM file is in the
        /// drive's ROM folder. The message names the folder and the file names
        /// (<see cref="Lle1571Drive.DescribeMissingRom"/>).
        /// </exception>
        public static IECDevice Create(string kindId, int deviceNumber, IecDeviceOptions options)
        {
            IecDeviceKind? kind = FindKind(kindId);
            if (kind == null)
            {
                throw new ArgumentException($"Unknown IEC device kind '{kindId}'.", nameof(kindId));
            }
            if (!kind.Info.AllowsAddress(deviceNumber))
            {
                throw new ArgumentOutOfRangeException(nameof(deviceNumber),
                    $"Device {deviceNumber} is out of range for kind '{kindId}' ({kind.Info.MinAddress}-{kind.Info.MaxAddress}).");
            }

            return kind.Create(deviceNumber, options ?? IecDeviceOptions.None);
        }

        // ── The kinds: one method each, descriptor and create function together ──

        // Real disk drives mount a disk IMAGE only (d64/d71/d81) — never a host folder.
        private static IecDeviceKind Hle1541Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(Kind1541, "Commodore 1541 (HLE)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExts1541, supportsFolderMount: false),
                Create1541);
        }

        private static IECDevice Create1541(int deviceNumber, IecDeviceOptions options)
        {
            return new IECDiskDrive(deviceNumber, DriveModel.Vic1541);
        }

        private static IecDeviceKind Hle1571Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(Kind1571, "Commodore 1571 (HLE)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExts1571, supportsFolderMount: false),
                Create1571);
        }

        private static IECDevice Create1571(int deviceNumber, IecDeviceOptions options)
        {
            return new IECDiskDrive(deviceNumber, DriveModel.Vic1571);
        }

        private static IecDeviceKind Hle1581Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(Kind1581, "Commodore 1581 (HLE)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExts1581, supportsFolderMount: false),
                Create1581);
        }

        private static IECDevice Create1581(int deviceNumber, IecDeviceOptions options)
        {
            return new IECDiskDrive(deviceNumber, DriveModel.Vic1581);
        }

        // A real-ROM drive IS its ROM: the 6502 on the drive board runs it. With no ROM the
        // board would run on all-zero bytes and answer nothing on the bus, and the user would
        // see a drive that is "there" and never works. So no such drive is built without a
        // good ROM: the caller gets an error that names the folder and the file names. (The
        // drive classes themselves still build on a placeholder when handed null; their
        // wiring tests use that on purpose.)
        private static byte[] GoodRom(byte[]? rom, string driveName, int size, string missingText, string model)
        {
            if (rom == null)
            {
                throw new FileNotFoundException(missingText);
            }
            if (rom.Length != size)
            {
                throw new ArgumentException(
                    "The ROM handed in for the " + driveName + " is "
                    + rom.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes; a " + model + " ROM is "
                    + size.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes.",
                    "options");
            }
            return rom;
        }

        // The real-ROM 1571: the only kind that needs the C128 burst lines wired across.
        private static IecDeviceKind Lle1571Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(KindLle1571, "Commodore 1571 (genuine ROM / LLE)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExtsLle1571, supportsFolderMount: false),
                CreateLle1571,
                needsBurstWiring: true);
        }

        private static IECDevice CreateLle1571(int deviceNumber, IecDeviceOptions options)
        {
            // Genuine-ROM 1571. Prefer caller-supplied ROM bytes; otherwise
            // auto-resolve from the drive media folder so an attach at any
            // device number still gets a real ROM (the parameterless drive
            // constructor only auto-resolves for device #8).
            byte[] rom = GoodRom(options.RomBytes ?? Lle1571Drive.ResolveDefaultRom(),
                Lle1571Drive.DriveDisplayName, Lle1571Drive.RomImageSize, Lle1571Drive.DescribeMissingRom(), "1571");
            return new Lle1571Drive(rom, deviceNumber);
        }

        // The real-ROM 1581: a drive processor running the 1581 ROM on a .d81 image, with the
        // fast serial (burst) lines. Like the other real-ROM drives it needs a machine that
        // clocks it and mounts disks into it (see IsRealRomDrive).
        private static IecDeviceKind Lle1581Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(KindLle1581, "Commodore 1581 (genuine ROM / LLE)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExts1581, supportsFolderMount: false),
                CreateLle1581,
                needsBurstWiring: true);
        }

        private static IECDevice CreateLle1581(int deviceNumber, IecDeviceOptions options)
        {
            // As for the 1571: the caller's ROM bytes, else the ROM file of the drive's ROM folder.
            byte[] rom = GoodRom(options.RomBytes ?? Lle1581Drive.ResolveDefaultRom(),
                Lle1581Drive.DriveDisplayName, Lle1581Drive.RomImageSize, Lle1581Drive.DescribeMissingRom(), "1581");
            return new Lle1581Drive(rom, deviceNumber);
        }

        // The CMD HD: a drive processor running the CMD boot ROM on a hard disk file, slow
        // serial only. The device number given is only the label in the machine's device
        // list: the drive itself answers as 30 from its boot ROM, or as the number stored on
        // its disk once its system is installed (12 after CREATE SYS; measured by the CMD HD
        // tests). Its disk file is the one of IecDeviceOptions.HardDiskPath, or is put in later
        // through the drive slot (IecRealRomDrives.Mount). The machine must have the SCSI disk model registered before the
        // drive is made (the drive makes its disk through the SCSI bus factory).
        private static IecDeviceKind CmdHdKind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(KindCmdHd, "CMD HD hard drive (real boot ROM)", IecDeviceCategory.Drive,
                    DriveMinAddress, HighestDriveAddress, DiskExtsCmdHd, supportsFolderMount: false),
                CreateCmdHd,
                needsBurstWiring: false);
        }

        private static IECDevice CreateCmdHd(int deviceNumber, IecDeviceOptions options)
        {
            // As for the other real-ROM drives: the caller's ROM bytes, else the ROM file of the drive's folder.
            byte[] rom = GoodRom(options.RomBytes ?? CmdHdDrive.FindRom(),
                CmdHdDrive.DriveDisplayName, CmdHdDrive.RomImageSize, CmdHdDrive.DescribeMissingRom(), "CMD HD");
            CmdHdModel model;
            if (!CmdHdDiskImage.TryParseModel(options.HardDiskModel, out model))
            {
                model = CmdHdModel.Hd200;
            }
            CmdHdDiskImage? image = string.IsNullOrEmpty(options.HardDiskPath)
                ? null
                : CmdHdDiskImage.OpenOrCreate(options.HardDiskPath!, model);
            return new CmdHdDrive(rom, image, deviceNumber);
        }

        // The real-ROM 1541: a drive processor running the 1541 ROM, slow serial only, so no
        // burst lines. It needs a machine that clocks a real-ROM drive and mounts disks into it
        // (see IsRealRomDrive).
        private static IecDeviceKind Lle1541Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(KindLle1541, "Commodore 1541 (genuine ROM / LLE)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExtsLle1541, supportsFolderMount: false),
                CreateLle1541,
                needsBurstWiring: false);
        }

        private static IECDevice CreateLle1541(int deviceNumber, IecDeviceOptions options)
        {
            // As for the 1571: the caller's ROM bytes, else the ROM file of the drive's ROM folder.
            byte[] rom = GoodRom(options.RomBytes ?? Lle1541Drive.ResolveDefaultRom(),
                Lle1541Drive.DriveDisplayName, Lle1541Drive.RomImageSize, Lle1541Drive.DescribeMissingRom(), "1541");
            return new Lle1541Drive(rom, deviceNumber);
        }

        // The directory-floppy is the ONLY kind that mounts a host folder as a disk.
        private static IecDeviceKind DirectoryKind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(KindDir, "Directory floppy (host folder as disk)", IecDeviceCategory.Drive,
                    DriveMinAddress, DriveMaxAddress, DiskExtsAll, supportsFolderMount: true),
                CreateDirectory);
        }

        private static IECDevice CreateDirectory(int deviceNumber, IecDeviceOptions options)
        {
            // A 1541 that is (optionally) pointed straight at a host folder.
            IECDiskDrive dir = new IECDiskDrive(deviceNumber, DriveModel.Vic1541);
            if (!string.IsNullOrEmpty(options.FolderPath))
            {
                dir.Mount(new FolderDiskImage(options.FolderPath!));
            }
            return dir;
        }

        private static IecDeviceKind PrinterMps803Kind()
        {
            return new IecDeviceKind(
                new IecDeviceKindInfo(KindPrinterMps803, "Commodore MPS-803 printer", IecDeviceCategory.Printer,
                    PrinterMinAddress, PrinterMaxAddress, NoExts, supportsFolderMount: false),
                CreatePrinterMps803);
        }

        private static IECDevice CreatePrinterMps803(int deviceNumber, IecDeviceOptions options)
        {
            return new IECPrinter(deviceNumber);
        }

        // ── Helpers ──

        // The entry with a kind id (case ignored), or null.
        private static IecDeviceKind? FindKind(string kindId)
        {
            for (int i = 0; i < s_kinds.Length; i++)
            {
                if (string.Equals(s_kinds[i].Info.KindId, kindId, StringComparison.OrdinalIgnoreCase))
                {
                    return s_kinds[i];
                }
            }
            return null;
        }

        // The descriptors of the kinds, in order. Two kinds with one id would make the second
        // unreachable by id, so that is refused here, when the list is first used.
        private static IecDeviceKindInfo[] BuildCatalogue(IecDeviceKind[] kinds)
        {
            IecDeviceKindInfo[] catalogue = new IecDeviceKindInfo[kinds.Length];
            for (int i = 0; i < kinds.Length; i++)
            {
                for (int earlier = 0; earlier < i; earlier++)
                {
                    if (string.Equals(kinds[earlier].Info.KindId, kinds[i].Info.KindId, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"IEC device kind id '{kinds[i].Info.KindId}' is in the list twice.");
                    }
                }
                catalogue[i] = kinds[i].Info;
            }
            return catalogue;
        }
    }
}
