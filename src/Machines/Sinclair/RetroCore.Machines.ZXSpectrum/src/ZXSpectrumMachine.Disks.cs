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
using RetroCore.Chips.Nec.Floppy.UPD765;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.ZXSpectrum.IO;

namespace RetroCore.Machines.ZXSpectrum
{
    // The disk drives of the ZX Spectrum +3: the uPD765A disk controller, the built-in 3 inch drive A: and the
    // second drive B: on the socket at the back.
    public partial class ZXSpectrumMachine
    {
        // ── Fields ───────────────────────────────────────────────────────────────

        /// <summary>
        /// The name of the storage slot of the disk drives: unit 0 is drive A:, unit 1 is drive B:.
        /// </summary>
        public const string DiskSlotId = "disk";

        // The name under which the storage manager keeps the disk image files of the two drives.
        private const string DiskControllerId = "plus3-fdc";

        // Drive A: and drive B:.
        private const int DiskDriveCount = 2;

        // The drive has one head: "Each side of a disk may be used independently" and the disk is turned over ("ZX
        // Spectrum +3" manual, chapter 5). +3DOS formats 40 tracks on a side. How far the head of the real drive can
        // go past track 39 was not found in a document; 42 cylinders are taken, so that an image with one or two
        // tracks more is read whole.
        private const int DiskDriveCylinders = 42;
        private const int DiskDriveHeads = 1;

        // Bit 3 of port $1FFD: "Disk motor" ("ZX Spectrum +3" manual, chapter 8, part 24).
        private const int DiskMotorBit = 0x08;

        private static readonly string[] s_diskExtensions = { ".dsk" };
        private static readonly string[] s_diskLabels = { "A:", "B:" };

        private UPD765FDC? _fdc;
        private SpectrumPlus3DiskPort? _diskPort;
        private bool _diskMotor;

        // ── Properties ───────────────────────────────────────────────────────────

        /// <summary>
        /// Gets the disk controller of a +3; <c>null</c> on every other model.
        /// </summary>
        public UPD765FDC? DiskController => _fdc;

        /// <summary>
        /// Gets a value indicating whether the motor of the disk drives is on: bit 3 of the last write to port
        /// <c>$1FFD</c>.
        /// </summary>
        public bool IsDiskMotorOn => _diskMotor;

        // ── Public methods ───────────────────────────────────────────────────────

        /// <summary>
        /// Puts a <c>.dsk</c> file into a drive. What the +3 writes goes into the file at once.
        /// </summary>
        /// <remarks>
        /// Drive B: is the second drive on the socket at the back. It is connected when the first disk is put into
        /// it, and stays connected. +3DOS looks for it once, at the start and at a reset ("ZX Spectrum +3" manual,
        /// chapter 2: "If you have connected an external disk drive to the +3, then you will see drive B: also
        /// indicated on the menu").
        /// </remarks>
        /// <param name="drive">
        /// 0 for drive A:, 1 for drive B:.
        /// </param>
        /// <param name="path">
        /// The <c>.dsk</c> file.
        /// </param>
        /// <param name="writeProtected">
        /// Whether the disk is write-protected. A file marked read-only is too.
        /// </param>
        /// <returns>
        /// <c>true</c> when the disk is in; <c>false</c> when the machine has no disk drive, the file cannot be
        /// opened or it is not a <c>.dsk</c> image.
        /// </returns>
        public bool MountDiskFile(int drive, string path, bool writeProtected = false)
        {
            if (_fdc == null || drive < 0 || drive >= DiskDriveCount) return false;
            return DriveFile.Mount(StorageManager, DiskControllerId, drive, path, writeProtected,
                isProtected => InsertMountedDisk(drive, isProtected), () => _fdc.EjectDisk(drive));
        }

        /// <summary>
        /// Puts a <c>.dsk</c> image that is in memory into a drive. What the +3 writes stays in memory.
        /// </summary>
        /// <param name="drive">
        /// 0 for drive A:, 1 for drive B:.
        /// </param>
        /// <param name="image">
        /// The bytes of the <c>.dsk</c> file.
        /// </param>
        /// <param name="name">
        /// A name for the image, for the lists of the program.
        /// </param>
        /// <param name="writeProtected">
        /// Whether the disk is write-protected.
        /// </param>
        /// <returns>
        /// <c>true</c> when the disk is in; <c>false</c> when the machine has no disk drive or the bytes are not a
        /// <c>.dsk</c> image.
        /// </returns>
        public bool MountDisk(int drive, byte[] image, string name, bool writeProtected = false)
        {
            if (_fdc == null || drive < 0 || drive >= DiskDriveCount || image == null || image.Length == 0) return false;
            if (!StorageManager.MountFromData(DiskControllerId, drive, name, image, writeProtected)) return false;
            return DriveFile.Insert(StorageManager, DiskControllerId, drive, writeProtected,
                isProtected => InsertMountedDisk(drive, isProtected), () => _fdc.EjectDisk(drive));
        }

        /// <summary>
        /// Takes the disk out of a drive and closes its file.
        /// </summary>
        /// <param name="drive">
        /// 0 for drive A:, 1 for drive B:.
        /// </param>
        public void EjectDisk(int drive)
        {
            if (_fdc == null || drive < 0 || drive >= DiskDriveCount) return;
            DriveFile.Eject(StorageManager, DiskControllerId, drive, () => _fdc.EjectDisk(drive));
        }

        /// <summary>
        /// Says whether a drive has a disk in it.
        /// </summary>
        /// <param name="drive">
        /// 0 for drive A:, 1 for drive B:.
        /// </param>
        /// <returns>
        /// <c>true</c> when a disk is in the drive.
        /// </returns>
        public bool IsDiskIn(int drive) => _fdc != null && drive >= 0 && drive < DiskDriveCount && _fdc.IsDriveReady(drive);

