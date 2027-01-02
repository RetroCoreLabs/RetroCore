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

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Per-command coverage for the legacy <see cref="SCSIHDD"/> class.
    /// </summary>
    /// <remarks>
    /// SCSIHDD is [Obsolete] and intended to be driven through a subclass
    /// that supplies <c>Geometry</c>. These tests use a minimal test
    /// subclass that populates geometry directly so the legacy code
    /// paths exercise without requiring SCSIHDDMicropolis.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    [Obsolete("Tests a class that is obsolete itself: SCSIHDD is obsolete")]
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
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void TestUnitReady_NoMedia_ReturnsCheckCondition()
        {
            _backend.Mounted = false;
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void Inquiry_DefaultInquiry_ReturnsSeagateBranding()
        {
            _backend.Mounted = true;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            // Default inquiry sets vendor " SEAGATE"
            Assert.That((char)cmd[9], Is.EqualTo('S'));
            Assert.That((char)cmd[10], Is.EqualTo('E'));
        }

        [Test]
        public void Inquiry_NoMedia_ReturnsCheckCondition()
        {
            _backend.Mounted = false;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void ReadCapacity_ReturnsExpectedBlockCount()
        {
            _backend.Mounted = true;
            SendCommand(0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            uint blocks = (uint)((cmd[0] << 24) | (cmd[1] << 16) | (cmd[2] << 8) | cmd[3]);
            // 8*8*4 - 1 = 255
            Assert.That(blocks, Is.EqualTo((uint)(TotalSectors - 1)));
        }

        [Test]
        public void Read6_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x08, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void Read10_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x28, 0, 0, 0, 0, 5, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_backend.LastReadOffset, Is.EqualTo(5L * SectorSize));
        }

        [Test]
        public void Write6_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x0A, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void Write10_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x2A, 0, 0, 0, 0, 50, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void ModeSense6_FormatPage_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x03, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x83));
        }

        [Test]
        public void ModeSense6_GeometryPage_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x04, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x84));
        }

        [Test]
        public void ModeSense6_UnknownPage_ReturnsCheckCondition()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x20, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void RequestSense_WithMedia_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void RequestSense_NoMedia_ReturnsGood()
        {
            // SCSI-2 (X3.131-1994) 8.2.14: CHECK CONDITION for a REQUEST SENSE means that the sense
            // data itself could not be given. A drive without a pack can give it, and that is how
            // the computer finds out that there is no pack.
            _backend.Mounted = false;
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void StartStopUnit_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1B, 0, 0, 0, 0x01, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void ModeSelect6_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x15, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void Verify10_BytChkClear_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x2F, 0, 0, 0, 0, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        // ----------------------------------------------------------
        // Helpers
        // ----------------------------------------------------------

        private void SendCommand(params byte[] cdb)
        {
            ByteStore cmd = CmdBuf();
            for (int i = 0; i < cdb.Length && i < 16; i++)
            {
                cmd[i] = cdb[i];
            }
            _hdd.ExecuteCommand();
        }

        private SCSIStatus LastStatus() => TestHelpers.LastStatus(_hdd);
        private ByteStore CmdBuf() => TestHelpers.CmdBuf(_hdd);

        // Minimal subclass that populates Geometry
        private sealed class TestHdd : SCSIHDD
        {
            public TestHdd(SCSIBus bus, byte scsiId, int clockSpeed) : base(bus, scsiId, clockSpeed)
            {
                Geometry = new HdInfo();
                Geometry.Heads = 8;
                Geometry.Cylinders = 8;
                Geometry.SectorsPerTrack = 4;
                Geometry.SectorBytes = (ushort)SectorSize;
            }
        }

        private sealed class InMemoryBackend
        {
            private readonly MemoryStream _stream;

            public bool Mounted;
            public long LastReadOffset;
            public int LastReadLength;

            public InMemoryBackend(int size)
            {
                _stream = new MemoryStream(new byte[size], 0, size, writable: true, publiclyVisible: true);
                Mounted = true;
            }

            /// <summary>
            /// Wire this in-memory mock as the standard block-device callbacks on <paramref name="dev"/>.
            /// </summary>
            /// <param name="dev">
            /// The drive that is to read and write this medium.
            /// </param>
            public void WireTo(SCSIFullDevice dev)
            {
                dev.BlockReadCallback = BlockRead;
                dev.BlockWriteCallback = (c, u, o, d) => BlockWrite(c, u, o, d, d.Length);
                dev.IsMountedCallback = IsMounted;
                dev.DeviceInfoCallback = DeviceInfo;
            }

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

    /// <summary>
    /// Shared reflection helpers for SCSI fixture tests.
    /// </summary>
    internal static class TestHelpers
    {
        public static SCSIStatus LastStatus(SCSIFullDevice dev)
        {
            object regs = typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.State), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
            int rpos = (int)regs.GetType().GetField(nameof(TargetState.NextStepIndex),
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(regs)!;
            int wpos = (int)regs.GetType().GetField(nameof(TargetState.StepsEndIndex),
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(regs)!;
            System.Array buf = (System.Array)regs.GetType().GetField(nameof(TargetState.Steps),
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(regs)!;

            byte status = 0xFF;
            for (int i = rpos; i < wpos; i++)
            {
                object ctl = buf.GetValue(i)!;
                int action = (int)ctl.GetType()
                    .GetField(nameof(TargetStep.Kind), BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(ctl)!;
                if (action == 1)
                {
                    int param1 = (int)ctl.GetType()
                        .GetField(nameof(TargetStep.Value), BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(ctl)!;
                    status = (byte)param1;
                }
            }
            return (SCSIStatus)status;
        }

        public static ByteStore CmdBuf(SCSIFullDevice dev)
        {
            return (ByteStore)typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.MainStore), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(dev)!;
        }
    }
}
