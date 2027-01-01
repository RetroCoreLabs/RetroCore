//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Chips.Atari.Storage.Stx;

namespace RetroCore.Chips.Atari.Tests.Storage
{
    /// <summary>
    /// Reading Pasti (.stx) disk images, field by field and record by record: file and track
    /// descriptors, plain tracks, sector descriptors, fuzzy masks, track images, timing records, and
    /// files that are cut or damaged.
    /// </summary>
    /// <remarks>
    /// Sources: Jean Louis-Guérin, "Pasti File Documentation", version 0.5 (the section is named at each
    /// test), and Markus Fritze, "Atari ST Protection: PASTI file format", for the order of the two
    /// checksum bytes. The files are made here, by <see cref="StxTestTrack"/>.
    /// </remarks>
    [TestFixture]
    public class StxFileFormatTests
    {
        private const byte Fuzzy = 0x80;
        private const byte Deleted = 0x20;
        private const byte NotFound = 0x10;
        private const byte ChecksumError = 0x08;
        private const byte VariableWidth = 0x01;

        private static StxTestTrack PlainTrack(byte number, int sectors)
        {
            StxTestTrack track = new StxTestTrack();
            track.TrackNumber = number;
            track.SectorCount = sectors;
            track.SectorImages = StxTestTrack.Pattern(sectors * 512, number + 1);
            return track;
        }

        /// <summary>
        /// A track of sectors with descriptors, their data one after the other.
        /// </summary>
        private static StxTestTrack DescribedTrack(params byte[] sizeCodes)
        {
            StxTestTrack track = new StxTestTrack();
            track.Flags = StxTestTrack.HasDescriptors;
            uint offset = 0;
            for (int i = 0; i < sizeCodes.Length; i++)
            {
                StxTestSector sector = new StxTestSector();
                sector.Number = (byte)(i + 1);
                sector.SizeCode = sizeCodes[i];
                sector.DataOffset = offset;
                offset += (uint)(128 << sizeCodes[i]);
                track.Sectors.Add(sector);
            }

            track.SectorImages = StxTestTrack.Pattern((int)offset, 5);
            return track;
        }

        private static byte[] Part(byte[] bytes, int start, int length)
        {
            byte[] part = new byte[length];
            Array.Copy(bytes, start, part, 0, length);
            return part;
        }

        // ---- 2.1 File descriptor -----------------------------------------------------------

        /// <summary>
        /// 2.1: version and tool are two bytes each, low byte first; track count and revision one byte.
        /// The reserved fields have no effect.
        /// </summary>
        [Test]
        public void FileDescriptor_EveryField([Values(0x00, 0xCC)] int reserved)
        {
            byte[] file = StxTestTrack.File(2, PlainTrack(0, 1), PlainTrack(1, 1), PlainTrack(2, 1));
            file[6] = 0xCC;
            file[7] = 0x12;
            file[8] = (byte)reserved;
            file[9] = (byte)reserved;
            for (int i = 12; i < 16; i++)
            {
                file[i] = (byte)reserved;
            }

            StxDiskImage image = StxDiskImage.Parse(file);
            Assert.That(image.Version, Is.EqualTo((ushort)3), "version");
            Assert.That(image.ImagingTool, Is.EqualTo((ushort)0x12CC), "tool");
            Assert.That(image.Revision, Is.EqualTo((byte)2), "revision");
            Assert.That(image.TrackCount, Is.EqualTo(3), "tracks");
        }

        /// <summary>
        /// 2.1: a file starts with "RSY" and a zero; with any one of them wrong it is refused.
        /// </summary>
        [Test]
        public void FileIdentifier_EveryByteCounts([Values(0, 1, 2, 3)] int place)
        {
            byte[] file = StxTestTrack.File(0, PlainTrack(0, 1));
            Assert.That(StxDiskImage.LooksLikeStx(file), Is.True, "the right file");
            file[place] ^= 0x20;
            Assert.That(StxDiskImage.LooksLikeStx(file), Is.False, "the wrong byte");
            Assert.That(delegate { StxDiskImage.Parse(file); }, Throws.InstanceOf<ArgumentException>());
        }