        // ── Private methods ──────────────────────────────────────────────────────

        // Makes the disk controller and its two ports. Called once from the constructor of a +3.
        //
        // The wiring, from the circuit diagram of the "Spectrum +3 Service Manual" (Amstrad), PDF page 19: the
        // controller's US0 goes through inverters to the select lines of both drives and US1 is not connected, so
        // unit 0 (and 2) is drive A: and unit 1 (and 3) is drive B:; the drive's ready line goes to RDY; one motor
        // line goes to both drives; DRQ is not connected, so every byte is moved by the processor (the non-DMA
        // mode). Whether INT reaches the processor was not read from the diagram; it is not connected here, and the
        // ROM polls the main status register.
        private void BuildDiskController()
        {
            _fdc = new UPD765FDC(0, 8, "uPD765A");
            _fdc.UseOwnLines(DriveOfUnit);

            // How +3DOS finds the second drive, read from its ROM (ROM 2, 1EDDh: drive status of unit 1, AND 60h,
            // RET Z, else carry set): unit 1 is there when its status shows "ready" or "write protected". A drive
            // with no disk in it is not ready, so it must show "write protected" to be found; with no drive on the
            // socket both bits are 0. The manual words it the other way round ("If unit 1 is not-ready and
            // write-protected, then unit 1 is missing", chapter 8, part 27, DD ASK 1); the ROM is followed.
            _fdc.EmptyDriveReadsWriteProtected = true;
            _fdc.InstallDrive(0, DiskDriveCylinders, DiskDriveHeads);

            _diskPort = new SpectrumPlus3DiskPort(_fdc);
            _bus.AttachIODevice(_diskPort);   // $2FFD and $3FFD
        }

        // US0 alone picks the drive.
        private static int DriveOfUnit(int unit) => unit & 1;

        // Registers the two drives with the host, so that the Storage window, the file picker and the media commands
        // put a disk in and take it out as on every other machine. Called once from the constructor.
        private void SetUpDiskDrives()
        {
            if (_fdc == null) return;
            Storage.RegisterSlot(
                new StorageSlotDescriptor(DiskSlotId, MachineMediaType.Disks, DiskDriveCount, "3 inch disk drives", s_diskExtensions, unitLabels: s_diskLabels),
                mountHandler: MountDiskStream,
                mountFileHandler: MountDiskFile,
                unmountHandler: UnmountDisk,
                isMountedHandler: IsDiskIn,
                mediaProblemHandler: DiskFileProblem);
            Storage.SetMountNote(DiskSlotId, DiskWriteProtectNote);
        }

        private bool MountDiskStream(int unit, Stream image, string? name, bool readOnly)
        {
            using MemoryStream copy = new MemoryStream();
            image.CopyTo(copy);
            return MountDisk(unit, copy.ToArray(), string.IsNullOrEmpty(name) ? "disk.dsk" : name, readOnly);
        }

        private bool UnmountDisk(int unit)
        {
            EjectDisk(unit);
            return true;
        }

        // Says why a file cannot go into a drive: many machines use the ending .dsk for their own kind of file.
        private string? DiskFileProblem(int unit, string path)
        {
            byte[] start = new byte[256];
            int have = 0;
            try
            {
                using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                have = file.Read(start, 0, start.Length);
            }
            catch (IOException)
            {
                return null;   // the mount itself says what is wrong with a file that cannot be opened
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            if (have == start.Length && CpcDiskImage.IsDiskImage(start)) return null;
            return "This is not a disk image the +3 can read. Its .dsk files start with the text \"MV - CPC\" or \"EXTENDED CPC DSK\".";
        }

        private string? DiskWriteProtectNote(int unit) => DriveFile.WriteProtectNote(StorageManager, DiskControllerId, unit);

        // Gives the controller the disk the storage manager now holds for a drive. False when it is not a .dsk image;
        // the storage manager then lets the file go again.
        private bool InsertMountedDisk(int drive, bool writeProtected)
        {
            long size = StorageManager.GetDeviceSize(DiskControllerId, drive);
            if (size <= 0 || size > int.MaxValue) return false;
            byte[] file = StorageManager.ReadBlock(DiskControllerId, drive, 0, (int)size);
            CpcDiskImage? disk = CpcDiskImage.TryOpen(file, writeProtected, writeProtected ? null : new DiskFileWriter(StorageManager, drive).Write);
            if (disk == null) return false;

            // The second drive is connected when its first disk comes.
            if (drive == 1) _fdc!.InstallDrive(1, DiskDriveCylinders, DiskDriveHeads);
            return _fdc!.InsertTrackDisk(drive, disk);
        }

        // Bit 3 of port $1FFD: the motor of both drives. The light of drive A: follows it.
        private void SetDiskMotor(bool on)
        {
            if (_fdc == null || on == _diskMotor) return;
            _diskMotor = on;
            StorageManager.SetDriveActive(DiskControllerId, 0, on);
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        // Hands each changed piece of a disk image to the storage manager, which writes it into the file.
        private sealed class DiskFileWriter
        {
            private readonly MachineStorageManager _storage;
            private readonly int _drive;

            public DiskFileWriter(MachineStorageManager storage, int drive)
            {
                _storage = storage;
                _drive = drive;
            }

            public void Write(long position, byte[] data)
            {
                if (_storage.IsMounted(DiskControllerId, _drive)) _storage.WriteBlock(DiskControllerId, _drive, position, data);
            }
        }
    }
}
