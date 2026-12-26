//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Timing-accuracy tests for <see cref="WD17XXFDC"/>, validated against the
    /// MAME-derived reference <c>E:\Dev\Emulators\mame\WD17XX_FDC_Timing_Analysis.md</c>.
    ///
    /// Three layers:
    ///  1. CONSTANT tests pin the <see cref="FloppyTiming"/> oracle values against
    ///     the datasheet/MAME figures (so the numbers themselves can't silently drift).
    ///  2. INSTANT-mode tests lock in the legacy zero-latency behaviour (full speed).
    ///  3. ACCURATE-mode tests drive the <see cref="FloppyTimingHarness"/> nanosecond
    ///     clock and assert /INTRQ lands at the spec'd emulated time.
    /// </summary>
    [TestFixture]
    public class WD17XXTimingTests
    {
        private const long Ms = FloppyTiming.Millisecond;

        // ==================================================================
        // 1. Constant oracle — pin the datasheet/MAME values
        // ==================================================================

        [Test]
        public void Const_Fd179xStepRates_Are_6_12_20_30ms()
        {
            // wd_fdc.h:116  fd179x_step_times = { 6000, 12000, 20000, 30000 } us
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.FD1793, 0), Is.EqualTo(6 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.FD1793, 1), Is.EqualTo(12 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.FD1793, 2), Is.EqualTo(20 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.FD1793, 3), Is.EqualTo(30 * Ms));
        }

        [Test]
        public void Const_Wd1772StepRates_Are_12_24_4_6ms_Reordered()
        {
            // wd_fdc.cpp:3098  wd1772_step_times = { 12000, 24000, 4000, 6000 } us
            // NOTE the fast 4/6 ms entries are at indices 2 and 3 (reordered).
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1772, 0), Is.EqualTo(12 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1772, 1), Is.EqualTo(24 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1772, 2), Is.EqualTo(4 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1772, 3), Is.EqualTo(6 * Ms));
        }

        [Test]
        public void Const_Wd1770StepRates_Are_12_24_40_60ms()
        {
            // wd_fdc.h:400 wd_digital_step_times = { 12000, 24000, 40000, 60000 } us.
            // Same first two entries as the WD1772 but SLOW (40/60) where the 1772
            // is fast (4/6) — the Acorn 1770 DFS/ADFS board's controller.
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1770, 0), Is.EqualTo(12 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1770, 1), Is.EqualTo(24 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1770, 2), Is.EqualTo(40 * Ms));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1770, 3), Is.EqualTo(60 * Ms));
        }

        [Test]
        public void Wd1770_And_Wd1772_DifferAtFastIndices()
        {
            // The two 28-pin parts share indices 0/1 but diverge at 2/3: the 1772 is
            // fast-seek (4/6 ms), the 1770 is slow (40/60 ms). Proving they are NOT
            // treated as the same chip.
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1770, 2),
                Is.GreaterThan(FloppyTiming.StepRateNs(FdcChipType.WD1772, 2)));
            Assert.That(FloppyTiming.StepRateNs(FdcChipType.WD1770, 3),
                Is.GreaterThan(FloppyTiming.StepRateNs(FdcChipType.WD1772, 3)));
        }

        [Test]
        public void Const_SettleTime_Wd1770_UsesDefault60ms()
        {
            // The WD1770 does NOT override settle_time (only the WD1772 does → 30 ms).
            Assert.That(FloppyTiming.SettleTimeNs(FdcChipType.WD1770), Is.EqualTo(60 * Ms));
        }

        [Test]
        public void Const_PostSeekStabilisation_Is30ms()
        {
            // wd_fdc.cpp:416,472 — Type I verify-bit stabilisation.
            Assert.That(FloppyTiming.PostSeekStabilisationNs(), Is.EqualTo(30 * Ms));
        }

        [Test]
        public void Const_SettleTime_DefaultIs60ms_Wd1772Is30ms()
        {
            // wd_fdc.cpp:2422 (60 ms default), 3119 (WD1772 30 ms).
            Assert.That(FloppyTiming.SettleTimeNs(FdcChipType.FD1797), Is.EqualTo(60 * Ms));
            Assert.That(FloppyTiming.SettleTimeNs(FdcChipType.WD1772), Is.EqualTo(30 * Ms));
        }

        [Test]
        public void Const_WorkedExample_RestoreFd1793_40Tracks_Verify_Is510ms()
        {
            // analysis doc §6.2: 40 steps * 12 ms + 30 ms stabilisation = 510 ms.
            long t = FloppyTiming.Type1CommandNs(FdcChipType.FD1793, rateIndex: 1, steps: 40, verify: true);
            Assert.That(t, Is.EqualTo(510 * Ms));
        }

        [Test]
        public void Const_RevolutionAt300Rpm_Is200ms()
        {
            // floppy.cpp:454  m_rev_time = 60 / RPM.  300 RPM -> 200 ms.
            Assert.That(FloppyTiming.RevolutionNs(300), Is.EqualTo(200 * Ms));
            Assert.That(FloppyTiming.RevolutionNs(360), Is.EqualTo(60L * 1_000_000_000L / 360));
        }

        // ==================================================================
        // 2. Instant mode — legacy zero-latency behaviour (default)
        // ==================================================================

        [Test]
        public void Instant_Restore_CompletesImmediately_WithoutAnyClockTick()
        {
            // Default mode: /INTRQ is asserted on the same bus cycle, no scheduler
            // tick required, BUSY already clear.
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, FloppyTestHarness.StandardTiki400k(), "t.dsk", writeProtected: true);

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            Assert.That(fdc.TimingMode, Is.EqualTo(FdcTimingMode.Instant), "Instant is the default mode");

            fdc.Write(0, 0x08);     // Restore — never advance the clock

            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True,
                "Instant mode must assert /INTRQ immediately, with no Clock tick.");
            Assert.That(h.FirstAssertNs(InterruptType.Interrupt), Is.EqualTo(0L),
                "The immediate assertion is stamped at t=0.");
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x00), "BUSY must be clear immediately in Instant mode.");
        }

        // ==================================================================
        // 3. Accurate mode — /INTRQ scheduled at the datasheet time
        // ==================================================================

        /// <summary>
        /// Build a controller with an 80-track image mounted (so we can position
        /// the head at high track numbers), head parked at <paramref name="atTrack"/>
        /// via an instantaneous seek, then switched to Accurate timing with a clean
        /// edge history.
        /// </summary>
        private static FloppyTimingHarness AccurateAtTrack(FdcChipType chip, int atTrack)
        {
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "FDC", chip);
            fdc.SetReady(true);
            fdc.Reset();
            // 80-track double-sided image (80*2*10*512) so 'atTrack' up to 79 is valid.
            FloppyTestHarness.WireInMemory(fdc, new byte[80 * 2 * 10 * 512], "t80.dsk", writeProtected: true);

            // Position the head instantly (Instant is the default).
            fdc.Write(3, (byte)atTrack);    // Data register = target track
            fdc.Write(0, 0x10);             // Seek (rate 0, no verify) — completes at once
            fdc.Read(0);                    // clear INTRQ

            fdc.TimingMode = FdcTimingMode.Accurate;

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            h.ClearEdges();
            return h;
        }

        [Test]
        public void Accurate_Restore_DefersIntrq_UntilWorkedExampleTime()
        {
            // Reproduce the doc's worked example end-to-end through the controller:
            // FD1793, head at track 40, 12 ms step (rate idx 1), verify on -> 510 ms.
            FloppyTimingHarness h = AccurateAtTrack(FdcChipType.FD1793, atTrack: 40);

            h.Fdc.Write(0, 0x05);   // Restore: rate idx 1 (0x01) + verify (0x04)

            long due = FloppyTiming.Type1CommandNs(FdcChipType.FD1793, 1, 40, verify: true);
            Assert.That(due, Is.EqualTo(510 * Ms), "precondition: spec says 510 ms");

            // Before the due time: no /INTRQ, BUSY still asserted (poller would spin).
            h.AdvanceToNs(due - Ms);
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False, "/INTRQ must NOT fire early.");
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x01), "BUSY must stay set until completion.");

            // At the due time: /INTRQ asserts, stamped exactly at the spec time.
            h.AdvanceToNs(due);
            Assert.That(h.FirstAssertNs(InterruptType.Interrupt), Is.EqualTo(due),
                "/INTRQ must assert at the datasheet-derived completion time.");
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x00), "BUSY must clear once /INTRQ fires.");
        }

        [Test]
        public void Accurate_Seek_DelayScalesWithStepDistance()
        {
            // Seek from track 10 to track 0 at 20 ms/step (rate idx 2) -> 10*20 = 200 ms.
            FloppyTimingHarness h = AccurateAtTrack(FdcChipType.FD1797, atTrack: 10);

            h.Fdc.Write(3, 0x00);   // Data register = target track 0
            h.Fdc.Write(0, 0x12);   // Seek: rate idx 2 (0x02), no verify

            long due = FloppyTiming.Type1CommandNs(FdcChipType.FD1797, 2, steps: 10, verify: false);
            Assert.That(due, Is.EqualTo(200 * Ms));

            h.AdvanceToNs(due - Ms);
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False);
            h.AdvanceToNs(due);
            Assert.That(h.FirstAssertNs(InterruptType.Interrupt), Is.EqualTo(due));
        }

        [Test]
        public void Accurate_SingleStep_TakesOneStepRate()
        {
            // STEP-IN one track at 6 ms/step (rate idx 0) -> 6 ms.
            FloppyTimingHarness h = AccurateAtTrack(FdcChipType.FD1797, atTrack: 5);

            h.Fdc.Write(0, 0x40);   // Step-In: high nibble 0100, rate idx 0, no verify

            long due = FloppyTiming.StepRateNs(FdcChipType.FD1797, 0);   // one step
            Assert.That(due, Is.EqualTo(6 * Ms));

            h.AdvanceToNs(due - 1);
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False);
            h.AdvanceToNs(due);
            Assert.That(h.FirstAssertNs(InterruptType.Interrupt), Is.EqualTo(due));
        }

        [Test]
        public void Accurate_Wd1772_FastSeekRate_IsFasterThanFd179x()
        {
            // Same Restore (rate idx 2, 5 steps) on both chips:
            //   FD179x rate idx 2 = 20 ms -> 100 ms
            //   WD1772 rate idx 2 =  4 ms ->  20 ms  (the reordered fast entry)
            FloppyTimingHarness fd = AccurateAtTrack(FdcChipType.FD1797, atTrack: 5);
            FloppyTimingHarness wd = AccurateAtTrack(FdcChipType.WD1772, atTrack: 5);

            fd.Fdc.Write(0, 0x02);  // Restore, rate idx 2
            wd.Fdc.Write(0, 0x02);  // Restore, rate idx 2

            long fdDue = FloppyTiming.Type1CommandNs(FdcChipType.FD1797, 2, 5, false);
            long wdDue = FloppyTiming.Type1CommandNs(FdcChipType.WD1772, 2, 5, false);
            Assert.That(fdDue, Is.EqualTo(100 * Ms));
            Assert.That(wdDue, Is.EqualTo(20 * Ms));
            Assert.That(wdDue, Is.LessThan(fdDue), "WD1772 fast-seek rate must beat the FD179x.");

            fd.AdvanceToNs(fdDue);
            wd.AdvanceToNs(wdDue);
            Assert.That(fd.FirstAssertNs(InterruptType.Interrupt), Is.EqualTo(fdDue));
            Assert.That(wd.FirstAssertNs(InterruptType.Interrupt), Is.EqualTo(wdDue));
        }

        [Test]
        public void Accurate_ForceInterrupt_CancelsAPendingScheduledCompletion()
        {
            // Start a long Restore, then issue Force Interrupt before it is due —
            // the scheduled /INTRQ must be cancelled and never fire.
            FloppyTimingHarness h = AccurateAtTrack(FdcChipType.FD1797, atTrack: 40);

            h.Fdc.Write(0, 0x03);   // Restore, rate idx 3 (30 ms) -> 40*30 = 1200 ms
            long due = FloppyTiming.Type1CommandNs(FdcChipType.FD1797, 3, 40, false);
            Assert.That(due, Is.EqualTo(1200 * Ms));

            h.AdvanceToNs(100 * Ms);            // partway through the seek
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False);

            h.Fdc.Write(0, 0xD0);               // Force Interrupt (I0-I3 = 0): abort
            h.AdvanceToNs(due + 100 * Ms);      // run well past the original due time

            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False,
                "A Force-Interrupt-cancelled seek must not raise its scheduled /INTRQ.");
        }

        [Test]
        public void Accurate_BusyBitTracksTheScheduledWindow_ForPollingDrivers()
        {
            // Ties the polling and interrupt models together: in Accurate mode a
            // BUSY-polling driver spins for the SAME emulated window the interrupt
            // would fire at — BUSY set throughout, clear exactly at completion.
            FloppyTimingHarness h = AccurateAtTrack(FdcChipType.FD1797, atTrack: 2);

            // Head is parked at track 2; seek back to track 0 in Accurate mode.
            h.Fdc.Write(3, 0x00);         // Data register = target track 0
            h.Fdc.Write(0, 0x11);         // Seek, rate idx 1 (12 ms) -> 2*12 = 24 ms

            long due = FloppyTiming.Type1CommandNs(FdcChipType.FD1797, 1, 2, false);
            Assert.That(due, Is.EqualTo(24 * Ms));

            h.AdvanceToNs(due / 2);
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x01), "BUSY mid-seek");
            h.AdvanceToNs(due);
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x00), "BUSY clears at completion");
        }

        // ==================================================================
        // 4. Accurate-mode Type II data-transfer cadence (per-byte /DRQ)
        //    This is the model the Dragon DragonDOS SYNC-per-byte boot read
        //    depends on: each byte gets a FRESH /DRQ edge so the guest's SYNC
        //    is released one byte at a time; /INTRQ fires only at end-of-sector.
        // ==================================================================

        [Test]
        public void Accurate_ReadSector_PulsesDrqPerByte_AndIntrqAtCompletion()
        {
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            // 400 KB Tiki image — 512-byte sectors; stamp first/second/last bytes of sector 1.
            byte[] disk = FloppyTestHarness.StandardTiki400k();
            disk[0] = 0x11; disk[1] = 0x22; disk[511] = 0x33;
            FloppyTestHarness.WireInMemory(fdc, disk, "accr.dsk", writeProtected: true);

            fdc.Write(0, 0x00);  // Restore to track 0 (Instant default)
            fdc.Read(0);         // clear the Restore /INTRQ
            fdc.Write(2, 0x01);  // sector register = 1
            fdc.TimingMode = FdcTimingMode.Accurate;

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            h.ClearEdges();

            fdc.Write(0, 0x80);  // Read Sector (Type II)
            long byteNs = FloppyTiming.ByteTransferNs(true);  // MFM default

            // The command itself raises no /DRQ (it is scheduled) and no /INTRQ;
            // BUSY is held for the duration.
            Assert.That(h.SawAssert(InterruptType.DataRequest), Is.False, "no /DRQ on the command cycle");
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False, "no /INTRQ at the start of a read");
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x01), "BUSY held during the transfer");

            // First byte's /DRQ arrives one byte-time later.
            h.AdvanceNs(byteNs);
            Assert.That(h.SawAssert(InterruptType.DataRequest), Is.True, "first /DRQ after one byte-time");

            byte b0 = fdc.Read(3);
            h.AdvanceNs(byteNs);
            byte b1 = fdc.Read(3);
            for (int i = 2; i < 512; i++) { h.AdvanceNs(byteNs); fdc.Read(3); }  // drain rest of sector

            Assert.That(b0, Is.EqualTo((byte)0x11));
            Assert.That(b1, Is.EqualTo((byte)0x22));

            // Completion /INTRQ is scheduled a byte-time after the last read.
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False, "no completion /INTRQ before its scheduled time");
            h.AdvanceNs(byteNs);
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True, "completion /INTRQ after the last byte");
        }

        [Test]
        public void Accurate_WriteSector_PulsesDrqPerByte_AndIntrqAtCompletion()
        {
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            byte[] disk = FloppyTestHarness.StandardTiki400k();
            FloppyTestHarness.WireInMemory(fdc, disk, "accw.dsk", writeProtected: false);

            fdc.Write(0, 0x00);  // Restore (Instant default)
            fdc.Read(0);         // clear /INTRQ
            fdc.Write(2, 0x01);  // sector register = 1
            fdc.TimingMode = FdcTimingMode.Accurate;

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);
            h.ClearEdges();

            fdc.Write(0, 0xA0);  // Write Sector (Type II)
            long byteNs = FloppyTiming.ByteTransferNs(true);

            Assert.That(h.SawAssert(InterruptType.DataRequest), Is.False, "no /DRQ on the command cycle");
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x01), "BUSY held during the write");

            // First byte requested via /DRQ one byte-time later.
            h.AdvanceNs(byteNs);
            Assert.That(h.SawAssert(InterruptType.DataRequest), Is.True, "first byte requested via /DRQ");

            fdc.Write(3, 0x55);  // supply byte 0
            for (int i = 1; i < 512; i++) { h.AdvanceNs(byteNs); fdc.Write(3, (byte)i); }  // bytes 1..511

            // Completion /INTRQ is scheduled a byte-time after the last byte.
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False, "no completion /INTRQ before its scheduled time");
            h.AdvanceNs(byteNs);
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True, "completion /INTRQ after the last byte written");
        }
    }
}
