//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroIO.Storage.Formats.Images;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// <c>.g64</c> files, which hold the raw bytes of each track, in the real-ROM 1541 and 1571. The files are
    /// made here from a <c>.d64</c>; the C64 test programs of the folders <c>drive/rpm</c>, <c>drive/scanner</c>,
    /// <c>drive/skew</c> and <c>drive/hls-protection</c> use files that others made.
    /// </summary>
    [TestFixture]
    public sealed class G64DiskTests
    {
        private const string SlotId = "drive";
        private const int HalfTracks = 84;
        private const int LargestTrack = 7928;

        // The tables of offsets and speeds begin after the 12 bytes of the header.
        private const int Offsets = 12;
        private const int Speeds = Offsets + HalfTracks * 4;

        private string _folder = string.Empty;

        /// <summary>Makes the folder for the disk files.</summary>
        [SetUp]
        public void SetUp()
        {
            _folder = Directory.CreateTempSubdirectory("g64_").FullName;
        }

        /// <summary>Takes the folder away.</summary>
        [TearDown]
        public void TearDown()
        {
            // Windows does not delete a file that is marked read-only.
            string disk = Path.Combine(_folder, "disk.g64");
            if (File.Exists(disk)) File.SetAttributes(disk, FileAttributes.Normal);
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// The drive's ROM loads a file from the raw tracks and saves another one, which is in the <c>.g64</c>
        /// file at once. A track that was not written keeps its bytes.
        /// </summary>
        /// <param name="model">The drive.</param>
        [TestCase("1541")]
        [TestCase("1571")]
        public void RealDrive_LoadsFromIt_AndSavesToIt(string model)
        {
            byte[] content = LleDriveTestRig.Pattern(5000, 3);
            byte[] other = LleDriveTestRig.Pattern(3000, 8);
            byte[] file = FileWith("HELLO", content);
            string path = Path.Combine(_folder, "disk.G64");
            File.WriteAllBytes(path, file);

            IecDriveBay bay = NewBay(model, out LleIecTestHost host);
            Assert.That(bay.MediaProblem(SlotId, 0, path), Is.Null);
            Assert.That(bay.MountDrive(0, path), Is.True);
            Assert.That(bay.GetMountInfo(SlotId, 0)!.Value.IsReadOnly, Is.False);
            host.Run(LleDriveTestRig.PowerOnMicroseconds);
            Assert.That(host.Load("HELLO"), Is.EqualTo(content));
            host.Save("OTHER", other);
            Assert.That(host.Status(), Does.StartWith("00,"));

            // The disk is still in the drive: the file must have it already.
            IecDriveBay second = NewBay(model, out LleIecTestHost secondHost);
            Assert.That(second.MountDrive(0, path, readOnly: true), Is.True);
            secondHost.Run(LleDriveTestRig.PowerOnMicroseconds);
            Assert.That(secondHost.Load("OTHER"), Is.EqualTo(other));
            Assert.That(secondHost.Load("HELLO"), Is.EqualTo(content));
            Assert.That(ReadTrack(path, 0).Data.ToArray(), Is.EqualTo(G64Image.Read(file).TrackAt(0)!.Data.ToArray()), "track 1");
        }

        /// <summary>
        /// The disk is write protected when it was mounted read-only, when the host marks the file read-only
        /// and when there is no file: a write gets error 26, and the file stays as it was.
        /// </summary>
        /// <param name="how">Why it is protected.</param>
        [TestCase("mounted read-only")]
        [TestCase("file read-only")]
        [TestCase("no file")]
        public void WriteProtected_GivesError26(string how)
        {
            byte[] content = LleDriveTestRig.Pattern(500, 3);
            byte[] file = FileWith("HELLO", content);
            string path = Path.Combine(_folder, "disk.g64");
            File.WriteAllBytes(path, file);
            File.SetAttributes(path, how == "file read-only" ? FileAttributes.ReadOnly : FileAttributes.Normal);
            IecDriveBay bay = NewBay("1541", out LleIecTestHost host);
            bool mounted = how == "no file"
                ? bay.MountStream(SlotId, 0, new MemoryStream(file), "disk.g64")
                : bay.MountDrive(0, path, readOnly: how == "mounted read-only");
            Assert.That(mounted, Is.True);
            host.Run(LleDriveTestRig.PowerOnMicroseconds);

            Assert.That(host.Load("HELLO"), Is.EqualTo(content));
            host.Open(1, "OTHER");   // refused here, before any data
            Assert.That(host.Status(), Does.StartWith("26,"), "26 = WRITE PROTECT ON");
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(file));
        }

        /// <summary>
        /// What the head wrote goes into the file at the place where the head was: on a track the file did not
        /// have, with the speed the drive wrote it at; on a half track, and not on the track before it; and on
        /// a track with more than one speed, which it keeps.
        /// </summary>
        [Test]
        public void WrittenTracks_GoBackToTheirPlace_WithTheirSpeed()
        {
            byte[] half = new byte[7000];
            byte[] file = WithSpeedMapOnTrack2(FileOf(NewDisk(), half, halfTrackPlace: 35));
            string path = Path.Combine(_folder, "disk.g64");
            GcrDisk disk = G64Disk.Read(file, out G64Image image);
            G64WriteBack writeBack = new G64WriteBack(disk, image, path);

            disk.SeekTrack(36);
            Write(disk.ChangeRate(2), 0xA5);
            writeBack.SaveTrack(0, 36);
            Assert.That(ReadTrack(path, 70).SpeedZone, Is.EqualTo(2));
            Assert.That(ReadTrack(path, 70).Length, Is.EqualTo(7142));
            Assert.That(ReadTrack(path, 70).Data.Span[0], Is.EqualTo((byte)0xA5));

            byte[] track18 = disk.GetTrack(18).RawData.ToArray();
            disk.SeekTrack(18);
            disk.StepHalfTracks(+1);
            Write(disk.CurrentTrackData, 0xA5);
            writeBack.SaveTrack(0, 18);
            Assert.That(ReadTrack(path, 35).Data.Span[0], Is.EqualTo((byte)0xA5));
            Write(disk.ChangeRate(0), 0x5A);
            writeBack.SaveTrack(0, 18);
            Assert.That(ReadTrack(path, 35).SpeedZone, Is.EqualTo(0));
            Assert.That(ReadTrack(path, 34).Data.ToArray(), Is.EqualTo(track18), "the track before it");

            disk.SeekTrack(2);
            Write(disk.CurrentTrackData, 0xA5);
            writeBack.SaveAll();
            Assert.That(ReadTrack(path, 2).Data.Span[0], Is.EqualTo((byte)0xA5));
            Assert.That(ReadTrack(path, 2).SpeedMap.ToArray(), Is.EqualTo(image.TrackAt(2)!.SpeedMap.ToArray()));
            Assert.That(ReadTrack(path, 2).SpeedMap.Span[0], Is.EqualTo((byte)0b11_10_01_00));
        }

        /// <summary>A file that cannot be written when the head stops is written at the eject.</summary>
        [Test]
        public void FileThatCannotBeWritten_IsTriedAgain()
        {
            string folder = Path.Combine(_folder, "later");
            string path = Path.Combine(folder, "disk.g64");
            GcrDisk disk = G64Disk.Read(FileOf(NewDisk()), out G64Image image);
            G64WriteBack writeBack = new G64WriteBack(disk, image, path);
            Write(disk.CurrentTrackData, 0xA5);
            writeBack.SaveTrack(0, 1);
            Assert.That(File.Exists(path), Is.False, "its folder is not there");

            Directory.CreateDirectory(folder);
            writeBack.SaveAll();
            Assert.That(ReadTrack(path, 0).Data.Span[0], Is.EqualTo((byte)0xA5));
        }

        /// <summary>
        /// The built-in drive works with files, not tracks: it refuses the disk and says what is needed. So
        /// does a real-ROM drive for a damaged file.
        /// </summary>
        [Test]
        public void ADriveThatCannotUseIt_SaysWhy()
        {
            byte[] file = FileOf(NewDisk());
            string path = Path.Combine(_folder, "disk.g64");
            File.WriteAllBytes(path, file);
            IecDriveBay builtIn = new IecDriveBay(new IECBus(), 8, 1, SlotId, "Drives", new string[] { ".d64" },
                () => IecDeviceFactory.Catalogue, () => { }, () => { });
            Assert.That(builtIn.MountDrive(0, path), Is.False);
            Assert.That(builtIn.MountStream(SlotId, 0, new MemoryStream(file), "disk.g64"), Is.False);
            Assert.That(builtIn.IsMounted(0), Is.False);
            Assert.That(builtIn.MediaProblem(SlotId, 0, path), Does.Contain("runs its own ROM"));
            Assert.That(builtIn.MediaProblem(SlotId, 0, "disk.d64"), Is.Null);

            // The header is 12 bytes and the two lists (track places, track speeds) follow it; a file cut
            // inside the lists cannot be read at all. From RetroIO 0.1.0-alpha.18 a file cut inside its
            // TRACKS is no longer refused: only the tracks that are not all there cannot be read, the drive
            // sees them as unformatted, and the files on the other tracks are read.
            File.WriteAllBytes(path, file.AsSpan(0, 300).ToArray());
            IecDriveBay real = NewBay("1541", out _);
            Assert.That(real.MountDrive(0, path), Is.False);
            Assert.That(real.MediaProblem(SlotId, 0, path), Does.Contain("damaged"));

            File.WriteAllBytes(path, file.AsSpan(0, 5000).ToArray());
            Assert.That(real.MediaProblem(SlotId, 0, path), Is.Null, "cut inside the tracks: the tracks that are there are used");
            Assert.That(real.MountDrive(0, path), Is.True);
        }

        /// <summary>
        /// A head between two tracks reads the half track, where the file has one; where it has none, the
        /// track before it. The disk keeps its angle.
        /// </summary>
        [Test]
        public void HalfTrack_IsFoundBetweenTheTracks()
        {
            byte[] half = LleDriveTestRig.Pattern(7000, 1);
            GcrDisk disk = G64Disk.Read(FileOf(NewDisk(), half, halfTrackPlace: 35), out _);
            disk.SeekTrack(18);
            GcrTrack track18 = disk.CurrentTrackData;
            track18.AdvanceBits(track18.BitLength / 4);

            disk.StepHalfTracks(+1);
            Assert.That(disk.CurrentTrackData.RawData.ToArray(), Is.EqualTo(half));
            Assert.That(disk.CurrentTrackData.HeadBitPosition, Is.EqualTo(7000 * 8 / 4).Within(1));
            disk.StepHalfTracks(+1);
            Assert.That(disk.CurrentTrackData, Is.SameAs(disk.GetTrack(19)));
            disk.StepHalfTracks(+1);
            Assert.That(disk.CurrentTrackData, Is.SameAs(disk.GetTrack(19)), "no data at 19.5");
        }

        /// <summary>
        /// The speed of a track is the one in the file, not the one its length or place would give, and it can
        /// change inside a track. A track the file does not have is unformatted.
        /// </summary>
        [Test]
        public void Speed_IsTheOneInTheFile()
        {
            byte[] file = FileOf(NewDisk());
            // Track 1 (place 0) written at the slowest speed; track 3 (place 4) taken out.
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Speeds), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Offsets + 4 * 4), 0);
            GcrDisk disk = G64Disk.Read(WithSpeedMapOnTrack2(file), out _);
            Assert.That(disk.GetTrack(1).CellQuarterMicroseconds, Is.EqualTo(16));
            Assert.That(disk.GetTrack(4).CellQuarterMicroseconds, Is.EqualTo(13), "as before");
            int[] cells = new int[5];
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = disk.GetTrack(2).CellQuarterMicroseconds;
                disk.GetTrack(2).AdvanceBits(8);
            }
            Assert.That(cells, Is.EqualTo(new int[] { 13, 14, 15, 16, 16 }));
            Assert.That(disk.GetTrack(3).RawData.IndexOfAnyExcept((byte)0), Is.EqualTo(-1));
        }

        // The file with a speed map for track 2 (place 2): the first four bytes at the speeds 3, 2, 1, 0, all
        // others at 0.
        private static byte[] WithSpeedMapOnTrack2(byte[] file)
        {
            byte[] withMap = new byte[file.Length + LargestTrack / 4];
            file.CopyTo(withMap, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(withMap.AsSpan(Speeds + 2 * 4), (uint)file.Length);
            withMap[file.Length] = 0b11_10_01_00;
            return withMap;
        }

        // A new disk with one program on it.
        /// <summary>
        /// A file that is cut off inside its tracks still opens. The tracks that are missing are listed with their
        /// number and the reason, the drive finds them unformatted, and the tracks before the cut are as they were.
        /// </summary>
        [Test]
        public void FileCutOffInsideItsTracks_ListsTheDamagedTracks_AndKeepsTheRest()
        {
            byte[] whole = FileOf(NewDisk());
            Assert.That(G64Disk.DamagedTracks(G64Image.Read(whole)), Is.Empty, "a whole file has none");

            // Cut in the middle of the file: the tracks after the cut are in its table but not in its bytes.
            byte[] cut = new byte[whole.Length / 2];
            Array.Copy(whole, cut, cut.Length);
            GcrDisk disk = G64Disk.Read(cut, out G64Image image);
            string[] damaged = G64Disk.DamagedTracks(image);

            Assert.That(damaged, Is.Not.Empty);
            int firstDamaged = -1;
            int count = 0;
            for (int place = 0; place < image.HalfTracks; place++)
            {
                if (image.ProblemAt(place).Length == 0) continue;
                if (firstDamaged < 0) firstDamaged = place;
                count++;
            }
            Assert.That(damaged, Has.Length.EqualTo(count));
            Assert.That(firstDamaged % 2, Is.EqualTo(0), "the disk of the test has whole tracks only");
            Assert.That(damaged[0], Does.StartWith("track " + (firstDamaged / 2 + 1) + ": "));
            Assert.That(damaged[0], Does.EndWith(image.ProblemAt(firstDamaged)));
            Assert.That(image.TrackAt(0), Is.Not.Null, "track 1 is before the cut");
            Assert.That(disk.GetTrack(1).RawData.ToArray(), Is.EqualTo(G64Image.Read(whole).TrackAt(0)!.Data.ToArray()));
        }

        private static byte[] FileWith(string name, byte[] content)
        {
            CbmDiskImage source = new CbmDiskImage(BlankCbmDisk.Build35());
            Assert.That(source.WriteFile(name, content), Is.True);
            return FileOf(GcrDisk.FromCbmImage(source));
        }

        // The head writes one byte at the start of the track.
        private static void Write(GcrTrack track, byte value)
        {
            track.ResetHead();
            for (int bit = 7; bit >= 0; bit--)
            {
                track.WriteBit((value >> bit) & 1);
            }
        }

        private static G64Track ReadTrack(string path, int place) => G64Image.Read(File.ReadAllBytes(path)).TrackAt(place)!;

        private static GcrDisk NewDisk() => GcrDisk.FromCbmImage(new CbmDiskImage(SyntheticD64.Build(out _, out _)));

        // One unit with a real-ROM drive that is switched on.
        private static IecDriveBay NewBay(string model, out LleIecTestHost host)
        {
            IECBus bus = new IECBus();
            IecRealRomDrives drives = new IecRealRomDrives(1, () => { });
            IecDriveBay.SpecialHooks hooks = new IecDriveBay.SpecialHooks
            {
                OnAttachSpecial = (_, device, _, unit) =>
                {
                    if (device is not LleDriveBoard board) return false;
                    drives.Add(unit, board);
                    board.Reset();
                    return true;
                },
                IsSpecialUnit = drives.Holds,
                MountSpecialUnit = drives.Mount,
                MountSpecialStream = drives.MountBytes,
                UnmountSpecialUnit = drives.Unmount,
            };
            IecDriveBay bay = new IecDriveBay(bus, 8, 1, SlotId, "Drives", new string[] { ".d64" },
                () => IecDeviceFactory.Catalogue, () => { }, () => { }, hooks);
            drives.UseBay(bay);
            byte[] rom = model == "1541" ? Lle1541TestRom.Load() : Lle1571TestRom.Load();
            Assert.That(bay.Manager.Attach(8, "lle" + model, new IecDeviceOptions { RomBytes = rom }), Is.True);
            host = new LleIecTestHost(bus, 8);
            return bay;
        }

        // The file of a disk, and of one half track with the speed of its place when there is one.
        private static byte[] FileOf(GcrDisk disk, byte[]? half = null, int halfTrackPlace = -1)
        {
            byte[] head = new byte[Speeds + HalfTracks * 4];
            "GCR-1541"u8.CopyTo(head);
            head[9] = HalfTracks;
            BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10), LargestTrack);
            List<byte> file = new List<byte>(head);
            for (int place = 0; place < HalfTracks; place++)
            {
                int track = place / 2 + 1;
                byte[]? data = place == halfTrackPlace ? half
                    : place % 2 == 0 && track <= disk.TrackCount ? disk.GetTrack(track).RawData.ToArray() : null;
                if (data == null) continue;

                byte[] entry = new byte[2 + LargestTrack];
                BinaryPrimitives.WriteUInt16LittleEndian(entry, (ushort)data.Length);
                data.CopyTo(entry, 2);
                BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(Offsets + place * 4), (uint)file.Count);
                BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(Speeds + place * 4), (uint)GcrSpeedZone.OfTrack(track));
                file.AddRange(entry);
            }
            byte[] bytes = file.ToArray();
            head.CopyTo(bytes, 0);
            return bytes;
        }
    }
}
