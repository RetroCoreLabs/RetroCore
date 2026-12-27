//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.Testing;
using NUnit.Framework;
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// What a host needs from the WD1772 when it works the chip by polling the status
    /// register and never looks at /INTRQ, the way the Commodore 1581 drive ROM does.
    /// </summary>
    /// <remarks>
    /// The 1581 ROM (318045-02, Commodore source files <c>msub.src</c> and <c>mrout.src</c>)
    /// writes a command, waits for BUSY (status bit 0) to read 1, moves data while BUSY is 1
    /// and DRQ (bit 1) asks for it, and takes BUSY reading 0 as "command over". So every
    /// command has to show BUSY at least once, also one that is refused, and Write Track has
    /// to hold BUSY for one turn of the disk and then end by itself.
    /// The disk is 80 tracks, 2 sides, 10 sectors of 512 bytes, sector numbers 1-10: the
    /// 819200-byte layout <see cref="FloppyDisk.AutoidentifyConfig"/> knows by size.
    /// </remarks>
    [TestFixture]
    public class WD17XXPolledHostTests
    {
        private const int Tracks = 80;
        private const int SectorsPerSide = 10;
        private const int SectorSize = 512;
        private const int DiskBytes = Tracks * 2 * SectorsPerSide * SectorSize;

        private const byte StatusBusy = 0x01;
        private const byte StatusDrq = 0x02;
        private const byte StatusWriteProtect = 0x40;

        // The command bytes the 1581 ROM uses (mrout.src, reset_ctl).
        private const byte CmdSeek = 0x18;
        private const byte CmdStepIn = 0x48;
        private const byte CmdWriteSector = 0xAA;
        private const byte CmdReadAddress = 0xC8;
        private const byte CmdWriteTrack = 0xFA;

        private static WD17XXFDC NewFdc(byte[]? disk, bool writeProtected = false)
        {
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "WD1772", FdcChipType.WD1772);
            fdc.TimingMode = FdcTimingMode.Accurate;
            fdc.Reset();
            if (disk != null)
            {
                FloppyTestHarness.WireInMemory(fdc, disk, "disk.d81", writeProtected);
            }
            return fdc;
        }

        // Byte position in the image of a sector: track, then side, then sector (from 1).
        private static int OffsetOf(int track, int side, int sector)
        {
            return ((track * 2 + side) * SectorsPerSide + (sector - 1)) * SectorSize;
        }

        // Runs time forward until BUSY reads 0, at most the given number of milliseconds.
        private static bool WaitNotBusy(FloppyTimingHarness h, int maxMs)
        {
            for (int us = 0; us < maxMs * 1000; us += 16)
            {
                if ((h.PeekStatus() & StatusBusy) == 0)
                {
                    return true;
                }
                h.AdvanceUs(16);
            }
            return (h.PeekStatus() & StatusBusy) == 0;
        }

        private static void SeekTo(FloppyTimingHarness h, int track)
        {
            h.Fdc.Write(3, (byte)track);
            h.Fdc.Write(0, CmdSeek);
            Assert.That(WaitNotBusy(h, 2000), Is.True, "the seek must end");
        }

        // One Read Address the way the ROM does it: up to six bytes while BUSY and DRQ.
        private static int ReadAddress(FloppyTimingHarness h, byte[] id)
        {
            h.Fdc.Write(0, CmdReadAddress);
            int got = 0;
            for (int guard = 0; guard < 20000 && got < 6; guard++)
            {
                byte status = h.Fdc.Read(0);
                if ((status & StatusBusy) == 0)
                {
                    break;
                }
                if ((status & StatusDrq) != 0)
                {
                    id[got++] = h.Fdc.Read(3);
                }
                else
                {
                    h.AdvanceUs(16);
                }
            }
            WaitNotBusy(h, 2000);
            return got;
        }

        [Test]
        public void ReadAddress_AgainOnAHighTrack_StillAnswers()
        {
            // Read Address copies the track number of the ID field into the sector register
            // (WD177x data sheet). On track 39 the sector register then holds 39, and the next
            // Read Address must not be refused for a sector number the disk does not have:
            // Read Address does not use the sector register at all. The 1581 ROM reads up to
            // 60 ID fields in a row (mrout.src, seekphd_ctl).
            FloppyTimingHarness h = new FloppyTimingHarness(NewFdc(new byte[DiskBytes]));
            SeekTo(h, 39);

            byte[] id = new byte[6];
            Assert.That(ReadAddress(h, id), Is.EqualTo(6), "first Read Address gives 6 bytes");
            Assert.That(id[0], Is.EqualTo(39), "track of the first ID field");
            Assert.That(h.Fdc.Read(2), Is.EqualTo(39), "sector register holds the ID track");

            byte firstSector = id[2];
            Assert.That(ReadAddress(h, id), Is.EqualTo(6), "second Read Address gives 6 bytes too");
            Assert.That(id[0], Is.EqualTo(39), "track of the second ID field");
            Assert.That(id[2], Is.Not.EqualTo(firstSector), "the next ID field on the track");
            Assert.That(id[3], Is.EqualTo(2), "size code of a 512-byte sector");
            Assert.That(h.PeekStatus() & 0x18, Is.EqualTo(0), "no CRC error, no record not found");
        }

        [Test]
        public void StepIn_NoDiskInADriveThatIsThere_ShowsBusyAndEnds()
        {
            // The 1581 ROM steps in and out to clear the drive's disk change line, also when
            // no disk is in (msub.src, wait_mtr), and waits for BUSY to read 1 after each
            // command. The stepper works without a disk.
            WD17XXFDC fdc = NewFdc(null);
            fdc.SetAllowEmptyDrivePresent(true);
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);

            fdc.Write(0, CmdStepIn | 0x01);

            Assert.That(h.PeekStatus() & StatusBusy, Is.EqualTo(StatusBusy), "BUSY right after the command");
            Assert.That(WaitNotBusy(h, 100), Is.True, "the step must end");
            Assert.That(h.PeekStatus() & 0x10, Is.EqualTo(0), "no seek error");
        }

        [Test]
        public void WriteSector_WriteProtected_ShowsBusyThenWriteProtect()
        {
            byte[] disk = new byte[DiskBytes];
            WD17XXFDC fdc = NewFdc(disk);
            fdc.SetWriteProtect(true);
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);

            fdc.Write(2, 1);
            fdc.Write(0, CmdWriteSector);

            Assert.That(h.PeekStatus() & StatusBusy, Is.EqualTo(StatusBusy), "BUSY right after the command");
            Assert.That(WaitNotBusy(h, 100), Is.True, "the refused write must end");
            Assert.That(h.PeekStatus() & StatusWriteProtect, Is.EqualTo(StatusWriteProtect), "write protect status");
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True, "/INTRQ at the end of the refused command");
        }

        // Feeds one Write Track the way the 1581 ROM does (mrout.src, fmtrk): a byte each
        // time DRQ asks, 0x4E filler after the last sector until BUSY reads 0.
        private static int FeedTrack(FloppyTimingHarness h, byte[] stream)
        {
            h.Fdc.Write(0, CmdWriteTrack);
            Assert.That(h.PeekStatus() & StatusBusy, Is.EqualTo(StatusBusy), "BUSY right after Write Track");
            int fed = 0;
            for (int guard = 0; guard < 2_000_000; guard++)
            {
                byte status = h.Fdc.Read(0);
                if ((status & StatusBusy) == 0)
                {
                    return fed;
                }
                if ((status & StatusDrq) != 0)
                {
                    h.Fdc.Write(3, fed < stream.Length ? stream[fed] : (byte)0x4E);
                    fed++;
                }
                else
                {
                    h.AdvanceUs(4);
                }
            }
            Assert.Fail("Write Track never ended");
            return fed;
        }

        // The byte stream of the ROM's format routine for one side of one track.
        private static byte[] RomFormatStream(int track, int side, int firstSector, int sectors, int sizeCode, byte fill)
        {
            System.IO.MemoryStream s = new System.IO.MemoryStream();
            Repeat(s, 0x4E, 32);
            for (int i = 0; i < sectors; i++)
            {
                Repeat(s, 0x00, 12);
                Repeat(s, 0xF5, 3);
                s.WriteByte(0xFE);
                s.WriteByte((byte)track);
                s.WriteByte((byte)side);
                s.WriteByte((byte)(firstSector + i));
                s.WriteByte((byte)sizeCode);
                s.WriteByte(0xF7);
                Repeat(s, 0x4E, 22);
                Repeat(s, 0x00, 12);
                Repeat(s, 0xF5, 3);
                s.WriteByte(0xFB);
                Repeat(s, fill, 128 << sizeCode);
                s.WriteByte(0xF7);
                Repeat(s, 0x4E, 35);
            }
            return s.ToArray();
        }

        private static void Repeat(System.IO.MemoryStream s, byte value, int count)
        {
            for (int i = 0; i < count; i++)
            {
                s.WriteByte(value);
            }
        }

        [Test]
        public void WriteTrack_DecodedFormat_StoresTheTenSectorsOnTheSelectedSide()
        {
            byte[] disk = new byte[DiskBytes];
            for (int i = 0; i < disk.Length; i++)
            {
                disk[i] = 0xAA;
            }
            WD17XXFDC fdc = NewFdc(disk);
            fdc.WriteTrackDecodesFormat = true;
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            SeekTo(h, 5);
            fdc.SetSide(1);
            h.ClearEdges();

            long startNs = h.NowNs;
            int fed = FeedTrack(h, RomFormatStream(5, 1, 1, 10, 2, 0x00));

            // One turn of a 300 RPM disk is 200 ms; the chip writes from index to index.
            long tookMs = (h.NowNs - startNs) / FloppyTiming.Millisecond;
            Assert.That(tookMs, Is.InRange(195, 215), "Write Track lasts one turn of the disk");
            Assert.That(fed, Is.GreaterThan(6100), "the whole stream was asked for");
            Assert.That(fdc.LastFormatSectorsStored, Is.EqualTo(10));
            Assert.That(fdc.LastFormatSectorsDropped, Is.EqualTo(0));
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True, "/INTRQ at the end");
            Assert.That(h.PeekStatus() & 0x5C, Is.EqualTo(0), "no error bits");

            for (int sector = 1; sector <= 10; sector++)
            {
                int offset = OffsetOf(5, 1, sector);
                Assert.That(disk[offset], Is.EqualTo(0x00), $"sector {sector} first byte");
                Assert.That(disk[offset + SectorSize - 1], Is.EqualTo(0x00), $"sector {sector} last byte");
            }
            Assert.That(disk[OffsetOf(5, 0, 10) + SectorSize - 1], Is.EqualTo(0xAA), "side 0 of the track is untouched");
            Assert.That(disk[OffsetOf(6, 0, 1)], Is.EqualTo(0xAA), "the next track is untouched");
        }

        [Test]
        public void WriteTrack_DecodedFormat_DropsSectorsTheImageCannotHold()
        {
            // A sector image holds only what its fixed layout has room for: sector numbers
            // 1-10 of 512 bytes with the track number of the track under the head.
            byte[] disk = new byte[DiskBytes];
            for (int i = 0; i < disk.Length; i++)
            {
                disk[i] = 0xAA;
            }
            WD17XXFDC fdc = NewFdc(disk);
            fdc.WriteTrackDecodesFormat = true;
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            SeekTo(h, 2);
            fdc.SetSide(0);

            // Sectors 9, 10, 11, 12: two fit, two do not.
            FeedTrack(h, RomFormatStream(2, 0, 9, 4, 2, 0x11));
            Assert.That(fdc.LastFormatSectorsStored, Is.EqualTo(2));
            Assert.That(fdc.LastFormatSectorsDropped, Is.EqualTo(2));
            Assert.That(disk[OffsetOf(2, 0, 9)], Is.EqualTo(0x11));
            Assert.That(disk[OffsetOf(2, 0, 10)], Is.EqualTo(0x11));
            Assert.That(disk[OffsetOf(2, 0, 8)], Is.EqualTo(0xAA), "a sector the stream did not name keeps its bytes");

            // 256-byte sectors (size code 1) do not fit a 512-byte layout.
            FeedTrack(h, RomFormatStream(2, 0, 1, 10, 1, 0x22));
            Assert.That(fdc.LastFormatSectorsStored, Is.EqualTo(0));
            Assert.That(fdc.LastFormatSectorsDropped, Is.EqualTo(10));

            // An ID field that names another track than the one under the head.
            FeedTrack(h, RomFormatStream(7, 0, 1, 10, 2, 0x33));
            Assert.That(fdc.LastFormatSectorsStored, Is.EqualTo(0));
            Assert.That(fdc.LastFormatSectorsDropped, Is.EqualTo(10));
            Assert.That(disk[OffsetOf(2, 0, 1)], Is.EqualTo(0xAA));
        }

        [Test]
        public void WriteTrack_DecodedFormat_WriteProtected_ShowsBusyThenWriteProtect()
        {
            byte[] disk = new byte[DiskBytes];
            WD17XXFDC fdc = NewFdc(disk);
            fdc.WriteTrackDecodesFormat = true;
            fdc.SetWriteProtect(true);
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);

            fdc.Write(0, CmdWriteTrack);

            Assert.That(h.PeekStatus() & StatusBusy, Is.EqualTo(StatusBusy), "BUSY right after the command");
            Assert.That(WaitNotBusy(h, 100), Is.True);
            Assert.That(h.PeekStatus() & StatusWriteProtect, Is.EqualTo(StatusWriteProtect));
        }

        /// <summary>
        /// A host that polls reads the status register many thousand times a second, so with the log off
        /// an access must not cost a text for the log.
        /// </summary>
        [Test]
        public void RegisterAccess_LogOff_BuildsNoText()
        {
            WD17XXFDC fdc = NewFdc(null);
            Assert.That(LogTextCheck.BytesWithLogOff(() => UseRegisters(fdc)), Is.Zero);
        }

        /// <summary>With the log on, every access is still written, in the same words.</summary>
        [Test]
        public void RegisterAccess_LogOn_WritesTheAccess()
        {
            WD17XXFDC fdc = NewFdc(null);
            string[] expected =
            {
                "WD1772: Write TrackRegister 12",
                "WD1772: Read TrackRegister = 12",
                "WD1772: Read StatusCommandRegister = 20",
            };
            Assert.That(LogTextCheck.LinesWithLogOn(() => UseRegisters(fdc)), Is.EqualTo(expected));
        }

        // One write and one read of the track register, and a look at the status register.
        private static void UseRegisters(WD17XXFDC fdc)
        {
            fdc.Write(1, 0x12);
            fdc.Read(1);
            fdc.Read(0);
        }
    }
}
