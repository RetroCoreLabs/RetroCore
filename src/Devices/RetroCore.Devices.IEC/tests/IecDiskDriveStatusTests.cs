//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The built-in drive (<see cref="IECDiskDrive"/>) over the serial bus: a file name may
    /// carry a drive number, a file type and a mode, and channel 15 gives the status line.
    /// </summary>
    /// <remarks>
    /// Every status line and every accepted name form here was measured on 2026-12-27 on the
    /// real drive programs (1541 ROM and 1571 ROM run by <c>LleGcrDriveBoard</c>, same commands
    /// over the same bus); the 1581 power-on line is the one <c>Lle1581PowerOnTests</c> reads
    /// from the 1581 ROM. Found with a C64 test program that opens <c>name,S,R</c> and reads
    /// channel 15: the built-in drive looked for a file called <c>name,S,R</c> and sent nothing
    /// on channel 15.
    /// </remarks>
    [TestFixture]
    public sealed class IecDiskDriveStatusTests
    {
        private const string StatusOk = "00, OK,00,00";
        private const string StatusNotFound = "62, FILE NOT FOUND,00,00";

        private static readonly byte[] Demo = { 0x01, 0x08, 0xAA, 0xBB, 0xCC };

        private string _folder = string.Empty;
        private IecSerialController _host = null!;
        private IECDiskDrive _drive = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "iecstatus_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(Path.Combine(_folder, "DEMO.PRG"), Demo);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        /// <summary>
        /// The name sent with OPEN may carry "0:" in front and ",type" and ",mode" behind; the
        /// file is the one between them. All forms measured on the 1541 and 1571 ROMs: the file
        /// is found and the status stays OK.
        /// </summary>
        /// <param name="name">The name as the program sends it.</param>
        [TestCase("DEMO")]
        [TestCase("DEMO,P,R")]
        [TestCase("0:DEMO,P,R")]
        [TestCase("DEMO,R")]
        [TestCase("@0:DEMO,P,R")]
        [TestCase("DE*,P")]
        public void Open_NameWithDriveTypeAndMode_FindsTheFile(string name)
        {
            Start(DriveModel.Vic1541, true);
            _host.Open(8, 2, name);
            Assert.That(_host.TalkAll(8, 2), Is.EqualTo(Demo), "the file opened as " + name);
            Assert.That(Status(), Is.EqualTo(StatusOk), "status after opening " + name);
        }

        /// <summary>
        /// After power-on channel 15 gives the DOS version line of the model, once; the next
        /// read gives the OK line.
        /// </summary>
        /// <param name="model">The drive model.</param>
        /// <param name="line">The line its ROM gives after power-on.</param>
        [TestCase(DriveModel.Vic1541, "73,CBM DOS V2.6 1541,00,00")]
        [TestCase(DriveModel.Vic1571, "73,CBM DOS V3.0 1571,00,00")]
        [TestCase(DriveModel.Vic1581, "73,COPYRIGHT CBM DOS V10 1581,00,00")]
        public void Status_AfterPowerOn_IsTheVersionLine_ThenOk(DriveModel model, string line)
        {
            Start(model, true);
            Assert.That(Status(), Is.EqualTo(line), "first read after power-on");
            Assert.That(Status(), Is.EqualTo(StatusOk), "reading the status clears it");

            // UI is the command that starts the drive program again: the version line is back.
            Command("UI");
            Assert.That(Status(), Is.EqualTo(line), "after the command UI");
        }

        /// <summary>
        /// A file that is not there leaves 62 in the status, also after the channel is closed;
        /// reading the status clears it, and opening a file that is there clears it too.
        /// </summary>
        [Test]
        public void Status_AfterAMissingFile_Is62_UntilReadOrTheNextGoodOpen()
        {
            Start(DriveModel.Vic1541, true);
            _host.Open(8, 2, "NOPE,S,R");
            _host.Listen(8);
            _host.SendCommand(0xE2);
            _host.Unlisten();
            Assert.That(Status(), Is.EqualTo(StatusNotFound), "after opening a missing file and closing the channel");
            Assert.That(Status(), Is.EqualTo(StatusOk), "reading the status clears it");

            _host.Open(8, 2, "NOPE");
            _host.Open(8, 3, "DEMO");
            Assert.That(Status(), Is.EqualTo(StatusOk), "a good open after a missing file");
        }

        /// <summary>With no disk in the drive an open leaves 74 in the status.</summary>
        [Test]
        public void Status_OpenWithNoDisk_Is74()
        {
            Start(DriveModel.Vic1541, false);
            Status();
            _host.Open(8, 2, "DEMO");
            Assert.That(Status(), Is.EqualTo("74,DRIVE NOT READY,00,00"));
        }

        /// <summary>
        /// Text sent to channel 15 is a command, not a file name: I (read the disk again)
        /// answers OK, sent with OPEN or after it; a command the drive does not know answers 31.
        /// </summary>
        [Test]
        public void Channel15_TakesCommands_NotFileNames()
        {
            Start(DriveModel.Vic1541, true);
            Status();
            _host.Open(8, 15, "I0");
            Assert.That(Status(), Is.EqualTo(StatusOk), "I0 sent with OPEN");
            Command("I");
            Assert.That(Status(), Is.EqualTo(StatusOk), "I sent to the open channel");
            Command("XYZ");
            Assert.That(Status(), Is.EqualTo("31,SYNTAX ERROR,00,00"), "a command the drive does not know");
        }

        // ── Private methods ──

        // A controller and the built-in drive as device 8 on a new bus, with the folder as
        // its disk when asked for.
        private void Start(DriveModel model, bool withDisk)
        {
            IECBus bus = new IECBus();
            IecController controller = new IecController();
            bus.AddDevice(controller);
            _drive = new IECDiskDrive(8, model);
            bus.AddDevice(_drive);
            _host = new IecSerialController(bus, controller);
            if (withDisk)
            {
                _drive.Mount(_folder);
            }
        }

        // Sends text to channel 15 as PRINT#15 does: LISTEN, channel 15, the bytes, UNLISTEN.
        private void Command(string text)
        {
            _host.Listen(8);
            _host.SendCommand(0x6F);
            _host.AtnRelease();
            for (int i = 0; i < text.Length; i++)
            {
                _host.SendData((byte)text[i], i == text.Length - 1);
            }
            _host.Unlisten();
        }

        // Reads channel 15 to its end and gives the line without the carriage return.
        private string Status()
        {
            byte[] bytes = _host.TalkAll(8, 15);
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] != 0x0D)
                {
                    text.Append((char)bytes[i]);
                }
            }
            return text.ToString();
        }
    }
}
