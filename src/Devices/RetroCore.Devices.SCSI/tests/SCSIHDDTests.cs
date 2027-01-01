//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Reflection;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using NUnit.Framework;
using Buffer = RetroCore.Buses.SCSI.Buffer;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Per-command coverage for the legacy <see cref="SCSIHDD"/> class.
    /// </summary>
    /// <remarks>
    /// SCSIHDD is [Obsolete] and intended to be driven through a subclass
    /// that supplies <c>m_hdinfo</c>. These tests use a minimal test
    /// subclass that populates geometry directly so the legacy code
    /// paths exercise without requiring SCSIHDDMicropolis.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
#pragma warning disable CS0618
    public class SCSIHDDTests
    {
        private const int SectorSize = 512;
        private const int TotalSectors = 256;

        private SCSIBus _bus = null!;
        private TestHdd _hdd = null!;
        private InMemoryBackend _backend = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();
            _backend = new InMemoryBackend(TotalSectors * SectorSize);
            _hdd = new TestHdd(_bus, 0, 0);
            _hdd.ControllerId = "scsi0";
            _hdd.DeviceUnit = 0;
            _backend.WireTo(_hdd);
            _hdd.DeviceStart();
        }

        [Test]
        public void TestUnitReady_WithMedia_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void TestUnitReady_NoMedia_ReturnsCheckCondition()
        {
            _backend.Mounted = false;
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_CHECK_CONDITION));
        }

        [Test]
        public void Inquiry_DefaultInquiry_ReturnsSeagateBranding()
        {
            _backend.Mounted = true;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));

            Buffer cmd = CmdBuf();
            // Default inquiry sets vendor " SEAGATE"
            Assert.That((char)cmd[9], Is.EqualTo('S'));
            Assert.That((char)cmd[10], Is.EqualTo('E'));
        }

        [Test]
        public void Inquiry_NoMedia_ReturnsCheckCondition()
        {
            _backend.Mounted = false;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_CHECK_CONDITION));
        }

        [Test]
        public void ReadCapacity_ReturnsExpectedBlockCount()
        {
            _backend.Mounted = true;
            SendCommand(0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));

            Buffer cmd = CmdBuf();
            uint blocks = (uint)((cmd[0] << 24) | (cmd[1] << 16) | (cmd[2] << 8) | cmd[3]);
            // 8*8*4 - 1 = 255
            Assert.That(blocks, Is.EqualTo((uint)(TotalSectors - 1)));
        }

        [Test]
        public void Read6_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x08, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void Read10_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x28, 0, 0, 0, 0, 5, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
            Assert.That(_backend.LastReadOffset, Is.EqualTo(5L * SectorSize));
        }

        [Test]
        public void Write6_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x0A, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void Write10_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x2A, 0, 0, 0, 0, 50, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void ModeSense6_FormatPage_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x03, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
            Buffer cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x83));
        }

        [Test]
        public void ModeSense6_GeometryPage_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x04, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
            Buffer cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x84));
        }

        [Test]
        public void ModeSense6_UnknownPage_ReturnsCheckCondition()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x20, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_CHECK_CONDITION));
        }

        [Test]
        public void RequestSense_WithMedia_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void RequestSense_NoMedia_ReturnsGood()
        {
            // SCSI-2 (X3.131-1994) 8.2.14: CHECK CONDITION for a REQUEST SENSE means that the sense
            // data itself could not be given. A drive without a pack can give it, and that is how
            // the computer finds out that there is no pack.
            _backend.Mounted = false;
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void StartStopUnit_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1B, 0, 0, 0, 0x01, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void ModeSelect6_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x15, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.SS_GOOD));
        }

        [Test]
        public void Verify10_BytChkClear_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x2F, 0, 0, 0, 0, 0, 0, 0, 1, 0);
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
            _hdd.scsi_command();
        }

        private SCSIStatus LastStatus() => TestHelpers.LastStatus(_hdd);
        private Buffer CmdBuf() => TestHelpers.CmdBuf(_hdd);

        // Minimal subclass that populates m_hdinfo
        private sealed class TestHdd : SCSIHDD
        {
            public TestHdd(SCSIBus bus, byte scsi_id, int clockspeed) : base(bus, scsi_id, clockspeed)
            {
                m_hdinfo = new HdInfo();
                m_hdinfo.heads = 8;
                m_hdinfo.cylinders = 8;
                m_hdinfo.sectors = 4;
                m_hdinfo.sectorbytes = (ushort)SectorSize;
            }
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
            public long LastReadOffset;
            public int LastReadLength;

            public byte[] BlockRead(string controllerId, int deviceNum, long offset, int length)
            {
                LastReadOffset = offset;
                LastReadLength = length;
                byte[] buf = new byte[length];
                _stream.Position = offset;
                _stream.Read(buf, 0, length);
                return buf;
            }

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length)
            {
                _stream.Position = offset;
                _stream.Write(data, 0, length);
            }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;
            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum)
                => Mounted ? new DeviceInfo { FilePath = ":memory:", Size = _stream.Length, IsReadOnly = false } : null;
        }
    }

    /// <summary>Shared reflection helpers for SCSI fixture tests.</summary>
    internal static class TestHelpers
    {
        public static SCSIStatus LastStatus(SCSIFullDevice dev)
        {
            object regs = typeof(SCSIFullDevice)
                .GetField("regs", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
            int rpos = (int)regs.GetType().GetField("buf_control_rpos",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(regs)!;
            int wpos = (int)regs.GetType().GetField("buf_control_wpos",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(regs)!;
            System.Array buf = (System.Array)regs.GetType().GetField("buf_control",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(regs)!;

            byte status = 0xFF;
            for (int i = rpos; i < wpos; i++)
            {
                object ctl = buf.GetValue(i)!;
                int action = (int)ctl.GetType()
                    .GetField("action", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(ctl)!;
                if (action == 1)
                {
                    int param1 = (int)ctl.GetType()
                        .GetField("param1", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(ctl)!;
                    status = (byte)param1;
                }
            }
            return (SCSIStatus)status;
        }

        public static Buffer CmdBuf(SCSIFullDevice dev)
        {
            return (Buffer)typeof(SCSIFullDevice)
                .GetField("scsi_cmdbuf", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
        }
    }
#pragma warning restore CS0618
}
