//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using NUnit.Framework;
using RetroCore.Chips.Atari.Storage.Stx;

namespace RetroCore.Chips.Atari.Tests.Storage
{
    /// <summary>
    /// Pasti (.stx) images: what the reader works out by itself, and what it says about damaged files.
    /// </summary>
    /// <remarks>
    /// Source: J.-L. Guérin, "Pasti File Documentation" V0.5; the section is named at each test.
    /// </remarks>
    [TestFixture]
    public class StxDamagedAndPlainTests
    {
        private const int FileDescriptor = 16;
        private const int TrackDescriptor = 16;

        private static byte[] File(byte revision, byte[] track)
        {
            byte[] file = new byte[FileDescriptor + track.Length];
            file[0] = (byte)'R';
            file[1] = (byte)'S';
            file[2] = (byte)'Y';
            file[4] = 3;
            file[10] = 1;
            file[11] = revision;
            track.CopyTo(file, FileDescriptor);
            return file;
        }

        private static byte[] Track(int sectors, int flags, int bytesAfterDescriptor)
        {
            byte[] track = new byte[TrackDescriptor + bytesAfterDescriptor];
            BinaryPrimitives.WriteInt32LittleEndian(track, track.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(8), (ushort)sectors);
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(10), (ushort)flags);
            return track;
        }

        // A track with one described sector of 512 bytes whose speed changes, and room for more behind it.
        private static byte[] TimedTrack(int bytesBehind)
        {
            byte[] track = Track(1, 0x01, 16 + 512 + bytesBehind);
            track[TrackDescriptor + 10] = 1;
            track[TrackDescriptor + 11] = 2;
            track[TrackDescriptor + 14] = StxSector.FlagVariableTime;
            return track;
        }

        private static string ErrorOf(byte[] file)
        {
            InvalidDataException? error = Assert.Throws<InvalidDataException>(() => StxDiskImage.Parse(file));
            return error!.Message;
        }

        /// <summary>
        /// Section 2.2.1: a track without descriptors has ordinary sectors, so the reader gives them a right
        /// checksum. CRC-CCITT over A1 A1 A1 FE 00 00 01 02 is CA6Fh, worked out by hand.
        /// </summary>
        [Test]
        public void PlainSector_HasTheChecksumOfItsAddress()
        {
            StxSector sector = StxDiskImage.Parse(File(0, Track(1, 0, 512)))[0][0];
            Assert.That(sector.IdSector, Is.EqualTo((byte)1));
            Assert.That(sector.IdSize, Is.EqualTo((byte)2));
            Assert.That(sector.IdCrc, Is.EqualTo((ushort)0xCA6F));
            Assert.That(StxSector.CreateSimple(0, 0, 1, 2, new byte[512]).IdCrc, Is.EqualTo((ushort)0xCA6F));
        }

        /// <summary>
        /// The places of the sectors of a plain track: 614 bytes apart (Guérin, "Floppy disk software", the
        /// record length with 512 bytes), and all within one turn of 6250 bytes.
        /// </summary>
        [TestCase(9, 614 * 8)]
        [TestCase(10, 614 * 8)]
        [TestCase(11, 0)]
        public void PlainSectors_StandInOneTurn(int count, int distance)
        {
            StxTrack track = StxDiskImage.Parse(File(0, Track(count, 0, count * 512)))[0];
            for (int i = 1; i < count; i++)
            {
                Assert.That(track[i].BitPosition, Is.GreaterThan(track[i - 1].BitPosition), "sector " + i);
                if (distance != 0) Assert.That(track[i].BitPosition - track[i - 1].BitPosition, Is.EqualTo(distance), "sector " + i);
            }
            Assert.That(track[count - 1].BitPosition, Is.LessThan(6250 * 8));
        }

        /// <summary>
        /// Section 2.2.5.3: files of revision 0 have no timing record; the four quarters of the sector then have
        /// the values 127, 133, 121 and 127.
        /// </summary>
        [Test]
        public void Revision0_TimingOfTheFourQuarters()
        {
            ReadOnlySpan<byte> timing = StxDiskImage.Parse(File(0, TimedTrack(0)))[0][0].TimingData;
            int[] expected = { 127, 133, 121, 127 };
            Assert.That(timing.Length, Is.EqualTo(512 / 16 * 2));
            for (int i = 0; i < timing.Length; i += 2)
            {
                Assert.That(BinaryPrimitives.ReadUInt16BigEndian(timing.Slice(i)), Is.EqualTo(expected[i * 4 / timing.Length]), "word " + i / 2);
            }
        }

        /// <summary>
        /// Section 2.2.5.1: the size of the timing record counts its own header of four bytes.
        /// </summary>
        [TestCase(68, true)]
        [TestCase(66, false)]
        [TestCase(70, false)]
        public void TimingRecord_SizeWithItsHeader(int size, bool isGood)
        {
            byte[] track = TimedTrack(68);
            int start = TrackDescriptor + 16 + 512;
            track[start] = 5;
            track[start + 2] = (byte)size;
            track[start + 5] = 0x85;
            byte[] file = File(2, track);
            if (isGood) Assert.That(StxDiskImage.Parse(file)[0][0].TimingData[1], Is.EqualTo((byte)0x85));
            else Assert.That(ErrorOf(file), Does.Contain("timing record").And.Contain(size.ToString()));
        }

        /// <summary>
        /// The text of an error says which record, where in the file, and what is wrong.
        /// </summary>
        [Test]
        public void Errors_SayWhereAndWhat()
        {
            byte[] track = Track(1, 0x01, 16 + 100);
            track[TrackDescriptor + 11] = 2;
            Assert.That(ErrorOf(File(0, track)), Does.Contain("Track record 0 at byte 16").And.Contain("sector 0").And.Contain("512"));

            byte[] wrongVersion = File(0, Track(0, 0, 0));
            wrongVersion[4] = 4;
            Assert.That(ErrorOf(wrongVersion), Does.Contain("version 4"));
        }

        /// <summary>
        /// Every size field at its highest value: refused, and no attempt to get that much memory.
        /// </summary>
        [TestCase(0)]
        [TestCase(4)]
        public void HugeSizes_AreRefused(int field)
        {
            byte[] track = Track(1, 0x01, 16 + 512);
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(field), uint.MaxValue);
            Assert.That(ErrorOf(File(0, track)), Does.Contain("4294967295"));
        }

        /// <summary>
        /// No byte of a file may make the reader fail in another way than by saying it is damaged.
        /// </summary>
        [Test]
        public void AnyWrongByte_IsReadOrRefused()
        {
            byte[] track = TimedTrack(68);
            track[TrackDescriptor + 16 + 512 + 2] = 68;
            byte[] file = File(2, track);
            for (int place = 4; place < FileDescriptor + TrackDescriptor + 16; place++)
            {
                byte right = file[place];
                for (int value = 0; value < 256; value++)
                {
                    file[place] = (byte)value;
                    try
                    {
                        StxDiskImage.Parse(file);
                    }
                    catch (InvalidDataException)
                    {
                    }
                }
                file[place] = right;
            }
            Assert.That(StxDiskImage.Parse(file).TrackCount, Is.EqualTo(1));
        }
    }
}
