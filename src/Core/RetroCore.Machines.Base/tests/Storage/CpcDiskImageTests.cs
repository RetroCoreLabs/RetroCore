//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.Base.Tests.Storage
{
    /// <summary>
    /// The <c>.dsk</c> disk image in its two forms, "MV - CPC" and "EXTENDED CPC DSK". Every file is made by the
    /// test, byte by byte from the two format descriptions.
    /// </summary>
    [TestFixture]
    public sealed class CpcDiskImageTests
    {
        /// <summary>
        /// A file of the form "MV - CPC": every track block has the same size, the sectors of a track follow each
        /// other with the size of the track, and the two status bytes of each sector are kept.
        /// </summary>
        [Test]
        public void StandardForm_GivesTracksSectorsAndStatusBytes()
        {
            TestDsk dsk = new TestDsk(cylinders: 3, sides: 1);
            dsk.Track(0).Gap3 = 0x4E;
            for (int s = 0; s < 9; s++) dsk.Track(0).Add(0, 0, (byte)(s + 1), 2, Pattern(512, s));
            dsk.Track(1).Add(1, 0, 0x41, 2, Pattern(512, 0x20)).Status(0x20, 0x20);
            dsk.Track(1).Add(1, 0, 0x42, 2, Pattern(512, 0x30)).Status(0x00, 0x40);

            // Track 2 was never formatted: its block lists no sector.
            CpcDiskImage? disk = CpcDiskImage.TryOpen(dsk.Build(extended: false), false, null);

            Assert.That(disk, Is.Not.Null);
            Assert.That(disk!.IsExtended, Is.False);
            Assert.That(disk.Cylinders, Is.EqualTo(3));
            Assert.That(disk.Sides, Is.EqualTo(1));
            Assert.That(disk.SectorCount(0, 0), Is.EqualTo(9));
            Assert.That(disk.Gap3Length(0, 0), Is.EqualTo(0x4E));
            Assert.That(disk.SectorCount(1, 0), Is.EqualTo(2));
            Assert.That(disk.SectorCount(2, 0), Is.EqualTo(0), "the track that was never formatted");
            Assert.That(disk.SectorCount(3, 0), Is.EqualTo(0), "past the last track");
            Assert.That(disk.SectorCount(0, 1), Is.EqualTo(0), "a side the disk does not have");

            FloppySectorId id = disk.SectorId(0, 0, 4);
            Assert.That(id.Cylinder, Is.EqualTo(0));
            Assert.That(id.Sector, Is.EqualTo(5));
            Assert.That(id.SizeCode, Is.EqualTo(2));
            Assert.That(id.Size, Is.EqualTo(512));
            Assert.That(id.DataLength, Is.EqualTo(512));
            Assert.That(Read(disk, 0, 0, 4), Is.EqualTo(Pattern(512, 4)));

            FloppySectorId bad = disk.SectorId(1, 0, 0);
            Assert.That(bad.Sector, Is.EqualTo(0x41));
            Assert.That(bad.Status1, Is.EqualTo(0x20));
            Assert.That(bad.Status2, Is.EqualTo(0x20));
            Assert.That(disk.SectorId(1, 0, 1).Status2, Is.EqualTo(0x40));
            Assert.That(Read(disk, 1, 0, 1), Is.EqualTo(Pattern(512, 0x30)));
        }

        /// <summary>
        /// A file of the form "EXTENDED CPC DSK": each track has its own size in the table at 34h, a size of 0 is a
        /// track that was never formatted and has no block in the file, and each sector has its own length.
        /// </summary>
        [Test]
        public void ExtendedForm_GivesTracksOfTheirOwnSizes_AndATrackThatIsNotThere()
        {
            TestDsk dsk = new TestDsk(cylinders: 3, sides: 1);
            dsk.Track(0).Add(0, 0, 1, 2, Pattern(512, 1));
            dsk.Track(0).Add(0, 0, 2, 0, Pattern(128, 2));
            dsk.Track(0).Add(0, 0, 3, 3, Pattern(1024, 3)).Status(0x20, 0x20);
            dsk.Track(1).Unformatted = true;
            dsk.Track(2).Add(2, 0, 9, 1, Pattern(256, 9));
            byte[] file = dsk.Build(extended: true);
            Assert.That(file[0x34 + 1], Is.EqualTo(0), "the table says the second track is not there");

            CpcDiskImage? disk = CpcDiskImage.TryOpen(file, false, null);

            Assert.That(disk, Is.Not.Null);
            Assert.That(disk!.IsExtended, Is.True);
            Assert.That(disk.SectorCount(0, 0), Is.EqualTo(3));
            Assert.That(disk.SectorCount(1, 0), Is.EqualTo(0));
            Assert.That(disk.SectorCount(2, 0), Is.EqualTo(1));
            Assert.That(disk.SectorId(0, 0, 1).DataLength, Is.EqualTo(128));
            Assert.That(Read(disk, 0, 0, 0), Is.EqualTo(Pattern(512, 1)));
            Assert.That(Read(disk, 0, 0, 1), Is.EqualTo(Pattern(128, 2)));
            Assert.That(Read(disk, 0, 0, 2), Is.EqualTo(Pattern(1024, 3)));
            Assert.That(disk.SectorId(0, 0, 2).Status1, Is.EqualTo(0x20));
            Assert.That(Read(disk, 2, 0, 0), Is.EqualTo(Pattern(256, 9)), "the track after the one that is not there");
        }

        /// <summary>
        /// A disk with two sides keeps side 0 and side 1 of a cylinder after each other.
        /// </summary>
        /// <param name="extended">
        /// The form of the file.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void TwoSides_FollowEachOtherInTheFile(bool extended)
        {
            TestDsk dsk = new TestDsk(cylinders: 2, sides: 2);
            dsk.Track(0).Add(0, 0, 1, 1, Pattern(256, 0x00));
            dsk.Track(1).Add(0, 1, 1, 1, Pattern(256, 0x01));
            dsk.Track(2).Add(1, 0, 1, 1, Pattern(256, 0x10));
            dsk.Track(3).Add(1, 1, 1, 1, Pattern(256, 0x11));

            CpcDiskImage disk = CpcDiskImage.TryOpen(dsk.Build(extended), false, null)!;

            Assert.That(disk.Sides, Is.EqualTo(2));
            Assert.That(Read(disk, 0, 1, 0), Is.EqualTo(Pattern(256, 0x01)));
            Assert.That(Read(disk, 1, 0, 0), Is.EqualTo(Pattern(256, 0x10)));
            Assert.That(Read(disk, 1, 1, 0), Is.EqualTo(Pattern(256, 0x11)));
            Assert.That(disk.SectorId(1, 1, 0).Head, Is.EqualTo(1));
        }

        /// <summary>
        /// A sector the extended form keeps several times (a sector that reads differently each time) gives its
        /// first copy: the stored length is a multiple of the sector's size.
        /// </summary>
        [Test]
        public void ExtendedForm_ASectorStoredSeveralTimes_GivesItsFirstCopy()
        {
            TestDsk dsk = new TestDsk(cylinders: 1, sides: 1);
            byte[] three = new byte[3 * 512];
            Pattern(512, 0x10).CopyTo(three, 0);
            Pattern(512, 0x20).CopyTo(three, 512);
            Pattern(512, 0x30).CopyTo(three, 1024);
            dsk.Track(0).Add(0, 0, 1, 2, three);
            dsk.Track(0).Add(0, 0, 2, 2, Pattern(512, 0x40));

            CpcDiskImage disk = CpcDiskImage.TryOpen(dsk.Build(extended: true), false, null)!;

            Assert.That(disk.SectorId(0, 0, 0).DataLength, Is.EqualTo(1536));
            Assert.That(Read(disk, 0, 0, 0), Is.EqualTo(Pattern(512, 0x10)));
            Assert.That(Read(disk, 0, 0, 1), Is.EqualTo(Pattern(512, 0x40)), "the next sector starts after all three copies");
        }

        /// <summary>
        /// The form "MV - CPC" keeps 1800h bytes of a sector of size code 6 ("For 8k Sectors (N="6"), only 1800h
        /// bytes is stored").
        /// </summary>
        [Test]
        public void StandardForm_ASectorOfSizeCode6_Has1800hBytes()
        {
            TestDsk dsk = new TestDsk(cylinders: 1, sides: 1);
            dsk.Track(0).Add(0, 0, 1, 6, Pattern(0x1800, 7));

            CpcDiskImage disk = CpcDiskImage.TryOpen(dsk.Build(extended: false), false, null)!;

            Assert.That(disk.SectorId(0, 0, 0).Size, Is.EqualTo(8192));
            Assert.That(disk.SectorId(0, 0, 0).DataLength, Is.EqualTo(0x1800));
            Assert.That(Read(disk, 0, 0, 0), Is.EqualTo(Pattern(0x1800, 7)));
        }

        /// <summary>
        /// A written sector goes into the file at the place of that sector, the writer gets the same piece, and the
        /// error bits of the sector are cleared; a write with the deleted data mark sets bit 6 of status byte 2.
        /// </summary>
        /// <param name="extended">
        /// The form of the file.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteSector_ChangesTheFileAtTheSector(bool extended)
        {
            TestDsk dsk = new TestDsk(cylinders: 2, sides: 1);
            dsk.Track(0).Add(0, 0, 1, 2, Pattern(512, 1));
            dsk.Track(1).Add(1, 0, 1, 2, Pattern(512, 2));
            dsk.Track(1).Add(1, 0, 2, 2, Pattern(512, 3)).Status(0x20, 0x20);
            byte[] file = dsk.Build(extended);
            byte[] before = (byte[])file.Clone();
            byte[] onDisk = (byte[])file.Clone();
            CpcDiskImage disk = CpcDiskImage.TryOpen(file, false, (position, data) => Array.Copy(data, 0, onDisk, position, data.Length))!;

            Assert.That(disk.WriteSector(1, 0, 1, Pattern(512, 0x55), 512, deleted: false), Is.True);

            int dataAt = dsk.DataOffset(extended, track: 1, sector: 1);
            int entryAt = dsk.BlockOffset(extended, track: 1) + 0x18 + 8;
            for (int i = 0; i < file.Length; i++)
            {
                byte expected = before[i];
                if (i >= dataAt && i < dataAt + 512) expected = (byte)(0x55 + (i - dataAt));
                if (i == entryAt + 4 || i == entryAt + 5) expected = 0;
                Assert.That(file[i], Is.EqualTo(expected), "byte " + i);
            }
            Assert.That(onDisk, Is.EqualTo(file), "the writer was handed every changed piece");
            Assert.That(disk.SectorId(1, 0, 1).Status1, Is.EqualTo(0));
            Assert.That(Read(disk, 1, 0, 1), Is.EqualTo(Pattern(512, 0x55)));

            Assert.That(disk.WriteSector(1, 0, 0, Pattern(512, 0x66), 512, deleted: true), Is.True);
            Assert.That(disk.SectorId(1, 0, 0).Status2, Is.EqualTo(0x40));
            Assert.That(file[entryAt - 8 + 5], Is.EqualTo(0x40));
            Assert.That(onDisk, Is.EqualTo(file));
        }

        /// <summary>
        /// A write-protected disk takes no write and no format, and the file stays as it was.
        /// </summary>
        [Test]
        public void AWriteProtectedDisk_IsNotChanged()
        {
            TestDsk dsk = new TestDsk(cylinders: 1, sides: 1);
            dsk.Track(0).Add(0, 0, 1, 2, Pattern(512, 1));
            byte[] file = dsk.Build(extended: false);
            byte[] before = (byte[])file.Clone();
            int calls = 0;
            CpcDiskImage disk = CpcDiskImage.TryOpen(file, true, (position, data) => calls++)!;

            Assert.That(disk.IsWriteProtected, Is.True);
            Assert.That(disk.WriteSector(0, 0, 0, Pattern(512, 9), 512, false), Is.False);
            Assert.That(disk.FormatTrack(0, 0, Ids(0, 1, 2), 1, 0x52, 0xE5), Is.False);
            Assert.That(file, Is.EqualTo(before));
            Assert.That(calls, Is.EqualTo(0));
        }

        /// <summary>
        /// A file made for a disk that was never formatted opens with no sector on any track, and a format puts the
        /// track information block and the filler bytes into the room the file has.
        /// </summary>
        /// <param name="extended">
        /// The form of the file.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void FormatTrack_OnANewFile_WritesTheTrackBlock(bool extended)
        {
            byte[] file = CpcDiskImage.NewUnformatted(40, 1, 9, 2, extended);
            const int Room = 256 + (9 * 512);
            Assert.That(file.Length, Is.EqualTo(256 + (40 * Room)));
            byte[] onDisk = (byte[])file.Clone();
            CpcDiskImage disk = CpcDiskImage.TryOpen(file, false, (position, data) => Array.Copy(data, 0, onDisk, position, data.Length))!;
            Assert.That(disk.IsExtended, Is.EqualTo(extended));
            Assert.That(disk.Cylinders, Is.EqualTo(40));
            for (int c = 0; c < 40; c++) Assert.That(disk.SectorCount(c, 0), Is.EqualTo(0));

            Assert.That(disk.FormatTrack(5, 0, Ids(5, 9, 2), 9, 0x52, 0xE5), Is.True);

            Assert.That(disk.SectorCount(5, 0), Is.EqualTo(9));
            Assert.That(disk.SectorCount(4, 0), Is.EqualTo(0));
            Assert.That(disk.Gap3Length(5, 0), Is.EqualTo(0x52));
            int block = 256 + (5 * Room);
            Assert.That(System.Text.Encoding.ASCII.GetString(file, block, 12), Is.EqualTo("Track-Info\r\n"));
            Assert.That(file[block + 0x10], Is.EqualTo(5), "track number");
            Assert.That(file[block + 0x11], Is.EqualTo(0), "side number");
            Assert.That(file[block + 0x14], Is.EqualTo(2), "sector size");
            Assert.That(file[block + 0x15], Is.EqualTo(9), "number of sectors");
            Assert.That(file[block + 0x16], Is.EqualTo(0x52), "gap 3");
            Assert.That(file[block + 0x17], Is.EqualTo(0xE5), "filler byte");
            for (int s = 0; s < 9; s++)
            {
                int entry = block + 0x18 + (s * 8);
                Assert.That(file[entry + 0], Is.EqualTo(5), "C");
                Assert.That(file[entry + 1], Is.EqualTo(0), "H");
                Assert.That(file[entry + 2], Is.EqualTo(s + 1), "R");
                Assert.That(file[entry + 3], Is.EqualTo(2), "N");
                Assert.That(file[entry + 4], Is.EqualTo(0), "ST1");
                Assert.That(file[entry + 5], Is.EqualTo(0), "ST2");
                Assert.That(file[entry + 6] | (file[entry + 7] << 8), Is.EqualTo(extended ? 512 : 0), "the length, in the extended form only");
            }
            for (int i = 0; i < 9 * 512; i++) Assert.That(file[block + 256 + i], Is.EqualTo(0xE5), "data byte " + i);
            Assert.That(onDisk, Is.EqualTo(file), "the writer was handed the whole track");

            // The file read again gives the same disk.
            CpcDiskImage again = CpcDiskImage.TryOpen(onDisk, false, null)!;
            Assert.That(again.SectorCount(5, 0), Is.EqualTo(9));
            Assert.That(again.SectorId(5, 0, 8).Sector, Is.EqualTo(9));
        }

        /// <summary>
        /// A track that does not fit in the room the file has for it is not formatted, and neither is a track the
        /// extended form has no block for: the file cannot grow.
        /// </summary>
        [Test]
        public void FormatTrack_WithoutRoomInTheFile_IsRefused()
        {
            byte[] file = CpcDiskImage.NewUnformatted(2, 1, 9, 2, extended: false);
            byte[] before = (byte[])file.Clone();
            CpcDiskImage disk = CpcDiskImage.TryOpen(file, false, null)!;
            Assert.That(disk.FormatTrack(0, 0, Ids(0, 10, 2), 10, 0x52, 0xE5), Is.False, "ten sectors in the room of nine");
            Assert.That(disk.FormatTrack(0, 0, Ids(0, 5, 3), 5, 0x52, 0xE5), Is.False, "five sectors of 1024 bytes");
            Assert.That(disk.FormatTrack(2, 0, Ids(2, 9, 2), 9, 0x52, 0xE5), Is.False, "a track past the end");
            Assert.That(file, Is.EqualTo(before));
            Assert.That(disk.FormatTrack(0, 0, Ids(0, 4, 3), 4, 0x52, 0xE5), Is.True, "four sectors of 1024 bytes fit");

            TestDsk dsk = new TestDsk(cylinders: 2, sides: 1);
            dsk.Track(0).Add(0, 0, 1, 2, Pattern(512, 1));
            dsk.Track(1).Unformatted = true;
            CpcDiskImage extended = CpcDiskImage.TryOpen(dsk.Build(extended: true), false, null)!;
            Assert.That(extended.FormatTrack(1, 0, Ids(1, 1, 2), 1, 0x52, 0xE5), Is.False, "a track with no block in the file");
        }

        /// <summary>
        /// A file that is not a <c>.dsk</c> image is not opened, and a file that ends in the middle of a track gives
        /// the tracks that are whole.
        /// </summary>
        [Test]
        public void OtherFilesAreRefused_AndACutFileGivesItsWholeTracks()
        {
            Assert.That(CpcDiskImage.TryOpen(new byte[4096], false, null), Is.Null);
            Assert.That(CpcDiskImage.TryOpen(new byte[10], false, null), Is.Null);
            Assert.That(CpcDiskImage.IsDiskImage(new byte[300]), Is.False);

            TestDsk dsk = new TestDsk(cylinders: 2, sides: 1);
            dsk.Track(0).Add(0, 0, 1, 2, Pattern(512, 1));
            dsk.Track(1).Add(1, 0, 1, 2, Pattern(512, 2));
            byte[] whole = dsk.Build(extended: false);
            Assert.That(CpcDiskImage.IsDiskImage(whole), Is.True);
            byte[] cut = new byte[whole.Length - 100];
            Array.Copy(whole, cut, cut.Length);

            CpcDiskImage disk = CpcDiskImage.TryOpen(cut, false, null)!;

            Assert.That(disk.SectorCount(0, 0), Is.EqualTo(1));
            Assert.That(disk.SectorCount(1, 0), Is.EqualTo(0));
        }

        /// <summary>
        /// The numbers for a new file are checked.
        /// </summary>
        [Test]
        public void NewUnformatted_RefusesNumbersOutsideTheFormat()
        {
            Assert.That(() => CpcDiskImage.NewUnformatted(0, 1, 9, 2, false), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => CpcDiskImage.NewUnformatted(40, 3, 9, 2, false), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => CpcDiskImage.NewUnformatted(103, 2, 9, 2, true), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => CpcDiskImage.NewUnformatted(40, 1, 30, 2, false), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => CpcDiskImage.NewUnformatted(40, 1, 9, 6, false), Throws.InstanceOf<ArgumentOutOfRangeException>());
            Assert.That(() => CpcDiskImage.NewUnformatted(40, 1, 29, 5, false), Throws.InstanceOf<ArgumentOutOfRangeException>());
        }

        // ── Private methods ──────────────────────────────────────────────────────

        private static byte[] Pattern(int length, int first)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++) data[i] = (byte)(first + i);
            return data;
        }

        private static byte[] Read(CpcDiskImage disk, int cylinder, int side, int index)
        {
            byte[] buffer = new byte[16384];
            int count = disk.ReadSector(cylinder, side, index, buffer);
            byte[] data = new byte[count];
            Array.Copy(buffer, data, count);
            return data;
        }

        // The ID fields of sectors 1 to `count` of a cylinder, side 0.
        private static FloppySectorId[] Ids(int cylinder, int count, int sizeCode)
        {
            FloppySectorId[] ids = new FloppySectorId[count];
            for (int i = 0; i < count; i++) ids[i] = new FloppySectorId((byte)cylinder, 0, (byte)(i + 1), (byte)sizeCode, 0, 0, 128 << sizeCode);
            return ids;
        }

        // ── Nested types ─────────────────────────────────────────────────────────

        // One sector of a file the tests make.
        private sealed class TestSector
        {
            public byte C;
            public byte H;
            public byte R;
            public byte N;
            public byte St1;
            public byte St2;
            public byte[] Data = Array.Empty<byte>();

            public void Status(byte st1, byte st2)
            {
                St1 = st1;
                St2 = st2;
            }
        }

        // One track of a file the tests make.
        private sealed class TestTrack
        {
            public readonly List<TestSector> Sectors = new List<TestSector>();
            public byte Gap3 = 0x52;
            public bool Unformatted;

            public TestSector Add(byte c, byte h, byte r, byte n, byte[] data)
            {
                TestSector sector = new TestSector { C = c, H = h, R = r, N = n, Data = data };
                Sectors.Add(sector);
                return sector;
            }

            // The bytes the form "MV - CPC" keeps for each sector of the track: the size of the first sector's size
            // code, 1800h for code 6.
            public int StandardSectorRoom => Sectors.Count == 0 ? 0 : (Sectors[0].N == 6 ? 0x1800 : 128 << Sectors[0].N);

            public int ExtendedSize
            {
                get
                {
                    if (Unformatted) return 0;
                    int size = 256;
                    for (int i = 0; i < Sectors.Count; i++) size += Sectors[i].Data.Length;
                    return (size + 255) & ~255;
                }
            }
        }

        // Makes a .dsk file from the two format descriptions: the disk information block (the text, the number of
        // tracks at 30h, of sides at 31h, the track size at 32h or the table of sizes from 34h), then for each track
        // the track information block ("Track-Info", track 10h, side 11h, sector size 14h, number of sectors 15h, gap
        // 3 at 16h, filler 17h, the list from 18h with C, H, R, N, ST1, ST2 and the length) and the sector data.
        private sealed class TestDsk
        {
            private readonly int _cylinders;
            private readonly int _sides;
            private readonly TestTrack[] _tracks;

            public TestDsk(int cylinders, int sides)
            {
                _cylinders = cylinders;
                _sides = sides;
                _tracks = new TestTrack[cylinders * sides];
                for (int i = 0; i < _tracks.Length; i++) _tracks[i] = new TestTrack();
            }

            // The track blocks in the order of the file: cylinder 0 side 0, cylinder 0 side 1, ...
            public TestTrack Track(int index) => _tracks[index];

            public int BlockOffset(bool extended, int track)
            {
                int at = 256;
                for (int i = 0; i < track; i++) at += extended ? _tracks[i].ExtendedSize : StandardTrackSize();
                return at;
            }

            public int DataOffset(bool extended, int track, int sector)
            {
                int at = BlockOffset(extended, track) + 256;
                for (int i = 0; i < sector; i++) at += extended ? _tracks[track].Sectors[i].Data.Length : _tracks[track].StandardSectorRoom;
                return at;
            }

            public byte[] Build(bool extended)
            {
                int total = BlockOffset(extended, _tracks.Length);
                byte[] file = new byte[total];
                Put(file, 0, extended ? "EXTENDED CPC DSK File\r\nDisk-Info\r\n" : "MV - CPCEMU Disk-File\r\nDisk-Info\r\n");
                file[0x30] = (byte)_cylinders;
                file[0x31] = (byte)_sides;
                if (!extended)
                {
                    file[0x32] = (byte)StandardTrackSize();
                    file[0x33] = (byte)(StandardTrackSize() >> 8);
                }
                for (int t = 0; t < _tracks.Length; t++)
                {
                    TestTrack track = _tracks[t];
                    if (extended) file[0x34 + t] = (byte)(track.ExtendedSize >> 8);
                    if (track.Unformatted) continue;
                    int block = BlockOffset(extended, t);
                    Put(file, block, "Track-Info\r\n");
                    file[block + 0x10] = (byte)(t / _sides);
                    file[block + 0x11] = (byte)(t % _sides);
                    file[block + 0x14] = track.Sectors.Count == 0 ? (byte)0 : track.Sectors[0].N;
                    file[block + 0x15] = (byte)track.Sectors.Count;
                    file[block + 0x16] = track.Gap3;
                    file[block + 0x17] = 0xE5;
                    for (int s = 0; s < track.Sectors.Count; s++)
                    {
                        TestSector sector = track.Sectors[s];
                        int entry = block + 0x18 + (s * 8);
                        file[entry + 0] = sector.C;
                        file[entry + 1] = sector.H;
                        file[entry + 2] = sector.R;
                        file[entry + 3] = sector.N;
                        file[entry + 4] = sector.St1;
                        file[entry + 5] = sector.St2;
                        if (extended)
                        {
                            file[entry + 6] = (byte)sector.Data.Length;
                            file[entry + 7] = (byte)(sector.Data.Length >> 8);
                        }
                        sector.Data.CopyTo(file, DataOffset(extended, t, s));
                    }
                }
                return file;
            }

            private static void Put(byte[] file, int at, string text)
            {
                for (int i = 0; i < text.Length; i++) file[at + i] = (byte)text[i];
            }

            // Every track block of the form "MV - CPC" has the size of the biggest track.
            private int StandardTrackSize()
            {
                int biggest = 0;
                for (int i = 0; i < _tracks.Length; i++)
                {
                    int size = 256 + (_tracks[i].Sectors.Count * _tracks[i].StandardSectorRoom);
                    if (size > biggest) biggest = size;
                }
                return biggest;
            }
        }
    }
}
