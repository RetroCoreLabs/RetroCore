//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The built-in drive (<see cref="IECDiskDrive"/>) over the serial bus, the way a
    /// computer's own serial routines use it (no KERNAL shortcut): a failed read does not
    /// spoil the next one, and a file sent to the drive is on the disk.
    /// </summary>
    /// <remarks>
    /// The two faults were measured on 2026-12-27 on the C64 and the C128 with the KERNAL
    /// shortcut off: after one FILE NOT FOUND every later LOAD failed, and SAVE made no file
    /// and gave no error. What the drive answers to a write that cannot be done (63, 26, 72,
    /// 62, and that it does not take the bytes) was measured the same day on the 1541 and
    /// 1571 ROMs run by <c>LleGcrDriveBoard</c>, with the same commands over the same bus.
    /// </remarks>
    [TestFixture]
    public sealed class IecDiskDriveBusTests
    {
        private const string StatusOk = "00, OK,00,00";

        private static readonly byte[] Demo = { 0x01, 0x08, 0xAA, 0xBB, 0xCC };

        private string _folder = string.Empty;
        private IecSerialController _host = null!;
        private IECBus _bus = null!;
        private IecController _lines = null!;
        private IECDiskDrive _drive = null!;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "iecbus_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(Path.Combine(_folder, "DEMO.PRG"), Demo);

            _bus = new IECBus();
            _lines = new IecController();
            _bus.AddDevice(_lines);
            _drive = new IECDiskDrive(8);
            _bus.AddDevice(_drive);
            _host = new IecSerialController(_bus, _lines);
            _drive.Mount(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        // ── A drive told to send that has nothing to send ──

        /// <summary>
        /// The drive is told to send a file that is not there and sends nothing. The computer
        /// gives up and goes on with the next OPEN without an UNTALK in between: the LISTEN
        /// of that OPEN ends the sending, so the drive takes the name and sends the file.
        /// </summary>
        [Test]
        public void Listen_AfterATalkWithNothingToSend_EndsTheSending()
        {
            _host.Open(8, 0, "NOPE");
            Assert.Throws<TimeoutException>(() => _host.TalkAll(8, 0), "a missing file: the drive sends nothing");

            _host.Open(8, 0, "DEMO");
            Assert.That(_host.TalkAll(8, 0), Is.EqualTo(Demo), "the next file after the missing one");
        }

        /// <summary>
        /// When the drive becomes the sender it holds CLOCK low for 138 cycles before the first
        /// byte, as counted in the 1541 ROM (see <c>IecSerialDevice.TurnaroundHoldTicks</c>).
        /// </summary>
        [Test]
        public void Turnaround_HoldsClockAsLongAsThe1541()
        {
            _host.Open(8, 0, "DEMO");
            _host.Talk(8);
            _host.SendCommand(0x60);
            _lines.SetDataOut(true);
            _host.AtnRelease();
            _lines.SetClockOut(false);
            Assert.That(_lines.ClockIn, Is.True, "the drive takes the line at once");

            int held = 0;
            while (_lines.ClockIn && held < 1000)
            {
                _bus.Clock();
                held++;
            }
            Assert.That(held, Is.EqualTo(138));
        }

        /// <summary>
        /// BASIC's GET#: every byte is a TALK, one byte and an UNTALK. The file comes whole, the
        /// last byte is marked, and reading the status in between does not disturb it.
        /// </summary>
        [Test]
        public void OneByteForEachTalk_GivesEveryByteOfTheFile()
        {
            _host.Open(8, 2, "DEMO,P,R");
            byte[] read = new byte[Demo.Length];
            for (int i = 0; i < read.Length; i++)
            {
                read[i] = _host.TalkOneByte(8, 2, out bool last);
                Assert.That(last, Is.EqualTo(i == read.Length - 1), "the last byte is marked, byte " + i);
                if (i == 1)
                {
                    Assert.That(Status(), Is.EqualTo(StatusOk), "the status between two bytes");
                }
            }
            Assert.That(read, Is.EqualTo(Demo));
        }

        // ── A file sent to the drive ──

        /// <summary>
        /// SAVE: the name with OPEN on channel 1, the bytes to channel 1, CLOSE. The file is
        /// in the folder with the same bytes, the status is OK and the file can be read back.
        /// </summary>
        [Test]
        public void Save_TheFileIsOnTheDisk_WithTheBytesSent()
        {
            byte[] program = { 0x01, 0x08, 0x10, 0x20, 0x30, 0x40 };
            Save("PROG", program);

            Assert.That(Status(), Is.EqualTo(StatusOk));
            Assert.That(File.ReadAllBytes(Path.Combine(_folder, "PROG.prg")), Is.EqualTo(program), "the file in the folder");
            _host.Open(8, 0, "PROG");
            Assert.That(_host.TalkAll(8, 0), Is.EqualTo(program), "the file read back over the bus");
        }

        /// <summary>
        /// A name with drive number, type and mode (<c>0:TWO,P,W</c>) saves the file TWO, and
        /// a channel from 2 on opened with <c>,S,W</c> takes a file too (both measured on the
        /// drive ROMs).
        /// </summary>
        [Test]
        public void Write_NameWithDriveTypeAndMode_AndOnChannel2()
        {
            Save("0:TWO,P,W", Demo);
            Assert.That(Status(), Is.EqualTo(StatusOk));
            Assert.That(_drive.GetFile("TWO"), Is.EqualTo(Demo), "saved as 0:TWO,P,W");

            byte[] text = { 0x41, 0x42, 0x43 };
            _host.Open(8, 2, "SEQ1,S,W");
            SendTo(2, text);
            Close(2);
            Assert.That(Status(), Is.EqualTo(StatusOk));
            Assert.That(_drive.GetFile("SEQ1"), Is.EqualTo(text), "written through channel 2");
        }

        /// <summary>
        /// A name that is on the disk already: the status is 63, the drive does not take the
        /// bytes, and the old file stays. With <c>@0:</c> in front the file is replaced.
        /// </summary>
        [Test]
        public void Save_ToANameThatExists_Is63_AndWithAtSignReplaces()
        {
            byte[] other = { 0x01, 0x08, 0x11 };
            _host.Open(8, 1, "DEMO");
            Assert.Throws<TimeoutException>(() => SendTo(1, other), "the drive does not take bytes for a file it refused");
            Close(1);
            Assert.That(Status(), Is.EqualTo("63, FILE EXISTS,00,00"));
            Assert.That(_drive.GetFile("DEMO"), Is.EqualTo(Demo), "the old file is untouched");

            Save("@0:DEMO", other);
            Assert.That(Status(), Is.EqualTo(StatusOk));
            Assert.That(_drive.GetFile("DEMO"), Is.EqualTo(other), "replaced with @0:");
        }

        /// <summary>
        /// A channel from 2 on opened with no mode is opened for reading: for a name that is
        /// not there the status is 62 and the drive does not take bytes.
        /// </summary>
        [Test]
        public void Write_ToAChannelOpenedForReading_IsNotTaken()
        {
            _host.Open(8, 2, "PLAIN");
            Assert.Throws<TimeoutException>(() => SendTo(2, new byte[] { 0x41 }));
            Close(2);
            Assert.That(Status(), Is.EqualTo("62, FILE NOT FOUND,00,00"));
            Assert.That(_drive.GetFile("PLAIN"), Is.Null, "no file was made");
        }

        /// <summary>
        /// A disk that cannot be written: the status is 26 and the drive does not take the bytes.
        /// </summary>
        [Test]
        public void Save_ToAWriteProtectedDisk_Is26()
        {
            _drive.Mount(new ReadOnlyDisk());
            _host.Open(8, 1, "PROG");
            Assert.Throws<TimeoutException>(() => SendTo(1, Demo));
            Close(1);
            Assert.That(Status(), Does.StartWith("26, WRITE PROTECT ON,"));
        }

        /// <summary>
        /// A file that does not fit: the status is 72 and the files already on the disk stay.
        /// </summary>
        [Test]
        public void Save_ThatDoesNotFit_Is72_AndTheOtherFilesStay()
        {
            CbmDiskImage disk = new CbmDiskImage(BlankCbmDisk.Build35());
            Assert.That(disk.WriteFile("KEEP", Demo), Is.True);
            _drive.Mount(disk);

            // 664 blocks of 254 bytes are free on an empty 35-track disk; this is more.
            Save("BIG", new byte[BlankCbmDisk.BlocksFree35 * 254 + 1000]);
            Assert.That(Status(), Is.EqualTo("72, DISK FULL,00,00"));
            Assert.That(_drive.GetFile("KEEP"), Is.EqualTo(Demo), "the file that was there before");
            Assert.That(_drive.GetFile("BIG"), Is.Null, "nothing is left of the file that did not fit");
        }

        // ── Private methods ──

        // SAVE as a computer's serial routines do it: OPEN channel 1 with the name, the
        // bytes, CLOSE.
        private void Save(string name, byte[] bytes)
        {
            _host.Open(8, 1, name);
            SendTo(1, bytes);
            Close(1);
        }

        // LISTEN, the channel, the bytes (the last one marked as the last), UNLISTEN.
        private void SendTo(int channel, byte[] bytes)
        {
            _host.Listen(8);
            _host.SendCommand((byte)(0x60 | channel));
            _host.AtnRelease();
            try
            {
                for (int i = 0; i < bytes.Length; i++)
                {
                    _host.SendData(bytes[i], i == bytes.Length - 1);
                }
            }
            finally
            {
                _host.Unlisten();
            }
        }

        // LISTEN, CLOSE for the channel, UNLISTEN.
        private void Close(int channel)
        {
            _host.Listen(8);
            _host.SendCommand((byte)(0xE0 | channel));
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

        // A disk with no files that cannot be written (it is not an IWritableDiskImage).
        private sealed class ReadOnlyDisk : IDiskImage
        {
            public string DiskName => "READONLY";

            public string DiskId => "RO";

            public string DosType => "2A";

            public int BlocksFree => 664;

            public IReadOnlyList<CbmFileEntry> Directory() => Array.Empty<CbmFileEntry>();

            public CbmFileEntry? FindFile(string pattern) => null;

            public byte[]? ReadFile(string name) => null;
        }
    }
}
