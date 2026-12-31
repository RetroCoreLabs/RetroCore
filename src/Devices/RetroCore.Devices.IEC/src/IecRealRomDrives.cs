//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC
{
    /// <summary>
    /// The real-ROM drives of a machine (1541, 1571, 1581, CMD HD) by the place they sit at,
    /// and the putting in and taking out of their disks. Beside <see cref="IecDriveBay"/>: the
    /// bay keeps the drive slots and what is shown about a mounted disk, this class does the
    /// part of a mount that depends on the drive model.
    /// </summary>
    /// <remarks>
    /// Nothing here knows the machine. A machine hands the methods to the bay as its
    /// <see cref="IecDriveBay.SpecialHooks"/> (<see cref="Holds"/>, <see cref="Mount"/>,
    /// <see cref="MountBytes"/>, <see cref="Unmount"/>), calls <see cref="Add"/> and
    /// <see cref="Remove"/> from its own attach and detach hooks, where it also does what is
    /// its own (burst wires, which processor starts, KERNAL trap, reset), and calls
    /// <see cref="SettleAll"/> when the machine is thrown away.
    /// A place is the device number counted from the first drive number (8): places 0 to 3
    /// are the bay's drive units, the ones above hold no floppy drive (a CMD HD can sit on
    /// device 30).
    /// </remarks>
    public sealed class IecRealRomDrives
    {
        // Typed as the board every real-ROM drive is built on, so a 1541, a 1571, a 1581 and
        // a CMD HD fit. Indexed by place.
        private readonly LleDriveBoard?[] _atPlace;

        // Told when a disk went in or out, or the file behind a disk changed.
        private readonly Action _storageChanged;

        private readonly Func<bool>? _isComputerHeld;

        // The bay that holds the read-only flag and the shown file name of each unit. Set
        // after the bay is made, because the bay is made with hooks that point here.
        private IecDriveBay? _bay;

        /// <summary>
        /// Makes the table, empty.
        /// </summary>
        /// <param name="placeCount">How many places there are, counted from the first drive number.</param>
        /// <param name="storageChanged">Called when a disk went in or out or the file behind a disk changed.</param>
        /// <param name="isComputerHeld">Answers <see cref="LleDriveBoard.IsComputerHeld"/> for every drive, or null.</param>
        public IecRealRomDrives(int placeCount, Action storageChanged, Func<bool>? isComputerHeld = null)
        {
            _isComputerHeld = isComputerHeld;
            _atPlace = new LleDriveBoard?[placeCount];
            _storageChanged = storageChanged ?? throw new ArgumentNullException(nameof(storageChanged));
        }

        /// <summary>How many places there are.</summary>
        public int PlaceCount => _atPlace.Length;

        /// <summary>
        /// Names the bay whose units these drives sit in. Called once, right after the bay is made.
        /// </summary>
        /// <param name="bay">The machine's drive bay.</param>
        public void UseBay(IecDriveBay bay)
        {
            _bay = bay ?? throw new ArgumentNullException(nameof(bay));
        }

        /// <summary>The real-ROM drive at a place.</summary>
        /// <param name="place">The device number counted from the first drive number.</param>
        /// <returns>The drive, or <see langword="null"/> when the place holds none or is out of range.</returns>
        public LleDriveBoard? At(int place)
        {
            return place >= 0 && place < _atPlace.Length ? _atPlace[place] : null;
        }

        /// <summary>Whether a place holds a real-ROM drive.</summary>
        /// <param name="place">The device number counted from the first drive number.</param>
        /// <returns><c>true</c> when it does.</returns>
        public bool Holds(int place) => At(place) != null;

        /// <summary>
        /// Notes the real-ROM drive now at a place, and listens for a 1541 or 1571 that leaves
        /// its <c>.d64</c> file for a new <c>.d71</c> file.
        /// </summary>
        /// <param name="place">The device number counted from the first drive number.</param>
        /// <param name="drive">The drive, already on the bus.</param>
        public void Add(int place, LleDriveBoard drive)
        {
            _atPlace[place] = drive;
            drive.IsComputerHeld = _isComputerHeld;
            if (drive is LleGcrDriveBoard gcrDrive)
            {
                // Told when the drive leaves a .d64 file for a new two-sided .d71 file.
                gcrDrive.Mechanism.ImageFileChanged += OnDiskFileChanged;
            }
        }

        /// <summary>
        /// Empties a place without anything else: for a place whose real-ROM drive was
        /// replaced by a drive of another kind.
        /// </summary>
        /// <param name="place">The device number counted from the first drive number.</param>
        public void Forget(int place)
        {
            _atPlace[place] = null;
        }

        /// <summary>
        /// Takes the real-ROM drive at a place out of the table: lets it finish its writes
        /// (<see cref="Settle"/>) and stops listening to it.
        /// </summary>
        /// <param name="place">The device number counted from the first drive number.</param>
        /// <returns>The drive that sat there, or <see langword="null"/> when the place held none.</returns>
        public LleDriveBoard? Remove(int place)
        {
            LleDriveBoard? drive = _atPlace[place];
            if (drive == null)
            {
                return null;
            }
            Settle(drive);
            if (drive is LleGcrDriveBoard gcrDrive)
            {
                gcrDrive.Mechanism.ImageFileChanged -= OnDiskFileChanged;
            }
            _atPlace[place] = null;
            return drive;
        }

        /// <summary>
        /// Loads a disk image FILE into the real-ROM drive at a place. The drive writes every
        /// changed sector into the file, unless the caller mounted the disk read-only (the bay
        /// holds that flag): then the disk is write protected.
        /// </summary>
        /// <param name="place">The place the drive sits at.</param>
        /// <param name="path">The image path.</param>
        /// <returns><c>true</c> when the image was read and mounted (the bay records the name and size).</returns>
        public bool Mount(int place, string path)
        {
            try
            {
                LleDriveBoard drive = _atPlace[place]!;
                bool writeProtected = _bay != null && _bay.IsWriteProtected(place);
                if (drive is CmdHdDrive hardDrive)
                {
                    PutDiskFileIn(hardDrive, path, writeProtected);
                }
                else if (drive is Lle1581Drive drive1581)
                {
                    // The 1581 opens its .d81 file itself and writes changed sectors into it.
                    drive1581.MountFile(path, writeProtected);
                }
                else if (G64Disk.HasItsName(path))
                {
                    ((LleGcrDriveBoard)drive).MountG64(File.ReadAllBytes(path), path, writeProtected);
                }
                else
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    CbmDiskImage image = new CbmDiskImage(bytes, path);
                    image.WriteProtected = writeProtected;
                    ((LleGcrDriveBoard)drive).MountD64(image);
                }
                _storageChanged();
                return true;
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

        /// <summary>
        /// Loads image BYTES into the real-ROM drive at a place (the stream-mount path). There
        /// is no file behind the bytes, so what the drive wrote would be lost when the disk is
        /// taken out. The disk is therefore write protected: the drive's ROM answers a write
        /// with error 26 (write protect on) instead of losing data without a word.
        /// </summary>
        /// <param name="place">The place the drive sits at.</param>
        /// <param name="bytes">The image bytes.</param>
        /// <param name="name">Display name (recorded by the bay).</param>
        /// <returns><c>true</c> when mounted; <c>false</c> for a CMD HD, whose hard disk must be a file.</returns>
        public bool MountBytes(int place, byte[] bytes, string name)
        {
            LleDriveBoard drive = _atPlace[place]!;
            if (drive is CmdHdDrive)
            {
                // The drive writes to its hard disk from the start, so bytes with no file are no use to it.
                return false;
            }
            if (drive is Lle1581Drive drive1581)
            {
                // No file to write to, so write protected, as for the other real-ROM drives.
                drive1581.MountBytes(bytes, readOnly: true);
                return true;
            }
            if (G64Disk.IsG64(bytes))
            {
                ((LleGcrDriveBoard)drive).MountG64(bytes, path: null, writeProtected: true);
                return true;
            }
            CbmDiskImage image = new CbmDiskImage(bytes);
            image.WriteProtected = true;
            ((LleGcrDriveBoard)drive).MountD64(image);
            return true;
        }

        /// <summary>Takes the disk out of the real-ROM drive at a place.</summary>
        /// <param name="place">The place the drive sits at.</param>
        /// <returns><c>true</c> when taken out.</returns>
        public bool Unmount(int place)
        {
            LleDriveBoard drive = _atPlace[place]!;
            if (drive is CmdHdDrive hardDrive)
            {
                hardDrive.MountImage(null);
                hardDrive.PowerOn();
            }
            else if (drive is Lle1581Drive drive1581)
            {
                // Eject lets the ROM write its track cache first (Lle1581Drive.SettleWrites).
                drive1581.Eject();
            }
            else
            {
                ((LleGcrDriveBoard)drive).MountDisk(null);
            }
            _storageChanged();
            return true;
        }

        /// <summary>
        /// Lets every drive in the table finish its writes (<see cref="Settle"/>). For the
        /// moment a machine is thrown away; the drives stay in the table.
        /// </summary>
        public void SettleAll()
        {
            for (int place = 0; place < _atPlace.Length; place++)
            {
                LleDriveBoard? drive = _atPlace[place];
                if (drive != null)
                {
                    Settle(drive);
                }
            }
        }

        /// <summary>
        /// Lets a drive that is about to go away finish its writes.
        /// </summary>
        /// <remarks>
        /// A 1581's ROM keeps a changed track in its RAM and writes it 320 ms after the serial
        /// bus was last used; before the drive goes away it is given that time, or the change
        /// is lost (<see cref="Lle1581Drive.SettleWrites"/>, which runs the drive's processor
        /// ahead of the machine, so this is only called where no transfer can be going on:
        /// detach and the end of the machine). The 1541 and 1571 write every changed sector
        /// into the image file when the head leaves write mode. A CMD HD holds its disk file
        /// open; it is closed here.
        /// </remarks>
        /// <param name="drive">The drive.</param>
        public static void Settle(LleDriveBoard drive)
        {
            if (drive is Lle1581Drive drive1581)
            {
                drive1581.SettleWrites();
            }
            else if (drive is CmdHdDrive hardDrive)
            {
                hardDrive.Dispose();
            }
        }

        // ── Private methods ──

        // The disk of a CMD HD is screwed into it, so another disk goes in while the drive has no
        // power: it starts from the new disk as it does at power-on.
        private static void PutDiskFileIn(CmdHdDrive drive, string path, bool readOnly)
        {
            if (drive.HoldsFile(path) && File.Exists(path))
            {
                // The drive has this very file open for writing; nobody can open it a second time.
                drive.MountImage(null);
            }
            drive.MountImage(CmdHdDiskImage.Open(path, readOnly));
            drive.PowerOn();
        }

        // A real-ROM 1571 wrote side two of a disk that came from a .d64 file and went on with
        // a new .d71 file (GcrImageWriteBack has the rule). The drive slot shows the new file
        // from now on, and the host is told the storage changed. The drive has logged one line
        // that names both files.
        private void OnDiskFileChanged(string leftAsItWas, string newFile)
        {
            for (int place = 0; place < _atPlace.Length; place++)
            {
                if (_atPlace[place] is LleGcrDriveBoard drive
                    && drive.Mechanism.WriteBack != null
                    && string.Equals(drive.Mechanism.WriteBack.Image.BackingPath, newFile, StringComparison.Ordinal))
                {
                    _bay?.NoteMountedFileChanged(place, newFile);
                }
            }
            _storageChanged();
        }
    }
}
