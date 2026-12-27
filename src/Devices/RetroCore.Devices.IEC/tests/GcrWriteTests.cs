//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The GCR disk mechanism without a drive ROM: speed zones, track lengths, the write head,
    /// decoding a track back to sectors, write protect, the disk-change pulse, the SO pin gate,
    /// and the second disk side.
    /// </summary>
    /// <remarks>
    /// The drive runs on its all-$00 placeholder ROM here (the CPU executes BRK forever), and the
    /// test plays the drive program itself by writing the VIA2 registers at $1C00. The same paths
    /// run under the real ROMs in <see cref="LleDriveWriteTests"/>.
    /// </remarks>
    [TestFixture]
    public class GcrWriteTests
    {
        // VIA2 registers.
        private const uint PortB = 0x1C00;
        private const uint PortA = 0x1C01;
        private const uint DdrA = 0x1C03;
        private const uint Pcr = 0x1C0C;

        private const byte MotorOn = 0x04;

        // PCR values the drive ROM uses (1541-II $F599-$F5D1): CB2 low = write, CB2 high = read;
        // bits 1-3 = 111 keeps CA2 high (byte-ready reaches the SO pin).
        private const byte PcrWrite = 0xCE;
        private const byte PcrRead = 0xEE;
        private const byte PcrReadSoOff = 0xEC;

        private string _tempDir = string.Empty;

        // Bytes the test "drive program" still has to write, fed on each byte-ready.
        private Lle1541Drive? _feedDrive;
        private byte[] _feed = Array.Empty<byte>();
        private int _feedIndex;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "retrocore-gcrwrite-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _feedDrive = null;
            _feedIndex = 0;
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempDir))
            {
                string[] files = Directory.GetFiles(_tempDir);
                for (int i = 0; i < files.Length; i++)
                {
                    File.SetAttributes(files[i], FileAttributes.Normal);
                }
                Directory.Delete(_tempDir, recursive: true);
            }
        }

        private static Lle1541Drive NewDrive(CbmDiskImage image)
        {
            Lle1541Drive drive = new Lle1541Drive((byte[]?)null);
            drive.MountD64(image);
            drive.Reset();   // power-on with the disk in: no disk-change pulse running
            return drive;
        }

        private static void StepCycles(LleGcrDriveBoard drive, long cycles)
        {
            long done = 0;
            while (done < cycles)
            {
                done += drive.Step();
            }
        }

        // ── Speed zones ──

        [TestCase(3, 7692)]
        [TestCase(2, 7142)]
        [TestCase(1, 6666)]
        [TestCase(0, 6250)]
        public void Zone_BitRate_GivesOneTurnIn200Milliseconds(int zone, int trackBytes)
        {
            Assert.That(GcrSpeedZone.TrackBytes(zone), Is.EqualTo(trackBytes));

            Lle1541Drive drive = NewDrive(new CbmDiskImage(SyntheticD64.Build(out _, out _)));
            drive.Poke(PortB, (byte)(MotorOn | (zone << 5)));
            Assert.That(drive.Mechanism.Zone, Is.EqualTo(zone));

            long before = drive.Mechanism.DiagBitsAdvanced;
            long cycles = 0;
            while (cycles < GcrSpeedZone.RotationMicroseconds)
            {
                cycles += drive.Step();
            }
            long bits = drive.Mechanism.DiagBitsAdvanced - before;

            // 4 / (16 - zone) bits pass per microsecond. The count is exact up to the one bit
            // cell that is still under way.
            long expected = cycles * 4 / (16 - zone);
            Assert.That(bits, Is.InRange(expected - 1, expected + 1));
            Assert.That(bits / 8, Is.InRange(trackBytes - 1, trackBytes + 1),
                "one turn of the disk passes one track length under the head");
        }

        [TestCase(1, 3)]
        [TestCase(17, 3)]
        [TestCase(18, 2)]
        [TestCase(24, 2)]
        [TestCase(25, 1)]
        [TestCase(30, 1)]
        [TestCase(31, 0)]
        [TestCase(35, 0)]
        public void Track_IsOneTurnLong_AtItsZone(int track, int zone)
        {
            Assert.That(GcrSpeedZone.OfTrack(track), Is.EqualTo(zone));
            GcrDisk disk = GcrDisk.FromCbmImage(new CbmDiskImage(SyntheticD64.Build(out _, out _)));
            Assert.That(disk.GetTrack(track).ByteLength, Is.EqualTo(GcrSpeedZone.TrackBytes(zone)));
        }

        // ── Decoding a track back to sectors ──

        [Test]
        public void Decoder_GivesBackEverySectorOfEveryTrack()
        {
            byte[] d64 = SyntheticD64.Build(out _, out _);
            CbmDiskImage image = new CbmDiskImage(d64);
            GcrDisk disk = GcrDisk.FromCbmImage(image);

            byte[] decoded = new byte[21 * 256];
            bool[] good = new bool[21];
            byte[] expected = new byte[256];
            for (int track = 1; track <= 35; track++)
            {
                int sectors = image.SectorsOnImageTrack(track);
                int count = GcrTrackDecoder.DecodeSectors(disk.GetTrack(track), track, sectors, decoded, good);
                Assert.That(count, Is.EqualTo(sectors), $"track {track}");
                for (int s = 0; s < sectors; s++)
                {
                    image.ReadRawSector(track, s, expected);
                    Assert.That(decoded.AsSpan(s * 256, 256).SequenceEqual(expected), Is.True, $"track {track} sector {s}");
                }
            }
        }

        [Test]
        public void Decoder_RejectsASectorWithABadChecksum_AndKeepsTheOthers()
        {
            CbmDiskImage image = new CbmDiskImage(SyntheticD64.Build(out _, out _));
            GcrDisk disk = GcrDisk.FromCbmImage(image);
            GcrTrack track = disk.GetTrack(1);

            // Flip one data bit of sector 0: 5 sync + 10 header + gap + 5 sync, then 20 bytes in.
            int bitInData = (GcrTrack.SyncBytes + 10 + GcrTrack.HeaderGap + GcrTrack.SyncBytes + 20) * 8;
            track.ResetHead();
            track.AdvanceBits(bitInData);
            int flipped = track.GetBit(bitInData) ^ 1;
            // WriteBit works at the head: the head stands on the bit to change.
            track.WriteBit(flipped);

            byte[] decoded = new byte[21 * 256];
            bool[] good = new bool[21];
            int count = GcrTrackDecoder.DecodeSectors(track, 1, 21, decoded, good);
            Assert.That(good[0], Is.False, "the damaged sector must not decode");
            Assert.That(count, Is.EqualTo(20), "the other 20 sectors still decode");
        }

        // ── The write head ──

        private void FeedNextByte(bool ready)
        {
            if (ready && _feedDrive != null && _feedIndex < _feed.Length)
            {
                _feedDrive.Poke(PortA, _feed[_feedIndex++]);
            }
        }

        // The frame of sector 0 of a track as it lies on the disk: sync, header, gap, sync, data.
        private static byte[] Sector0Frame(int track, byte[] data, byte id1, byte id2)
        {
            byte[] raw = new byte[21 * 256];
            Array.Copy(data, 0, raw, 0, 256);
            byte[] whole = GcrDisk.BuildTrack(track, 21, raw, id1, id2);
            byte[] frame = new byte[GcrTrack.SyncBytes + 10 + GcrTrack.HeaderGap + GcrTrack.SyncBytes + 325];
            Array.Copy(whole, 0, frame, 0, frame.Length);
            return frame;
        }

        [Test]
        public void WriteHead_PutsTheBytesFromPortAOnTheTrack_AndTheImageFileGetsTheSector()
        {
            string path = Path.Combine(_tempDir, "write.d64");
            byte[] d64 = SyntheticD64.Build(out byte id1, out byte id2);
            File.WriteAllBytes(path, d64);

            Lle1541Drive drive = NewDrive(new CbmDiskImage(File.ReadAllBytes(path), path));
            drive.Disk!.SeekTrack(1);

            byte[] newData = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                newData[i] = (byte)(0xC3 ^ i);
            }
            // The head stands at the start of the track, where sector 0 lies, so the new frame
            // of sector 0 goes over the old one (one byte later: the first byte border comes
            // eight bit cells after the switch to writing).
            byte[] frame = Sector0Frame(1, newData, id1, id2);
            // One more byte after the frame: the byte that is on the port when the head is
            // switched off is not written whole (it is the one after the last real byte).
            _feed = new byte[frame.Length + 1];
            Array.Copy(frame, _feed, frame.Length);
            _feed[frame.Length] = 0x55;

            _feedDrive = drive;
            drive.Mechanism.OnByteReadyLatchChanged += FeedNextByte;

            drive.Poke(PortB, MotorOn | (3 << 5));
            drive.Poke(DdrA, 0xFF);
            drive.Poke(PortA, 0x55);
            drive.Poke(Pcr, PcrWrite);
            Assert.That(drive.ReadMode, Is.False);

            long guard = 0;
            while (_feedIndex < _feed.Length && guard < 400_000)
            {
                guard += drive.Step();
            }
            Assert.That(_feedIndex, Is.EqualTo(_feed.Length), "the head asked for every byte");
            // The last byte fed is on the port now; the one before it has gone out completely
            // when the next byte-ready comes. Switch to reading there, like the ROM does.
            drive.Poke(Pcr, PcrRead);
            drive.Poke(DdrA, 0x00);
            Assert.That(drive.ReadMode, Is.True);

            byte[] sector = new byte[256];
            CbmDiskImage reopened = new CbmDiskImage(File.ReadAllBytes(path));
            reopened.ReadRawSector(1, 0, sector);
            Assert.That(sector, Is.EqualTo(newData), "the sector written by the head must be in the image FILE");
            Assert.That(drive.Mechanism.WriteBack!.SectorsWritten, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void WriteHead_LeavesAWriteProtectedDiskAlone()
        {
            byte[] d64 = SyntheticD64.Build(out _, out _);
            CbmDiskImage image = new CbmDiskImage(d64);
            image.WriteProtected = true;
            Lle1541Drive drive = NewDrive(image);
            drive.Disk!.SeekTrack(1);
            byte[] before = drive.Disk.GetTrack(1).RawData.ToArray();

            drive.Poke(PortB, MotorOn | (3 << 5));
            drive.Poke(DdrA, 0xFF);
            drive.Poke(PortA, 0x00);
            drive.Poke(Pcr, PcrWrite);
            StepCycles(drive, 50_000);
            drive.Poke(Pcr, PcrRead);

            Assert.That(drive.Disk.GetTrack(1).RawData.ToArray(), Is.EqualTo(before), "no bit of a protected disk may change");
            Assert.That(drive.Disk.GetTrack(1).IsDirty, Is.False);
        }

        // ── Write-protect sensor (VIA2 port B bit 4, 0 = protected) ──

        [Test]
        public void WriteProtectSense_Is0ForAProtectedDisk_And1ForAWritableOne()
        {
            CbmDiskImage writable = new CbmDiskImage(SyntheticD64.Build(out _, out _));
            Lle1541Drive drive = NewDrive(writable);
            StepCycles(drive, 100);
            Assert.That(drive.Peek(PortB) & 0x10, Is.EqualTo(0x10), "writable disk: sensor reads 1");

            CbmDiskImage locked = new CbmDiskImage(SyntheticD64.Build(out _, out _));
            locked.WriteProtected = true;
            drive = NewDrive(locked);
            StepCycles(drive, 100);
            Assert.That(drive.Peek(PortB) & 0x10, Is.EqualTo(0x00), "protected disk: sensor reads 0");
        }

        [Test]
        public void SwappingTheDisk_ShowsOnTheWriteProtectSensor()
        {
            Lle1541Drive drive = NewDrive(new CbmDiskImage(SyntheticD64.Build(out _, out _)));
            StepCycles(drive, 100);
            Assert.That(drive.Peek(PortB) & 0x10, Is.EqualTo(0x10));

            // A new writable disk: the sensor must go to 0 for a while and come back to 1, or the
            // ROM (which polls it every 15 ms, $F9A2) would not know the disk was swapped.
            drive.MountD64(new CbmDiskImage(SyntheticD64.Build(out _, out _)));
            StepCycles(drive, 100);
            Assert.That(drive.Peek(PortB) & 0x10, Is.EqualTo(0x00), "the disk edge passes the sensor");
            StepCycles(drive, GcrDriveMechanism.DiskChangeMicroseconds);
            Assert.That(drive.Peek(PortB) & 0x10, Is.EqualTo(0x10), "then the resting level of a writable disk");
        }

        // ── SO pin gate (VIA2 CA2) ──

        [Test]
        public void ByteReady_ReachesTheSoPin_OnlyWhileCa2IsHigh()
        {
            Lle1541Drive drive = NewDrive(new CbmDiskImage(SyntheticD64.Build(out _, out _)));
            drive.Poke(PortB, MotorOn | (2 << 5));

            drive.Poke(Pcr, PcrReadSoOff);
            Assert.That(drive.Mechanism.SoEnabled, Is.False);
            drive.Cpu.Registers.State.V = false;
            StepCycles(drive, 5_000);
            Assert.That(drive.Cpu.Registers.State.V, Is.False, "CA2 low: the disk must not touch the V flag");

            drive.Poke(Pcr, PcrRead);
            Assert.That(drive.Mechanism.SoEnabled, Is.True);
            StepCycles(drive, 5_000);
            Assert.That(drive.Cpu.Registers.State.V, Is.True, "CA2 high: byte-ready sets the V flag");
        }

        // ── Second side (1571) ──

        [Test]
        public void DoubleSidedImage_HasTracks36To70_OnSide1()
        {
            byte[] d71 = new byte[349696];
            // Mark every sector with its image track so the side can be told.
            CbmDiskImage layout = new CbmDiskImage(d71);
            int off = 0;
            for (int t = 1; t <= 70; t++)
            {
                int sectors = layout.SectorsOnImageTrack(t);
                for (int s = 0; s < sectors; s++)
                {
                    d71[off] = (byte)t;
                    d71[off + 1] = (byte)s;
                    off += 256;
                }
            }
            CbmDiskImage image = new CbmDiskImage(d71);
            GcrDisk disk = GcrDisk.FromCbmImage(image);
            Assert.That(disk.IsDoubleSided, Is.True);
            Assert.That(disk.TrackCount, Is.EqualTo(35));

            byte[] decoded = new byte[21 * 256];
            bool[] good = new bool[21];
            // Side 1, head position 3 = image track 38: its headers carry 38.
            int count = GcrTrackDecoder.DecodeSectors(disk.GetTrack(1, 3), 38, 21, decoded, good);
            Assert.That(count, Is.EqualTo(21));
            Assert.That(decoded[0], Is.EqualTo((byte)38));
            Assert.That(GcrTrackDecoder.DecodeSectors(disk.GetTrack(1, 3), 3, 21, decoded, good), Is.EqualTo(0),
                "the headers on side 1 do not carry the head position");
        }

        [Test]
        public void SingleSidedImage_HasAnEmptySecondSide()
        {
            GcrDisk disk = GcrDisk.FromCbmImage(new CbmDiskImage(SyntheticD64.Build(out _, out _)));
            Assert.That(disk.IsDoubleSided, Is.False);
            disk.SeekTrack(1);
            disk.SelectSide(1);
            GcrTrack track = disk.CurrentTrackData;
            Assert.That(track.ByteLength, Is.EqualTo(7692));
            Assert.That(track.SeekPastNextSync(), Is.EqualTo(-1), "no sync mark on a side that was never formatted");
        }

        [Test]
        public void FortyTrackImage_BecomesFortyGcrTracks_TheLastFiveInZone0()
        {
            // 40 tracks: 683 sectors of tracks 1-35 plus 5 tracks of 17 = 768 sectors.
            byte[] d64 = new byte[196608];
            for (int i = 0; i < 256; i++)
            {
                d64[196608 - 256 + i] = (byte)i;   // the last sector of the file: track 40 sector 16
            }
            GcrDisk disk = GcrDisk.FromCbmImage(new CbmDiskImage(d64));
            Assert.That(disk.TrackCount, Is.EqualTo(40));
            Assert.That(disk.GetTrack(40).ByteLength, Is.EqualTo(6250));

            byte[] sectors = new byte[17 * 256];
            bool[] good = new bool[17];
            Assert.That(GcrTrackDecoder.DecodeSectors(disk.GetTrack(40), 40, 17, sectors, good), Is.EqualTo(17));
            Assert.That(sectors[16 * 256 + 255], Is.EqualTo((byte)255), "track 40 sector 16 holds the last 256 bytes of the file");
        }
    }
}
