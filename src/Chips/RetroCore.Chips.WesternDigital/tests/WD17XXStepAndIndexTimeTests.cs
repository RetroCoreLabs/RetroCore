//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Times of the floppy controllers in accurate mode: the four stepping rates of the FD179X family,
    /// the settling time, the time of a byte in both densities, and the index pulse.
    /// </summary>
    /// <remarks>
    /// Sources: Western Digital, FD179X-02 data sheet (stepping rates and head settling at a clock of 1
    /// MHz, the clock for 5 1/4 inch drives), and the WD177X-00 data sheet: 125 and 250 Kbits a second in
    /// single and double density, and a drive of 300 turns a minute.
    /// </remarks>
    [TestFixture]
    public class WD17XXStepAndIndexTimeTests
    {
        private const long Microsecond = 1_000;
        private const long Millisecond = 1_000_000;

        private WD17XXFDC _fdc = null!;
        private long _now;
        private long _interruptAt;
        private readonly List<long> _dataRequests = new List<long>();

        private void Mount(ChipType chip, int track)
        {
            _fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC", chip: chip);
            _fdc.SetReady(true);
            _fdc.Reset();
            FloppyTestHarness.WireInMemory(_fdc, new byte[80 * 2 * 9 * 512], "disk.st", writeProtected: true);
            _fdc.Write(3, (byte)track);
            _fdc.Write(0, 0x18);
            _fdc.Read(0);
            _fdc.TimingMode = FdcTimingMode.Accurate;
            _now = 0;
            _interruptAt = -1;
            _dataRequests.Clear();
            _fdc.OnIrqtRequest += delegate(InterruptType line, bool level)
            {
                if (level && line == InterruptType.Interrupt)
                {
                    _interruptAt = _now;
                }
                else if (level && line == InterruptType.DataRequest)
                {
                    _dataRequests.Add(_now);
                }
            };
        }

        private void AdvanceTo(long time)
        {
            _now = time;
            _fdc.Clock(new SchedulerTick(time, 0));
        }

        /// <summary>
        /// Runs in steps until the interrupt comes, and gives its time.
        /// </summary>
        private long TimeOfInterrupt(long step, long limit)
        {
            while (_interruptAt < 0 && _now < limit)
            {
                AdvanceTo(_now + step);
            }

            return _interruptAt;
        }

        /// <summary>
        /// A step takes 6, 12, 20 or 30 ms, by bits 1 and 0 of the command, for restore, seek, step in
        /// and step out, and 30 ms more with the verify bit set.
        /// </summary>
        [Test]
        public void SteppingRates(
            [Values(ChipType.FD1791, ChipType.FD1793, ChipType.FD1797, ChipType.WD2793, ChipType.WD2797)] ChipType chip,
            [Values(0, 1, 2, 3)] int rate,
            [Values(0, 1)] int verify)
        {
            long[] rates = { 6, 12, 20, 30 };
            bool isInverted = chip == ChipType.FD1791;
            // Restore, seek to 25, step in, step out. The steps have the update flag (bit 4) set: without it the track
            // register is one off, and the verify looks for five turns (FD179X-02 data sheet, page 10).
            int[] commands = { 0x00, 0x10, 0x50, 0x70 };
            int[] steps = { 20, 5, 1, 1 };
            for (int i = 0; i < commands.Length; i++)
            {
                if (isInverted)
                {
                    // Its data lines are upside down: the same bytes, inverted.
                    MountInverted(chip);
                }
                else
                {
                    Mount(chip, 20);
                    _fdc.Write(3, 25);
                }

                int command = commands[i] | (verify << 2) | rate;
                _fdc.Write(0, (byte)(isInverted ? ~command : command));
                long expected = (steps[i] * rates[rate]) + (verify * 30);
                Assert.That(TimeOfInterrupt(Millisecond, 2000 * Millisecond), Is.EqualTo(expected * Millisecond), "command $" + command.ToString("X2"));
            }
        }

        private void MountInverted(ChipType chip)
        {
            _fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC", chip: chip);
            _fdc.SetReady(true);
            _fdc.Reset();
            FloppyTestHarness.WireInMemory(_fdc, new byte[80 * 2 * 9 * 512], "disk.st", writeProtected: true);
            _fdc.Write(3, unchecked((byte)~20));
            _fdc.Write(0, unchecked((byte)~0x18));
            _fdc.Read(0);
            _fdc.Write(3, unchecked((byte)~25));
            _fdc.TimingMode = FdcTimingMode.Accurate;
            _now = 0;
            _interruptAt = -1;
            _fdc.OnIrqtRequest += delegate(InterruptType line, bool level)
            {
                if (level && line == InterruptType.Interrupt)
                {
                    _interruptAt = _now;
                }
            };
        }

        /// <summary>
        /// A byte takes 32 microseconds in double density and 64 in single density: the time between two
        /// data requests while a sector is read.
        /// </summary>
        [TestCase(true, 32)]
        [TestCase(false, 64)]
        public void ByteTime(bool isDoubleDensity, int microseconds)
        {
            Mount(ChipType.WD1772, 0);
            _fdc.SetDoubleDensity(isDoubleDensity);
            _fdc.Write(2, 1);
            _fdc.Write(0, 0x88);
            int taken = 0;
            while (_interruptAt < 0 && _now < 1000 * Millisecond)
            {
                AdvanceTo(_now + Microsecond);
                if (_dataRequests.Count > taken)
                {
                    _fdc.Read(3);
                    taken++;
                }
            }

            Assert.That(taken, Is.EqualTo(512), "bytes");
            for (int i = 1; i < _dataRequests.Count; i++)
            {
                Assert.That(_dataRequests[i] - _dataRequests[i - 1], Is.EqualTo(microseconds * Microsecond), "byte " + i);
            }
        }

        /// <summary>
        /// The index bit of the status (bit 1) after a type I command comes once a turn, every 200 ms at 300
        /// turns a minute.
        /// </summary>
        /// <remarks>
        /// How long the pulse lasts is up to the drive: 1 to 5.5 ms (TEAC FD-35HFN specification, section
        /// 8.3.10). The 3.25 ms here are the middle of that.
        /// </remarks>
        [Test]
        public void IndexPulse_ComesOnceATurn()
        {
            Mount(ChipType.WD1772, 0);
            _fdc.Write(0, 0x08);
            List<long> starts = new List<long>();
            List<long> ends = new List<long>();
            bool last = true;
            for (long time = 0; time < 1100 * Millisecond; time += 10 * Microsecond)
            {
                AdvanceTo(time);
                bool isIndex = (_fdc.PeekPort(0) & 0x02) != 0;
                if (isIndex && !last)
                {
                    starts.Add(time);
                }
                else if (!isIndex && last)
                {
                    ends.Add(time);
                }

                last = isIndex;
            }

            Assert.That(starts.Count, Is.EqualTo(5), "pulses");
            for (int i = 1; i < starts.Count; i++)
            {
                Assert.That(starts[i] - starts[i - 1], Is.EqualTo(200 * Millisecond), "from pulse " + i + " to the next");
            }

            for (int i = 0; i < starts.Count; i++)
            {
                Assert.That(ends[i + 1] - starts[i], Is.EqualTo(3_250 * Microsecond).Within(10 * Microsecond), "length of pulse " + i);
            }
        }

        /// <summary>
        /// The index bit is the drive's: it comes with an empty drive too, and not without a drive.
        /// </summary>
        /// <remarks>
        /// That an empty drive turns is what RetroCore does; no document was found.
        /// </remarks>
        [TestCase(true)]
        [TestCase(false)]
        public void IndexPulse_NeedsADrive(bool isPresent)
        {
            Mount(ChipType.WD1772, 0);
            _fdc.RemoveFloppy();
            _fdc.SetAllowEmptyDrivePresent(true);
            _fdc.SetDrivePresent(isPresent);
            _fdc.Write(0, 0x08);
            int seen = 0;
            for (long time = 0; time < 1000 * Millisecond; time += Millisecond)
            {
                AdvanceTo(time);
                seen += (_fdc.PeekPort(0) & 0x02) >> 1;
            }

            Assert.That(seen > 0, Is.EqualTo(isPresent));
        }
    }
}
