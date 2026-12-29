//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Devices.IEC.Lle;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The head and the disk under it: the disk turns on while the head moves, the head needs time to
    /// follow its coils, and it reaches further than the 35 tracks of a normal disk.
    /// </summary>
    [TestFixture]
    public sealed class Lle1541HeadTests
    {
        private const uint PortB = 0x1C00;
        private const uint DdrB = 0x1C02;
        private const byte MotorOn = 0x04;
        private const uint Pcr = 0x1C0C;
        private const byte PcrWrite = 0xCE;
        private const byte PcrRead = 0xEE;
        private const int HalfStepsOfTwoTracks = 4;

        /// <summary>
        /// The angle of the disk is the same after a step, also between tracks of different length (17 and
        /// 18 are in different speed zones).
        /// </summary>
        [Test]
        public void Step_KeepsTheAngleOfTheDisk()
        {
            GcrDisk disk = NewDisk();
            disk.SeekTrack(17);
            disk.CurrentTrackData.AdvanceBits(disk.CurrentTrackData.BitLength / 4);

            disk.StepHalfTracks(+2);

            Assert.That(disk.CurrentTrack, Is.EqualTo(18));
            Assert.That(disk.CurrentTrackData.HeadBitPosition, Is.EqualTo(disk.CurrentTrackData.BitLength / 4).Within(1));
        }

        /// <summary>
        /// A track of an image begins where the ROM's format command puts it (<see cref="GcrDisk.StartAngle"/>),
        /// so sector 0 of track 2 comes 164 degrees after that of track 1.
        /// </summary>
        [Test]
        public void TracksOfAnImage_BeginAtDifferentAngles()
        {
            GcrDisk disk = NewDisk();
            Assert.That(StartOf(disk.GetTrack(1)), Is.EqualTo(0));
            Assert.That(StartOf(disk.GetTrack(2)), Is.EqualTo(disk.GetTrack(2).ByteLength * 1640 / 3600));
            Assert.That(StartOf(disk.GetTrack(35)), Is.EqualTo(disk.GetTrack(35).ByteLength * GcrDisk.StartAngle(35) / 3600));
        }

        /// <summary>
        /// One turn takes 200,000 cycles whatever speed zone the drive has set, also over a track that was
        /// written at that zone (rpm3, right on a real drive, measures it on track 36).
        /// </summary>
        /// <param name="track">The track.</param>
        /// <param name="zone">The speed zone, not the usual one of the track.</param>
        [TestCase(1, 0)]
        [TestCase(36, 2)]
        public void OneTurn_TakesTheSameTimeInEveryZone(int track, int zone)
        {
            Lle1541Drive drive = NewDrive();
            drive.Disk!.SeekTrack(track);
            drive.Poke(PortB, (byte)(MotorOn | (zone << 5)));
            if (track == 36)
            {
                drive.Poke(Pcr, PcrWrite);
                RunCycles(drive, 1000);
                drive.Poke(Pcr, PcrRead);
            }
            RunCycles(drive, 1000);
            int before = drive.Disk.CurrentTrackData.HeadBitPosition;
            RunCycles(drive, GcrSpeedZone.RotationMicroseconds);

            Assert.That(drive.Disk.CurrentTrackData.HeadBitPosition, Is.EqualTo(before).Within(8));
        }

        /// <summary>The two heads of a 1571 are over the same angle.</summary>
        [Test]
        public void OtherSide_HasTheSameAngle()
        {
            GcrDisk disk = NewDisk();
            disk.CurrentTrackData.AdvanceBits(1000);

            disk.SelectSide(1);

            Assert.That(disk.CurrentTrackData.HeadBitPosition, Is.EqualTo(1000));
        }

        /// <summary>
        /// Four half steps move the head two tracks when each coil has power for 3 ms, and not at all when each
        /// has it for 0.5 ms and the round ends where it began (drive-emu-check, right on a real 1541).
        /// </summary>
        /// <param name="microseconds">Time for each half step.</param>
        /// <param name="tracks">Tracks moved.</param>
        [TestCase(3_000, 2)]
        [TestCase(500, 0)]
        public void Head_FollowsOnlyCoilsThatHaveTime(int microseconds, int tracks)
        {
            Lle1541Drive drive = NewDrive();
            int start = drive.Disk!.CurrentTrack;

            for (int step = 1; step <= HalfStepsOfTwoTracks; step++)
            {
                drive.Poke(PortB, (byte)(MotorOn | (step & 3)));
                RunCycles(drive, microseconds);
            }
            RunCycles(drive, 2 * GcrDriveMechanism.HeadMoveMicroseconds);

            Assert.That(drive.Disk.CurrentTrack - start, Is.EqualTo(tracks));
        }

        /// <summary>
        /// The head belongs to the drive, not to the disk: it moves in an empty drive too, and a disk that is
        /// put in finds the head where the last one left it.
        /// </summary>
        [Test]
        public void Head_StaysWhereItIs_WhenTheDiskIsChanged()
        {
            Lle1541Drive drive = NewDrive();
            Assert.That(drive.CurrentTrack, Is.EqualTo(18), "where the head is in a new drive");
            StepTwoTracksIn(drive);
            drive.MountDisk(null);
            drive.MountDisk(NewDisk());
            Assert.That(drive.CurrentTrack, Is.EqualTo(20), "another disk");

            drive.MountDisk(null);
            StepTwoTracksIn(drive);
            drive.MountDisk(NewDisk());
            Assert.That(drive.CurrentTrack, Is.EqualTo(22), "moved while the drive was empty");
        }

        /// <summary>
        /// On a disk with 35 tracks the head goes on to track 42, over an unformatted surface that can be
        /// written; the image has no place for it and stays as it was.
        /// </summary>
        [Test]
        public void Head_GoesPastTheLastTrackOfTheImage()
        {
            CbmDiskImage image = new CbmDiskImage(SyntheticD64.Build(out _, out _));
            byte[] before = image.CopyBytes();
            GcrDisk disk = GcrDisk.FromCbmImage(image);
            GcrImageWriteBack writeBack = new GcrImageWriteBack(disk, image);
            disk.SeekTrack(35);
            disk.StepHalfTracks(+2);
            Assert.That(disk.CurrentTrack, Is.EqualTo(36));

            for (int i = 0; i < 100; i++)
            {
                disk.CurrentTrackData.WriteBit(1);
            }
            Assert.That(disk.GetTrack(36).RawData[0], Is.EqualTo((byte)0xFF));
            writeBack.SaveAll();
            Assert.That(image.CopyBytes(), Is.EqualTo(before));

            disk.StepHalfTracks(+100);
            Assert.That(disk.CurrentTrack, Is.EqualTo(GcrDisk.LastHeadTrack));
            Assert.That(disk.TrackCount, Is.EqualTo(35));
        }

        // Where the sync mark before the header of sector 0 begins, in bytes.
        private static int StartOf(GcrTrack track)
        {
            for (int start = 0; start < track.ByteLength; start++)
            {
                if (IsSectorZeroAt(track, start)) return start;
            }
            return -1;
        }

        private static bool IsSectorZeroAt(GcrTrack track, int start)
        {
            byte[] group = new byte[5];
            for (int i = 0; i < GcrTrack.SyncBytes; i++)
            {
                if (track.RawData[(start + i) % track.ByteLength] != 0xFF) return false;
            }
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = track.RawData[(start + GcrTrack.SyncBytes + i) % track.ByteLength];
            }
            byte[] header = new byte[4];
            return GcrCodec.Decode4Bytes(group, header) && header[0] == 0x08 && header[2] == 0;
        }

        private static GcrDisk NewDisk() => GcrDisk.FromCbmImage(new CbmDiskImage(SyntheticD64.Build(out _, out _)));

        // A drive with a disk and the motor on, whose processor goes round in RAM.
        private static Lle1541Drive NewDrive()
        {
            Lle1541Drive drive = new Lle1541Drive(new byte[0x4000]);
            drive.Step();   // the reset
            drive.Poke(0x0300, 0x4C);   // JMP $0300
            drive.Poke(0x0301, 0x00);
            drive.Poke(0x0302, 0x03);
            drive.Cpu.Registers.State.PC = 0x0300;
            drive.Mechanism.Mount(NewDisk(), null);
            drive.Poke(DdrB, 0x6F);
            drive.Poke(PortB, MotorOn);
            RunCycles(drive, 2 * GcrDriveMechanism.HeadMoveMicroseconds);
            return drive;
        }

        // The coil pairs in turn, each with power for 3 ms; the round ends where it began.
        private static void StepTwoTracksIn(Lle1541Drive drive)
        {
            for (int step = 1; step <= HalfStepsOfTwoTracks; step++)
            {
                drive.Poke(PortB, (byte)(MotorOn | (step & 3)));
                RunCycles(drive, 3_000);
            }
        }

        private static void RunCycles(Lle1541Drive drive, int cycles)
        {
            for (int done = 0; done < cycles;)
            {
                done += drive.Step();
            }
        }
    }
}
