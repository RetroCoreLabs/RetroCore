//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// What Apple's documents ask of the Disk Driver, one call at a time: Inside Macintosh volume II,
    /// chapter 7 (IM II), and Technical Note #272 (TN 272). The result codes are written as numbers here,
    /// as the documents give them.
    /// </summary>
    [TestFixture]
    public class HostFloppyDriverDocumentTests
    {
        private const uint Dce = 0x1000, Pb = 0x2000, Record0 = 0x3000, Record1 = 0x3100, Tags = 0x4000, Table = 0x4800, Buffer = 0x8000;
        private const uint IoTrap = 6, IoVRefNum = 22, CsCode = 26, CsParam = 28, IoBuffer = 32, IoReqCount = 36, IoActCount = 40, IoPosMode = 44;
        private const uint Position = Dce + 16;
        private const uint FileTags = 0x2FC;   // BufTgFNum, IM III appendix D
        private const HostFloppyRequest Open = HostFloppyRequest.Open, PrimeCall = HostFloppyRequest.Transfer, Control = HostFloppyRequest.Control,
            Status = HostFloppyRequest.Status, Poll = HostFloppyRequest.Poll;
        private const ushort Read = 0xA002, Write = 0xA003;
        private const int Block = 512;

        private byte[] _ram = Array.Empty<byte>();
        private HostFloppyDriver _driver = null!;

        /// <summary>
        /// A driver with two open, empty drives: 1 internal, 2 external.
        /// </summary>
        [SetUp]
        public void OpenTwoDrives()
        {
            _ram = new byte[0x10000];
            _driver = new HostFloppyDriver(driveCount: 2, name: "Floppy-Test");
            _driver.SetAddressRange(0xC0_0100, 0xC0_0103);
            _driver.SetMemoryAccessors(a => _ram[a & 0xFFFF], (a, v) => _ram[a & 0xFFFF] = v);
            Assert.That(Call(Open, Record0, 0), Is.EqualTo(1));
            Assert.That(Call(Open, Record1, 1), Is.EqualTo(2));
        }

        private int Call(HostFloppyRequest request, uint block = Pb, uint connector = 0)
            => (int)HostFloppyCall.Make(_driver, _ram, request, block, Dce, connector);

        private int Move(ushort trap, int drive, int block, int count, ushort mode = 1)
        {
            Put16(Pb + IoTrap, trap);
            Put16(Pb + IoVRefNum, (ushort)drive);
            Put32(Pb + IoBuffer, Buffer);
            Put32(Pb + IoReqCount, (uint)(count * Block));
            Put16(Pb + IoPosMode, mode);
            Put32(Position, (uint)(block * Block));
            return Call(PrimeCall);
        }

        private int Ask(HostFloppyRequest function, int drive, ushort code, uint parameter = 0)
        {
            Put16(Pb + IoVRefNum, (ushort)drive);
            Put16(Pb + CsCode, code);
            Put32(Pb + CsParam, parameter);
            return Call(function);
        }

        private void Put16(uint address, ushort value)
        {
            _ram[address] = (byte)(value >> 8);
            _ram[address + 1] = (byte)value;
        }

        private void Put32(uint address, uint value)
        {
            Put16(address, (ushort)(value >> 16));
            Put16(address + 2, (ushort)value);
        }

        private uint Get32(uint address) => ((uint)_ram[address] << 24) | ((uint)_ram[address + 1] << 16) | ((uint)_ram[address + 2] << 8) | _ram[address + 3];

        private void Fill(uint address, int count, byte value) => Array.Fill(_ram, value, (int)address, count);

        private static byte[] Image(int kilobytes, byte value)
        {
            byte[] image = new byte[kilobytes * 1024];
            Array.Fill(image, value);
            return image;
        }

        #region Read and write

        /// <summary>
        /// Each drive number reaches its own disk, also with other calls in between.
        /// </summary>
        [Test]
        public void TwoDrives_EachHasItsOwnDisk()
        {
            byte[] first = Image(800, 0x11), second = Image(400, 0x22);
            _driver.LoadFloppyImage(0, first);
            _driver.LoadFloppyImage(1, second);

            Assert.That(Move(Read, 2, 3, 1), Is.Zero);
            Assert.That(_ram[Buffer], Is.EqualTo(0x22));
            Assert.That(Move(Read, 1, 3, 1), Is.Zero);
            Assert.That(_ram[Buffer], Is.EqualTo(0x11));

            Fill(Buffer, Block, 0x33);
            Assert.That(Move(Write, 2, 4, 1), Is.Zero);
            Assert.Multiple(() =>
            {
                Assert.That(second[4 * Block], Is.EqualTo(0x33), "written to the external disk");
                Assert.That(second[4 * Block - 1], Is.EqualTo(0x22), "the block before is as it was");
                Assert.That(second[5 * Block], Is.EqualTo(0x22), "the block after is as it was");
                Assert.That(first[4 * Block], Is.EqualTo(0x11), "the internal disk is as it was");
            });
        }

        /// <summary>
        /// A write-protected disk answers wPrErr and is not changed (IM II-218); it can be read.
        /// </summary>
        [Test]
        public void WriteProtectedDisk_IsReadAndNotWritten()
        {
            byte[] disk = Image(800, 0x11);
            _driver.LoadFloppyImage(0, disk, readOnly: true);
            Fill(Buffer, Block, 0x33);
            Assert.That(Move(Write, 1, 2, 1), Is.EqualTo(-44));
            Assert.That(Get32(Pb + IoActCount), Is.Zero);
            Assert.That(disk, Has.All.EqualTo(0x11));
            Assert.That(Move(Read, 1, 2, 1), Is.Zero);
            Assert.That(Ask(Control, 1, 6), Is.EqualTo(-44), "Format Disk");
            Assert.That(disk, Has.All.EqualTo(0x11));
        }

        /// <summary>
        /// An empty drive answers offLinErr, a drive that is not there nsDrvErr (IM II-217).
        /// </summary>
        [Test]
        public void NoDisk_AndNoSuchDrive_AreToldApart()
        {
            Assert.Multiple(() =>
            {
                Assert.That(Move(Read, 1, 0, 1), Is.EqualTo(-65));
                Assert.That(Move(Write, 1, 0, 1), Is.EqualTo(-65));
                Assert.That(Move(Read, 3, 0, 1), Is.EqualTo(-56));
                Assert.That(Move(Read, 0, 0, 1), Is.EqualTo(-56));
                Assert.That(Ask(Control, 1, 5), Is.EqualTo(-65), "Verify Disk");
                Assert.That(Ask(Control, 1, 6), Is.EqualTo(-65), "Format Disk");
                Assert.That(Ask(Control, 3, 7), Is.EqualTo(-56), "Eject Disk");
                Assert.That(Ask(Status, 3, 8), Is.EqualTo(-56), "Drive Status");
                Assert.That(Ask(Status, 1, 6, 0x0004_0000), Is.EqualTo(-64), "Return Format List, TN 272 page 9");
            });
        }

        /// <summary>
        /// The last block is there, the one after it is paramErr, and a transfer over the end moves the
        /// blocks that are there.
        /// </summary>
        [Test]
        public void TheEndOfTheDisk_IsAWall()
        {
            byte[] disk = Image(400, 0x11);
            _driver.LoadFloppyImage(0, disk);
            Assert.That(Move(Read, 1, 799, 1), Is.Zero);
            Assert.That(Move(Read, 1, 800, 1), Is.EqualTo(-50));
            Assert.That(Get32(Pb + IoActCount), Is.Zero);
            Assert.That(Move(Read, 1, 0x7FFFFF, 1), Is.EqualTo(-50), "a wild position");

            Fill(Buffer, 2 * Block, 0x33);
            Assert.That(Move(Write, 1, 799, 2), Is.EqualTo(-50));
            Assert.That(Get32(Pb + IoActCount), Is.EqualTo((uint)Block));
            Assert.That(disk[799 * Block], Is.EqualTo(0x33));
        }

        /// <summary>
        /// Read-verify compares and does not change the memory: dataVerErr when they differ (IM II-213).
        /// </summary>
        [Test]
        public void ReadVerify_ComparesOnly()
        {
            _driver.LoadFloppyImage(0, Image(800, 0x11));
            Fill(Buffer, 2 * Block, 0x11);
            Assert.That(Move(Read, 1, 0, 2, 1 + 64), Is.Zero);
            _ram[Buffer + Block + 7] = 0x99;
            Assert.That(Move(Read, 1, 0, 2, 1 + 64), Is.EqualTo(-68));
            Assert.That(_ram[Buffer + Block + 7], Is.EqualTo(0x99), "the memory is as it was");
        }

        /// <summary>
        /// A host that cannot store or give a block is a disk error to the Macintosh, and the count says
        /// how much was moved.
        /// </summary>
        [Test]
        public void HostFailure_IsADiskError()
        {
            Assert.That(_driver.InsertDisk(0, 800 * 1024, false,
                (position, block) => { if (position == Block) throw new IOException("test"); },
                (position, block) => { if (position == Block) throw new IOException("test"); }), Is.True);
            Assert.That(Move(Read, 1, 0, 3), Is.EqualTo(-81));
            Assert.That(Get32(Pb + IoActCount), Is.EqualTo((uint)Block));
            Assert.That(Move(Write, 1, 0, 3), Is.EqualTo(-74));
            Assert.That(Get32(Pb + IoActCount), Is.EqualTo((uint)Block));
            Assert.That(Ask(Control, 1, 5), Is.EqualTo(-81));
        }

        /// <summary>
        /// The file tags go with their block: from the file tags buffer, or 12 bytes a block from the
        /// buffer a program set (IM II-214, II-215; TN 272, page 4).
        /// </summary>
        [Test]
        public void FileTags_StayWithTheirBlock()
        {
            _driver.LoadFloppyImage(0, Image(800, 0));
            Fill(FileTags, 12, 0x5A);
            Assert.That(Move(Write, 1, 10, 1), Is.Zero);

            Assert.That(Ask(Control, 1, 8, Tags), Is.Zero);
            for (int i = 0; i < 24; i++) _ram[Tags + i] = (byte)(i + 1);
            Assert.That(Move(Write, 1, 11, 2), Is.Zero);

            Fill(Tags, 36, 0);
            Assert.That(Move(Read, 1, 10, 3), Is.Zero);
            Assert.That(_ram.AsSpan((int)Tags, 12).ToArray(), Has.All.EqualTo(0x5A));
            for (int i = 0; i < 24; i++) Assert.That(_ram[Tags + 12 + i], Is.EqualTo(i + 1));
            Assert.That(_ram[FileTags], Is.EqualTo(13), "the file tags buffer has the last block's tags");

            Assert.That(Ask(Control, 1, 8, 0), Is.Zero);
            Fill(Tags, 36, 0xEE);
            Assert.That(Move(Read, 1, 10, 1), Is.Zero);
            Assert.That(_ram[Tags], Is.EqualTo(0xEE), "no tag buffer any more");
        }

        #endregion Read and write

        #region Disks in and out

        /// <summary>
        /// A disk the Macintosh has read already, the one it starts from, is not announced: the System
        /// would eject it.
        /// </summary>
        [Test]
        public void ADiskInUse_IsNotAnnounced()
        {
            _driver.LoadFloppyImage(0, Image(800, 0));
            Assert.That(Move(Read, 1, 0, 2), Is.Zero);
            Assert.That(Call(Poll), Is.Zero);
            Assert.That(_ram[Record0 + 3], Is.EqualTo(2), "read or written, TN 272 page 11");
        }

        /// <summary>
        /// Eject Disk empties the drive, tells the host once, and a new disk in the drive is announced
        /// and read.
        /// </summary>
        [Test]
        public void Eject_ThenAnotherDisk()
        {
            StringBuilder ejected = new StringBuilder();
            _driver.DiskEjected += unit => ejected.Append(unit);
            _driver.LoadFloppyImage(1, Image(800, 0x11));
            Assert.That(Call(Poll), Is.EqualTo(2));
            Assert.That(Ask(Control, 2, 7), Is.Zero);
            Assert.That(Ask(Control, 2, 7), Is.Zero, "an empty drive ejects nothing");
            Assert.That(ejected.ToString(), Is.EqualTo("1"));
            Assert.That(_driver.IsMounted(1), Is.False);
            Assert.That(Move(Read, 2, 0, 1), Is.EqualTo(-65));

            _driver.LoadFloppyImage(1, Image(400, 0x22));
            Assert.That(Call(Poll), Is.EqualTo(2));
            Assert.That(_ram[Record1 + 18], Is.Zero, "one-sided");
            Assert.That(Move(Read, 2, 0, 1), Is.Zero);
            Assert.That(_ram[Buffer], Is.EqualTo(0x22));
        }

        /// <summary>
        /// A file that holds no whole block is no disk, and the disk in the drive stays.
        /// </summary>
        [Test]
        public void AnEmptyFile_IsNoDisk()
        {
            _driver.LoadFloppyImage(0, Image(800, 0x11));
            Assert.That(_driver.InsertDisk(0, 511, false, (position, block) => { }, (position, block) => { }), Is.False);
            Assert.That(Move(Read, 1, 0, 1), Is.Zero);
            Assert.That(_ram[Buffer], Is.EqualTo(0x11));
        }

        #endregion Disks in and out

        #region Control and status

        /// <summary>
        /// Format Disk clears the disk and gives it one side or two (IM IV-224; TN 272, page 3).
        /// </summary>
        [Test]
        public void Format_ClearsTheDisk_WithOneSideOrTwo()
        {
            byte[] disk = Image(800, 0x11);
            _driver.LoadFloppyImage(0, disk);
            Assert.That(Ask(Control, 1, 6, 0x0001_0000), Is.Zero);
            Assert.That(disk[0], Is.Zero);
            Assert.That(disk[400 * 1024 - 1], Is.Zero);
            Assert.That(_ram[Record0 + 18], Is.Zero, "one-sided");
            Assert.That(Move(Read, 1, 800, 1), Is.EqualTo(-50));

            Assert.That(Ask(Control, 1, 6, 0), Is.Zero);
            Assert.That(disk, Has.All.EqualTo(0));
            Assert.That(_ram[Record0 + 18], Is.EqualTo(0xFF), "two-sided");
            Assert.That(Move(Read, 1, 1599, 1), Is.Zero);
        }

        /// <summary>
        /// A 400K image has no second side to format, and stays as it is.
        /// </summary>
        [Test]
        public void Format_TwoSided_NeedsAnImageWithTwoSides()
        {
            byte[] disk = Image(400, 0x11);
            _driver.LoadFloppyImage(0, disk);
            Assert.That(Ask(Control, 1, 6, 0), Is.EqualTo(-50));
            Assert.That(disk, Has.All.EqualTo(0x11));
            Assert.That(Ask(Control, 1, 6, 0x0001_0000), Is.Zero);
            Assert.That(disk, Has.All.EqualTo(0));
        }

        /// <summary>
        /// Once a program has read the format list, Format Disk's parameter is a place in that list
        /// (TN 272, page 3).
        /// </summary>
        [Test]
        public void Format_AfterTheFormatList_TakesAPlaceInTheList()
        {
            _driver.LoadFloppyImage(0, Image(800, 0x11));
            Put32(Pb + CsParam + 4, Table << 16);
            Assert.That(Ask(Status, 1, 6, 0x0004_0000 | (Table >> 16)), Is.Zero);
            Assert.That(Get32(Table), Is.EqualTo(1600u), "blocks");
            Assert.That(Ask(Control, 1, 6, 0x0001_0000), Is.Zero);
            Assert.That(_ram[Record0 + 18], Is.EqualTo(0xFF), "place 1 is the two-sided format");
            Assert.That(Ask(Control, 1, 6, 0x0002_0000), Is.EqualTo(-50), "there is no place 2");
        }

        /// <summary>
        /// Calls the driver does not have answer controlErr and statusErr; KillIO answers -1 (TN 272,
        /// page 3); the periodic call and the track cache call are fine.
        /// </summary>
        [Test]
        public void OtherCalls_AnswerAsTheDocumentsSay()
        {
            _driver.LoadFloppyImage(0, Image(800, 0));
            Assert.Multiple(() =>
            {
                Assert.That(Ask(Control, 1, 1), Is.EqualTo(-1), "KillIO");
                Assert.That(Ask(Control, 1, 5), Is.Zero, "Verify Disk");
                Assert.That(Ask(Control, 1, 9), Is.Zero, "Track Cache Control");
                Assert.That(Ask(Control, 1, 65), Is.Zero, "accRun");
                Assert.That(Ask(Control, 1, 21), Is.EqualTo(-17), "drive icon");
                Assert.That(Ask(Control, 1, 18244), Is.EqualTo(-17), "raw track dump, TN 272 page 7");
                Assert.That(Ask(Status, 1, 99), Is.EqualTo(-18));
            });
        }

        #endregion Control and status
    }
}
