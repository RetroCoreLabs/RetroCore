//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Tests for the Disk II controller card hardware: boot-ROM exposure, the
    /// phase stepper, motor / drive gating, and the GCR nibble read stream.
    /// </summary>
    [TestFixture]
    public class DiskIICardTests
    {
        private static byte[] FakeBootRom()
        {
            byte[] r = new byte[256];
            for (int i = 0; i < 256; i++) r[i] = (byte)i;   // stand-in for the real 341-0027 dump
            return r;
        }

        private static byte[] FakeDisk()
        {
            byte[] d = new byte[DiskIIGcr.DiskImageSize];
            for (int t = 0; t < DiskIIGcr.Tracks; t++)
                for (int s = 0; s < 16; s++)
                    for (int i = 0; i < 256; i++)
                        d[(t * 16 + s) * 256 + i] = (byte)(t + s);
            return d;
        }

        // Soft-switch register helpers (slot-relative reg index within $C0E0..$C0EF).
        private const byte PHASE1_ON = 3, PHASE1_OFF = 2, PHASE2_ON = 5, PHASE2_OFF = 4, PHASE3_ON = 7, MOTOR_ON = 9, DRIVE1 = 10, DATA = 12, READMODE = 14;

        // The CPU clock the card is told, and the CPU cycle count it reads.
        private const int CpuClockHz = 1022727;
        private long _cycles;

        // A card with the real P6 sequencer PROM, reading this fixture's cycle count.
        private DiskIICard RealCard()
        {
            _cycles = 0;
            return new DiskIICard(FakeBootRom(), DiskIIWozTests.RealSequencerRom(), () => _cycles, CpuClockHz);
        }

        // Poll the data register every 7 cycles, as the boot ROM's LDA $C08C,X / BPL loop does, and
        // keep each byte the moment its top bit comes up.
        private byte[] ReadBytes(DiskIICard card, int count)
        {
            byte[] stream = new byte[count];
            int n = 0;
            bool wasReady = false;
            while (n < count)
            {
                _cycles += 7;
                byte value = card.ReadIo(DATA, 0);
                bool ready = (value & 0x80) != 0;
                if (ready && !wasReady)
                {
                    stream[n++] = value;
                }
                wasReady = ready;
            }
            return stream;
        }

        [Test]
        public void Ctor_RejectsWrongSizeBootRom()
        {
            Assert.Throws<ArgumentException>(() => new DiskIICard(new byte[100]));
        }

        [Test]
        public void SlotRom_IsTheBootRom()
        {
            byte[] rom = FakeBootRom();
            DiskIICard card = new DiskIICard(rom);
            Assert.That(card.SlotRom, Is.SameAs(rom));
        }

        [Test]
        public void PhaseStepper_MovesHeadToTrackOne()
        {
            DiskIICard card = new DiskIICard(FakeBootRom());
            Assert.That(card.Track, Is.EqualTo(0));
            card.ReadIo(MOTOR_ON, 0);
            card.ReadIo(PHASE1_ON, 0);   // half-track 0 → 1
            card.ReadIo(PHASE2_ON, 0);   // between the two magnets
            card.ReadIo(PHASE1_OFF, 0);  // half-track 2 = track 1
            Assert.That(card.HalfTrack, Is.EqualTo(2));
            Assert.That(card.Track, Is.EqualTo(1));
        }

        /// <summary>
        /// Two neighbouring magnets together hold the head half way between their places: a quarter track,
        /// which WOZ also calls a half-phase (WOZ 2.1 reference, "Track Number"). A magnet two places away
        /// pulls neither way.
        /// </summary>
        [Test]
        public void TwoMagnetsTogether_HoldTheHeadOnAQuarterTrack()
        {
            DiskIICard card = new DiskIICard(FakeBootRom());

            card.ReadIo(MOTOR_ON, 0);
            card.ReadIo(PHASE1_ON, 0);
            Assert.That(card.QuarterTrack, Is.EqualTo(2), "track 0.50");
            card.ReadIo(PHASE2_ON, 0);
            Assert.That(card.QuarterTrack, Is.EqualTo(3), "track 0.75");
            card.ReadIo(PHASE2_OFF, 0);
            Assert.That(card.QuarterTrack, Is.EqualTo(2), "back to the magnet that is left");
            card.ReadIo(PHASE1_OFF, 0);
            card.ReadIo(PHASE3_ON, 0);
            Assert.That(card.QuarterTrack, Is.EqualTo(2), "magnet 3 is as far up as down");
        }

        [Test]
        public void MotorOff_NoBytesComeOffTheDisk()
        {
            DiskIICard card = RealCard();
            card.MountDisk(FakeDisk(), prodosOrder: false);
            card.ReadIo(READMODE, 0);
            card.ReadIo(DRIVE1, 0);

            // Motor never started, so the disk stands still and no read pulses reach the
            // sequencer. The data register then holds one value (the PROM leaves $80 there with
            // these inputs, measured), so at most one byte ever comes ready, where a turning
            // disk gives one every 32 to 40 microseconds: 12,485 in the same 0.4 s (two turns), measured.
            int ready = 0;
            bool wasReady = false;
            for (int i = 0; i < 60_000; i++)
            {
                _cycles += 7;
                bool now = (card.ReadIo(DATA, 0) & 0x80) != 0;
                if (now && !wasReady)
                {
                    ready++;
                }
                wasReady = now;
            }
            Assert.That(ready, Is.LessThanOrEqualTo(1), "bytes that came ready with the motor off");
        }

        [Test]
        public void MountDisk_WithoutTheSequencerPROM_IsRefused()
        {
            // Every disk is read through the P6 sequencer, so a card with the boot ROM only must
            // refuse a disk rather than hand out bytes some other way.
            DiskIICard card = new DiskIICard(FakeBootRom());
            Assert.Throws<InvalidOperationException>(() => card.MountDisk(FakeDisk(), prodosOrder: false));
            Assert.That(card.HasDisk, Is.False);
        }

        [Test]
        public void SectorImage_EveryTrackFitsOneTurnOfTheDisk()
        {
            // 300 rpm = 200 ms a turn = 50,000 bit cells of 4 microseconds; a track written by a
            // real drive cannot be longer than that.
            WozImage disk = WozImage.FromSectorImage(FakeDisk(), prodosOrder: false);
            Assert.That(disk.TrackCount, Is.EqualTo(DiskIIGcr.Tracks));
            Assert.That(disk.WriteProtected, Is.False, "the file does not say; the mount does");
            for (int t = 0; t < disk.TrackCount; t++)
            {
                Assert.That(disk.BitCount(t), Is.LessThanOrEqualTo(50_000), "track " + t);
                Assert.That(disk.BitCount(t), Is.GreaterThan(45_000), "track " + t);
            }
            // Quarter tracks 4t - 1 to 4t + 1 hold track t; the half track between two tracks is empty.
            Assert.That(disk.TrackAt(0), Is.EqualTo(0));
            Assert.That(disk.TrackAt(3), Is.EqualTo(1));
            Assert.That(disk.TrackAt(5), Is.EqualTo(1));
            Assert.That(disk.TrackAt(2), Is.EqualTo(-1));
        }

        [Test]
        public void SectorImage_OfTheWrongSize_IsRefused()
        {
            Assert.Throws<System.IO.InvalidDataException>(() => WozImage.FromSectorImage(new byte[DiskIIGcr.DiskImageSize - 256], prodosOrder: false));
        }

        [Test]
        public void MotorChanged_FiresOnTransitionsOnly()
        {
            // The host drive "in use" lamp is driven by motor state CHANGES (event-driven, not polled):
            // a transition fires once; re-asserting the same state must not fire again.
            DiskIICard card = new DiskIICard(FakeBootRom());
            int events = 0;
            bool last = false;
            card.MotorChanged += (_, on) => { events++; last = on; };

            card.ReadIo(MOTOR_ON, 0);     // off → on : 1 event
            card.ReadIo(MOTOR_ON, 0);     // on → on  : no event
            Assert.That(events, Is.EqualTo(1));
            Assert.That(last, Is.True);

            const byte MOTOR_OFF = 8;
            card.ReadIo(MOTOR_OFF, 0);    // on → off : 1 event
            Assert.That(events, Is.EqualTo(2));
            Assert.That(last, Is.False);
        }

        [Test]
        public void ReadStream_ProducesValidGcr_WithAddressAndDataMarks()
        {
            DiskIICard card = RealCard();
            card.MountDisk(FakeDisk(), prodosOrder: false);
            card.ReadIo(MOTOR_ON, 0);
            card.ReadIo(DRIVE1, 0);
            card.ReadIo(READMODE, 0);

            // The sequencer builds the bytes off the turning disk.
            byte[] nibbles = ReadBytes(card, 2000);

            // Every byte that comes ready is a disk byte: a valid 6-and-2 nibble, a mark byte or sync.
            for (int i = 0; i < nibbles.Length; i++)
            {
                Assert.That(nibbles[i] & 0x80, Is.EqualTo(0x80), "byte " + i);
            }

            // The address ($D5 AA 96) and data ($D5 AA AD) prologues are present.
            bool addr = false, data = false;
            for (int i = 0; i + 2 < nibbles.Length; i++)
            {
                if (nibbles[i] == 0xD5 && nibbles[i + 1] == 0xAA)
                {
                    if (nibbles[i + 2] == 0x96) addr = true;
                    if (nibbles[i + 2] == 0xAD) data = true;
                }
            }
            Assert.That(addr, Is.True, "no address-field prologue in the read stream");
            Assert.That(data, Is.True, "no data-field prologue in the read stream");
        }

        [Test]
        public void AddressField_ReportsCurrentTrack()
        {
            DiskIICard card = RealCard();
            card.MountDisk(FakeDisk(), prodosOrder: false);
            card.ReadIo(MOTOR_ON, 0);
            card.ReadIo(DRIVE1, 0);
            card.ReadIo(READMODE, 0);

            // Step to track 1 and confirm an address field decodes track = 1.
            card.ReadIo(PHASE1_ON, 0);
            card.ReadIo(PHASE2_ON, 0);
            card.ReadIo(PHASE1_OFF, 0);
            Assert.That(card.Track, Is.EqualTo(1));

            byte[] win = ReadBytes(card, 2000);

            int trackFound = -1;
            for (int i = 0; i + 10 < win.Length; i++)
            {
                if (win[i] == 0xD5 && win[i + 1] == 0xAA && win[i + 2] == 0x96)
                {
                    // volume (2), track (2), sector (2) follow in 4-and-4.
                    trackFound = DiskIIGcr.Decode44(win[i + 5], win[i + 6]);
                    break;
                }
            }
            Assert.That(trackFound, Is.EqualTo(1));
        }
    }
}