        // ---- 2.2.1 Track descriptor --------------------------------------------------------

        /// <summary>
        /// 2.2.1: bit 7 of the track number is the side, bits 6 to 0 the track. 255 values (a file holds no more), one
        /// track record each; the records are kept in the order of the file and found by track and
        /// side.
        /// </summary>
        [Test]
        public void TrackNumber_HasTheSideInBit7()
        {
            StxTestTrack[] tracks = new StxTestTrack[255];
            for (int i = 0; i < tracks.Length; i++)
            {
                tracks[i] = PlainTrack((byte)(255 - i), 1);
            }

            StxDiskImage image = StxDiskImage.Parse(StxTestTrack.File(0, tracks));
            for (int i = 0; i < tracks.Length; i++)
            {
                int number = 255 - i;
                Assert.That(image[i].TrackNumber, Is.EqualTo(number & 0x7F), "track of $" + number.ToString("X2"));
                Assert.That(image[i].Side, Is.EqualTo(number >> 7), "side of $" + number.ToString("X2"));
                Assert.That(image.FindTrack(number & 0x7F, number >> 7), Is.SameAs(image[i]), "found $" + number.ToString("X2"));
            }

            Assert.That(image.FindTrack(0, 0), Is.Null, "a track that is not in the file");
        }

        /// <summary>
        /// 2.2.1: the track length is two bytes, low byte first; the type byte is kept.
        /// </summary>
        [Test]
        public void TrackLengthAndType()
        {
            StxTestTrack track = PlainTrack(4, 2);
            track.TrackLength = 0x1A2B;
            track.TrackType = 0xCC;
            StxDiskImage image = StxDiskImage.Parse(StxTestTrack.File(0, track));
            Assert.That(image[0].MfmSize, Is.EqualTo((ushort)0x1A2B), "length");
            Assert.That(image[0].RecordType, Is.EqualTo((byte)0xCC), "type");
        }

        /// <summary>
        /// 2.2.1: the next track record starts at this one plus its record size, whatever else is in it:
        /// here a different number of unused bytes at the end of each.
        /// </summary>
        [Test]
        public void RecordSize_LeadsToTheNextTrack()
        {
            StxTestTrack[] tracks = new StxTestTrack[5];
            for (int i = 0; i < tracks.Length; i++)
            {
                tracks[i] = (i & 1) == 0 ? PlainTrack((byte)i, i + 1) : DescribedTrack(2, 1);
                tracks[i].TrackNumber = (byte)i;
                tracks[i].Padding = i * 13;
            }

            StxDiskImage image = StxDiskImage.Parse(StxTestTrack.File(0, tracks));
            for (int i = 0; i < tracks.Length; i++)
            {
                Assert.That(image[i].TrackNumber, Is.EqualTo(i), "track record " + i);
                Assert.That(image[i][0].Data.ToArray(), Is.EqualTo(Part(tracks[i].SectorImages, 0, 512)), "first sector of track record " + i);
            }
        }

        /// <summary>
        /// 2.2.1: a sector count of 0 is an empty track.
        /// </summary>
        [Test]
        public void EmptyTrack([Values(0, StxTestTrack.HasDescriptors)] int flags)
        {
            StxTestTrack track = new StxTestTrack();
            track.Flags = flags;
            track.TrackNumber = 79;
            StxDiskImage image = StxDiskImage.Parse(StxTestTrack.File(0, track));
            Assert.That(image[0].SectorCount, Is.EqualTo(0), "sectors");
            Assert.That(image[0].HasTrackImage, Is.False, "track image");
            Assert.That(image[0].FindSectorById(1), Is.Null, "sector 1");
        }

