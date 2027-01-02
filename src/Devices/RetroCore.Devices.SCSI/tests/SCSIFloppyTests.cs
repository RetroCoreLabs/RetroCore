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
    /// Per-command coverage for <see cref="SCSIFloppy"/>.
    /// </summary>
    /// <remarks>
    /// SCSIFloppy is a thin SCSIConfigurableHDD subclass: the focus is
    /// the floppy-specific behaviour — INQUIRY removable bit and
    /// MODE SENSE (6) page 0x05 (flexible disk) — plus a smoke pass
    /// on inherited HDD commands to confirm they still work.
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class SCSIFloppyTests
    {
        private const int SectorSize = 512;
        private const int TotalSectors = 80 * 2 * 9; // 1.44MB-ish geometry

        private SCSIBus _bus = null!;
        private SCSIFloppy _floppy = null!;
        private InMemoryBackend _backend = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSIConfigurableHDDRegistration.Register();
            SCSIFloppyRegistration.Register();
        }

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();

            SCSIDeviceConfig config = new()
            {
                DeviceType = SCSIDeviceType.HardDisk, // Floppies share type 0x00
                Removable = true,                      // Factory dispatch key
                Cylinders = 80,
                Heads = 2,
                SectorsPerTrack = 9,
                SectorBytes = (ushort)SectorSize,
                Vendor = "FLOPCO",
                Product = "Flexi-Disk",
                Revision = "1.0",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                RotationRateRPM = 300,
                ByteTransferNs = 100,
                SeekTimeMs = 0
            };

            _backend = new InMemoryBackend(TotalSectors * SectorSize);
            _floppy = (SCSIFloppy)SCSIDeviceFactory.Create(_bus, 0, 0, config);
            _floppy.ControllerId = "scsi0";
            _floppy.DeviceUnit = 0;
            _backend.WireTo(_floppy);
            _floppy.DeviceStart();

            ConsumeUnitAttention();
        }

        // ----------------------------------------------------------
        // Factory dispatch / type identity
        // ----------------------------------------------------------

        [Test]
        public void Factory_DispatchesRemovableHardDiskToFloppy()
        {
            Assert.That(_floppy, Is.InstanceOf<SCSIFloppy>());
            Assert.That(_floppy, Is.InstanceOf<SCSIConfigurableHDD>());
        }

        [Test]
        public void Factory_FixedHardDisk_DoesNotDispatchToFloppy()
        {
            SCSIBus bus = new();
            SCSIDeviceConfig config = new()
            {
                DeviceType = SCSIDeviceType.HardDisk,
                Removable = false,
                Cylinders = 100,
                Heads = 4,
                SectorsPerTrack = 17,
                SectorBytes = 512
            };
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, 1, 0, config);
            Assert.That(device, Is.InstanceOf<SCSIConfigurableHDD>());
            Assert.That(device, Is.Not.InstanceOf<SCSIFloppy>());
        }

        // ----------------------------------------------------------
        // INQUIRY — removable bit
        // ----------------------------------------------------------

        [Test]
        public void Inquiry_SetsRemovableBitInByte1()
        {
            _backend.Mounted = true;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            // Byte 0: peripheral device type = HardDisk (0)
            Assert.That(cmd[0], Is.EqualTo((byte)0));
            // Byte 1: removable bit set (0x80) — the entire byte equals
            // 0x80 because SCSIFloppy overwrites it after the base call.
            Assert.That(cmd[1], Is.EqualTo((byte)0x80));
        }

        [Test]
        public void Inquiry_VendorAndProductFromConfig()
        {
            _backend.Mounted = true;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            Assert.That((char)cmd[8], Is.EqualTo('F'));
            Assert.That((char)cmd[9], Is.EqualTo('L'));
            // "FLOPCO " padded to 8 chars (vendor field)
            Assert.That((char)cmd[16], Is.EqualTo('F'));
            Assert.That((char)cmd[17], Is.EqualTo('l'));
        }

        // ----------------------------------------------------------
        // MODE SENSE (6) — flexible disk page 0x05
        // ----------------------------------------------------------

        [Test]
        public void ModeSense6_Page05_ReturnsFlexibleDiskPage()
        {
            _backend.Mounted = true;
            // MODE SENSE (6) opcode 0x1A, page=0x05 (flexible disk),
            // alloc length 0x40
            SendCommand(0x1A, 0, 0x05, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            // Page descriptor starts after the 4-byte header + 8-byte
            // block descriptor = byte 12; page id is 0x05.
            Assert.That(cmd[12], Is.EqualTo((byte)0x05));
            Assert.That(cmd[13], Is.EqualTo((byte)0x1e)); // page length
            // Bytes 16..17: heads, sectors-per-track
            Assert.That(cmd[16], Is.EqualTo((byte)2));    // heads
            Assert.That(cmd[17], Is.EqualTo((byte)9));    // sectors/track
            // Bytes 20..21: cylinders (BE 16)
            Assert.That(cmd[20], Is.EqualTo((byte)0));
            Assert.That(cmd[21], Is.EqualTo((byte)80));
        }

        [Test]
        public void ModeSense6_Page04_RigidGeometry_Skipped()
        {
            _backend.Mounted = true;
            // Page 0x04 is rigid geometry — for a floppy the SCSIFloppy
            // override deliberately leaves it empty (no failure).
            SendCommand(0x1A, 0, 0x04, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void ModeSense6_Page01_ErrorRecovery_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x01, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x01));
            Assert.That(cmd[13], Is.EqualTo((byte)0x0a));
        }

        [Test]
        public void ModeSense6_UnknownPage_ReturnsCheckCondition()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x20, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void ModeSense6_NonZeroLun_BadLun()
        {
            _backend.Mounted = true;
            // LUN encoded in bits 7..5 of byte 1 (0x20 => LUN 1)
            SendCommand(0x1A, 0x20, 0x05, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        // ----------------------------------------------------------
        // Inherited HDD commands — smoke pass
        // ----------------------------------------------------------

        [Test]
        public void TestUnitReady_NoMedia_ReturnsCheckCondition()
        {
            _backend.Mounted = false;
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void TestUnitReady_WithMedia_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x00, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void ReadCapacity_ReturnsExpectedBlockCount()
        {
            _backend.Mounted = true;
            SendCommand(0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            uint blocks = (uint)((cmd[0] << 24) | (cmd[1] << 16) | (cmd[2] << 8) | cmd[3]);
            // DiskSizeInBlocks = cyl*head*sec - 1 = 1440 - 1
            Assert.That(blocks, Is.EqualTo((uint)(TotalSectors - 1)));
        }

        [Test]
        public void Read6_QueuesGoodStatus()
        {
            _backend.Mounted = true;
            SendCommand(0x08, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            Assert.That(_backend.LastReadLength, Is.EqualTo(SectorSize));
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
            SendCommand(0x2A, 0, 0, 0, 0, 3, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void PreventAllowMediumRemoval_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1E, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void StartStopUnit_Eject_ReturnsGood()
        {
            _backend.Mounted = true;
            // START STOP UNIT, byte 4 bit 0 = 0 (STOP)
            SendCommand(0x1B, 0, 0, 0, 0x00, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        // ----------------------------------------------------------
        // Helpers (shared shape with SCSIConfigurableHDDTests)
        // ----------------------------------------------------------

        private void SendCommand(params byte[] cdb)
        {
            ByteStore cmd = CmdBuf();
            for (int i = 0; i < cdb.Length && i < 16; i++)
            {
                cmd[i] = cdb[i];
            }
            _floppy.ExecuteCommand();
        }

        private void ConsumeUnitAttention()
        {
            ByteStore cmd = CmdBuf();
            cmd[0] = 0x03;
            cmd[1] = 0;
            cmd[2] = 0;
            cmd[3] = 0;
            cmd[4] = 18;
            cmd[5] = 0;
            _floppy.ExecuteCommand();
        }

        private SCSIStatus LastStatus()
        {
            object regs = typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.State), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(_floppy)!;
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
                if (action == 1) // StepKind.Status
                {
                    int param1 = (int)ctl.GetType()
                        .GetField(nameof(TargetStep.Value), BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(ctl)!;
                    status = (byte)param1;
                }
            }
            return (SCSIStatus)status;
        }

        private ByteStore CmdBuf()
        {
            return (ByteStore)typeof(SCSIFullDevice)
                .GetField(nameof(SCSIFullDevice.MainStore), BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(_floppy)!;
        }

        // ----------------------------------------------------------
        // Minimal ISCSIStorageBackend for tests
        // ----------------------------------------------------------

        private sealed class InMemoryBackend
        {
            private readonly MemoryStream _stream;

            public bool Mounted;
            public long LastReadOffset;
            public int LastReadLength;
            public long LastWriteOffset;
            public int LastWriteLength;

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
                LastWriteOffset = offset;
                LastWriteLength = length;
                _stream.Position = offset;
                _stream.Write(data, 0, length);
            }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum)
                => Mounted
                    ? new DeviceInfo { FilePath = ":memory:", Size = _stream.Length, IsReadOnly = false }
                    : null;
        }
    }
}
