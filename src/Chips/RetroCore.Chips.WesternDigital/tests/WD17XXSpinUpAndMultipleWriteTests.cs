//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The spin-up of the motor, Write Sector with the m flag, and the times of the controllers, each as Western Digital's
    /// data sheets describe them.
    /// </summary>
    /// <remarks>
    /// Sources, by the short names used below:
    ///  - 179X: FD179X-02 data sheet, May 1980.
    ///  - 279X: WD279X-02 data sheet, in the Storage Management Products Handbook of 1984, pages 111-132.
    ///  - 177X: WD1770/1772 data sheet, same handbook, pages 43-66; "1986" is the sheet WD177X-00 of 1986, and "1772-02"
    ///    the sheet WD1772-02 in the same handbook.
    /// A test without a source says what RetroCore does where no document tells.
    /// </remarks>
    [TestFixture]
    public class WD17XXSpinUpAndMultipleWriteTests
    {
        private const long Millisecond = 1_000_000;
        private const long Turn = 200 * Millisecond;
        private const long ByteTime = 32_000;

        private const int Busy = 0x01;
        private const int Request = 0x02;
        private const int LostData = 0x04;
        private const int NotFound = 0x10;
        private const int SpinUpDone = 0x20;
        private const int WriteProtect = 0x40;
        private const int MotorOn = 0x80;

        private const int SectorSize = 256;
        private const int SectorsPerTrack = 18;

        private WD17XXFDC _fdc = null!;
        private byte[] _image = null!;
        private bool _interrupt;
        private bool _request;
        private int _interrupts;
        private long _now;

        // 40 tracks of 18 sectors of 256 bytes, every byte EEh.
        private void Create(ChipType chip, bool hasDisk = true, FdcTimingMode mode = FdcTimingMode.Accurate)
        {
            _fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC", chip: chip);
            _interrupt = false;
            _request = false;
            _interrupts = 0;
            _now = 0;
            _fdc.OnIrqtRequest += delegate(InterruptType line, bool level)
            {
                if (line == InterruptType.Interrupt)
                {
                    if (level && !_interrupt) _interrupts++;
                    _interrupt = level;
                }
                else
                {
                    _request = level;
                }
            };
            _fdc.SetReady(true);
            _fdc.Reset();
            _image = new byte[40 * SectorsPerTrack * SectorSize];
            _image.AsSpan().Fill(0xEE);
            if (hasDisk) Insert();
            _fdc.TimingMode = mode;
            _fdc.Write(2, 1);
        }

        private void Insert() => FloppyTestHarness.WireInMemory(_fdc, _image, "disk.dsk", writeProtected: false);

        private void Run(long nanoseconds)
        {
            _now += nanoseconds;
            _fdc.Clock(new SchedulerTick(_now, 0));
        }

        private int Status() => _fdc.PeekPort(0);

        // The disk starts just behind the index pulse, which lasts 3.25 ms, so the first one comes that much early.
        private static long TimeOfPulse(int number) => number * Turn - FloppyTiming.IndexPulseWidthNs;

        #region Times

        /// <summary>
        /// 6 pulses of spin-up (177X page 48, 1986 page 1-7), 9 idle turns for the motor (1986 page 1-7, 1772-02 page 1-32),
        /// 15 for the head (179X page 6, 279X page 119) and 5 for a search (179X pages 6 and 11, 177X page 51).
        /// </summary>
        [Test]
        public void CountsOfTurns()
        {
            Assert.That(FloppyTiming.MotorSpinupIndexPulses, Is.EqualTo(6));
            Assert.That(FloppyTiming.MotorSpindownIdleRevs, Is.EqualTo(9));
            Assert.That(FloppyTiming.HeadUnloadIdleIndexPulses, Is.EqualTo(15));
            Assert.That(FloppyTiming.AddressMarkSearchGiveupIndexPulses, Is.EqualTo(5));
        }

        /// <summary>
        /// 30 ms of head settling for E = 1 and for V = 1 (179X page 11, 279X page 118, 177X page 48), 15 ms on the WD1772
        /// (1772-02 page 1-32).
        /// </summary>
        [Test]
        public void HeadSettling([Values] ChipType chip)
        {
            long settle = (chip == ChipType.WD1772 ? 15 : 30) * Millisecond;
            Assert.That(FloppyTiming.SettleTimeNs(chip), Is.EqualTo(settle));
            Assert.That(FloppyTiming.PostSeekStabilisationNs(chip), Is.EqualTo(settle));
            Assert.That(FloppyTiming.Type1CommandNs(chip, 1, 3, verify: true), Is.EqualTo(36 * Millisecond + settle));
            Assert.That(FloppyTiming.Type1CommandNs(chip, 1, 3, verify: false), Is.EqualTo(36 * Millisecond));
            Assert.That(FloppyTiming.Type1CommandNs(chip, 1, -1, verify: false), Is.Zero);
        }

        /// <summary>
        /// 125 kbit/s in single and 250 kbit/s in double density (177X page 43), and 300 turns a minute (177X page 48).
        /// </summary>
        [Test]
        public void BytesAndTurns()
        {
            Assert.That(FloppyTiming.ByteTransferNs(doubleDensity: false), Is.EqualTo(8 * 1_000_000_000L / 125_000));
            Assert.That(FloppyTiming.ByteTransferNs(doubleDensity: true), Is.EqualTo(8 * 1_000_000_000L / 250_000));
            Assert.That(FloppyTiming.IndexPeriodNs(), Is.EqualTo(Turn));
            Assert.That(FloppyTiming.IndexPeriodNs(360), Is.EqualTo(166_666_666));
            Assert.That(FloppyTiming.RevolutionNs(0), Is.Zero);
            Assert.That(FloppyTiming.TrackBytesStandardDD, Is.EqualTo(Turn / ByteTime));
        }

        /// <summary>
        /// The shortest index pulse the chips take is 20 µs with a 1 MHz clock (179X page 22, 279X page 130, 177X page 64).
        /// </summary>
        [Test]
        public void IndexPulse_IsLongEnough()
        {
            Assert.That(FloppyTiming.IndexPulseWidthNs, Is.GreaterThanOrEqualTo(20_000));
        }

        /// <summary>
        /// The controller waits the settling time before a verify.
        /// </summary>
        [TestCase(ChipType.FD1797, 30)]
        [TestCase(ChipType.WD1770, 30)]
        [TestCase(ChipType.WD1772, 15)]
        public void Verify_WaitsForTheHead(ChipType chip, int milliseconds)
        {
            Create(chip);
            _fdc.Write(0, 0x0C);
            Run(milliseconds * Millisecond - 1);
            Assert.That(_interrupt, Is.False);
            Run(1);
            Assert.That(_interrupt, Is.True);
        }

        #endregion Times

        #region Spin-up

        /// <summary>
        /// With h = 0 and the motor off the chip switches it on and waits for 6 index pulses before it executes the command,
        /// whatever command it is (1986 page 1-7: "all commands, except the Force Interrupt Command").
        /// </summary>
        [Test]
        public void SpinUp_ComesBeforeTheCommand(
            [Values(ChipType.WD1770, ChipType.WD1772)] ChipType chip,
            [Values(0x00, 0x10, 0x20, 0x40, 0x60, 0x80, 0x90, 0xA0, 0xC0, 0xE0, 0xF0)] int command)
        {
            Create(chip);
            _fdc.Write(0, (byte)command);
            Assert.That(Status() & Busy, Is.EqualTo(Busy), "BUSY at once");
            Assert.That(_fdc.IsIdle, Is.False, "the chip wants its clock");

            Run(TimeOfPulse(6) - 1);
            Assert.That(_interrupt || _request, Is.False, "5 pulses");
            Assert.That(Status() & Busy, Is.EqualTo(Busy));
            Assert.That(_fdc.HeadTrack, Is.Zero, "no step yet");

            Run(1);
            Run(6 * Millisecond);
            Assert.That(_interrupt || _request, Is.True, "6 pulses");
        }

        /// <summary>
        /// The steps begin at the sixth pulse: 5 of 6 ms (177X page 48) end 30 ms after it, also when the clock comes in one
        /// piece.
        /// </summary>
        [Test]
        public void SpinUp_IsExact([Values] bool isInOnePiece)
        {
            Create(ChipType.WD1770);
            _fdc.Write(3, 5);
            _fdc.Write(0, 0x10);
            long end = TimeOfPulse(6) + 30 * Millisecond;
            while (!isInOnePiece && _now < end - Millisecond) Run(Millisecond / 4);
            Run(end - 1 - _now);
            Assert.That(_interrupt, Is.False);
            Run(1);
            Assert.That(_interrupt, Is.True);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(5));
        }

        /// <summary>
        /// h = 1 is "Disable Spin-up Sequence" (1986 page 1-6): the command begins at once.
        /// </summary>
        [Test]
        public void SpinUp_IsNotForH1()
        {
            Create(ChipType.WD1772);
            _fdc.Write(0, 0x48);
            Run(6 * Millisecond);
            Assert.That(_interrupt, Is.True);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(1));
        }

        /// <summary>
        /// "If a command is issued while MO is high, the command executes immediately" (1986 pages 1-7 and 1-8). After 9 idle
        /// turns the motor is off (page 1-7), and the wait comes again.
        /// </summary>
        [Test]
        public void SpinUp_IsNotForARunningMotor()
        {
            Create(ChipType.WD1772);
            _fdc.Write(0, 0x00);
            Run(TimeOfPulse(6));
            Assert.That(_interrupt, Is.True);

            _fdc.Read(0);
            _fdc.Write(0, 0x40);
            Run(6 * Millisecond);
            Assert.That(_interrupt, Is.True, "the motor runs");

            _fdc.Read(0);
            Run(9 * Turn);
            _fdc.Write(0, 0x40);
            Run(5 * Turn);
            Assert.That(_interrupt, Is.False, "the motor was off");
            Run(Turn);
            Assert.That(_interrupt, Is.True);
        }

        /// <summary>
        /// Bit 5 of the status of a Type I command says that the 6 turns are over, bit 7 is the motor (177X page 60).
        /// </summary>
        [Test]
        public void SpinUp_InTheStatus()
        {
            Create(ChipType.WD1770);
            Assert.That(Status() & (MotorOn | SpinUpDone), Is.Zero, "motor off");
            _fdc.Write(0, 0x00);
            Assert.That(Status() & (MotorOn | SpinUpDone | Busy), Is.EqualTo(MotorOn | Busy));
            Run(TimeOfPulse(6) - 1 - _now);
            Assert.That(Status() & (MotorOn | SpinUpDone | Busy), Is.EqualTo(MotorOn | Busy), "5 pulses");
            Run(1);
            Assert.That(Status() & (MotorOn | SpinUpDone | Busy), Is.EqualTo(MotorOn | SpinUpDone), "6 pulses");
        }

        /// <summary>
        /// On Type II commands bit 5 is the record type (177X page 60), and is reset when the command is received (chart on
        /// page 51).
        /// </summary>
        [Test]
        public void SpinUp_OfARead_HasOnlyBusy()
        {
            Create(ChipType.WD1770);
            _fdc.Write(0, 0x80);
            Assert.That(Status(), Is.EqualTo(Busy));
        }

        /// <summary>
        /// The write protect input is looked at after the spin-up (charts, 177X page 51, 1986 page 1-9).
        /// </summary>
        [Test]
        public void SpinUp_ComesBeforeTheWriteProtectCheck([Values(0xA0, 0xF0)] int command)
        {
            Create(ChipType.WD1772);
            _fdc.Write(0, (byte)command);
            _fdc.SetWriteProtect(true);
            Run(TimeOfPulse(6) - 1);
            Assert.That(_interrupt, Is.False);
            Assert.That(Status(), Is.EqualTo(Busy));
            Run(Millisecond);
            Assert.That(_interrupt, Is.True);
            Assert.That(Status(), Is.EqualTo(WriteProtect));
        }

        /// <summary>
        /// Force Interrupt ends the command that waits (177X page 58). The motor is on then, so the next one begins at once
        /// (1986 page 1-8).
        /// </summary>
        [Test]
        public void SpinUp_EndsWithForceInterrupt()
        {
            Create(ChipType.WD1772);
            _fdc.Write(0, 0x40);
            Run(2 * Turn);
            _fdc.Write(0, 0xD0);
            Assert.That(Status() & (Busy | MotorOn | SpinUpDone), Is.EqualTo(MotorOn));
            Assert.That(_fdc.IsIdle, Is.True);
            Run(5 * Turn);
            Assert.That(_fdc.HeadTrack, Is.Zero, "the step does not come");
            Assert.That(_interrupt, Is.False);
            Assert.That(Status() & (Busy | MotorOn | SpinUpDone), Is.EqualTo(MotorOn | SpinUpDone));

            _fdc.Write(0, 0x40);
            Run(6 * Millisecond);
            Assert.That(_interrupt, Is.True);
        }

        /// <summary>
        /// What is waited for are index pulses (chart, 177X page 49). An empty drive gives none; they come with a disk.
        /// </summary>
        [Test]
        public void SpinUp_OfAnEmptyDrive_WaitsForADisk()
        {
            Create(ChipType.WD1770, hasDisk: false);
            _fdc.Write(0, 0x80);
            Run(100 * Turn);
            Assert.That(Status(), Is.EqualTo(Busy));
            Assert.That(_interrupt, Is.False);

            Insert();
            Run(5 * Turn);
            Assert.That(_request, Is.False);
            Run(Turn + Millisecond);
            Assert.That(_request, Is.True);
        }

        /// <summary>
        /// In the Instant mode nothing takes time.
        /// </summary>
        [Test]
        public void SpinUp_TakesNoTimeInInstantMode()
        {
            Create(ChipType.WD1772, mode: FdcTimingMode.Instant);
            _fdc.Write(0, 0x00);
            Assert.That(_interrupt, Is.True);
            Assert.That(Status() & (MotorOn | SpinUpDone | Busy), Is.EqualTo(MotorOn | SpinUpDone));
        }

        /// <summary>
        /// The FD179X and WD279X have no motor output (pin tables, 179X pages 2 to 4): h is the head load flag there.
        /// </summary>
        [TestCase(ChipType.FD1793)]
        [TestCase(ChipType.WD2797)]
        public void SpinUp_IsNotForChipsWithoutAMotorPin(ChipType chip)
        {
            Create(chip);
            _fdc.Write(0, 0x40);
            Run(6 * Millisecond);
            Assert.That(_interrupt, Is.True);
        }

        #endregion Spin-up

        #region Write Sector, multiple

        // Gives the chip a byte for each request, all with the same value, and says how many it took.
        private int Feed(byte value, int limit)
        {
            int count = 0;
            for (int i = 0; i < 4 && count < limit; i++)
            {
                while (_request && count < limit)
                {
                    _fdc.Write(3, value);
                    count++;
                    i = 0;
                    if (_fdc.TimingMode == FdcTimingMode.Accurate) Run(ByteTime);
                }

                Run(ByteTime);
            }

            return count;
        }

        private void AssertSector(int track, int sector, byte value)
        {
            int start = (track * SectorsPerTrack + sector - 1) * SectorSize;
            byte[] expected = new byte[SectorSize];
            expected.AsSpan().Fill(value);
            Assert.That(_image.AsSpan(start, SectorSize).ToArray(), Is.EqualTo(expected), "sector " + sector);
        }

        private void Begin(ChipType chip, FdcTimingMode mode, int command, int sector)
        {
            Create(chip, mode: mode);
            _fdc.Write(3, 2);
            _fdc.Write(0, 0x18);
            Run(Turn);
            _fdc.Read(0);
            _interrupts = 0;
            _fdc.Write(2, (byte)sector);
            _fdc.Write(0, (byte)command);
            if (!_request) Run(ByteTime);
        }

        /// <summary>
        /// With m = 1 the sector register counts up and sector after sector is written, until Force Interrupt (179X pages 11
        /// and 12, 279X page 121, 177X page 51). There is one interrupt, at the end of the command.
        /// </summary>
        [Test]
        public void MultipleWrite_GoesOnUntilForceInterrupt(
            [Values(ChipType.FD1793, ChipType.FD1797, ChipType.WD2797, ChipType.WD1772)] ChipType chip,
            [Values] FdcTimingMode mode)
        {
            Begin(chip, mode, 0xB8, sector: 3);
            for (int i = 0; i < 3; i++)
            {
                Assert.That(_fdc.Read(2), Is.EqualTo(3 + i));
                Assert.That(Feed((byte)(0x30 + i), SectorSize), Is.EqualTo(SectorSize));
                Assert.That(_interrupts, Is.Zero);
                Assert.That(Status() & Busy, Is.EqualTo(Busy));
            }

            Assert.That(_fdc.Read(2), Is.EqualTo(6));
            _fdc.Write(0, 0xD0);
            Assert.That(Status() & Busy, Is.Zero);

            AssertSector(2, 2, 0xEE);
            AssertSector(2, 3, 0x30);
            AssertSector(2, 4, 0x31);
            AssertSector(2, 5, 0x32);
            AssertSector(2, 6, 0xEE);
        }

        /// <summary>
        /// "If the Sector Register exceeds the number of sectors on the track, the Record-Not-Found status bit will be set"
        /// (179X page 12), after a search of 5 turns (279X pages 121 and 122, 177X page 51).
        /// </summary>
        [Test]
        public void MultipleWrite_EndsBehindTheLastSector(
            [Values(ChipType.FD1797, ChipType.WD2797, ChipType.WD1770)] ChipType chip,
            [Values] FdcTimingMode mode)
        {
            Begin(chip, mode, 0xB8, sector: 17);
            Assert.That(Feed(0x77, 5000), Is.EqualTo(2 * SectorSize));

            if (mode == FdcTimingMode.Accurate)
            {
                Assert.That(_interrupts, Is.Zero);
                Assert.That(Status() & Busy, Is.EqualTo(Busy), "it searches");
                Run(5 * Turn - 10 * ByteTime);
                Assert.That(_interrupts, Is.Zero);
                Run(10 * ByteTime);
            }

            Assert.That(_interrupts, Is.EqualTo(1));
            Assert.That(Status(), Is.EqualTo(NotFound));
            Assert.That(_fdc.Read(2), Is.EqualTo(19));
            AssertSector(2, 16, 0xEE);
            AssertSector(2, 17, 0x77);
            AssertSector(2, 18, 0x77);
            AssertSector(3, 1, 0xEE);
        }

        /// <summary>
        /// "If m = 0, a single sector is read or written and an interrupt is generated" (179X page 11). The m flag of the
        /// command before does not count.
        /// </summary>
        [Test]
        public void SingleWrite_IsOneSector([Values] FdcTimingMode mode)
        {
            Begin(ChipType.WD1772, mode, 0x98, sector: 1);
            _fdc.Write(0, 0xD0);
            _fdc.Write(2, 3);
            _fdc.Write(0, 0xA8);
            Run(ByteTime);
            Assert.That(Feed(0x55, 5000), Is.EqualTo(SectorSize));
            Assert.That(_interrupts, Is.EqualTo(1));
            Assert.That(Status(), Is.Zero);
            Assert.That(_fdc.Read(2), Is.EqualTo(3));
            AssertSector(2, 3, 0x55);
            AssertSector(2, 4, 0xEE);
        }

        /// <summary>
        /// A host that has no byte for the next sector: INTRQ, BUSY reset, LOST DATA, and the sector stays as it was (charts,
        /// 179X page 12 and 177X page 54).
        /// </summary>
        [Test]
        public void MultipleWrite_EndsWhenTheHostHasNoMore([Values] FdcTimingMode mode)
        {
            Begin(ChipType.WD1772, mode, 0xB8, sector: 3);
            Assert.That(Feed(0x42, SectorSize), Is.EqualTo(SectorSize));
            Run(50 * ByteTime);
            Assert.That(_request, Is.True);
            Assert.That(_interrupts, Is.Zero);
            Run(12 * ByteTime);
            Assert.That(_request, Is.False);
            Assert.That(_interrupts, Is.EqualTo(1));
            Assert.That(Status() & (Busy | Request | LostData), Is.EqualTo(LostData));
            AssertSector(2, 3, 0x42);
            AssertSector(2, 4, 0xEE);
        }

        /// <summary>
        /// Once the first byte of a sector is there the wait is over.
        /// </summary>
        [Test]
        public void MultipleWrite_LooksForTheFirstByteOnly()
        {
            Begin(ChipType.WD1772, FdcTimingMode.Accurate, 0xB8, sector: 3);
            Feed(0x42, SectorSize + 1);
            Run(Turn);
            Assert.That(_interrupts, Is.Zero);
            Assert.That(Feed(0x42, SectorSize - 1), Is.EqualTo(SectorSize - 1));
            AssertSector(2, 4, 0x42);
        }

        /// <summary>
        /// The write protect input is looked at again before each sector (box 4 of the charts, 179X page 11, 177X page 51).
        /// </summary>
        [Test]
        public void MultipleWrite_LooksAtWriteProtectForEachSector([Values] FdcTimingMode mode)
        {
            Begin(ChipType.FD1793, mode, 0xB8, sector: 3);
            Feed(0x42, SectorSize - 1);
            _fdc.SetWriteProtect(true);
            Assert.That(Feed(0x42, 5000), Is.EqualTo(1));
            Assert.That(_interrupts, Is.EqualTo(1));
            Assert.That(Status(), Is.EqualTo(WriteProtect));
            AssertSector(2, 4, 0xEE);
        }

        #endregion Write Sector, multiple
    }
}