        /// <summary>
        /// 2.2.1, flag bit 0 clear: the sectors follow the track descriptor, 512 bytes each, numbered from
        /// 1, without errors.
        /// </summary>
        [Test]
        public void PlainTrack_SectorsAreInOrder([Values(1, 9, 10, 11)] int count, [Values(0x00, 0x05, 0xCF)] int number)
        {
            StxTestTrack track = PlainTrack((byte)number, count);
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read.SectorCount, Is.EqualTo(count));
            for (int i = 0; i < count; i++)
            {
                StxSector sector = read[i];
                Assert.That(sector.IdTrack, Is.EqualTo((byte)(number & 0x7F)), "track in sector " + i);
                Assert.That(sector.IdHead, Is.EqualTo((byte)(number >> 7)), "head in sector " + i);
                Assert.That(sector.IdSector, Is.EqualTo((byte)(i + 1)), "number of sector " + i);
                Assert.That(sector.SectorSize, Is.EqualTo(512), "size of sector " + i);
                Assert.That(sector.FdcStatus, Is.EqualTo((byte)0), "status of sector " + i);
                Assert.That(sector.Data.ToArray(), Is.EqualTo(Part(track.SectorImages, i * 512, 512)), "data of sector " + i);
                Assert.That(read.FindSectorById(i + 1), Is.SameAs(sector), "sector " + (i + 1) + " is found by its number");
            }
        }

        // ---- 2.2.2 Sector descriptors ------------------------------------------------------

