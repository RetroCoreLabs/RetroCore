//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Devices.S370.Dasd;
using RetroCore.Devices.S370.Tape;
using RetroCore.Devices.S370.UnitRecord;
using RetroIO.Storage.Ckd;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The operator's actions on the devices while the machine runs: mount and unmount a tape or a
    /// disk, put a deck in a card reader, and the end-of-file, start and stop keys of the
    /// unit-record devices; and the problems the host services report on their own threads.
    /// </summary>
    /// <remarks>
    /// Every method here except <see cref="PostProblem"/> runs on the machine thread (the
    /// <c>s370.*</c> commands ask for it). A change made here does not change the device list
    /// setting: when the list is applied again, the devices are built from it as written.
    /// </remarks>
    public abstract partial class S370MachineBase
    {
        /// <summary>
        /// Post a problem from any thread; it reaches <see cref="Problems"/> on the machine thread,
        /// at the next <see cref="Run"/> or <see cref="ApplyPostedProblems"/>.
        /// </summary>
        /// <param name="message">What went wrong, in plain words.</param>
        public void PostProblem(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            _postedProblems.Enqueue(message);
        }

        /// <summary>
        /// Move the problems other threads posted to <see cref="Problems"/>, in the order they were
        /// posted. Call on the machine thread; <see cref="Run"/> does at its start.
        /// </summary>
        /// <returns>The number of problems moved.</returns>
        public int ApplyPostedProblems()
        {
            int moved = 0;
            while (_postedProblems.TryDequeue(out string? message))
            {
                AddProblem(message);
                moved++;
            }

            return moved;
        }

        /// <summary>Mount a tape image on the 3420 at an address (the operator loads a reel).</summary>
        /// <param name="address">The drive's device address.</param>
        /// <param name="file">The tape image (AWS or HET); a relative path is taken from the media folder.</param>
        /// <param name="writable">True for a reel with its write enable ring, false for file protected.</param>
        /// <exception cref="ArgumentException">No tape drive at the address, or no such file.</exception>
        /// <exception cref="InvalidOperationException">A tape is already mounted, or the tape is moving.</exception>
        public void MountTape(ushort address, string file, bool writable)
        {
            S370InstalledDevice d = Find(address, out S370TapeDrive drive);
            if (drive.Image != null) throw new InvalidOperationException("The tape unit at " + Hex(address) + " already has a tape mounted; unmount it first.");
            if (drive.Busy) throw new InvalidOperationException("The tape unit at " + Hex(address) + " is moving tape.");
            string path = CheckedInput(file);
            AwsTapeImage tape = AwsTapeImage.Open(path, writable);
            try
            {
                drive.Load(tape);
            }
            catch
            {
                tape.Dispose();
                throw;
            }

            // The drive does not close the image; the machine does when it is unmounted or the
            // device goes away.
            d.Owned = tape;
        }

        /// <summary>Take the tape off the 3420 at an address (the operator removes the reel): the unit becomes not ready.</summary>
        /// <param name="address">The drive's device address.</param>
        /// <exception cref="ArgumentException">No tape drive at the address.</exception>
        /// <exception cref="InvalidOperationException">No tape is mounted, or the tape is moving.</exception>
        public void UnmountTape(ushort address)
        {
            S370InstalledDevice d = Find(address, out S370TapeDrive drive);
            if (drive.Image == null) throw new InvalidOperationException("The tape unit at " + Hex(address) + " has no tape mounted.");
            if (drive.Busy) throw new InvalidOperationException("The tape unit at " + Hex(address) + " is moving tape.");
            drive.Remove();
            d.Owned?.Dispose();
            d.Owned = null;
        }

        /// <summary>Mount a CKD disk image on the drive at an address (the operator changes the pack).</summary>
        /// <param name="address">The drive's device address.</param>
        /// <param name="file">The CKD image; a relative path is taken from the media folder.</param>
        /// <param name="writable">True to read and write, false for read-only (a 3330 or 3350 only, the disk package's rule).</param>
        /// <exception cref="ArgumentException">No disk drive at the address, no such file, or an image of another device type.</exception>
        /// <exception cref="InvalidOperationException">A volume is already mounted, or the drive is busy.</exception>
        /// <exception cref="NotSupportedException">A read-only image on a 3380 or 3390 (the disk package does not model it).</exception>
        public void MountDisk(ushort address, string file, bool writable)
        {
            S370InstalledDevice d = Find(address, out S370Dasd disk);
            if (disk.Image != null) throw new InvalidOperationException("The disk drive at " + Hex(address) + " already has a volume mounted; unmount it first.");
            if (disk.Busy) throw new InvalidOperationException("The disk drive at " + Hex(address) + " is busy.");
            string path = CheckedInput(file);
            CkdImage image = CkdImage.Open(path, writable);
            try
            {
                disk.Mount(image);
            }
            catch
            {
                // The drive refused it (wrong device type, read-only not modeled): close the file.
                image.Dispose();
                throw;
            }

            d.Owned = image;
        }

        /// <summary>Take the volume off the disk drive at an address: the drive becomes not ready.</summary>
        /// <param name="address">The drive's device address.</param>
        /// <exception cref="ArgumentException">No disk drive at the address.</exception>
        /// <exception cref="InvalidOperationException">No volume is mounted, or the drive is busy.</exception>
        public void UnmountDisk(ushort address)
        {
            S370InstalledDevice d = Find(address, out S370Dasd disk);
            if (disk.Image == null) throw new InvalidOperationException("The disk drive at " + Hex(address) + " has no volume mounted.");
            if (disk.Busy) throw new InvalidOperationException("The disk drive at " + Hex(address) + " is busy.");
            disk.Unmount();
            d.Owned?.Dispose();
            d.Owned = null;
        }

        /// <summary>
        /// Put a deck from a host file in the hopper of the card reader at an address, behind any
        /// cards already there. No key is pressed: the operator presses end of file and start.
        /// </summary>
        /// <param name="address">The reader's device address.</param>
        /// <param name="file">The deck file; a relative path is taken from the media folder.</param>
        /// <param name="binary">True for 80-byte binary cards, false for text (one line per card).</param>
        /// <returns>The number of cards put in the hopper.</returns>
        /// <exception cref="ArgumentException">No card reader at the address, no such file, or a bad card.</exception>
        public int LoadDeck(ushort address, string file, bool binary)
        {
            Find(address, out S370CardReaderBase reader);
            string path = CheckedInput(file);
            List<byte[]> cards = binary ? S370CardDeck.FromBinaryFile(path) : S370CardDeck.FromTextFile(path, reader.CodePage);
            reader.LoadDeck(cards);
            return cards.Count;
        }

        /// <summary>The end-of-file key of the card reader at an address.</summary>
        /// <param name="address">The reader's device address.</param>
        /// <exception cref="ArgumentException">No card reader at the address.</exception>
        public void PressEndOfFileKey(ushort address)
        {
            Find(address, out S370CardReaderBase reader);
            reader.PressEndOfFile();
        }

        /// <summary>The start key of the card reader, card punch or line printer at an address.</summary>
        /// <param name="address">The device address.</param>
        /// <returns>True when the device is ready after the key.</returns>
        /// <exception cref="ArgumentException">No card reader, punch or 1403/3211 printer at the address.</exception>
        public bool PressDeviceStartKey(ushort address)
        {
            DeviceAt(address, out S370InstalledDevice d);
            switch (d.Device)
            {
                case S370CardReaderBase reader: reader.PressStart(); return reader.Ready;
                case S370CardPunchBase punch: punch.PressStart(); return punch.Ready;
                case S370Printer1403 p1403: p1403.PressStart(); return p1403.Ready;
                case S370Printer3211 p3211: p3211.PressStart(); return p3211.Ready;
                default: throw new ArgumentException(NoUnitRecord(address), nameof(address));
            }
        }

        /// <summary>The stop key of the card reader, card punch or line printer at an address: the device becomes not ready.</summary>
        /// <param name="address">The device address.</param>
        /// <exception cref="ArgumentException">No card reader, punch or 1403/3211 printer at the address.</exception>
        public void PressDeviceStopKey(ushort address)
        {
            DeviceAt(address, out S370InstalledDevice d);
            switch (d.Device)
            {
                case S370CardReaderBase reader: reader.PressStop(); break;
                case S370CardPunchBase punch: punch.PressStop(); break;
                case S370Printer1403 p1403: p1403.PressStop(); break;
                case S370Printer3211 p3211: p3211.PressStop(); break;
                default: throw new ArgumentException(NoUnitRecord(address), nameof(address));
            }
        }

        /// <summary>The installed device of type <typeparamref name="T"/> at an address.</summary>
        /// <typeparam name="T">The device class.</typeparam>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        /// <returns>Its entry in the installed list.</returns>
        /// <exception cref="ArgumentException">No device of that kind at the address.</exception>
        private S370InstalledDevice Find<T>(ushort address, out T device)
            where T : class
        {
            DeviceAt(address, out S370InstalledDevice d);
            if (d.Device is T t)
            {
                device = t;
                return d;
            }

            throw new ArgumentException("The device at " + Hex(address) + " is a " + d.Entry.TypeName + ", not " + KindName(typeof(T)) + ".", nameof(address));
        }

        /// <summary>The installed device at an address.</summary>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        /// <exception cref="ArgumentException">No device at the address.</exception>
        private void DeviceAt(ushort address, out S370InstalledDevice device)
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Entry.Address == address)
                {
                    device = _installed[i];
                    return;
                }
            }

            throw new ArgumentException("No device is at address " + Hex(address) + ".", nameof(address));
        }

        /// <summary>The full path of an input file, checked to exist.</summary>
        /// <param name="file">The file as given.</param>
        /// <returns>The full path.</returns>
        /// <exception cref="ArgumentException">No file given, or it does not exist.</exception>
        private string CheckedInput(string file)
        {
            if (string.IsNullOrWhiteSpace(file) || S370HostFiles.IsNone(file)) throw new ArgumentException("A file name is needed.", nameof(file));
            if (!_files.CheckInput(file, out string error)) throw new ArgumentException(error, nameof(file));
            return _files.Resolve(file);
        }

        /// <summary>A device address as three hex digits.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The text.</returns>
        private static string Hex(ushort address) => address.ToString("X3", CultureInfo.InvariantCulture);

        /// <summary>The plain-words message for a key that only unit-record devices have.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The message.</returns>
        private static string NoUnitRecord(ushort address) => "The device at " + Hex(address) + " is not a card reader, card punch or 1403/3211 printer.";

        /// <summary>A device class in plain words, for a message.</summary>
        /// <param name="type">The class.</param>
        /// <returns>The words.</returns>
        private static string KindName(Type type)
        {
            if (type == typeof(S370TapeDrive)) return "a tape unit";
            if (type == typeof(S370Dasd)) return "a disk drive";
            if (type == typeof(S370CardReaderBase)) return "a card reader";
            return type.Name;
        }
    }
}
