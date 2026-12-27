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
    /// The real-ROM 1581 formatting a disk: the short form (<c>N0:NAME</c>, new directory
    /// only) and the full form (<c>N0:NAME,ID</c>, every track written with the WD1772's
    /// Write Track command and read back by the ROM).
    /// </summary>
    [TestFixture]
    [Category(Lle1581TestHost.SlowCategory)]
    public class Lle1581FormatTests
    {
        [Test]
        public void ShortFormat_NewWithoutId_GivesAnEmptyDirectoryAndKeepsTheId()
        {
            byte[] image = SyntheticD81.BuildEmpty("OLD NAME", "ID");
            D81DiskImage files = new D81DiskImage(image);
            Assert.That(files.WriteFile("OLDFILE", SyntheticD81.Pattern(1000, 9)), Is.True);

            Lle1581TestHost host = new Lle1581TestHost();
            host.Drive.MountBytes(image);
            host.WaitForIdle();
            host.SendCommand("N0:FRESH");
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
            Assert.That(host.Drive.SettleWrites(), Is.True);

            D81DiskImage after = new D81DiskImage(image);
            Assert.That(after.DiskName, Is.EqualTo("FRESH"));
            Assert.That(after.DiskId, Is.EqualTo("ID"));
            Assert.That(after.Directory().Count, Is.EqualTo(0));
            Assert.That(after.BlocksFree, Is.EqualTo(3160));
        }

        /// <summary>
        /// The full format of all 80 tracks, both sides. Takes about a minute and a half of
        /// drive time, so it is run by hand: <c>--filter FullyQualifiedName~FullFormat</c>.
        /// </summary>
        [Test]
        [Explicit("Formats all 160 track sides with the real ROM: about 100 s of drive time, minutes on the host.")]
        public void FullFormat_ByTheRom_GivesTheImageNewFormattedImageMakes()
        {
            // An image that is anything but a formatted disk. $A7 is not a byte the format
            // writes (the ROM fills new sectors with 0: formatd.src sets fillbyte to 0).
            byte[] image = new byte[D81PhysicalDisk.ImageBytes];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = 0xA7;
            }

            Lle1581TestHost host = new Lle1581TestHost();
            host.Drive.MountBytes(image);
            host.WaitForIdle();
            FormatWatch watch = new FormatWatch(host.Drive);
            // The drive is busy with the format until it takes the first byte of the
            // status read: over 100 s of drive time.
            host.BusyWaitSeconds = 600;
            host.SendCommand("N0:NEWDISK,XY");
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
            Assert.That(host.Drive.SettleWrites(), Is.True);
            watch.CloseLastCommand();

            // What the WD1772 was asked to do: one Write Track per track side, each of
            // which gave the image ten sectors.
            Assert.That(watch.WriteTracks, Is.EqualTo(160), "Write Track commands. " + watch.Problems);
            Assert.That(watch.SectorsStored, Is.EqualTo(1600), "sectors stored from the format streams. " + watch.Problems);
            Assert.That(watch.SectorsDropped, Is.EqualTo(0), "sectors the image could not hold. " + watch.Problems);

            // The image is what D81PhysicalDisk.NewFormattedImage makes (track 40 with
            // header, BAM and the first directory sector, every other byte 0), but for one
            // thing the ROM does: sectors 4-19 of track 40 keep what was on the disk before.
            // Measured here with ROM 318045-02. The routines, read in Commodore's DOS 1581
            // source (not traced in the running ROM):
            //  - Before the format the ROM has read the directory track, so its track cache
            //    holds side 0 of track 40 (cachetrk, cacheside) with the old bytes.
            //  - The "format disk" job (formatdk_ctl in mrout.src) leaves the cache alone:
            //    its line in ctl_cmd_info (mcntl.src) has neither the "cache op" nor the
            //    "check dirty flag" bit, and it ends through errr (msub.src) with result 1,
            //    which keeps cachetrk (errr forgets the cache only for a result of 2 or more).
            //  - "new" (newdsk.src, from n30) then writes the header, the two BAM sectors
            //    and the first directory sector as write-sector jobs. trk_in_mem (msub.src)
            //    finds track 40 side 0 in the cache and buffer_op (msub.src) copies each
            //    sector into the old cache copy and sets the dirty flag; nothing goes to
            //    the disk yet.
            //  - The old copy goes back to the disk in wrtold_ctl (mrout.src, "old track
            //    cache dump"), which writes every sector of the cached side. It is reached
            //    from start_ctl (mcntl.src) when the dirty flag is set, for the "dump track
            //    cache buffer" job that ieeedumptrk (idle.src) queues through dumptrk
            //    (burstc.src) once the serial bus has been quiet for 320 ms.
            // So sectors 0-3 are new and sectors 4-19 (the rest of side 0) are the bytes
            // read before the format; sectors 20-39 (side 1) are not in the cache and hold
            // the format's fill. On a disk that could not be read before the format the
            // cache is empty and this does not happen. Not checked against a real drive.
            byte[] expected = SyntheticD81.BuildEmpty("NEWDISK", "XY");
            for (int sector = 4; sector < 20; sector++)
            {
                int offset = D81PhysicalDisk.LogicalOffset(40, sector);
                for (int i = 0; i < 256; i++)
                {
                    expected[offset + i] = 0xA7;
                }
            }
            int blocksWrong = 0;
            System.Text.StringBuilder first = new System.Text.StringBuilder();
            for (int block = 0; block < image.Length / 256; block++)
            {
                for (int i = 0; i < 256; i++)
                {
                    int offset = block * 256 + i;
                    if (image[offset] != expected[offset])
                    {
                        blocksWrong++;
                        if (blocksWrong <= 8)
                        {
                            first.Append(" track ").Append(block / 40 + 1).Append(" sector ").Append(block % 40)
                                .Append(" byte $").Append(i.ToString("X2")).Append(": $").Append(image[offset].ToString("X2"))
                                .Append(" for $").Append(expected[offset].ToString("X2")).Append(';');
                        }
                        break;
                    }
                }
            }
            Assert.That(blocksWrong, Is.EqualTo(0), "blocks that differ from what is expected; the first ones:" + first);

            // The formatted disk works: the image code writes a file, the ROM loads it.
            byte[] data = SyntheticD81.Pattern(3000, 10);
            Assert.That(new D81DiskImage(image).WriteFile("AFTER", data), Is.True);
            host.Drive.MountBytes(image);
            Assert.That(host.Load("AFTER"), Is.EqualTo(data));
        }

        // Counts the WD1772's Write Track commands and what each one stored. The chip tells
        // of a command when it is written; what a Write Track stored is known when the next
        // command comes (or at the end, CloseLastCommand).
        private sealed class FormatWatch
        {
            private readonly Lle1581Drive _drive;
            private bool _lastWasWriteTrack;
            private int _lastCylinder;
            private int _lastSide;
            private readonly System.Text.StringBuilder _problems = new System.Text.StringBuilder();

            public FormatWatch(Lle1581Drive drive)
            {
                _drive = drive;
                drive.Fdc.OnCommandTrace += OnCommand;
            }

            public int WriteTracks { get; private set; }

            public int SectorsStored { get; private set; }

            public int SectorsDropped { get; private set; }

            public string Problems => _problems.Length == 0 ? "Every Write Track stored ten sectors." : "Write Tracks that did not store ten sectors:" + _problems;

            public void CloseLastCommand()
            {
                if (_lastWasWriteTrack)
                {
                    int stored = _drive.Fdc.LastFormatSectorsStored;
                    int dropped = _drive.Fdc.LastFormatSectorsDropped;
                    SectorsStored += stored;
                    SectorsDropped += dropped;
                    if (stored != 10 || dropped != 0)
                    {
                        _problems.Append(" cylinder ").Append(_lastCylinder).Append(" side ").Append(_lastSide)
                            .Append(": ").Append(stored).Append(" stored, ").Append(dropped).Append(" dropped;");
                    }
                }
                _lastWasWriteTrack = false;
            }

            private void OnCommand(byte command, byte track, byte sector, byte status)
            {
                CloseLastCommand();
                // $F0-$FF is Write Track (the ROM uses $FA).
                if ((command & 0xF0) == 0xF0)
                {
                    WriteTracks++;
                    _lastWasWriteTrack = true;
                    _lastCylinder = _drive.Fdc.HeadTrack;
                    _lastSide = _drive.SelectedSide;
                }
            }
        }
    }
}
