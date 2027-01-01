//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.ControllerDiscSMD
{
    /// <summary>
    /// The SMD controller (ND-11.020.01) with a real backing file on unit 0, for what nd100x
    /// commits 145149a and 809719d changed: the drive's own timing (seeks, the turning pack,
    /// Return To Zero, the 500 ms search window), the test-mode generator, the address fields that
    /// Write Format leaves on a track, long mode, the one-write ECC control register, whole-sector
    /// transfers and the zero fill of a short write.
    /// </summary>
    /// <remarks>
    /// <para>Every wait in this file is bounded by <see cref="OpLimit"/> or by the search window,
    /// never by the model's exact figures, except where a test is about one of those figures. The
    /// times come from the controller's own constants (CDC 976x figures at 507.5 ticks per ms), so
    /// a test checks the mechanism, not a number copied into it.</para>
    /// <para>Every backing file is a temporary file, never an image in the repository.</para>
    /// </remarks>
    [TestFixture]
    public class NDBusDiscControllerSMDDriveTests
    {
        private const int Block = 1024;
        private const int Words = Block / 2;
        private const int MemWords = 65536;

        // Register offsets from the card's base (ND-11.020.01 sec 2).
        private const int RMar = 0;
        private const int WMar = 1;
        private const int RSeek = 2;
        private const int WBlock = 3;
        private const int RStatus = 4;
        private const int WControl = 5;
        private const int WWc = 7;

        // Control word (sec 2.6).
        private const ushort CwActive = 1 << 2;
        private const ushort CwTestMode = 1 << 3;
        private const ushort CwDeviceClear = 1 << 4;
        private const ushort CwMultiplex = 0x8000;

        // Status (sec 2.5).
        private const ushort StActive = 1 << 2;
        private const ushort StFinished = 1 << 3;
        private const ushort StOrErrors = 1 << 4;
        private const ushort StIllegalLoad = 1 << 5;
        private const ushort StTimeout = 1 << 6;
        private const ushort StHardwareError = 1 << 7;
        private const ushort StAddressMismatch = 1 << 8;
        private const ushort StAbnormalCompletion = 1 << 12;
        private const ushort StDataError = 1 << 9;
        private const ushort StCompareError = 1 << 10;
        private const ushort StOnCylinder = 1 << 14;

        // Sec 4.4: the status after a test-mode read, 041030 octal (on cylinder, data error,
        // inclusive OR, finished).
        private const ushort StTestModeRead = 0x4218;

        private const int OpRead = 0;
        private const int OpWrite = 1;
        private const int OpReadParity = 2;
        private const int OpCompare = 3;
        private const int OpInitiateSeek = 4;
        private const int OpWriteFormat = 5;
        private const int OpSeekCompleteSearch = 6;
        private const int OpReturnToZero = 7;

        /// <summary>
        /// The longest single operation the drive model can take here: a full-stroke seek, a whole
        /// revolution of waiting, and a few tracks of transfer (as nd100x test_smd_units.c OP_LIMIT).
        /// </summary>
        private static readonly int OpLimit = NDBusDiscControllerSMD.SeekFullStrokeTicks + 8 * NDBusDiscControllerSMD.TicksPerRevolution;

        private FileStream? _stream;
        private string? _path;
        private long _size;
        private readonly ushort[] _mem = new ushort[MemWords];
        private NDBusDiscControllerSMD _card = null!;

        [SetUp]
        public void SetUp()
        {
            Array.Clear(_mem, 0, _mem.Length);
            // 400 blocks: cylinders 0-4 of a 75 MB pack (5 heads x 18 sectors = 90 per cylinder).
            MakeUnit0(400);
            _card = CreateCard();
            DeviceClear();
        }

        [TearDown]
        public void TearDown()
        {
            if (_stream != null)
            {
                _stream.Dispose();
                _stream = null;
            }
            if (_path != null)
            {
                try { File.Delete(_path); } catch (IOException) { }
                _path = null;
            }
        }

        // ---- unit 0's backing file and the card ---------------------------------------------

        /// <summary>A pack where every word of block b is <c>0x1000 | b</c>.</summary>
        private void MakeUnit0(int blocks)
        {
            _path = Path.GetTempFileName();
            _stream = new FileStream(_path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            byte[] buf = new byte[Block];
            for (int b = 0; b < blocks; b++)
            {
                ushort w = (ushort)(0x1000 | (b & 0xFFF));
                for (int i = 0; i < Block; i += 2)
                {
                    buf[i] = (byte)(w >> 8);
                    buf[i + 1] = (byte)w;
                }
                _stream.Write(buf, 0, Block);
            }
            _stream.Flush();
            _size = (long)blocks * Block;
        }

        private NDBusDiscControllerSMD CreateCard()
        {
            var card = new NDBusDiscControllerSMD(ControllerType.SMD_15MHZ_CONTR, 0);
            card.IsMountedCallback = (cid, unit) => unit == 0 && _stream != null;
            card.DeviceInfoCallback = (cid, unit) =>
            {
                if (unit != 0 || _stream == null)
                {
                    return null!;
                }
                return new DeviceInfo { FilePath = _path ?? "", Size = _size, IsReadOnly = false };
            };
            card.BlockReadCallback = (cid, unit, position, count) =>
            {
                if (unit != 0 || _stream == null)
                {
                    return null!;
                }
                byte[] buf = new byte[count];
                _stream.Position = position;
                int total = 0;
                while (total < count)
                {
                    int n = _stream.Read(buf, total, count - total);
                    if (n <= 0)
                    {
                        return null!;
                    }
                    total += n;
                }
                return buf;
            };
            card.BlockWriteCallback = (cid, unit, position, data) =>
            {
                if (unit != 0 || _stream == null)
                {
                    throw new IOException("no pack on unit " + unit);
                }
                _stream.Position = position;
                _stream.Write(data, 0, data.Length);
                _stream.Flush();
            };
            card.OnWriteWordByVirtualAddress += (address, data) =>
            {
                if (address < MemWords)
                {
                    _mem[address] = data;
                }
            };
            card.OnReadWordByVirtualAddress += (uint address, out int data) =>
            {
                data = address < MemWords ? _mem[address] : -1;
            };
            return card;
        }

        private ushort FileWord(long block, int word)
        {
            byte[] two = new byte[2];
            _stream!.Position = block * Block + 2L * word;
            _stream.Read(two, 0, 2);
            return (ushort)((two[0] << 8) | two[1]);
        }

        private void Wr(int reg, ushort v) => _card.Write(reg, v);
        private ushort Rd(int reg) => _card.Read(reg);

        private static ushort ControlWord(int op, ushort more) => (ushort)(((op & 0xF) << 11) | more);

        private SMDDisk Disk => _card.GetDiskForTest(0);

        private long LbaOf(int cylinder, int head, int sector)
            => ((long)cylinder * Disk.headsPrCylinder + head) * Disk.sectorsPrTrack + sector;

        /// <summary>Clocks the card until ACTIVE drops; the clocks it took, or -1.</summary>
        private int RunUntilNotActive(int limit)
        {
            for (int t = 0; t < limit; t++)
            {
                if ((Rd(RStatus) & StActive) == 0)
                {
                    return t;
                }
                _card.Clock();
            }
            return -1;
        }

        /// <summary>Clocks the card until on cylinder (b14) comes on; the clocks it took, or -1.</summary>
        private int RunUntilOnCylinder(int limit)
        {
            for (int t = 0; t < limit; t++)
            {
                if ((Rd(RStatus) & StOnCylinder) != 0)
                {
                    return t;
                }
                _card.Clock();
            }
            return -1;
        }

        private void DeviceClear()
        {
            Wr(WControl, CwDeviceClear);
            Rd(RStatus);
        }

        /// <summary>Loads the block address registers (I: head/sector, II: cylinder).</summary>
        private void LoadBlock(int cylinder, int head, int sector)
        {
            Wr(WControl, ControlWord(0, 0));
            Wr(WBlock, (ushort)((head << 8) | sector));
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WBlock, (ushort)cylinder);
        }

        /// <summary>Loads memory address and word count (two writes each, upper half first).</summary>
        private void LoadMemAndCount(uint mem, uint words)
        {
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WMar, (ushort)(mem >> 16));
            Wr(WMar, (ushort)mem);
            Wr(WWc, (ushort)(words >> 16));
            Wr(WWc, (ushort)words);
        }

        /// <summary>Starts an operation; does not wait for it.</summary>
        private void Go(int op, int cylinder, int head, int sector, uint mem, uint words, ushort more = 0)
        {
            LoadMemAndCount(mem, words);
            LoadBlock(cylinder, head, sector);
            Wr(WControl, ControlWord(op, (ushort)(CwActive | more)));
        }

        /// <summary>One whole operation; the status after it ended, or 0xFFFF if it never did.</summary>
        private ushort Transfer(int op, int cylinder, int head, int sector, uint mem, uint words, ushort more = 0)
        {
            Go(op, cylinder, head, sector, mem, words, more);
            if (RunUntilNotActive(OpLimit) < 0)
            {
                return 0xFFFF;
            }
            return Rd(RStatus);
        }

        /// <summary>Initiate Seek, then waits for the heads to arrive.</summary>
        private void SeekAndArrive(int cylinder)
        {
            LoadBlock(cylinder, 0, 0);
            Wr(WControl, ControlWord(OpInitiateSeek, CwActive));
            Assert.That(RunUntilOnCylinder(OpLimit), Is.GreaterThanOrEqualTo(0), "the heads arrive");
        }

        // ---- drive timing (nd100x 145149a) --------------------------------------------------

        [Test]
        public void InitiateSeek_EndsAtOnce_OnCylinderComesBackAfterTheSeekTime()
        {
            const int cyl = 300;
            int expected = NDBusDiscControllerSMD.SeekTicks(Disk, 0, cyl);
            LoadBlock(cyl, 0, 0);
            Wr(WControl, ControlWord(OpInitiateSeek, CwActive));

            // M4: "as soon as this function is accepted by the disk, the operation will be
            // completed" - the controller is done, the drive is not.
            ushort st = Rd(RStatus);
            Assert.That(st & StActive, Is.EqualTo(0), "M4 ends at once (normal end of operation 2)");
            Assert.That(st & StFinished, Is.Not.EqualTo(0), "status b3 after M4");
            Assert.That(st & StOnCylinder, Is.EqualTo(0), "on cylinder drops when the heads start to move");

            // A control word loaded while the heads move must not bring on cylinder back
            // (DISC-TEMA: "became 1 immediately").
            Wr(WControl, ControlWord(0, 0));
            Assert.That(Rd(RStatus) & StOnCylinder, Is.EqualTo(0), "a control word load does not set on cylinder while the heads move");
            Assert.That(Rd(RSeek) & 1, Is.EqualTo(0), "no seek-complete pulse before the heads arrive");

            int clocks = RunUntilOnCylinder(OpLimit);
            Assert.That(clocks, Is.InRange(expected - 2, expected + 2), "on cylinder comes back after the drive's seek time");
            Assert.That(Rd(RSeek) & 1, Is.Not.EqualTo(0), "the seek-complete pulse comes with the heads");
        }

        [Test]
        public void SeekTimes_FollowTheCdcFigures()
        {
            // CDC 976x brochure: one track 6 ms, average (a third of the stroke) 30 ms, full
            // stroke 55 ms; 507.5 ticks per ms.
            SMDDisk d = Disk;
            int full = d.maxCylinders - 1;
            Assert.That(NDBusDiscControllerSMD.SeekTicks(d, 10, 10), Is.EqualTo(0), "no move, no time");
            Assert.That(NDBusDiscControllerSMD.SeekTicks(d, 0, 1), Is.EqualTo(3045), "one track: 6 ms");
            Assert.That(NDBusDiscControllerSMD.SeekTicks(d, 0, full / 3), Is.EqualTo(15225), "a third of the stroke: 30 ms");
            Assert.That(NDBusDiscControllerSMD.SeekTicks(d, 0, full), Is.EqualTo(27912), "full stroke: 55 ms");
            Assert.That(NDBusDiscControllerSMD.SeekTicks(d, full, 0), Is.EqualTo(27912), "either direction");
            Assert.That(NDBusDiscControllerSMD.TicksPerRevolution, Is.EqualTo(8475), "3600 r/min: 16.7 ms a revolution");
        }

        [Test]
        public void ReturnToZero_EndsWhenOnCylinderDrops_ArmArrivesASeekTimeLater()
        {
            const int cyl = 200;
            SeekAndArrive(cyl);
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.EqualTo(0), "on cylinder 200 before the RTZ");

            int expected = NDBusDiscControllerSMD.SeekTicks(Disk, cyl, 0);
            Wr(WControl, ControlWord(OpReturnToZero, CwActive));
            ushort st = Rd(RStatus);
            Assert.That(st & StActive, Is.EqualTo(0), "RTZ ends at once: RTZ * not ON cyl (sec 3.7.2)");
            Assert.That(st & StOnCylinder, Is.EqualTo(0), "on cylinder is 0 after the RTZ has ended (DISC-TEMA FUNCTION test 5)");

            int clocks = RunUntilOnCylinder(OpLimit);
            Assert.That(clocks, Is.InRange(expected - 2, expected + 2), "the arm reaches cylinder 0 a seek time later");
            Assert.That(Disk.armCylinder, Is.EqualTo(0), "the arm is on cylinder 0");
        }

        [Test]
        public void ReturnToZero_RaisesNoSeekCompletePulse()
        {
            SeekAndArrive(100);
            Assert.That(Transfer(OpRead, 0, 0, 0, 0x100, Words) & StOrErrors, Is.EqualTo(0), "a read consumes the seek's pulse");
            SeekAndArrive(150);
            Assert.That(Transfer(OpRead, 1, 0, 0, 0x100, Words) & StOrErrors, Is.EqualTo(0), "a read consumes the seek's pulse");
            Assert.That(Rd(RSeek) & 0xFF, Is.EqualTo(0), "no pulse before the RTZ");

            Wr(WControl, ControlWord(OpReturnToZero, CwActive));
            Assert.That(RunUntilOnCylinder(OpLimit), Is.GreaterThanOrEqualTo(0), "the arm arrives at cylinder 0");
            Assert.That(Rd(RSeek) & 0xFF, Is.EqualTo(0), "seek condition bits 0-7 stay 0 after an RTZ with no previous Initiate Seek (DISC-TEMA section 7)");
        }

        [Test]
        public void ARead_TakesTheImpliedSeekTheRotationAndOneSectorTimePerSector()
        {
            // The arm is on cylinder 0; a read at cylinder 3 takes the seek there first.
            int seek = NDBusDiscControllerSMD.SeekTicks(Disk, 0, 3);
            int sector = NDBusDiscControllerSMD.SectorTicks(Disk);
            int rev = NDBusDiscControllerSMD.RevolutionTicks(Disk);
            const int sectors = 2;

            Go(OpRead, 3, 0, 5, 0x100, sectors * Words);
            Assert.That(Rd(RStatus) & StActive, Is.Not.EqualTo(0), "active right after the GO (the test loop's WAIT 1, sec 4.4.1)");
            int clocks = RunUntilNotActive(OpLimit);
            Assert.That(clocks, Is.GreaterThanOrEqualTo(seek + sectors * sector - 1), "at least the seek and the sectors' time");
            Assert.That(clocks, Is.LessThanOrEqualTo(seek + rev + sectors * sector + 1), "at most one revolution of waiting on top");
            Assert.That(Disk.armCylinder, Is.EqualTo(3), "the arm is left on the transfer's cylinder");
            Assert.That(_mem[0x100], Is.EqualTo(FileWord(LbaOf(3, 0, 5), 0)), "the read delivered the block at 3/0/5");
        }

        [Test]
        public void AReadOnTheSameCylinder_HasNoSeekTime()
        {
            int sector = NDBusDiscControllerSMD.SectorTicks(Disk);
            int rev = NDBusDiscControllerSMD.RevolutionTicks(Disk);
            Go(OpRead, 0, 1, 7, 0x100, Words);
            int clocks = RunUntilNotActive(OpLimit);
            Assert.That(clocks, Is.InRange(sector - 1, rev + sector + 1), "rotation wait plus one sector, no seek");
        }

        [Test]
        public void ALongTransfer_IsNotCutShortAt65535Ticks()
        {
            // 150 sectors on cylinders 0-1 of the file: about 150 x 470 ticks, more than a ushort.
            const int sectors = 150;
            int sector = NDBusDiscControllerSMD.SectorTicks(Disk);
            Assert.That(sectors * sector, Is.GreaterThan(ushort.MaxValue), "the test needs a time past 65535");
            Go(OpReadParity, 0, 0, 0, 0x100, sectors * Words);
            int clocks = RunUntilNotActive(sectors * sector + 2 * NDBusDiscControllerSMD.RevolutionTicks(Disk));
            Assert.That(clocks, Is.GreaterThanOrEqualTo(sectors * sector - 1), "the whole time, not the low 16 bits of it");
        }

        [Test]
        public void SeekCompleteSearch_WithNoSeek_RunsTheWhole500msWindow()
        {
            int window = NDBusDiscControllerSMD.SMD_TIMEOUT_TICKS;
            Assert.That(window, Is.EqualTo(253750), "500 ms at 507.5 ticks per ms");
            Wr(WControl, ControlWord(OpSeekCompleteSearch, CwActive));
            int clocks = RunUntilNotActive(window + 100);
            Assert.That(clocks, Is.InRange(window - 2, window + 2), "active for the card's 500 ms, not cut at 65535");
            Assert.That(Rd(RStatus) & StTimeout, Is.Not.EqualTo(0), "then timeout (b6)");
        }

        [Test]
        public void SeekCompleteSearch_OutlastsAFullStrokeSeek()
        {
            int full = Disk.maxCylinders - 1;
            LoadBlock(full, 0, 0);
            Wr(WControl, ControlWord(OpInitiateSeek, CwActive));
            Wr(WControl, ControlWord(OpSeekCompleteSearch, CwActive));
            int clocks = RunUntilNotActive(NDBusDiscControllerSMD.SMD_TIMEOUT_TICKS + OpLimit);
            Assert.That(clocks, Is.GreaterThanOrEqualTo(NDBusDiscControllerSMD.SeekFullStrokeTicks - 4), "the search waits for the full-stroke seek");
            ushort st = Rd(RStatus);
            Assert.That(st & StTimeout, Is.EqualTo(0), "the pulse comes inside the window: no timeout");
            Assert.That(st & StOnCylinder, Is.Not.EqualTo(0), "on cylinder at the end");
            Assert.That(Rd(RSeek) & 1, Is.Not.EqualTo(0), "seek complete for unit 0");
        }

        // ---- test mode (sec 4.4) -------------------------------------------------------------

        [Test]
        public void TestModeRead_FillsMemoryFromTheGenerator_Status041030()
        {
            const uint mem = 0x200;
            const uint words = 0x200; // the test loop's WCL 1000B
            _mem[mem + words] = 0x1234;
            // Sec 4.4.1: "the drive address is set to a special pattern used only in test mode".
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WMar, 0);
            Wr(WMar, (ushort)mem);
            Wr(WWc, 0);
            Wr(WWc, (ushort)words);
            Wr(WBlock, 0xAAAA);                         // block address I = 125252
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WBlock, 0x5555);                         // block address II = 052525
            Wr(WControl, ControlWord(OpRead, (ushort)(CwActive | CwTestMode)));
            Assert.That(Rd(RStatus) & StActive, Is.Not.EqualTo(0), "active after the activate (WAIT 1 of the test loop)");

            Assert.That(RunUntilNotActive(OpLimit), Is.GreaterThanOrEqualTo(0), "the test-mode read ends");
            Assert.That(Rd(RStatus), Is.EqualTo(StTestModeRead), "status 041030 after a test-mode read (sec 4.4.1)");
            for (uint i = 0; i < words; i++)
            {
                ushort want = (i & 1) != 0 ? (ushort)0xAAAA : (ushort)0x5555;
                Assert.That(_mem[mem + i], Is.EqualTo(want), $"word {i}: 052525, 125252, ... (DISC-TEMA's order)");
            }
            Assert.That(_mem[mem + words], Is.EqualTo(0x1234), "no more words than the count");
            Wr(WControl, ControlWord(0, CwMultiplex));
            Assert.That(Rd(RMar), Is.EqualTo(0), "word count is zero after the transfer (WAIT 6)");
        }

        [Test]
        public void TestModeCompare_AgainstTheSameStream_HasTheSameStatus_AMismatchIsACompareError()
        {
            const uint mem = 0x200;
            const uint words = 0x40;
            for (uint i = 0; i < words; i++)
            {
                _mem[mem + i] = (i & 1) != 0 ? (ushort)0xAAAA : (ushort)0x5555;
            }
            // Control word 014014: compare, test mode, active (sec 4.4).
            ushort st = Transfer(OpCompare, 0, 0, 0, mem, words, CwTestMode);
            Assert.That(st, Is.EqualTo(StTestModeRead), "compare in test mode: \"the result in the status register should also be the same\"");

            DeviceClear();
            _mem[mem + 5] ^= 0x0010;
            st = Transfer(OpCompare, 0, 0, 0, mem, words, CwTestMode);
            Assert.That(st & StCompareError, Is.Not.EqualTo(0), "a word that differs from the stream is a compare error (b10)");
            Assert.That(st & StActive, Is.EqualTo(0), "the compare ends");
        }

        [Test]
        public void AnOrdinaryCompareMismatch_SetsCompareError()
        {
            Assert.That(Transfer(OpRead, 0, 0, 3, 0x300, Words) & StOrErrors, Is.EqualTo(0), "read the block to compare with");
            _mem[0x300 + 17] ^= 1;
            ushort st = Transfer(OpCompare, 0, 0, 3, 0x300, Words);
            Assert.That(st & StCompareError, Is.Not.EqualTo(0), "\"A mismatch causes compare error to be set\" (M3)");
        }

        // ---- address fields (nd100x 809719d, BUGS.md S4) --------------------------------------

        /// <summary>Write Format of one track with fields (cylinder, head &lt;&lt; 8 | (first + s)).</summary>
        private ushort FormatTrack(int cylinder, int head, int first)
        {
            const uint mem = 0x8000;
            int spt = Disk.sectorsPrTrack;
            for (int s = 0; s < spt; s++)
            {
                _mem[mem + 2 * s] = (ushort)cylinder;
                _mem[mem + 2 * s + 1] = (ushort)((head << 8) | (first + s));
            }
            return Transfer(OpWriteFormat, cylinder, head, 0, mem, (uint)(2 * spt));
        }

        [Test]
        public void AReformattedTrack_WithoutTheSector_EndsInAddressMismatch()
        {
            // DISC-TEMA FUNCTION test 5 numbers the sectors 040-061 and reads sector 0.
            ushort st = FormatTrack(1, 2, 32);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "Write Format with any fields is a good write");

            Go(OpRead, 1, 2, 0, 0x100, Words);
            Assert.That(Rd(RStatus) & StActive, Is.Not.EqualTo(0), "the controller searches the track: still active after the GO");
            Assert.That(RunUntilNotActive(OpLimit), Is.GreaterThan(0), "the search ends");
            st = Rd(RStatus);
            Assert.That(st & StAddressMismatch, Is.Not.EqualTo(0), "no sector with that address: address mismatch (b8)");
            Assert.That(st & StOrErrors, Is.Not.EqualTo(0), "and the inclusive OR (b4)");

            // Another track is not touched.
            DeviceClear();
            st = Transfer(OpRead, 1, 1, 0, 0x100, Words);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "the track beside it keeps its natural fields");

            // Formatted back with the natural fields, the track reads again.
            DeviceClear();
            Assert.That(FormatTrack(1, 2, 0) & StOrErrors, Is.EqualTo(0), "format back to the natural fields");
            Assert.That(Disk.formattedTracks.Count, Is.EqualTo(0), "a natural track is not kept");
            st = Transfer(OpRead, 1, 2, 0, 0x100, Words);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "the read works again");
            Assert.That(_mem[0x100], Is.EqualTo(FileWord(LbaOf(1, 2, 0), 0)), "and returns the block");
        }

        [Test]
        public void ATrackFormattedInAnotherSectorOrder_StillFindsEverySector()
        {
            // Every address is on the track, only in another physical order (an interleave), so
            // the controller finds each one: no mismatch.
            const uint mem = 0x8000;
            int spt = Disk.sectorsPrTrack;
            for (int s = 0; s < spt; s++)
            {
                _mem[mem + 2 * s] = 3;
                _mem[mem + 2 * s + 1] = (ushort)((4 << 8) | ((s * 5) % spt));
            }
            Assert.That(Transfer(OpWriteFormat, 3, 4, 0, mem, (uint)(2 * spt)) & StOrErrors, Is.EqualTo(0), "format with an interleave");
            Assert.That(Disk.FindTrackFormat(3, 4), Is.Not.Null, "fields other than the natural ones are kept");
            ushort st = Transfer(OpRead, 3, 4, 0, 0x100, 4 * Words);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "every sector's address is found");
        }

        [Test]
        public void ATransferRunningIntoAReformattedTrack_IsAnAddressMismatch()
        {
            // Two sectors from the last sector of head 0: the second is sector 0 of head 1.
            Assert.That(FormatTrack(0, 1, 40) & StOrErrors, Is.EqualTo(0), "reformat head 1");
            int last = Disk.sectorsPrTrack - 1;
            ushort st = Transfer(OpRead, 0, 0, last, 0x100, 2 * Words);
            Assert.That(st & StAddressMismatch, Is.Not.EqualTo(0), "the second sector's address is not on head 1");
        }

        // ---- abnormal completion, status bit 12 (ND-11.020.01 sec 3.7.2) ----------------------
        // "There are five conditions that can set status bit 12": loss of ready (b13) during an
        // operation, address mismatch (b8) when not formatting, fault / ECC parity error /
        // missing read clocks (b7), illegal load (b5) while busy, and timeout (b6).

        [Test]
        public void Timeout_SetsAbnormalCompletion()
        {
            Wr(WControl, ControlWord(OpSeekCompleteSearch, CwActive));
            Assert.That(RunUntilNotActive(NDBusDiscControllerSMD.SMD_TIMEOUT_TICKS + 100), Is.GreaterThan(0), "the search window runs out");
            ushort st = Rd(RStatus);
            Assert.That(st & StTimeout, Is.Not.EqualTo(0), "timeout (b6)");
            Assert.That(st & StAbnormalCompletion, Is.Not.EqualTo(0), "timeout is an abnormal end (b12, sec 3.7.2 cause 5)");
            Assert.That(st & StOrErrors, Is.Not.EqualTo(0), "and the inclusive OR (b4)");
        }

        [Test]
        public void AddressMismatchOnARead_SetsAbnormalCompletion()
        {
            Assert.That(FormatTrack(1, 2, 32) & StOrErrors, Is.EqualTo(0), "reformat the track without sector 0");
            ushort st = Transfer(OpRead, 1, 2, 0, 0x100, Words);
            Assert.That(st & StAddressMismatch, Is.Not.EqualTo(0), "address mismatch (b8)");
            Assert.That(st & StAbnormalCompletion, Is.Not.EqualTo(0), "a mismatch when not formatting is an abnormal end (b12, sec 3.7.2 cause 2)");
        }

        [Test]
        public void AnOutOfRangeAddress_IsAbnormalOnARead_ButNotOnAFormat()
        {
            int past = Disk.maxCylinders;
            ushort st = Transfer(OpRead, past, 0, 0, 0x100, Words);
            Assert.That(st & StAddressMismatch, Is.Not.EqualTo(0), "a read past the last cylinder: address mismatch (b8)");
            Assert.That(st & StAbnormalCompletion, Is.Not.EqualTo(0), "not formatting: abnormal end (b12)");

            DeviceClear();
            Assert.That(Rd(RStatus) & StAbnormalCompletion, Is.EqualTo(0), "device clear drops b12");
            st = FormatTrack(past, 0, 0);
            Assert.That(st & StAddressMismatch, Is.Not.EqualTo(0), "a format past the last cylinder: address mismatch (b8)");
            Assert.That(st & StAbnormalCompletion, Is.EqualTo(0), "\"when not formatting\": a format's mismatch is not an abnormal end (sec 3.7.2 cause 2)");
        }

        [Test]
        public void IllegalLoadWhileBusy_SetsAbnormalCompletion()
        {
            Go(OpRead, 2, 0, 0, 0x100, Words);
            Assert.That(Rd(RStatus) & StActive, Is.Not.EqualTo(0), "busy with the read");
            Wr(WWc, 0x10);                               // a register load while active
            ushort st = Rd(RStatus);
            Assert.That(st & StIllegalLoad, Is.Not.EqualTo(0), "illegal load (b5)");
            Assert.That(st & StAbnormalCompletion, Is.Not.EqualTo(0), "illegal load while busy is an abnormal end (b12, sec 3.7.2 cause 4)");
            Assert.That(st & StOrErrors, Is.Not.EqualTo(0), "and the inclusive OR (b4)");
        }

        [Test]
        public void ForcedEccParityError_SetsAbnormalCompletion()
        {
            Rd(RStatus);
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WWc, 2);                                  // ECC control bit 1: force parity error
            Wr(WControl, ControlWord(0, 0));
            ushort st = Rd(RStatus);
            Assert.That(st & StHardwareError, Is.Not.EqualTo(0), "ECC parity error is a hardware error (b7)");
            Assert.That(st & StAbnormalCompletion, Is.Not.EqualTo(0), "ECC parity error is an abnormal end (b12, sec 3.7.2 cause 3)");
        }

        [Test]
        public void WriteFormat_TakesTheSeekTheWaitForSector0AndARevolutionPerTrack()
        {
            int rev = NDBusDiscControllerSMD.RevolutionTicks(Disk);
            int seek = NDBusDiscControllerSMD.SeekTicks(Disk, 0, 2);
            const uint mem = 0x8000;
            int spt = Disk.sectorsPrTrack;
            const int tracks = 3;
            for (int t = 0; t < tracks; t++)
            {
                for (int s = 0; s < spt; s++)
                {
                    _mem[mem + 2 * (t * spt + s)] = 2;
                    _mem[mem + 2 * (t * spt + s) + 1] = (ushort)((t << 8) | s);
                }
            }
            Go(OpWriteFormat, 2, 0, 0, mem, (uint)(2 * spt * tracks));
            int clocks = RunUntilNotActive(OpLimit);
            Assert.That(clocks, Is.GreaterThanOrEqualTo(seek + tracks * rev - 1), "seek plus one revolution per track");
            Assert.That(clocks, Is.LessThanOrEqualTo(seek + (tracks + 1) * rev + 1), "plus at most one revolution waiting for sector 0");
            Assert.That(Disk.armCylinder, Is.EqualTo(2), "the arm is on the formatted cylinder");
        }

        [Test]
        public void WriteFormat_KeepsFieldsForEveryTrackOfTheCount()
        {
            const uint mem = 0x8000;
            int spt = Disk.sectorsPrTrack;
            // Two tracks, starting on the last head: the second one is head 0 of the next cylinder.
            int lastHead = Disk.headsPrCylinder - 1;
            for (int s = 0; s < spt; s++)
            {
                _mem[mem + 2 * s] = 7;
                _mem[mem + 2 * s + 1] = (ushort)s;
                _mem[mem + 2 * (spt + s)] = 9;
                _mem[mem + 2 * (spt + s) + 1] = (ushort)s;
            }
            Assert.That(Transfer(OpWriteFormat, 1, lastHead, 0, mem, (uint)(4 * spt)) & StOrErrors, Is.EqualTo(0), "format two tracks");
            Assert.That(Disk.FindTrackFormat(1, lastHead), Is.Not.Null, "the first track's fields are kept");
            Assert.That(Disk.FindTrackFormat(2, 0), Is.Not.Null, "the second track is head 0 of the next cylinder");
            Assert.That(Disk.FindTrackFormat(1, 0), Is.Null, "no other track");
        }

        // ---- ECC control and long mode (port of test_smd_units.c, nd100x 809719d) ------------

        [Test]
        public void EccControl_OneWriteLoadsIt_AndTheWordCountFlipFlopDoesNotMove()
        {
            // ND-11.020.01 sec 2.8: only the word count is "loaded by two successive
            // instructions"; the MAR/WC flip-flop does not toggle on the ECC control register.
            Rd(RStatus);
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WWc, 4);                                  // ECC control: long
            Assert.That(_card.GetEccControlForTest(), Is.EqualTo(4), "one write loads the whole ECC control register");
            Wr(WControl, ControlWord(0, 0));
            Wr(WWc, 0);
            Wr(WWc, 0x200);
            Wr(WControl, ControlWord(0, CwMultiplex));
            Assert.That(Rd(RMar), Is.EqualTo(0x200), "an ECC control load does not move the word count flip-flop (low half)");
            Assert.That(Rd(RMar), Is.EqualTo(0), "high half");
        }

        [Test]
        public void ALongRead_Delivers516WordsASector_AndEndsWithDataError()
        {
            for (int i = 0; i < 520; i++)
            {
                _mem[0x400 + i] = 0xA72E; // 0123456
            }
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WWc, 4);
            // BIGFUNC item 11: word count 1004B, ECC control bit 2.
            ushort st = Transfer(OpRead, 0, 0, 2, 0x400, 516);
            Assert.That(st != 0xFFFF && (st & StDataError) != 0, Is.True, "a long read ends with data error (status bit 9)");
            for (int i = 0; i < Words; i++)
            {
                Assert.That(_mem[0x400 + i], Is.EqualTo(FileWord(LbaOf(0, 0, 2), i)), $"data word {i} first");
            }
            Assert.That(_mem[0x400 + 515] & 0xFF, Is.EqualTo(0xFF), "the last of the 4 extra words ends with the end-of-record byte 377");
            Assert.That(_mem[0x400 + 516], Is.EqualTo(0xA72E), "a long read of 1004B words writes no more than that");
            DeviceClear();

            // With the long bit cleared, the same read is an ordinary one again.
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WWc, 0);
            st = Transfer(OpRead, 0, 0, 2, 0x400, Words);
            Assert.That(st != 0xFFFF && (st & StDataError) == 0, Is.True, "an ordinary read has no data error");
        }

        [Test]
        public void ALongReadOfTwoSectors_PutsEachSectorsExtraWordsAfterIt()
        {
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WWc, 4);
            ushort st = Transfer(OpRead, 0, 0, 4, 0x400, 2 * 516);
            Assert.That(st & StDataError, Is.Not.EqualTo(0), "data error");
            Assert.That(_mem[0x400 + 516], Is.EqualTo(FileWord(LbaOf(0, 0, 5), 0)), "the second sector's data starts after the first one's 516 words");
            Assert.That(_mem[0x400 + 2 * 516 - 1] & 0xFF, Is.EqualTo(0xFF), "the second sector ends with its own end-of-record byte");
        }

        [Test]
        public void ALongWrite_KeepsTheDataWordsOnly()
        {
            const uint mem = 0x2000;
            for (int i = 0; i < 516; i++)
            {
                _mem[mem + i] = (ushort)(0x5000 + i);
            }
            Wr(WControl, ControlWord(0, CwMultiplex));
            Wr(WWc, 4);
            ushort st = Transfer(OpWrite, 0, 1, 1, mem, 516);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "the long write ends without error");
            long lba = LbaOf(0, 1, 1);
            for (int i = 0; i < Words; i++)
            {
                Assert.That(FileWord(lba, i), Is.EqualTo((ushort)(0x5000 + i)), $"data word {i} on the pack");
            }
            Assert.That(FileWord(lba + 1, 0), Is.EqualTo((ushort)(0x1000 | (lba + 1))), "the 4 extra words go nowhere (nd100x BUGS.md S3): the next sector is untouched");
        }

        // ---- whole sectors (nd100x 809719d, BUGS.md S5) ---------------------------------------

        [Test]
        public void AShortWrite_FillsTheRestOfTheSectorWithZero()
        {
            const uint mem = 0x2000;
            for (int i = 0; i < 100; i++)
            {
                _mem[mem + i] = 0x7777;
            }
            ushort st = Transfer(OpWrite, 0, 2, 6, mem, 100);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "a short write ends without error");
            long lba = LbaOf(0, 2, 6);
            Assert.That(FileWord(lba, 99), Is.EqualTo(0x7777), "the words written");
            Assert.That(FileWord(lba, 100), Is.EqualTo(0), "the rest of the sector is zero");
            Assert.That(FileWord(lba, Words - 1), Is.EqualTo(0), "to its end");
            Assert.That(FileWord(lba + 1, 0), Is.EqualTo((ushort)(0x1000 | (lba + 1))), "the next sector is untouched");
        }

        [Test]
        public void AReadOfPartOfASector_ReadsTheWholeSectorButStoresOnlyTheCount()
        {
            _mem[0x100 + 600] = 0x4321;
            ushort st = Transfer(OpRead, 0, 3, 0, 0x100, 600);
            Assert.That(st & StOrErrors, Is.EqualTo(0), "the read ends without error");
            Assert.That(_mem[0x100 + 599], Is.EqualTo(FileWord(LbaOf(0, 3, 1), 599 - Words)), "word 599 is the second sector's word 87");
            Assert.That(_mem[0x100 + 600], Is.EqualTo(0x4321), "no more words than the count");
        }

        // ---- the shared memory address / word count flip-flop (card 3044 sheet 3) ------------

        /// <summary>
        /// Reads the word count: a status read first (the reads share the flip-flop with the
        /// writes, so after an odd number of writes the next read would be the second of a pair),
        /// then two +0 reads with CWR=1, low half first.
        /// </summary>
        private uint ReadWordCount()
        {
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WControl, ControlWord(0, CwMultiplex));
            uint lo = Rd(RMar);
            uint hi = Rd(RMar);
            return (hi & 0xFF) << 16 | lo;
        }

        [Test]
        public void OneWordCountWriteOf002000_Gives1024Words()
        {
            // The ND-120 mass storage load writes +7 once with 002000 (Logisim bench of card
            // 3044: the word count reads back 00 002000).
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);                                  // flip-flop to "first of a pair"
            Wr(WWc, 0x400);                               // 002000
            Assert.That(ReadWordCount(), Is.EqualTo(1024u), "one write loads all 24 bits: 1024 words");
        }

        [Test]
        public void TheFirstWriteLoadsAll24Bits_TheSecondBits0To15Only()
        {
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WWc, 0x1203);                              // first: bits 16-23 = 003, bits 0-15 = 0x1203
            Assert.That(ReadWordCount(), Is.EqualTo(0x031203u), "the first write: A bits 0-7 into bits 16-23 and A into bits 0-15");

            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WWc, 0x0002);
            Wr(WWc, 0x0400);                              // second: bits 0-15 only
            Assert.That(ReadWordCount(), Is.EqualTo(0x020400u), "the usual pair: upper byte, then the low 16 bits");
        }

        [Test]
        public void AnAddressWriteThenAWordCountWrite_ShareTheFlipFlop()
        {
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WWc, 0x0005);                              // first of a pair: word count = 05 000005
            Rd(RStatus);
            Wr(WMar, 0x0007);                             // first of a pair: address = 07 000007
            Wr(WWc, 0x0123);                              // the SECOND of the pair: bits 0-15 only
            Assert.That(ReadWordCount(), Is.EqualTo(0x050123u), "the word count write after an address write loads bits 0-15 only");

            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            uint lo = Rd(RMar);
            uint hi = Rd(RMar);
            Assert.That((hi & 0xFF) << 16 | lo, Is.EqualTo(0x070007u), "the address keeps what its one write loaded");
        }

        [Test]
        public void ReadsAlternateAcrossTheTwoRegisters()
        {
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WMar, 0x0011);
            Wr(WMar, 0x2222);                             // address = 11 002222
            Wr(WWc, 0x0033);
            Wr(WWc, 0x4444);                              // word count = 33 004444
            Rd(RStatus);

            Wr(WControl, ControlWord(0, 0));
            Assert.That(Rd(RMar), Is.EqualTo(0x2222), "first read: address bits 0-15");
            Wr(WControl, ControlWord(0, CwMultiplex));    // a control word load does not move the flip-flop
            Assert.That(Rd(RMar) & 0xFF, Is.EqualTo(0x33), "second read, now of the word count: its bits 16-23");
            Assert.That(Rd(RMar), Is.EqualTo(0x4444), "third read: word count bits 0-15");
        }

        [Test]
        public void AWriteAndAReadAreOnePair()
        {
            // Reads and writes count on the same flip-flop: after one write, the next read is the
            // second of the pair and gives bits 16-23.
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WWc, 0x0402);                              // first write: 02 000402
            Wr(WControl, ControlWord(0, CwMultiplex));
            Assert.That(Rd(RMar) & 0xFF, Is.EqualTo(0x02), "the read after one write gives bits 16-23");
            Assert.That(Rd(RMar), Is.EqualTo(0x0402), "and the next one bits 0-15");
        }

        [Test]
        public void AStatusReadResetsTheFlipFlop()
        {
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);
            Wr(WMar, 0x0001);                             // first of a pair
            Rd(RStatus);                                  // reset: the next write is a first again
            Wr(WWc, 0x0400);
            Assert.That(ReadWordCount(), Is.EqualTo(1024u), "after a status read the word count write is the first of a pair");

            Rd(RStatus);
            Wr(WControl, ControlWord(0, CwMultiplex));
            Rd(RMar);                                     // first read
            Wr(WControl, ControlWord(0, 0));
            Rd(RStatus);                                  // reset
            Assert.That(Rd(RMar), Is.EqualTo(0x0001), "after a status read the next read gives bits 0-15 again (the address's low half)");
        }

        [Test]
        public void TheEndOfATransferResetsTheFlipFlop()
        {
            LoadMemAndCount(0x100, Words);
            LoadBlock(0, 0, 0);
            Wr(WControl, ControlWord(0, 0));
            Rd(RMar);                                     // one read: the flip-flop is at "second"
            Wr(WControl, ControlWord(OpRead, CwActive));
            // Run the transfer out without a status read (a status read resets the flip-flop too).
            for (int t = 0; t < OpLimit; t++)
            {
                _card.Clock();
            }
            Wr(WControl, ControlWord(0, 0));
            Wr(WWc, 0x0400);
            Assert.That(ReadWordCount(), Is.EqualTo(1024u), "the first write after a transfer is the first of a pair");
            Assert.That(Rd(RStatus) & StActive, Is.EqualTo(0), "the transfer had ended");
        }

        // ---- memory that does not answer ------------------------------------------------------

        private const ushort StBusError = 1 << 11;

        /// <summary>
        /// The card in a machine whose memory is 64 K words, and a transfer to the word after it.
        /// Status bit 11 is "FIFO over/underrun or ND-100 Bus error" (ND-11.020.01 sec 2.5); the
        /// operation ends, and it is not a program error.
        /// </summary>
        /// <param name="op">The operation.</param>
        /// <param name="also">Status bits that must be set with bit 11.</param>
        /// <param name="more">Extra control word bits.</param>
        [TestCase(OpRead, (ushort)0, (ushort)0)]
        [TestCase(OpWrite, StAbnormalCompletion, (ushort)0)]
        [TestCase(OpCompare, StCompareError, (ushort)0)]
        [TestCase(OpRead, (ushort)0, CwTestMode)]
        [TestCase(OpCompare, StCompareError, CwTestMode)]
        public void InAMachine_NoMemoryAtTheAddress_IsBit11(int op, ushort also, ushort more)
        {
            var memory = new RetroCore.Machines.ND100.ND100Memory(2 * MemWords, RetroCore.CPU.ND100.CpuND100.CpuType.ND110, MachineEnvironment.Test);
            memory.RegisterIODevice(_card);
            ushort before = FileWord(LbaOf(0, 0, 2), 0);
            ushort st = Transfer(op, 0, 0, 2, MemWords, Words, more);
            Assert.That(st, Is.Not.EqualTo(0xFFFF), "the operation ended");
            Assert.That(st & StBusError, Is.Not.Zero, "bit 11");
            Assert.That(st & also, Is.EqualTo(also), "the other bits of this operation");
            Assert.That(FileWord(LbaOf(0, 0, 2), 0), Is.EqualTo(before), "nothing is written to the disk");
        }

        // ---- test mode leaves the arm alone ----------------------------------------------------

        [Test]
        public void TestMode_DoesNotMoveTheArm()
        {
            Go(OpRead, 400, 0, 0, 0x200, 16, CwTestMode);
            Assert.That(RunUntilNotActive(OpLimit), Is.GreaterThanOrEqualTo(0), "ends");
            Assert.That(Disk.armCylinder, Is.EqualTo(0), "the generator, not the drive: the arm stays");
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.EqualTo(0), "and on cylinder");
        }
    }
}
