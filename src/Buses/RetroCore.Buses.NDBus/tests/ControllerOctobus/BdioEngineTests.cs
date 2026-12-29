//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Deterministic "test-program mode" transfer tests for <see cref="BdioEngine"/>:
    /// build a BDIO record in an MPM window, back the disk side with an in-memory
    /// image via the standard block delegates, service the request, and assert the
    /// bytes moved and the DSSTS completion was written. No octobus, no CPU.
    /// </summary>
    [TestFixture]
    public class BdioEngineTests
    {
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x10000;      // 64 KB = 32 pages
        private const int Page = BdioEngine.PageBytes; // 2048

        private const uint RecordBase = MpmStart + 0x200;      // record area
        private const uint MemOffset = 0x4000;                 // window-relative memory target
        private const uint MemByte = MpmStart + MemOffset;     // absolute target

        private RAM _ram = null!;
        private MpmWindow _mpm = null!;
        private byte[] _disk = null!;
        private BdioEngine _engine = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            _ram = new RAM(MpmStart, MpmSize, "bdio-test-mpm");
            _mpm = new MpmWindow();
            _mpm.Attach(_ram, MpmStart, MpmSize);

            // 8-page disk image with a per-byte pattern so any misplacement shows.
            _disk = new byte[8 * Page];
            for (int i = 0; i < _disk.Length; i++)
                _disk[i] = (byte)(i * 7 + 3);

            BlockReadDelegate read = (id, dev, pos, count) =>
            {
                byte[] b = new byte[count];
                Array.Copy(_disk, pos, b, 0, count);
                return b;
            };
            BlockWriteDelegate write = (id, dev, pos, data) =>
                Array.Copy(data, 0, _disk, pos, data.Length);

            _engine = new BdioEngine(_mpm, "SCSI", 0, read, write);
        }

        // ---- record builders ----

        private void PutWord(int wordIndex, ushort value)
            => _mpm.TryWriteWord(RecordBase + (uint)(wordIndex * 2), value);

        private void PutDouble(int wordIndex, uint value)
        {
            PutWord(wordIndex, (ushort)(value >> 16));       // high word first
            PutWord(wordIndex + 1, (ushort)(value & 0xFFFF));
        }

        private ushort GetWord(int wordIndex)
            => _mpm.ReadWord(RecordBase + (uint)(wordIndex * 2));

        private void BuildRecord(ushort function, uint diskPage, uint memWindowOffset, uint pages)
        {
            for (int i = 0; i < BdioRecord.MinWords; i++)
                PutWord(i, 0);
            PutDouble(BdioRecord.WordDsSts, 0xFFFFFFFF);                    // DSSTS = -1,-1 (not complete)
            PutWord(BdioRecord.WordDsCmd, function);
            PutDouble(BdioRecord.WordDsTbl, diskPage);                      // media page index
            PutDouble(BdioRecord.WordDmyAd, 0x80000000u | memWindowOffset); // DMYAD, bit 31 + window-rel byte
            PutDouble(BdioRecord.WordDnrPg, pages);
        }

        private byte MpmByteAt(uint windowOffset) => _ram.Read(MpmStart + windowOffset);

        private void AssertCompletionOk()
        {
            Assert.That(GetWord(BdioRecord.WordDsSts), Is.EqualTo(0), "DSSTS high word = 0");
            Assert.That(GetWord(BdioRecord.WordDsSts + 1), Is.EqualTo(0), "DSSTS low word = 0 (OK)");
        }

        // ---- tests ----

        [Test]
        public void Read_Copies_One_Disk_Page_Into_Mpm_And_Completes()
        {
            BuildRecord(0x76, diskPage: 2, memWindowOffset: MemOffset, pages: 1);

            BdioResult r = _engine.Service(RecordBase);

            Assert.That(r, Is.EqualTo(BdioResult.Ok));
            for (int k = 0; k < Page; k++)
                Assert.That(MpmByteAt(MemOffset + (uint)k), Is.EqualTo(_disk[2 * Page + k]),
                    $"MPM byte {k} must equal disk page-2 byte {k}");
            AssertCompletionOk();
        }

        [Test]
        public void Read_Multi_Page_Copies_Full_Length()
        {
            BuildRecord(0x76, diskPage: 1, memWindowOffset: MemOffset, pages: 3);

            BdioResult r = _engine.Service(RecordBase);

            Assert.That(r, Is.EqualTo(BdioResult.Ok));
            for (int k = 0; k < 3 * Page; k++)
                Assert.That(MpmByteAt(MemOffset + (uint)k), Is.EqualTo(_disk[1 * Page + k]));
        }

        [Test]
        public void Write_Copies_Mpm_Page_To_Disk_And_Completes()
        {
            // Seed the MPM memory buffer with a distinct pattern.
            for (int k = 0; k < Page; k++)
                _ram.Write(MemByte + (uint)k, (byte)(200 - (k & 0x7F)));

            BuildRecord(0x77, diskPage: 5, memWindowOffset: MemOffset, pages: 1);

            BdioResult r = _engine.Service(RecordBase);

            Assert.That(r, Is.EqualTo(BdioResult.Ok));
            for (int k = 0; k < Page; k++)
                Assert.That(_disk[5 * Page + k], Is.EqualTo((byte)(200 - (k & 0x7F))),
                    $"disk page-5 byte {k} must equal the MPM pattern");
            AssertCompletionOk();
        }

        [Test]
        public void Read_Then_Write_Round_Trips_Bytes()
        {
            // Read disk page 4 into MPM, then write it back to disk page 6; page 6 must match page 4.
            BuildRecord(0x76, diskPage: 4, memWindowOffset: MemOffset, pages: 1);
            Assert.That(_engine.Service(RecordBase), Is.EqualTo(BdioResult.Ok));

            BuildRecord(0x77, diskPage: 6, memWindowOffset: MemOffset, pages: 1);
            Assert.That(_engine.Service(RecordBase), Is.EqualTo(BdioResult.Ok));

            for (int k = 0; k < Page; k++)
                Assert.That(_disk[6 * Page + k], Is.EqualTo(_disk[4 * Page + k]));
        }

        [Test]
        public void Out_Of_Window_Memory_Is_Rejected_Without_Completion()
        {
            // Target near the very end of the window so one page overruns it.
            uint nearEnd = MpmSize - 100;
            BuildRecord(0x76, diskPage: 0, memWindowOffset: nearEnd, pages: 1);

            BdioResult r = _engine.Service(RecordBase);

            Assert.That(r, Is.EqualTo(BdioResult.MemoryOutOfWindow));
            Assert.That(GetWord(BdioRecord.WordDsSts), Is.EqualTo(0xFFFF), "DSSTS stays -1 (no completion)");
        }

        [Test]
        public void Zero_Page_Count_Is_Rejected()
        {
            BuildRecord(0x76, diskPage: 0, memWindowOffset: MemOffset, pages: 0);
            Assert.That(_engine.Service(RecordBase), Is.EqualTo(BdioResult.MemoryOutOfWindow));
        }

        [Test]
        public void Compare_Function_Is_Unsupported_In_S3()
        {
            BuildRecord(0x8B, diskPage: 0, memWindowOffset: MemOffset, pages: 1);

            BdioResult r = _engine.Service(RecordBase);

            Assert.That(r, Is.EqualTo(BdioResult.UnsupportedFunction));
            Assert.That(GetWord(BdioRecord.WordDsSts), Is.EqualTo(0xFFFF), "no completion for an unserviced function");
        }

        [Test]
        public void Disk_Failure_Returns_DiskError_Without_Completion()
        {
            BlockReadDelegate throwing = (id, dev, pos, count)
                => throw new InvalidOperationException("simulated media failure");
            var engine = new BdioEngine(_mpm, "SCSI", 0, throwing, (id, dev, pos, data) => { });

            BuildRecord(0x76, diskPage: 0, memWindowOffset: MemOffset, pages: 1);

            Assert.That(engine.Service(RecordBase), Is.EqualTo(BdioResult.DiskError));
            Assert.That(GetWord(BdioRecord.WordDsSts), Is.EqualTo(0xFFFF));
        }

        [Test]
        public void Not_Configured_Window_Returns_NotConfigured()
        {
            var engine = new BdioEngine(new MpmWindow(), "SCSI", 0,
                (id, dev, pos, count) => new byte[count], (id, dev, pos, data) => { });
            Assert.That(engine.Service(RecordBase), Is.EqualTo(BdioResult.NotConfigured));
        }
    }
}
