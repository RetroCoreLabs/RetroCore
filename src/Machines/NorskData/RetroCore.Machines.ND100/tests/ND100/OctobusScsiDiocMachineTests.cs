//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine; // MachineEnvironment
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Machine-level wiring test for <see cref="ND100Machine.AttachScsiDioc"/>: a
    /// SCSI DIOC on a real ND100Machine octobus card, backed by a disk image
    /// mounted through the machine's MachineStorageManager, services a BDIO read
    /// via the shared 5MPM window. Proves the AttachScsiDioc + storage wiring end
    /// to end without needing SINTRAN.
    /// </summary>
    [TestFixture]
    public class OctobusScsiDiocMachineTests
    {
        private const int Page = BdioEngine.PageBytes;
        private const uint MpmStart = ND100Machine.ND5000_DEFAULT_MPM_START; // 0x420000
        private const uint RecordBase = MpmStart + 0x200;
        private const uint MemOffset = 0x4000;

        private ND100Machine _machine = null!;
        private NDBusOctobus _octobus = null!;
        private ScsiDiocAttachment _dioc = null!;
        private byte[] _disk = null!;

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);

            _machine = new ND100Machine(MachineEnvironment.Test);
            _octobus = (NDBusOctobus)_machine.CreateAndRegisterDevice("ND5000", 0);

            _dioc = _machine.AttachScsiDioc(_octobus);

            // 8-page image mounted through the machine storage manager.
            _disk = new byte[8 * Page];
            for (int i = 0; i < _disk.Length; i++)
                _disk[i] = (byte)(i * 3 + 9);
            bool mounted = _machine.StorageManager.MountFromData(
                _dioc.ControllerId, _dioc.Unit, "dioc-test.img", _disk, readOnly: false);
            Assert.That(mounted, Is.True, "disk image mounted for the DIOC");
        }

        [TearDown]
        public void TearDown()
        {
            _machine?.DetachAllNd5000Cpus();
        }

        private void PutWord(int wordIndex, ushort value)
            => _dioc.Station.Mpm.TryWriteWord(RecordBase + (uint)(wordIndex * 2), value);

        private void PutDouble(int wordIndex, uint value)
        {
            PutWord(wordIndex, (ushort)(value >> 16));
            PutWord(wordIndex + 1, (ushort)(value & 0xFFFF));
        }

        [Test]
        public void Dioc_Is_Registered_On_The_Card_Fabric()
        {
            Assert.That(_octobus.Fabric.HasStation(OctobusScsiDiocStation.DefaultStationNumber), Is.True);
        }

        [Test]
        public void Bdio_Read_Pulls_A_Disk_Page_Through_The_Storage_Manager_Into_Mpm()
        {
            // Build a read record: disk page 3 -> MPM at MemOffset, 1 page.
            for (int i = 0; i < BdioRecord.MinWords; i++)
                PutWord(i, 0);
            PutDouble(BdioRecord.WordDsSts, 0xFFFFFFFF);
            PutWord(BdioRecord.WordDsCmd, 0x76);
            PutDouble(BdioRecord.WordDsTbl, 3);
            PutDouble(BdioRecord.WordDmyAd, 0x80000000u | MemOffset);
            PutDouble(BdioRecord.WordDnrPg, 1);

            BdioResult observed = (BdioResult)(-1);
            _dioc.Station.BdioServiced += r => observed = r;
            _dioc.Station.SetPendingBdioRecord(RecordBase);

            // Ring the doorbell from the ND-100 (station 1): kick 1 to the DIOC.
            ushort kick = (ushort)(0x8000
                | (OctobusScsiDiocStation.DefaultStationNumber << 8)
                | 0x40 | 1);
            _octobus.Fabric.SendFrame(1, kick);

            Assert.That(observed, Is.EqualTo(BdioResult.Ok));

            // Byte-exact check against the mounted image via the window DMA helper.
            byte[] got = new byte[Page];
            _dioc.Station.Mpm.ReadBytes(MpmStart + MemOffset, got);
            for (int k = 0; k < Page; k++)
                Assert.That(got[k], Is.EqualTo(_disk[3 * Page + k]), $"MPM byte {k} == disk page-3 byte {k}");

            Assert.That(_dioc.Station.Mpm.ReadWord(RecordBase + (uint)(BdioRecord.WordDsSts * 2)), Is.EqualTo(0));
            Assert.That(_dioc.Station.Mpm.ReadWord(RecordBase + (uint)((BdioRecord.WordDsSts + 1) * 2)), Is.EqualTo(0));
        }
    }
}
