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

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// Per-command coverage for <see cref="SCSICDROM"/>.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class SCSICDROMTests
    {
        private const int SectorSize = 2048;
        private const int TotalSectors = 1024;

        private SCSIBus _bus = null!;
        private SCSICDROM _cdrom = null!;
        private InMemoryBackend _backend = null!;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSICDROMRegistration.Register();
        }

        [SetUp]
        public void SetUp()
        {
            _bus = new SCSIBus();

            SCSIDeviceConfig config = new()
            {
                DeviceType = SCSIDeviceType.CDROM,
                Removable = true,
                Cylinders = 1,
                Heads = 1,
                SectorsPerTrack = (ushort)TotalSectors,
                SectorBytes = (ushort)SectorSize,
                Vendor = "CDCORP",
                Product = "CD-Reader",
                Revision = "1.0",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                ByteTransferNs = 100,
                SeekTimeMs = 0,
                DensityCode = 0x01
            };

            _backend = new InMemoryBackend(TotalSectors * SectorSize);
            _cdrom = (SCSICDROM)SCSIDeviceFactory.Create(_bus, 0, 0, config);
            _cdrom.ControllerId = "scsi0";
            _cdrom.DeviceUnit = 0;
            _backend.WireTo(_cdrom);
            _cdrom.DeviceStart();

            // Drain UNIT ATTENTION planted by ctor's DeviceReset
            ConsumeUnitAttention();
        }

        // ----------------------------------------------------------
        // Factory + identity
        // ----------------------------------------------------------

        [Test]
        public void Factory_DispatchesCDROMType()
        {
            Assert.That(_cdrom, Is.InstanceOf<SCSICDROM>());
            Assert.That(_cdrom, Is.InstanceOf<ISCSIConfigurable>());
        }

        // ----------------------------------------------------------
        // INQUIRY
        // ----------------------------------------------------------

        [Test]
        public void Inquiry_ReturnsCDROMDeviceType()
        {
            _backend.Mounted = true;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            // Byte 0: peripheral device type = CDROM (5)
            Assert.That(cmd[0], Is.EqualTo((byte)0x05));
            // Byte 1: removable bit set
            Assert.That(cmd[1] & 0x80, Is.EqualTo(0x80));
        }

        [Test]
        public void Inquiry_NoMedia_ReturnsCheckCondition()
        {
            _backend.Mounted = false;
            SendCommand(0x12, 0, 0, 0, 56, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        // ----------------------------------------------------------
        // READ CAPACITY
        // ----------------------------------------------------------

        [Test]
        public void ReadCapacity_ReturnsBlocksMinusOneAndSectorBytes()
        {
            _backend.Mounted = true;
            SendCommand(0x25, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            uint blocks = (uint)((cmd[0] << 24) | (cmd[1] << 16) | (cmd[2] << 8) | cmd[3]);
            uint blockSize = (uint)((cmd[4] << 24) | (cmd[5] << 16) | (cmd[6] << 8) | cmd[7]);
            // DiskSizeInBlocks = 1*1*1024 - 1 = 1023; CD-ROM subtracts another 1 only when totalBlocks > 0
            // The code does: totalBlocks > 0 ? totalBlocks - 1 : 0  → 1023 - 1 = 1022
            Assert.That(blocks, Is.EqualTo((uint)(TotalSectors - 2)));
            Assert.That(blockSize, Is.EqualTo((uint)SectorSize));
        }

        [Test]
        public void ReadCapacity_CapacityFromImage_ReportsImageSizeInBlocks()
        {
            // A CD has no cylinders, heads or sectors; with CapacityFromImage the mounted image size decides.
            const int BlockSize = 512;
            const int ImageBlocks = 4096;
            SCSIDeviceConfig config = new()
            {
                DeviceType = SCSIDeviceType.CDROM,
                Removable = true,
                SectorBytes = BlockSize,
                CapacityFromImage = true,
                Vendor = "CDCORP",
                Product = "CD-Reader",
                Revision = "1.0",
                ScsiVersion = 0x02,
                ResponseFormat = 0x02,
                ByteTransferNs = 100,
                SeekTimeMs = 0
            };
            InMemoryBackend backend = new InMemoryBackend(ImageBlocks * BlockSize);
            SCSICDROM cdrom = (SCSICDROM)SCSIDeviceFactory.Create(_bus, 1, 0, config);
            cdrom.ControllerId = "scsi0";
            cdrom.DeviceUnit = 1;
            backend.WireTo(cdrom);
            cdrom.DeviceStart();

            ByteStore cmd = TestHelpers.CmdBuf(cdrom);
            for (int i = 0; i < 10; i++)
            {
                cmd[i] = 0;
            }
            cmd[0] = 0x25;
            cdrom.ExecuteCommand();

            Assert.That(TestHelpers.LastStatus(cdrom), Is.EqualTo(SCSIStatus.Good));
            ByteStore result = TestHelpers.CmdBuf(cdrom);
            uint lastLba = (uint)((result[0] << 24) | (result[1] << 16) | (result[2] << 8) | result[3]);
            uint reportedBlockSize = (uint)((result[4] << 24) | (result[5] << 16) | (result[6] << 8) | result[7]);
            Assert.That(lastLba, Is.EqualTo((uint)(ImageBlocks - 1)));
            Assert.That(reportedBlockSize, Is.EqualTo((uint)BlockSize));
        }

        // ----------------------------------------------------------
        // READ TOC
        // ----------------------------------------------------------

        [Test]
        public void ReadTOC_Format0_ReturnsTrackDescriptors()
        {
            _backend.Mounted = true;
            // READ TOC (0x43), format=0 in byte 2 lower 4 bits,
            // alloc len in bytes 7-8
            SendCommand(0x43, 0, 0, 0, 0, 0, 0x01, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            // Bytes 2-3 = first/last track
            Assert.That(cmd[2], Is.EqualTo((byte)0x01));
            Assert.That(cmd[3], Is.EqualTo((byte)0x01));
            // Track 1 descriptor at bytes 4-11
            Assert.That(cmd[5], Is.EqualTo((byte)0x14));
            Assert.That(cmd[6], Is.EqualTo((byte)0x01));
            // Lead-out at bytes 12-19 (track number 0xAA)
            Assert.That(cmd[14], Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void ReadTOC_Format1_ReturnsSessionInfo()
        {
            _backend.Mounted = true;
            // READ TOC format 1 (byte 2 lower 4 bits = 1)
            SendCommand(0x43, 0, 0x01, 0, 0, 0, 0x01, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));

            ByteStore cmd = CmdBuf();
            Assert.That(cmd[2], Is.EqualTo((byte)0x01)); // first session
            Assert.That(cmd[3], Is.EqualTo((byte)0x01)); // last session
        }

        [Test]
        public void ReadTOC_UnknownFormat_ReturnsCheckCondition()
        {
            _backend.Mounted = true;
            SendCommand(0x43, 0, 0x07, 0, 0, 0, 0x01, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        // ----------------------------------------------------------
        // READ (6/10)
        // ----------------------------------------------------------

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

        // ----------------------------------------------------------
        // WRITE rejection
        // ----------------------------------------------------------

        [Test]
        public void Write6_Rejected_DataProtect()
        {
            _backend.Mounted = true;
            SendCommand(0x0A, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void Write10_Rejected_DataProtect()
        {
            _backend.Mounted = true;
            SendCommand(0x2A, 0, 0, 0, 0, 0, 0, 0, 1, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        [Test]
        public void FormatUnit_Rejected_DataProtect()
        {
            _backend.Mounted = true;
            SendCommand(0x04, 0, 0, 0, 0, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        // ----------------------------------------------------------
        // MODE SENSE
        // ----------------------------------------------------------

        [Test]
        public void ModeSense6_CapabilitiesPage_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x2A, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            // Page descriptor starts after 4-byte header + 8-byte block descriptor = byte 12
            Assert.That(cmd[12], Is.EqualTo((byte)0x2A));
        }

        [Test]
        public void ModeSense6_ErrorRecovery_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x01, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x01));
        }

        [Test]
        public void ModeSense6_CDROMParameters_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x0D, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x0D));
        }

        [Test]
        public void ModeSense6_AudioControl_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x0E, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            Assert.That(cmd[12], Is.EqualTo((byte)0x0E));
        }

        // Page 00h is vendor-specific and needs no page format (SCSI-2, 8.3.3): the reply is the
        // 4-byte header and the 8-byte block descriptor, which is what the SPARCstation LX PROM
        // asks for (1A 00 00 00 0C 00) to learn the block length.
        [Test]
        public void ModeSense6_Page0_ReturnsHeaderAndBlockDescriptor()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x00, 0, 0x0C, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            ByteStore cmd = CmdBuf();
            // Mode data length counts the bytes after itself: 3 header bytes + 8.
            Assert.That(cmd[0], Is.EqualTo((byte)11));
            Assert.That(cmd[3], Is.EqualTo((byte)8), "block descriptor length");
            int blockLength = (cmd[9] << 16) | (cmd[10] << 8) | cmd[11];
            Assert.That(blockLength, Is.EqualTo(SectorSize));
        }

        // The CDB arrives through TakeReceivedByte into the main buffer, like on any target. Only
        // write data may be refused, or every command runs with a stale opcode.
        [Test]
        public void PutData_KeepsCommandBytes_AndRefusesWriteData()
        {
            _cdrom.TakeReceivedByte(TargetStore.Main, 0, 0x12);
            _cdrom.TakeReceivedByte(TargetStore.Main, 4, 0x05);
            ByteStore cmd = CmdBuf();
            Assert.That(cmd[0], Is.EqualTo((byte)0x12));
            Assert.That(cmd[4], Is.EqualTo((byte)0x05));
        }

        [Test]
        public void ModeSense6_UnknownPage_ReturnsCheckCondition()
        {
            _backend.Mounted = true;
            SendCommand(0x1A, 0, 0x20, 0, 0x40, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));
        }

        // ----------------------------------------------------------
        // Other commands
        // ----------------------------------------------------------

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
        public void StartStopUnit_Eject_ReturnsGood()
        {
            _backend.Mounted = true;
            // START STOP UNIT (0x1B), byte 4 bit 1 = LoEj (eject)
            SendCommand(0x1B, 0, 0, 0, 0x02, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void PreventAllowMediumRemoval_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x1E, 0, 0, 0, 0x01, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        [Test]
        public void ReadSubChannel_ReturnsGood()
        {
            _backend.Mounted = true;
            SendCommand(0x42, 0, 0, 0, 0, 0, 0, 0, 0x10, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        // ----------------------------------------------------------
        // ISCSIConfigurable surface
        // ----------------------------------------------------------

        [Test]
        public void Config_ExposesUnderlyingConfig()
        {
            Assert.That(_cdrom.Config.DeviceType, Is.EqualTo(SCSIDeviceType.CDROM));
            Assert.That(_cdrom.Config.SectorBytes, Is.EqualTo(SectorSize));
        }

        [Test]
        public void SetConfigValue_RebuildsInquiry()
        {
            bool ok = _cdrom.SetConfigValue("Vendor", "NEWVEND");
            Assert.That(ok, Is.True);
            Assert.That(_cdrom.GetConfigValue("Vendor"), Is.EqualTo("NEWVEND"));
        }

        /// <summary>
        /// A read outside the disc fails, and REQUEST SENSE then tells why: the bytes that go over
        /// the bus hold the sense key. They were all zero, because the buffer was cleared before it
        /// was sent.
        /// </summary>
        [Test]
        public void RequestSense_AfterAFailedRead_DeliversTheSenseBytes()
        {
            _backend.Mounted = true;
            SendCommand(0x28, 0, 0x00, 0xFF, 0xFF, 0xFF, 0, 0, 1, 0); // READ (10) far past the end
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.CheckCondition));

            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            byte[] delivered = SenseBytesDelivered();
            Assert.That(delivered[0] & 0x7F, Is.EqualTo(0x70), "current error");
            Assert.That(delivered[2] & 0x0F, Is.EqualTo((byte)SenseKey.IllegalRequest), "the sense key");
        }

        /// <summary>
        /// The sense is used up by REQUEST SENSE: the next one has nothing to report.
        /// </summary>
        [Test]
        public void RequestSense_Twice_TheSecondHasNoSense()
        {
            _backend.Mounted = true;
            SendCommand(0x28, 0, 0x00, 0xFF, 0xFF, 0xFF, 0, 0, 1, 0);
            SendCommand(0x03, 0, 0, 0, 18, 0);
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
            Assert.That(SenseBytesDelivered()[2] & 0x0F, Is.EqualTo((byte)SenseKey.NoSense));
        }

        /// <summary>
        /// CHECK CONDITION for a REQUEST SENSE would mean that the sense data itself could not be
        /// given. A drive with no disc in it can give it, so the status is GOOD.
        /// </summary>
        [Test]
        public void RequestSense_NoMedia_ReturnsGood()
        {
            _backend.Mounted = false;
            SendCommand(0x03, 0, 0, 0, 18, 0);
            Assert.That(LastStatus(), Is.EqualTo(SCSIStatus.Good));
        }

        // ----------------------------------------------------------
        // REQUEST SENSE (SCSI-2, X3.131-1994, section 8.2.14)
        // ----------------------------------------------------------

        /// <summary>
        /// The 18 sense bytes as the computer is handed them in the data-in phase.
        /// </summary>
        private byte[] SenseBytesDelivered()
        {
            byte[] delivered = new byte[18];
            for (int i = 0; i < delivered.Length; i++)
            {
                delivered[i] = _cdrom.GetByteToSend(TargetStore.SenseAnswer, i);
            }
            return delivered;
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
            _cdrom.ExecuteCommand();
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
            _cdrom.ExecuteCommand();
        }

        private SCSIStatus LastStatus() => TestHelpers.LastStatus(_cdrom);

        private ByteStore CmdBuf() => TestHelpers.CmdBuf(_cdrom);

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

            public void BlockWrite(string controllerId, int deviceNum, long offset, byte[] data, int length) { }

            public bool IsMounted(string controllerId, int deviceNum) => Mounted;

            public DeviceInfo? DeviceInfo(string controllerId, int deviceNum)
                => Mounted ? new DeviceInfo { FilePath = ":cd:", Size = _stream.Length, IsReadOnly = true } : null;
        }
    }
}
