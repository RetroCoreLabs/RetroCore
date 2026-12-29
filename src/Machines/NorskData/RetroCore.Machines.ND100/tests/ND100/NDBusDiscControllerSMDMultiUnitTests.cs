//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
//

using System;
using System.IO;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// The SMD controller with more than one disk unit, driven the way the SINTRAN driver drives
    /// it: one register write at a time, against four units that each have their own backing
    /// file. The same checks exist for nd100x in its <c>tests/test_smd_units.c</c>; this is the
    /// C# port, so the two emulators are held to the same behaviour.
    /// </summary>
    /// <remarks>
    /// <para>Why: on 2026-10-29 an <c>@ENTER-DIRECTORY</c> of a pack on unit 1 never came back in
    /// RetroCore while the same pack on unit 0 worked, and SINTRAN with several SMD units had
    /// never been checked in either emulator.</para>
    /// <para>Every backing file is a temporary file, never an image in the repository. When
    /// <c>RETROCORE_SINTRAN_IMAGE</c> names a pack, units 1 and 3 get a COPY of it so the checks
    /// also run on real SINTRAN pages; without it they run on small synthetic files.</para>
    /// </remarks>
    [TestFixture]
    public class NDBusDiscControllerSMDMultiUnitTests
    {
        private const int Units = 4;
        private const int Block = 1024;
        private const int MemWords = 65536;

        // Register offsets from the card's base (ND-11.020.01 sec 2).
        private const int RMar = 0;
        private const int WMar = 1;
        private const int RSeek = 2;
        private const int WBlock = 3;
        private const int RStatus = 4;
        private const int WControl = 5;
        private const int WWc = 7;

        private const ushort CwActive = 0x0004;
        private const ushort CwDeviceClear = 0x0010;
        private const ushort CwMultiplex = 0x8000;

        private const ushort StActive = 1 << 2;
        private const ushort StHwError = 1 << 4;
        private const ushort StHwError2 = 1 << 7;
        private const ushort StNotReady = 1 << 13;
        private const ushort StOnCylinder = 1 << 14;

        private const int OpRead = 0;
        private const int OpWrite = 1;
        private const int OpInitiateSeek = 4;
        private const int OpSeekCompleteSearch = 6;

        private sealed class UnitFile
        {
            public FileStream? Stream;
            public string? Path;
            public long Size;
        }

        private readonly UnitFile[] _units = new UnitFile[Units];
        private readonly ushort[] _mem = new ushort[MemWords];
        private NDBusDiscControllerSMD? _card;

        /// <summary>
        /// The longest single operation the drive model can take: a full-stroke seek, a whole
        /// revolution of waiting, and a few tracks of transfer. Every wait in this file uses it,
        /// so none of them depends on the model's exact figures (nd100x test_smd_units.c
        /// OP_LIMIT; the drive got its real timing in nd100x 145149a).
        /// </summary>
        private static readonly int OpLimit = NDBusDiscControllerSMD.SeekFullStrokeTicks + 8 * NDBusDiscControllerSMD.TicksPerRevolution;

        /// <summary>The longest a Seek Complete Search can take: its 500 ms window and a seek.</summary>
        private static readonly int SearchLimit = NDBusDiscControllerSMD.SMD_TIMEOUT_TICKS + OpLimit;

        [SetUp]
        public void SetUp()
        {
            for (int u = 0; u < Units; u++)
            {
                _units[u] = new UnitFile();
            }
            Array.Clear(_mem, 0, _mem.Length);
        }

        [TearDown]
        public void TearDown()
        {
            CloseUnits();
        }

        // ---- the four units' backing files --------------------------------------------------

        private void CloseUnits()
        {
            for (int u = 0; u < Units; u++)
            {
                RemoveUnit(u);
            }
        }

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
        }

        /// <summary>
        /// A synthetic pack: <paramref name="blocks"/> blocks where every word is
        /// <c>(unit &lt;&lt; 12) | block</c>, so a word read through the wrong unit or from the wrong
        /// block shows it.
        /// </summary>
        private void MakeSyntheticUnit(int unit, int blocks)
        {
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
            string path = System.IO.Path.GetTempFileName();
            File.Copy(image, path, true);
            var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            _units[unit].Stream = fs;
            _units[unit].Path = path;
            _units[unit].Size = fs.Length;
        }

        /// <summary>Reads blocks straight from a unit's file, bypassing the controller.</summary>
        private byte[] FileRead(int unit, long blockAddress, int blocks)
        {
            byte[] out_ = new byte[blocks * Block];
            FileStream? fs = _units[unit].Stream;
            if (fs == null)
            {
                return out_;
            }
            fs.Position = blockAddress * Block;
            int total = 0;
            while (total < out_.Length)
            {
                int n = fs.Read(out_, total, out_.Length - total);
                if (n <= 0)
                {
                    break;
                }
                total += n;
            }
            return out_;
        }

        // ---- the card, wired to the files and to a real memory array ----------------------

        private NDBusDiscControllerSMD CreateCard()
        {
            var card = new NDBusDiscControllerSMD(ControllerType.SMD_15MHZ_CONTR, 0);
            card.IsMountedCallback = (cid, unit) => unit >= 0 && unit < Units && _units[unit].Stream != null;
            card.DeviceInfoCallback = (cid, unit) =>
            {
                if (unit < 0 || unit >= Units || _units[unit].Stream == null)
                {
                    return null!;
                }
                return new DeviceInfo { FilePath = _units[unit].Path ?? "", Size = _units[unit].Size, IsReadOnly = false };
            };
            card.BlockReadCallback = (cid, unit, position, count) =>
            {
                FileStream? fs = (unit >= 0 && unit < Units) ? _units[unit].Stream : null;
                if (fs == null)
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
                if (fs == null)
                {
                    throw new IOException("no pack on unit " + unit);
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
            card.OnReadWordByVirtualAddress += (uint address, out int data) =>
            {
                data = address < MemWords ? _mem[address] : -1;
            };
            return card;
        }

        private void Wr(int reg, ushort v) => _card!.Write(reg, v);
        private ushort Rd(int reg) => _card!.Read(reg);

        private static ushort ControlWord(int unit, int op, ushort more)
            => (ushort)(((unit & 7) << 7) | ((op & 0xF) << 11) | more);

        /// <summary>
        /// Lets the card's queued completion run, as the CPU's instruction loop would. Returns the
        /// number of clocks it took for ACTIVE to drop, or -1.
        /// </summary>
        private int RunUntilNotActive(int limit)
        {
            for (int t = 0; t < limit; t++)
            {
                if ((Rd(RStatus) & StActive) == 0)
                {
                    return t;
                }
                _card!.Clock();
            }
            return -1;
        }

        private void DeviceClear()
        {
            Wr(WControl, CwDeviceClear);
            Rd(RStatus);
        }

        /// <summary>Selects a unit (a control word without GO) and reads the status for it.</summary>
        private ushort StatusOfUnit(int unit)
        {
            Wr(WControl, ControlWord(unit, 0, 0));
            return Rd(RStatus);
        }

        /// <summary>
        /// The driver's seek: Initiate Seek to a cylinder, then Seek Complete Search. Returns the
        /// status after the search ended, or 0xFFFF if the controller never went not-active.
        /// </summary>
        private ushort SeekUnit(int unit, int cylinder)
        {
            Wr(WControl, ControlWord(unit, 0, 0));
            Wr(WBlock, 0);
            Wr(WControl, ControlWord(unit, 0, CwMultiplex));
            Wr(WBlock, (ushort)cylinder);
            Wr(WControl, ControlWord(unit, OpInitiateSeek, CwActive));
            if (RunUntilNotActive(OpLimit) < 0)
            {
                return 0xFFFF;
            }
            Wr(WControl, ControlWord(unit, OpSeekCompleteSearch, CwActive));
            if (RunUntilNotActive(SearchLimit) < 0)
            {
                return 0xFFFF;
            }
            return Rd(RStatus);
        }

        /// <summary>
        /// One transfer of <paramref name="words"/> words between memory address <paramref name="mem"/>
        /// and the block at (cylinder, head, sector) on <paramref name="unit"/>. Returns the status
        /// after it ended, or 0xFFFF if the controller never went not-active.
        /// </summary>
        private ushort Transfer(int unit, int op, int cylinder, int head, int sector, uint mem, uint words)
        {
            Wr(WControl, ControlWord(unit, 0, 0));
            Rd(RStatus);
            Wr(WMar, (ushort)(mem >> 16));
            Wr(WMar, (ushort)mem);
            Wr(WBlock, (ushort)((head << 8) | sector));
            Wr(WControl, ControlWord(unit, 0, CwMultiplex));
            Wr(WBlock, (ushort)cylinder);
            Wr(WControl, ControlWord(unit, 0, 0));
            Wr(WWc, (ushort)(words >> 16));
            Wr(WWc, (ushort)words);
            Wr(WControl, ControlWord(unit, op, CwActive));
            if (RunUntilNotActive(OpLimit) < 0)
            {
                return 0xFFFF;
            }
            return Rd(RStatus);
        }

        /// <summary>
        /// The block number the card computes for a CHS on a unit, from that unit's own geometry,
        /// so a check can read the file at the same place the card did.
        /// </summary>
        private long LbaOf(int unit, int cylinder, int head, int sector)
        {
            SMDDisk d = _card!.GetDiskForTest(unit);
            return ((long)cylinder * d.headsPrCylinder + head) * d.sectorsPrTrack + sector;
        }

        private bool MemEqualsFile(int unit, long blockAddress, uint mem, int blocks)
        {
            byte[] buf = FileRead(unit, blockAddress, blocks);
            for (int i = 0; i < blocks * Block / 2; i++)
            {
                ushort w = (ushort)((buf[2 * i] << 8) | buf[2 * i + 1]);
                if (_mem[mem + i] != w)
                {
                    return false;
                }
            }
            return true;
        }

        private static int FirstPresent(bool[] present, int skip)
        {
            for (int u = 0; u < Units; u++)
            {
                if (present[u] && u != skip)
                {
                    return u;
                }
            }
            return -1;
        }

        private static int LastPresent(bool[] present, int skip)
        {
            for (int u = Units - 1; u >= 0; u--)
            {
                if (present[u] && u != skip)
                {
                    return u;
                }
            }
            return -1;
        }

        private static int FirstEmpty(bool[] present)
        {
            for (int u = 0; u < Units; u++)
            {
                if (!present[u])
                {
                    return u;
                }
            }
            return -1;
        }

        /// <summary>
        /// ECC control: one write, and the long bit (nd100x 809719d). ND-11.020.01 sec 2.8: only
        /// the word count is "loaded by two successive instructions"; the MAR/WC flip-flop does
        /// not toggle on the ECC control register. One write loads it, and a word count loaded
        /// around it still takes its two halves in order. Then a long read (BIGFUNC item 11: word
        /// count 1004B, ECC control bit 2): 512 data words, then 4 more (56-bit ECC and the
        /// end-of-record byte of eight ones), and data error, status bit 9.
        /// </summary>
        private void CheckEccControlAndLongRead(bool[] present)
        {
            int u = FirstPresent(present, -1);
            Assert.That(u, Is.GreaterThanOrEqualTo(0), "a unit with a pack");

            Rd(RStatus);
            Wr(WControl, ControlWord(u, 0, CwMultiplex));
            Wr(WWc, 4);                                   // ECC control: long
            Assert.That(_card!.GetEccControlForTest(), Is.EqualTo(4), "one write loads the whole ECC control register");
            Wr(WControl, ControlWord(u, 0, 0));
            Wr(WWc, 0);
            Wr(WWc, 0x200);                               // 01000
            Wr(WControl, ControlWord(u, 0, CwMultiplex));
            Assert.That(Rd(RMar), Is.EqualTo(0x200), "an ECC control load does not move the word count flip-flop (low half)");
            Assert.That(Rd(RMar), Is.EqualTo(0), "an ECC control load does not move the word count flip-flop (high half)");

            for (int i = 0; i < 520; i++)
            {
                _mem[0x400 + i] = 0xA72E;                 // 0123456
            }
            ushort st = Transfer(u, OpRead, 0, 0, 2, 0x400, 516);  // 01004
            Assert.That(st != 0xFFFF && (st & (1 << 9)) != 0, Is.True, "a long read ends with data error (status bit 9)");
            Assert.That(MemEqualsFile(u, LbaOf(u, 0, 0, 2), 0x400, 1), Is.True, "a long read delivers the sector's 512 data words first");
            Assert.That(_mem[0x400 + 515] & 0xFF, Is.EqualTo(0xFF), "the last of the 4 extra words ends with the end-of-record byte 377");
            Assert.That(_mem[0x400 + 516], Is.EqualTo(0xA72E), "a long read of 1004B words writes no more than that");
            DeviceClear();

            // With the long bit cleared, the same read is an ordinary one again.
            Wr(WControl, ControlWord(u, 0, CwMultiplex));
            Wr(WWc, 0);
            st = Transfer(u, OpRead, 0, 0, 2, 0x400, Block / 2);
            Assert.That(st != 0xFFFF && (st & (1 << 9)) == 0, Is.True, "an ordinary read has no data error");
        }

        // ---- the fixtures: synthetic always, real-pack copies when a pack is named ----------

        private void SyntheticFixture(out bool[] present)
        {
            present = new[] { true, true, false, true };
            // SyntheticBlocks covers cylinders 0-11 of the card's 75 MB geometry (5 heads x 18
            // sectors = 90 blocks a cylinder; the card picks that type whatever the file size).
            // The seek checks read at cylinders 5, 7 and 11. With 64 blocks those reads ran past
            // the end of the file, the read failed (it showed only as not ready, b13), and the
            // block compare passed only because both sides were zero.
            MakeSyntheticUnit(0, SyntheticBlocks);
            MakeSyntheticUnit(1, SyntheticBlocks);
            MakeSyntheticUnit(3, SyntheticBlocks);
            _card = CreateCard();
            DeviceClear();
        }

        private const int SyntheticBlocks = 12 * 90;

        private void RealPackFixture(out bool[] present)
        {
            string? image = Environment.GetEnvironmentVariable("RETROCORE_SINTRAN_IMAGE");
            if (string.IsNullOrEmpty(image) || !File.Exists(image))
            {
                Assert.Ignore("RETROCORE_SINTRAN_IMAGE does not name a pack image; the real-pack checks need one.");
            }
            present = new[] { true, true, false, true };
            MakeSyntheticUnit(0, 64);
            CopyPackToUnit(1, image!);
            CopyPackToUnit(3, image!);
            _card = CreateCard();
            DeviceClear();
        }

        // ---- the checks ------------------------------------------------------------------------

        private void CheckStatusPerUnit(bool[] present)
        {
            for (int u = 0; u < Units; u++)
            {
                ushort st = StatusOfUnit(u);
                if (present[u])
                {
                    Assert.That(st & StNotReady, Is.EqualTo(0), $"unit {u}: READY with a pack");
                    Assert.That(st & StOnCylinder, Is.Not.EqualTo(0), $"unit {u}: ON CYLINDER with a pack");
                }
                else
                {
                    Assert.That(st & StNotReady, Is.Not.EqualTo(0), $"unit {u}: NOT READY without a pack");
                }
            }
        }

        private void CheckReadFromEachUnit(bool[] present)
        {
            for (int u = 0; u < Units; u++)
            {
                if (!present[u])
                {
                    continue;
                }
                uint mem = 0x1000u + (uint)u * 0x800u;
                for (int i = 0; i < Block; i++)
                {
                    _mem[mem + i] = 0xEEEE;
                }
                ushort st = Transfer(u, OpRead, 0, 0, 0, mem, Block);
                Assert.That(st, Is.Not.EqualTo(0xFFFF), $"unit {u}: the read of block 0 ends");
                Assert.That(st & StHwError, Is.EqualTo(0), $"unit {u}: the read of block 0 ends without error");
                Assert.That(MemEqualsFile(u, 0, mem, 2), Is.True, $"unit {u}: the two blocks in memory are unit {u}'s block 0-1");
            }
        }

        private void CheckSeekOnTwoUnits(bool[] present)
        {
            int first = FirstPresent(present, -1);
            int second = FirstPresent(present, first);
            Assert.That(first >= 0 && second >= 0, Is.True, "two units with packs");

            const int cyl1 = 5, cyl2 = 7;
            ushort st1 = SeekUnit(first, cyl1);
            Assert.That(st1 != 0xFFFF && (st1 & StHwError) == 0, Is.True, "seek on the first unit completes");
            ushort seekc = Rd(RSeek);
            Assert.That(seekc & (1 << first), Is.Not.EqualTo(0), "seek condition: first unit's bit is set");

            ushort st2 = SeekUnit(second, cyl2);
            Assert.That(st2 != 0xFFFF && (st2 & StHwError) == 0, Is.True, "seek on the second unit completes");
            // The search is "independent of the unit select code" and the first unit's pulse "will
            // appear once per revolution" until a transfer consumes it (ND-11.020.01 sec 2.3, M6), so
            // this search may have ended on the FIRST unit's pulse while the second unit's heads are
            // still moving. The driver reads the seek condition to see which unit it was; here we
            // wait for the second unit's own pulse, which must arrive within its seek time.
            for (int t = 0; t < OpLimit; t++)
            {
                if ((Rd(RSeek) & (1 << second)) != 0)
                {
                    break;
                }
                _card!.Clock();
            }
            seekc = Rd(RSeek);
            Assert.That(seekc & (1 << second), Is.Not.EqualTo(0), "seek condition: second unit's bit is set");
            Assert.That(seekc & (1 << first), Is.Not.EqualTo(0), "seek condition: the first unit's bit survives the second unit's seek");
            Assert.That((seekc >> 8) & 7, Is.EqualTo(second), "seek condition bits 8-10 name the unit selected");

            // A transfer on the first unit consumes its seek; the second unit's stays.
            const uint mem = 0x4000;
            ushort st = Transfer(first, OpRead, cyl1, 0, 0, mem, Block / 2);
            Assert.That(st != 0xFFFF && (st & StHwError) == 0, Is.True, "read on the first unit after its seek");
            Assert.That(MemEqualsFile(first, LbaOf(first, cyl1, 0, 0), mem, 1), Is.True, "the block read on the first unit is the block at its cylinder");
            Assert.That(_mem[mem], Is.EqualTo((ushort)((first << 12) | (LbaOf(first, cyl1, 0, 0) & 0xFFF))), "the block's own pattern word arrived, not zeros");
            seekc = Rd(RSeek);
            Assert.That(seekc & (1 << first), Is.EqualTo(0), "the first unit's seek-complete bit is consumed by its transfer");
            Assert.That(seekc & (1 << second), Is.Not.EqualTo(0), "the second unit's seek-complete bit remains after the first unit's transfer");

            st = Transfer(second, OpRead, cyl2, 1, 3, mem, Block / 2);
            Assert.That(st != 0xFFFF && (st & StHwError) == 0, Is.True, "read on the second unit after its seek");
            Assert.That(MemEqualsFile(second, LbaOf(second, cyl2, 1, 3), mem, 1), Is.True, "the block read on the second unit is the block at its cylinder/head/sector");
        }

        /// <summary>
        /// The SINTRAN driver's seek, exactly as BSEEK and WSEEK issue it (IP-P2-DISK-START.NPL
        /// 055413-055526): Initiate Seek (M4, no interrupt); WSEEK's poll of the status register until
        /// the controller is not busy and finished (at most 101 polls); the control word 030005 |
        /// unit&lt;&lt;7 (M6 seek complete search, active, interrupt enable); a wait for the level-11
        /// interrupt; a read of the seek condition. ND-11.020.01 on M4: "as soon as this function is
        /// accepted by the disk, the operation will be completed", so the poll ends long before the
        /// drive has moved its heads, and M6 is what waits for the unit's seek-complete pulse.
        /// </summary>
        private void CheckDriverSeekSequence(bool[] present)
        {
            int u = LastPresent(present, -1);
            Assert.That(u, Is.GreaterThanOrEqualTo(0), "a unit with a pack");
            const int cyl = 11;

            Wr(WControl, ControlWord(u, 0, 0));
            Wr(WBlock, 0);
            Wr(WControl, ControlWord(u, 0, CwMultiplex));
            Wr(WBlock, (ushort)cyl);
            Wr(WControl, ControlWord(u, OpInitiateSeek, CwActive));
            // WSEEK: poll the status register until the controller is not busy (bit 2 clear) and
            // finished (bit 3 set); the driver gives up after 101 polls. One clock per poll, as
            // the CPU's instruction loop would.
            int polls;
            ushort stPoll = 0;
            for (polls = 0; polls < 101; polls++)
            {
                stPoll = Rd(RStatus);
                if ((stPoll & StActive) == 0 && (stPoll & (1 << 3)) != 0)
                {
                    break;
                }
                _card!.Clock();
            }
            Assert.That(polls, Is.LessThan(101), "WSEEK: the controller finishes M4 within the driver's 101 polls");
            Assert.That(stPoll & StHwError, Is.EqualTo(0), "WSEEK: no error after M4");
            Wr(WControl, ControlWord(u, OpSeekCompleteSearch, (ushort)(CwActive | 0x0001)));
            ushort st = Rd(RStatus);
            Assert.That(st & (1 << 5), Is.EqualTo(0), "the M6 after the WSEEK poll is not an illegal load");

            int clocks = RunUntilNotActive(SearchLimit);
            Assert.That(clocks, Is.GreaterThanOrEqualTo(0), "the seek complete search ends");
            Assert.That(_card!.InterruptBits, Is.Not.EqualTo(0), "the search's end raises the interrupt the driver waits for (ID11)");
            ushort seekc = Rd(RSeek);
            Assert.That(seekc & (1 << u), Is.Not.EqualTo(0), $"seek condition: unit {u}'s bit is set after its seek");
            st = Rd(RStatus);
            Assert.That(st & StOnCylinder, Is.Not.EqualTo(0), $"unit {u} is on cylinder after the seek");
            Assert.That(st & (1 << 6), Is.EqualTo(0), "no timeout");

            // and the transfer the driver then does at that cylinder
            const uint mem = 0x5000;
            st = Transfer(u, OpRead, cyl, 0, 2, mem, Block / 2);
            Assert.That(st != 0xFFFF && (st & StHwError) == 0, Is.True, "the read after the driver's seek");
            Assert.That(MemEqualsFile(u, LbaOf(u, cyl, 0, 2), mem, 1), Is.True, "the read returns the block at the sought cylinder");
            Assert.That(_mem[mem], Is.EqualTo((ushort)((u << 12) | (LbaOf(u, cyl, 0, 2) & 0xFFF))), "the block's own pattern word arrived, not zeros");
            Wr(WControl, ControlWord(u, 0, 0)); // interrupt enable off
        }

        /// <summary>
        /// M6 with no seek outstanding on any unit has no pulse to find: the controller stays active for
        /// its search window and then reports the timeout (status b6), as DISC-TEMA section 6 requires.
        /// </summary>
        private void CheckSeekCompleteSearchWithoutSeekTimesOut(bool[] present)
        {
            int u = FirstPresent(present, -1);
            Wr(WControl, ControlWord(u, OpSeekCompleteSearch, CwActive));
            ushort st = Rd(RStatus);
            Assert.That(st & StActive, Is.Not.EqualTo(0), "the search is active while it looks for a pulse");
            int clocks = RunUntilNotActive(SearchLimit);
            Assert.That(clocks, Is.GreaterThan(100), "the search runs its window before giving up");
            st = Rd(RStatus);
            Assert.That(st & (1 << 6), Is.Not.EqualTo(0), "a search with no seek outstanding ends in timeout (b6)");
            DeviceClear();
        }

        /// <summary>
        /// SINTRAN's first operation on a pack it is asked to enter, replayed IOX for IOX from the
        /// nd100x SMD debug log of <c>@ENTER-DIRECTORY PACK-TWO,DISC-75MB-1,1</c> (2026-10-29): a Read
        /// Parity Transfer (M2) of one page at cylinder 1465B (821), surface 0, sector 0 on unit 1,
        /// with the ECC control loaded and interrupt enabled, then the status polled until the
        /// controller is done. The driver then waits for the level-11 interrupt. The real controller
        /// answers this probe at once; a controller that raises no interrupt here leaves ENTER-DIRECTORY
        /// hanging forever, which is exactly what RetroCore did.
        /// </summary>
        private void CheckEnterDirectoryProbeOnUnit1(bool[] present)
        {
            const int u = 1;
            Assert.That(present[u], Is.True, "unit 1 has a pack");
            const int OpReadParity = 2;
            const int RBlock = 6;

            Wr(WControl, ControlWord(u, 0, 0));                 // 000200: unit select, reset CWR
            Rd(RStatus);
            Wr(WControl, ControlWord(u, 0, 0));
            Rd(RStatus);
            Rd(RSeek);
            Wr(WControl, ControlWord(u, 0, CwMultiplex));       // 100200
            Rd(RStatus);                                         // read ECC pattern (CWR15=1)
            Wr(WControl, ControlWord(u, OpReadParity, 0));      // 010340
            Rd(RStatus);
            Wr(WBlock, 0);                                       // block address I: surface 0, sector 0
            Wr(WControl, ControlWord(u, OpReadParity, CwMultiplex)); // 110340
            Wr(WBlock, 0x0335);                                  // block address II: cylinder 1465B
            Wr(WControl, ControlWord(u, OpReadParity, CwMultiplex)); // 110340
            Wr(WWc, 0x0009);                                     // ECC control (CWR15=1): 11B
            Wr(WControl, ControlWord(u, OpReadParity, 0));      // 010340
            Wr(WMar, 3);                                         // core address 3:62000 = 662000B
            Wr(WMar, 0x6400);
            Wr(WWc, 0);                                          // word count 0:2000 = 1024 words
            Wr(WWc, 0x0400);
            Wr(WControl, ControlWord(u, OpReadParity, (ushort)(CwActive | 0x0001))); // 010345: GO
            ushort st = Rd(RStatus);
            Assert.That(st & (1 << 5), Is.EqualTo(0), "no illegal load during the probe's setup");
            Assert.That(st & StHwError, Is.EqualTo(0), "the probe at cylinder 821 is a legal address on a 75 MB pack");

            int clocks = RunUntilNotActive(OpLimit);
            Assert.That(clocks, Is.GreaterThanOrEqualTo(0), "the read parity transfer ends");
            Assert.That(_card!.InterruptBits, Is.Not.EqualTo(0), "the probe's end raises the interrupt the driver waits for");
            st = Rd(RStatus);
            Assert.That(st & StHwError, Is.EqualTo(0), "the probe ends without error");
            Assert.That(st & (1 << 3), Is.Not.EqualTo(0), "status b3: controller finished with a device operation");
            Assert.That(Rd(RBlock) & 0xFFFF, Is.EqualTo(0), "block address I reads back");
            Wr(WControl, ControlWord(u, OpReadParity, 0));      // 010200: interrupt enable off
        }

        private void CheckWriteLandsOnOneUnit(bool[] present)
        {
            int target = LastPresent(present, -1);
            int other = LastPresent(present, target);
            Assert.That(target >= 0 && other >= 0, Is.True, "two units with packs");

            const int cyl = 3, head = 1, sector = 2;
            long lbaT = LbaOf(target, cyl, head, sector);
            long lbaO = LbaOf(other, cyl, head, sector);
            byte[] beforeT = FileRead(target, lbaT, 1);
            byte[] beforeO = FileRead(other, lbaO, 1);

            const uint mem = 0x6000;
            for (int i = 0; i < Block / 2; i++)
            {
                _mem[mem + i] = (ushort)(0xA500 | (i & 0xFF));
            }
            ushort st = Transfer(target, OpWrite, cyl, head, sector, mem, Block / 2);
            Assert.That(st != 0xFFFF && (st & StHwError) == 0, Is.True, $"unit {target}: write transfer ends without error");

            byte[] after = FileRead(target, lbaT, 1);
            bool isPattern = true;
            for (int i = 0; i < Block / 2; i++)
            {
                ushort w = (ushort)((after[2 * i] << 8) | after[2 * i + 1]);
                if (w != (ushort)(0xA500 | (i & 0xFF)))
                {
                    isPattern = false;
                    break;
                }
            }
            Assert.That(isPattern, Is.True, $"unit {target}: its file holds the written block");
            Assert.That(after, Is.Not.EqualTo(beforeT), $"unit {target}: the block changed");

            byte[] afterO = FileRead(other, lbaO, 1);
            Assert.That(afterO, Is.EqualTo(beforeO), $"unit {target}: the same block on unit {other} is untouched");

            for (int i = 0; i < Block / 2; i++)
            {
                _mem[0x7000 + i] = 0;
            }
            st = Transfer(target, OpRead, cyl, head, sector, 0x7000, Block / 2);
            Assert.That(st != 0xFFFF && (st & StHwError) == 0, Is.True, "read-back of the written block");
            for (int i = 0; i < Block / 2; i++)
            {
                Assert.That(_mem[0x7000 + i], Is.EqualTo(_mem[mem + i]), $"read-back word {i}");
            }
        }

        private void CheckHeadOutOfRangeIsAnAddressError(bool[] present)
        {
            int u = FirstPresent(present, -1);
            SMDDisk d = _card!.GetDiskForTest(u);
            int badHead = d.headsPrCylinder; // one past the last head, well below the cylinder count
            ushort st = Transfer(u, OpRead, 0, badHead, 0, 0x100, Block / 2);
            Assert.That(st, Is.Not.EqualTo(0xFFFF), "a GO with a head past the last one ends");
            Assert.That(st & StHwError, Is.Not.EqualTo(0), "a head past the last one is an address error, not a silent read of another block");
            Assert.That(st & StActive, Is.EqualTo(0), "the controller is not left active");
            DeviceClear();
        }

        private void CheckGoAgainstEmptyUnit(bool[] present)
        {
            int u = FirstEmpty(present);
            Assert.That(u, Is.GreaterThanOrEqualTo(0), "an empty unit");
            ushort st = Transfer(u, OpRead, 0, 0, 0, 0x100, Block / 2);
            Assert.That(st, Is.Not.EqualTo(0xFFFF), $"unit {u} (no pack): the GO ends");
            Assert.That(st & StHwError2, Is.Not.EqualTo(0), $"unit {u} (no pack): hardware error (b7)");
            Assert.That(st & StNotReady, Is.Not.EqualTo(0), $"unit {u} (no pack): not ready (b13)");
            Assert.That(st & StActive, Is.EqualTo(0), $"unit {u} (no pack): the controller is not left active");
            DeviceClear();
        }

        private void CheckLateMount(bool[] present)
        {
            int u = FirstEmpty(present);
            Assert.That(u, Is.GreaterThanOrEqualTo(0), "an empty unit");
            ushort st = StatusOfUnit(u);
            Assert.That(st & StNotReady, Is.Not.EqualTo(0), "empty unit reads NOT READY before the mount");

            MakeSyntheticUnit(u, 8);
            st = StatusOfUnit(u);
            Assert.That(st & StNotReady, Is.EqualTo(0), $"unit {u}: READY after a pack is mounted on it");
            for (int i = 0; i < Block / 2; i++)
            {
                _mem[0x100 + i] = 0;
            }
            st = Transfer(u, OpRead, 0, 0, 1, 0x100, Block / 2);
            Assert.That(st != 0xFFFF && (st & StHwError) == 0, Is.True, $"unit {u}: a read after the late mount ends without error");
            Assert.That(MemEqualsFile(u, 1, 0x100, 1), Is.True, $"unit {u}: a read after the late mount returns its block 1");

            RemoveUnit(u);
            st = StatusOfUnit(u);
            Assert.That(st & StNotReady, Is.Not.EqualTo(0), $"unit {u}: NOT READY again after the pack is removed");
        }

        // ---- synthetic packs on units 0, 1 and 3; unit 2 empty ---------------------------------

        [Test]
        public void Synthetic_StatusPerUnit()
        {
            SyntheticFixture(out bool[] present);
            CheckStatusPerUnit(present);
        }

        [Test]
        public void Synthetic_ReadFromEachUnitReturnsThatUnitsBytes()
        {
            SyntheticFixture(out bool[] present);
            CheckReadFromEachUnit(present);
        }

        [Test]
        public void Synthetic_SeekOnTwoUnitsKeepsBothSeekCompleteBits()
        {
            SyntheticFixture(out bool[] present);
            CheckSeekOnTwoUnits(present);
        }

        [Test]
        public void Synthetic_DriverSeekSequence_M4ThenM6WithInterrupt()
        {
            SyntheticFixture(out bool[] present);
            CheckDriverSeekSequence(present);
        }

        // The probe reads at cylinder 821, which only a full-size pack has; the synthetic units are
        // SyntheticBlocks (12 cylinders) long, so this case runs on the real-pack copy only.
        [Test]
        public void RealPack_EnterDirectoryProbeOnUnit1()
        {
            RealPackFixture(out bool[] present);
            CheckEnterDirectoryProbeOnUnit1(present);
        }

        [Test]
        public void Synthetic_SeekCompleteSearchWithoutSeekTimesOut()
        {
            SyntheticFixture(out bool[] present);
            CheckSeekCompleteSearchWithoutSeekTimesOut(present);
        }

        [Test]
        public void RealPack_DriverSeekSequence_M4ThenM6WithInterrupt()
        {
            RealPackFixture(out bool[] present);
            CheckDriverSeekSequence(present);
        }

        [Test]
        public void Synthetic_WriteThroughOneUnitLandsOnThatUnitOnly()
        {
            SyntheticFixture(out bool[] present);
            CheckWriteLandsOnOneUnit(present);
        }

        [Test]
        public void Synthetic_HeadPastTheLastOneIsAnAddressError()
        {
            SyntheticFixture(out bool[] present);
            CheckHeadOutOfRangeIsAnAddressError(present);
        }

        [Test]
        public void Synthetic_GoAgainstEmptyUnitIsAHardwareErrorThatEnds()
        {
            SyntheticFixture(out bool[] present);
            CheckGoAgainstEmptyUnit(present);
        }

        [Test]
        public void Synthetic_PackMountedAfterFirstLookIsSeen()
        {
            SyntheticFixture(out bool[] present);
            CheckLateMount(present);
        }

        [Test]
        public void Synthetic_EccControlIsOneWrite_AndALongReadEndsWithDataError()
        {
            SyntheticFixture(out bool[] present);
            CheckEccControlAndLongRead(present);
        }

        // ---- copies of a real pack on units 1 and 3 --------------------------------------------

        [Test]
        public void RealPack_StatusPerUnit()
        {
            RealPackFixture(out bool[] present);
            CheckStatusPerUnit(present);
        }

        [Test]
        public void RealPack_ReadFromEachUnitReturnsThatUnitsBytes()
        {
            RealPackFixture(out bool[] present);
            CheckReadFromEachUnit(present);
        }

        [Test]
        public void RealPack_SeekOnTwoUnitsKeepsBothSeekCompleteBits()
        {
            RealPackFixture(out bool[] present);
            CheckSeekOnTwoUnits(present);
        }

        [Test]
        public void RealPack_WriteThroughOneUnitLandsOnThatUnitOnly()
        {
            RealPackFixture(out bool[] present);
            CheckWriteLandsOnOneUnit(present);
        }

        [Test]
        public void RealPack_GoAgainstEmptyUnitIsAHardwareErrorThatEnds()
        {
            RealPackFixture(out bool[] present);
            CheckGoAgainstEmptyUnit(present);
        }

        [Test]
        public void RealPack_PackMountedAfterFirstLookIsSeen()
        {
            RealPackFixture(out bool[] present);
            CheckLateMount(present);
        }

        [Test]
        public void RealPack_EccControlIsOneWrite_AndALongReadEndsWithDataError()
        {
            RealPackFixture(out bool[] present);
            CheckEccControlAndLongRead(present);
        }
    }
}
