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

        /// <summary>
        /// Without timing, Write Sector also shows BUSY and asks for each byte of the sector, and ends with
        /// /INTRQ after the last.
        /// </summary>
        /// <remarks>
        /// The system of the Tiki-100 (TIKO 2.08r, at 0xF6AE) looks for DRQ before each byte it writes and for
        /// an error, but not for BUSY; with one request for the whole sector it waited for ever.
        /// </remarks>
        [Test]
        public void WriteSector_WithoutTiming_AsksForEveryByteAndEndsWithIntrq()
        {
            byte[] disk = new byte[DiskBytes];
            WD17XXFDC fdc = NewFdc(disk);
            fdc.TimingMode = FdcTimingMode.Instant;
            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(2, 2);
            fdc.Write(0, CmdWriteSector);
            for (int i = 0; i < SectorSize; i++)
            {
                Assert.That(fdc.Read(0) & (StatusBusy | StatusDrq), Is.EqualTo(StatusBusy | StatusDrq), $"before byte {i}");
                Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.False, $"/INTRQ before byte {i}");
                fdc.Write(3, (byte)(i * 7));
            }

            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.True, "/INTRQ after the last byte");
            Assert.That(irq.LastLevel(InterruptType.DataRequest), Is.False, "/DRQ after the last byte");
            Assert.That(fdc.Read(0), Is.EqualTo(0), "status after the last byte");
            for (int i = 0; i < SectorSize; i++)
            {
                Assert.That(disk[OffsetOf(0, 0, 2) + i], Is.EqualTo((byte)(i * 7)), $"byte {i} in the image");
            }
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

        /// <summary>
        /// A program that only wants to know whether a sector can be read (the format program of the
        /// Tiki-100) takes none of its bytes and waits for BUSY to go. "If the Computer has not read the
        /// previous contents of the DR before a new character is transferred that character is lost and
        /// the Lost Data Status bit is set. This sequence continues until the complete data field has been
        /// inputted" (FD179X data sheet, Read Sector, page 12).
        /// </summary>
        [Test]
        public void ReadSector_NoByteTaken_EndsWithLostData()
        {
            WD17XXFDC fdc = NewFdc(new byte[DiskBytes]);
            fdc.LosesBytesNotTaken = true;
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            SeekTo(h, 5);
            h.Fdc.Write(2, 1);
            h.ClearEdges();
            long startNs = h.NowNs;
            h.Fdc.Write(0, 0x88);

            Assert.That(WaitNotBusy(h, 1000), Is.True, "the command ends by itself");
            Assert.That(h.PeekStatus() & 0xFD, Is.EqualTo(0x04), "LOST DATA and no error");
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True, "/INTRQ at the end");
            long tookUs = (h.NowNs - startNs) / FloppyTiming.Microsecond;
            Assert.That(tookUs, Is.InRange(512 * 32, 562 * 32), "the bytes go by at the speed of the disk");
        }

        /// <summary>
        /// Tandy's DSKINI sends Read Address to see whether a disk turns in the drive, takes none of the six
        /// bytes and waits for BUSY to go. The chip looks once for each byte whether the last one was taken,
        /// and ends by itself (FD179X data sheet, pages 15 and 16, the flow of Read Address).
        /// </summary>
        [Test]
        public void ReadAddress_NoByteTaken_EndsWithLostData()
        {
            WD17XXFDC fdc = NewFdc(new byte[DiskBytes]);
            fdc.LosesBytesNotTaken = true;
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            SeekTo(h, 5);
            h.ClearEdges();
            h.Fdc.Write(0, 0xC0);

            Assert.That(WaitNotBusy(h, 1000), Is.True, "the command ends by itself");
            Assert.That(h.PeekStatus() & 0xFD, Is.EqualTo(0x04), "LOST DATA and no error");
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True, "/INTRQ at the end");

            byte[] id = new byte[6];
            Assert.That(ReadAddress(h, id), Is.EqualTo(6), "a program that takes them gets all six");
            Assert.That(id[0], Is.EqualTo(5));
            Assert.That(h.PeekStatus(), Is.Zero);
        }

        /// <summary>A program that takes each byte in time gets all of them, and no LOST DATA.</summary>
        [Test]
        public void ReadSector_BytesTakenInTime_LosesNone()
        {
            byte[] disk = new byte[DiskBytes];
            for (int i = 0; i < SectorSize; i++) disk[OffsetOf(5, 0, 1) + i] = (byte)(i * 3 + (i >> 8));
            WD17XXFDC fdc = NewFdc(disk);
            fdc.LosesBytesNotTaken = true;
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            SeekTo(h, 5);
            h.Fdc.Write(2, 1);
            h.Fdc.Write(0, 0x88);

            int got = 0;
            byte status;
            while (((status = h.Fdc.Read(0)) & StatusBusy) != 0)
            {
                if ((status & StatusDrq) != 0)
                {
                    h.AdvanceUs(24); // a slow program, but inside the 32 us
                    Assert.That(h.Fdc.Read(3), Is.EqualTo(disk[OffsetOf(5, 0, 1) + got]), $"byte {got}");
                    got++;
                }
                else
                {
                    h.AdvanceUs(4);
                }
            }
            Assert.That(got, Is.EqualTo(SectorSize));
            Assert.That(status, Is.Zero);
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

        /// <summary>
        /// In single density a mark is one byte, FEh or FBh, with no F5h before it, and a turn of the disk holds
        /// half as many bytes (FD179X data sheet, page 14, "Control bytes for initialization", and page 17, the
        /// single density track). The disk of the BBC's DFS is written so.
        /// </summary>
        [Test]
        public void WriteTrack_DecodedFormat_SingleDensity_StoresTheSectors()
        {
            const int sectorSize = 256;
            const int sectors = 10;
            byte[] disk = new byte[80 * sectors * sectorSize];
            Array.Fill(disk, (byte)0xAA);
            WD17XXFDC fdc = new WD17XXFDC(chip: FdcChipType.WD1770) { TimingMode = FdcTimingMode.Accurate, WriteTrackDecodesFormat = true };
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, disk, "dfs.ssd", false);
            fdc.SetReady(true);
            fdc.SetDoubleDensity(false);
            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            SeekTo(h, 5);

            List<byte> track = new List<byte>();
            Repeat(track, 0xFF, 16);
            for (byte sector = 0; sector < sectors; sector++)
            {
                Repeat(track, 0x00, 6);
                track.AddRange(new byte[] { 0xFE, 5, 0, sector, 1, 0xF7 });
                Repeat(track, 0xFF, 11);
                Repeat(track, 0x00, 6);
                track.Add(0xFB);
                Repeat(track, 0xE5, sectorSize);
                track.Add(0xF7);
                Repeat(track, 0xFF, 10);
            }
            Repeat(track, 0xFF, 1000);
            long startNs = h.NowNs;
            FeedTrack(h, track.ToArray());

            Assert.That((h.NowNs - startNs) / FloppyTiming.Millisecond, Is.InRange(195, 215), "one turn of the disk");
            Assert.That(fdc.LastFormatSectorsStored, Is.EqualTo(sectors));
            Assert.That(fdc.LastFormatSectorsDropped, Is.Zero);
            int trackAt = 5 * sectors * sectorSize;
            Assert.That(disk.AsSpan(trackAt, sectors * sectorSize).IndexOfAnyExcept((byte)0xE5), Is.EqualTo(-1));
            Assert.That(disk[trackAt - 1], Is.EqualTo(0xAA), "the track before is untouched");
            Assert.That(disk[trackAt + sectors * sectorSize], Is.EqualTo(0xAA), "the track after is untouched");
        }

        private static void Repeat(List<byte> bytes, byte value, int count)
        {
            for (int i = 0; i < count; i++) bytes.Add(value);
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
