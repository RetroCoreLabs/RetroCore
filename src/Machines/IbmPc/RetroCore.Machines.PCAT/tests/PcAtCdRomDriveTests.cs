//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The IDE CD-ROM drive on the PC/AT: the second IDE channel at ports 0x170-0x177 and
    /// 0x376 on IRQ 15, the <c>cdrom</c> machine option, and the <c>cdrom</c> storage slot.
    /// </summary>
    /// <remarks>
    /// Added 2026-11-10 so Windows 95 and OS/2 can be installed from their CDs. The drive is
    /// the master of the second channel, the place a CD-ROM drive usually had on a 486 board.
    /// It answers with the ATAPI signature 01h, 01h, 14h, EBh (ATA/ATAPI-4, T13/1153D revision
    /// 18, 9.1), which a BIOS and a DOS CD-ROM driver use to tell it from a hard disk.
    /// </remarks>
    [TestFixture]
    public class PcAtCdRomDriveTests
    {
        [Test]
        public void ByDefault_NoCdRomDriveIsFitted()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.That(machine.CdRomFitted, Is.False);
            Assert.That(machine.SecondaryIdeChannel.HasDevice(0), Is.False, "the second channel is empty");
        }

        [Test]
        public void CdRomOption_FitsTheDriveAsMasterOfTheSecondChannel_WithTheAtapiSignature()
        {
            PcAt486Machine machine = new PcAt486Machine();

            machine.ConfigureFromArgs(new[] { "--cdrom=true" });

            Assert.That(machine.CdRomFitted, Is.True);
            Assert.That(machine.SecondaryIdeChannel.HasDevice(0), Is.True);
            machine.Bus.WriteIO(0x176, 0xA0);   // select the master
            Assert.That(machine.Bus.ReadIO(0x172), Is.EqualTo((byte)0x01), "sector count");
            Assert.That(machine.Bus.ReadIO(0x173), Is.EqualTo((byte)0x01), "sector number");
            Assert.That(machine.Bus.ReadIO(0x174), Is.EqualTo((byte)0x14), "cylinder low");
            Assert.That(machine.Bus.ReadIO(0x175), Is.EqualTo((byte)0xEB), "cylinder high");
        }

        [Test]
        public void CdRomOption_False_TakesTheDriveOut()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });

            machine.ConfigureFromArgs(new[] { "--cdrom=false" });

            Assert.That(machine.CdRomFitted, Is.False);
            Assert.That(machine.SecondaryIdeChannel.HasDevice(0), Is.False);
        }

        [Test]
        public void CdRomOption_RejectsAValueThatIsNotTrueOrFalse()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--cdrom=maybe" }));
        }

        [Test]
        public void IsoImage_MountsAndEjectsThroughTheCdRomSlot()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            byte[] iso = new byte[16 * 2048];
            iso[5 * 2048] = 0x5A;

            bool mounted = machine.Mount("cdrom", 0, new MemoryStream(iso), "test.iso", true);

            Assert.That(mounted, Is.True);
            Assert.That(machine.IsMounted("cdrom", 0), Is.True);
            Assert.That(machine.CdRomDrive!.Medium!.BlockCount, Is.EqualTo(16u));
            Assert.That(machine.Unmount("cdrom", 0), Is.True);
            Assert.That(machine.IsMounted("cdrom", 0), Is.False);
        }

        [Test]
        public void IsoImage_WithNoDriveFitted_IsRefused()
        {
            PcAt486Machine machine = new PcAt486Machine();

            bool mounted = machine.Mount("cdrom", 0, new MemoryStream(new byte[2048]), "test.iso", true);

            Assert.That(mounted, Is.False, "there is no drive to put the disc in");
        }

        [Test]
        public void CdRomSlot_OffersIsoCueAndBin()
        {
            PcAt486Machine machine = new PcAt486Machine();
            string[]? extensions = null;
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Storage.StorageSlotDescriptor> slots = machine.GetStorageSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "cdrom")
                {
                    extensions = slots[i].FileExtensions;
                }
            }

            // .bin is offered (since 2026-11-21, plan item 6b) only so a BIN picked or dropped alone is
            // refused with a message naming its CUE sheet; it never mounts on its own.
            Assert.That(extensions, Is.EquivalentTo(new[] { ".iso", ".cue", ".bin" }), "the Media tab, a drop and retrocore-cli all read this list");
        }

        [Test]
        public void PcAt_MountCue_TheDriveSeesEveryTrack()
        {
            string folder = NewTempFolder();
            PcAt486Machine machine = new PcAt486Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--cdrom=true" });
                File.WriteAllBytes(Path.Combine(folder, "game (Track 1).bin"), new byte[20 * 2352]);
                File.WriteAllBytes(Path.Combine(folder, "game (Track 2).bin"), new byte[(150 + 30) * 2352]);
                string cue = Path.Combine(folder, "game.cue");
                File.WriteAllText(cue,
                    "FILE \"game (Track 1).bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n" +
                    "FILE \"game (Track 2).bin\" BINARY\n  TRACK 02 AUDIO\n    INDEX 00 00:00:00\n    INDEX 01 00:02:00\n");

                Assert.That(machine.MediaProblem("cdrom", 0, cue), Is.Null);
                Assert.That(machine.MountFile("cdrom", 0, cue, true), Is.True);

                Buses.ATA.ICdRomMedium disc = machine.CdRomDrive!.Medium!;
                Assert.That(disc.TrackCount, Is.EqualTo(2));
                Assert.That(disc.GetTrack(1).IsAudio, Is.True);
                Assert.That(disc.GetTrack(1).StartLba, Is.EqualTo(170u), "20 data blocks, then a 150-block pre-gap");
                Assert.That(disc.BlockCount, Is.EqualTo(200u));
                Assert.That(machine.Unmount("cdrom", 0), Is.True);
            }
            finally
            {
                machine.Unmount("cdrom", 0);
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void PcAt_LoneBinWithItsCueBeside_IsRefused_ToldToMountTheCue()
        {
            string folder = NewTempFolder();
            PcAt486Machine machine = new PcAt486Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--cdrom=true" });
                string bin = Path.Combine(folder, "GAME.BIN");
                File.WriteAllBytes(bin, new byte[16 * 2048]);
                File.WriteAllText(Path.Combine(folder, "GAME.CUE"), "FILE \"GAME.BIN\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");

                Assert.That(machine.MediaProblem("cdrom", 0, bin), Does.Contain("Mount GAME.CUE instead"), "the Media tab and retrocore-cli say which file to mount");
                Assert.That(machine.MountFile("cdrom", 0, bin, true), Is.False, "a BIN never goes into the drive alone");
                Assert.That(machine.IsMounted("cdrom", 0), Is.False);
            }
            finally
            {
                machine.Unmount("cdrom", 0);
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void PcAt_CueWhoseBinIsMissing_IsRefusedNamingTheFile()
        {
            string folder = NewTempFolder();
            try
            {
                PcAt486Machine machine = new PcAt486Machine();
                machine.ConfigureFromArgs(new[] { "--cdrom=true" });
                string cue = Path.Combine(folder, "game.cue");
                File.WriteAllText(cue, "FILE \"game.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n");

                Assert.That(machine.MediaProblem("cdrom", 0, cue), Does.Contain("game.bin"), "the Media tab says which file is missing");
                Assert.That(machine.MountFile("cdrom", 0, cue, true), Is.False);
                Assert.That(machine.IsMounted("cdrom", 0), Is.False);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Test]
        public void PcAt_CueFromAStream_IsRefused()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });

            bool mounted = machine.Mount("cdrom", 0, new MemoryStream(new byte[64]), "game.cue", true);

            Assert.That(mounted, Is.False, "a CUE sheet names files beside it, so it mounts from its path only");
        }

        /// <summary>
        /// A real mixed-mode game disc, Quake 1.06 (QUAKE106.CUE with one QUAKE106.BIN): one
        /// MODE1/2352 data track and ten audio tracks with FLAGS PRE. Track 2 has a PREGAP
        /// command (2 seconds that are not in the file); tracks 3-11 have INDEX 00 in the file.
        /// </summary>
        /// <remarks>
        /// The expected track positions are worked out here from the CUE text itself, with
        /// its own small reading of the INDEX lines: a file position plus every PREGAP before
        /// it is the disc position. The ISO 9660 primary volume descriptor is block 16 of the
        /// data track ("CD001" at byte 1, ECMA-119 8.4).
        /// </remarks>
        [Test]
        [Explicit("needs QUAKE106.CUE and QUAKE106.BIN in the PC/AT media folder's CD folder")]
        public void Quake106_RealMixedModeDisc_TracksMatchTheCueSheet()
        {
            string cue = Path.Combine(RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "CD", "QUAKE106.CUE");
            Assert.That(File.Exists(cue), Is.True, "The Quake 1.06 CUE sheet must be at " + cue + ", with QUAKE106.BIN beside it");

            // The oracle: INDEX 00 and INDEX 01 of each track as file positions, and the
            // PREGAP frames that come before each track's INDEX 01.
            string[] lines = File.ReadAllLines(cue);
            int[] index0 = new int[100];
            int[] index1 = new int[100];
            int[] pregap = new int[100];
            int tracks = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string[] word = lines[i].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (word.Length == 0) continue;
                if (word[0] == "TRACK") { tracks = int.Parse(word[1]); index0[tracks] = -1; }
                else if (word[0] == "PREGAP") pregap[tracks] = Frames(word[1]);
                else if (word[0] == "INDEX" && word[1] == "00") index0[tracks] = Frames(word[2]);
                else if (word[0] == "INDEX" && word[1] == "01") index1[tracks] = Frames(word[2]);
            }
            Assert.That(tracks, Is.EqualTo(11));

            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            try
            {
                Assert.That(machine.MountFile("cdrom", 0, cue, true), Is.True);
                Buses.ATA.ICdRomMedium disc = machine.CdRomDrive!.Medium!;
                Assert.That(disc.TrackCount, Is.EqualTo(11));

                int added = 0;
                for (int t = 1; t <= 11; t++)
                {
                    Buses.ATA.CdTrack track = disc.GetTrack(t - 1);
                    // A PREGAP command adds its frames to the disc before this track's INDEX 01;
                    // the pre-gap starts at INDEX 00 when there is one, else at the PREGAP.
                    added += pregap[t];
                    int start = added + index1[t];
                    int gapStart = index0[t] >= 0 ? added + index0[t] : start - pregap[t];
                    Assert.That(track.Number, Is.EqualTo(t));
                    Assert.That(track.StartLba, Is.EqualTo((uint)start), "track " + t + " INDEX 01");
                    Assert.That(track.PregapLba, Is.EqualTo((uint)(t == 1 ? 0 : gapStart)), "track " + t + " pre-gap");
                    Assert.That(track.IsAudio, Is.EqualTo(t > 1));
                    Assert.That(track.Control, Is.EqualTo((byte)(t == 1 ? 0x04 : 0x01)), "track " + t + " control: data, or audio with pre-emphasis");
                }
                Assert.That(disc.GetTrack(1).PregapLba, Is.EqualTo(disc.GetTrack(0).EndLba), "the PREGAP command starts where track 1 ends");
                Assert.That(disc.GetTrack(1).StartLba - disc.GetTrack(1).PregapLba, Is.EqualTo(150u), "PREGAP 00:02:00");
                long binSectors = new FileInfo(Path.Combine(Path.GetDirectoryName(cue)!, "QUAKE106.BIN")).Length / 2352;
                Assert.That(disc.BlockCount, Is.EqualTo((uint)(binSectors + 150)), "lead-out: every sector in the BIN plus the 2-second PREGAP");

                byte[] pvd = new byte[2048];
                disc.ReadBlock(16, pvd);
                Assert.That(System.Text.Encoding.ASCII.GetString(pvd, 1, 5), Is.EqualTo("CD001"), "the ISO 9660 volume descriptor");
                uint volumeBlocks = (uint)(pvd[80] | (pvd[81] << 8) | (pvd[82] << 16) | (pvd[83] << 24));
                Assert.That(volumeBlocks, Is.LessThanOrEqualTo(disc.GetTrack(0).EndLba), "the file system fits in the data track");
            }
            finally
            {
                machine.Unmount("cdrom", 0);
            }
        }

        [Test]
        public void TheDrivesInterrupt_IsIrq15()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--cdrom=true" });
            bool seen = false;
            machine.SecondaryIdeChannel.OnInterruptChange += asserted => seen |= asserted;

            // IDENTIFY PACKET DEVICE (A1h) raises the drive's interrupt once the data is ready.
            machine.Bus.WriteIO(0x176, 0xA0);
            machine.Bus.WriteIO(0x177, 0xA1);
            for (int i = 0; i < 64 && !seen; i++)
            {
                machine.SecondaryIdeChannel.Clock(new SchedulerTick(0, 0, 1));
            }

            Assert.That(seen, Is.True, "the channel raised its interrupt");
            // OCW3 with RR=1, RIS=0 (0x0A) makes the next read of the command port return the
            // interrupt request register (8259A data sheet, OCW3). IRQ 15 is input 7 of the
            // second controller at 0xA0.
            machine.Bus.WriteIO(0xA0, 0x0A);
            byte irr = machine.Bus.ReadIO(0xA0);
            Assert.That(irr & 0x80, Is.EqualTo(0x80), "IRQ 15 is requested at the second interrupt controller");
        }

        // mm:ss:ff of a CUE sheet as frames (75 a second).
        private static int Frames(string msf)
        {
            string[] part = msf.Split(':');
            return (((int.Parse(part[0]) * 60) + int.Parse(part[1])) * 75) + int.Parse(part[2]);
        }

        // A new folder of this test's own under the system temporary folder.
        private static string NewTempFolder()
        {
            string folder = Path.Combine(Path.GetTempPath(), "retrocore-pcat-cd-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
