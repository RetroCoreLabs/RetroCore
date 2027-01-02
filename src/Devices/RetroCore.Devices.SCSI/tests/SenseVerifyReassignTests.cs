//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// REQUEST SENSE, VERIFY and REASSIGN BLOCKS as the computer sees them: every command goes over
    /// the bus from selection to bus free, on both hard discs.
    /// </summary>
    /// <remarks>
    /// The documents: SCSI-2 (X3.131-1994) sections 8.2.14 REQUEST SENSE, 9.2.11 REASSIGN BLOCKS and
    /// 9.2.19 VERIFY, SCSI-1 (X3.131-1986) for a REQUEST SENSE that gives no room, and the bytes a real
    /// NDMICROP 1375 sent, noted at the top of SCSIHDDMicropolis.cs.
    /// </remarks>
    [TestFixture(DiscKind.NorskDataMicropolis)]
    [TestFixture(DiscKind.Configurable)]
    [Category("SCSI")]
    public class SenseVerifyReassignTests
    {
        private const byte Target = 2;
        private const int LastBlock = 129311; // 898 * 8 * 18 - 1
        private const int BlockBytes = 1024;

        // The answer of a real drive after power-on (SCSIHDDMicropolis.cs, "Verified SCSI traces").
        private static readonly byte[] s_powerOnSense =
        {
            0x70, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00,
            0x00, 0x00, 0x00, 0x29, 0x00, 0x00, 0x00, 0x00, 0x00,
        };

        // 18 bytes with nothing to report.
        private static readonly byte[] s_noSense =
        {
            0x70, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00,
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        };

        private readonly DiscKind _kind;
        private TestInitiator _initiator = null!;
        private SparseDisc _disc = null!;

        /// <summary>
        /// One run of the tests for each hard disc class.
        /// </summary>
        /// <param name="kind">
        /// The class.
        /// </param>
        public SenseVerifyReassignTests(DiscKind kind)
        {
            _kind = kind;
        }

        /// <summary>
        /// A disc just switched on, with a pack in it.
        /// </summary>
        [SetUp]
        [Obsolete("Makes a drive of a class that is obsolete itself: SCSIHDDMicropolis is obsolete")]
        public void SetUp()
        {
            SCSIBus bus = new SCSIBus();
            SCSIFullDevice drive;
            if (_kind == DiscKind.NorskDataMicropolis)
            {
                drive = new SCSIHDDMicropolis(bus, Target, 1_000_000, SCSIHDDMicropolis.MicropolisType.Micropolis1375NorskData);
            }
            else
            {
                drive = new SCSIConfigurableHDD(bus, Target, 1_000_000, SCSIDevicePresets.Micropolis1375NorskData);
            }
            // The tests here are about other commands: no unit attention of power-on.
            drive.UnitAttention = false;
            _disc = new SparseDisc();
            drive.BlockReadCallback = _disc.Read;
            drive.BlockWriteCallback = _disc.Write;
            drive.IsMountedCallback = _disc.IsMounted;
            drive.DeviceInfoCallback = _disc.Info;
            drive.DeviceStart();
            _initiator = new TestInitiator(bus);
        }

        // ----- REQUEST SENSE -----

        /// <summary>
        /// All 18 bytes, exactly those of the real drive.
        /// </summary>
        [Test]
        public void RequestSense_AfterPowerOn_IsTheRealDrives18Bytes()
        {
            Assert.That(RequestSense(18), Is.EqualTo(s_powerOnSense));
        }

        /// <summary>
        /// The allocation length is how much room the computer has: less room, fewer bytes.
        /// </summary>
        /// <param name="room">
        /// The allocation length.
        /// </param>
        [TestCase((byte)1)]
        [TestCase((byte)8)]
        [TestCase((byte)13)]
        public void RequestSense_SendsNoMoreThanTheComputerHasRoomFor(byte room)
        {
            Assert.That(RequestSense(room), Is.EqualTo(s_powerOnSense.AsSpan(0, room).ToArray()));
        }

        /// <summary>
        /// More room than there is sense: the 18 there are.
        /// </summary>
        [Test]
        public void RequestSense_WithMoreRoomThanSense_Sends18Bytes()
        {
            Assert.That(RequestSense(255), Is.EqualTo(s_powerOnSense));
        }

        /// <summary>
        /// The sense is there without a pack too: that is when it is needed most.
        /// </summary>
        [Test]
        public void RequestSense_WithoutAPack_StillSendsTheSense()
        {
            _disc.Mounted = false;
            Assert.That(RequestSense(18), Is.EqualTo(s_powerOnSense));
        }

        /// <summary>
        /// SCSI-2 8.2.14: sending the sense uses it up.
        /// </summary>
        [Test]
        public void RequestSense_ASecondTime_HasNothingToReport()
        {
            RequestSense(18);
            Assert.That(RequestSense(18), Is.EqualTo(s_noSense));
        }

        /// <summary>
        /// A read the drive cannot do, and the drive must still take the next command and say why.
        /// </summary>
        [Test]
        public void RequestSense_AfterAFailedRead_SaysWhy()
        {
            RequestSense(18);
            _disc.FailReads = true;
            Assert.That(_initiator.Command(Target, new byte[] { 0x08, 0, 0, 5, 1, 0 }), Is.EqualTo(SCSIStatus.CheckCondition));
            Assert.That(RequestSense(18)[2], Is.EqualTo((byte)SenseKey.IllegalRequest));
        }

        /// <summary>
        /// One condition replaces the one before it: the sense key is not the two put together.
        /// </summary>
        [Test]
        public void RequestSense_ANewCondition_ReplacesTheOld()
        {
            // The power-on sense (key 6) is still there. A read of logical unit 1 is key 5.
            Assert.That(_initiator.Command(Target, new byte[] { 0x08, 0x20, 0, 0, 1, 0 }), Is.EqualTo(SCSIStatus.CheckCondition));
            Assert.That(RequestSense(18)[2], Is.EqualTo((byte)SenseKey.IllegalRequest));
        }

        /// <summary>
        /// A write after a failed read reaches the disc: the failed read leaves no sector buffer.
        /// </summary>
        [Test]
        public void Write_AfterAFailedRead_ReachesTheDisc()
        {
            _disc.FailReads = true;
            Assert.That(_initiator.Command(Target, new byte[] { 0x08, 0, 0, 5, 1, 0 }), Is.EqualTo(SCSIStatus.CheckCondition));
            _disc.FailReads = false;
            byte[] data = Pattern(BlockBytes, 0x44);
            Assert.That(_initiator.Command(Target, new byte[] { 0x0A, 0, 0, 5, 1, 0 }, data), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_initiator.Command(Target, new byte[] { 0x08, 0, 0, 5, 1, 0 }), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_initiator.DataIn, Is.EqualTo(data));
        }

        // ----- VERIFY with data -----

        /// <summary>
        /// The same data on the disc as on the bus: good, and all of it was asked for.
        /// </summary>
        [Test]
        public void Verify_SameData_IsGood()
        {
            byte[] data = Pattern(3 * BlockBytes, 0x11);
            _disc.Put(70000, data);
            Assert.That(Verify(70000, 3, data), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_initiator.DataOutTaken, Is.EqualTo(data.Length));
            Assert.That(_disc.Writes, Is.Zero, "VERIFY must not write");
        }

        /// <summary>
        /// One different byte: MISCOMPARE, with the number of the block it is in. The first byte, the last
        /// byte of the first block, one in the middle, and the last byte of all.
        /// </summary>
        /// <param name="at">
        /// Which byte is different.
        /// </param>
        [TestCase(0)]
        [TestCase(BlockBytes - 1)]
        [TestCase(BlockBytes + 500)]
        [TestCase(3 * BlockBytes - 1)]
        public void Verify_OneByteDifferent_IsAMiscompareInThatBlock(int at)
        {
            byte[] data = Pattern(3 * BlockBytes, 0x22);
            _disc.Put(70000, data);
            data[at] ^= 0x01;
            Assert.That(Verify(70000, 3, data), Is.EqualTo(SCSIStatus.CheckCondition));
            CheckSense(SenseKey.Miscompare, 0x1D, 0x00, 70000 + at / BlockBytes);
        }

        /// <summary>
        /// A block the disc cannot read is a medium error in that block, not a miscompare.
        /// </summary>
        [Test]
        public void Verify_BlockThatCannotBeRead_IsAMediumError()
        {
            _disc.FailReads = true;
            Assert.That(Verify(9, 1, new byte[BlockBytes]), Is.EqualTo(SCSIStatus.CheckCondition));
            CheckSense(SenseKey.MediumError, 0x11, 0x00, 9);
        }

        /// <summary>
        /// Blocks past the end are refused before any data is asked for, with and without data.
        /// </summary>
        /// <param name="flags">
        /// Byte 1 of the command: 2 for "compare with my data".
        /// </param>
        [TestCase((byte)0x00)]
        [TestCase((byte)0x02)]
        public void Verify_PastTheLastBlock_IsRefused(byte flags)
        {
            byte[] cdb = VerifyBlock(LastBlock, 2);
            cdb[1] = flags;
            Assert.That(_initiator.Command(Target, cdb, new byte[2 * BlockBytes]), Is.EqualTo(SCSIStatus.CheckCondition));
            Assert.That(_initiator.DataOutTaken, Is.Zero);
            Assert.That(RequestSense(18)[12], Is.EqualTo((byte)0x21));
        }

        /// <summary>
        /// Length zero is not an error and asks for no data.
        /// </summary>
        [Test]
        public void Verify_NoBlocks_IsGood()
        {
            Assert.That(Verify(5, 0, null), Is.EqualTo(SCSIStatus.Good));
        }

        // ----- REASSIGN BLOCKS -----

        /// <summary>
        /// Blocks of the disc: good, and what they held is still there.
        /// </summary>
        [Test]
        public void Reassign_BlocksOfTheDisc_IsGoodAndKeepsTheData()
        {
            byte[] data = Pattern(BlockBytes, 0x33);
            _disc.Put(70000, data);
            Assert.That(Reassign(12, 70000, LastBlock), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_initiator.DataOutTaken, Is.EqualTo(12), "header and two numbers");
            Assert.That(_initiator.Command(Target, new byte[] { 0x28, 0, 0, 0x01, 0x11, 0x70, 0, 0, 1, 0 }), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_initiator.DataIn, Is.EqualTo(data));
        }

        /// <summary>
        /// An empty list: nothing to do.
        /// </summary>
        [Test]
        public void Reassign_EmptyList_IsGood()
        {
            Assert.That(Reassign(4), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_initiator.DataOutTaken, Is.EqualTo(4));
        }

        /// <summary>
        /// A block the disc does not have: refused, with its number.
        /// </summary>
        [Test]
        public void Reassign_BlockPastTheEnd_IsRefusedWithItsNumber()
        {
            Assert.That(Reassign(12, 7, LastBlock + 1), Is.EqualTo(SCSIStatus.CheckCondition));
            CheckSense(SenseKey.IllegalRequest, 0x21, 0x00, LastBlock + 1);
        }

        /// <summary>
        /// A list length that is not whole block numbers of four bytes.
        /// </summary>
        [Test]
        public void Reassign_LengthNotWholeNumbers_IsRefused()
        {
            Assert.That(
                _initiator.Command(Target, new byte[] { 0x07, 0, 0, 0, 0, 0 }, new byte[] { 0, 0, 0, 6, 0, 0, 0, 1, 0, 0 }),
                Is.EqualTo(SCSIStatus.CheckCondition));
            Assert.That(RequestSense(18)[12], Is.EqualTo((byte)0x26));
        }

        /// <summary>
        /// A disc that must not be written cannot give blocks a new place.
        /// </summary>
        [Test]
        public void Reassign_WriteProtected_IsRefused()
        {
            _disc.ReadOnly = true;
            Assert.That(Reassign(8, 7), Is.EqualTo(SCSIStatus.CheckCondition));
            byte[] sense = RequestSense(18);
            Assert.That(sense[2], Is.EqualTo((byte)SenseKey.DataProtect));
            Assert.That(sense[12], Is.EqualTo((byte)0x27));
        }

        private static byte[] VerifyBlock(int block, int count) => new byte[]
        {
            0x2F, 0x02, (byte)(block >> 24), (byte)(block >> 16), (byte)(block >> 8), (byte)block, 0, (byte)(count >> 8), (byte)count, 0,
        };

        private static byte[] Pattern(int length, byte seed)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++) data[i] = (byte)(seed + i * 7 + i / BlockBytes);
            return data;
        }

        // ----- helpers -----

        private byte[] RequestSense(byte room)
        {
            Assert.That(_initiator.Command(Target, new byte[] { 0x03, 0, 0, 0, room, 0 }), Is.EqualTo(SCSIStatus.Good), "REQUEST SENSE status");
            return _initiator.DataIn;
        }

        private void CheckSense(SenseKey key, byte code, byte qualifier, int block)
        {
            byte[] sense = RequestSense(18);
            Assert.That(sense.Length, Is.EqualTo(18));
            Assert.That(sense[0], Is.EqualTo((byte)0xF0), "valid: bytes 3 to 6 hold the block");
            Assert.That(sense[2], Is.EqualTo((byte)key), "sense key");
            int named = (sense[3] << 24) | (sense[4] << 16) | (sense[5] << 8) | sense[6];
            Assert.That(named, Is.EqualTo(block), "block number");
            Assert.That(sense[12], Is.EqualTo(code), "additional sense code");
            Assert.That(sense[13], Is.EqualTo(qualifier), "additional sense code qualifier");
        }

        private SCSIStatus Verify(int block, int count, byte[]? data) => _initiator.Command(Target, VerifyBlock(block, count), data);

        private SCSIStatus Reassign(int bytes, params int[] blocks)
        {
            byte[] list = new byte[bytes];
            list[2] = (byte)((bytes - 4) >> 8);
            list[3] = (byte)(bytes - 4);
            for (int i = 0; i < blocks.Length; i++)
            {
                list[4 + 4 * i] = (byte)(blocks[i] >> 24);
                list[5 + 4 * i] = (byte)(blocks[i] >> 16);
                list[6 + 4 * i] = (byte)(blocks[i] >> 8);
                list[7 + 4 * i] = (byte)blocks[i];
            }
            return _initiator.Command(Target, new byte[] { 0x07, 0, 0, 0, 0, 0 }, list);
        }

        /// <summary>
        /// Which of the two hard disc classes the tests run on.
        /// </summary>
        public enum DiscKind
        {
            /// <summary>
            /// The Micropolis 1375 of the ND-100's SCSI card.
            /// </summary>
            NorskDataMicropolis,

            /// <summary>
            /// The disc made from a set of values, which the other machines use.
            /// </summary>
            Configurable,
        }

        /// <summary>
        /// The disc's contents, in memory, as large as the real drive.
        /// </summary>
        private sealed class SparseDisc
        {
            private readonly byte[] _bytes = new byte[(LastBlock + 1) * BlockBytes];

            public bool Mounted = true;
            public bool ReadOnly;
            public bool FailReads;
            public int Writes;

            public void Put(int block, byte[] data) => data.CopyTo(_bytes, block * BlockBytes);

            public byte[] Read(string controllerId, int deviceNum, long offset, int length)
            {
                if (FailReads) throw new IOException("The test's disc cannot read.");
                return _bytes.AsSpan((int)offset, length).ToArray();
            }

            public void Write(string controllerId, int deviceNum, long offset, byte[] data)
            {
                Writes++;
                data.CopyTo(_bytes, (int)offset);
            }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;

            public DeviceInfo? Info(string controllerId, int deviceNum) =>
                Mounted ? new DeviceInfo { FilePath = ":memory:", Size = _bytes.Length, IsReadOnly = ReadOnly } : null;
        }
    }
}
