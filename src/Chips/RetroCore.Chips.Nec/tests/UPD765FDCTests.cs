//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Nec.Floppy.UPD765;
using NUnit.Framework;

namespace RetroCore.Chips.Nec.Tests
{
    [TestFixture]
    public class UPD765FDCTests
    {
        // Standard IBM PC FDC port base and the two register offsets used most.
        private const uint Base = 0x3F0;
        private const uint PortDor = 0x3F2;
        private const uint PortMsr = 0x3F4;
        private const uint PortData = 0x3F5;

        // MSR bit masks.
        private const byte RQM = 0x80;
        private const byte DIO = 0x40;
        private const byte CB = 0x10;

        private readonly List<string> _tempFiles = new List<string>();

        [TearDown]
        public void TearDown()
        {
            // Remove any temp disk images created during a test.
            for (int i = 0; i < _tempFiles.Count; i++)
            {
                try
                {
                    if (File.Exists(_tempFiles[i]))
                        File.Delete(_tempFiles[i]);
                }
                catch (IOException)
                {
                    // Best-effort cleanup — ignore if the OS still holds the handle.
                }
            }
            _tempFiles.Clear();
        }

        // ── Construction / mapping ───────────────────────────────────────────────

        [Test]
        public void Construction_maps_eight_ports()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "NEC uPD765A FDC");
            Assert.That(fdc.StartPort, Is.EqualTo(0x3F0u));
            Assert.That(fdc.EndPort, Is.EqualTo(0x3F7u));
            Assert.That(fdc.IsMappedPort(0x3F0), Is.True);
            Assert.That(fdc.IsMappedPort(0x3F7), Is.True);
            Assert.That(fdc.IsMappedPort(0x3F8), Is.False);
            Assert.That(fdc.IsMappedPort(0x3EF), Is.False);
        }

        [Test]
        public void Reset_reports_rqm_ready_for_command()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            byte msr = fdc.ReadPort(PortMsr);
            Assert.That(msr & RQM, Is.EqualTo(RQM), "RQM set after reset");
            Assert.That(msr & DIO, Is.EqualTo(0), "DIO clear = CPU→FDC (command phase)");
            Assert.That(msr & CB, Is.EqualTo(0), "controller not busy after reset");
        }

        // ── SPECIFY ──────────────────────────────────────────────────────────────

        [Test]
        public void Specify_consumes_two_params_and_has_no_result_phase()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);

            fdc.WritePort(PortData, 0x03); // SPECIFY
            // Mid-command the controller is busy.
            Assert.That(fdc.ReadPort(PortMsr) & CB, Is.EqualTo(CB));

            fdc.WritePort(PortData, 0xCF); // SRT/HUT
            fdc.WritePort(PortData, 0x02); // HLT/ND

            byte msr = fdc.ReadPort(PortMsr);
            Assert.That(msr & CB, Is.EqualTo(0), "SPECIFY returns to idle (no result phase)");
            Assert.That(msr & RQM, Is.EqualTo(RQM), "ready for next command");
            Assert.That(msr & DIO, Is.EqualTo(0), "still write direction");
        }

        // ── SENSE INTERRUPT STATUS after reset ───────────────────────────────────

        [Test]
        public void SenseInterrupt_after_reset_returns_polling_termination_and_clears_irq()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            bool irqState = false;
            fdc.OnIRQ += a => irqState = a;

            // Bring the controller out of reset with DMA/IRQ enabled — raises IRQ (ST0=0xC0).
            EnableController(fdc);
            Assert.That(irqState, Is.True, "exiting reset asserts IRQ6");

            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS (no params)

            byte msr = fdc.ReadPort(PortMsr);
            Assert.That(msr & (RQM | DIO), Is.EqualTo(RQM | DIO), "result phase: RQM+DIO set");

            byte st0 = fdc.ReadPort(PortData);
            byte pcn = fdc.ReadPort(PortData);
            Assert.That(st0, Is.EqualTo(0xC0), "ST0 = polling termination (IC=11) after reset");
            Assert.That(pcn, Is.EqualTo(0), "PCN = 0");
            Assert.That(irqState, Is.False, "IRQ deasserts once all result bytes are read");

            // Back to idle.
            Assert.That(fdc.ReadPort(PortMsr) & CB, Is.EqualTo(0));
        }

        [Test]
        public void SenseInterrupt_after_reset_reports_each_drive_once_then_80h()
        {
            // Intel 82077AA datasheet (order 290166-007) section 8.2, page 41: after a reset
            // "four SENSE INTERRUPT STATUS commands need to be issued afterwards to clear the
            // status flags for each drive"; section 5.2.4, page 31: with no interrupt condition
            // left, ST0 returns 80H (invalid command), which section 4.1 says is one result byte.
            // Linux 2.0.30 asks until the answer is not two bytes; the old model answered C0h
            // for ever.
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            for (int drive = 0; drive < 4; drive++)
            {
                fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
                byte st0 = fdc.ReadPort(PortData);
                fdc.ReadPort(PortData);        // PCN
                Assert.That(st0, Is.EqualTo(0xC0 | drive), "ST0 of after-reset status " + drive);
                Assert.That(fdc.ReadPort(PortMsr) & (DIO | CB), Is.EqualTo(0), "two result bytes, then back to the command phase");
            }
            fdc.WritePort(PortData, 0x08);
            Assert.That(fdc.ReadPort(PortData), Is.EqualTo(0x80), "nothing pending: 80h");
            Assert.That(fdc.ReadPort(PortMsr) & (DIO | CB), Is.EqualTo(0), "80h is the only result byte");
        }

        [Test]
        public void SenseInterrupt_reports_a_seek_end_once_then_80h()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            for (int drive = 0; drive < 4; drive++)
            {
                fdc.WritePort(PortData, 0x08);
                fdc.ReadPort(PortData);
                fdc.ReadPort(PortData);
            }
            fdc.WritePort(PortData, 0x0F); // SEEK
            fdc.WritePort(PortData, 0x00); // drive 0, head 0
            fdc.WritePort(PortData, 12);   // cylinder 12
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08);
            byte st0 = fdc.ReadPort(PortData);
            byte pcn = fdc.ReadPort(PortData);
            Assert.That(st0, Is.EqualTo(0x20), "seek end, normal termination, drive 0");
            Assert.That(pcn, Is.EqualTo(12));
            fdc.WritePort(PortData, 0x08);
            Assert.That(fdc.ReadPort(PortData), Is.EqualTo(0x80), "the seek end is reported once");
            Assert.That(fdc.ReadPort(PortMsr) & (DIO | CB), Is.EqualTo(0), "80h is the only result byte");
        }

        // ── RECALIBRATE ──────────────────────────────────────────────────────────

        [Test]
        public void Recalibrate_then_sense_interrupt_reports_seek_end_at_track0()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.InstallDrive(0, 80, 2); // a drive whose track-0 sensor can answer
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            bool irqAsserted = false;
            fdc.OnIRQ += a => { if (a) irqAsserted = true; };

            fdc.WritePort(PortData, 0x07); // RECALIBRATE
            fdc.WritePort(PortData, 0x00); // drive 0

            // The IRQ is deferred; the scheduler tick fires it.
            ClockUntilIrq(fdc);
            Assert.That(irqAsserted, Is.True, "RECALIBRATE raises IRQ after the deferred delay");

            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            byte st0 = fdc.ReadPort(PortData);
            byte pcn = fdc.ReadPort(PortData);

            Assert.That(st0 & 0x20, Is.EqualTo(0x20), "ST0.SE (seek end) set");
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "IC = normal termination");
            Assert.That(pcn, Is.EqualTo(0), "head recalibrated to cylinder 0");
        }

        [Test]
        public void Recalibrate_steps_the_drive_the_dor_selects_not_the_unit_in_the_command()
        {
            // XT Technical Reference 1983, Diskette Drive Adapter: DOR bits 0-1 "select one
            // drive if its motor is on". IBM's 1986 XT BIOS recalibrates with unit 2 in the
            // command while the DOR selects drive 0 with its motor on, and passes on a real XT.
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.InstallDrive(0, 40, 2);
            EnableController(fdc); // DOR 1Ch: drive 0 selected, motor 0 on
            DrainResetInterrupt(fdc);

            fdc.WritePort(PortData, 0x07); // RECALIBRATE
            fdc.WritePort(PortData, 0x02); // unit 2: no drive there
            ClockUntilIrq(fdc);

            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            byte st0 = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);

            Assert.That(st0 & 0x03, Is.EqualTo(0x02), "ST0 names the unit of the command");
            Assert.That(st0 & 0x10, Is.EqualTo(0x00), "no equipment check: drive 0 found track 0");
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "IC = normal termination");
        }

        [Test]
        public void Recalibrate_with_the_selected_drives_motor_off_ends_with_equipment_check()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.InstallDrive(0, 40, 2);
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            fdc.WritePort(PortDor, 0x0C); // motor 0 off: no drive can be selected

            fdc.WritePort(PortData, 0x07); // RECALIBRATE
            fdc.WritePort(PortData, 0x00); // unit 0
            ClockUntilIrq(fdc);

            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            byte st0 = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);

            Assert.That(st0 & 0x10, Is.EqualTo(0x10), "equipment check: no track-0 signal");
            Assert.That(st0 & 0xC0, Is.EqualTo(0x40), "IC = abnormal termination");
        }

        // ── SEEK ─────────────────────────────────────────────────────────────────

        [Test]
        public void Seek_advances_present_cylinder_and_signals_seek_end()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            bool irqAsserted = false;
            fdc.OnIRQ += a => { if (a) irqAsserted = true; };

            fdc.WritePort(PortData, 0x0F); // SEEK
            fdc.WritePort(PortData, 0x00); // H/DS = drive 0, head 0
            fdc.WritePort(PortData, 40);   // NCN = cylinder 40

            ClockUntilIrq(fdc);
            Assert.That(irqAsserted, Is.True, "SEEK raises IRQ after the deferred delay");

            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            byte st0 = fdc.ReadPort(PortData);
            byte pcn = fdc.ReadPort(PortData);

            Assert.That(st0 & 0x20, Is.EqualTo(0x20), "ST0.SE set");
            Assert.That(pcn, Is.EqualTo(40), "present cylinder updated to the seek target");
        }

        // ── SENSE DRIVE STATUS ───────────────────────────────────────────────────

        [Test]
        public void SenseDriveStatus_reports_ready_and_track0_for_loaded_disk()
        {
            string img = CreateImage(720 * 1024); // 720KB, double-sided
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);

            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x00); // drive 0, head 0

            byte st3 = fdc.ReadPort(PortData);
            Assert.That(st3 & 0x20, Is.EqualTo(0x20), "ST3.RY (ready) set for a loaded disk");
            Assert.That(st3 & 0x10, Is.EqualTo(0x10), "ST3.T0 set at cylinder 0");
            Assert.That(st3 & 0x08, Is.EqualTo(0x08), "ST3.TS set for a double-sided disk");
        }

        [Test]
        public void SenseDriveStatus_reports_not_ready_for_empty_drive()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);

            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x00); // drive 0

            byte st3 = fdc.ReadPort(PortData);
            Assert.That(st3 & 0x20, Is.EqualTo(0x00), "ST3.RY clear for an empty drive");
        }

        /// <summary>
        /// REGRESSION: an INSTALLED but EMPTY drive (no diskette) still answers SENSE DRIVE
        /// STATUS as physically PRESENT — track-0 (T0) + two-sided (TS) set — while not-ready
        /// (RY clear). This is what stops the AT BIOS POST from printing "DISKETTE DRIVES OR
        /// TYPES MISMATCH ERROR - RUN SETUP" when the machine boots with no floppy mounted:
        /// the drive device is present, only the media is absent.
        /// </summary>
        [Test]
        public void SenseDriveStatus_installed_empty_drive_reports_present_but_not_ready()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            // Install a 1.44 MB drive (80-track, double-sided) as A: — the physical drive the
            // AT BIOS expects from CMOS 0x10 — WITHOUT mounting any image.
            fdc.InstallDrive(0, tracks: 80, heads: 2);

            // Park the head at track 0 so T0 asserts (RECALIBRATE works on an empty drive).
            fdc.WritePort(PortData, 0x07); fdc.WritePort(PortData, 0x00); // RECALIBRATE drive 0
            ClockUntilIrq(fdc);
            DrainResetInterrupt(fdc); // consume the recalibrate IRQ

            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x00); // drive 0, head 0
            byte st3 = fdc.ReadPort(PortData);

            Assert.That(st3 & 0x10, Is.EqualTo(0x10), "ST3.T0 set — installed drive parked at track 0");
            Assert.That(st3 & 0x08, Is.EqualTo(0x08), "ST3.TS set — installed drive is double-sided");
            Assert.That(st3 & 0x20, Is.EqualTo(0x00), "ST3.RY clear — no diskette in the installed drive");
            Assert.That(fdc.IsDriveReady(0), Is.False, "no media → not ready");
        }

        /// <summary>
        /// An un-installed drive (e.g. B: = 'none' in CMOS) reports NOTHING to SENSE DRIVE
        /// STATUS, so POST does not over-count drives. Complements the installed-drive test.
        /// </summary>
        [Test]
        public void SenseDriveStatus_uninstalled_drive_reports_absent()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            // Only install A:; leave B: (drive 1) un-installed.
            fdc.InstallDrive(0, tracks: 80, heads: 2);

            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x01); // drive 1 (B:)
            byte st3 = fdc.ReadPort(PortData);

            Assert.That(st3 & 0x38, Is.EqualTo(0x00), "un-installed drive: T0/TS/RY all clear (absent)");
        }

        /// <summary>
        /// REGRESSION: ejecting the IMAGE leaves the DRIVE installed — after eject the drive
        /// still reports present (T0/TS) but not-ready (RY clear), rather than vanishing. The
        /// physical drive is bolted in; only the diskette comes out.
        /// </summary>
        [Test]
        public void EjectDisk_keeps_drive_installed_and_present()
        {
            string img = CreateImage(1440 * 1024); // 1.44 MB, double-sided
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            Assert.That(fdc.LoadDiskImage(0, img), Is.True, "image should load");
            fdc.EjectDisk(0); // remove the diskette, keep the drive

            // Park the head at track 0 for T0.
            fdc.WritePort(PortData, 0x07); fdc.WritePort(PortData, 0x00); // RECALIBRATE drive 0
            ClockUntilIrq(fdc);
            DrainResetInterrupt(fdc);

            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x00); // drive 0
            byte st3 = fdc.ReadPort(PortData);

            Assert.That(st3 & 0x10, Is.EqualTo(0x10), "ST3.T0 set — drive still installed after eject");
            Assert.That(st3 & 0x08, Is.EqualTo(0x08), "ST3.TS set — drive still double-sided after eject");
            Assert.That(st3 & 0x20, Is.EqualTo(0x00), "ST3.RY clear — diskette was ejected");
            Assert.That(fdc.IsDriveReady(0), Is.False, "not ready after eject");
        }

        // ── Drive bookkeeping ────────────────────────────────────────────────────

        [Test]
        public void LoadDiskImage_and_eject_track_drive_readiness()
        {
            string img = CreateImage(1440 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");

            Assert.That(fdc.IsDriveReady(0), Is.False, "empty before load");
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Assert.That(fdc.IsDriveReady(0), Is.True, "ready after load");

            fdc.EjectDisk(0);
            Assert.That(fdc.IsDriveReady(0), Is.False, "not ready after eject");
        }

        [Test]
        public void LoadDiskImage_rejects_invalid_drive_and_missing_file()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            Assert.That(fdc.LoadDiskImage(-1, "nope.img"), Is.False);
            Assert.That(fdc.LoadDiskImage(4, "nope.img"), Is.False);
            Assert.That(fdc.LoadDiskImage(0, Path.Combine(Path.GetTempPath(), "no_such_disk_image_xyz.img")), Is.False);
        }

        // ── READ DATA via DMA ────────────────────────────────────────────────────

        [Test]
        public void ReadData_via_dma_returns_sector_bytes_from_the_image()
        {
            // Build a 720KB image whose first sector (C0/H0/R1) is a known ramp.
            byte[] sector0 = new byte[512];
            for (int i = 0; i < 512; i++)
                sector0[i] = (byte)(i & 0xFF);
            string img = CreateImage(720 * 1024, sector0);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);

            bool drqAsserted = false;
            fdc.OnDRQ += r => { if (r) drqAsserted = true; };

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);

            // Pull the 512 sector bytes through the DMA path as the disk turns.
            byte[] read = ReadViaDma(fdc, 512);

            Assert.That(drqAsserted, Is.True, "READ DATA asserts DRQ for the DMA");
            Assert.That(read, Is.EqualTo(sector0), "DMA delivers the exact sector contents");
        }

        [Test]
        public void ReadData_multi_track_goes_on_to_head_1_sector_1_after_the_last_sector_under_head_0()
        {
            // Intel 82077AA datasheet (order 290166-007) section 5.1.1: with MT set "a
            // multitrack read or write operation will automatically continue to the first
            // sector under head 1 when the 82077AA finishes operating on the last sector under
            // head 0". Linux 2.0.30 reads a whole cylinder this way. 720 KB image: 9 sectors a
            // track, every sector filled with its own number (head 0: 1-9, head 1: 11-19).
            byte[] data = new byte[2 * 9 * 512];
            for (int h = 0; h < 2; h++)
                for (int r = 1; r <= 9; r++)
                    for (int i = 0; i < 512; i++)
                        data[((h * 9) + (r - 1)) * 512 + i] = (byte)(h * 10 + r);
            string img = CreateImageRaw(720 * 1024, data);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            bool irq = false;
            fdc.OnIRQ += a => { if (a) irq = true; };

            IssueCommand(fdc, 0xC6, 0x00, 0, 0, 1, 2, 9, 0x1B, 0xFF); // MT + MFM READ DATA, C0 H0 R1, EOT 9
            byte[] read = new byte[18 * 512];
            TestDma dma = new TestDma(fdc, read, toDisk: false, terminalCount: false);
            SchedulerTick tick = new SchedulerTick(0, 0);
            for (int i = 0; i < 5_000_000 && dma.Moved < read.Length; i++)
                fdc.Clock(tick);
            dma.Detach();
            Assert.That(dma.Moved, Is.EqualTo(read.Length), "all 18 sectors arrive");
            Assert.That(read[8 * 512], Is.EqualTo(9), "the last sector under head 0");
            Assert.That(read[9 * 512], Is.EqualTo(11), "then sector 1 under head 1");
            Assert.That(read[17 * 512 + 511], Is.EqualTo(19), "and on to the last sector under head 1");
            Assert.That(irq, Is.False, "no interrupt before the Terminal Count");

            fdc.TerminalCount();
            ClockUntilResult(fdc);
            Assert.That(irq, Is.True, "the Terminal Count ends the command with an interrupt");
            byte st0 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "normal termination");
            Assert.That(st0 & 0x04, Is.EqualTo(0x04), "ST0 HD: the command ended under head 1");
        }

        [Test]
        public void ReadData_past_the_last_sector_ends_with_end_of_cylinder_and_an_interrupt()
        {
            // Datasheet section 6.2, ST1 bit 7 EN: "tried to access a sector beyond the final
            // sector of the track ... Will be set if TC is not issued after Read or Write Data
            // Command"; section 5.2.4: INT is raised on entering the result phase. The old
            // model dropped the DMA request and then stayed busy for ever.
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            bool irq = false;
            bool drq = false;
            fdc.OnIRQ += a => { if (a) irq = true; };
            fdc.OnDRQ += r => drq = r;

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 8, n: 2, eot: 9); // no MT: sectors 8 and 9 only
            // The DMA count is larger than the track holds; no Terminal Count comes.
            byte[] read = new byte[4 * 512];
            TestDma dma = new TestDma(fdc, read, toDisk: false, terminalCount: false);
            ClockUntilResult(fdc);
            dma.Detach();

            Assert.That(dma.Moved, Is.EqualTo(2 * 512), "sectors 8 and 9 were transferred");
            Assert.That(drq, Is.False, "the DMA request is dropped");
            Assert.That(irq, Is.True, "the command ends with an interrupt");
            Assert.That(fdc.ReadPort(PortMsr) & (RQM | DIO), Is.EqualTo(RQM | DIO), "result phase");
            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x40), "abnormal termination");
            Assert.That(st1 & 0x80, Is.EqualTo(0x80), "ST1 EN, end of cylinder");
        }

        [Test]
        public void TerminalCount_ends_transfer_and_produces_seven_result_bytes()
        {
            byte[] sector0 = new byte[512];
            for (int i = 0; i < 512; i++)
                sector0[i] = 0xA5;
            string img = CreateImage(720 * 1024, sector0);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);

            bool irqAsserted = false;
            fdc.OnIRQ += a => { if (a) irqAsserted = true; };

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);

            // Consume one full sector, then the Terminal Count.
            ReadViaDma(fdc, 512);

            Assert.That(irqAsserted, Is.True, "TC raises the completion IRQ");

            byte msr = fdc.ReadPort(PortMsr);
            Assert.That(msr & (RQM | DIO | CB), Is.EqualTo(RQM | DIO | CB), "result phase entered");

            // Seven result bytes: ST0, ST1, ST2, C, H, R, N.
            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            byte st2 = fdc.ReadPort(PortData);
            byte c = fdc.ReadPort(PortData);
            byte h = fdc.ReadPort(PortData);
            byte r = fdc.ReadPort(PortData);
            byte n = fdc.ReadPort(PortData);

            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "ST0 IC = normal");
            Assert.That(st1, Is.EqualTo(0), "no transfer error");
            Assert.That(st2, Is.EqualTo(0));
            Assert.That(c, Is.EqualTo(0), "cylinder 0");
            Assert.That(h, Is.EqualTo(0), "head 0");
            Assert.That(r, Is.EqualTo(2), "R advanced to the next sector at the boundary");
            Assert.That(n, Is.EqualTo(2), "N = 512-byte sector size code");

            // Result drained → back to idle.
            Assert.That(fdc.ReadPort(PortMsr) & CB, Is.EqualTo(0));
        }

        [Test]
        public void ReadData_on_empty_drive_returns_not_ready_error()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);

            byte st0 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x40), "IC = abnormal termination");
            Assert.That(st0 & 0x08, Is.EqualTo(0x08), "ST0.NR (not ready) set");
        }

        [Test]
        public void ReadData_invalid_sector_returns_no_data_error()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);

            // Sector 99 does not exist on a 9-SPT disk.
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 99, n: 2, eot: 9);
            ClockUntilResult(fdc);

            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x40), "IC = abnormal termination");
            Assert.That(st1 & 0x04, Is.EqualTo(0x04), "ST1.ND (no data) set");
        }

        // ── WRITE DATA via DMA (round-trip) ──────────────────────────────────────

        [Test]
        public void WriteData_via_dma_persists_to_image_and_reads_back()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);

            // WRITE DATA: C0/H0/R3, N=2, EOT=9.
            IssueCommand(fdc, 0x05, 0x00, 0x00, 0x00, 0x03, 0x02, 0x09, 0x1B, 0xFF);

            byte[] payload = new byte[512];
            for (int i = 0; i < 512; i++)
                payload[i] = (byte)(0xFF - (i & 0xFF));
            WriteViaDma(fdc, payload);

            // Drain the 7 result bytes; ST0 must be normal.
            byte st0 = fdc.ReadPort(PortData);
            for (int i = 0; i < 6; i++)
                fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "WRITE DATA terminated normally");

            // Read the same sector back via DMA and compare.
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 3, n: 2, eot: 9);
            byte[] readback = ReadViaDma(fdc, 512);

            Assert.That(readback, Is.EqualTo(payload), "data written via DMA reads back identically");
        }

        [Test]
        public void WriteData_of_two_sectors_asks_for_every_byte_and_writes_both()
        {
            // WRITE DATA is multi-sector: with a DMA count of 1024 the controller writes R and
            // R+1, and only the Terminal Count ends it. SCO Xenix 286 writes its floppy swap
            // area this way (C30/H0/R7, EOT 8, two sectors); before 2026-11-02 DRQ dropped after
            // the first sector, the DMA count was never spent and the command never finished.
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);

            // WRITE DATA (MFM): C0/H0/R7, N=2, EOT=8.
            IssueCommand(fdc, 0x45, 0x00, 0x00, 0x00, 0x07, 0x02, 0x08, 0x1B, 0xFF);
            byte[] payload = new byte[1024];
            for (int i = 0; i < 1024; i++)
                payload[i] = (byte)((i * 7 + 3) & 0xFF);
            int moved = WriteViaDma(fdc, payload);
            Assert.That(moved, Is.EqualTo(1024), "the controller asked for all 1024 bytes");

            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData); // ST2
            fdc.ReadPort(PortData); // C
            fdc.ReadPort(PortData); // H
            byte r = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData); // N
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "WRITE DATA terminated normally");
            Assert.That(st1, Is.EqualTo(0), "no error in ST1");
            Assert.That(r, Is.EqualTo(9), "R is the sector after the two written");

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 7, n: 2, eot: 8);
            byte[] readback = ReadViaDma(fdc, 1024);
            Assert.That(readback, Is.EqualTo(payload), "both sectors read back");
        }

        // ── READ ID ──────────────────────────────────────────────────────────────

        [Test]
        public void ReadId_returns_first_sector_header()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            fdc.WritePort(PortData, 0x4A); // READ ID (MFM)
            fdc.WritePort(PortData, 0x00); // H/DS = drive 0

            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            byte st2 = fdc.ReadPort(PortData);
            byte c = fdc.ReadPort(PortData);
            byte h = fdc.ReadPort(PortData);
            byte r = fdc.ReadPort(PortData);
            byte n = fdc.ReadPort(PortData);

            Assert.That(st0 & 0xC0, Is.EqualTo(0x00));
            Assert.That(c, Is.EqualTo(0), "cylinder 0");
            Assert.That(r, Is.EqualTo(1), "first sector");
            Assert.That(n, Is.EqualTo(2), "512-byte sectors");
            Assert.That(st1 | st2, Is.EqualTo(0));
        }

        // ── Invalid command ──────────────────────────────────────────────────────

        [Test]
        public void Invalid_command_returns_invalid_interrupt_code()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            fdc.WritePort(PortData, 0x01); // 0x01 is not a real command (params=0 → executes immediately)

            byte st0 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x80), "IC = invalid command");
        }

        [Test]
        public void Invalid_command_answers_one_80h_byte_and_raises_no_interrupt()
        {
            // Intel 82077AA datasheet (order 290166-007) section 4.1: an invalid command makes
            // the MSR ask for a read and "A result byte of 80H will be read out"; section 5.2.4
            // lists the causes of INT and an invalid command is not one of them. Linux 2.0.30
            // probes with DUMPREGS (0Eh), which an 8272A / 765 does not know.
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.WritePort(PortDor, 0x00);
            fdc.WritePort(PortDor, 0x1D); // drive 1 selected, so a drive number would show
            for (int drive = 0; drive < 4; drive++)
            {
                fdc.WritePort(PortData, 0x08);
                fdc.ReadPort(PortData);
                fdc.ReadPort(PortData);
            }
            bool irq = false;
            fdc.OnIRQ += a => { if (a) irq = true; };

            fdc.WritePort(PortData, 0x0E); // DUMPREGS
            ClockUntilIrq(fdc);
            Assert.That(fdc.ReadPort(PortMsr) & (RQM | DIO | CB), Is.EqualTo(RQM | DIO | CB), "MSR: read the result");
            Assert.That(fdc.ReadPort(PortData), Is.EqualTo(0x80), "result byte 80h");
            Assert.That(fdc.ReadPort(PortMsr) & (DIO | CB), Is.EqualTo(0), "one byte, then the command phase");
            Assert.That(irq, Is.False, "no interrupt for an invalid command");
        }

        // ── §4 regression: peek must not advance the result FIFO ─────────────────

        [Test]
        public void Peek_data_register_does_not_advance_fifo_while_live_read_does()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);

            // Enter a result phase with a known two-byte payload (SENSE INTERRUPT after reset).
            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            Assert.That(fdc.ReadPort(PortMsr) & (RQM | DIO), Is.EqualTo(RQM | DIO));

            // Repeated peeks return the same first byte and never advance.
            byte peek1 = fdc.PeekPort(PortData);
            byte peek2 = fdc.PeekPort(PortData);
            Assert.That(peek2, Is.EqualTo(peek1), "peek is idempotent — FIFO not advanced");
            Assert.That(peek1, Is.EqualTo(0xC0), "first result byte is ST0 = 0xC0");

            // Still in result phase after peeking.
            Assert.That(fdc.ReadPort(PortMsr) & CB, Is.EqualTo(CB), "peek left the result phase intact");

            // A live read consumes the first byte; the second peek now sees PCN.
            byte live1 = fdc.ReadPort(PortData);
            Assert.That(live1, Is.EqualTo(0xC0));
            byte peek3 = fdc.PeekPort(PortData);
            Assert.That(peek3, Is.EqualTo(0x00), "after one live read the FIFO front is PCN = 0");

            byte live2 = fdc.ReadPort(PortData);
            Assert.That(live2, Is.EqualTo(0x00));
            Assert.That(fdc.ReadPort(PortMsr) & CB, Is.EqualTo(0), "result phase ended after the last live read");
        }

        [Test]
        public void Peek_main_status_register_matches_live_read()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            Assert.That(fdc.PeekPort(PortMsr), Is.EqualTo(fdc.ReadPort(PortMsr)), "MSR peek == read (pure poll)");
        }

        // ── DRQ/IRQ gating by the DOR ────────────────────────────────────────────

        [Test]
        public void Read_with_dma_disabled_does_not_assert_drq()
        {
            byte[] sector0 = new byte[512];
            string img = CreateImage(720 * 1024, sector0);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");

            // Enable the controller but WITHOUT DMA/IRQ enable (bit 3 clear).
            fdc.WritePort(PortDor, 0x04); // NRESET only
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);

            bool drqAsserted = false;
            fdc.OnDRQ += r => { if (r) drqAsserted = true; };

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            ClockUntilResult(fdc);
            Assert.That(drqAsserted, Is.False, "DRQ is gated off when DMA/IRQ-enable is clear");
            fdc.ReadPort(PortData); // ST0
            Assert.That(fdc.ReadPort(PortData) & 0x10, Is.EqualTo(0x10), "no byte was taken: ST1 OR, overrun");
        }

        // ── Multi-format geometry: 360KB / 720KB / 1.2MB / 1.44MB ────────────────
        //
        // The standard four PC formats differ in cylinders, heads (always 2) and
        // sectors-per-track; the chip auto-detects the geometry from the image size. These
        // tests prove, per format, that:
        //  - READ ID reports the geometry-correct sector-size code N (=2 for 512-byte sectors).
        //  - SENSE DRIVE STATUS reports two-sided (TS) + ready (RY).
        //  - a READ DATA at the LAST C/H/R of the format lands at the exact byte offset the
        //    geometry implies (the seeded sector reads back) — i.e. CHS→LBA is correct.
        //  - the sector one past the track's last (SPT+1) is rejected with ST1.ND (no data),
        //    so a 360KB read cannot stray into a 1.44KB-only sector and vice-versa.

        // Disk-change (DIR 0x3F7) register port.
        private const uint PortDir = 0x3F7;

        // 360 KB 5.25" DD — 40 cyl × 2 heads × 9 sectors.
        [TestCase(368640, 40, 2, 9, TestName = "Geometry_360KB_5_25_DD")]
        // 720 KB 3.5" DD — 80 cyl × 2 heads × 9 sectors.
        [TestCase(737280, 80, 2, 9, TestName = "Geometry_720KB_3_5_DD")]
        // 1.2 MB 5.25" HD — 80 cyl × 2 heads × 15 sectors.
        [TestCase(1228800, 80, 2, 15, TestName = "Geometry_1_2MB_5_25_HD")]
        // 1.44 MB 3.5" HD — 80 cyl × 2 heads × 18 sectors.
        [TestCase(1474560, 80, 2, 18, TestName = "Geometry_1_44MB_3_5_HD")]
        public void Format_geometry_reads_land_at_correct_offset(int size, int cyls, int heads, int spt)
        {
            // Seed the LAST addressable sector (max cyl, head 1, last sector) with a pattern
            // derived from its CHS, then read it back through the FDC's CHS path. If the
            // chip's geometry (heads/SPT) is wrong the computed byte offset diverges and the
            // pattern will not match.
            byte targetCyl = (byte)(cyls - 1);
            byte targetHead = (byte)(heads - 1);  // head 1 (proves the heads factor in the offset)
            byte targetSector = (byte)spt;        // last sector on the track (proves the SPT factor)

            long offset = (((long)targetCyl * heads + targetHead) * spt + (targetSector - 1)) * 512L;
            byte[] data = new byte[size];
            for (int i = 0; i < 512; i++)
                data[offset + i] = (byte)((i + targetSector + targetCyl) & 0xFF); // unique per-sector ramp

            string img = CreateImageRaw(size, data);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True, "image of the format size should load");
            // Select the data rate this density is recorded at (CCR, port 0x3F7), as a BIOS
            // does before reading: 500 kbit/s (code 0) for 1.2 MB and 1.44 MB, 250 kbit/s
            // (code 2) for 360 KB and 720 KB. At another rate the read finds no sectors.
            fdc.WritePort(PortDir, size >= 1228800 ? (byte)0x00 : (byte)0x02);

            // SENSE DRIVE STATUS — every PC format is double-sided + the disk is ready.
            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x00); // drive 0, head 0
            byte st3 = fdc.ReadPort(PortData);
            Assert.That(st3 & 0x20, Is.EqualTo(0x20), "ST3.RY ready set for the mounted format");
            Assert.That(st3 & 0x08, Is.EqualTo(0x08), "ST3.TS two-sided set (all PC formats are double-sided)");
            Assert.That(st3 & 0x10, Is.EqualTo(0x10), "ST3.T0 set — head still parked at cylinder 0");

            // SEEK to the target cylinder so READ ID reports the present cylinder.
            fdc.WritePort(PortData, 0x0F);        // SEEK
            fdc.WritePort(PortData, (byte)(targetHead << 2)); // H/DS = drive 0, head = targetHead
            fdc.WritePort(PortData, targetCyl);   // NCN
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08);        // SENSE INTERRUPT STATUS (clear the seek IRQ)
            byte seekSt0 = fdc.ReadPort(PortData);
            byte seekPcn = fdc.ReadPort(PortData);
            Assert.That(seekPcn, Is.EqualTo(targetCyl), "SEEK positioned the present cylinder for this format");
            Assert.That(seekSt0 & 0x20, Is.EqualTo(0x20), "ST0.SE seek-end set");

            // READ ID — N must be the geometry's sector-size code (2 = 512 bytes) for all four.
            fdc.WritePort(PortData, 0x4A);        // READ ID (MFM)
            fdc.WritePort(PortData, (byte)(targetHead << 2)); // H/DS
            ClockUntilResult(fdc);
            byte idSt0 = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);               // ST1
            fdc.ReadPort(PortData);               // ST2
            byte idC = fdc.ReadPort(PortData);
            byte idH = fdc.ReadPort(PortData);
            byte idR = fdc.ReadPort(PortData);
            byte idN = fdc.ReadPort(PortData);
            Assert.That(idSt0 & 0xC0, Is.EqualTo(0x00), "READ ID normal termination");
            Assert.That(idC, Is.EqualTo(targetCyl), "READ ID reports the present cylinder");
            Assert.That(idH, Is.EqualTo(targetHead), "READ ID reports the head");
            Assert.That(idR, Is.InRange((byte)1, (byte)spt), "READ ID reports a sector of this track (the next one to pass the head)");
            Assert.That(idN, Is.EqualTo((byte)2), "READ ID reports N=2 (512-byte sectors) for every PC format");

            // READ DATA at the LAST C/H/R — the seeded pattern must read back byte-for-byte,
            // which only happens if the geometry-derived offset matches the seed offset.
            IssueReadData(fdc, drive: 0, c: targetCyl, h: targetHead, r: targetSector, n: 2, eot: (byte)spt);
            byte[] readback = ReadViaDma(fdc, 512);
            for (int i = 0; i < 512; i++)
                Assert.That(readback[i], Is.EqualTo((byte)((i + targetSector + targetCyl) & 0xFF)),
                    $"byte {i} of the last sector mismatched — geometry offset wrong for {size}-byte format");

            // Drain the 7 result bytes of the read.
            for (int i = 0; i < 7; i++) fdc.ReadPort(PortData);

            // The sector one past the track end (SPT+1) must NOT exist on this format.
            IssueReadData(fdc, drive: 0, c: targetCyl, h: targetHead, r: (byte)(spt + 1), n: 2, eot: (byte)(spt + 1));
            ClockUntilResult(fdc);
            byte badSt0 = fdc.ReadPort(PortData);
            byte badSt1 = fdc.ReadPort(PortData);
            Assert.That(badSt0 & 0xC0, Is.EqualTo(0x40), "reading SPT+1 aborts (abnormal) for this format");
            Assert.That(badSt1 & 0x04, Is.EqualTo(0x04), "ST1.ND set — sector beyond the track's SPT does not exist");
        }

        // ── The early 5.25" PC formats: 160 KB, 180 KB, 320 KB ──────────────────
        //
        // PC DOS 1.0 wrote 160 KB disks (40 cylinders, 1 side, 8 sectors), DOS 1.1 added
        // 320 KB (40 x 2 x 8) and DOS 2.0 added 180 KB (40 x 1 x 9) beside 360 KB (40 x 2 x 9).
        // Source: Microsoft Knowledge Base article Q75131, "Standard Floppy Disk Formats
        // Supported by MS-DOS" (media bytes FE = 160 KB, FC = 180 KB, FF = 320 KB). The 160 KB
        // and 320 KB layouts were also measured on the real CP/M-86 1.10 disks: their ImageDisk
        // copies hold 40 cylinders of 8 sectors of 512 bytes at 250 kbit/s MFM, one side for
        // the 160 KB disk and both sides for the 320 KB disk, sides interleaved per cylinder.
        // All of them are the same density as 360 KB, so they read at 250 kbit/s.
        //
        // Before these formats were known the chip took every one of these sizes as an
        // 80-cylinder two-sided disk, so a C/H/S read landed at the wrong byte offset.

        [TestCase(163840, 40, 1, 8, TestName = "Geometry_160KB_5_25_SS")]
        [TestCase(184320, 40, 1, 9, TestName = "Geometry_180KB_5_25_SS")]
        [TestCase(327680, 40, 2, 8, TestName = "Geometry_320KB_5_25_DS")]
        public void Early_pc_format_reads_land_at_correct_offset(int size, int cyls, int heads, int spt)
        {
            byte targetCyl = (byte)(cyls - 1);
            byte targetHead = (byte)(heads - 1);
            byte targetSector = (byte)spt;

            long offset = (((long)targetCyl * heads + targetHead) * spt + (targetSector - 1)) * 512L;
            byte[] data = new byte[size];
            for (int i = 0; i < 512; i++)
                data[offset + i] = (byte)((i * 7 + targetSector + targetCyl) & 0xFF);

            string img = CreateImageRaw(size, data);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True, "image of the format size should load");
            fdc.WritePort(PortDir, 0x02); // 250 kbit/s, the rate of every 40-cylinder PC format

            // The last sector of the last cylinder reads back the seeded pattern.
            IssueReadData(fdc, drive: 0, c: targetCyl, h: targetHead, r: targetSector, n: 2, eot: (byte)spt);
            byte[] readback = ReadViaDma(fdc, 512);
            for (int i = 0; i < 512; i++)
                Assert.That(readback[i], Is.EqualTo((byte)((i * 7 + targetSector + targetCyl) & 0xFF)),
                    $"byte {i} of C{targetCyl} H{targetHead} R{targetSector} mismatched - geometry wrong for {size} bytes");
            for (int i = 0; i < 7; i++) fdc.ReadPort(PortData);

            // The sector one past the track end does not exist on this format.
            IssueReadData(fdc, drive: 0, c: targetCyl, h: targetHead, r: (byte)(spt + 1), n: 2, eot: (byte)(spt + 1));
            ClockUntilResult(fdc);
            byte badSt0 = fdc.ReadPort(PortData);
            byte badSt1 = fdc.ReadPort(PortData);
            Assert.That(badSt0 & 0xC0, Is.EqualTo(0x40), "reading SPT+1 aborts on this format");
            Assert.That(badSt1 & 0x04, Is.EqualTo(0x04), "ST1.ND - that sector does not exist");
            for (int i = 0; i < 5; i++) fdc.ReadPort(PortData);

            if (heads == 1)
            {
                // A single-sided disk has nothing written on side 1: the read finds no sector.
                IssueReadData(fdc, drive: 0, c: 0, h: 1, r: 1, n: 2, eot: (byte)spt);
                ClockUntilResult(fdc);
                byte side1St0 = fdc.ReadPort(PortData);
                Assert.That(side1St0 & 0xC0, Is.EqualTo(0x40), "side 1 of a single-sided disk reads nothing");
                for (int i = 0; i < 6; i++) fdc.ReadPort(PortData);
            }

            // The two-sided signal (ST3.TS) belongs to the DRIVE, not to the diskette: a
            // single-sided disk in the PC's double-sided drive still reports a two-sided drive.
            fdc.WritePort(PortData, 0x04); // SENSE DRIVE STATUS
            fdc.WritePort(PortData, 0x00);
            byte st3 = fdc.ReadPort(PortData);
            Assert.That(st3 & 0x08, Is.EqualTo(0x08), "ST3.TS comes from the two-sided drive");
            Assert.That(st3 & 0x20, Is.EqualTo(0x20), "ST3.RY ready");
        }

        // The CP/M-86 1.10 directory starts at cylinder 1, head 0, sector 1 on both IBM disks
        // (track 0 holds the boot loader). Measured on the real images: byte 4096 on the
        // 160 KB disk (8 sectors per cylinder) and byte 8192 on the 320 KB disk (16 sectors
        // per cylinder, both sides). This test puts a directory entry there and reads it by C/H/S.
        [TestCase(163840, 4096, TestName = "CpmDirectory_160KB_at_C1_H0_S1")]
        [TestCase(327680, 8192, TestName = "CpmDirectory_320KB_at_C1_H0_S1")]
        public void Cpm86_directory_sector_reads_from_the_measured_offset(int size, int directoryOffset)
        {
            byte[] data = new byte[size];
            byte[] entry = { 0x00, (byte)'C', (byte)'P', (byte)'M', (byte)' ', (byte)' ', (byte)' ', (byte)' ', (byte)' ', (byte)'S', (byte)'Y', (byte)'S' };
            Array.Copy(entry, 0, data, directoryOffset, entry.Length);
            string img = CreateImageRaw(size, data);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            fdc.WritePort(PortDir, 0x02);

            fdc.WritePort(PortData, 0x0F); // SEEK to cylinder 1
            fdc.WritePort(PortData, 0x00);
            fdc.WritePort(PortData, 0x01);
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);

            IssueReadData(fdc, drive: 0, c: 1, h: 0, r: 1, n: 2, eot: 8);
            byte[] read = ReadViaDma(fdc, 512);
            for (int i = 0; i < entry.Length; i++)
                Assert.That(read[i], Is.EqualTo(entry[i]), $"directory byte {i} must come from image byte {directoryOffset + i}");
        }

        // First sector of cylinder 0 head 0 must read from byte offset 0 of the image,
        // independent of format (anchors the LBA-base for the offset arithmetic).
        [TestCase(368640, TestName = "Offset0_360KB")]
        [TestCase(1474560, TestName = "Offset0_1_44MB")]
        public void First_sector_reads_from_image_offset_zero(int size)
        {
            byte[] data = new byte[size];
            for (int i = 0; i < 512; i++) data[i] = (byte)(0xC3 ^ (i & 0xFF));
            string img = CreateImageRaw(size, data);

            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            // Select the data rate this density is recorded at (CCR, port 0x3F7), as a BIOS
            // does before reading: 500 kbit/s (code 0) for 1.2 MB and 1.44 MB, 250 kbit/s
            // (code 2) for 360 KB and 720 KB. At another rate the read finds no sectors.
            fdc.WritePort(PortDir, size >= 1228800 ? (byte)0x00 : (byte)0x02);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            byte[] read = ReadViaDma(fdc, 512);
            for (int i = 0; i < 512; i++)
                Assert.That(read[i], Is.EqualTo((byte)(0xC3 ^ (i & 0xFF))), $"byte {i} of C0/H0/R1 must come from image offset {i}");
        }

        // ── DSKCHG (disk-change) line — DIR 0x3F7 bit 7 ──────────────────────────
        //
        // The AT BIOS POST recalibrates each CMOS-configured drive and reads DIR bit 7; if
        // it never deasserts it prints "DISKETTE DRIVES OR TYPES MISMATCH". The change line
        // must: assert on a media change (mount/eject), CLEAR on a head step (SEEK/RECAL)
        // when a disk is present, stay asserted for an empty drive, and track the SELECTED
        // drive.

        [Test]
        public void DiskChange_asserted_after_mount_and_cleared_by_recalibrate()
        {
            string img = CreateImage(360 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);

            // Freshly inserted media → DSKCHG asserted (bit 7 = 1).
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x80), "DSKCHG set after a fresh mount");

            // RECALIBRATE (a head step with media present) clears the change-line latch.
            fdc.WritePort(PortData, 0x07); // RECALIBRATE
            fdc.WritePort(PortData, 0x00); // drive 0
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS — drain the IRQ
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);

            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x00),
                "DSKCHG cleared by RECALIBRATE — this is what lets AT POST confirm the drive");
        }

        [Test]
        public void DiskChange_cleared_by_seek_and_reasserted_by_eject()
        {
            string img = CreateImage(1440 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);

            // SEEK clears the change line for a present disk.
            fdc.WritePort(PortData, 0x0F); // SEEK
            fdc.WritePort(PortData, 0x00); // drive 0, head 0
            fdc.WritePort(PortData, 5);    // cylinder 5
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08); fdc.ReadPort(PortData); fdc.ReadPort(PortData);
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x00), "DSKCHG cleared by SEEK");

            // Ejecting re-latches the change line (and the now-empty drive stays asserted).
            fdc.EjectDisk(0);
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x80), "DSKCHG re-asserted after eject");
        }

        [Test]
        public void DiskChange_stays_asserted_for_empty_drive_even_after_recalibrate()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);

            // Empty drive: DSKCHG asserted and a step cannot clear it (no media).
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x80), "empty drive reads DSKCHG asserted");
            fdc.WritePort(PortData, 0x07); fdc.WritePort(PortData, 0x00); // RECALIBRATE drive 0
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08); fdc.ReadPort(PortData); fdc.ReadPort(PortData);
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x80), "empty drive cannot clear DSKCHG by stepping");
        }

        [Test]
        public void DiskChange_reflects_the_selected_drive()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);          // selects drive 0
            DrainResetInterrupt(fdc);
            fdc.LoadDiskImage(0, img);      // drive 0 has media; drive 1 stays empty

            // Clear drive 0's change line with a recalibrate.
            fdc.WritePort(PortData, 0x07); fdc.WritePort(PortData, 0x00);
            ClockUntilIrq(fdc);
            fdc.WritePort(PortData, 0x08); fdc.ReadPort(PortData); fdc.ReadPort(PortData);

            // Select drive 1 (empty) via the DOR — DIR must now show its asserted change line.
            fdc.WritePort(PortDor, 0x0D);   // NRESET | DMA_IRQ_EN | DSEL0 (drive 1)
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x80), "DIR reflects drive 1 (empty) → DSKCHG set");

            // Back to drive 0 (cleared) — DIR follows the selected drive.
            fdc.WritePort(PortDor, 0x1C);   // drive 0
            Assert.That(fdc.ReadPort(PortDir) & 0x80, Is.EqualTo(0x00), "DIR reflects drive 0 (stepped) → DSKCHG clear");
        }

        // ── Timing ───────────────────────────────────────────────────────────────
        //
        // The controller runs in time: it waits for the head to load and for the sector to come
        // round, hands over one byte per byte time, steps at the SPECIFY rate, and gives up on
        // a missing sector after the index hole has passed twice. Found 2026-11-08: with every
        // read and write finished within a few hundred instructions, SCO Xenix 286's pipe writer
        // never had to wait between two writes, so the reading tar's first read returned 1024
        // bytes instead of 512 and tar reported "directory checksum error" copying volume N1.
        //
        // The numbers below are for a 720 KB disk at 250 kbit/s, 300 rpm:
        //  - one byte is 32 us (8 MFM bit cells), one turn 200,000 us (6250 bytes);
        //  - SPECIFY SRT = C, HUT = F, HLT = 1: the uPD765 datasheet times at 8 MHz (4 ms,
        //    240 ms, 4 ms) doubled at 250 kbit/s: 8 ms per step, 480 ms, 8 ms;
        //  - the track (82077AA Figure 5-1): 146 bytes before sector 1, then 654 bytes per sector
        //    (22 ID, 22 Gap 2, 16 sync and data mark, 512 data, 2 CRC, 80 Gap 3); the first data
        //    byte of a sector is 60 bytes after its start and is ready one byte time later.

        [Test]
        public void ReadData_waits_for_the_head_to_load_and_the_sector_to_come_round()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1);
            Clocker clk = new Clocker(fdc);
            List<long> rises = new List<long>();
            fdc.OnDRQ += r => { if (r) rises.Add(clk.Now); };
            TestDma dma = new TestDma(fdc, new byte[512], toDisk: false, terminalCount: true);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9); // at time 0
            clk.RunUntilResult();
            dma.Detach();

            // The head is ready at 8,000 us; sector 1 started at 146 x 32 = 4,672 us, so it
            // is missed and comes round again at 204,672 us; its first data byte is ready
            // 61 bytes later, at 206,624 us, and the next one byte time after that.
            Assert.That(rises.Count, Is.EqualTo(512), "one DRQ per byte");
            Assert.That(rises[0], Is.EqualTo(206_624), "first byte: head load, then the sector coming round");
            Assert.That(rises[1] - rises[0], Is.EqualTo(32), "one byte time (32 us at 250 kbit/s) between bytes");
            Assert.That(rises[511], Is.EqualTo(206_624 + 511 * 32), "the bytes come at the disk's pace");
            // Terminal Count with the last byte: the result comes after the two CRC bytes.
            Assert.That(clk.Now, Is.EqualTo(206_592 + (512 + 2) * 32), "result phase at the end of the CRC");
        }

        [Test]
        public void ReadData_at_500k_offers_a_byte_every_16_us()
        {
            string img = CreateImageRaw(1474560, new byte[1474560]);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            fdc.WritePort(PortDir, 0x00); // 500 kbit/s
            Clocker clk = new Clocker(fdc);
            List<long> rises = new List<long>();
            fdc.OnDRQ += r => { if (r) rises.Add(clk.Now); };
            TestDma dma = new TestDma(fdc, new byte[512], toDisk: false, terminalCount: true);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 18);
            clk.RunUntilResult();
            dma.Detach();

            Assert.That(rises.Count, Is.EqualTo(512));
            Assert.That(rises[1] - rises[0], Is.EqualTo(16), "8 bit cells at 500 kbit/s");
        }

        [Test]
        public void ReadData_with_the_head_still_loaded_does_not_wait_for_it()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1);
            Clocker clk = new Clocker(fdc);
            TestDma first = new TestDma(fdc, new byte[512], toDisk: false, terminalCount: true);
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            clk.RunUntilResult();
            first.Detach();
            for (int i = 0; i < 7; i++) fdc.ReadPort(PortData);
            Assert.That(clk.Now, Is.EqualTo(223_040));

            List<long> rises = new List<long>();
            fdc.OnDRQ += r => { if (r) rises.Add(clk.Now); };
            TestDma second = new TestDma(fdc, new byte[512], toDisk: false, terminalCount: true);
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 2, n: 2, eot: 9);
            clk.RunUntilResult();
            second.Detach();

            // Sector 2 starts 146 + 654 = 800 bytes after the index, at 225,600 us in this
            // turn; with no head load wait it is caught at once: first byte at 225,600 + 61 x 32.
            Assert.That(rises[0], Is.EqualTo(227_552), "the loaded head reads the next sector to come round");
        }

        [Test]
        public void ReadData_after_the_head_unloaded_waits_for_it_again()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 1, hlt: 1); // HUT 16 ms at 8 MHz: 32 ms here
            Clocker clk = new Clocker(fdc);
            TestDma first = new TestDma(fdc, new byte[512], toDisk: false, terminalCount: true);
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            clk.RunUntilResult();
            first.Detach();
            for (int i = 0; i < 7; i++) fdc.ReadPort(PortData);

            // 223,040 + 32,000 = 255,040: the head has unloaded. Start the next read at 400,000,
            // on the index: the head is ready at 408,000, sector 1 (4,672 us into the turn) is
            // missed, so its first byte comes one turn later: 604,672 + 1,952 = 606,624.
            clk.Run(400_000 - clk.Now);
            List<long> rises = new List<long>();
            fdc.OnDRQ += r => { if (r) rises.Add(clk.Now); };
            TestDma second = new TestDma(fdc, new byte[512], toDisk: false, terminalCount: true);
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            clk.RunUntilResult();
            second.Detach();

            Assert.That(rises[0], Is.EqualTo(606_624), "the head load time is waited again");
        }

        [Test]
        public void ReadData_byte_not_taken_in_time_ends_with_overrun()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1);
            Clocker clk = new Clocker(fdc);

            // Nobody answers DRQ (the DMA channel is never set up).
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            clk.RunUntilResult();

            Assert.That(clk.Now, Is.EqualTo(206_656), "the overrun is found when the second byte is ready");
            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x40), "abnormal termination");
            Assert.That(st1 & 0x10, Is.EqualTo(0x10), "ST1 OR, overrun");
        }

        [Test]
        public void TerminalCount_mid_sector_ends_after_the_rest_of_the_sector_and_its_crc()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1);
            Clocker clk = new Clocker(fdc);
            TestDma dma = new TestDma(fdc, new byte[100], toDisk: false, terminalCount: true);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            clk.RunUntilResult();
            dma.Detach();

            Assert.That(dma.Moved, Is.EqualTo(100));
            Assert.That(clk.Now, Is.EqualTo(206_592 + (512 + 2) * 32), "the controller reads to the end of the sector");
            byte st0 = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            byte r = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00), "normal termination");
            Assert.That(r, Is.EqualTo(1), "a sector cut short keeps its R");
        }

        [Test]
        public void ReadData_of_a_missing_sector_ends_after_the_index_has_passed_twice()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1);
            Clocker clk = new Clocker(fdc);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 99, n: 2, eot: 9);
            clk.RunUntilResult();

            // Head ready at 8,000 us; the index passes at 200,000 and again at 400,000.
            Assert.That(clk.Now, Is.EqualTo(400_000));
            fdc.ReadPort(PortData);
            Assert.That(fdc.ReadPort(PortData) & 0x04, Is.EqualTo(0x04), "ST1 ND");
        }

        [Test]
        public void ReadId_reports_the_next_sector_to_pass_the_head()
        {
            string img = CreateImage(720 * 1024);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1);
            Clocker clk = new Clocker(fdc);

            fdc.WritePort(PortData, 0x4A); // READ ID (MFM)
            fdc.WritePort(PortData, 0x00); // drive 0, head 0
            clk.RunUntilResult();

            // Head ready at 8,000 us; sector 1 started at 4,672, sector 2 starts at
            // 4,672 + 654 x 32 = 25,600; its ID field (22 bytes) is read by 26,304.
            Assert.That(clk.Now, Is.EqualTo(26_304));
            byte st0 = fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            fdc.ReadPort(PortData);
            byte r = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x00));
            Assert.That(r, Is.EqualTo(2), "sector 2 is the next to come under the head");
        }

        [Test]
        public void Seek_takes_one_step_time_per_cylinder_and_the_drive_is_busy_meanwhile()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.InstallDrive(0, 80, 2);
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1); // 8 ms per step at 250 kbit/s
            Clocker clk = new Clocker(fdc);
            bool irq = false;
            fdc.OnIRQ += a => { if (a) irq = true; };

            fdc.WritePort(PortData, 0x0F); // SEEK
            fdc.WritePort(PortData, 0x00); // drive 0
            fdc.WritePort(PortData, 10);   // cylinder 10
            Assert.That(fdc.ReadPort(PortMsr) & 0x11, Is.EqualTo(0x01), "D0B set, CB clear: seeking, not busy");

            clk.Run(79_999);
            Assert.That(irq, Is.False, "ten steps of 8 ms are not done yet");
            clk.Run(1);
            Assert.That(irq, Is.True, "the seek ends after 80 ms");
            Assert.That(fdc.ReadPort(PortMsr) & 0x01, Is.EqualTo(0), "D0B clear");
        }

        [Test]
        public void Recalibrate_of_a_drive_that_is_not_there_ends_with_equipment_check_after_77_steps()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1); // 8 ms per step at 250 kbit/s
            Clocker clk = new Clocker(fdc);
            bool irq = false;
            fdc.OnIRQ += a => { if (a) irq = true; };

            fdc.WritePort(PortData, 0x07); // RECALIBRATE
            fdc.WritePort(PortData, 0x01); // drive 1: not installed
            clk.Run(77 * 8_000 - 1);
            Assert.That(irq, Is.False);
            clk.Run(1);
            Assert.That(irq, Is.True, "77 steps of 8 ms");

            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            byte st0 = fdc.ReadPort(PortData);
            Assert.That(st0, Is.EqualTo(0x71), "SE, EC, abnormal termination, drive 1");
        }

        // ── Sleeping over the microseconds that only count ───────────────────────

        /// <summary>
        /// A controller that sleeps over the microseconds that only count gives the same
        /// interrupts, DMA requests, status and results, on the same microseconds, as a
        /// controller clocked every microsecond.
        /// </summary>
        /// <remarks>
        /// Both controllers get the same disk, the same port traffic at the same microsecond
        /// and a DMA that answers every request at once. The sleeping one is driven the way
        /// the scheduler drives it: each call stands for its answer of
        /// <see cref="UPD765FDC.ClocksUntilWork"/> plus one microsecond. Every line change is
        /// logged with its microsecond; a change inside a skipped microsecond would be logged
        /// on the wrong one and fail the comparison. The run covers a reset, RECALIBRATE, SEEK,
        /// a two-sector READ DATA, READ ID with the head loaded and after it unloaded, a read
        /// at the wrong data rate (two turns of the disk, then missing address mark), WRITE
        /// DATA, and a seek cut short by a controller reset.
        /// </remarks>
        /// <param name="size">
        /// The image size, which sets the disk's format and rotation speed.
        /// </param>
        /// <param name="rate">
        /// The data rate the disk was recorded at (the CCR value).
        /// </param>
        /// <param name="wrongRate">
        /// A data rate the disk was not recorded at.
        /// </param>
        [TestCase(737280, (byte)0x02, (byte)0x00, TestName = "Sleeping_fdc_matches_every_microsecond_720KB")]
        [TestCase(1228800, (byte)0x00, (byte)0x02, TestName = "Sleeping_fdc_matches_every_microsecond_1_2MB")]
        [TestCase(1474560, (byte)0x00, (byte)0x01, TestName = "Sleeping_fdc_matches_every_microsecond_1_44MB")]
        public void Sleeping_controller_gives_the_lines_status_and_results_of_one_clocked_every_microsecond(int size, byte rate, byte wrongRate)
        {
            byte[] data = new byte[size];
            for (int i = 0; i < size; i++)
                data[i] = (byte)((i * 7) + (i >> 9));
            string everyImage = CreateImageRaw(size, data);
            string sleeperImage = CreateImageRaw(size, data);

            string expected = RunSleepScript(everyImage, rate, wrongRate, sleeps: false, out long everyCalls);
            string actual = RunSleepScript(sleeperImage, rate, wrongRate, sleeps: true, out long sleeperCalls);

            Assert.That(actual, Is.EqualTo(expected), "the line changes, status and results, and the microseconds they happen on");
            Assert.That(expected.Contains("IRQ+"), Is.True, "the run raised the interrupt");
            Assert.That(expected.Contains("DRQ+"), Is.True, "the run asked the DMA for bytes");
            Assert.That(sleeperCalls, Is.LessThan(everyCalls / 20), "the controller slept between its timed events");
        }

        /// <summary>
        /// Every port access and every DMA call wakes the controller first, so a sleeping
        /// controller is brought up to the present before it answers.
        /// </summary>
        [Test]
        public void Port_accesses_dma_calls_and_reset_wake_the_controller()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            int wakes = 0;
            fdc.AttachWake(() => wakes++, UPD765FDC.ClockHz);

            fdc.ReadPort(PortMsr);
            Assert.That(wakes, Is.EqualTo(1), "a port read");
            fdc.PeekPort(PortMsr);
            // A look changes nothing, and what can be read does not move while the controller sleeps.
            Assert.That(wakes, Is.EqualTo(1), "a debug peek");
            fdc.WritePort(PortDor, 0x1C);
            Assert.That(wakes, Is.EqualTo(2), "a port write");
            fdc.DmaRead();
            Assert.That(wakes, Is.EqualTo(3), "a DMA read");
            fdc.DmaWrite(0);
            Assert.That(wakes, Is.EqualTo(4), "a DMA write");
            fdc.TerminalCount();
            Assert.That(wakes, Is.EqualTo(5), "the Terminal Count");
            fdc.Reset();
            Assert.That(wakes, Is.EqualTo(6), "a chip reset");
        }

        /// <summary>
        /// An idle controller sleeps until woken, and a seeking one sleeps until the
        /// microsecond its step pulses are done.
        /// </summary>
        [Test]
        public void Idle_controller_sleeps_until_woken_and_a_seek_until_its_end()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.InstallDrive(0, 80, 2);
            EnableController(fdc);
            Assert.That(fdc.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken), "the reset interrupt is on the line: nothing timed");
            DrainResetInterrupt(fdc);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1); // 8 ms per step at 250 kbit/s

            fdc.WritePort(PortData, 0x0F); // SEEK
            fdc.WritePort(PortData, 0x00); // drive 0
            fdc.WritePort(PortData, 10);   // cylinder 10
            // Ten steps of 8 ms end on microsecond 80,000 (see the seek timing test above).
            Assert.That(fdc.ClocksUntilWork(), Is.EqualTo(80_000 - 1), "the seek's end is the next work");
        }

        /// <summary>
        /// A default tick (clock count 0, as a caller clocking by hand may pass) stands for one
        /// microsecond, as it did before the controller could sleep.
        /// </summary>
        [Test]
        public void Default_tick_counts_one_microsecond()
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            fdc.InstallDrive(0, 80, 2);
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Specify(fdc, srt: 0xC, hut: 0xF, hlt: 1); // 8 ms per step at 250 kbit/s
            bool irq = false;
            fdc.OnIRQ += a => { if (a) irq = true; };

            fdc.WritePort(PortData, 0x0F); // SEEK
            fdc.WritePort(PortData, 0x00); // drive 0
            fdc.WritePort(PortData, 10);   // cylinder 10
            SchedulerTick none = default;
            for (int i = 0; i < 79_999; i++)
                fdc.Clock(in none);
            Assert.That(irq, Is.False, "ten steps of 8 ms are not done after 79,999 default ticks");
            fdc.Clock(in none);
            Assert.That(irq, Is.True, "the seek ends on the 80,000th");
        }

        // Runs the same port traffic on one controller, clocked every microsecond or driven by
        // its sleep answers, and returns everything it did with the microsecond of each.
        private static string RunSleepScript(string image, byte rate, byte wrongRate, bool sleeps, out long calls)
        {
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            Assert.That(fdc.LoadDiskImage(0, image), Is.True);
            StepRunner run = new StepRunner(fdc, sleeps);
            StringBuilder log = new StringBuilder();
            bool irq = false;
            fdc.OnIRQ += a =>
            {
                irq = a;
                log.Append(run.Now).Append(a ? " IRQ+\n" : " IRQ-\n");
            };
            fdc.OnDRQ += r => log.Append(run.Now).Append(r ? " DRQ+\n" : " DRQ-\n");

            EnableController(fdc);
            fdc.WritePort(PortDir, rate);
            run.Run(20);
            for (int i = 0; i < 4; i++)
                SenseAndLog(fdc, run, log);
            Specify(fdc, srt: 0xD, hut: 0x2, hlt: 4);

            // RECALIBRATE, then SEEK to cylinder 3, polling the status while it steps.
            IssueCommand(fdc, 0x07, 0x00);
            WaitForIrq(fdc, run, log, () => irq);
            SenseAndLog(fdc, run, log);
            IssueCommand(fdc, 0x0F, 0x00, 3);
            run.Run(1_234);
            log.Append(run.Now).Append(" MSR ").Append(fdc.ReadPort(PortMsr)).Append('\n');
            WaitForIrq(fdc, run, log, () => irq);
            SenseAndLog(fdc, run, log);

            // READ DATA of sectors 2 and 3, ended by the Terminal Count.
            byte[] read = new byte[1024];
            TestDma dma = new TestDma(fdc, read, toDisk: false, terminalCount: true);
            IssueReadData(fdc, drive: 0, c: 3, h: 0, r: 2, n: 2, eot: 9);
            WaitForResultAndLog(fdc, run, log);
            dma.Detach();
            int sum = 0;
            for (int i = 0; i < read.Length; i++)
                sum = (sum * 31) + read[i];
            log.Append("read sum ").Append(sum).Append('\n');

            // READ ID with the head still loaded, then again after it has unloaded.
            run.Run(3_000);
            IssueCommand(fdc, 0x4A, 0x00);
            WaitForResultAndLog(fdc, run, log);
            run.Run(100_000);
            IssueCommand(fdc, 0x4A, 0x00);
            WaitForResultAndLog(fdc, run, log);

            // READ DATA at a rate the disk was not recorded at: two turns, then MA.
            fdc.WritePort(PortDir, wrongRate);
            IssueReadData(fdc, drive: 0, c: 3, h: 0, r: 1, n: 2, eot: 9);
            WaitForResultAndLog(fdc, run, log);
            fdc.WritePort(PortDir, rate);

            // WRITE DATA of sector 5.
            byte[] payload = new byte[512];
            for (int i = 0; i < payload.Length; i++)
                payload[i] = (byte)(0x5A ^ i);
            TestDma write = new TestDma(fdc, payload, toDisk: true, terminalCount: true);
            IssueCommand(fdc, 0x45, 0x00, 3, 0, 5, 2, 9, 0x1B, 0xFF);
            WaitForResultAndLog(fdc, run, log);
            write.Detach();

            // A seek cut short by a controller reset, then the reset's four statuses.
            IssueCommand(fdc, 0x0F, 0x00, 40);
            run.Run(9_000);
            fdc.WritePort(PortDor, 0x00);
            run.Run(500);
            fdc.WritePort(PortDor, 0x1C);
            run.Run(10);
            for (int i = 0; i < 4; i++)
                SenseAndLog(fdc, run, log);

            // Then a long idle stretch.
            run.Run(2_000_000);
            log.Append(run.Now).Append(" MSR ").Append(fdc.ReadPort(PortMsr)).Append('\n');
            calls = run.Calls;
            return log.ToString();
        }

        // SENSE INTERRUPT STATUS, logging ST0 and PCN.
        private static void SenseAndLog(UPD765FDC fdc, StepRunner run, StringBuilder log)
        {
            fdc.WritePort(PortData, 0x08);
            log.Append(run.Now).Append(" sense ").Append(fdc.ReadPort(PortData));
            log.Append(' ').Append(fdc.ReadPort(PortData)).Append('\n');
        }

        // Lets time pass, 97 microseconds at a time, until the interrupt line is up.
        private static void WaitForIrq(UPD765FDC fdc, StepRunner run, StringBuilder log, Func<bool> irq)
        {
            for (int i = 0; i < 50_000 && !irq(); i++)
                run.Run(97);
            log.Append(run.Now).Append(" irq seen, MSR ").Append(fdc.ReadPort(PortMsr)).Append('\n');
        }

        // Polls the status every 61 microseconds until the result phase, then logs the
        // result bytes.
        private static void WaitForResultAndLog(UPD765FDC fdc, StepRunner run, StringBuilder log)
        {
            for (int i = 0; i < 100_000 && (fdc.ReadPort(PortMsr) & (RQM | DIO | CB)) != (RQM | DIO | CB); i++)
                run.Run(61);
            log.Append(run.Now).Append(" result");
            while ((fdc.ReadPort(PortMsr) & (RQM | DIO | CB)) == (RQM | DIO | CB))
                log.Append(' ').Append(fdc.ReadPort(PortData));
            log.Append('\n');
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        // Bring the controller out of reset with motor + DMA/IRQ enable, drive 0. The BIOS
        // pulses reset low then high; the rising NRESET edge is what arms the reset IRQ.
        private static void EnableController(UPD765FDC fdc)
        {
            fdc.WritePort(PortDor, 0x00); // NRESET=0 — hold in reset
            fdc.WritePort(PortDor, 0x1C); // NRESET | DMA_IRQ_EN | MOTOR0 — rising edge
        }

        // Consume the reset-generated interrupt via one SENSE INTERRUPT STATUS.
        private static void DrainResetInterrupt(UPD765FDC fdc)
        {
            fdc.WritePort(PortData, 0x08); // SENSE INTERRUPT STATUS
            fdc.ReadPort(PortData);        // ST0
            fdc.ReadPort(PortData);        // PCN
        }

        // Let time pass, one microsecond per Clock, until the interrupt line rises; give up
        // after five seconds of controller time.
        private static void ClockUntilIrq(UPD765FDC fdc)
        {
            bool irq = false;
            FdcInterruptHandler watch = a => { if (a) irq = true; };
            fdc.OnIRQ += watch;
            SchedulerTick tick = new SchedulerTick(0, 0);
            for (int i = 0; i < 5_000_000 && !irq; i++)
                fdc.Clock(tick);
            fdc.OnIRQ -= watch;
        }

        // Let time pass until the controller is in its result phase (RQM, DIO and CB all set);
        // give up after five seconds. Returns the number of Clocks (microseconds) it took.
        private static int ClockUntilResult(UPD765FDC fdc)
        {
            SchedulerTick tick = new SchedulerTick(0, 0);
            int clocks = 0;
            while (clocks < 5_000_000 && (fdc.ReadPort(PortMsr) & (RQM | DIO | CB)) != (RQM | DIO | CB))
            {
                fdc.Clock(tick);
                clocks++;
            }
            return clocks;
        }

        // Read count bytes through the test DMA, ending with the Terminal Count, and let time
        // pass until the result phase.
        private static byte[] ReadViaDma(UPD765FDC fdc, int count)
        {
            byte[] buffer = new byte[count];
            TestDma dma = new TestDma(fdc, buffer, toDisk: false, terminalCount: true);
            ClockUntilResult(fdc);
            dma.Detach();
            return buffer;
        }

        // Write the payload through the test DMA, ending with the Terminal Count, and let time
        // pass until the result phase. Returns the number of bytes the controller asked for.
        private static int WriteViaDma(UPD765FDC fdc, byte[] payload)
        {
            TestDma dma = new TestDma(fdc, payload, toDisk: true, terminalCount: true);
            ClockUntilResult(fdc);
            dma.Detach();
            return dma.Moved;
        }

        // SPECIFY: step rate, head unload and head load times, DMA mode.
        private static void Specify(UPD765FDC fdc, byte srt, byte hut, byte hlt)
        {
            fdc.WritePort(PortData, 0x03);
            fdc.WritePort(PortData, (byte)((srt << 4) | hut));
            fdc.WritePort(PortData, (byte)(hlt << 1));
        }

        private static void IssueReadData(UPD765FDC fdc, byte drive, byte c, byte h, byte r, byte n, byte eot)
        {
            // 0x46 = READ DATA (0x06) | MFM (0x40).
            byte hds = (byte)((h << 2) | (drive & 0x03));
            IssueCommand(fdc, 0x46, hds, c, h, r, n, eot, 0x1B, 0xFF);
        }

        private static void IssueCommand(UPD765FDC fdc, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
                fdc.WritePort(PortData, bytes[i]);
        }

        // Create a temp flat disk image of the given size; optionally seed sector 0.
        private string CreateImage(int size, byte[]? sector0 = null)
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-nec-tests");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "fdc-" + Guid.NewGuid().ToString("N") + ".img");

            byte[] data = new byte[size];
            if (sector0 != null)
                Array.Copy(sector0, 0, data, 0, Math.Min(sector0.Length, size));

            File.WriteAllBytes(path, data);
            _tempFiles.Add(path);
            return path;
        }

        // Write an exact-size image with caller-supplied raw contents (used to seed a sector
        // at an arbitrary byte offset so geometry/offset arithmetic can be validated).
        private string CreateImageRaw(int size, byte[] data)
        {
            string dir = Path.Combine(Path.GetTempPath(), "retrocore-nec-tests");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "fdc-" + Guid.NewGuid().ToString("N") + ".img");

            byte[] image = new byte[size];
            Array.Copy(data, 0, image, 0, Math.Min(data.Length, size));
            File.WriteAllBytes(path, image);
            _tempFiles.Add(path);
            return path;
        }

        // Clocks the controller and counts the Clocks: Now is the controller time in
        // microseconds, counted from its construction.
        private sealed class Clocker
        {
            private readonly UPD765FDC _fdc;
            private readonly SchedulerTick _tick = new SchedulerTick(0, 0);

            public Clocker(UPD765FDC fdc)
            {
                _fdc = fdc;
            }

            public long Now { get; private set; }

            public void Run(long clocks)
            {
                for (long i = 0; i < clocks; i++)
                {
                    Now++;
                    _fdc.Clock(_tick);
                }
            }

            public void RunUntilResult()
            {
                long limit = Now + 10_000_000;
                while (Now < limit && (_fdc.ReadPort(PortMsr) & (RQM | DIO | CB)) != (RQM | DIO | CB))
                {
                    Now++;
                    _fdc.Clock(_tick);
                }
            }
        }

        // Lets time pass on a controller either one microsecond per Clock, or the way the
        // scheduler drives a sleeping device: each Clock stands for the controller's answer of
        // ClocksUntilWork plus one, never past the end of the run asked for. Now is the
        // microsecond the last Clock ended on; Calls counts the Clocks.
        private sealed class StepRunner
        {
            private readonly UPD765FDC _fdc;
            private readonly bool _sleeps;

            public StepRunner(UPD765FDC fdc, bool sleeps)
            {
                _fdc = fdc;
                _sleeps = sleeps;
            }

            public long Now { get; private set; }

            public long Calls { get; private set; }

            public void Run(long clocks)
            {
                long end = Now + clocks;
                while (Now < end)
                {
                    long batch = 1;
                    if (_sleeps)
                    {
                        long idle = _fdc.ClocksUntilWork();
                        batch = idle >= end - Now ? end - Now : idle + 1;
                    }
                    Now += batch;
                    Calls++;
                    _fdc.Clock(new SchedulerTick(0, 0, batch));
                }
            }
        }

        // Stands in for the 8237's channel 2: on every rising DRQ it moves one byte (DmaRead
        // into the buffer, or DmaWrite from it) and, at the end of the count, sends the
        // Terminal Count, in the order the 8237 does both.
        private sealed class TestDma
        {
            private readonly UPD765FDC _fdc;
            private readonly byte[] _buffer;
            private readonly bool _toDisk;
            private readonly bool _terminalCount;
            private readonly FdcDataRequestHandler _handler;

            public TestDma(UPD765FDC fdc, byte[] buffer, bool toDisk, bool terminalCount)
            {
                _fdc = fdc;
                _buffer = buffer;
                _toDisk = toDisk;
                _terminalCount = terminalCount;
                _handler = OnDrq;
                fdc.OnDRQ += _handler;
            }

            public int Moved { get; private set; }

            public void Detach() => _fdc.OnDRQ -= _handler;

            private void OnDrq(bool requesting)
            {
                if (!requesting || Moved >= _buffer.Length)
                    return;
                if (_toDisk)
                    _fdc.DmaWrite(_buffer[Moved]);
                else
                    _buffer[Moved] = _fdc.DmaRead();
                Moved++;
                if (Moved == _buffer.Length && _terminalCount)
                    _fdc.TerminalCount();
            }
        }

        // ── Data rate (DSR 0x3F6 / CCR 0x3F7 bits 1-0) ──────────────────────────────
        //
        // A disk is readable only at the rate its density was recorded at (Intel 82077AA
        // datasheet: 00 = 500, 01 = 300, 10 = 250, 11 = 1000 kbit/s; 250 kbit/s after a chip
        // reset). At another rate no ID field is found: abnormal termination, ST1 MA. Found
        // 2026-11-02: with no rate model a 1.44 MB disk read at 250 kbit/s "worked", the PC/AT
        // BIOS recorded 720 KB media, and SCO Xenix 386 read its root directory with 9
        // sectors per track and failed to start.

        [TestCase(1474560, (byte)0x02, TestName = "WrongRate_1_44MB_at_250k_fails")]
        [TestCase(1474560, (byte)0x01, TestName = "WrongRate_1_44MB_at_300k_fails")]
        [TestCase(737280, (byte)0x00, TestName = "WrongRate_720KB_at_500k_fails")]
        public void Read_at_a_rate_the_disk_was_not_recorded_at_ends_with_missing_address_mark(int size, byte rate)
        {
            string img = CreateImageRaw(size, new byte[size]);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            fdc.WritePort(PortDir, rate);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            ClockUntilResult(fdc);
            byte st0 = fdc.ReadPort(PortData);
            byte st1 = fdc.ReadPort(PortData);
            Assert.That(st0 & 0xC0, Is.EqualTo(0x40), "ST0 IC = 01, abnormal termination");
            Assert.That(st1 & 0x01, Is.EqualTo(0x01), "ST1 MA, missing address mark");
        }

        [TestCase(1474560, (byte)0x00, TestName = "RightRate_1_44MB_at_500k_reads")]
        [TestCase(737280, (byte)0x02, TestName = "RightRate_720KB_at_250k_reads")]
        public void Read_at_the_recorded_rate_succeeds(int size, byte rate)
        {
            byte[] data = new byte[size];
            data[0] = 0x5A;
            string img = CreateImageRaw(size, data);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);
            fdc.WritePort(PortDir, rate);

            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            Assert.That(ReadViaDma(fdc, 512)[0], Is.EqualTo((byte)0x5A));
        }

        [Test]
        public void Chip_reset_selects_250k_and_the_dsr_also_sets_the_rate()
        {
            string img = CreateImageRaw(1474560, new byte[1474560]);
            UPD765FDC fdc = new UPD765FDC(Base, 8, "FDC");
            EnableController(fdc);
            DrainResetInterrupt(fdc);
            Assert.That(fdc.LoadDiskImage(0, img), Is.True);

            // After the chip reset the rate is 250 kbit/s: a 1.44 MB disk does not read.
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            ClockUntilResult(fdc);
            Assert.That(fdc.ReadPort(PortData) & 0xC0, Is.EqualTo(0x40), "250 kbit/s after reset: abnormal");
            for (int i = 0; i < 6; i++) fdc.ReadPort(PortData);

            // 500 kbit/s through the DSR (0x3F6) instead of the CCR.
            fdc.WritePort(Base + 6, 0x00);
            IssueReadData(fdc, drive: 0, c: 0, h: 0, r: 1, n: 2, eot: 9);
            Assert.That(fdc.ReadPort(PortMsr) & 0x40, Is.EqualTo(0), "execution phase, no result yet: the read started");
        }
    }
}
