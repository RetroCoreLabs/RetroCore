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
    }

    /// <summary>
    /// Selects and constructs a concrete Commodore IEC device from a stable kind id.
    /// The single place that knows the concrete device classes; the catalogue it
    /// exposes is described by neutral <see cref="IecDeviceKindInfo"/> POCOs so hosts
    /// and the CLI can present the choices without depending on these classes.
    /// </summary>
    /// <remarks>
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
        /// <summary>Kind id for the directory (folder-as-disk) drive.</summary>
        public const string KindDir = "dir";
        /// <summary>Kind id for the MPS-803 printer.</summary>
        public const string KindPrinterMps803 = "printer-mps803";

        private const int DriveMinAddress = 8;
        private const int DriveMaxAddress = 11;
        private const int PrinterMinAddress = 4;
        private const int PrinterMaxAddress = 7;

        private static readonly string[] DiskExts1541 = { ".d64" };
        private static readonly string[] DiskExts1571 = { ".d64", ".d71" };
        private static readonly string[] DiskExts1581 = { ".d81" };
        private static readonly string[] DiskExtsAll = { ".d64", ".d71", ".d81" };
        private static readonly string[] NoExts = Array.Empty<string>();

        private static readonly IecDeviceKindInfo[] s_catalogue =
        {
            // Real disk drives mount a disk IMAGE only (d64/d71/d81) — never a host folder.
            new IecDeviceKindInfo(Kind1541, "Commodore 1541 (HLE)", IecDeviceCategory.Drive,
                DriveMinAddress, DriveMaxAddress, DiskExts1541, supportsFolderMount: false),
            new IecDeviceKindInfo(Kind1571, "Commodore 1571 (HLE)", IecDeviceCategory.Drive,
                DriveMinAddress, DriveMaxAddress, DiskExts1571, supportsFolderMount: false),
            new IecDeviceKindInfo(Kind1581, "Commodore 1581 (HLE)", IecDeviceCategory.Drive,
                DriveMinAddress, DriveMaxAddress, DiskExts1581, supportsFolderMount: false),
            new IecDeviceKindInfo(KindLle1571, "Commodore 1571 (genuine ROM / LLE)", IecDeviceCategory.Drive,
                DriveMinAddress, DriveMaxAddress, DiskExts1571, supportsFolderMount: false),
            // The directory-floppy is the ONLY kind that mounts a host folder as a disk.
            new IecDeviceKindInfo(KindDir, "Directory floppy (host folder as disk)", IecDeviceCategory.Drive,
                DriveMinAddress, DriveMaxAddress, DiskExtsAll, supportsFolderMount: true),
            new IecDeviceKindInfo(KindPrinterMps803, "Commodore MPS-803 printer", IecDeviceCategory.Printer,
                PrinterMinAddress, PrinterMaxAddress, NoExts, supportsFolderMount: false),
        };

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
            for (int i = 0; i < s_catalogue.Length; i++)
            {
                if (string.Equals(s_catalogue[i].KindId, kindId, StringComparison.OrdinalIgnoreCase))
                {
                    info = s_catalogue[i];
                    return true;
                }
            }
            info = null;
            return false;
        }

        /// <summary>
        /// Whether the device produced by <paramref name="kindId"/> reports that it
        /// needs the C128 burst (fast-serial) cross-wiring to function — true only
        /// for <c>lle1571</c>. The machine consults this when attaching so it wires
        /// the CIA1 fast-serial path only when a genuine 1571 is present.
        /// </summary>
        /// <param name="kindId">The kind id.</param>
        /// <returns><c>true</c> for <c>lle1571</c>, otherwise <c>false</c>.</returns>
        public static bool NeedsBurstWiring(string kindId)
        {
            return string.Equals(kindId, KindLle1571, StringComparison.OrdinalIgnoreCase);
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
            if (!TryGetKind(kindId, out IecDeviceKindInfo? kind) || kind == null)
            {
                throw new ArgumentException($"Unknown IEC device kind '{kindId}'.", nameof(kindId));
            }
            if (!kind.AllowsAddress(deviceNumber))
            {
                throw new ArgumentOutOfRangeException(nameof(deviceNumber),
                    $"Device {deviceNumber} is out of range for kind '{kindId}' ({kind.MinAddress}-{kind.MaxAddress}).");
            }

            IecDeviceOptions opts = options ?? IecDeviceOptions.None;

            switch (kind.KindId)
            {
                case Kind1541:
                    return new IECDiskDrive(deviceNumber, DriveModel.Vic1541);

                case Kind1571:
                    return new IECDiskDrive(deviceNumber, DriveModel.Vic1571);

                case Kind1581:
                    return new IECDiskDrive(deviceNumber, DriveModel.Vic1581);

                case KindDir:
                {
                    // A 1541 that is (optionally) pointed straight at a host folder.
                    IECDiskDrive dir = new IECDiskDrive(deviceNumber, DriveModel.Vic1541);
                    if (!string.IsNullOrEmpty(opts.FolderPath))
                    {
                        dir.Mount(new FolderDiskImage(opts.FolderPath!));
                    }
                    return dir;
                }

                case KindLle1571:
                {
                    // Genuine-ROM 1571. Prefer caller-supplied ROM bytes; otherwise
                    // auto-resolve from the drive media folder so an attach at any
                    // device number still gets a real ROM (the parameterless drive
                    // constructor only auto-resolves for device #8).
                    byte[]? rom = opts.RomBytes ?? Lle1571Drive.ResolveDefaultRom();

                    // This drive IS its ROM: the 6502 on the drive board runs it. With no ROM
                    // the board would run on all-zero bytes and answer nothing on the bus, and
                    // the user would see a drive that is "there" and never works. So no drive
                    // is built without a good ROM: the caller gets an error that names the
                    // folder and the file names. (The drive class itself still builds on a
                    // placeholder when handed null; its wiring tests use that on purpose.)
                    if (rom == null)
                    {
                        throw new FileNotFoundException(Lle1571Drive.DescribeMissingRom());
                    }
                    if (rom.Length != Lle1571Drive.RomImageSize)
                    {
                        throw new ArgumentException(
                            "The ROM handed in for the " + Lle1571Drive.DriveDisplayName + " is "
                            + rom.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes; a 1571 ROM is "
                            + Lle1571Drive.RomImageSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes.",
                            nameof(options));
                    }
                    return new Lle1571Drive(rom, deviceNumber);
                }

                case KindPrinterMps803:
                    return new IECPrinter(deviceNumber);

                default:
                    // Unreachable — TryGetKind already validated the id.
                    throw new ArgumentException($"Unhandled IEC device kind '{kindId}'.", nameof(kindId));
            }
        }
    }
}
