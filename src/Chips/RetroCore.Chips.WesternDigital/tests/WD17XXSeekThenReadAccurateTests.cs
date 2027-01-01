//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Reproduces the NitrOS-9 / DragonDOS boot stall at the chip level: a Read
    /// Sector issued immediately after a MULTI-STEP Type I seek, in
    /// <see cref="FdcTimingMode.Accurate"/> mode, driven exactly the way
    /// <c>boot_d64</c> drives the WD2797 — seek to the track, then consume the
    /// sector byte-by-byte off the per-byte /DRQ cadence, expecting a single
    /// command-complete /INTRQ to terminate the transfer.
    ///
    /// What the chip does (FD179X data sheet, pages 3, 11 and 12): a Read Sector raises /DRQ once per
    /// data byte and raises /INTRQ exactly once, at end-of-sector, with BUSY
    /// cleared and no LOST_DATA (bit 2) — regardless of whether a seek preceded
    /// it. On the live Dragon 64 the FIRST cross-track read (LSN 83 = track 4,
    /// after a track-0→4 seek) never terminates / retries forever, while track-0
    /// reads work. These tests pin that exact difference.
    /// </summary>
    [TestFixture]
    public class WD17XXSeekThenReadAccurateTests
    {
        // Dragon DragonDOS geometry: 40 tracks × 1 side × 18 sectors × 256 bytes.
        private const int Tracks = 40;
        private const int Sectors = 18;
        private const int SecSize = 256;

        /// <summary>Build a Dragon-geometry image where each sector's first 4 bytes encode its LSN/track/sector, so a read can be verified to return the RIGHT sector after a seek.</summary>
        private static byte[] MakeDragonDisk()
        {
            byte[] d = new byte[Tracks * Sectors * SecSize];
            for (int lsn = 0; lsn < Tracks * Sectors; lsn++)
            {
                int off = lsn * SecSize;
                int track = lsn / Sectors;
                int sector = (lsn % Sectors) + 1;        // sectors are 1-based on the WD
                d[off + 0] = (byte)(lsn >> 8);
                d[off + 1] = (byte)lsn;
                d[off + 2] = (byte)track;
                d[off + 3] = (byte)sector;
                d[off + 255] = 0xED;                      // last-byte sentinel
            }
            return d;
        }

        private static WD17XXFDC NewDragonFdc(byte[] disk)
        {
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "WD2797", FdcChipType.WD2797);
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, disk, "boot.dsk", writeProtected: true);
            return fdc;
        }

        /// <summary>
        /// Drain a Read Sector the way boot_d64's SYNC loop does: advance one
        /// byte-time (fires the scheduled /DRQ or the completion /INTRQ), read the
        /// data register whenever /DRQ is asserted, and stop when /INTRQ fires.
        /// Returns the bytes read; <paramref name="terminated"/> reports whether a
        /// completion /INTRQ ever arrived within <paramref name="cap"/> bytes.
        /// </summary>
        private static List<byte> DrainRead(FloppyTimingHarness h, out bool terminated, int cap = 4096)
        {
            long byteNs = FloppyTiming.ByteTransferNs(doubleDensity: true);
            List<byte> bytes = new List<byte>(SecSize);
            terminated = false;
            for (int i = 0; i < cap; i++)
            {
                h.AdvanceNs(byteNs);
                if (h.SawAssert(InterruptType.Interrupt)) { terminated = true; break; }
                if (h.LastLevel(InterruptType.DataRequest) == true)
                    bytes.Add(h.Fdc.Read(3));   // read DATA register: delivers byte, clears /DRQ, schedules next
            }
            return bytes;
        }

        [Test]
        public void Track0Read_NoSeek_TerminatesAfterOneSector()
        {
            // Control: a read with no preceding multi-step seek (the case that
            // works on the live Dragon). LSN 0 = track 0, sector 1.
            byte[] disk = MakeDragonDisk();
            WD17XXFDC fdc = NewDragonFdc(disk);
            fdc.TimingMode = FdcTimingMode.Accurate;

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            fdc.Write(2, 1);            // sector register = 1
            h.ClearEdges();
            fdc.Write(0, 0x80);         // Read Sector

            List<byte> got = DrainRead(h, out bool terminated);

            Assert.That(terminated, Is.True, "track-0 read must terminate with a completion /INTRQ.");
            Assert.That(got.Count, Is.EqualTo(SecSize), "must deliver exactly one 256-byte sector.");
            Assert.That(got[0], Is.EqualTo(0), "LSN0 byte0");
            Assert.That(got[1], Is.EqualTo(0), "LSN0 byte1");
            Assert.That(got[2], Is.EqualTo(0), "track 0");
            Assert.That(got[3], Is.EqualTo(1), "sector 1");
            Assert.That((fdc.PeekPort(0) & 0x04), Is.EqualTo(0), "no LOST_DATA after a clean read.");
        }

        [Test]
        public void MultiStepSeekThenRead_TerminatesAfterOneSector()
        {
            // The failing case: seek track 0 -> 4 (4 steps) in Accurate mode, then
            // read LSN 83 = track 4, sector 12 — the first OS9Boot sector.
            byte[] disk = MakeDragonDisk();
            WD17XXFDC fdc = NewDragonFdc(disk);
            fdc.TimingMode = FdcTimingMode.Accurate;

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);

            // Seek to track 4: target track in the data register, then Seek (rate 3,
            // like boot_d64's SeekCmnd+3). Advance until the Type I completion clears BUSY.
            fdc.Write(3, 4);            // DATA register = target track 4
            fdc.Write(0, 0x13);         // Seek, rate 3
            long stepNs = FloppyTiming.StepRateNs(FdcChipType.WD2797, 3);
            for (int i = 0; i < 10 && (fdc.PeekPort(0) & 0x01) != 0; i++)
                h.AdvanceNs(stepNs);
            Assert.That((fdc.PeekPort(0) & 0x01), Is.EqualTo(0), "seek to track 4 must complete (BUSY clear).");
            Assert.That(fdc.Read(1), Is.EqualTo((byte)4), "track register must read 4 after the seek.");

            // Now read track 4, sector 12.
            fdc.Write(2, 12);           // sector register = 12
            h.ClearEdges();
            fdc.Write(0, 0x80);         // Read Sector

            List<byte> got = DrainRead(h, out bool terminated);

            Assert.That(terminated, Is.True,
                "read AFTER a multi-step seek must terminate with a completion /INTRQ (the live boot hangs here).");
            Assert.That(got.Count, Is.EqualTo(SecSize),
                "must deliver exactly one 256-byte sector, not run away.");
            Assert.That(got[2], Is.EqualTo(4), "must return TRACK 4 data.");
            Assert.That(got[3], Is.EqualTo(12), "must return SECTOR 12 data.");
            Assert.That((fdc.PeekPort(0) & 0x04), Is.EqualTo(0), "no LOST_DATA after a clean read.");
        }
    }
}
