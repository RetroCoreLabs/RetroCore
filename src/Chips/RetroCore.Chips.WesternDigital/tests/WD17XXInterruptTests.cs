//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Interrupt-driven (line-level) tests for <see cref="WD17XXFDC"/>.
    ///
    /// The polled path (read the status register, test the BUSY / DRQ bits) is
    /// covered by <see cref="WD17XXFloppyBootTests"/>. THIS fixture covers the
    /// OTHER way a host drives the chip: by wiring the /INTRQ and /DRQ pins to a
    /// CPU interrupt input (as the Dragon32/64 DragonDOS cartridge does) and
    /// reacting to edges instead of polling.
    ///
    /// Every test subscribes a <see cref="FloppyTestHarness.IrqRecorder"/> to
    /// <see cref="WD17XXFDC.OnIrqtRequest"/> and asserts the exact edges the chip
    /// produces — command completion raising /INTRQ, a status-register read
    /// clearing it, /DRQ rising to request a write byte and falling once the CPU
    /// services it, and the Force-Interrupt "immediate" latch holding /INTRQ
    /// asserted across status reads.
    /// </summary>
    [TestFixture]
    public class WD17XXInterruptTests
    {
        // ------------------------------------------------------------------
        // /INTRQ — asserted on command completion, cleared by status read
        // ------------------------------------------------------------------

        [Test]
        public void Restore_RaisesIntrqOnCompletion()
        {
            // A Type I command (Restore) completes synchronously in this model
            // and pulses /INTRQ. An interrupt-driven host takes the ISR here
            // instead of polling BUSY.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, FloppyTestHarness.StandardTiki400k(), "irq.dsk", writeProtected: true);

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0x08);     // Restore (head-load)

            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.True,
                "Restore must raise a rising edge on /INTRQ when it completes.");
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "/INTRQ must be left ASSERTED after the command completes.");
        }

        [Test]
        public void StatusRead_ClearsIntrq()
        {
            // Real hardware clears /INTRQ as a side effect of reading the status
            // register. An ISR reads status to learn why it was interrupted, and
            // that read must drop the line.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, FloppyTestHarness.StandardTiki400k(), "irq.dsk", writeProtected: true);

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0x08);     // Restore → /INTRQ asserts
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True, "precondition: /INTRQ asserted");

            fdc.Read(0);            // Read status register → /INTRQ must clear

            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.False,
                "Reading the status register must clear /INTRQ (falling edge).");
        }

        // ------------------------------------------------------------------
        // /INTRQ on an UNMOUNTED drive — Type I must still complete the command
        // ------------------------------------------------------------------

        [Test]
        public void Seek_OnUnmountedDrive_RaisesIntrq_AndTerminates()
        {
            // Regression: a Type I Seek to a drive with NO disk mounted must still
            // TERMINATE and pulse /INTRQ — exactly as the real WD179X does (it
            // always asserts /INTRQ at command completion, even on an error). The
            // chip used to return silently on ExecuteSeek's no-disk path WITHOUT
            // raising /INTRQ, so an interrupt-driven host (DragonDOS routes FDC
            // /INTRQ → PIA1 CB1 → FIRQ) blocked forever waiting for a completion
            // that never came — that hung NitrOS-9 on `dir /d1` when drive 1 had no
            // floppy. Restore/Step/StepIn/StepOut already did this; Seek was the gap.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            // Deliberately do NOT wire/insert any floppy: insertedFloppy is null.

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(2, 0x05);     // Data register = desired track 5
            fdc.Write(0, 0x10);     // Seek (Type I)

            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.True,
                "Seek on an unmounted drive must raise /INTRQ so an interrupt-driven host does not hang.");
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "/INTRQ must be left ASSERTED after the command completes.");

            // BUSY (S0) must be clear — the command terminated rather than stalling
            // forever in the BUSY state (which is what stranded the host driver).
            byte status = fdc.Read(0);
            Assert.That((status & (byte)StatusForType1Commands.BUSY), Is.EqualTo(0),
                "The command must have terminated (BUSY clear), not stalled busy on the empty drive.");
        }

        [Test]
        public void Seek_OnUnmountedDrive_NotReadyPin_FlagsNotReady()
        {
            // When the READY input pin is also deasserted (a multi-drive board that
            // ties READY to "selected drive present"), the Type I status must flag
            // S7 NOT_READY — S7 is an inverted copy of the READY pin (datasheet),
            // recomputed on every status read.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(false);    // READY pin deasserted
            fdc.Reset();

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(2, 0x05);     // Data register = desired track 5
            fdc.Write(0, 0x10);     // Seek (Type I)

            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.True,
                "Seek must still complete (raise /INTRQ) even with READY deasserted.");

            byte status = fdc.Read(0);
            Assert.That((status & (byte)StatusForType1Commands.NOT_READY), Is.EqualTo((byte)StatusForType1Commands.NOT_READY),
                "S7 NOT_READY must be set while the READY pin is deasserted.");
        }

        [Test]
        public void AllType1Commands_OnUnmountedDrive_RaiseIntrq()
        {
            // Lock the invariant for the WHOLE Type I family: none of them may
            // leave an interrupt-driven host hanging on an empty drive. Each of
            // Restore (0x0X), Seek (0x1X), Step (0x2X), StepIn (0x4X), StepOut
            // (0x6X) must pulse /INTRQ on the no-disk path.
            byte[] type1Commands = { 0x00, 0x10, 0x20, 0x40, 0x60 };

            for (int i = 0; i < type1Commands.Length; i++)
            {
                byte cmd = type1Commands[i];

                WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
                fdc.SetReady(true);
                fdc.Reset();
                // No floppy wired in → insertedFloppy is null.

                FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

                fdc.Write(0, cmd);

                Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.True,
                    $"Type I command 0x{cmd:X2} on an unmounted drive must raise /INTRQ.");
            }
        }

        [Test]
        public void ReadSector_OnUnmountedDrive_ReadyHigh_ReportsRecordNotFound()
        {
            // With the READY pin tied HIGH (as DragonDOS wires it) a Read Sector to
            // an EMPTY drive must report RECORD_NOT_FOUND — the chip spins looking
            // for the sector ID, finds none, and times out. It must NOT report
            // NOT_READY (S7 can never assert on a board that holds READY high) and
            // must NOT raise /DRQ (no data is found). Returning the wrong status was
            // why NitrOS-9's ddisk derailed on `dir /d1` for an unmounted drive.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);     // READY pin HIGH, DragonDOS style
            fdc.Reset();
            // No floppy wired in → insertedFloppy is null.

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x80);     // Read Sector (Type II)

            Assert.That(irq.SawAssert(InterruptType.DataRequest), Is.False,
                "An empty drive must not raise /DRQ — there is no data to transfer.");
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "Read Sector must still assert /INTRQ on completion so the ISR is released.");

            byte status = fdc.Read(0);
            Assert.That((status & (byte)StatusForType23Commands.RECORD_NOT_FOUND), Is.EqualTo((byte)StatusForType23Commands.RECORD_NOT_FOUND),
                "READY-high empty drive must report RECORD_NOT_FOUND.");
            Assert.That((status & (byte)StatusForType23Commands.NOT_READY), Is.EqualTo(0),
                "READY-high board can never assert S7 NOT_READY.");
        }

        [Test]
        public void ReadSector_OnUnmountedDrive_ReadyLow_ReportsNotReady()
        {
            // The complementary case: when the READY pin is DEASSERTED (multi-drive
            // boards that gate READY off drive-select), a Read Sector to an empty
            // drive reports S7 NOT_READY and refuses to execute. Guards against the
            // RNF change above leaking into the READY-low path.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(false);    // READY pin deasserted
            fdc.Reset();

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x80);     // Read Sector (Type II)

            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "Read Sector must assert /INTRQ on completion even when not ready.");

            byte status = fdc.Read(0);
            Assert.That((status & (byte)StatusForType23Commands.NOT_READY), Is.EqualTo((byte)StatusForType23Commands.NOT_READY),
                "READY-low empty drive must report S7 NOT_READY.");
        }

        [Test]
        public void ReadSector_OnUnmountedDrive_AccurateMode_DefersIntrq_NotSynchronous()
        {
            // THE root-cause fix for the `dir /d1` derail: in Accurate timing the
            // empty-drive completion /INTRQ must NOT fire on the command-write bus
            // cycle. Firing it synchronously delivers the host's NMI while its
            // command-setup code is still running and corrupts its stack (NitrOS-9
            // ddisk's NMIService blindly drops a fixed stack frame → the 6809
            // derails into RAM → the screen fills with garbage). The interrupt must
            // be DEFERRED and assert only once the scheduler clock reaches the due
            // time (the real chip spins ~5 index pulses before RECORD_NOT_FOUND).
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.TimingMode = FdcTimingMode.Accurate;
            fdc.SetReady(true);
            fdc.Reset();

            FloppyTimingHarness h = new FloppyTimingHarness(fdc);

            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x80);     // Read Sector on empty drive

            // No synchronous /INTRQ, and BUSY held pending the deferred completion.
            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.False,
                "Accurate-mode empty-drive read must NOT fire /INTRQ synchronously on the command write.");
            Assert.That((h.PeekStatus() & 0x01), Is.EqualTo(0x01),
                "BUSY must be held until the deferred completion.");

            // Advance past the RNF give-up time (5 index pulses @300 RPM ≈ 1 s).
            h.AdvanceMs(1500);

            Assert.That(h.SawAssert(InterruptType.Interrupt), Is.True,
                "After the deferred delay the completion /INTRQ must assert.");
            Assert.That((h.PeekStatus() & (byte)StatusForType23Commands.RECORD_NOT_FOUND), Is.EqualTo((byte)StatusForType23Commands.RECORD_NOT_FOUND),
                "The deferred completion publishes RECORD_NOT_FOUND for a READY-high empty drive.");
        }

        // ------------------------------------------------------------------
        // /DRQ — interrupt-driven WRITE: chip requests each byte via /DRQ
        // ------------------------------------------------------------------

        [Test]
        public void WriteSector_RaisesDrq_AndServicingItLowersDrq()
        {
            // Write Sector is the canonical interrupt-driven WRITE: the chip
            // raises /DRQ to demand the next byte; the host's ISR writes one byte
            // to the Data Register, which deasserts /DRQ until the chip is ready
            // for the following byte.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            // Non-write-protected so the write command actually starts.
            FloppyTestHarness.WireInMemory(fdc, FloppyTestHarness.StandardTiki400k(), "irq.dsk", writeProtected: false);

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0x08);     // Restore to track 0
            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0xA0);     // Write Sector (Type II)

            Assert.That(irq.SawAssert(InterruptType.DataRequest), Is.True,
                "Write Sector must raise /DRQ to request the first data byte.");
            Assert.That(irq.LastLevel(InterruptType.DataRequest), Is.True,
                "/DRQ must be ASSERTED while the chip waits for the next byte.");

            fdc.Write(3, 0x5A);     // ISR services the request: write one byte

            Assert.That(irq.SawRelease(InterruptType.DataRequest), Is.True,
                "/DRQ must drop once the CPU writes the requested byte to the Data Register.");
            Assert.That(irq.LastLevel(InterruptType.DataRequest), Is.True,
                "Without timing the chip is ready for the next byte at once and asks for it.");
        }

        // ------------------------------------------------------------------
        // Interrupt-driven READ: /INTRQ + DRQ status bit, /DRQ drops at EOT
        // ------------------------------------------------------------------

        [Test]
        public void ReadSector_RaisesDrqDuringTransfer_AndIntrqOnlyAtCompletion()
        {
            // Hardware-accurate Read Sector sequencing (WD179x datasheet + XRoar
            // wd279x.c): on the command the chip sets BUSY and raises /DRQ for the
            // first byte but does NOT raise /INTRQ; /INTRQ fires ONLY at the end of
            // the transfer (state read_sector_3: "status &= ~BUSY; SET_INTRQ").
            // This matters on the Dragon, where /INTRQ → /NMI — a start-of-command
            // /INTRQ fired a premature NMI and aborted DragonDOS's boot read.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();

            // Put recognisable bytes in sector 1 (offset 0) of a 400 KB image:
            // 512-byte sectors, so the 512th read is the last byte of the sector.
            byte[] disk = FloppyTestHarness.StandardTiki400k();
            disk[0] = 0xAA;
            disk[1] = 0xBB;
            disk[511] = 0xCC;
            FloppyTestHarness.WireInMemory(fdc, disk, "irq.dsk", writeProtected: true);

            fdc.Write(0, 0x08);     // Restore
            fdc.Read(0);            // clear the Restore-completion /INTRQ before we watch
            fdc.Write(2, 0x01);     // Sector register = 1

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0x80);     // Read Sector (Type II)

            // /DRQ rises for the first byte; /INTRQ must NOT have fired yet.
            Assert.That(irq.LastLevel(InterruptType.DataRequest), Is.True,
                "Read Sector must raise /DRQ to request the first data byte.");
            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.False,
                "Read Sector must NOT raise /INTRQ at the start — only at completion.");

            // BUSY + DRQ are both visible to a poller during the transfer.
            byte status = fdc.Read(0);
            Assert.That((status & 0x01), Is.EqualTo(0x01), "BUSY must be set during the transfer.");
            Assert.That((status & 0x02), Is.EqualTo(0x02), "DRQ status bit must be set (poller-visible).");

            // Drain the whole 512-byte sector through the Data Register.
            byte first = fdc.Read(3);
            byte second = fdc.Read(3);
            for (int i = 2; i < 511; i++) fdc.Read(3);

            // Still mid-transfer before the final byte: no completion /INTRQ yet.
            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.False,
                "/INTRQ must not fire until the last sector byte is read.");

            byte last = fdc.Read(3);

            Assert.That(first, Is.EqualTo((byte)0xAA));
            Assert.That(second, Is.EqualTo((byte)0xBB));
            Assert.That(last, Is.EqualTo((byte)0xCC));

            // The final Data Register read completes the transfer: /DRQ drops and
            // /INTRQ asserts (the command-complete interrupt → /NMI on the Dragon).
            Assert.That(irq.LastLevel(InterruptType.DataRequest), Is.False,
                "/DRQ must be deasserted once the last sector byte has been read.");
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "/INTRQ must assert at end-of-transfer to signal command completion.");
        }

        // ------------------------------------------------------------------
        // Force Interrupt — "immediate" (I3=1) latches /INTRQ through reads
        // ------------------------------------------------------------------

        [Test]
        public void ForceInterruptImmediate_LatchesIntrq_AcrossStatusReads()
        {
            // Force Interrupt with the immediate flag (D8) asserts /INTRQ and the
            // chip then IGNORES the normal "status read clears /INTRQ" rule until
            // a reset / a fresh command. This is the behaviour the WD179X note
            // warns about ("requires a RESET"). Contrast with StatusRead_ClearsIntrq.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, FloppyTestHarness.StandardTiki400k(), "irq.dsk", writeProtected: true);

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0xD8);     // Force Interrupt, I3=1 (immediate interrupt)
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "Force Interrupt (immediate) must assert /INTRQ.");

            int edgesBefore = irq.Count;
            fdc.Read(0);            // Status read MUST NOT clear the latched /INTRQ

            Assert.That(irq.Count, Is.EqualTo(edgesBefore),
                "Immediate-interrupt mode must not emit a falling edge on a status read.");
            Assert.That(irq.LastLevel(InterruptType.Interrupt), Is.True,
                "/INTRQ must stay ASSERTED across status reads in immediate-interrupt mode.");
        }

        [Test]
        public void ForceInterruptNonImmediate_IntrqStillClearsOnStatusRead()
        {
            // The complementary case: Force Interrupt with I0-I3 = 0 (D0) does NOT
            // set the immediate latch, so the ordinary clear-on-status-read rule
            // still applies. Guards against a regression that would make every
            // Force Interrupt sticky.
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, FloppyTestHarness.StandardTiki400k(), "irq.dsk", writeProtected: true);

            // First complete a Restore so /INTRQ is asserted, then issue D0.
            fdc.Write(0, 0x08);     // Restore → /INTRQ asserts
            fdc.Read(0);            // clear it

            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0xD0);     // Force Interrupt, I0-I3 = 0 (just clears BUSY)
            fdc.Read(0);            // status read should be free to clear /INTRQ

            // If anything asserted /INTRQ here it must also have been cleared.
            bool? level = irq.LastLevel(InterruptType.Interrupt);
            Assert.That(level is null || level == false, Is.True,
                "Non-immediate Force Interrupt must leave /INTRQ clearable by a status read.");
        }
    }
}
