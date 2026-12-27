//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// One real-ROM drive on a serial bus with a disk image FILE in it and a computer with no
    /// KERNAL (<see cref="LleIecTestHost"/>) to talk to it: the set-up every write test of the
    /// real-ROM drives starts from.
    /// </summary>
    internal sealed class LleDriveTestRig
    {
        /// <summary>
        /// Microseconds given to the drive ROM to finish its power-on self-test before the first
        /// command. Our choice, with room: the test
        /// <c>LleDriveWriteTests.PowerOn_RomReachesItsIdleLoopInTime</c> shows both ROMs answer
        /// after it.
        /// </summary>
        public const long PowerOnMicroseconds = 1_500_000;

        /// <summary>
        /// Writes the image bytes to a file, puts that file in a new drive, switches the drive
        /// on and lets its ROM finish the self-test.
        /// </summary>
        /// <param name="model">"1541" or "1571".</param>
        /// <param name="path">Where the image file is written.</param>
        /// <param name="imageBytes">The image.</param>
        /// <param name="writeProtected">True for a disk with the write-protect notch covered.</param>
        public LleDriveTestRig(string model, string path, byte[] imageBytes, bool writeProtected)
        {
            ImagePath = path;
            File.WriteAllBytes(path, imageBytes);
            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(path), path);
            image.WriteProtected = writeProtected;

            Bus = new IECBus();
            Drive = CreateDrive(model);
            Bus.AddDevice(Drive);
            Drive.MountD64(image);
            Drive.Reset();   // switched on with the disk already in
            Host = new LleIecTestHost(Bus, 8);
            Host.Run(PowerOnMicroseconds);
        }

        /// <summary>The serial bus.</summary>
        public IECBus Bus { get; }

        /// <summary>The drive, device 8.</summary>
        public LleGcrDriveBoard Drive { get; }

        /// <summary>The computer's side of the bus.</summary>
        public LleIecTestHost Host { get; }

        /// <summary>The image file.</summary>
        public string ImagePath { get; }

        /// <summary>
        /// Makes the drive of a model with its real ROM. A missing ROM fails the test with the
        /// standard text; a test is never skipped for it.
        /// </summary>
        /// <param name="model">"1541" or "1571".</param>
        /// <returns>The drive at device 8.</returns>
        public static LleGcrDriveBoard CreateDrive(string model)
        {
            bool is1541 = model == "1541";

            // The one ROM lookup of this project's tests (TestRoms.DriveRomBytes, the data folder in use);
            // each fails the test with the standard text when the ROM is not installed.
            byte[] rom = is1541 ? Lle1541TestRom.Load() : Lle1571TestRom.Load();
            if (is1541)
            {
                return new Lle1541Drive(rom, 8);
            }
            return new Lle1571Drive(rom, 8);
        }

        /// <summary>Takes the disk out of the drive and reads the image FILE again with new code.</summary>
        /// <returns>The image as it is in the file.</returns>
        public CbmDiskImage EjectAndReopen()
        {
            Drive.MountDisk(null);
            return new CbmDiskImage(File.ReadAllBytes(ImagePath));
        }

        /// <summary>
        /// M-W: writes bytes into drive memory, 32 per command (the drive's command buffer holds
        /// 42 bytes).
        /// </summary>
        /// <param name="address">Drive memory address of the first byte.</param>
        /// <param name="data">The bytes.</param>
        public void MemoryWrite(int address, byte[] data)
        {
            for (int done = 0; done < data.Length; done += 32)
            {
                int count = Math.Min(32, data.Length - done);
                byte[] command = new byte[6 + count];
                command[0] = (byte)'M';
                command[1] = (byte)'-';
                command[2] = (byte)'W';
                command[3] = (byte)((address + done) & 0xFF);
                command[4] = (byte)((address + done) >> 8);
                command[5] = (byte)count;
                Array.Copy(data, done, command, 6, count);
                Host.Command(command);
            }
        }

        /// <summary>M-E: runs drive code at an address.</summary>
        /// <param name="address">Drive memory address.</param>
        public void MemoryExecute(int address)
        {
            Host.Command(new byte[] { (byte)'M', (byte)'-', (byte)'E', (byte)(address & 0xFF), (byte)(address >> 8) });
        }

        /// <summary>Reads 256 bytes of drive memory (no side effects).</summary>
        /// <param name="address">Drive memory address of the first byte.</param>
        /// <returns>The bytes.</returns>
        public byte[] PeekPage(int address)
        {
            byte[] page = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                page[i] = Drive.Peek((uint)(address + i));
            }
            return page;
        }

        /// <summary>A repeatable test pattern.</summary>
        /// <param name="length">Number of bytes.</param>
        /// <param name="seed">Makes patterns differ.</param>
        /// <returns>The bytes.</returns>
        public static byte[] Pattern(int length, int seed)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = (byte)((i * 7 + seed) ^ (i >> 8));
            }
            return data;
        }
    }
}
