//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// How long a tape drive keeps the report of its last error, and what MODE SENSE answers.
    /// </summary>
    /// <remarks>
    /// SCSI-2, section 8.2.14: the report is kept until REQUEST SENSE has fetched it or until another command comes.
    /// Commodore's Unix asks for it before it reads; the end of the first tape file was still in it and the
    /// installation stopped.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    [Category("Tape")]
    public class SCSITapeSenseTests
    {
        private const byte RequestSense = 0x03;
        private const byte Inquiry = 0x12;
        private const byte Rewind = 0x01;
        private const byte ModeSense = 0x1A;
        private const int FilemarkBit = 0x80;

        private string _folder = string.Empty;
        private SCSITape? _drive;

        /// <summary>
        /// Makes the kinds of tape drive known.
        /// </summary>
        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSITapeRegistration.Register();
        }

        /// <summary>
        /// Makes a folder for the tape.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(TestContext.CurrentContext.WorkDirectory, "sense-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>
        /// Closes the tape and takes the folder away. Windows does not delete a file that is still open.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _drive?.LoadedTape.Dispose();
            _drive = null;
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// The end of the file is told once, with the number of blocks that were not there.
        /// </summary>
        [Test]
        public void TheReport_IsGivenOnce()
        {
            SCSITape tape = ReadPastTheEndOfTheFile();
            byte[] first = Sense(tape);
            byte[] second = Sense(tape);
            Assert.That(first[2], Is.EqualTo(FilemarkBit), "first time");
            Assert.That(first[6], Is.EqualTo(2), "blocks that were not read");
            Assert.That(second[2], Is.Zero, "second time");
            Assert.That(second[6], Is.Zero, "second time");
        }

        /// <summary>
        /// Another command is the end of the report, also when nobody asked for it.
        /// </summary>
        [Test]
        public void AnotherCommand_EndsTheReport()
        {
            SCSITape tape = ReadPastTheEndOfTheFile();
            SCSITapeFixedBlockOnlyTests.Send(tape, Rewind, 0, 0, 0, 0, 0);
            Assert.That(Sense(tape)[2], Is.Zero);
        }

        /// <summary>
        /// INQUIRY is the exception: it leaves the report alone.
        /// </summary>
        [Test]
        public void Inquiry_LeavesTheReport()
        {
            SCSITape tape = ReadPastTheEndOfTheFile();
            SCSITapeFixedBlockOnlyTests.Send(tape, Inquiry, 0, 0, 0, 36, 0);
            Assert.That(Sense(tape)[2], Is.EqualTo(FilemarkBit));
        }

        /// <summary>
        /// The number in the report has 32 bits: a read of 128 KB at the end of a file misses all of them.
        /// </summary>
        [Test]
        public void TheMissingLength_HasAllItsBits()
        {
            SCSITape tape = ReadPastTheEndOfTheFile();
            SCSITapeFixedBlockOnlyTests.Send(tape, Rewind, 0, 0, 0, 0, 0);
            SCSITapeFixedBlockOnlyTests.Send(tape, 0x11, 0x01, 0, 0, 1, 0); // over the file mark
            SCSITapeFixedBlockOnlyTests.Send(tape, Rewind, 0, 0, 0, 0, 0);
            SCSITapeFixedBlockOnlyTests.Send(tape, 0x11, 0x00, 0, 0, 2, 0); // over both blocks, in front of the file mark
            SCSITapeFixedBlockOnlyTests.Send(tape, 0x08, 0x00, 0x02, 0x00, 0x00, 0);
            tape.GetByteToSend(TargetStore.TapeData, 0);
            byte[] sense = Sense(tape);
            Assert.That(sense[2], Is.EqualTo(FilemarkBit));
            Assert.That((sense[3] << 24) | (sense[4] << 16) | (sense[5] << 8) | sense[6], Is.EqualTo(0x20000));
        }

        /// <summary>
        /// MODE SENSE gives the header and the block length, not the report of the last error.
        /// </summary>
        [Test]
        public void ModeSense_TellsTheBlockLength()
        {
            SCSITape tape = NewTape();
            SCSITapeFixedBlockOnlyTests.Send(tape, ModeSense, 0, 0, 0, 12, 0);
            Assert.That(TestHelpers.LastStatus(tape), Is.EqualTo(SCSIStatus.Good));
            Assert.That(tape.GetByteToSend(TargetStore.Main, 0), Is.EqualTo(11), "length of the rest");
            Assert.That(tape.GetByteToSend(TargetStore.Main, 3), Is.EqualTo(8), "length of the block descriptor");
            Assert.That((tape.GetByteToSend(TargetStore.Main, 10) << 8) | tape.GetByteToSend(TargetStore.Main, 11), Is.EqualTo(512));
        }

        /// <summary>
        /// The drive for Amiga Unix tells in bytes 8 and 9 where the tape stands (Wangtek 5525ES manual, figure 4-36).
        /// </summary>
        [Test]
        public void Qic150_TellsWhereTheTapeStands()
        {
            SCSITape tape = NewTape(SCSIDevicePresets.QIC150Tape);
            AssertState(tape, 0x10, 0x08, "new tape: write protected, at the beginning");
            ReadPastTheEndOfTheFile(tape);
            AssertState(tape, 0x11, 0x00, "at the file mark");
            AssertState(tape, 0x10, 0x00, "asked again");
            SCSITapeFixedBlockOnlyTests.Send(tape, Rewind, 0, 0, 0, 0, 0);
            AssertState(tape, 0x10, 0x08, "wound back");
        }

        /// <summary>
        /// A drive that does not have these bytes leaves them zero, as the standard asks.
        /// </summary>
        [Test]
        public void PlainDrive_LeavesTheStateOut()
        {
            byte[] sense = Sense(NewTape());
            Assert.That(sense[8], Is.Zero);
            Assert.That(sense[9], Is.Zero);
        }

        /// <summary>
        /// READ POSITION tells the beginning of the tape in bit 7 (SCSI-2, section 10.2.6).
        /// </summary>
        [Test]
        public void ReadPosition_TellsTheBeginning()
        {
            SCSITape tape = NewTape();
            Assert.That(PositionByte(tape) & 0x80, Is.EqualTo(0x80), "new tape");
            ReadPastTheEndOfTheFile(tape);
            Assert.That(PositionByte(tape) & 0x80, Is.Zero, "after reading");
            SCSITapeFixedBlockOnlyTests.Send(tape, Rewind, 0, 0, 0, 0, 0);
            Assert.That(PositionByte(tape) & 0x80, Is.EqualTo(0x80), "wound back");
            SCSITapeFixedBlockOnlyTests.Send(tape, 0x11, 0x01, 0, 0, 1, 0);
            Assert.That(PositionByte(tape) & 0x80, Is.Zero, "behind the first file mark, no block read");
        }

        private static byte PositionByte(SCSITape tape)
        {
            SCSITapeFixedBlockOnlyTests.Send(tape, 0x34, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            return tape.GetByteToSend(TargetStore.Main, 0);
        }

        private static void AssertState(SCSITape tape, int byte8, int byte9, string when)
        {
            byte[] sense = Sense(tape);
            Assert.That(sense[8], Is.EqualTo(byte8), when);
            Assert.That(sense[9], Is.EqualTo(byte9), when);
        }

        private static void ReadPastTheEndOfTheFile(SCSITape tape)
        {
            SCSITapeFixedBlockOnlyTests.Send(tape, 0x08, 0x01, 0, 0, 4, 0);
            for (int i = 0; i < 4 * 512; i++) tape.GetByteToSend(TargetStore.TapeData, i);
            Assert.That(TestHelpers.LastStatus(tape), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        private static byte[] Sense(SCSITape tape)
        {
            SCSITapeFixedBlockOnlyTests.Send(tape, RequestSense, 0, 0, 0, 18, 0);
            byte[] sense = new byte[18];
            for (int i = 0; i < sense.Length; i++) sense[i] = tape.GetByteToSend(TargetStore.Sense, i);
            return sense;
        }

        private SCSITape NewTape() => NewTape(SCSIDevicePresets.GenericTape);

        // Two blocks, then a file mark.
        private SCSITape NewTape(SCSIDeviceConfig kind)
        {
            Assert.That(_drive, Is.Null, "one drive in each test: TearDown closes one tape");
            _drive = SCSITapeFixedBlockOnlyTests.NewDrive(kind,
                SCSITapeFixedBlockOnlyTests.WriteCptp(_folder, SCSITapeFixedBlockOnlyTests.Pattern(1024), 512));
            return _drive;
        }

        private SCSITape ReadPastTheEndOfTheFile()
        {
            SCSITape tape = NewTape();
            ReadPastTheEndOfTheFile(tape);
            return tape;
        }
    }
}
