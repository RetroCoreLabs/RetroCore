//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using NUnit.Framework;
using Buffer = RetroCore.Buses.SCSI.Buffer;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Per-command coverage for legacy <see cref="SCSIHDDMicropolis"/>.
    /// Vendor-specific behaviour (UNIT ATTENTION after reset, RESERVE
    /// accept, SEEK validation, INIT DRIVE PARAMS dispatch) is the focus.
    /// What REQUEST SENSE sends is in <see cref="SenseVerifyReassignTests"/>.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
#pragma warning disable CS0618
    public class SCSIHDDMicropolisTests
    {
        private SCSIBus _bus = null!;
        private SCSIHDDMicropolis _dev = null!;
        private InMemoryBackend _backend = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _dev = new SCSIHDDMicropolis(_bus, 0, 0, SCSIHDDMicropolis.MicropolisType.MICORPOL_1375_ND);
            _dev.ControllerId = "scsi0";
            _dev.DeviceUnit = 0;
            // ND drive image size: 129312 sectors * 1024 bytes
            _backend = new InMemoryBackend(64 * 1024);
            _backend.WireTo(_dev);
            _dev.DeviceStart();
        }

        // ----------------------------------------------------------
        // Variant identity / INQUIRY
        // ----------------------------------------------------------

        [Test]
        public void Inquiry_ND_VariantSetsNDMICROPVendor()
        {
            _backend.Mounted = true;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));

            Buffer cmd = CmdBuf();
            // Vendor at bytes 8-15 = "NDMICROP"
            Assert.That((char)cmd[8], Is.EqualTo('N'));
            Assert.That((char)cmd[9], Is.EqualTo('D'));
            Assert.That((char)cmd[10], Is.EqualTo('M'));
            // Product at bytes 16-19 = "1375"
            Assert.That((char)cmd[16], Is.EqualTo('1'));
            Assert.That((char)cmd[17], Is.EqualTo('3'));
            Assert.That((char)cmd[18], Is.EqualTo('7'));
            Assert.That((char)cmd[19], Is.EqualTo('5'));
        }

        [Test]
        public void Inquiry_Standard1375VariantUsesMICROPOL()
        {
            SCSIBus bus = new();
            SCSIHDDMicropolis std = new(bus, 0, 0, SCSIHDDMicropolis.MicropolisType.MICORPOL_1375);
            std.ControllerId = "scsi0";
            std.DeviceUnit = 0;
            _backend.WireTo(std);
            std.DeviceStart();

            Buffer cmd = TestHelpers.CmdBuf(std);
            cmd[0] = 0x12; cmd[4] = 56;
            std.scsi_command();
            Assert.That(TestHelpers.LastStatus(std), Is.EqualTo(SCSIStatus.SS_GOOD));
            Assert.That((char)cmd[8], Is.EqualTo('M'));
            Assert.That((char)cmd[9], Is.EqualTo('I'));
            Assert.That((char)cmd[10], Is.EqualTo('C'));
        }

        [Test]
        public void Inquiry_1355VariantHasSun2Geometry()
        {
            SCSIBus bus = new();
            SCSIHDDMicropolis sun2 = new(bus, 0, 0, SCSIHDDMicropolis.MicropolisType.MICORPOL_1355);
            // Geometry inspected via READ CAPACITY
            sun2.ControllerId = "scsi0";
            sun2.DeviceUnit = 0;
            _backend.WireTo(sun2);
            sun2.DeviceStart();

            Buffer cmd = TestHelpers.CmdBuf(sun2);
            cmd[0] = 0x25;
            sun2.scsi_command();
            Assert.That(TestHelpers.LastStatus(sun2), Is.EqualTo(SCSIStatus.SS_GOOD));

            uint blocks = (uint)((cmd[0] << 24) | (cmd[1] << 16) | (cmd[2] << 8) | cmd[3]);
            // 1018 * 8 * 34 - 1 = 276,895
            Assert.That(blocks, Is.EqualTo((uint)(1018 * 8 * 34 - 1)));
        }

        // ----------------------------------------------------------
        // Reset behaviour — UNIT ATTENTION
        // ----------------------------------------------------------

        [Test]
        public void DeviceReset_PlantsUnitAttentionInSenseBuffer()
        {
            // DeviceReset is called in the ctor (and from the SetUp via
            // SCSIHDDMicropolis ctor). We inspect the sense buffer directly.
            _backend.Mounted = true;
            Buffer sense = SenseBuf();
            Assert.That(sense[2] & 0x0F, Is.EqualTo((byte)SCSI_SK.SK_UNIT_ATTENTION));
            // ASC 0x29
            Assert.That(sense[12], Is.EqualTo((byte)0x29));
        }

        // ----------------------------------------------------------
        // Vendor command dispatch
        // ----------------------------------------------------------

        [Test]
        public void Reserve6_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x16, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void Seek6_InRange_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x0B, 0, 0, 5, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void Seek6_BeyondCapacity_ReturnsConditionMet()
        {
            _backend.Mounted = true;
            // SEEK to LBA 0x1F_FFFF — well beyond the 129311 last LBA
            SendCommand(0x0B, 0x1F, 0xFF, 0xFF, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_CONDITION_MET));
        }

        [Test]
        public void InitDriveParams_0x0C_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x0C, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        /// <summary>
        /// The command after INIT DRIVE PARAMS must reach the drive: its bytes are not parameters.
        /// </summary>
        [Test]
        public void InitDriveParams_TheNextCommandIsTaken()
        {
            _backend.Mounted = true;
            TestInitiator initiator = new TestInitiator(_bus);
            Assert.That(initiator.Command(0, new byte[] { 0x0C, 0, 0, 0, 0, 0 }, new byte[8]), Is.EqualTo(SCSIStatus.SS_GOOD));
            Assert.That(initiator.Command(0, new byte[] { 0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), Is.EqualTo(SCSIStatus.SS_GOOD));
            Assert.That(initiator.DataIn, Is.EqualTo(new byte[] { 0x00, 0x01, 0xF9, 0x1F, 0x00, 0x00, 0x04, 0x00 }));
        }

        [Test]
        public void ReadBuffer_0x3C_ReturnsCheckCondition()
        {
            // SC_READ_BUFFER explicitly unsupported (scsi_unknown_command)
            _backend.Mounted = true;
            SendCommand(0x3C, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_CHECK_CONDITION));
        }

        [Test]
        public void RequestSense_NoMedia_ReturnsGood()
        {
            // SCSI-2 8.2.14: the status is GOOD whenever the sense can be given.
            _backend.Mounted = false;
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        // ----------------------------------------------------------
        // LUN handling — REJECT bad LUN on non-allowed commands
        // ----------------------------------------------------------

        [Test]
        public void BadLun_OnRead_ReportsBadLun()
        {
            _backend.Mounted = true;
            // READ (6) with LUN encoded in byte 1 bits 7..5 = 0x20 (LUN 1)
            SendCommand(0x08, 0x20, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_CHECK_CONDITION));
        }

        [Test]
        public void Inquiry_LunNonZero_StillAccepted()
        {
            _backend.Mounted = true;
            // INQUIRY is in the LUN-allowed list
            SendCommand(0x12, 0x20, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        // ----------------------------------------------------------
        // Inherited HDD smoke pass
        // ----------------------------------------------------------

        [Test]
        public void TestUnitReady_WithMedia_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void ReadCapacity_ReportsNDMicropolisCapacity()
        {
            _backend.Mounted = true;
            SendCommand(0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));

            Buffer cmd = CmdBuf();
            uint blocks = (uint)((cmd[0] << 24) | (cmd[1] << 16) | (cmd[2] << 8) | cmd[3]);
            // Verified: 898 * 8 * 18 - 1 = 129,311
            Assert.That(blocks, Is.EqualTo(129311u));
            uint blockSize = (uint)((cmd[4] << 24) | (cmd[5] << 16) | (cmd[6] << 8) | cmd[7]);
            Assert.That(blockSize, Is.EqualTo(1024u));
        }

        [Test]
        public void Read6_NormalLba_QueuesGood()
        {
            _backend.Mounted = true;
            SendCommand(0x08, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        // ----------------------------------------------------------
        // Helpers
        // ----------------------------------------------------------

        private void SendCommand(params byte[] cdb)
        {
            Buffer cmd = CmdBuf();
            for (int i = 0; i < cdb.Length && i < 16; i++)
            {
                cmd[i] = cdb[i];
            }
            _dev.scsi_command();
        }

        private SCSIStatus LastStatus() => TestHelpers.LastStatus(_dev);
        private Buffer CmdBuf() => TestHelpers.CmdBuf(_dev);

        private Buffer SenseBuf()
        {
            return (Buffer)typeof(SCSIFullDevice)
                .GetField("scsi_sense_buffer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .GetValue(_dev)!;
        }

        private sealed class InMemoryBackend
        {
            /// <summary>Wire this in-memory mock as the standard block-device callbacks on <paramref name="dev"/>.</summary>
            public void WireTo(SCSIFullDevice dev)
            {
                dev.BlockReadCallback = BlockRead;
                dev.BlockWriteCallback = (c, u, o, d) => BlockWrite(c, u, o, d, d.Length);
                dev.IsMountedCallback = IsMounted;
                dev.DeviceInfoCallback = DeviceInfo;
            }

            private readonly MemoryStream _stream;

            public InMemoryBackend(int size)
            {
                _stream = new MemoryStream(new byte[size], 0, size, writable: true, publiclyVisible: true);
                Mounted = true;
            }

            public bool Mounted;

            public byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
            {
                byte[] buf = new byte[length];
                if (offset < _stream.Length)
                {
                    _stream.Position = offset;
                    _stream.Read(buf, 0, System.Math.Min(length, (int)(_stream.Length - offset)));
                }
                return buf;
            }

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length)
            {
                if (offset < _stream.Length)
                {
                    _stream.Position = offset;
                    _stream.Write(data, 0, System.Math.Min(length, (int)(_stream.Length - offset)));
                }
            }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;
            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum)
                => Mounted ? new DeviceInfo { FilePath = ":memory:", Size = _stream.Length, IsReadOnly = false } : null;
        }
    }
#pragma warning restore CS0618
}
