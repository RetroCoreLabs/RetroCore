//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Test-program-mode end-to-end for the SCSI DIOC: a kick-1 doorbell drives
    /// the BDIO engine over the shared MPM window and, on success, the DIOC sends
    /// the completion kick back to the ND-100 (station 1). No CPU, no SINTRAN.
    /// </summary>
    /// <remarks>
    /// The only piece SINTRAN mode supplies that this test stands in for is the
    /// NUCLEUS record-base discovery (SetPendingBdioRecord here); everything else -
    /// the transfer, the DSSTS completion, and the completion kick - is the real
    /// path.
    /// </remarks>
    [TestFixture]
    public class OctobusScsiDiocBdioE2ETests
    {
        private const ushort C = 0x8000;
        private const ushort K = 0x0040;

        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x10000;
        private const int Page = BdioEngine.PageBytes;
        private const uint RecordBase = MpmStart + 0x200;
        private const uint MemOffset = 0x4000;
        private const byte Dioc = OctobusScsiDiocStation.DefaultStationNumber; // 11
        private const byte Host = 1;

        private RAM _ram = null!;
        private OctobusFabric _fabric = null!;
        private OctobusScsiDiocStation _dioc = null!;
        private RecordingStation _host = null!;
        private byte[] _disk = null!;

        /// <summary>Records frames the fabric delivers to it (stands in for the ND-100).</summary>
        private sealed class RecordingStation : OctobusStationBase
        {
            public readonly List<ushort> Frames = new List<ushort>();

            public RecordingStation(byte number) : base(number, OctobusStationType.ND120_CPU) { }

            public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
            {
                Frames.Add(frame);
                return null;
            }
        }

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            _ram = new RAM(MpmStart, MpmSize, "dioc-e2e-mpm");
            _disk = new byte[8 * Page];
            for (int i = 0; i < _disk.Length; i++)
                _disk[i] = (byte)(i * 5 + 1);

            BlockReadDelegate read = (id, dev, pos, count) =>
            {
                byte[] b = new byte[count];
                Array.Copy(_disk, pos, b, 0, count);
                return b;
            };
            BlockWriteDelegate write = (id, dev, pos, data) =>
                Array.Copy(data, 0, _disk, pos, data.Length);

            _fabric = new OctobusFabric();
            _host = new RecordingStation(Host);
            _dioc = new OctobusScsiDiocStation();
            _host.AttachFabric(_fabric);
            _dioc.AttachFabric(_fabric);
            _fabric.RegisterStation(_host);
            _fabric.RegisterStation(_dioc);

            _dioc.AttachSharedMemory(_ram, MpmStart, MpmSize);
            _dioc.AttachBackingStore("SCSI", 0, read, write);
        }

        private void PutWord(int wordIndex, ushort value)
            => _dioc.Mpm.TryWriteWord(RecordBase + (uint)(wordIndex * 2), value);

        private void PutDouble(int wordIndex, uint value)
        {
            PutWord(wordIndex, (ushort)(value >> 16));
            PutWord(wordIndex + 1, (ushort)(value & 0xFFFF));
        }

        private void BuildReadRecord(uint diskPage, uint pages)
        {
            for (int i = 0; i < BdioRecord.MinWords; i++)
                PutWord(i, 0);
            PutDouble(BdioRecord.WordDsSts, 0xFFFFFFFF);
            PutWord(BdioRecord.WordDsCmd, 0x76); // read
            PutDouble(BdioRecord.WordDsTbl, diskPage);
            PutDouble(BdioRecord.WordDmyAd, 0x80000000u | MemOffset);
            PutDouble(BdioRecord.WordDnrPg, pages);
        }

        private static ushort KickFrame(byte dest, int kick)
            => (ushort)(C | ((dest & 0x3F) << 8) | K | (kick & 0x3F));

        [Test]
        public void Kick1_Reads_Page_Writes_Completion_And_Kicks_Host_Back()
        {
            BuildReadRecord(diskPage: 3, pages: 1);
            _dioc.SetPendingBdioRecord(RecordBase);

            BdioResult observed = (BdioResult)(-1);
            _dioc.BdioServiced += r => observed = r;

            // ND-100 (station 1) rings the doorbell: kick 1 to the DIOC.
            _fabric.SendFrame(Host, KickFrame(Dioc, 1));

            Assert.That(observed, Is.EqualTo(BdioResult.Ok), "engine serviced the request");

            // Transfer landed in MPM.
            for (int k = 0; k < Page; k++)
                Assert.That(_ram.Read(MpmStart + MemOffset + (uint)k), Is.EqualTo(_disk[3 * Page + k]));

            // DSSTS completion = (0,0).
            Assert.That(_dioc.Mpm.ReadWord(RecordBase + (uint)(BdioRecord.WordDsSts * 2)), Is.EqualTo(0));
            Assert.That(_dioc.Mpm.ReadWord(RecordBase + (uint)((BdioRecord.WordDsSts + 1) * 2)), Is.EqualTo(0));

            // Completion kick 1 arrived at the host, sourced from the DIOC station.
            Assert.That(_host.Frames.Count, Is.EqualTo(1), "exactly one completion kick");
            ushort f = _host.Frames[0];
            Assert.That((f & (ushort)OctobusFrameBits.K_Kick), Is.Not.EqualTo(0), "K bit set");
            Assert.That(f & 0x3F, Is.EqualTo(1), "kick number 1");
            Assert.That((f >> 8) & 0x3F, Is.EqualTo(Dioc), "sourced from the DIOC (fabric dest->source rewrite)");
        }

        [Test]
        public void Kick1_With_No_Pending_Record_Emits_Nothing()
        {
            // No SetPendingBdioRecord: SINTRAN-mode NUCLEUS discovery is S2/OPEN.
            _fabric.SendFrame(Host, KickFrame(Dioc, 1));
            Assert.That(_host.Frames.Count, Is.EqualTo(0), "no unsolicited frame without a pending request");
        }

        [Test]
        public void Doorbell_Is_One_Shot()
        {
            BuildReadRecord(diskPage: 2, pages: 1);
            _dioc.SetPendingBdioRecord(RecordBase);

            _fabric.SendFrame(Host, KickFrame(Dioc, 1)); // serviced
            _fabric.SendFrame(Host, KickFrame(Dioc, 1)); // pending cleared -> no-op

            Assert.That(_host.Frames.Count, Is.EqualTo(1), "second kick has no pending record, emits nothing");
        }
    }
}
