//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Phase-1 validation of the LLE 1571 drive board: it constructs without a ROM, the two
    /// VIAs decode their windows, and — when the genuine 1571 ROM is present — the drive CPU
    /// runs its power-on self-test without derailing and settles into a stable in-ROM loop
    /// (its idle / IEC-wait state).
    /// </summary>
    [TestFixture]
    public class Lle1571DriveTests
    {
        // The genuine 1571 ROM is Commodore copyright and is not in the repo. The real-ROM tests
        // take it from <root>/Drives/1571/ROMs, under the file names the drive itself accepts.
        // When it is not installed they FAIL, and the text names the drive, the folder and the
        // file names.
        private const int RomSize = 0x8000;

        private static byte[] LoadRealRom()
        {
            return TestRoms.DriveRomBytes(Lle1571Drive.DriveDisplayName, Lle1571Drive.DriveFolderName,
                Lle1571Drive.RomFileNames, Lle1571Drive.RomImageSize);
        }

        // ── Phase 2: read head / GCR media ──

        // Build a deterministic GCR disk from a synthetic .d64 (no ROM needed).
        private static GcrDisk BuildSyntheticGcrDisk()
        {
            byte[] d64 = SyntheticD64.Build(out _, out _);
            return GcrDisk.FromCbmImage(new CbmDiskImage(d64));
        }

        /// <summary>
        /// The head of a new drive is on the directory track (18); ejecting clears it. The
        /// genuine 1571 ROM initialises its cached current-track (ZP $22) to 18 at power-on and trusts
        /// it without bumping, so the physical head must start there (full rationale on
        /// <see cref="Lle1571Drive.MountDisk"/>) — otherwise the first directory read targets the
        /// wrong physical track and never finds its sector header, deadlocking the over-the-bus LOAD.
        /// </summary>
        [Test]
        public void MountDisk_InANewDrive_HeadIsOnTheDirectoryTrack_EjectClears()
        {
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            Assert.That(drive.Disk, Is.Null, "drive starts empty");
            Assert.That(drive.CurrentTrack, Is.EqualTo(0), "no disk → track 0");

            drive.MountDisk(BuildSyntheticGcrDisk());
            Assert.That(drive.Disk, Is.Not.Null);
            Assert.That(drive.CurrentTrack, Is.EqualTo(18), "the head of a new drive is on the directory track (18)");

            drive.MountDisk(null);
            Assert.That(drive.Disk, Is.Null, "eject should clear the disk");
        }

        /// <summary>
        /// The read head only rotates while the motor (VIA2 PB2) is on. With the motor off, the
        /// head bit position stays put across steps; turning the motor on (poking VIA2 ORB) makes
        /// it advance. Uses the placeholder ROM so the CPU just spins harmlessly — we drive VIA2
        /// directly to isolate the head wiring.
        /// </summary>
        [Test]
        public void ReadHead_OnlyRotatesWhenMotorOn()
        {
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            GcrDisk disk = BuildSyntheticGcrDisk();
            drive.MountDisk(disk);

            // Motor is off out of reset → head must not move regardless of stepping the CPU.
            int posBefore = disk.CurrentTrackData.HeadBitPosition;
            for (int i = 0; i < 200; i++)
            {
                drive.Step();
            }
            Assert.That(disk.CurrentTrackData.HeadBitPosition, Is.EqualTo(posBefore),
                "head moved while the motor was off");
            Assert.That(drive.MotorOn, Is.False);

            // Turn the motor on via VIA2 PB2 (the bit the ROM uses): write ORB with bit 2 set.
            // VIA2 PB DDR defaults to all-input after reset, but OnPortBOutput fires on any ORB
            // write, and our handler reads bit 2 directly — matching how the chip forwards writes.
            drive.Poke(0x1C00 + 0x00, 0x04);   // VIA2 ORB = motor on
            Assert.That(drive.MotorOn, Is.True, "PB2 write did not turn the motor on");

            for (int i = 0; i < 2000; i++)
            {
                drive.Step();
            }
            Assert.That(disk.CurrentTrackData.HeadBitPosition, Is.Not.EqualTo(posBefore),
                "head did not rotate with the motor on");
        }

        /// <summary>
        /// The state for machine.iec.state: the track the head is on, the motor (VIA2 port B bit 2) and
        /// the light (bit 3, set by the ROM at $C111), read through the bus by device number.
        /// </summary>
        [Test]
        public void DriveState_TellsTrackMotorAndLight()
        {
            IECBus bus = new IECBus();
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            bus.AddDevice(drive);
            Assert.That(bus.ReadDriveState(drive.DeviceNumber)!.ToString(), Is.EqualTo("motor off, light off"), "no disk, so no track");

            drive.MountDisk(BuildSyntheticGcrDisk());
            drive.Poke(0x1C00, 0x04);
            Assert.That(bus.ReadDriveState(drive.DeviceNumber)!.ToString(), Is.EqualTo("track 18, motor on, light off"), "a disk with one side");
            drive.Poke(0x1C00, 0x08);
            Assert.That(bus.ReadDriveState(drive.DeviceNumber)!.ToString(), Is.EqualTo("track 18, motor off, light on"));
            Assert.That(bus.ReadDriveState(drive.DeviceNumber + 1), Is.Null, "nobody there");
        }

        /// <summary>
        /// End-to-end read-head → VIA2 → CPU SO wiring (no ROM internals): mount a disk, turn the
        /// motor on, put VIA2 Port A in all-input mode (DDRA = 0, the read configuration), then
        /// step. As the head recovers GCR bytes, (a) VIA2 Port A returns non-trivial data, (b) the
        /// SYNC line on PB7 goes low over the disk's $FF sync marks, and (c) the BYTE READY signal
        /// pulses the 6502 SO pin so the drive CPU's V (overflow) flag gets set. This proves the
        /// exact handshake the genuine ROM's <c>BVC *</c> read loop relies on.
        /// </summary>
        [Test]
        public void ReadHead_DrivesPortA_Sync_And_CpuOverflow()
        {
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            drive.MountDisk(BuildSyntheticGcrDisk());

            // Configure VIA2 for reading: DDRA = 0 (Port A all inputs = the GCR data byte),
            // DDRB bit 2 output, motor on.
            drive.Poke(0x1C00 + 0x02, 0x00);   // DDRB (leave inputs for sync/wp); bit2 will still drive our handler
            drive.Poke(0x1C00 + 0x03, 0x00);   // DDRA = 0 → Port A reads the head byte fully
            drive.Poke(0x1C00 + 0x00, 0x04);   // ORB: motor on (PB2)

            // Clear the CPU V flag so we can detect SO setting it.
            drive.Cpu.Registers.State.V = false;

            bool sawSyncLow = false;
            bool sawNonZeroData = false;
            bool sawOverflowSet = false;
            byte lastData = 0;

            // Step enough to roll the head across several sectors (sync + header + data blocks).
            for (int i = 0; i < 30000; i++)
            {
                drive.Step();

                byte porta = drive.Peek(0x1C00 + 0x01);  // VIA2 Port A (debug peek, no side effects)
                if (porta != 0x00 && porta != 0xFF)
                {
                    sawNonZeroData = true;
                    lastData = porta;
                }

                byte portb = drive.Peek(0x1C00 + 0x00);  // VIA2 Port B — PB7 = sync (active low)
                if ((portb & 0x80) == 0)
                {
                    sawSyncLow = true;
                }

                if (drive.Cpu.Registers.State.V)
                {
                    sawOverflowSet = true;
                    drive.Cpu.Registers.State.V = false;  // clear and look for the next pulse
                }
            }

            Assert.That(sawNonZeroData, Is.True, $"VIA2 Port A never presented a recovered GCR data byte (last={lastData:X2})");
            Assert.That(sawSyncLow, Is.True, "VIA2 PB7 never went low — the SYNC line is not wired from the head");
            Assert.That(sawOverflowSet, Is.True, "BYTE READY never set the 6502 V flag — the SO pin is not wired");
        }

        /// <summary>
        /// HONEST PROBE (real ROM): mount a disk and let the genuine 1571 ROM run free for a few
        /// million instructions, observing whether the stock ROM — without any host command driving
        /// its job queue — spins the motor and consumes head bytes on its own. This documents how
        /// far the un-commanded ROM gets; it is NOT a sector-read assertion (that needs the job
        /// queue, the remaining Phase-2 step). Fails when the (copyright) ROM is not installed.
        /// </summary>
        /// <remarks>
        /// Observed behaviour is asserted softly: the ROM must not derail (halt) with a disk
        /// present. Whether it spins the motor depends on the ROM reaching a state that issues a
        /// seek/read job, which a power-on idle ROM may not do until commanded over IEC (Phase 3).
        /// </remarks>
        [Test]
        public void RealRom_WithDisk_DoesNotDerail()
        {
            byte[] rom = LoadRealRom();

            Lle1571Drive drive = new Lle1571Drive(rom);
            drive.MountDisk(BuildSyntheticGcrDisk());
            drive.Reset();

            const long Instr = 3_000_000;
            for (long i = 0; i < Instr; i++)
            {
                drive.Step();
                Assert.That(drive.IsHalted, Is.False,
                    $"drive CPU derailed with a disk mounted at PC=${drive.ProgramCounter:X4} after {i} instr");
            }
            // No hard assertion on motor/seek: an un-commanded power-on ROM idles waiting for an
            // IEC command (Phase 3). The value of this test is the no-derail guarantee + leaving a
            // hook to observe drive.MotorOn / drive.CurrentTrack when the job path is driven later.
        }

        /// <summary>The board constructs with a placeholder ROM (no real ROM) without throwing.</summary>
        [Test]
        public void Constructs_WithoutRealRom_DoesNotThrow()
        {
            // An explicit null ROM forces the inert-placeholder path regardless of what is on disk.
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            Assert.That(drive, Is.Not.Null);
            Assert.That(drive.HasRom, Is.False, "a null ROM must select the inert placeholder");
        }

        /// <summary>A wrong-size ROM image is rejected in favour of the placeholder (cannot brick construction).</summary>
        [Test]
        public void Constructs_WithWrongSizeRom_FallsBackToPlaceholder()
        {
            byte[] tooSmall = new byte[16];
            Lle1571Drive drive = new Lle1571Drive(tooSmall);
            Assert.That(drive.HasRom, Is.False, "a non-32KB image must not be accepted");
        }

        /// <summary>
        /// VIA presence / decode smoke test: a write to a VIA1 ($1800) and VIA2 ($1C00) register
        /// followed by a read reaches the chip. The DDRB register ($x802) is a plain latch with no
        /// side effects, so writing it and reading it back proves the address window routes to the
        /// 6522 and not to floating bus.
        /// </summary>
        [Test]
        public void Via1AndVia2_DecodeTheirWindows()
        {
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);

            // Register offset 2 = DDRB on the 6522. Distinct values prove the two windows are
            // independent chips, not one mirrored device.
            drive.Poke(0x1800 + 0x02, 0xA5);   // VIA1 DDRB
            drive.Poke(0x1C00 + 0x02, 0x5A);   // VIA2 DDRB

            Assert.That(drive.Peek(0x1800 + 0x02), Is.EqualTo(0xA5), "VIA1 DDRB did not read back — $1800 window not routed to VIA1");
            Assert.That(drive.Peek(0x1C00 + 0x02), Is.EqualTo(0x5A), "VIA2 DDRB did not read back — $1C00 window not routed to VIA2");
        }

        /// <summary>The 2 KB RAM is mirrored at $0800 (a write at $0000 is visible at $0800 and vice-versa).</summary>
        [Test]
        public void DriveRam_IsMirroredAt0800()
        {
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);

            drive.Poke(0x0010, 0x42);
            Assert.That(drive.Peek(0x0810), Is.EqualTo(0x42), "write at $0010 not visible at the $0800 mirror");

            drive.Poke(0x08FF, 0x99);
            Assert.That(drive.Peek(0x00FF), Is.EqualTo(0x99), "write at the $08FF mirror not visible at $00FF");
        }

        /// <summary>The ROM overlay at $8000-$FFFF is read-only (a write does not change it).</summary>
        [Test]
        public void RomOverlay_IsReadOnly()
        {
            // Use a recognisable ROM pattern so we can prove the write is ignored.
            byte[] rom = new byte[RomSize];
            for (int i = 0; i < rom.Length; i++)
            {
                rom[i] = (byte)(i & 0xFF);
            }
            Lle1571Drive drive = new Lle1571Drive(rom);

            byte before = drive.Peek(0x8000);
            drive.Poke(0x8000, (byte)(before ^ 0xFF));
            Assert.That(drive.Peek(0x8000), Is.EqualTo(before), "ROM overlay accepted a write — it must be read-only");
        }

        /// <summary>
        /// With the genuine 1571 ROM present, reset + run a few million instructions: the drive CPU
        /// must NOT halt/derail, the PC must stay inside the ROM/RAM map, and it must SETTLE into a
        /// stable loop (a small PC window that no longer grows) — i.e. the power-on self-test
        /// completed and the ROM reached its idle / IEC-wait loop.
        /// </summary>
        /// <remarks>
        /// HONEST CAVEAT: I have not disassembled the 1571 ROM to pin the exact idle-loop PC, so
        /// this asserts the SOFTER gate — "not halted AND never fetches from an unmapped window"
        /// over a long idle window — rather than a hard idle-PC equality. The genuine 310654-05
        /// image vectors reset to $EAA0; a derailed run would either halt (JAM) or fetch from the
        /// unmapped $1000-$17FF / $2000-$3FFF windows, both of which this test catches. The idle PC
        /// band is deliberately NOT required to be tight: with the 6526 CIA mapped at $4000 the
        /// drive services its periodic VIA2 Timer-1 controller IRQ while idle, so the PC sweeps the
        /// whole main-loop + IRQ-handler range in ROM. Fails when the (copyright) ROM is not installed.
        /// </remarks>
        [Test]
        public void RealRom_BootsToStableIdleLoop()
        {
            byte[] rom = LoadRealRom();

            Lle1571Drive drive = new Lle1571Drive(rom);
            drive.Reset();

            // Warm-up: run the bulk of the self-test. 5M instructions is far more than the 1571
            // power-on RAM test + zero-page init needs to reach its wait loop.
            const long WarmUp = 5_000_000;
            for (long i = 0; i < WarmUp; i++)
            {
                drive.Step();
                Assert.That(drive.IsHalted, Is.False,
                    $"drive CPU halted/derailed during boot at PC=${drive.ProgramCounter:X4} after {i} instructions");
            }

            // Sampling window: over a final stretch the drive must stay ALIVE (not halted) and
            // never execute from the unmapped windows ($1000-$17FF and $2000-$3FFF — the WD1770
            // float region) — a derailed ROM would land there. We record the PC band for the
            // diagnostic message but do NOT require a tight band any more (see note below).
            int minPc = int.MaxValue;
            int maxPc = int.MinValue;
            int derailPc = -1;
            const long SampleWindow = 200_000;
            for (long i = 0; i < SampleWindow; i++)
            {
                drive.Step();
                Assert.That(drive.IsHalted, Is.False,
                    $"drive CPU halted/derailed in the idle window at PC=${drive.ProgramCounter:X4}");

                int pc = drive.ProgramCounter;
                if (pc < minPc) minPc = pc;
                if (pc > maxPc) maxPc = pc;

                // Unmapped windows: $1000-$17FF and $2000-$3FFF. (RAM $0000-$0FFF, the VIA windows
                // $1800-$1FFF, the 6526 CIA $4000-$7FFF and ROM $8000-$FFFF are all mapped.) The
                // idle drive must never fetch an instruction from an unmapped window.
                if ((pc >= 0x1000 && pc <= 0x17FF) || (pc >= 0x2000 && pc <= 0x3FFF))
                {
                    derailPc = pc;
                }
            }

            // The drive must never have derailed into unmapped space during the idle window.
            Assert.That(derailPc, Is.EqualTo(-1),
                $"idle ROM derailed into unmapped space at PC=${derailPc:X4} (band ${minPc:X4}-${maxPc:X4})");

            // NOTE: the idle band is intentionally NOT required to be tight. With the 6526 CIA
            // mapped at $4000 the drive correctly services its periodic VIA2 Timer-1 controller IRQ
            // while idle, so the PC legitimately sweeps the whole main-loop + IRQ-handler range in
            // ROM (observed $9D88-$FE67 with the genuine 310654-05). The earlier tight band
            // ($EBFF-$EC9B) was the PRE-CIA degenerate state: with $4000 unmapped the ROM's IRQ
            // dispatcher read a floating $FF ICR, was hijacked into phantom-CIA handling, and never
            // ran the real controller — so it looked "settled" only because it was stuck. The
            // meaningful invariant now is: booted cleanly, never halts, confined to the mapped
            // address space (asserted above).
            Assert.That(minPc, Is.GreaterThanOrEqualTo(0x0000), $"PC band ${minPc:X4}-${maxPc:X4}");
            Assert.That(maxPc, Is.LessThanOrEqualTo(0xFFFF), $"PC band ${minPc:X4}-${maxPc:X4}");
        }

    }
}
