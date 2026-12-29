//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The file commands and open modes of the built-in drive, sent over the serial bus:
    /// every row of <see cref="DriveCommandTable"/> must get the answer of the real drive and
    /// leave the same disk.
    /// </summary>
    [TestFixture]
    public sealed class BuiltInDriveCommandTests
    {
        /// <summary>The rows of the 1541 and 1571.</summary>
        /// <param name="row">Disk letters and steps.</param>
        /// <param name="answers">The answers of the ROM.</param>
        /// <param name="disk">The disk afterwards; <c>null</c> when none is in.</param>
        [TestCaseSource(typeof(DriveCommandTable), nameof(DriveCommandTable.Rows1541))]
        public void Drive1541_AnswersAsItsRom(string row, string answers, string? disk)
        {
            byte[] bytes = BlankCbmDisk.Build35();
            Check(DriveModel.Vic1541, new CbmDiskImage(bytes), bytes, row, answers, disk);
        }

        /// <summary>The rows of the 1581.</summary>
        /// <param name="row">Disk letters and steps.</param>
        /// <param name="answers">The answers of the ROM.</param>
        /// <param name="disk">The disk afterwards; <c>null</c> when none is in.</param>
        [TestCaseSource(typeof(DriveCommandTable), nameof(DriveCommandTable.Rows1581))]
        public void Drive1581_AnswersAsItsRom(string row, string answers, string? disk)
        {
            byte[] bytes = D81PhysicalDisk.NewFormattedImage("TEST DISK", "T1");
            Check(DriveModel.Vic1581, new D81DiskImage(bytes), bytes, row, answers, disk);
        }

        private static void Check(DriveModel model, CbmSectorDiskImage image, byte[] bytes, string row, string answers, string? disk)
        {
            string letters = row.Substring(0, 2);
            string steps = letters is "WP" or "LK" or "ND" ? row.Substring(3) : row;
            DriveCommandTable.Fill(image, bytes, letters == "LK");

            Host host = new Host(model);
            host.Drive.Mount(letters == "ND" ? null : image);
            host.Drive.WriteProtected = letters == "WP";
            host.Status();      // the power-on line

            Assert.That(DriveCommandTable.Play(host, steps), Is.EqualTo(answers), "the status lines");
            if (disk != null)
            {
                Assert.That(DriveCommandTable.Describe(image), Is.EqualTo(disk), "the disk afterwards");
            }
        }

        // A computer with no KERNAL and the built-in drive as device 8.
        private sealed class Host : IDriveCommandHost
        {
            private readonly IecSerialController _controller;

            public Host(DriveModel model)
            {
                IECBus bus = new IECBus();
                IecController lines = new IecController();
                bus.AddDevice(lines);
                Drive = new IECDiskDrive(8, model);
                bus.AddDevice(Drive);
                _controller = new IecSerialController(bus, lines);
            }

            public IECDiskDrive Drive { get; }

            public void Open(int channel, string text) => _controller.Open(8, channel, text);

            public void Write(int channel, byte[] data)
            {
                _controller.Listen(8);
                _controller.SendCommand((byte)(0x60 | channel));
                _controller.AtnRelease();
                for (int i = 0; i < data.Length; i++)
                {
                    _controller.SendData(data[i], i == data.Length - 1);
                }
                _controller.Unlisten();
            }

            public byte[] Read(int channel) => _controller.TalkAll(8, channel);

            public void Close(int channel)
            {
                _controller.Listen(8);
                _controller.SendCommand((byte)(0xE0 | channel));
                _controller.Unlisten();
            }

            public string Status() => Encoding.ASCII.GetString(_controller.TalkAll(8, 15)).TrimEnd('\r');
        }
    }
}
