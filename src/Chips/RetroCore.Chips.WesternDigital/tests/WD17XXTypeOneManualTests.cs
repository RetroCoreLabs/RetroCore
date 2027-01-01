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
    /// The commands that move the head, Force Interrupt, the status register and how the other commands begin and fail,
    /// each as Western Digital's data sheets describe them.
    /// </summary>
    /// <remarks>
    /// Sources, by the short names used below:
    ///  - 179X: FD179X-02 data sheet, May 1980.
    ///  - 279X: WD279X-02 data sheet, in the Storage Management Products Handbook of 1984, pages 111-132.
    ///  - 177X: WD1770/1772 data sheet, same handbook, pages 43-66; "1986" is the sheet WD177X-00 of 1986.
    /// A test without a source says what RetroCore does where no document tells.
    /// </remarks>
    [TestFixture]
    public class WD17XXTypeOneManualTests
    {
        private const long Millisecond = 1_000_000;
        private const long Turn = 200 * Millisecond;

        private const int Busy = 0x01;
        private const int Index = 0x02;
        private const int Track0 = 0x04;
        private const int SeekError = 0x10;
        private const int NotFound = 0x10;
        private const int HeadLoaded = 0x20;
        private const int SpinUpDone = 0x20;
        private const int Protected = 0x40;
        private const int NotReady = 0x80;
        private const int MotorOn = 0x80;

        // Bits 7 to 2 and 0: the index bit comes and goes with the turning disk.
        private const int AllButIndex = 0xFD;

        private WD17XXFDC _fdc = null!;
        private bool _interrupt;
        private bool _request;
        private long _now;

        private void Create(ChipType chip, bool hasDisk = true, bool isAccurate = false)
        {
            _fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC", chip: chip);
            _interrupt = false;
            _request = false;
            _now = 0;
            _fdc.OnIrqtRequest += delegate(InterruptType line, bool level)
            {
                if (line == InterruptType.Interrupt) _interrupt = level;
                else _request = level;
            };
            _fdc.SetReady(true);
            _fdc.Reset();
            if (hasDisk) Insert(_fdc, twoSides: false);
            _fdc.TimingMode = isAccurate ? FdcTimingMode.Accurate : FdcTimingMode.Instant;
        }

        // 40 tracks of 18 sectors of 256 bytes, or 40 and two sides of 10 of 512. Each sector begins with its number in
        // the file.
        private static void Insert(WD17XXFDC fdc, bool twoSides, bool isProtected = false)
        {
            int size = twoSides ? 512 : 256;
            byte[] image = new byte[twoSides ? 409600 : 184320];
            for (int i = 0; i < image.Length / size; i++)
            {
                image[i * size] = (byte)(i >> 8);
                image[i * size + 1] = (byte)i;
            }

            FloppyTestHarness.WireInMemory(fdc, image, "disk.dsk", isProtected);
        }

        private void Run(long nanoseconds)
        {
            _now += nanoseconds;
            _fdc.Clock(new SchedulerTick(_now, 0));
        }

        // The time until /INTRQ goes up, in steps of a tenth of a millisecond, or -1.
        private long TimeToInterrupt(long limit)
        {
            long start = _now;
            while (!_interrupt)
            {
                if (_now - start >= limit) return -1;
                Run(Millisecond / 10);
            }

            return _now - start;
        }

        private void Seek(int track)
        {
            _fdc.Write(3, (byte)track);
            _fdc.Write(0, 0x18);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(track));
        }

        private int Status() => _fdc.Read(0) & AllButIndex;

        #region Restore

        /// <summary>
        /// The head goes to track 0, the track register is loaded with zeros and an interrupt comes (179X page 10, 279X page
        /// 119, 177X page 49). The flow charts also put 0 in the data register.
        /// </summary>
        [Test]
        public void Restore_GoesToTrack0([Values(ChipType.FD1793, ChipType.FD1797, ChipType.WD2797, ChipType.WD1770, ChipType.WD1772)] ChipType chip)
        {
            Create(chip);
            Seek(23);
            _fdc.Write(1, 99);
            _fdc.Read(0);
            Assert.That(_interrupt, Is.False);

            _fdc.Write(0, 0x00);

            Assert.That(_fdc.HeadTrack, Is.Zero);
            Assert.That(_fdc.Read(1), Is.Zero, "track register");
            Assert.That(_fdc.Read(3), Is.Zero, "data register");
            Assert.That(_interrupt, Is.True);
            Assert.That(_fdc.Read(0) & (Track0 | SeekError | Busy), Is.EqualTo(Track0));
        }

        /// <summary>
        /// One pulse for each track the head is away, whatever the track register says; none when it is there already.
        /// </summary>
        [TestCase(0, 0)]
        [TestCase(1, 1)]
        [TestCase(39, 39)]
        public void Restore_PulsesUntilTheTrack0Signal(int track, int pulses)
        {
            Create(ChipType.FD1793);
            Seek(track);
            _fdc.Write(1, 3);
            _fdc.TimingMode = FdcTimingMode.Accurate;
            _fdc.Write(0, 0x00);
            Assert.That(TimeToInterrupt(Turn * 10), Is.EqualTo(pulses == 0 ? Millisecond / 10 : pulses * 6 * Millisecond));
        }

        /// <summary>
        /// Track 0 does not come: after 255 pulses the command ends. The 179X (page 10) and the 279X (page 119) set the seek
        /// error always, the 177X "providing the V flag is set" (page 50).
        /// </summary>
        [TestCase(ChipType.FD1791, 0x00, SeekError)]
        [TestCase(ChipType.FD1793, 0x00, SeekError)]
        [TestCase(ChipType.FD1797, 0x00, SeekError)]
        [TestCase(ChipType.WD2793, 0x00, SeekError)]
        [TestCase(ChipType.WD2797, 0x00, SeekError)]
        [TestCase(ChipType.WD2797, 0x04, SeekError)]
        [TestCase(ChipType.WD1770, 0x00, 0)]
        [TestCase(ChipType.WD1772, 0x00, 0)]
        [TestCase(ChipType.WD1770, 0x04, SeekError)]
        [TestCase(ChipType.WD1772, 0x04, SeekError)]
        public void Restore_WithoutTrack0(ChipType chip, int command, int error)
        {
            Create(chip);
            _fdc.SetDrivePresent(false);
            int invert = chip == ChipType.FD1791 ? 0xFF : 0;
            _fdc.Write(1, (byte)(7 ^ invert));
            _fdc.Write(0, (byte)(command ^ invert));
            Assert.That((_fdc.Read(0) ^ invert) & (SeekError | Track0 | Busy), Is.EqualTo(error));
            Assert.That(_fdc.Read(1) ^ invert, Is.Zero, "the chart counts the track register down from FFh to 0");
        }

        /// <summary>
        /// The 255 pulses take their time.
        /// </summary>
        [Test]
        public void Restore_WithoutTrack0_Takes255Pulses()
        {
            Create(ChipType.FD1797, isAccurate: true);
            _fdc.SetDrivePresent(false);
            _fdc.Write(0, 0x01);
            Assert.That(TimeToInterrupt(20 * Turn), Is.EqualTo(255 * 12 * Millisecond));
        }

        #endregion

        #region Seek

        /// <summary>
        /// Seek steps until the track register is the data register (179X page 10).
        /// </summary>
        [Test]
        public void Seek_MovesInAndOut()
        {
            Create(ChipType.FD1797);
            SeekEach(new[] { 5, 39, 12, 13, 12, 0 });
        }

        private void SeekEach(int[] tracks)
        {
            for (int i = 0; i < tracks.Length; i++)
            {
                _fdc.Write(3, (byte)tracks[i]);
                _fdc.Write(0, 0x1C);
                Assert.That(_fdc.HeadTrack, Is.EqualTo(tracks[i]), "head");
                Assert.That(_fdc.Read(1), Is.EqualTo(tracks[i]), "track register");
                Assert.That(_interrupt, Is.True);
                Assert.That(Status() & (SeekError | Busy), Is.Zero);
            }
        }

        /// <summary>
        /// The command "assumes that the track register contains the track number of the current position": the pulses are the
        /// difference of the two registers, and the head goes as far from where it is.
        /// </summary>
        [Test]
        public void Seek_CountsFromTheTrackRegister()
        {
            Create(ChipType.FD1797);
            Seek(10);
            _fdc.Write(1, 20);
            _fdc.Write(3, 25);
            _fdc.Write(0, 0x18);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(15));
            Assert.That(_fdc.Read(1), Is.EqualTo(25));
            Assert.That(Status() & SeekError, Is.Zero, "nobody looked");

            _fdc.Write(0, 0x1C);
            Assert.That(Status() & SeekError, Is.EqualTo(SeekError), "the disk says 15");
        }

        /// <summary>
        /// "Is head at track 0 and direction = 0": 0 goes to the track register and the command ends, short of the track it was
        /// sent to (179X page 9, 279X page 120, 177X page 49, flow chart).
        /// </summary>
        [Test]
        public void Seek_StopsAtTrack0()
        {
            Create(ChipType.FD1797);
            Seek(3);
            _fdc.Write(1, 30);
            _fdc.Write(3, 20);
            _fdc.Write(0, 0x1C);
            Assert.That(_fdc.HeadTrack, Is.Zero);
            Assert.That(_fdc.Read(1), Is.Zero);
            Assert.That(Status() & (SeekError | Track0), Is.EqualTo(Track0));
        }

        /// <summary>
        /// A seek to where the head is gives no pulse and does not change the direction (flow chart, "TR = DSR").
        /// </summary>
        [Test]
        public void Seek_ToTheSameTrack_KeepsTheDirection()
        {
            Create(ChipType.FD1797);
            Seek(10);
            Seek(8);
            Seek(8);
            _fdc.Write(0, 0x38);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(7));
        }

        #endregion

        #region Step

        /// <summary>
        /// Step-In and Step-Out give one pulse, and count the track register only with the update flag (bit 4), 179X page 10.
        /// </summary>
        [TestCase(0x48, 11, 10)]
        [TestCase(0x58, 11, 11)]
        [TestCase(0x68, 9, 10)]
        [TestCase(0x78, 9, 9)]
        public void StepInAndOut(int command, int head, int register)
        {
            Create(ChipType.FD1793);
            Seek(10);
            _fdc.Read(0);
            _fdc.Write(0, (byte)command);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(head));
            Assert.That(_fdc.Read(1), Is.EqualTo(register));
            Assert.That(_interrupt, Is.True);
        }

        /// <summary>
        /// "The chip will step the drive in the same direction it last stepped unless the command changes the direction" (279X
        /// page 118, 177X page 48).
        /// </summary>
        [TestCase(0x48, 0x38, 12, 11)]
        [TestCase(0x58, 0x28, 12, 11)]
        [TestCase(0x68, 0x38, 8, 9)]
        [TestCase(0x78, 0x28, 8, 9)]
        public void Step_GoesTheWayOfTheLastPulse(int first, int step, int head, int register)
        {
            Create(ChipType.WD1772);
            Seek(10);
            _fdc.Write(0, (byte)first);
            _fdc.Write(0, (byte)step);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(head));
            Assert.That(_fdc.Read(1), Is.EqualTo(register));
        }

        /// <summary>
        /// A seek leaves its direction for Step, and a read does not change it.
        /// </summary>
        [TestCase(5, 20, 21)]
        [TestCase(20, 5, 4)]
        public void Step_GoesTheWayOfTheLastSeek(int from, int to, int then)
        {
            Create(ChipType.FD1797);
            Seek(from);
            Seek(to);
            _fdc.Write(2, 1);
            _fdc.Write(0, 0x88);
            _fdc.Write(0, 0xD0);
            _fdc.Write(0, 0x38);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(then));
        }

        /// <summary>
        /// At track 0 a pulse outwards is not given, and the track register becomes 0, update flag or not (flow chart).
        /// </summary>
        [TestCase(0x68)]
        [TestCase(0x78)]
        public void StepOut_AtTrack0(int command)
        {
            Create(ChipType.FD1797);
            _fdc.Write(1, 17);
            _fdc.Write(0, (byte)command);
            Assert.That(_fdc.HeadTrack, Is.Zero);
            Assert.That(_fdc.Read(1), Is.Zero);
            Assert.That(Status() & Track0, Is.EqualTo(Track0));

            _fdc.TimingMode = FdcTimingMode.Accurate;
            _fdc.Write(0, (byte)command);
            Assert.That(TimeToInterrupt(Turn), Is.LessThanOrEqualTo(Millisecond / 10));
        }

        /// <summary>
        /// A drive that does not answer gets the pulses too, and its head does not move.
        /// </summary>
        [Test]
        public void Step_WithoutADrive()
        {
            Create(ChipType.FD1797);
            Seek(10);
            _fdc.SetDrivePresent(false);
            _fdc.Write(0, 0x58);
            _fdc.Write(3, 30);
            _fdc.Write(0, 0x18);
            Assert.That(_fdc.Read(1), Is.EqualTo(30));
            Assert.That(Status() & (SeekError | Track0), Is.Zero);
            _fdc.SetDrivePresent(true);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(10));
        }

        #endregion

        #region Verify

        /// <summary>
        /// V = 1 compares the track number on the disk with the track register. Without a match in five turns the seek error is
        /// set (179X pages 6 and 10, 279X page 119, 177X page 48). The WD1772 waits 15 ms for the head (WD1772-02 data
        /// sheet, page 1-32).
        /// </summary>
        [TestCase(ChipType.FD1793, 30)]
        [TestCase(ChipType.WD2797, 30)]
        [TestCase(ChipType.WD1772, 15)]
        public void Verify_OfTheWrongTrack(ChipType chip, int settle)
        {
            Create(chip, isAccurate: true);
            _fdc.Write(0, 0x4C);
            Assert.That(_fdc.Read(0) & Busy, Is.EqualTo(Busy));
            int step = chip == ChipType.WD1772 ? (int)(FloppyTiming.StepRateNs(chip, 0) / Millisecond) : 6;
            Assert.That(TimeToInterrupt(10 * Turn), Is.EqualTo((step + settle) * Millisecond + 5 * Turn));
            Assert.That(Status() & (SeekError | Busy), Is.EqualTo(SeekError));
        }

        /// <summary>
        /// The track past the last one of the disk has no ID fields.
        /// </summary>
        [TestCase(39, 0)]
        [TestCase(40, SeekError)]
        public void Verify_NeedsATrackOnTheDisk(int track, int error)
        {
            Create(ChipType.FD1793);
            _fdc.Write(3, (byte)track);
            _fdc.Write(0, 0x1C);
            Assert.That(Status() & SeekError, Is.EqualTo(error));
            Assert.That(_fdc.HeadTrack, Is.EqualTo(track));
        }

        /// <summary>
        /// A drive with no disk moves its head but has no ID fields.
        /// </summary>
        [TestCase(0x18, 0)]
        [TestCase(0x1C, SeekError)]
        [TestCase(0x00, 0)]
        [TestCase(0x04, SeekError)]
        public void Verify_InAnEmptyDrive(int command, int error)
        {
            Create(ChipType.WD1772, hasDisk: false);
            _fdc.SetAllowEmptyDrivePresent(true);
            _fdc.Write(3, 12);
            _fdc.Write(0, (byte)command);
            Assert.That(Status() & SeekError, Is.EqualTo(error));
            Assert.That(_fdc.HeadTrack, Is.EqualTo((command & 0x10) != 0 ? 12 : 0));
        }

        /// <summary>
        /// The verify reads the side that is selected: side 1 of a disk with one side has nothing. The side number itself is
        /// not compared (279X page 120, "Exceptions").
        /// </summary>
        [TestCase(0, 0)]
        [TestCase(1, SeekError)]
        public void Verify_OfASideThatIsNotThere(int side, int error)
        {
            Create(ChipType.WD1772);
            _fdc.SetSide(side);
            _fdc.Write(0, 0x0C);
            Assert.That(Status() & SeekError, Is.EqualTo(error));
        }

        /// <summary>
        /// The next command clears the seek error ("reset CRC, seek error, DRQ, INTRQ").
        /// </summary>
        [Test]
        public void SeekError_IsClearedByTheNextCommand()
        {
            Create(ChipType.FD1797);
            _fdc.Write(0, 0x4C);
            Assert.That(Status() & SeekError, Is.EqualTo(SeekError));
            _fdc.Write(0, 0x0C);
            Assert.That(Status() & SeekError, Is.Zero);
        }

        #endregion

        #region Time

        /// <summary>
        /// At a clock of 1 MHz a step takes 6, 12, 20 or 30 ms (179X page 6, table 1; 279X page 118, table 3). BUSY is set until
        /// the interrupt.
        /// </summary>
        [Test]
        public void StepTime(
            [Values(ChipType.FD1793, ChipType.FD1795, ChipType.FD1797, ChipType.WD2793, ChipType.WD2795, ChipType.WD2797)] ChipType chip,
            [Values(0, 1, 2, 3)] int rate)
        {
            int invert = chip == ChipType.FD1795 || chip == ChipType.WD2795 ? 0xFF : 0;
            int[] milliseconds = { 6, 12, 20, 30 };
            Create(chip, isAccurate: true);
            _fdc.Write(3, (byte)(4 ^ invert));
            _fdc.Write(0, (byte)((0x10 | rate) ^ invert));
            Run(4 * milliseconds[rate] * Millisecond - 1);
            Assert.That(_interrupt, Is.False);
            Assert.That((_fdc.Read(0) ^ invert) & Busy, Is.EqualTo(Busy));
            Run(1);
            Assert.That(_interrupt, Is.True);
            Assert.That((_fdc.Read(0) ^ invert) & Busy, Is.Zero);
        }

        #endregion

        #region Status after a command of this type

        /// <summary>
        /// 179X page 23 and 279X page 131: bit 7 is the READY pin upside down, as it is now.
        /// </summary>
        [Test]
        public void Bit7_IsNotReady([Values(ChipType.FD1793, ChipType.FD1797, ChipType.WD2793, ChipType.WD2797)] ChipType chip)
        {
            Create(chip);
            _fdc.Write(0, 0x00);
            Assert.That(Status() & NotReady, Is.Zero);
            _fdc.SetReady(false);
            Assert.That(_fdc.PeekPort(0) & NotReady, Is.EqualTo(NotReady));
            Assert.That(Status() & NotReady, Is.EqualTo(NotReady));
            _fdc.Write(0, 0x58);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(1), "these commands run ready or not (179X page 8)");
            _fdc.SetReady(true);
            Assert.That(Status() & NotReady, Is.Zero);
        }

        /// <summary>
        /// The 177X has no READY pin. Bit 7 is the motor: a command with h = 0 starts it, and it stops after 9 turns without a
        /// command (1986, pages 1-6 and 1-7; the sheet of 1984 says 10).
        /// </summary>
        [TestCase(ChipType.WD1770)]
        [TestCase(ChipType.WD1772)]
        public void Bit7_IsTheMotor(ChipType chip)
        {
            Create(chip, isAccurate: true);
            _fdc.SetReady(false);
            Assert.That(Status() & MotorOn, Is.Zero, "after a reset");
            _fdc.Write(0, 0x08);
            TimeToInterrupt(Turn);
            Assert.That(Status() & MotorOn, Is.Zero, "h = 1 leaves it off");

            _fdc.Write(0, 0x00);
            Assert.That(Status() & MotorOn, Is.EqualTo(MotorOn));
            TimeToInterrupt(7 * Turn); // six of them for the spin-up
            Assert.That(Status() & MotorOn, Is.EqualTo(MotorOn));
            Run(8 * Turn);
            Assert.That(Status() & MotorOn, Is.EqualTo(MotorOn), "8 turns");

            _fdc.Write(0, 0x08);
            TimeToInterrupt(Turn);
            Run(8 * Turn);
            Assert.That(Status() & MotorOn, Is.EqualTo(MotorOn), "the count begins again with a command");
            Run(Turn);
            Assert.That(Status() & MotorOn, Is.Zero, "9 turns");
        }

        /// <summary>
        /// Commands that read and write start the motor too.
        /// </summary>
        [TestCase(0x80, MotorOn)]
        [TestCase(0x88, 0)]
        public void Bit7_IsTheMotor_AfterARead(int command, int motor)
        {
            Create(ChipType.WD1772);
            _fdc.Write(2, 1);
            _fdc.Write(0, (byte)command);
            _fdc.Write(0, 0xD0);
            _fdc.Write(0, 0xD0);
            Assert.That(Status() & MotorOn, Is.EqualTo(motor));
        }

        /// <summary>
        /// Bit 6 is the write protect pin upside down, as it is now.
        /// </summary>
        [Test]
        public void Bit6_IsWriteProtect([Values(ChipType.FD1797, ChipType.WD1772)] ChipType chip)
        {
            Create(chip);
            _fdc.Write(0, 0x08);
            Assert.That(Status() & Protected, Is.Zero);
            _fdc.SetWriteProtect(true);
            Assert.That(_fdc.PeekPort(0) & Protected, Is.EqualTo(Protected));
            Assert.That(Status() & Protected, Is.EqualTo(Protected));
            _fdc.SetWriteProtect(false);
            Assert.That(Status() & Protected, Is.Zero);
            Insert(_fdc, twoSides: false, isProtected: true);
            Assert.That(Status() & Protected, Is.EqualTo(Protected));
            _fdc.RemoveFloppy();
            Assert.That(Status() & Protected, Is.Zero, "no document tells what an empty drive gives");
        }

        /// <summary>
        /// Bit 5 is the head, loaded: h = 1 or V = 1 load it, a command with both 0 unloads it, and so do 15 turns without a
        /// command (179X pages 6 and 7, 279X page 119).
        /// </summary>
        [Test]
        public void Bit5_IsTheLoadedHead([Values(ChipType.FD1793, ChipType.WD2797)] ChipType chip)
        {
            Create(chip);
            int[] commands = { 0x08, 0x00, 0x04, 0x10, 0x1C, 0x00 };
            for (int i = 0; i < commands.Length; i++)
            {
                _fdc.Write(0, (byte)commands[i]);
                Assert.That(Status() & HeadLoaded, Is.EqualTo((commands[i] & 0x0C) != 0 ? HeadLoaded : 0), "command " + i);
            }

            _fdc.Write(2, 1);
            _fdc.Write(0, 0x80);
            _fdc.Write(0, 0xD0);
            _fdc.Write(0, 0xD0);
            Assert.That(Status() & HeadLoaded, Is.EqualTo(HeadLoaded), "a read loads it");
            Run(14 * Turn);
            Assert.That(Status() & HeadLoaded, Is.EqualTo(HeadLoaded), "14 turns");
            Run(Turn);
            Assert.That(Status() & HeadLoaded, Is.Zero, "15 turns");
        }

        /// <summary>
        /// On the 177X bit 5 says that the spin-up has ended (page 60). In the Instant mode it ends at once.
        /// </summary>
        [Test]
        public void Bit5_IsTheSpeed([Values(ChipType.WD1770, ChipType.WD1772)] ChipType chip)
        {
            Create(chip);
            _fdc.Write(0, 0x00);
            Assert.That(Status() & SpinUpDone, Is.EqualTo(SpinUpDone));
        }

        /// <summary>
        /// Bit 2 is the track 0 pin upside down.
        /// </summary>
        [Test]
        public void Bit2_IsTrack0()
        {
            Create(ChipType.FD1797);
            _fdc.Write(0, 0x00);
            Assert.That(Status() & Track0, Is.EqualTo(Track0));
            _fdc.SetDrivePresent(false);
            Assert.That(Status() & Track0, Is.Zero, "nobody drives the pin");
            _fdc.SetDrivePresent(true);
            _fdc.Write(0, 0x48);
            Assert.That(Status() & Track0, Is.Zero);
        }

        /// <summary>
        /// Bit 1 is the index pin upside down: on for the pulse, once in a turn.
        /// </summary>
        [Test]
        public void Bit1_IsTheIndexPulse()
        {
            Create(ChipType.FD1797);
            _fdc.Write(0, 0x00);
            int starts = 0;
            bool last = false;
            for (int i = 0; i < 1000; i++)
            {
                Run(Millisecond);
                bool isOn = (_fdc.Read(0) & Index) != 0;
                if (isOn && !last) starts++;
                last = isOn;
            }

            Assert.That(starts, Is.EqualTo(5), "one second");
            _fdc.SetDrivePresent(false);
            for (int i = 0; i < 250; i++)
            {
                Run(Millisecond);
                Assert.That(_fdc.Read(0) & Index, Is.Zero);
            }
        }

        #endregion

        #region Force Interrupt

        /// <summary>
        /// D0h ends a command at once: BUSY goes away, the other bits stay, and no interrupt comes (179X page 16).
        /// </summary>
        [Test]
        public void ForceInterrupt_EndsASeek()
        {
            Create(ChipType.FD1797, isAccurate: true);
            _fdc.Write(3, 20);
            _fdc.Write(0, 0x1B);
            Run(Millisecond);
            _fdc.Write(0, 0xD0);
            Assert.That(Status() & (Busy | HeadLoaded), Is.EqualTo(HeadLoaded));
            _fdc.SetWriteProtect(true);
            Assert.That(Status() & Protected, Is.EqualTo(Protected), "still the status of a head command");
            Assert.That(TimeToInterrupt(10 * Turn), Is.EqualTo(-1));
            Assert.That(_fdc.IsIdle, Is.True);
        }

        /// <summary>
        /// "If the Force Interrupt Command is received when there is a current command under execution, the Busy status bit is
        /// reset, and the rest of the status bits are unchanged"; with none "Status reflects the Type I commands".
        /// </summary>
        [Test]
        public void ForceInterrupt_AndTheStatusOfARead()
        {
            Create(ChipType.FD1797);
            _fdc.SetWriteProtect(true);
            _fdc.Write(2, 1);
            _fdc.Write(0, 0x88);
            Assert.That(_fdc.Read(0), Is.EqualTo(0x03), "BUSY and DRQ");
            _fdc.Write(0, 0xD0);
            Assert.That(_fdc.Read(0), Is.EqualTo(0x02), "the status of the read, without BUSY");
            Assert.That(_interrupt, Is.False);
            _fdc.Write(0, 0xD0);
            Assert.That(Status(), Is.EqualTo(Protected | HeadLoaded | Track0));
        }

        /// <summary>
        /// After a failed read D0h brings the status of a head command, with no error in it.
        /// </summary>
        [Test]
        public void ForceInterrupt_WithNothingRunning_ClearsTheErrors()
        {
            Create(ChipType.FD1797);
            _fdc.Write(2, 99);
            _fdc.Write(0, 0x88);
            Assert.That(_fdc.Read(0), Is.EqualTo(NotFound));
            _fdc.Write(0, 0xD0);
            Assert.That(Status(), Is.EqualTo(HeadLoaded | Track0));
        }

        /// <summary>
        /// D8h interrupts at once. Reading the status or writing a command does not clear that interrupt. D0h does not either,
        /// but the status read or command after it does (179X page 16, note; 279X page 126; 177X page 58).
        /// </summary>
        [Test]
        public void ForceInterrupt_Immediate([Values(ChipType.FD1797, ChipType.WD2793, ChipType.WD1772)] ChipType chip, [Values] bool byStatusRead)
        {
            Create(chip);
            _fdc.Write(0, 0xD8);
            Assert.That(_interrupt, Is.True);
            _fdc.Read(0);
            Assert.That(_interrupt, Is.True, "status read");
            _fdc.Write(0, 0x58);
            Assert.That(_interrupt, Is.True, "command");
            _fdc.Write(0, 0xD4);
            Assert.That(_interrupt, Is.True, "another Force Interrupt");
            _fdc.Read(0);
            Assert.That(_interrupt, Is.True);

            _fdc.Write(0, 0xD0);
            Assert.That(_interrupt, Is.True, "D0h itself");
            if (byStatusRead)
            {
                _fdc.Read(0);
            }
            else
            {
                _fdc.TimingMode = FdcTimingMode.Accurate;
                _fdc.Write(0, 0x58);
            }

            Assert.That(_interrupt, Is.False);
        }

        /// <summary>
        /// /INTRQ of a finished command is cleared by the next one that is loaded, Force Interrupt too (179X page 6: "INTRQ is
        /// reset by either reading the status register or by loading the command register with a new command").
        /// </summary>
        [Test]
        public void ForceInterrupt_ClearsAnOrdinaryInterrupt()
        {
            Create(ChipType.FD1797);
            _fdc.Write(0, 0x00);
            Assert.That(_interrupt, Is.True);
            _fdc.Write(0, 0xD0);
            Assert.That(_interrupt, Is.False);
        }

        /// <summary>
        /// D4h: an interrupt at every index pulse. The chip is not idle, so that a machine goes on clocking it.
        /// </summary>
        [Test]
        public void ForceInterrupt_EveryIndexPulse([Values(ChipType.FD1797, ChipType.WD1770)] ChipType chip)
        {
            Create(chip);
            _fdc.Write(0, 0xD4);
            Assert.That(_interrupt, Is.False);
            Assert.That(_fdc.IsIdle, Is.False);
            TimeToInterrupt(2 * Turn);
            for (int i = 0; i < 3; i++)
            {
                _fdc.Read(0);
                Assert.That(_interrupt, Is.False);
                Assert.That(TimeToInterrupt(2 * Turn), Is.EqualTo(Turn).Within(Millisecond / 5));
            }

            _fdc.Write(0, 0xD0);
            _fdc.Read(0);
            Assert.That(TimeToInterrupt(2 * Turn), Is.EqualTo(-1));
            Assert.That(_fdc.IsIdle, Is.True);
        }

        /// <summary>
        /// D1h is the READY pin going high, D2h going low, and more than one bit may be set (279X page 126). The 177X does not
        /// look at these bits (page 58: "Don't Care").
        /// </summary>
        [TestCase(ChipType.FD1797, 0xD1, true, false)]
        [TestCase(ChipType.FD1797, 0xD2, false, true)]
        [TestCase(ChipType.WD2793, 0xD3, true, true)]
        [TestCase(ChipType.FD1793, 0xD0, false, false)]
        [TestCase(ChipType.WD1772, 0xD3, false, false)]
        public void ForceInterrupt_WhenReadyChanges(ChipType chip, int command, bool onRise, bool onFall)
        {
            Create(chip);
            _fdc.Write(0, (byte)command);
            Assert.That(_interrupt, Is.False);
            _fdc.SetReady(false);
            Assert.That(_interrupt, Is.EqualTo(onFall), "READY goes low");
            _fdc.Read(0);
            _fdc.SetReady(true);
            Assert.That(_interrupt, Is.EqualTo(onRise), "READY goes high");
        }

        /// <summary>
        /// "The OR function is performed": DCh is at once and at every index pulse.
        /// </summary>
        [Test]
        public void ForceInterrupt_MoreThanOneCondition()
        {
            Create(ChipType.FD1797);
            _fdc.Write(0, 0xD6);
            _fdc.SetReady(false);
            Assert.That(_interrupt, Is.True);
            _fdc.Read(0);
            Assert.That(TimeToInterrupt(2 * Turn), Is.GreaterThan(0));
        }

        #endregion

        #region Reset

        /// <summary>
        /// A reset puts 03h in the command register and 1 in the sector register, and runs the Restore (179X page 2 and page 10,
        /// 279X page 112). h and V are 0 in it, so the head is not loaded. The side select output becomes 0.
        /// </summary>
        [Test]
        public void Reset_RunsARestore([Values(ChipType.FD1793, ChipType.FD1797, ChipType.WD2797)] ChipType chip)
        {
            Create(chip);
            Seek(20);
            _fdc.Write(2, 9);
            _fdc.Write(0, 0xD8);
            _fdc.Reset();
            Assert.That(_fdc.HeadTrack, Is.Zero);
            Assert.That(_fdc.Read(1), Is.Zero);
            Assert.That(_fdc.Read(2), Is.EqualTo(1));
            Assert.That(_interrupt, Is.False);
            Assert.That(Status(), Is.EqualTo(Track0));
            _fdc.Write(0, 0x00);
            _fdc.Read(0);
            Assert.That(_interrupt, Is.False, "the immediate interrupt is gone");
        }

        /// <summary>
        /// A reset ends the running command, and the next one is taken.
        /// </summary>
        [Test]
        public void Reset_EndsACommand()
        {
            Create(ChipType.WD1772);
            _fdc.Write(2, 1);
            _fdc.Write(0, 0x88);
            Assert.That(_request, Is.True);
            _fdc.Reset();
            Assert.That(_request, Is.False);
            Assert.That(Status() & Busy, Is.Zero);
            _fdc.Write(0, 0x58);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(1));
        }

        #endregion

        #region How reads and writes begin

        private int FirstBytes()
        {
            int value = _fdc.Read(3) << 8;
            return value | _fdc.Read(3);
        }

        /// <summary>
        /// READY low: nothing is done, NOT READY and an interrupt (179X page 8). The 177X has no such pin and reads.
        /// </summary>
        [TestCase(ChipType.FD1793, 0x80, NotReady)]
        [TestCase(ChipType.FD1797, 0xA0, NotReady)]
        [TestCase(ChipType.WD2797, 0xC0, NotReady)]
        [TestCase(ChipType.WD2793, 0xE0, NotReady)]
        [TestCase(ChipType.WD1770, 0x80, 0x03)]
        [TestCase(ChipType.WD1772, 0xC0, 0x03)]
        public void ReadAndWrite_NeedReady(ChipType chip, int command, int status)
        {
            Create(chip);
            _fdc.Write(2, 1);
            _fdc.SetReady(false);
            _fdc.Write(0, (byte)command);
            Assert.That(_interrupt, Is.EqualTo(status == NotReady));
            Assert.That(_request, Is.EqualTo(status != NotReady));
            Assert.That(_fdc.Read(0), Is.EqualTo(status));
        }

        /// <summary>
        /// The ID field must have the track number of the track register and the number of the sector register, or the command
        /// ends after five turns with RECORD NOT FOUND (179X pages 10 and 11). Read Address takes what comes.
        /// </summary>
        [TestCase(0, 1, 0x80, false)]
        [TestCase(0, 18, 0x80, false)]
        [TestCase(0, 0, 0x80, true)]
        [TestCase(0, 19, 0x80, true)]
        [TestCase(1, 1, 0x80, true)]
        [TestCase(1, 1, 0xA0, true)]
        [TestCase(1, 99, 0xC0, false)]
        public void SectorIsLookedFor(int trackRegister, int sector, int command, bool isMissing)
        {
            Create(ChipType.FD1793, isAccurate: true);
            _fdc.Write(1, (byte)trackRegister);
            _fdc.Write(2, (byte)sector);
            _fdc.Write(0, (byte)command);
            Assert.That(_fdc.Read(0) & Busy, Is.EqualTo(Busy));
            long time = TimeToInterrupt(6 * Turn);
            Assert.That(time, Is.EqualTo(isMissing ? 5 * Turn : -1));
            if (isMissing) Assert.That(_fdc.Read(0), Is.EqualTo(NotFound));
            Assert.That(_request, Is.EqualTo(!isMissing));
        }

        /// <summary>
        /// Bit 1 drives the side select output of the 1795 and 1797 parts; head commands leave it alone (279X page 120).
        /// </summary>
        [TestCase(ChipType.FD1797)]
        [TestCase(ChipType.WD2797)]
        public void SideSelectOutput(ChipType chip)
        {
            Create(chip);
            Insert(_fdc, twoSides: true);
            _fdc.Write(2, 1);
            _fdc.Write(0, 0x8A);
            Assert.That(FirstBytes(), Is.EqualTo(10), "side 1");
            _fdc.Write(0, 0xD0);
            _fdc.Write(0, 0x0C);
            _fdc.Write(0, 0xC2);
            _fdc.Read(3);
            Assert.That(_fdc.Read(3), Is.EqualTo(1), "the side in the ID field");
            _fdc.Write(0, 0xD0);
            _fdc.Write(2, 1); // Read Address put the track number here
            _fdc.Write(0, 0x88);
            Assert.That(FirstBytes(), Is.Zero, "side 0");
        }

        /// <summary>
        /// The 1791 and 1793 parts have no side output: the board picks the side. Bit 1 (C) asks for a comparison with bit 3 (S),
        /// and a side that is not the same is not found (179X page 12, 279X page 117).
        /// </summary>
        [TestCase(0, 0x80, true)]
        [TestCase(0, 0x88, true)]
        [TestCase(0, 0x82, true)]
        [TestCase(0, 0x8A, false)]
        [TestCase(1, 0x80, true)]
        [TestCase(1, 0x82, false)]
        [TestCase(1, 0x8A, true)]
        public void SideCompare(int side, int command, bool isFound)
        {
            Create(ChipType.FD1793);
            Insert(_fdc, twoSides: true);
            _fdc.SetSide(side);
            _fdc.Write(2, 1);
            _fdc.Write(0, (byte)command);
            Assert.That(_fdc.Read(0), Is.EqualTo(isFound ? 0x03 : NotFound));
            if (isFound) Assert.That(FirstBytes(), Is.EqualTo(side * 10));
        }

        /// <summary>
        /// The 177X has neither: bits 3 and 1 mean something else, and the board picks the side.
        /// </summary>
        [Test]
        public void SideOfTheBoard([Values(0, 1)] int side, [Values(0x80, 0x82, 0x88, 0x8A)] int command)
        {
            Create(ChipType.WD1772);
            Insert(_fdc, twoSides: true);
            _fdc.SetSide(side);
            _fdc.Write(2, 1);
            _fdc.Write(0, (byte)command);
            Assert.That(FirstBytes(), Is.EqualTo(side * 10));
        }

        /// <summary>
        /// Bit 4 reads sector after sector and counts the sector register, "until the sector register exceeds the number of
        /// sectors on the track", which is RECORD NOT FOUND (179X pages 11 and 12).
        /// </summary>
        [Test]
        public void ManySectors([Values] bool isAccurate)
        {
            Create(ChipType.FD1793, isAccurate: isAccurate);
            _fdc.Write(2, 16);
            _fdc.Write(0, 0x90);
            List<byte> bytes = new List<byte>();
            long limit = _now + 20 * Turn;
            while (!_interrupt && _now < limit)
            {
                Run(1000);
                if (_request) bytes.Add(_fdc.Read(3));
            }

            Assert.That(bytes.Count, Is.EqualTo(3 * 256));
            Assert.That(bytes[1], Is.EqualTo(15));
            Assert.That(bytes[257], Is.EqualTo(16));
            Assert.That(bytes[513], Is.EqualTo(17));
            Assert.That(_fdc.Read(2), Is.EqualTo(19));
            Assert.That(_fdc.Read(0), Is.EqualTo(NotFound));
            if (isAccurate) Assert.That(_now, Is.GreaterThan(5 * Turn), "the search for sector 19");
        }

        /// <summary>
        /// The length code of the ID field: 0 is 128 bytes, 1 is 256, 2 is 512 (179X page 11).
        /// </summary>
        [TestCase(92160, 0)]
        [TestCase(184320, 1)]
        [TestCase(409600, 2)]
        public void SectorLengthCode(int imageLength, int code)
        {
            Create(ChipType.FD1793, hasDisk: false);
            FloppyTestHarness.WireInMemory(_fdc, new byte[imageLength], "disk.dsk", writeProtected: false);
            _fdc.Write(0, 0xC0);
            for (int i = 0; i < 3; i++) _fdc.Read(3);
            Assert.That(_fdc.Read(3), Is.EqualTo(code));
        }

        /// <summary>
        /// A disk pulled out in the middle of a read ends the read, and the chip takes the next command.
        /// </summary>
        [Test]
        public void DiskPulledOutDuringARead([Values] bool isAccurate)
        {
            Create(ChipType.WD1772, isAccurate: isAccurate);
            _fdc.Write(2, 1);
            _fdc.Write(0, 0x88);
            Run(Millisecond);
            _fdc.Read(3);
            _fdc.RemoveFloppy();
            TimeToInterrupt(6 * Turn);
            Assert.That(_interrupt, Is.True);
            Assert.That(_fdc.Read(0) & ~0x02, Is.EqualTo(NotFound));
            _fdc.Read(3);
            _fdc.SetAllowEmptyDrivePresent(true);
            _fdc.Write(0, 0x58);
            TimeToInterrupt(Turn);
            Assert.That(_fdc.HeadTrack, Is.EqualTo(1));
        }

        #endregion
    }
}