        /// <summary>
        /// 2.2.2: every field of a descriptor, with values that differ in each byte. Numbers are low byte
        /// first; the two checksum bytes are in the order of the disk, first byte first (Fritze, sector
        /// header 0x0C and 0x0D).
        /// </summary>
        [Test]
        public void SectorDescriptor_EveryField()
        {
            StxTestTrack track = new StxTestTrack();
            track.Flags = StxTestTrack.HasDescriptors;
            StxTestSector sector = new StxTestSector();
            sector.DataOffset = 0x00010203;
            sector.BitPosition = 0xA1B2;
            sector.ReadTime = 0x4321;
            sector.Track = 0x51;
            sector.Head = 0x01;
            sector.Number = 0xF7;
            sector.SizeCode = 0;
            sector.CrcFirst = 0x9A;
            sector.CrcSecond = 0xBC;
            track.Sectors.Add(sector);
            track.SectorImages = StxTestTrack.Pattern(0x10203 + 128, 3);

            StxSector read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0][0];
            Assert.That(read.DataOffset, Is.EqualTo(0x00010203u), "data offset");
            Assert.That(read.BitPosition, Is.EqualTo((ushort)0xA1B2), "bit position");
            Assert.That(read.ReadTime, Is.EqualTo((ushort)0x4321), "read time");
            Assert.That(read.IdTrack, Is.EqualTo((byte)0x51), "track");
            Assert.That(read.IdHead, Is.EqualTo((byte)0x01), "head");
            Assert.That(read.IdSector, Is.EqualTo((byte)0xF7), "number");
            Assert.That(read.IdSize, Is.EqualTo((byte)0), "size");
            Assert.That(read.IdCrc, Is.EqualTo((ushort)0x9ABC), "checksum");
            Assert.That(read.Data.ToArray(), Is.EqualTo(Part(track.SectorImages, 0x10203, 128)), "data");
        }

        /// <summary>
        /// 2.2.2: a sector is 128 bytes shifted left by its size, 0 to 3.
        /// </summary>
        [Test]
        public void SectorSizes()
        {
            StxTestTrack track = DescribedTrack(3, 0, 2, 1, 0);
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            int[] sizes = { 1024, 128, 512, 256, 128 };
            int start = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                Assert.That(read[i].SectorSize, Is.EqualTo(sizes[i]), "size of sector " + i);
                Assert.That(read[i].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, start, sizes[i])), "data of sector " + i);
                start += sizes[i];
            }
        }

        /// <summary>
        /// 2.2.2: the data is where the data offset says, not in the order of the descriptors; two sectors
        /// can share it.
        /// </summary>
        [Test]
        public void SectorData_IsAtItsOffset()
        {
            StxTestTrack track = DescribedTrack(2, 2, 2, 2);
            uint[] offsets = { 1536, 0, 700, 700 };
            for (int i = 0; i < offsets.Length; i++)
            {
                track.Sectors[i].DataOffset = offsets[i];
            }

            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            for (int i = 0; i < offsets.Length; i++)
            {
                Assert.That(read[i].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, (int)offsets[i], 512)), "sector " + i);
            }
        }

        /// <summary>
        /// 2.2.2, the flags: bit 7 fuzzy, bit 5 deleted data, bit 4 not found, bit 3 checksum error, bit 0
        /// bit width variation. Every mix of them, each sector with its own data; a sector that is not
        /// found has none.
        /// </summary>
        [Test]
        public void SectorFlags_EveryMix()
        {
            for (int mix = 0; mix < 32; mix++)
            {
                byte flags = (byte)(((mix & 1) != 0 ? VariableWidth : 0) | ((mix & 2) != 0 ? ChecksumError : 0)
                    | ((mix & 4) != 0 ? NotFound : 0) | ((mix & 8) != 0 ? Deleted : 0) | ((mix & 16) != 0 ? Fuzzy : 0));
                bool hasData = (flags & NotFound) == 0;
                StxTestTrack track = DescribedTrack(1, 1);
                track.Sectors[0].Flags = flags;
                if ((flags & Fuzzy) != 0 && hasData)
                {
                    track.Sectors[0].Mask = StxTestTrack.Pattern(256, 9);
                }

                StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
                string what = "flags $" + flags.ToString("X2");
                Assert.That(read[0].FdcStatus, Is.EqualTo(flags), what);
                Assert.That(read[0].HasVariableTime, Is.EqualTo((flags & VariableWidth) != 0), what + ": bit width");
                Assert.That(read[0].HasCrcError, Is.EqualTo((flags & ChecksumError) != 0), what + ": checksum");
                Assert.That(read[0].IsRecordNotFound, Is.EqualTo(!hasData), what + ": not found");
                Assert.That(read[0].HasFuzzyBits, Is.EqualTo(hasData && (flags & Fuzzy) != 0), what + ": fuzzy");
                Assert.That(read[0].Data.Length, Is.EqualTo(hasData ? 256 : 0), what + ": data");
                Assert.That(read[1].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, 256, 256)), what + ": the other sector");
            }
        }

        /// <summary>
        /// 2.2.2: a sector that is not found has no data in the file, so its data offset means nothing.
        /// </summary>
        [Test]
        public void SectorNotFound_ItsOffsetIsNotUsed()
        {
            StxTestTrack track = DescribedTrack(2, 2);
            track.Sectors[1].Flags = NotFound;
            track.Sectors[1].DataOffset = 0x7FFFFFF0;
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read[1].IsRecordNotFound, Is.True);
            Assert.That(read[1].Data.Length, Is.EqualTo(0));
            Assert.That(read[1].IdSector, Is.EqualTo((byte)2), "its address is there");
        }

        /// <summary>
        /// Two sectors with the same number (a common protection): the first one in the track is found by
        /// its number, both by their place.
        /// </summary>
        /// <remarks>
        /// Which one is found is what RetroCore does; the document does not say.
        /// </remarks>
        [Test]
        public void SameNumberTwice()
        {
            StxTestTrack track = DescribedTrack(2, 2, 2);
            track.Sectors[2].Number = 1;
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read.SectorCount, Is.EqualTo(3));
            Assert.That(read.FindSectorById(1), Is.SameAs(read[0]));
            Assert.That(read[2].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, 1024, 512)));
        }

        // ---- 2.2.3 Fuzzy masks -------------------------------------------------------------

        /// <summary>
        /// 2.2.3: the bytes of the fuzzy mask record are given out in order to the sectors with flag bit 7,
        /// each as many as its size. The others, and a sector that was not found, get none.
        /// </summary>
        [Test]
        public void FuzzyMask_IsGivenOutInOrder()
        {
            StxTestTrack track = DescribedTrack(2, 1, 3, 0, 2);
            track.Sectors[0].Flags = Fuzzy;
            track.Sectors[0].Mask = StxTestTrack.Pattern(512, 11);
            track.Sectors[2].Flags = Fuzzy | ChecksumError;
            track.Sectors[2].Mask = StxTestTrack.Pattern(1024, 12);
            track.Sectors[3].Flags = NotFound;
            track.Sectors[4].Flags = Fuzzy;
            track.Sectors[4].Mask = StxTestTrack.Pattern(512, 13);
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            for (int i = 0; i < track.Sectors.Count; i++)
            {
                byte[]? mask = track.Sectors[i].Mask;
                Assert.That(read[i].HasFuzzyBits, Is.EqualTo(mask != null), "sector " + i);
                Assert.That(read[i].FuzzyMask.ToArray(), Is.EqualTo(mask ?? Array.Empty<byte>()), "mask of sector " + i);
                Assert.That(read[i].Data.Length, Is.EqualTo(i == 3 ? 0 : read[i].SectorSize), "data of sector " + i);
            }

            Assert.That(read[4].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, 512 + 256 + 1024 + 128, 512)), "the data starts after the whole mask record");
        }

        // ---- 2.2.4 Track images ------------------------------------------------------------

        /// <summary>
        /// 2.2.4.1: a track image has its size in front, and with flag bit 7 the offset of the first sync
        /// byte before that. The size in front counts, not the length in the track descriptor. The
        /// sector images follow it, and their offsets count from the start of the track data record.
        /// </summary>
        [Test]
        public void TrackImage_WithSectorImagesAfterIt([Values] bool hasSyncOffset, [Values(6250, 6300, 1)] int size)
        {
            StxTestTrack track = DescribedTrack(2, 2);
            track.Flags |= StxTestTrack.HasImage | (hasSyncOffset ? StxTestTrack.HasSyncOffset : 0);
            track.SyncOffset = 0x4E;
            track.Image = StxTestTrack.Pattern(size, 21);
            int header = hasSyncOffset ? 4 : 2;
            track.Sectors[0].DataOffset = (uint)(header + size);
            track.Sectors[1].DataOffset = (uint)(header + size + 512);
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read.HasTrackImage, Is.True);
            Assert.That(read.TrackImage.ToArray(), Is.EqualTo(track.Image), "image");
            Assert.That(read.MfmSize, Is.EqualTo((ushort)6250), "length in the track descriptor");
            Assert.That(read[0].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, 0, 512)), "first sector");
            Assert.That(read[1].Data.ToArray(), Is.EqualTo(Part(track.SectorImages, 512, 512)), "second sector");
        }

        /// <summary>
        /// 2.2.4.2: when the data of a sector is the same as in the track image, its offset points inside
        /// the image. One sector is there, one after it.
        /// </summary>
        [Test]
        public void SectorData_CanBeInsideTheTrackImage([Values] bool hasSyncOffset)
        {
            StxTestTrack track = DescribedTrack(2, 1);
            track.Flags |= StxTestTrack.HasImage | (hasSyncOffset ? StxTestTrack.HasSyncOffset : 0);
            track.Image = StxTestTrack.Pattern(6250, 22);
            int header = hasSyncOffset ? 4 : 2;
            track.SectorImages = StxTestTrack.Pattern(256, 23);
            track.Sectors[0].DataOffset = (uint)(header + 100);
            track.Sectors[1].DataOffset = (uint)(header + 6250);
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read[0].Data.ToArray(), Is.EqualTo(Part(track.Image, 100, 512)), "inside the image");
            Assert.That(read[1].Data.ToArray(), Is.EqualTo(track.SectorImages), "after the image");
        }

        /// <summary>
        /// A track image without any sector: a track that only a read of the whole track sees.
        /// </summary>
        [Test]
        public void TrackImage_WithoutSectors([Values] bool hasSyncOffset)
        {
            StxTestTrack track = new StxTestTrack();
            track.Flags = StxTestTrack.HasImage | (hasSyncOffset ? StxTestTrack.HasSyncOffset : 0);
            track.SyncOffset = 0x1234;
            track.Image = StxTestTrack.Pattern(6200, 24);
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read.SectorCount, Is.EqualTo(0));
            Assert.That(read.TrackImage.ToArray(), Is.EqualTo(track.Image));
        }

        /// <summary>
        /// The track image comes after the fuzzy mask record (chapter 2.2, the order).
        /// </summary>
        [Test]
        public void TrackImage_ComesAfterTheFuzzyMask()
        {
            StxTestTrack track = DescribedTrack(2);
            track.Flags |= StxTestTrack.HasImage;
            track.Sectors[0].Flags = Fuzzy;
            track.Sectors[0].Mask = StxTestTrack.Pattern(512, 31);
            track.Sectors[0].DataOffset = 2 + 900;
            track.Image = StxTestTrack.Pattern(6250, 32);
            track.SectorImages = Array.Empty<byte>();
            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0];
            Assert.That(read.TrackImage.ToArray(), Is.EqualTo(track.Image), "image");
            Assert.That(read[0].FuzzyMask.ToArray(), Is.EqualTo(track.Sectors[0].Mask), "mask");
            Assert.That(read[0].Data.ToArray(), Is.EqualTo(Part(track.Image, 900, 512)), "data");
        }

        // ---- 2.2.5 Timing records ----------------------------------------------------------

        /// <summary>
        /// 2.2.5: with revision 2 the timing record follows the track data. Its values, two bytes each,
        /// high byte first, one for 16 bytes of data, are given out in order to the sectors with flag bit
        /// 0.
        /// </summary>
        [Test]
        public void TimingRecord_IsGivenOutInOrder([Values] bool hasTrackImage)
        {
            StxTestTrack track = DescribedTrack(2, 1, 3, 0);
            track.Sectors[0].Flags = VariableWidth;
            track.Sectors[2].Flags = VariableWidth;
            track.Sectors[3].Flags = VariableWidth;
            if (hasTrackImage)
            {
                track.Flags |= StxTestTrack.HasImage;
                track.Image = StxTestTrack.Pattern(6250, 41);
                for (int i = 0; i < track.Sectors.Count; i++)
                {
                    track.Sectors[i].DataOffset += 2 + 6250;
                }
            }

            int[] counts = { 32, 0, 64, 8 };
            track.Timing = new int[32 + 64 + 8];
            for (int i = 0; i < track.Timing.Length; i++)
            {
                track.Timing[i] = 0x0100 + i;
            }

            StxTrack read = StxDiskImage.Parse(StxTestTrack.File(2, track))[0];
            int next = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                byte[] timing = read[i].TimingData.ToArray();
                Assert.That(timing.Length, Is.EqualTo(counts[i] * 2), "bytes for sector " + i);
                for (int value = 0; value < counts[i]; value++)
                {
                    Assert.That((timing[value * 2] << 8) | timing[(value * 2) + 1], Is.EqualTo(0x0100 + next), "sector " + i + " value " + value);
                    next++;
                }
            }
        }

        /// <summary>
        /// 2.2.5: with revision 0 no timing record is stored; bytes after the track data are not one. The
        /// sector has the times that 2.2.5.3 gives for such files, from 127 on.
        /// </summary>
        [Test]
        public void Revision0_HasNoTimingRecord()
        {
            StxTestTrack track = DescribedTrack(2);
            track.Sectors[0].Flags = VariableWidth;
            track.Padding = 100;
            StxSector read = StxDiskImage.Parse(StxTestTrack.File(0, track))[0][0];
            Assert.That(read.HasVariableTime, Is.True);
            Assert.That(read.TimingData.Length, Is.EqualTo(64));
            Assert.That(read.TimingData[1], Is.EqualTo((byte)127), "not the bytes behind the data");
        }

        // ---- Cut and damaged files ---------------------------------------------------------

        /// <summary>
        /// A file with one track of every kind.
        /// </summary>
        private static byte[] MixedFile()
        {
            StxTestTrack full = DescribedTrack(1, 0);
            full.Flags |= StxTestTrack.HasImage | StxTestTrack.HasSyncOffset;
            full.Sectors[0].Flags = Fuzzy | VariableWidth;
            full.Sectors[0].Mask = StxTestTrack.Pattern(256, 51);
            full.Sectors[0].DataOffset = 4 + 300;
            full.Sectors[1].DataOffset = 4 + 300 + 256;
            full.Image = StxTestTrack.Pattern(300, 52);
            full.Timing = new int[16];
            return StxTestTrack.File(2, PlainTrack(0, 1), full, new StxTestTrack());
        }

        /// <summary>
        /// A file that ends too early is refused, wherever it was cut: without its first four bytes as not a
        /// Pasti file, after that as damaged.
        /// </summary>
        [Test]
        public void CutFile_IsRefusedAtEveryLength()
        {
            byte[] file = MixedFile();
            Assert.That(StxDiskImage.Parse(file).TrackCount, Is.EqualTo(3), "the whole file is good");
            for (int length = 0; length < file.Length; length++)
            {
                byte[] cut = Part(file, 0, length);
                Exception? error = Assert.Catch(delegate { StxDiskImage.Parse(cut); }, "cut to " + length + " bytes");
                if (length < 4)
                {
                    Assert.That(error, Is.InstanceOf<ArgumentException>(), "cut to " + length + " bytes");
                }
                else
                {
                    Assert.That(error, Is.InstanceOf<InvalidDataException>(), "cut to " + length + " bytes");
                }
            }
        }

        /// <summary>
        /// More tracks promised than there are: refused as damaged.
        /// </summary>
        [Test]
        public void MoreTracksThanInTheFile_IsRefused()
        {
            byte[] file = MixedFile();
            file[10]++;
            Assert.That(delegate { StxDiskImage.Parse(file); }, Throws.InstanceOf<InvalidDataException>());
        }

        /// <summary>
        /// Sizes and offsets in a track record that lead out of the file: refused as damaged.
        /// </summary>
        [TestCase("record size")]
        [TestCase("image size")]
        [TestCase("data offset")]
        [TestCase("sector count of a plain track")]
        [TestCase("sector count")]
        [TestCase("mask record size")]
        [TestCase("mask record size above 2 GB")]
        [TestCase("data offset above 2 GB")]
        public void WrongSize_IsRefused(string field)
        {
            StxTestTrack track = DescribedTrack(2);
            switch (field)
            {
                case "record size":
                    track.RecordSize = 0xFFFFFFFF;
                    break;
                case "image size":
                    track.Flags |= StxTestTrack.HasImage;
                    track.Image = new byte[10];
                    track.ImageSize = 0xFFFF;
                    break;
                case "data offset":
                    track.Sectors[0].DataOffset = 1;
                    break;
                case "sector count":
                    track.SectorCount = 0xFFFF;
                    break;
                case "mask record size":
                    track.FuzzyCount = 100000;
                    break;
                case "mask record size above 2 GB":
                    track.FuzzyCount = 0xFFFFFF00;
                    break;
                case "data offset above 2 GB":
                    track.Sectors[0].DataOffset = 0xFFFFFF00;
                    break;
                default:
                    track = PlainTrack(0, 3);
                    track.SectorCount = 4;
                    break;
            }

            byte[] file = StxTestTrack.File(0, track);
            Assert.That(delegate { StxDiskImage.Parse(file); }, Throws.InstanceOf<InvalidDataException>());
        }
    }
}
