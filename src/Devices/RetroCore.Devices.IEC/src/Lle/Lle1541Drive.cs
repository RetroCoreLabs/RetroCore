//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// The Commodore 1541 disk drive as a real computer running its own ROM: a 6502, 2 KB of
    /// RAM, two 6522 VIAs and the 16 KB DOS ROM, with a GCR disk mechanism that reads and writes.
    /// </summary>
    /// <remarks>
    /// <para><b>Memory map</b> as built here:</para>
    /// <para>
    /// - $0000-$07FF : 2 KB RAM.
    /// - $0800-$17FF : nothing; a read finds the last byte on the bus (<see cref="LleOpenBus"/>).
    /// - $1800-$1BFF : VIA1, the IEC serial port (the 6522 decodes the low 4 address bits).
    /// - $1C00-$1FFF : VIA2, the disk controller.
    /// - $2000-$7FFF : $0000-$1FFF three times more.
    /// - $8000-$BFFF : the ROM again.
    /// - $C000-$FFFF : the 16 KB ROM (1541-II, part 251968-03; reset vector at $FFFC).
    /// </para>
    /// <para>The repeats follow from the address decoding in the 1541 service manual (314002-01, "Microprocessor
    /// Control of RAM and ROM"): the 74LS42 UC7 that selects RAM and VIAs gets A10, A11, A12 and A15, and the
    /// two ROMs are selected with A15 and A13. The 1541-II has a gate array in their place; whether it
    /// decodes more is not known.</para>
    ///
    /// <para>Everything that makes the drive work is shared with the 1571: the bus seat and the
    /// clock in <see cref="LleDriveBoard"/>, the CPU, the VIAs and the IEC wiring in
    /// <see cref="LleGcrDriveBoard"/>, the disk mechanism in <see cref="GcrDriveMechanism"/>.
    /// The 1541 has no CIA, no WD1770, no fast serial, one disk side and a fixed 1 MHz clock:
    /// "Crystal Y1 outputs a 16Mhz clock signal", divided by 16 for the processor (1540/1541 service
    /// manual 314002-01, November 1985, "The Clock Circuits"). The disk's bit rates come from the same
    /// crystal, divided by 13 to 16 (<see cref="GcrSpeedZone"/>).</para>
    ///
    /// <para>The ROM is Commodore copyright and is not shipped. It is looked up in the drive
    /// media folder <c>&lt;RetroCore root&gt;/Drives/1541/ROMs</c> (<see cref="LleDriveRoms"/>).</para>
    /// </remarks>
    public sealed class Lle1541Drive : LleGcrDriveBoard
    {
        // ── Fields ──

        private readonly byte[] _ram;
        private readonly byte[] _rom;
        private readonly bool _hasRom;

        /// <summary>1541 ROM file names, tried in order.</summary>
        private static readonly string[] RomFilenames =
        {
            "1541-II.251968-03.bin",
        };

        // ── Constants ──

        /// <summary>Default IEC device number (drive #8).</summary>
        public const int DefaultDeviceNumber = 8;

        /// <summary>Size of the drive's RAM (2 KB).</summary>
        private const int DriveRamSize = 0x0800;

        private const uint RamBase = 0x0000;
        private const uint RamEnd = 0x07FF;

        // The size of the block below $8000 that repeats, and the address lines nothing looks at there.
        private const uint RepeatSize = 0x2000;
        private const uint UndecodedLines = 0x6000;

        // Below the ROM, where it shows a second time.
        private const uint RomRepeatBase = 0x8000;

        /// <summary>First address of the 16 KB ROM.</summary>
        private const uint RomBase = 0xC000;

        /// <summary>Last address of the 16 KB ROM.</summary>
        private const uint RomEnd = 0xFFFF;

        /// <summary>Size of the 1541 ROM image (16 KB).</summary>
        private const int RomSize = 0x4000;

        /// <summary>Drive-family folder under <c>&lt;root&gt;/Drives</c> for the 1541 ROMs.</summary>
        private const string DriveFolder = "1541";

        // ── Constructors ──

        /// <summary>
        /// Makes a 1541 at device #8 with the ROM from the drive media folder. With no ROM file
        /// the board is still made, on an all-$00 placeholder, and <see cref="HasRom"/> is false.
        /// </summary>
        public Lle1541Drive()
            : this(ResolveDefaultRom(), DefaultDeviceNumber)
        {
        }

        /// <summary>Makes a 1541 at device #8 with the given ROM image.</summary>
        /// <param name="romImage">The 16 KB ROM, or <c>null</c> (or a wrong-size image) for the placeholder.</param>
        public Lle1541Drive(byte[]? romImage)
            : this(romImage, DefaultDeviceNumber)
        {
        }

        /// <summary>Makes a 1541 with the given ROM image at a device number.</summary>
        /// <param name="romImage">The 16 KB ROM, or <c>null</c> (or a wrong-size image) for the placeholder.</param>
        /// <param name="deviceNumber">IEC device number; pulled into 8-11, all the board's jumpers can say.</param>
        public Lle1541Drive(byte[]? romImage, int deviceNumber)
            : base(deviceNumber, "1541")
        {
            _ram = new byte[DriveRamSize];

            _hasRom = romImage != null && romImage.Length == RomSize;
            _rom = new byte[RomSize];
            if (_hasRom)
            {
                Array.Copy(romImage!, _rom, RomSize);
            }

            LleOpenBus openBus = new LleOpenBus(RamEnd + 1, Via1Base - 1, "1541-nothing");
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(RamBase, RamEnd, _ram, "1541-RAM")
                    .Ram(RamBase + RepeatSize, RamEnd + RepeatSize, _ram, "1541-RAM-2")
                    .Ram(RamBase + 2 * RepeatSize, RamEnd + 2 * RepeatSize, _ram, "1541-RAM-3")
                    .Ram(RamBase + 3 * RepeatSize, RamEnd + 3 * RepeatSize, _ram, "1541-RAM-4")
                    .Chip(Via1, "1541-VIA1").Mirror(UndecodedLines)
                    .Chip(Via2, "1541-VIA2").Mirror(UndecodedLines)
                    .Chip(openBus, "1541-nothing").Mirror(UndecodedLines)
                .Build();

            // ROM as a read-only overlay, the way the 1571 board and the machines map ROM.
            bus.InstallOverlay(RomBase, RomEnd, _rom, readOnly: true, "1541-ROM", enabled: true);
            bus.InstallOverlay(RomRepeatBase, RomBase - 1, _rom, readOnly: true, "1541-ROM-2", enabled: true);

            CompleteBoard(bus);
            openBus.Cpu = Cpu;

            Reset();
        }

        // ── Properties ──

        /// <summary>Whether a real 16 KB 1541 ROM is loaded (false = running on the placeholder).</summary>
        public bool HasRom => _hasRom;

        // ── Public methods ──

        /// <summary>The drive's name for a message to the user.</summary>
        public const string DriveDisplayName = "Commodore 1541 disk drive";

        /// <summary>The drive's folder name under <c>&lt;RetroCore root&gt;/Drives</c>.</summary>
        public const string DriveFolderName = DriveFolder;

        /// <summary>The size of a good 1541 ROM file, in bytes (16 KB).</summary>
        public const int RomImageSize = RomSize;

        /// <summary>The ROM file names the drive accepts, in the order it tries them.</summary>
        public static IReadOnlyList<string> RomFileNames => RomFilenames;

        /// <summary>
        /// The folder the drive's ROM is looked for in:
        /// <c>&lt;RetroCore root&gt;/Drives/1541/ROMs</c> under the data folder in use.
        /// </summary>
        public static string RomFolder => LleDriveRoms.RomFolder(DriveFolder);

        /// <summary>
        /// Says in plain words that the drive's ROM is not installed: the drive, the file names
        /// wanted, the size and the folder searched. For the error a caller gives when it will
        /// not build a drive without its ROM (<c>IecDeviceFactory</c>).
        /// </summary>
        /// <returns>The text.</returns>
        public static string DescribeMissingRom()
        {
            return LleDriveRoms.DescribeMissingRom(DriveDisplayName, DriveFolder, RomFilenames, RomSize);
        }

        /// <summary>
        /// Looks the 1541 ROM up in <c>&lt;RetroCore root&gt;/Drives/1541/ROMs</c>
        /// (<see cref="LleDriveRoms.Find"/>).
        /// </summary>
        /// <returns>The 16 KB ROM image, or <c>null</c> when no file of that size is there.</returns>
        public static byte[]? ResolveDefaultRom()
        {
            return LleDriveRoms.Find(DriveFolder, RomFilenames, RomSize);
        }
    }
}
