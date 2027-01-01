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
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.ControllerDiscWinchester
{
    /// <summary>
    /// The Winchester controller (ND-11.015.01, cards 3041/3038) with both disk units, driven
    /// the way a driver drives it: one register write at a time, against two units that each
    /// have their own backing file and their own geometry.
    /// </summary>
    /// <remarks>
    /// <para>The same checks exist for nd100x in its <c>tests/test_winchester_units.c</c> (38
    /// checks). This is the C# port, so the two emulators are held to the same behaviour. The
    /// assert messages are the C check messages, so a failure here can be found there.</para>
    /// <para>The rest of this file covers what the C# controller got wrong before the port:
    /// errors ending inside the IOX, the interrupt on the wrong control bit, on-cylinder forced
    /// on, device clear dropping the unit selection and the block address, the range check on
    /// the total position only, write protect, DMA failures and short writes.</para>
    /// <para>Every backing file is a temporary file, never an image in the repository. When
    /// <c>RETROCORE_WINCHESTER_IMAGE</c> names a pack, unit 1 also gets a COPY of it and is
    /// read through the controller and compared with the file.</para>
    /// </remarks>
    [TestFixture]
    public class NDBusDiscControllerWinchesterUnitsTests
    {
        private const int Units = 2;
        private const int Block = 1024;
        private const int Words = Block / 2;
        private const int MemWords = 65536;

        // Register offsets (ND-11.015.01 sec 3.1).
        private const int RMa = 0;
        private const int WMa = 1;
        private const int WBlock = 3;
        private const int RStatus = 4;
        private const int WControl = 5;
        private const int RBlock = 6;
        private const int WWc = 7;

        // Control word (sec 3.4).
        private const ushort CwIntNotActive = 1 << 0;
        private const ushort CwIntErrors = 1 << 1;
        private const ushort CwActive = 1 << 2;
        private const ushort CwDevClear = 1 << 4;
        private const ushort CwOut = 1 << 14; // seek away from cylinder 0
        private const ushort CwBadTrack = 1 << 15;

        // Status (sec 3.5).
        private const ushort StActive = 1 << 2;
        private const ushort StFinished = 1 << 3;
        private const ushort StDiskFault = 1 << 7;
        private const ushort StAddrMism = 1 << 8;
        private const ushort StCompare = 1 << 10;
        private const ushort StDma = 1 << 11;
        private const ushort StOnCylinder = 1 << 14;

        /// <summary>Error OR (bit 4) and the error bits 5-11.</summary>
        private const ushort StErrors = 0x0FF0;

        // Device operations (sec 3.4, bits 13-11).
        private const int OpRead = 0;
        private const int OpWrite = 1;
        private const int OpReadParity = 2;
        private const int OpCompare = 3;
        private const int OpSeek = 4;
        private const int OpWriteFormat = 5;
        private const int OpLoadCtrlBits = 6;
        private const int OpReturnToZero = 7;

        /// <summary>Write Format, first address word bit 4 (sec 3.4.6).</summary>
        private const ushort FieldBadTrackFlag = 1 << 4;

        private sealed class UnitFile
        {
            public FileStream? Stream;
            public string? Path;
            public long Size;
            public bool ReadOnly;
        }

        private readonly UnitFile[] _units = new UnitFile[Units];
        private readonly ushort[] _mem = new ushort[MemWords];
        private NDBusDiscControllerWinchester? _card;

        [SetUp]
        public void SetUp()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            for (int u = 0; u < Units; u++)
            {
                _units[u] = new UnitFile();
            }
            Array.Clear(_mem, 0, _mem.Length);
        }

        [TearDown]
        public void TearDown()
        {
            for (int u = 0; u < Units; u++)
            {
                RemoveUnit(u);
            }
            _card = null;
        }

        // ---- the two units' backing files -----------------------------------------------------

        private void RemoveUnit(int unit)
        {
            UnitFile f = _units[unit];
            if (f.Stream != null)
            {
                f.Stream.Dispose();
                f.Stream = null;
            }
            if (f.Path != null)
            {
                try { File.Delete(f.Path); } catch (IOException) { }
                f.Path = null;
            }
            f.Size = 0;
            f.ReadOnly = false;
        }

        /// <summary>
        /// A synthetic pack: every word of block b on unit u is <c>(u &lt;&lt; 12) | b</c>, so a
        /// word from the wrong unit or the wrong block shows it.
        /// </summary>
        private void MakeSyntheticUnit(int unit, int blocks)
        {
            RemoveUnit(unit);
            string path = System.IO.Path.GetTempFileName();
            var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            byte[] buf = new byte[Block];
            for (int b = 0; b < blocks; b++)
            {
                ushort w = (ushort)((unit << 12) | (b & 0xFFF));
                for (int i = 0; i < Block; i += 2)
                {
                    buf[i] = (byte)(w >> 8);
                    buf[i + 1] = (byte)w;
                }
                fs.Write(buf, 0, Block);
            }
            fs.Flush();
            _units[unit].Stream = fs;
            _units[unit].Path = path;
            _units[unit].Size = (long)blocks * Block;
        }

        /// <summary>A temporary copy of a real pack on <paramref name="unit"/>.</summary>
        private void CopyPackToUnit(int unit, string image)
        {
            RemoveUnit(unit);
            string path = System.IO.Path.GetTempFileName();
            File.Copy(image, path, true);
            var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            _units[unit].Stream = fs;
            _units[unit].Path = path;
            _units[unit].Size = fs.Length;
        }

        /// <summary>One word straight from a unit's file, bypassing the controller.</summary>
        private ushort FileWord(int unit, long block, int word)
        {
            FileStream fs = _units[unit].Stream!;
            fs.Position = block * Block + 2L * word;
            int hi = fs.ReadByte();
            int lo = fs.ReadByte();
            return (ushort)((hi << 8) | lo);
        }

        // ---- the card, wired to the files and to a memory array ----------------------------

        /// <summary>
        /// A card at thumbwheel 0 (IOX 500-507). Unit 0 takes its layout from its image size
        /// (a small file gets the Micropolis 1325: 8 heads, 9 sectors); unit 1 is forced to
        /// the DISC-14MB layout (3 heads, 12 sectors) when <paramref name="unit1Dt014"/> is
        /// set, so the two units have different geometry.
        /// </summary>
        private NDBusDiscControllerWinchester CreateCard(bool unit1Dt014 = true)
        {
            var card = new NDBusDiscControllerWinchester(0);
            if (unit1Dt014)
            {
                card.SetDiskType(1, NDBusDiscControllerWinchester.DiskTypes.DT014);
            }
            card.IsMountedCallback = (cid, unit) => unit >= 0 && unit < Units && _units[unit].Stream != null;
            card.DeviceInfoCallback = (cid, unit) =>
            {
                if (unit < 0 || unit >= Units || _units[unit].Stream == null)
                {
                    return null!;
                }
                return new DeviceInfo { FilePath = _units[unit].Path ?? "", Size = _units[unit].Size, IsReadOnly = _units[unit].ReadOnly };
            };
            card.BlockReadCallback = (cid, unit, position, count) =>
            {
                FileStream? fs = (unit >= 0 && unit < Units) ? _units[unit].Stream : null;
                if (fs == null || position + count > _units[unit].Size)
                {
                    return null!;
                }
                byte[] buf = new byte[count];
                fs.Position = position;
                int total = 0;
                while (total < count)
                {
                    int n = fs.Read(buf, total, count - total);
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
                FileStream? fs = (unit >= 0 && unit < Units) ? _units[unit].Stream : null;
                if (fs == null || position + data.Length > _units[unit].Size)
                {
                    throw new IOException("no room on unit " + unit);
                }
                fs.Position = position;
                fs.Write(data, 0, data.Length);
                fs.Flush();
            };
            card.OnWriteWordByVirtualAddress += (address, data) =>
            {
                if (address < MemWords)
                {
                    _mem[address] = data;
                }
            };
            // An address outside the memory array is a failed memory cycle (-1).
            card.OnReadWordByVirtualAddress += (uint address, out int data) =>
            {
                data = address < MemWords ? _mem[address] : -1;
            };
            card.Reset();
            return card;
        }

        /// <summary>The standard pair: unit 0 a 1325 with 4 cylinders of data, unit 1 a DT014 with 4.</summary>
        private void StandardUnits()
        {
            MakeSyntheticUnit(0, 4 * 8 * 9);
            MakeSyntheticUnit(1, 4 * 3 * 12);
            _card = CreateCard();
        }

        private void Wr(int reg, ushort v) => _card!.Write(reg, v);
        private ushort Rd(int reg) => _card!.Read(reg);

        private static ushort Cw(int unit, int op, int head, ushort more)
            => (ushort)(((unit & 1) << 9) | ((op & 7) << 11) | ((head & 0xF) << 5) | more);

        /// <summary>Runs the card's queued completion; returns the status once not active, or 0xFFFF.</summary>
        private ushort WaitDone()
        {
            for (int t = 0; t < 100000; t++)
            {
                ushort st = Rd(RStatus);
                if ((st & StActive) == 0)
                {
                    return st;
                }
                _card!.Clock();
            }
            return 0xFFFF;
        }

        private void DeviceClear()
        {
            Wr(WControl, CwDevClear);
            Rd(RStatus);
        }

        /// <summary>M4: step <paramref name="count"/> cylinders, outwards or towards 0.</summary>
        private ushort Step(int unit, int count, bool outwards)
        {
            Wr(WWc, (ushort)count);
            Wr(WControl, Cw(unit, OpSeek, 0, (ushort)(CwActive | (outwards ? CwOut : 0))));
            return WaitDone();
        }

        private ushort Rtz(int unit)
        {
            Wr(WControl, Cw(unit, OpReturnToZero, 0, CwActive));
            return WaitDone();
        }

        /// <summary>Loads memory address, block address and word count, then activates.</summary>
        private void Activate(int unit, int op, int cylinder, int head, int sector, uint mem, ushort words, ushort more)
        {
            Rd(RStatus); // sets the upper/lower flip-flop
            Wr(WMa, (ushort)(mem >> 16));
            Wr(WMa, (ushort)mem);
            Wr(WBlock, (ushort)((cylinder << 5) | sector));
            Wr(WWc, words);
            Wr(WControl, Cw(unit, op, head, (ushort)(CwActive | more)));
        }

        private ushort Transfer(int unit, int op, int cylinder, int head, int sector, uint mem, ushort words, ushort more = 0)
        {
            Activate(unit, op, cylinder, head, sector, mem, words, more);
            return WaitDone();
        }

        private long LbaOf(int unit, int c, int h, int s)
        {
            WDDisk d = _card!.GetDiskForTest(unit);
            return ((long)c * d.headsPrCylinder + h) * d.sectorsPrTrack + s;
        }

        private static ushort Pattern(int unit, long block) => (ushort)((unit << 12) | (int)(block & 0xFFF));

        // ==== the 38 checks of nd100x tests/test_winchester_units.c ============================

        [Test]
        public void EveryUnitReadsItsOwnFile_AtItsOwnGeometry()
        {
            StandardUnits();
            for (int u = 0; u < Units; u++)
            {
                ushort st = Transfer(u, OpRead, 0, 1, 3, 0x100, Words);
                long b = LbaOf(u, 0, 1, 3);
                Assert.That(st != 0xFFFF && (st & 0x0FF0) == 0 && _mem[0x100] == Pattern(u, b) && _mem[0x100 + Words - 1] == Pattern(u, b),
                    Is.True, $"unit {u}: C/H/S 0/1/3 is block {b} of its own file (status {Convert.ToString(st, 8)})");
            }
            Assert.That(LbaOf(0, 0, 1, 3), Is.Not.EqualTo(LbaOf(1, 0, 1, 3)),
                "the two drive types put C/H/S 0/1/3 in different blocks");
        }

        [Test]
        public void EachUnitHasItsOwnArm()
        {
            StandardUnits();
            ushort st = Step(0, 2, true);
            Assert.That((st & 0x0FF0) == 0 && _card!.GetDiskForTest(0).cylinder == 2 && _card.GetDiskForTest(1).cylinder == 0,
                Is.True, "a seek on unit 0 moves unit 0's arm only");

            st = Transfer(0, OpRead, 0, 0, 0, 0x100, Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "unit 0 at cylinder 2: a read of cylinder 0 is address mismatch (sec 5.5: seek first)");
            DeviceClear();

            st = Transfer(0, OpRead, 2, 4, 5, 0x100, Words);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x100] == Pattern(0, LbaOf(0, 2, 4, 5)), Is.True,
                "unit 0 at cylinder 2: a read of cylinder 2 returns that block");

            st = Transfer(1, OpRead, 0, 2, 11, 0x100, Words);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x100] == Pattern(1, LbaOf(1, 0, 2, 11)), Is.True,
                "unit 1 is still on cylinder 0 and reads there");
        }

        [Test]
        public void AWriteLandsOnItsOwnUnitOnly_AndCompareChecksIt()
        {
            StandardUnits();
            for (int i = 0; i < Words; i++)
            {
                _mem[0x400 + i] = (ushort)(0xA000 + i);
            }
            long b1 = LbaOf(1, 0, 0, 7);
            ushort other = FileWord(0, b1, 0);
            ushort st = Transfer(1, OpWrite, 0, 0, 7, 0x400, Words);
            Assert.That((st & 0x0FF0) == 0 && FileWord(1, b1, 0) == 0xA000 && FileWord(1, b1, Words - 1) == (ushort)(0xA000 + Words - 1),
                Is.True, "a write through unit 1 reaches unit 1's file");
            Assert.That(FileWord(0, b1, 0), Is.EqualTo(other), "the same block on unit 0 is untouched");

            st = Transfer(1, OpCompare, 0, 0, 7, 0x400, Words);
            Assert.That(st & StCompare, Is.Zero, "compare of the written block finds no difference");

            _mem[0x400 + 9] ^= 1;
            st = Transfer(1, OpCompare, 0, 0, 7, 0x400, Words);
            Assert.That(st & StCompare, Is.Not.Zero, "compare after one memory bit changed sets compare error");
            DeviceClear();
        }

        [Test]
        public void SeveralSectorsGoOnToTheNextHead()
        {
            StandardUnits();
            Step(0, 2, true);
            ushort st = Transfer(0, OpRead, 2, 0, 8, 0x1000, 2 * Words);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x1000] == Pattern(0, LbaOf(0, 2, 0, 8)) && _mem[0x1000 + Words] == Pattern(0, LbaOf(0, 2, 1, 0)),
                Is.True, "two sectors from the last sector of a track: the second is head 1, sector 0");

            st = Transfer(0, OpRead, 2, 7, 8, 0x1000, 2 * Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "a transfer that runs off the arm's cylinder ends in address mismatch");
            DeviceClear();
        }

        [Test]
        public void AWordCountThatIsNotWholeSectors()
        {
            StandardUnits();
            Step(0, 2, true);
            for (int i = 0; i < 2 * Words; i++)
            {
                _mem[0x2000 + i] = 0x5555;
            }
            ushort st = Transfer(0, OpRead, 2, 3, 1, 0x2000, 600);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x2000 + 512] == Pattern(0, LbaOf(0, 2, 3, 2)) && _mem[0x2000 + 599] == Pattern(0, LbaOf(0, 2, 3, 2))
                && _mem[0x2000 + 600] == 0x5555,
                Is.True, "600 words: 512 from the first sector, 88 from the second, nothing after");

            st = Transfer(0, OpRead, 2, 3, 1, 0x2000, 100);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x2000] == Pattern(0, LbaOf(0, 2, 3, 1)), Is.True,
                "100 words: they are read (a short count used to move nothing)");
        }

        [Test]
        public void TheLastCylinder()
        {
            StandardUnits();
            WDDisk d = _card!.GetDiskForTest(1);
            Step(1, 5000, true);
            Assert.That(d.cylinder, Is.EqualTo(d.maxCylinders - 1), "a step seek stops on cylinder maxCylinders - 1");

            ushort st = Transfer(1, OpRead, d.maxCylinders, 0, 0, 0x100, Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "cylinder maxCylinders does not exist: address mismatch");
            DeviceClear();
        }

        [Test]
        public void MasterClear_PutsEveryArmOnCylinderZero()
        {
            StandardUnits();
            Step(0, 2, true);
            Step(1, 5000, true);
            Assert.That(_card!.GetDiskForTest(0).cylinder != 0 && _card.GetDiskForTest(1).cylinder != 0, Is.True, "both arms are away from 0");

            _card.Reset();
            Assert.That(_card.GetDiskForTest(0).cylinder == 0 && _card.GetDiskForTest(1).cylinder == 0, Is.True,
                "master clear: both arms on cylinder 0 (sec 3.4.8)");

            ushort st = Transfer(1, OpRead, 0, 0, 0, 0x100, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "after master clear unit 1 reads cylinder 0 without a seek");
        }

        [Test]
        public void WriteFormat_AddressFieldsAndTheBadTrackFlag()
        {
            StandardUnits();
            Rtz(0);
            Step(0, 1, true); // cylinder 1, head 2
            int spt = _card!.GetDiskForTest(0).sectorsPrTrack;
            for (int s = 0; s < spt; s++)
            {
                _mem[0x3000 + 2 * s] = (ushort)(2 | (s == 3 ? FieldBadTrackFlag : 0));
                _mem[0x3000 + 2 * s + 1] = (ushort)((1 << 5) | s);
            }
            ushort st = Transfer(0, OpWriteFormat, 1, 2, 0, 0x3000, (ushort)(2 * spt));
            Assert.That(st & 0x0FF0, Is.Zero, "Write Format of cylinder 1 head 2 ends without error");

            st = Transfer(0, OpRead, 1, 2, 3, 0x100, Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "the sector with the bad track flag: address mismatch (sec 2.3)");
            DeviceClear();

            // The SINTRAN driver's recovery: device clear, read the block address (IOX 506),
            // "register - 1" is the failing sector (nd100x BUGS.md W7). Two sectors from
            // sector 2: sector 2 is found, sector 3 fails.
            st = Transfer(0, OpRead, 1, 2, 2, 0x100, 2 * Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "two sectors over the flagged one: address mismatch");
            DeviceClear();
            Assert.That(Rd(RBlock), Is.EqualTo((ushort)((1 << 5) | 4)),
                "after the mismatch and a device clear the block address is failing sector + 1");

            st = Transfer(0, OpRead, 1, 2, 5, 0x100, 2 * Words);
            Assert.That((st & 0x0FF0) == 0 && Rd(RBlock) == (ushort)((1 << 5) | 7), Is.True,
                "after a good transfer of 2 sectors from sector 5 the block address is sector 7");

            st = Transfer(0, OpRead, 1, 2, 3, 0x100, Words, CwBadTrack);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x100] == Pattern(0, LbaOf(0, 1, 2, 3)), Is.True,
                "with control word bit 15 the flagged sector is read");

            st = Transfer(0, OpRead, 1, 2, 4, 0x100, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "an unflagged sector on the same track reads");

            st = Transfer(0, OpRead, 1, 3, 3, 0x100, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "the same sector on another head was not formatted and reads");

            // Sectors numbered 020 and up: no sector 0 on the track any more.
            for (int s = 0; s < spt; s++)
            {
                _mem[0x3000 + 2 * s] = 2;
                _mem[0x3000 + 2 * s + 1] = (ushort)((1 << 5) | ((s + 16) & 0x1F));
            }
            Transfer(0, OpWriteFormat, 1, 2, 0, 0x3000, (ushort)(2 * spt));
            st = Transfer(0, OpRead, 1, 2, 0, 0x100, Words, CwBadTrack);
            Assert.That(st & StAddrMism, Is.Not.Zero, "a track without the wanted sector address: address mismatch");
            DeviceClear();

            // Natural fields again: the track reads as before.
            for (int s = 0; s < spt; s++)
            {
                _mem[0x3000 + 2 * s] = 2;
                _mem[0x3000 + 2 * s + 1] = (ushort)((1 << 5) | s);
            }
            Transfer(0, OpWriteFormat, 1, 2, 0, 0x3000, (ushort)(2 * spt));
            st = Transfer(0, OpRead, 1, 2, 3, 0x100, Words);
            Assert.That((st & 0x0FF0) == 0 && _card.GetDiskForTest(0).formattedTracks.Count == 0, Is.True,
                "reformatted with natural fields: the track reads and is forgotten");
        }

        [Test]
        public void TestMode_TheLoopOfSection5_4()
        {
            StandardUnits();
            // 13/BLOCK 125252, 14/MEMUP 0, 15/MEMLO 1000, 16/WORDC 1000, 17/CONTR 100254.
            // A 3041 also has bit 13, so 41030 reads 61030.
            Array.Clear(_mem, 0x200, 0x200); // octal 1000-1777
            Wr(WControl, 0x10);              // 020: device clear
            Wr(WBlock, 0xAAAA);              // 125252
            Wr(WMa, 0);
            Wr(WMa, 0x200);                  // 1000
            Wr(WWc, 0x200);                  // 1000
            Wr(WControl, 0x80AC);            // 100254
            ushort st = WaitDone();
            Assert.That(_mem[0x200] == 0x5555 && _mem[0x201] == 0xAAAA && _mem[0x3FE] == 0x5555 && _mem[0x3FF] == 0xAAAA, Is.True,
                "test mode M0: memory 1000-1777 holds 052525, 125252, ... (sec 5.4)");
            Assert.That(st, Is.EqualTo((ushort)0x6218), "test mode M0: status 41030, plus bit 13 on a 3041 (061030)");

            Wr(WControl, 0x10);
            Wr(WBlock, 0xAAAA);
            Wr(WMa, 0);
            Wr(WMa, 0x200);
            Wr(WWc, 0x200);
            Wr(WControl, 0x98AC);            // 114254
            st = WaitDone();
            Assert.That(st, Is.EqualTo((ushort)0x6218), "test mode, control word 114254: status still 41030 (+ bit 13)");

            _mem[0x29C] ^= 0x40;             // octal 1234 ^= 100
            Wr(WControl, 0x10);
            Wr(WBlock, 0xAAAA);
            Wr(WMa, 0);
            Wr(WMa, 0x200);
            Wr(WWc, 0x200);
            Wr(WControl, 0x98AC);
            st = WaitDone();
            Assert.That(st, Is.EqualTo((ushort)0x6618), "one memory word changed: status 43030 (+ bit 13), compare error (063030)");
            DeviceClear();
        }

        [Test]
        public void AUnitWithNoPack_FaultsEveryOperation_AndAPackMountedLaterIsSeen()
        {
            MakeSyntheticUnit(0, 4 * 8 * 9);
            MakeSyntheticUnit(1, 4 * 8 * 9);
            // Unit 1 not forced: a pack mounted on it takes its layout from its size.
            _card = CreateCard(unit1Dt014: false);

            RemoveUnit(1);
            ushort st = Transfer(1, OpRead, 0, 0, 0, 0x100, Words);
            Assert.That((st & StDiskFault) != 0 && (st & StActive) == 0, Is.True,
                "empty unit 1: a read ends with disk fault and the card not active");
            DeviceClear();

            st = Step(1, 3, true);
            Assert.That((st & StDiskFault) != 0 && (st & StOnCylinder) == 0, Is.True,
                "empty unit 1: a seek ends with disk fault, not on cylinder");
            DeviceClear();

            st = Transfer(0, OpRead, 0, 1, 0, 0x100, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "unit 0 is not affected by the empty unit 1");

            MakeSyntheticUnit(1, 2 * 8 * 9);
            _card.Reset();
            st = Transfer(1, OpRead, 0, 1, 1, 0x100, Words);
            Assert.That((st & 0x0FF0) == 0 && _mem[0x100] == Pattern(1, LbaOf(1, 0, 1, 1))
                && _card.GetDiskForTest(1).diskType == NDBusDiscControllerWinchester.DiskTypes.MicroPolis1325,
                Is.True, "a pack mounted on unit 1 later is read, at the geometry of its size");
        }

        /// <summary>
        /// A copy of a real pack on unit 1: read the last sector of three cylinders through the
        /// controller, with the seeks a driver would do, and compare them with the file.
        /// </summary>
        [Test]
        public void ARealPackOnUnit1_ReadsTheSameBytesAsTheFile()
        {
            string? image = Environment.GetEnvironmentVariable("RETROCORE_WINCHESTER_IMAGE");
            if (string.IsNullOrEmpty(image) || !File.Exists(image))
            {
                Assert.Ignore("RETROCORE_WINCHESTER_IMAGE does not name a pack image; the real-pack check needs one.");
            }

            MakeSyntheticUnit(0, 72);
            CopyPackToUnit(1, image!);
            _card = CreateCard(unit1Dt014: false);
            Rd(RStatus);
            Transfer(1, OpRead, 0, 0, 0, 0x100, Words); // sets the geometry from the size
            WDDisk d = _card.GetDiskForTest(1);

            int[] cyls = { 0, d.maxCylinders / 2, d.maxCylinders - 2 };
            int at = 0;
            int compared = 0;
            for (int i = 0; i < cyls.Length; i++)
            {
                if (cyls[i] != at)
                {
                    Step(1, cyls[i] > at ? cyls[i] - at : at - cyls[i], cyls[i] > at);
                    at = cyls[i];
                }
                long b = LbaOf(1, cyls[i], d.headsPrCylinder - 1, d.sectorsPrTrack - 1);
                if ((b + 1) * Block > _units[1].Size)
                {
                    continue;
                }
                ushort st = Transfer(1, OpRead, cyls[i], d.headsPrCylinder - 1, d.sectorsPrTrack - 1, 0x100, Words);
                Assert.That(st & 0x0FF0, Is.Zero, $"real pack on unit 1: cylinder {cyls[i]} reads without error");
                for (int w = 0; w < Words; w++)
                {
                    Assert.That(_mem[0x100 + w], Is.EqualTo(FileWord(1, b, w)), $"real pack on unit 1: cylinder {cyls[i]} word {w} matches the file");
                }
                compared++;
            }
            Assert.That(compared, Is.GreaterThan(0), "real pack on unit 1: at least one cylinder was inside the file");
        }

        // ==== what the C# controller got wrong before the port ================================

        /// <summary>
        /// An error ends the operation LATER, like a good transfer: the SINTRAN driver reads
        /// status right after activating and goes to CNACT ("CONTROLLER NOT ACTIVE AFTER
        /// ACTIVATE") if the busy bit is already clear (WINCHESTER:NPL, WDACT).
        /// </summary>
        [Test]
        public void AnError_IsStillActiveRightAfterActivation_AndEndsLater()
        {
            StandardUnits();
            Activate(0, OpRead, 0, 0, 30, 0x100, Words, 0); // sector 30 is not on a 9-sector track
            ushort st = Rd(RStatus);
            Assert.That(st & StActive, Is.Not.Zero, "address mismatch: still active right after activation");
            st = WaitDone();
            Assert.That((st & StAddrMism) != 0 && (st & StActive) == 0 && (st & StFinished) != 0, Is.True,
                "address mismatch: the operation then ends, finished (bit 3) and not active");

            RemoveUnit(1);
            Activate(1, OpRead, 0, 0, 0, 0x100, Words, 0);
            st = Rd(RStatus);
            Assert.That(st & StActive, Is.Not.Zero, "unattached unit: still active right after activation");
            st = WaitDone();
            Assert.That((st & StDiskFault) != 0 && (st & StActive) == 0, Is.True, "unattached unit: disk fault, then not active");
        }

        /// <summary>
        /// Sec 4.1: BINT11 = status bit 3 (finished) AND status bit 0 (control bit 0, enable
        /// interrupt on device not active). The SINTRAN driver activates with bits 0 and 2
        /// ("+5"). The old error path interrupted on control bit 1 only, inside the IOX.
        /// </summary>
        [Test]
        public void AFailedOperation_InterruptsOnControlBit0_AtCompletion()
        {
            StandardUnits();
            Activate(0, OpRead, 3, 0, 0, 0x100, Words, CwIntNotActive); // arm on 0, block on 3: mismatch
            Assert.That(_card!.InterruptBits, Is.Zero, "no interrupt while the operation is active");
            ushort st = WaitDone();
            Assert.That(st & StAddrMism, Is.Not.Zero, "the operation failed with address mismatch");
            Assert.That(_card.InterruptBits & (1 << 11), Is.Not.Zero, "the failed operation interrupts on level 11 at completion");
            Assert.That(_card.DbgIdent(11), Is.EqualTo((ushort)1), "IDENT PL11 answers ident 1");
        }

        [Test]
        public void AGoodOperation_InterruptsOnlyWhenControlBit0IsSet()
        {
            StandardUnits();
            Transfer(0, OpRead, 0, 0, 0, 0x100, Words, CwIntErrors);
            Assert.That(_card!.InterruptBits, Is.Zero, "control bit 1 alone: a good transfer does not interrupt");

            Transfer(0, OpRead, 0, 0, 0, 0x100, Words, CwIntNotActive);
            Assert.That(_card.InterruptBits & (1 << 11), Is.Not.Zero, "control bit 0: a good transfer interrupts at completion");
        }

        /// <summary>
        /// On cylinder (status bit 14) is the selected drive's line. A unit with no pack is a
        /// drive that is switched off: not on cylinder. It used to be forced on.
        /// </summary>
        [Test]
        public void OnCylinder_ComesFromTheSelectedUnit()
        {
            MakeSyntheticUnit(0, 4 * 8 * 9);
            _card = CreateCard();
            Wr(WControl, Cw(0, 0, 0, 0));
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.Zero, "unit 0 has a pack: on cylinder");
            Wr(WControl, Cw(1, 0, 0, 0));
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Zero, "unit 1 has no pack: not on cylinder");
        }

        /// <summary>
        /// Status bit 12 on the 3041 is the selected drive's Track 000 line, TR00 (ND-11.015.01
        /// sec 7.9/7.11: 74LS244 11F passes TR00 from cable pin Ra5 to DB12). The full real
        /// trace at the end of the controller file, a 3041 with a Micropolis 1325 on unit 0:
        /// 000011 -> 060011 (test mode selects no drive), 100000 -> 070010, 000000 -> 070010,
        /// 177600 (unit 1, no drive) -> 020010.
        /// </summary>
        [Test]
        public void StatusBit12_IsTheSelectedDrivesTrack0Line_RealTrace()
        {
            MakeSyntheticUnit(0, 4 * 8 * 9);
            _card = CreateCard();

            Wr(WControl, Convert.ToUInt16("000011", 8));
            Assert.That(Rd(RStatus), Is.EqualTo(Convert.ToUInt16("060011", 8)), "real 3041: control 000011 reads 060011");
            Wr(WControl, Convert.ToUInt16("100000", 8));
            Assert.That(Rd(RStatus), Is.EqualTo(Convert.ToUInt16("070010", 8)), "real 3041: control 100000 reads 070010");
            Wr(WControl, Convert.ToUInt16("000000", 8));
            Assert.That(Rd(RStatus), Is.EqualTo(Convert.ToUInt16("070010", 8)), "real 3041: control 000000 reads 070010");
            Wr(WControl, Convert.ToUInt16("177600", 8));
            Assert.That(Rd(RStatus), Is.EqualTo(Convert.ToUInt16("020010", 8)), "real 3041: control 177600 reads 020010");
        }

        /// <summary>TR00 follows the heads: 0 away from cylinder 0, 1 again after a return to zero.</summary>
        [Test]
        public void StatusBit12_FollowsTheHeads()
        {
            const ushort StTrack0 = 1 << 12;
            MakeSyntheticUnit(0, 4 * 8 * 9);
            _card = CreateCard();
            Step(0, 5, true);
            Assert.That(Rd(RStatus) & StTrack0, Is.Zero, "heads on cylinder 5: no TR00");
            Rtz(0);
            Assert.That(Rd(RStatus) & StTrack0, Is.Not.Zero, "after a return to zero: TR00");
        }

        /// <summary>
        /// The SINTRAN driver selects the unit and clears with ONE control word (WINCHESTER:NPL
        /// CONT1, "SELECT UNIT, CLEAR DISC UNIT") and then reads status for that unit. Device
        /// clear used to set the selection back to unit 0.
        /// </summary>
        [Test]
        public void DeviceClear_KeepsTheUnitSelection()
        {
            MakeSyntheticUnit(0, 4 * 8 * 9);
            _card = CreateCard();
            Wr(WControl, Cw(1, 0, 0, CwDevClear));
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Zero, "device clear with unit 1 selected: status is unit 1's (no pack)");
            Wr(WControl, Cw(0, 0, 0, CwDevClear));
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.Zero, "device clear with unit 0 selected: status is unit 0's");

            // And an operation after the clear goes to the unit that was selected.
            Activate(1, OpRead, 0, 0, 0, 0x100, Words, 0);
            ushort st = WaitDone();
            Assert.That(st & StDiskFault, Is.Not.Zero, "a read on unit 1 (no pack) after the clear: disk fault");
        }

        /// <summary>
        /// Device clear keeps the block address register (the driver's IERR reads it after the
        /// clear); master clear clears it.
        /// </summary>
        [Test]
        public void DeviceClear_KeepsTheBlockAddress_MasterClearClearsIt()
        {
            StandardUnits();
            Wr(WBlock, 0x1234);
            DeviceClear();
            Assert.That(Rd(RBlock), Is.EqualTo((ushort)0x1234), "device clear leaves the block address register");
            _card!.Reset();
            Assert.That(Rd(RBlock), Is.Zero, "master clear clears the block address register");
        }

        /// <summary>A control word without activation leaves the card ready (sec 4.1, and the
        /// disc-tema trace at the end of the controller file: control word 0 reads 070010).</summary>
        [Test]
        public void DeviceClear_WithoutActivation_LeavesTheCardReadyAndNotActive()
        {
            StandardUnits();
            ushort st;
            Wr(WControl, CwDevClear);
            st = Rd(RStatus);
            Assert.That((st & StActive) == 0 && (st & StFinished) != 0 && (st & StErrors) == 0, Is.True,
                $"device clear: not active, ready, no errors (status {Convert.ToString(st, 8)})");
        }

        /// <summary>
        /// The range check is per field against the selected unit's layout. Head 8 sector 0 on
        /// cylinder 0 of a 1325 is inside the file (it is block 72, cylinder 1 head 0), but no
        /// sector carries head 8: address mismatch. The old check looked at the total position.
        /// </summary>
        [Test]
        public void TheRangeCheck_IsPerField()
        {
            StandardUnits();
            ushort st = Transfer(0, OpRead, 0, 8, 0, 0x100, Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "head 8 on an 8-head drive: address mismatch");
            DeviceClear();
            st = Transfer(0, OpRead, 0, 0, 9, 0x100, Words);
            Assert.That(st & StAddrMism, Is.Not.Zero, "sector 9 on a 9-sector track: address mismatch");
            DeviceClear();
            st = Transfer(1, OpRead, 0, 2, 11, 0x100, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "sector 11 head 2 is inside unit 1's DT014 layout and reads");
        }

        /// <summary>
        /// Write protect covers M1 and M5 and ends the operation with disk fault (the manual
        /// has no write protect bit; bit 5 on a 3041 is the RTZ violation). The file is not
        /// touched and the operation ends - it used to return still active.
        /// </summary>
        [Test]
        public void WriteProtect_CoversWriteAndWriteFormat()
        {
            StandardUnits();
            _units[0].ReadOnly = true;
            for (int i = 0; i < Words; i++)
            {
                _mem[0x400 + i] = 0xBEEF;
            }
            long b = LbaOf(0, 0, 0, 1);
            ushort before = FileWord(0, b, 0);

            ushort st = Transfer(0, OpWrite, 0, 0, 1, 0x400, Words);
            Assert.That((st & StDiskFault) != 0 && (st & StActive) == 0, Is.True, "M1 on a protected unit: disk fault, and the operation ends");
            Assert.That(FileWord(0, b, 0), Is.EqualTo(before), "M1 on a protected unit: the file is untouched");
            DeviceClear();

            for (int s = 0; s < 9; s++)
            {
                _mem[0x3000 + 2 * s] = (ushort)(FieldBadTrackFlag);
                _mem[0x3000 + 2 * s + 1] = (ushort)s;
            }
            st = Transfer(0, OpWriteFormat, 0, 0, 0, 0x3000, 18);
            Assert.That(st & StDiskFault, Is.Not.Zero, "M5 on a protected unit: disk fault");
            Assert.That(_card!.GetDiskForTest(0).formattedTracks.Count, Is.Zero, "M5 on a protected unit: no address fields stored");
            DeviceClear();

            st = Transfer(0, OpRead, 0, 0, 1, 0x100, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "a read of a protected unit is fine");
        }

        /// <summary>A failed DMA memory cycle is status bit 11 (sec 3.5), and nothing is written.</summary>
        [Test]
        public void AFailedDmaCycle_SetsBit11_AndWritesNothing()
        {
            StandardUnits();
            long b = LbaOf(0, 0, 0, 2);
            ushort before = FileWord(0, b, 0);
            ushort st = Transfer(0, OpWrite, 0, 0, 2, 0x10000, Words); // outside the 64K-word memory
            Assert.That((st & StDma) != 0 && (st & StActive) == 0, Is.True, "a write from memory that is not there: bit 11, and the operation ends");
            Assert.That(FileWord(0, b, 0), Is.EqualTo(before), "nothing is written to the disk");
        }

        /// <summary>
        /// The same with the card in a machine: the bus has real memory of 64 K words and the
        /// transfer is to the word after it. Every kind of transfer ends with status bit 11
        /// (sec 3.5, "FIFO over/under-run or dma channel error"); it is not a program error.
        /// </summary>
        /// <param name="op">Read, write or compare.</param>
        [TestCase(OpRead)]
        [TestCase(OpWrite)]
        [TestCase(OpCompare)]
        public void InAMachine_NoMemoryAtTheAddress_IsBit11(int op)
        {
            StandardUnits();
            var memory = new RetroCore.Machines.ND100.ND100Memory(2 * MemWords, RetroCore.CPU.ND100.CpuND100.CpuType.ND110, MachineEnvironment.Test);
            memory.RegisterIODevice(_card!);
            long b = LbaOf(0, 0, 0, 2);
            ushort before = FileWord(0, b, 0);
            ushort st = Transfer(0, op, 0, 0, 2, MemWords, Words);
            Assert.That(st & StDma, Is.Not.Zero, "bit 11");
            Assert.That(st & StActive, Is.Zero, "the operation ended");
            Assert.That(FileWord(0, b, 0), Is.EqualTo(before), "nothing is written to the disk");
        }

        /// <summary>The test mode moves words over the same bus: bit 11 there too.</summary>
        /// <param name="control">The control word of sec 5.4: 100254 (the pattern to memory) or
        /// 114254 (memory read back).</param>
        [TestCase((ushort)0x80AC)]
        [TestCase((ushort)0x98AC)]
        public void InAMachine_TestMode_NoMemoryAtTheAddress_IsBit11(ushort control)
        {
            StandardUnits();
            var memory = new RetroCore.Machines.ND100.ND100Memory(2 * MemWords, RetroCore.CPU.ND100.CpuND100.CpuType.ND110, MachineEnvironment.Test);
            memory.RegisterIODevice(_card!);
            Wr(WControl, 0x10);              // device clear
            Wr(WBlock, 0xAAAA);
            Wr(WMa, 1);                      // memory address 200000 octal: the word after the memory
            Wr(WMa, 0);
            Wr(WWc, 16);
            Wr(WControl, control);
            ushort st = WaitDone();
            Assert.That(st & StDma, Is.Not.Zero, "bit 11");
            Assert.That(st & StActive, Is.Zero, "the operation ended");
        }

        /// <summary>
        /// A write whose word count ends inside a sector fills the rest of the sector with zero
        /// (nd100x BUGS.md W6: the manual does not say what the card writes there).
        /// </summary>
        [Test]
        public void AShortWrite_FillsTheRestOfTheSectorWithZero()
        {
            StandardUnits();
            for (int i = 0; i < 100; i++)
            {
                _mem[0x400 + i] = 0x1111;
            }
            long b = LbaOf(0, 0, 0, 4);
            ushort st = Transfer(0, OpWrite, 0, 0, 4, 0x400, 100);
            Assert.That(st & 0x0FF0, Is.Zero, "a 100-word write ends without error");
            Assert.That(FileWord(0, b, 99), Is.EqualTo((ushort)0x1111), "word 99 is the last memory word");
            Assert.That(FileWord(0, b, 100) == 0 && FileWord(0, b, Words - 1) == 0, Is.True, "words 100-511 of the sector are zero");
            Assert.That(FileWord(0, b + 1, 0), Is.EqualTo(Pattern(0, b + 1)), "the next sector is untouched");
        }

        /// <summary>
        /// M2 moves no data to memory (sec 3.4.3), but the memory address still counts through
        /// the transfer: the SINTRAN driver goes to MEMER unless the address read back is the
        /// start plus the word count (WINCHESTER:NPL, "MAR = OLDMAR + OLDWORDC").
        /// </summary>
        [Test]
        public void ReadParity_MovesNoData_ButCountsTheMemoryAddress()
        {
            StandardUnits();
            _mem[0x500] = 0x7777;
            ushort st = Transfer(0, OpReadParity, 0, 0, 5, 0x500, Words);
            Assert.That(st & 0x0FF0, Is.Zero, "M2 ends without error");
            Assert.That(_mem[0x500], Is.EqualTo((ushort)0x7777), "M2 moves nothing to memory");
            Rd(RStatus); // resets the read flip-flop
            Assert.That(Rd(RMa), Is.EqualTo((ushort)(0x500 + Words)), "the memory address is the start plus the word count");
        }

        /// <summary>M6 is never activated (sec 3.4): a word carrying it leaves the card ready, not busy.</summary>
        [Test]
        public void M6_WithTheActivateBit_LeavesTheCardReady()
        {
            StandardUnits();
            Wr(WControl, Cw(0, OpLoadCtrlBits, 0, CwActive));
            ushort st = Rd(RStatus);
            Assert.That((st & StActive) == 0 && (st & StFinished) != 0, Is.True, "M6: not active, ready");
        }

        [Test]
        public void ASeekTowardsZero_StopsAtCylinderZero()
        {
            StandardUnits();
            Step(0, 3, true);
            ushort st = Step(0, 10, false);
            Assert.That((st & 0x0FF0) == 0 && _card!.GetDiskForTest(0).cylinder == 0, Is.True, "stepping 10 in from cylinder 3 stops on cylinder 0");
        }

        // ==== the drive's time (nd100x 01e295d) ===============================================

        /// <summary>Ticks the card stays active from now on (-1 if it never ends).</summary>
        private int TicksActive()
        {
            for (int t = 0; t < 400000; t++)
            {
                if ((Rd(RStatus) & StActive) == 0)
                {
                    return t;
                }
                _card!.Clock();
            }
            return -1;
        }

        /// <summary>
        /// M4, 3 cylinders out: sec 3.4.5 "completed when the heads are settled over the
        /// correct tracks" - active and NOT on cylinder meanwhile, for the seek time of the
        /// Micropolis curve, and on cylinder after.
        /// </summary>
        [Test]
        public void Seek_IsActiveAndNotOnCylinder_ForTheSeekTime()
        {
            StandardUnits();
            Rtz(0);
            Wr(WWc, 3);
            Wr(WControl, Cw(0, OpSeek, 0, (ushort)(CwActive | CwOut)));
            ushort st = Rd(RStatus);
            Assert.That((st & StActive) != 0 && (st & StOnCylinder) == 0, Is.True,
                "M4: active and not on cylinder straight after the activate");

            int t = TicksActive();
            int want = NDBusDiscControllerWinchester.SeekTicks(_card!.GetDiskForTest(0), 3);
            Assert.That(t, Is.InRange(want - 1, want + 1), "M4 of 3 cylinders takes the seek time of the Micropolis curve");
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.Zero, "M4: on cylinder again once the heads have settled");
        }

        [Test]
        public void ReturnToZero_TakesTheSeekTimeFromWhereTheArmIs()
        {
            StandardUnits();
            Step(0, 3, true);
            int want = NDBusDiscControllerWinchester.SeekTicks(_card!.GetDiskForTest(0), 3);

            Wr(WControl, Cw(0, OpReturnToZero, 0, CwActive));
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Zero, "M7: not on cylinder while moving");
            int t = TicksActive();
            Assert.That(t >= want - 1 && t <= want + 1 && _card.GetDiskForTest(0).cylinder == 0, Is.True,
                $"M7 from cylinder 3 takes the 3-cylinder seek time ({want}, took {t}) and ends on cylinder 0");
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.Zero, "M7: on cylinder again at the end");
        }

        /// <summary>A one-sector read lasts at least one sector time and at most a revolution
        /// plus one sector (the wait for it to come round), not the old flat 10 ticks.</summary>
        [Test]
        public void AOneSectorRead_TakesTheDisksTime()
        {
            StandardUnits();
            Activate(0, OpRead, 0, 0, 4, 0x100, Words, 0);
            int t = TicksActive();
            int sector = NDBusDiscControllerWinchester.SectorTicks(_card!.GetDiskForTest(0));
            Assert.That(t, Is.InRange(sector, NDBusDiscControllerWinchester.TicksPerRevolution + sector),
                "a one-sector read keeps the card active for the disk's time, not 10 ticks");
        }

        /// <summary>
        /// A time longer than QueueIODelay's ushort is not cut short. A 65535-word read from
        /// sector 0 of cylinder 0 asks for 128 sectors; a 1325 cylinder has 72, so it fails on
        /// the 73rd, after 73 sector times (about 69000 ticks, more than 65535).
        /// </summary>
        [Test]
        public void ATimeLongerThan65535Ticks_IsNotCutShort()
        {
            StandardUnits();
            Activate(0, OpRead, 0, 0, 0, 0x100, 0xFFFF, 0);
            int t = TicksActive();
            int sector = NDBusDiscControllerWinchester.SectorTicks(_card!.GetDiskForTest(0));
            Assert.That(Rd(RStatus) & StAddrMism, Is.Not.Zero, "the read runs off the cylinder: address mismatch");
            Assert.That(t, Is.InRange(73 * sector, NDBusDiscControllerWinchester.TicksPerRevolution + 73 * sector + 1),
                "the mismatch comes after 73 sector times, past 65535 ticks");
            Assert.That(t, Is.GreaterThan(65535), "longer than one QueueIODelay");
        }

        /// <summary>
        /// The wait for the first sector is the wait for the FIRST sector: two sectors from sector 4,
        /// with sector 0 just at the head, take 4 sector times to come round and 2 to read. (The
        /// block address register already points past the transfer when the time is worked out.)
        /// </summary>
        [Test]
        public void ATwoSectorRead_WaitsForItsFirstSector()
        {
            StandardUnits();
            Activate(0, OpRead, 0, 0, 4, 0x100, 2 * Words, 0);
            int sector = NDBusDiscControllerWinchester.SectorTicks(_card!.GetDiskForTest(0));
            Assert.That(TicksActive(), Is.InRange(6 * sector - 1, 6 * sector + 1));
        }

        // ==== a device clear in the middle of an operation (sec 3.4 bit 4) =====================
        // "Clears the drive & controller": the operation is over at the clear, so its end must not
        // be seen later, when the program is doing something else.

        /// <summary>The operation given after the clear lasts its own time, not the old one's.</summary>
        [Test]
        public void DeviceClear_TheClearedOperationDoesNotEndTheNextOne()
        {
            StandardUnits();
            Activate(0, OpRead, 0, 0, 1, 0x100, Words, 0);
            Clock(10);
            DeviceClear();
            Wr(WWc, 3);
            Wr(WControl, Cw(0, OpSeek, 0, (ushort)(CwActive | CwOut)));
            int want = NDBusDiscControllerWinchester.SeekTicks(_card!.GetDiskForTest(0), 3);
            Assert.That(TicksActive(), Is.InRange(want - 1, want + 1), "the seek after the clear takes the seek time");
        }

        /// <summary>
        /// The end of an operation sets the upper/lower flip-flop (sec 3.2). The end of a cleared one
        /// must not: it came between the two halves of a memory address.
        /// </summary>
        [Test]
        public void DeviceClear_TheClearedOperationDoesNotDisturbTheMemoryAddress()
        {
            StandardUnits();
            Activate(0, OpRead, 0, 0, 1, 0x100, Words, 0);
            Clock(10);
            DeviceClear();
            Wr(WMa, 0x0002);
            Clock(3 * NDBusDiscControllerWinchester.TicksPerRevolution);
            Wr(WMa, 0x1234);
            Rd(RStatus);
            Assert.That(Rd(RMa), Is.EqualTo((ushort)0x1234), "lower half");
            Assert.That(Rd(RMa), Is.EqualTo((ushort)0x0002), "upper half");
        }

        /// <summary>
        /// The clear does not stop heads that are moving: they arrive when their time is up, and the
        /// drive is not on cylinder before that.
        /// </summary>
        [Test]
        public void DeviceClear_HeadsOnTheirWayStillArrive()
        {
            StandardUnits();
            int seek = StartSeekAndClearIt();
            Assert.That(Rd(RStatus) & (StActive | StOnCylinder), Is.Zero, "cleared: not active, heads still moving");
            Clock(seek - 100 - 2);
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Zero, "still moving just before the seek time");
            Clock(4);
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.Zero, "there after the seek time");
        }

        /// <summary>A read given while the heads still move cannot end before they are there.</summary>
        [Test]
        public void DeviceClear_AReadAfterAClearedSeek_WaitsForTheHeads()
        {
            StandardUnits();
            int seek = StartSeekAndClearIt();
            Activate(0, OpRead, 3, 0, 0, 0x100, Words, 0);
            int sector = NDBusDiscControllerWinchester.SectorTicks(_card!.GetDiskForTest(0));
            Assert.That(TicksActive(), Is.GreaterThanOrEqualTo(seek - 100 + sector));
            Assert.That(_mem[0x100], Is.EqualTo(Pattern(0, LbaOf(0, 3, 0, 0))), "and reads the new cylinder");
        }

        /// <summary>
        /// Master clear puts the heads on cylinder 0 (sec 3.4.8), and nothing of the seek before it
        /// is left: a new seek is not on cylinder until its own time is up.
        /// </summary>
        [Test]
        public void MasterClear_NothingOfTheOldSeekIsLeft()
        {
            StandardUnits();
            Wr(WWc, 3);
            Wr(WControl, Cw(0, OpSeek, 0, (ushort)(CwActive | CwOut)));
            Clock(100);
            _card!.Reset();
            Assert.That(Rd(RStatus) & StOnCylinder, Is.Not.Zero, "master clear: on cylinder 0");
            Wr(WWc, 3);
            Wr(WControl, Cw(0, OpSeek, 0, (ushort)(CwActive | CwOut)));
            int want = NDBusDiscControllerWinchester.SeekTicks(_card.GetDiskForTest(0), 3);
            Clock(want - 2);
            Assert.That(Rd(RStatus) & (StActive | StOnCylinder), Is.EqualTo(StActive), "the new seek is still going");
            Clock(4);
            Assert.That(Rd(RStatus) & (StActive | StOnCylinder), Is.EqualTo(StOnCylinder), "and ends in its own time");
        }

        private void Clock(int ticks)
        {
            for (int t = 0; t < ticks; t++) _card!.Clock();
        }

        /// <summary>Starts a seek 3 cylinders out and clears it 100 ticks later; gives the seek time.</summary>
        private int StartSeekAndClearIt()
        {
            Wr(WWc, 3);
            Wr(WControl, Cw(0, OpSeek, 0, (ushort)(CwActive | CwOut)));
            Clock(100);
            DeviceClear();
            return NDBusDiscControllerWinchester.SeekTicks(_card!.GetDiskForTest(0), 3);
        }

        [Test]
        public void TheLayoutIsChosenFromTheImageSize()
        {
            long dt074 = 1022L * 8 * 9 * 1024;
            Assert.That(NDBusDiscControllerWinchester.DiskTypeForSize(dt074 - dt074 * 12 / 1000),
                Is.EqualTo(NDBusDiscControllerWinchester.DiskTypes.MicroPolis1325), "a 74 MB image 1.2% short of its layout is a 1325");
            Assert.That(NDBusDiscControllerWinchester.DiskTypeForSize(830L * 6 * 9 * 1024),
                Is.EqualTo(NDBusDiscControllerWinchester.DiskTypes.MicroPolis1304), "a 45 MB image is a 1304");
            Assert.That(NDBusDiscControllerWinchester.DiskTypeForSize(384L * 3 * 12 * 1024),
                Is.EqualTo(NDBusDiscControllerWinchester.DiskTypes.DT014), "a 14 MB image is DISC-14MB");
            Assert.That(NDBusDiscControllerWinchester.DiskTypeForSize(100 * 1024),
                Is.EqualTo(NDBusDiscControllerWinchester.DiskTypes.MicroPolis1325), "a file smaller than every layout gets the 1325");
        }
    }
}
