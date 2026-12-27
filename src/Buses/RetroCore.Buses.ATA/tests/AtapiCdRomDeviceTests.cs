//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;

namespace RetroCore.Buses.ATA.Tests
{
    /// <summary>
    /// The ATAPI CD-ROM drive on an ATA channel: the reset signature, the ATA commands a
    /// packet device takes or refuses, IDENTIFY PACKET DEVICE, the PACKET handshake, and
    /// every mandatory packet command of SFF-8020i rev 2.6 Table 37.
    /// </summary>
    /// <remarks>
    /// References: ATA/ATAPI-4 (T13/1153D rev 18) and SFF-8020i rev 2.6. Each test names
    /// the section it checks. The disc is a 400-block image held in memory.
    /// </remarks>
    [TestFixture]
    [Category("ATA")]
    public partial class AtapiCdRomDeviceTests
    {
        private const uint DiscBlocks = 400;

        private AtaBus _bus = null!;
        private AtapiCdRomDevice _cd = null!;
        private RamCdRomMedium _disc = null!;
        private int _cdId;

        [SetUp]
        public void SetUp()
        {
            _bus = new AtaBus();
            _cdId = 0;
            _cd = new AtapiCdRomDevice(0);
            _bus.AttachDevice(_cd, 0);
            _bus.Reset();
            _disc = new RamCdRomMedium(DiscBlocks);
            _cd.InsertMedium(_disc);
            int checks = ClearUnitAttention();
            // The drive holds one unit attention: the medium change after the reset adds
            // nothing the reset did not already say (SFF-8020i 10.6, "may queue").
            Assert.That(checks, Is.EqualTo(1), "one unit attention after a reset and a disc going in");
        }

        // ── Reset signature (ATA/ATAPI-4 9.1, SFF-8020i 6.1.1) ─────────────────

        [Test]
        public void PowerOnReset_LeavesThePacketSignature()
        {
            _bus.Reset();

            AssertPacketSignature(0x00);
            Assert.That(_bus.ReadRegister(AtaRegister.Error), Is.EqualTo((byte)0x01), "diagnostic code 01h");
            // SFF-8020i 6.1.1 step 5: "Status = 00h" (BSY clear, DRDY clear).
            Assert.That(_bus.ReadRegister(AtaRegister.Status), Is.EqualTo((byte)0x00), "status after power-on");
            Assert.That(_bus.Interrupt, Is.False, "a reset raises no interrupt");
        }

        [Test]
        public void SoftReset_BusyWhileHeld_ThenLeavesThePacketSignature()
        {
            // Scratch values, as a BIOS writes them before it resets the channel.
            _bus.WriteRegister(AtaRegister.SectorCount, 0x55);
            _bus.WriteRegister(AtaRegister.LbaLow, 0xAA);
            _bus.WriteRegister(AtaRegister.LbaMid, 0x12);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0x34);

            _bus.WriteDeviceControl(0x0E);
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Busy, Is.EqualTo(AtaStatus.Busy), "BSY while SRST is held (9.3.1 c)");
            _bus.WriteDeviceControl(0x0A);

            AssertPacketSignature(0x00);
            Assert.That(_bus.ReadRegister(AtaRegister.Error), Is.EqualTo((byte)0x01), "diagnostic code 01h");
            // SFF-8020i 6.3 step 2: Status = 00h or 10h; DRDY is not set (ATA/ATAPI-4 9.3.1 m 2).
            byte status = _bus.ReadRegister(AtaRegister.Status);
            Assert.That(status & 0xEF, Is.EqualTo(0x00), "only DSC may be set after a software reset");
        }

        [Test]
        public void SoftReset_StopsATransferInProgress()
        {
            StartPacketAndSendCdb(Read10(0, 1), 0xFFFE);
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.DataRequest));

            _bus.WriteDeviceControl(0x04);
            _bus.WriteDeviceControl(0x00);

            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo((AtaStatus)0), "DRQ dropped (SFF-8020i 6.3 step 6)");
            Assert.That(_bus.ReadData(), Is.EqualTo((ushort)0xFFFF), "nothing left to read");
            AssertPacketSignature(0x00);
        }

        [Test]
        public void DeviceReset_KeepsTheDevBit_AndRaisesNoInterrupt()
        {
            AtaBus bus = new AtaBus();
            AtapiCdRomDevice slave = new AtapiCdRomDevice(1);
            bus.AttachDevice(slave, 1);
            bus.Reset();
            _bus = bus;
            _cd = slave;
            _cdId = 1;
            _cd.InsertMedium(new RamCdRomMedium(10));
            ClearUnitAttention();

            _bus.WriteRegister(AtaRegister.LbaMid, 0x00);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0x00);
            _bus.WriteRegister(AtaRegister.DriveHead, 0x10);
            _bus.WriteRegister(AtaRegister.Command, 0x08);
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Busy, Is.EqualTo(AtaStatus.Busy), "BSY at once (9.4 c)");
            ClockBusy();

            AssertPacketSignature(0x10);
            Assert.That(_bus.ReadRegister(AtaRegister.Error), Is.EqualTo((byte)0x01), "diagnostic code with bit 7 clear (9.4 f)");
            Assert.That(_bus.Interrupt, Is.False, "DEVICE RESET posts no interrupt (9.4)");
            byte status = _bus.ReadRegister(AtaRegister.Status);
            Assert.That(status & 0xEF, Is.EqualTo(0x00), "BSY, DRDY, DF, DRQ, CORR and CHK all clear (9.4 h, j, k)");
        }

        [Test]
        public void DeviceReset_IsAcceptedWhileTheDriveWaitsForThePacket()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x00);
            _bus.WriteRegister(AtaRegister.Command, 0xA0);
            ClockBusy();
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.DataRequest));

            _bus.WriteRegister(AtaRegister.Command, 0x08);
            ClockBusy();

            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo((AtaStatus)0), "the PACKET command was stopped");
            AssertPacketSignature(0x00);
        }

        [Test]
        public void ExecuteDeviceDiagnostic_LeavesTheSignatureAndInterrupts()
        {
            _bus.WriteRegister(AtaRegister.LbaMid, 0x77);
            _bus.WriteRegister(AtaRegister.DriveHead, 0x00);
            _bus.WriteRegister(AtaRegister.Command, 0x90);
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Busy, Is.EqualTo(AtaStatus.Busy));
            ClockBusy();

            AssertPacketSignature(0x00);
            Assert.That(_bus.ReadRegister(AtaRegister.Error), Is.EqualTo((byte)0x01), "device 0 passed, no device 1");
            Assert.That(_bus.Interrupt, Is.True, "device 0 asserts INTRQ (9.5.1 l)");
            Assert.That(_bus.ReadRegister(AtaRegister.Status), Is.EqualTo((byte)0x00), "bits 5, 4, 3, 2 and 0 clear, DRDY not set (9.5.1 i, k)");
        }

        [Test]
        public void ExecuteDeviceDiagnostic_PostsAResetUnitAttention()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x00);
            _bus.WriteRegister(AtaRegister.Command, 0x90);
            ClockBusy();
            _bus.ReadRegister(AtaRegister.Status);

            PacketResult r = Packet(Cdb(0x00));
            AssertCheckCondition(r, 0x6, 0x29, 0x00);
        }

        // ── ATA commands on a packet device (ATA/ATAPI-4 6.3.2, 6.5.1) ─────────

        [Test]
        public void IdentifyDevice_IsAbortedAndLeavesTheSignature()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 0x55);
            _bus.WriteRegister(AtaRegister.LbaLow, 0xAA);
            _bus.WriteRegister(AtaRegister.LbaMid, 0x00);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0x00);
            AtaCommandResult r = AtaCommandNoData(0xEC);

            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "ERR set");
            Assert.That(r.Error & 0x04, Is.EqualTo(0x04), "ABRT set");
            Assert.That(r.Interrupt, Is.True, "command completion interrupt");
            AssertPacketSignature(0x00);
            Assert.That(_bus.ReadData(), Is.EqualTo((ushort)0xFFFF), "no IDENTIFY data is sent");
        }

        [Test]
        public void ReadSectors_IsAbortedAndLeavesTheSignature()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 0x01);
            _bus.WriteRegister(AtaRegister.LbaLow, 0x00);
            _bus.WriteRegister(AtaRegister.LbaMid, 0x00);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0x00);
            AtaCommandResult r = AtaCommandNoData(0x20);

            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "ERR set");
            Assert.That(r.Error & 0x04, Is.EqualTo(0x04), "ABRT set");
            AssertPacketSignature(0x00);
        }

        [Test]
        public void Nop_IsAborted_AndLeavesTheRegistersAsTheHostWroteThem()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 0x12);
            _bus.WriteRegister(AtaRegister.LbaLow, 0x34);
            AtaCommandResult r = AtaCommandNoData(0x00);

            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "ERR set (8.20.6)");
            Assert.That(r.Error, Is.EqualTo((byte)0x04), "ABRT only");
            Assert.That(r.Interrupt, Is.True);
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount), Is.EqualTo((byte)0x12), "Sector Count not changed");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaLow), Is.EqualTo((byte)0x34), "Sector Number not changed");
        }

        [TestCase((byte)0x91, TestName = "Prohibited_InitializeDeviceParameters_IsAborted")]
        [TestCase((byte)0xC4, TestName = "Prohibited_ReadMultiple_IsAborted")]
        [TestCase((byte)0xC8, TestName = "Prohibited_ReadDma_IsAborted")]
        [TestCase((byte)0x30, TestName = "Prohibited_WriteSectors_IsAborted")]
        [TestCase((byte)0x70, TestName = "Prohibited_Seek_IsAborted")]
        [TestCase((byte)0xA2, TestName = "Service_WithoutOverlap_IsAborted")]
        [TestCase((byte)0xE7, TestName = "Optional_FlushCache_IsAborted")]
        [TestCase((byte)0xFE, TestName = "Unknown_Command_IsAborted")]
        public void AtaCommand_ThatAPacketDeviceDoesNotTake_IsAborted(byte command)
        {
            AtaCommandResult r = AtaCommandNoData(command);
            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "ERR set");
            Assert.That(r.Error & 0x04, Is.EqualTo(0x04), "ABRT set");
            Assert.That(r.Interrupt, Is.True);
        }

        [Test]
        public void SetFeatures_PioTransferMode_IsTaken()
        {
            _bus.WriteRegister(AtaRegister.Features, 0x03);
            _bus.WriteRegister(AtaRegister.SectorCount, 0x0A); // PIO flow control mode 2
            AtaCommandResult r = AtaCommandNoData(0xEF);
            Assert.That(r.Status & 0x01, Is.EqualTo(0x00), "no error");
            Assert.That(r.Interrupt, Is.True);
        }

        [TestCase((byte)0x03, (byte)0x22, TestName = "SetFeatures_MultiwordDmaMode_IsAborted")]
        [TestCase((byte)0x03, (byte)0x0C, TestName = "SetFeatures_PioMode4_IsAborted")]
        [TestCase((byte)0x03, (byte)0x01, TestName = "SetFeatures_DisableIordy_IsAborted")]
        [TestCase((byte)0x02, (byte)0x00, TestName = "SetFeatures_WriteCache_IsAborted")]
        [TestCase((byte)0x5D, (byte)0x00, TestName = "SetFeatures_ReleaseInterrupt_IsAborted")]
        public void SetFeatures_ThatTheDriveDoesNotHave_IsAborted(byte feature, byte sectorCount)
        {
            _bus.WriteRegister(AtaRegister.Features, feature);
            _bus.WriteRegister(AtaRegister.SectorCount, sectorCount);
            AtaCommandResult r = AtaCommandNoData(0xEF);
            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "ERR set (8.37.6)");
            Assert.That(r.Error & 0x04, Is.EqualTo(0x04), "ABRT set");
        }

        [Test]
        public void Drdy_IsSetOnlyByPacketOrIdentifyPacketDevice()
        {
            _bus.Reset();
            _bus.WriteRegister(AtaRegister.Features, 0x66);
            AtaCommandResult setFeatures = AtaCommandNoData(0xEF);
            Assert.That(setFeatures.Status & 0x41, Is.EqualTo(0x00), "SET FEATURES done, no error, DRDY still clear (9.1)");
            AssertPacketSignature(0x00);

            PacketResult r = Packet(Cdb(0x00));
            Assert.That(r.Status & 0x40, Is.EqualTo(0x40), "the PACKET command sets DRDY (8.21.5.5, 8.21.6)");
        }

        // ── IDENTIFY PACKET DEVICE (ATA/ATAPI-4 8.13) ───────────────────────────

        [Test]
        public void IdentifyPacketDevice_ReturnsTheParameterWords()
        {
            _bus.Reset();
            _bus.WriteRegister(AtaRegister.DriveHead, 0x00);
            _bus.WriteRegister(AtaRegister.Command, 0xA1);
            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Busy), "BSY at once");
            ClockBusy();

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.Busy | AtaStatus.DataRequest | AtaStatus.Ready),
                Is.EqualTo(AtaStatus.DataRequest | AtaStatus.Ready), "DRQ and DRDY, BSY clear");
            Assert.That(_bus.Interrupt, Is.True, "INTRQ with the data (8.13.8)");
            _bus.ReadRegister(AtaRegister.Status);

            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++)
            {
                id[i] = _bus.ReadData();
            }

            Assert.That(id[0] >> 14, Is.EqualTo(2), "word 0 bits 15-14: 10b ATAPI");
            Assert.That((id[0] >> 8) & 0x1F, Is.EqualTo(0x05), "word 0 bits 12-8: CD-ROM device");
            Assert.That(id[0] & 0x0080, Is.EqualTo(0x0080), "word 0 bit 7: removable");
            Assert.That((id[0] >> 5) & 3, Is.EqualTo(0), "word 0 bits 6-5: DRQ within 3 ms");
            Assert.That(id[0] & 3, Is.EqualTo(0), "word 0 bits 1-0: 12-byte packet");
            Assert.That(id[0], Is.EqualTo((ushort)0x8580));
            Assert.That(DecodeAtaString(id, 27, 20).TrimEnd(), Is.EqualTo(AtapiCdRomDevice.ModelNumber), "model number");
            Assert.That(DecodeAtaString(id, 10, 10).TrimEnd(), Is.EqualTo(AtapiCdRomDevice.SerialNumber), "serial number");
            Assert.That(DecodeAtaString(id, 23, 4).TrimEnd(), Is.EqualTo(AtapiCdRomDevice.FirmwareRevision), "firmware revision");
            Assert.That(id[49], Is.EqualTo((ushort)0x0200), "word 49: LBA only; no DMA, no IORDY, no overlap, no queuing");
            Assert.That(id[51], Is.EqualTo((ushort)0x0200), "word 51: PIO mode 2");
            Assert.That(id[53], Is.EqualTo((ushort)0x0000), "word 53: no fields in words 64-70 or 88");
            Assert.That(id[63], Is.EqualTo((ushort)0x0000), "word 63: no multiword DMA");
            Assert.That(id[75], Is.EqualTo((ushort)0x0000), "word 75: no queue");
            Assert.That(id[80], Is.EqualTo((ushort)0x0010), "word 80: ATA/ATAPI-4");
            Assert.That(id[82], Is.EqualTo((ushort)0x4210), "word 82: NOP, DEVICE RESET, PACKET");
            Assert.That(id[83], Is.EqualTo((ushort)0x4000), "word 83: bit 14 set, bit 15 clear");
            Assert.That(id[84], Is.EqualTo((ushort)0x4000), "word 84: bit 14 set, bit 15 clear");
            Assert.That(id[85], Is.EqualTo((ushort)0x4210), "word 85: same features enabled");
            Assert.That(id[87], Is.EqualTo((ushort)0x4000), "word 87: bit 14 set, bit 15 clear");
            Assert.That(id[88], Is.EqualTo((ushort)0x0000), "word 88: no Ultra DMA");

            int[] reservedRanges = { 1, 9, 20, 22, 47, 48, 50, 50, 52, 52, 54, 62, 69, 74, 76, 79, 86, 86, 89, 255 };
            for (int r = 0; r < reservedRanges.Length; r += 2)
            {
                for (int w = reservedRanges[r]; w <= reservedRanges[r + 1]; w++)
                {
                    Assert.That(id[w], Is.EqualTo((ushort)0), $"word {w} is zero");
                }
            }

            status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.DataRequest | AtaStatus.Ready | AtaStatus.Error),
                Is.EqualTo(AtaStatus.Ready), "DRQ clear and DRDY set after the last word (8.13.5)");
            Assert.That(_bus.Interrupt, Is.False, "no interrupt after the data of a PIO data-in command");
        }

        // ── PACKET protocol (ATA/ATAPI-4 8.21, 9.11; SFF-8020i 5.8) ────────────

        [Test]
        public void Packet_Handshake_InterruptReasonAndStatusAtEachStep()
        {
            _bus.WriteRegister(AtaRegister.Features, 0x00);
            _bus.WriteRegister(AtaRegister.LbaMid, 0x34);
            _bus.WriteRegister(AtaRegister.LbaHigh, 0x12);
            _bus.WriteRegister(AtaRegister.DriveHead, 0x00);
            _bus.WriteRegister(AtaRegister.Command, 0xA0);

            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Busy), "BSY at once (6.5.3)");
            ClockBusy();

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.Busy | AtaStatus.DataRequest | AtaStatus.Error),
                Is.EqualTo(AtaStatus.DataRequest), "BSY clear, DRQ set, CHK clear (8.21.5.1)");
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount) & 0x07, Is.EqualTo(0x01), "C/D=1, I/O=0, REL=0");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaMid), Is.EqualTo((byte)0x34), "byte count low as the host wrote it");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaHigh), Is.EqualTo((byte)0x12), "byte count high as the host wrote it");
            Assert.That(_bus.Interrupt, Is.False, "no INTRQ for the command packet: DRQ type 00b");

            byte[] cdb = Cdb(0x00);
            for (int i = 0; i < 5; i++)
            {
                _bus.WriteData((ushort)(cdb[i * 2] | (cdb[(i * 2) + 1] << 8)));
                Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.DataRequest), $"DRQ still set after word {i}");
            }
            _bus.WriteData((ushort)(cdb[10] | (cdb[11] << 8)));
            Assert.That((AtaStatus)_bus.ReadAltStatus() & (AtaStatus.Busy | AtaStatus.DataRequest), Is.EqualTo(AtaStatus.Busy),
                "BSY set and DRQ clear after the sixth word (6.5.3)");

            ClockBusy();
            status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.Busy | AtaStatus.DataRequest | AtaStatus.Ready | AtaStatus.Error),
                Is.EqualTo(AtaStatus.Ready), "completion: BSY clear, DRQ clear, DRDY set, CHK clear (8.21.5.5)");
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount) & 0x07, Is.EqualTo(0x03), "I/O=1, C/D=1, REL=0");
            Assert.That(_bus.Interrupt, Is.True, "INTRQ at completion");
            _bus.ReadRegister(AtaRegister.Status);
            Assert.That(_bus.Interrupt, Is.False, "reading Status clears INTRQ");
        }

        [Test]
        public void Packet_DataIn_EachBlockHasItsByteCount_InterruptReason_AndInterrupt()
        {
            PacketResult r = Packet(Read10(5, 2), byteCountLimit: 3000);

            Assert.That(r.BlockSizes.Count, Is.EqualTo(2), "two DRQ blocks");
            Assert.That(r.BlockSizes[0], Is.EqualTo(3000), "first block is the limit");
            Assert.That(r.BlockSizes[1], Is.EqualTo(1096), "second block is the rest");
            Assert.That(r.BlockReasons[0], Is.EqualTo(0x02), "I/O=1, C/D=0 for data to the host");
            Assert.That(r.BlockReasons[1], Is.EqualTo(0x02));
            Assert.That(r.BlockInterrupts[0], Is.True, "INTRQ before the first block");
            Assert.That(r.BlockInterrupts[1], Is.True, "INTRQ before the second block");
            AssertGood(r);
            AssertBlockData(r.Data, 5, 2);
        }

        [Test]
        public void ByteCountLimit_Odd_IsRoundedDownWhenMoreDataFollows()
        {
            PacketResult r = Packet(Read10(0, 2), byteCountLimit: 2049);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(2));
            Assert.That(r.BlockSizes[0], Is.EqualTo(2048), "2049 rounded down to the next even number (SFF-8020i 5.4)");
            Assert.That(r.BlockSizes[1], Is.EqualTo(2048));
            AssertBlockData(r.Data, 0, 2);
        }

        [Test]
        public void ByteCountLimit_FFFFh_IsTakenAsFFFEh()
        {
            PacketResult r = Packet(Read10(0, 40), byteCountLimit: 0xFFFF);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(2));
            Assert.That(r.BlockSizes[0], Is.EqualTo(0xFFFE), "FFFFh is taken as FFFEh (8.21.4 rule 4)");
            Assert.That(r.BlockSizes[1], Is.EqualTo((40 * 2048) - 0xFFFE));
            AssertGood(r);
            AssertBlockData(r.Data, 0, 40);
        }

        [Test]
        public void ByteCountLimit_Zero_OnADataCommand_IsAborted()
        {
            PacketResult r = Packet(Read10(0, 1), byteCountLimit: 0);
            Assert.That(r.Data.Length, Is.EqualTo(0), "no data");
            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "CHK set");
            Assert.That(r.Error, Is.EqualTo((byte)0x04), "command aborted (8.21.4 rule 1)");
            Assert.That(r.Reason, Is.EqualTo(0x03));
        }

        [Test]
        public void ByteCountLimit_Zero_OnANonDataCommand_IsIgnored()
        {
            PacketResult r = Packet(Cdb(0x00), byteCountLimit: 0);
            AssertGood(r);
        }

        [Test]
        public void OddFinalByteCount_LastByteIsInTheLowHalf()
        {
            PacketResult r = Packet(Cdb(0x12, 0, 0, 0, 35), byteCountLimit: 0xFFFE);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(1));
            Assert.That(r.BlockSizes[0], Is.EqualTo(35), "the last transfer of a command may be odd (8.21.5.2 rule 4)");
            Assert.That(r.Data.Length, Is.EqualTo(35));
            Assert.That(r.Data[34], Is.EqualTo((byte)AtapiCdRomDevice.InquiryRevision.PadRight(4)[2]), "byte 34 is the third character of the revision field");
            AssertGood(r);
        }

        [Test]
        public void OddTotal_SplitIntoEvenBlocksWithAnOddLastBlock()
        {
            PacketResult r = Packet(Cdb(0x12, 0, 0, 0, 35), byteCountLimit: 16);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(3));
            Assert.That(r.BlockSizes[0], Is.EqualTo(16));
            Assert.That(r.BlockSizes[1], Is.EqualTo(16));
            Assert.That(r.BlockSizes[2], Is.EqualTo(3));
            Assert.That(r.Data.Length, Is.EqualTo(35));
        }

        [Test]
        public void DmaBit_OnADataCommand_IsAborted()
        {
            PacketResult r = Packet(Read10(0, 1), features: 0x01);
            Assert.That(r.Data.Length, Is.EqualTo(0));
            Assert.That(r.Error, Is.EqualTo((byte)0x04), "command aborted: the drive has no DMA");
        }

        [Test]
        public void AtaCommand_WrittenDuringADataTransfer_StopsItAndIsAborted()
        {
            StartPacketAndSendCdb(Read10(0, 1), 0xFFFE);
            _bus.ReadData();

            _bus.WriteRegister(AtaRegister.Command, 0xA1);
            ClockBusy();

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.DataRequest | AtaStatus.Error), Is.EqualTo(AtaStatus.Error),
                "the read stopped and the new command was aborted (SFF-8020i 5.6)");
            Assert.That(_bus.ReadRegister(AtaRegister.Error) & 0x04, Is.EqualTo(0x04));
        }

        [Test]
        public void CommandWrittenWhileBusy_IsIgnored()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x00);
            _bus.WriteRegister(AtaRegister.Command, 0xA1);
            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Busy));

            // ATA/ATAPI-4 7.15.6.1: while BSY is set, writes other than DEVICE RESET are ignored.
            _bus.WriteRegister(AtaRegister.Command, 0xEC);
            ClockBusy();

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.DataRequest | AtaStatus.Error), Is.EqualTo(AtaStatus.DataRequest),
                "IDENTIFY PACKET DEVICE carried on and sends its data");
        }

        [Test]
        public void EjectButton_DuringATransfer_DoesNothing()
        {
            StartPacketAndSendCdb(Read10(0, 1), 0xFFFE);
            Assert.That(_cd.EjectMedium(), Is.False, "a transfer never loses its disc half way");
            Assert.That(_cd.Medium, Is.SameAs(_disc));
        }

        [Test]
        public void ExecuteDeviceDiagnostic_OnDevice1_RaisesNoInterrupt()
        {
            AtaBus bus = new AtaBus();
            AtapiCdRomDevice slave = new AtapiCdRomDevice(1);
            bus.AttachDevice(slave, 1);
            bus.Reset();
            bus.WriteRegister(AtaRegister.DriveHead, 0x10);
            bus.WriteRegister(AtaRegister.Command, 0x90);
            bus.Clock(new SchedulerTick(0, 0, AtapiCdRomDevice.CommandBusyClocks));
            Assert.That(bus.Interrupt, Is.False, "device 1 does not assert INTRQ (ATA/ATAPI-4 9.5.2)");
            Assert.That(bus.ReadRegister(AtaRegister.Error), Is.EqualTo((byte)0x01));
        }

        // ── Unit attention and sense (SFF-8020i 10.6, 10.8.20) ──────────────────

        [Test]
        public void UnitAttention_AfterPowerOn_ThenMediumChange_IsReportedOnce()
        {
            // The disc goes in after the reset, before the host sends any packet (what UDVD2
            // does: IDENTIFY only when it loads). One unit attention, the reset; the next
            // command runs.
            _bus.Reset();
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);

            PacketResult first = Packet(Cdb(0x00));
            Assert.That(first.Error >> 4, Is.EqualTo(0x6), "UNIT ATTENTION in the Error register");
            byte[] sense = RequestSense(18);
            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x6));
            Assert.That(sense[12], Is.EqualTo((byte)0x29), "POWER ON, RESET OR BUS DEVICE RESET OCCURRED");

            PacketResult second = Packet(Cdb(0x00));
            AssertGood(second);
        }

        [Test]
        public void UnitAttention_MediumChange_ThenReset_ReportsOnlyTheReset()
        {
            // The disc is in before the reset: the reset replaces the waiting medium change.
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);
            _bus.Reset();

            AssertCheckCondition(Packet(Cdb(0x00)), 0x6, 0x29, 0x00);
            AssertGood(Packet(Cdb(0x00)));
        }

        [Test]
        public void UnitAttention_AfterReset_ReadTocRunsOnTheSecondCommand()
        {
            // The packet order of the DOS driver in the BUGS.md trace: TEST UNIT READY, then
            // READ TOC, no REQUEST SENSE between. The READ TOC must run.
            _cd.EjectMedium();
            _bus.Reset();
            _cd.InsertMedium(_disc);

            AssertCheckCondition(Packet(Cdb(0x00)), 0x6, 0x29, 0x00);
            PacketResult toc = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(toc);
        }

        [Test]
        public void UnitAttention_MediumChange_AloneIsReportedAs28h()
        {
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);

            AssertCheckCondition(Packet(Cdb(0x00)), 0x6, 0x28, 0x00);
            AssertGood(Packet(Cdb(0x00)));
        }

        [Test]
        public void UnitAttention_TwoMediumChanges_AreReportedOnce()
        {
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);

            AssertCheckCondition(Packet(Cdb(0x00)), 0x6, 0x28, 0x00);
            AssertGood(Packet(Cdb(0x00)));
        }

        [Test]
        public void UnitAttention_ResetThenMediumChange_RequestSenseClearsIt()
        {
            _bus.Reset();
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);

            byte[] sense = RequestSense(18);
            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x6), "REQUEST SENSE reports the unit attention (10.6 option 2)");
            Assert.That(sense[12], Is.EqualTo((byte)0x29));
            AssertGood(Packet(Cdb(0x00)));
        }

        [Test]
        public void SoftReset_PostsNoUnitAttention_AndKeepsAWaitingOne()
        {
            // SFF-8020i 6.3: a software reset keeps a pending unit attention and posts none.
            _cd.EjectMedium();
            _cd.InsertMedium(_disc);
            _bus.WriteDeviceControl(0x0E);
            _bus.WriteDeviceControl(0x0A);
            // The reset above was held with nIEN set, which keeps INTRQ off (ATA-3 X3T13 2008D
            // Revision 7b, 5.2.7). The packets below wait for INTRQ, so the host enables it first.
            _bus.WriteDeviceControl(0x08);

            AssertCheckCondition(Packet(Cdb(0x00)), 0x6, 0x28, 0x00);
            AssertGood(Packet(Cdb(0x00)));
        }

        [Test]
        public void UnitAttention_IsReportedByRequestSense_AndCleared()
        {
            _bus.Reset();
            byte[] sense = RequestSense(18);
            Assert.That(sense[2] & 0x0F, Is.EqualTo(0x6), "REQUEST SENSE reports the unit attention (10.6 option 2)");
            Assert.That(sense[12], Is.EqualTo((byte)0x29));
            AssertGood(Packet(Cdb(0x00)));
        }

        [Test]
        public void Inquiry_DoesNotClearAUnitAttention()
        {
            _bus.Reset();
            PacketResult inquiry = Packet(Cdb(0x12, 0, 0, 0, 36));
            AssertGood(inquiry);
            Assert.That(inquiry.Data.Length, Is.EqualTo(36));

            PacketResult tur = Packet(Cdb(0x00));
            AssertCheckCondition(tur, 0x6, 0x29, 0x00);
        }

        [Test]
        public void RequestSense_AfterAGoodCommand_IsNoSense()
        {
            AssertGood(Packet(Cdb(0x00)));
            byte[] sense = RequestSense(18);
            Assert.That(sense.Length, Is.EqualTo(18));
            Assert.That(sense[0], Is.EqualTo((byte)0x70), "current error, Valid clear");
            Assert.That(sense[2], Is.EqualTo((byte)0x00), "NO SENSE");
            Assert.That(sense[7], Is.EqualTo((byte)10), "additional sense length");
            Assert.That(sense[12], Is.EqualTo((byte)0x00));
            Assert.That(sense[13], Is.EqualTo((byte)0x00));
        }

        [Test]
        public void RequestSense_AfterLbaOutOfRange_HoldsTheFirstBadAddress()
        {
            PacketResult r = Packet(Read10(DiscBlocks - 1, 2));
            Assert.That(r.Data.Length, Is.EqualTo(0), "no data when part of the range is off the disc");
            Assert.That(r.Error, Is.EqualTo((byte)0x50), "sense key ILLEGAL REQUEST, no ABRT");
            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "CHK");
            Assert.That(r.Reason, Is.EqualTo(0x03));

            byte[] sense = RequestSense(18);
            Assert.That(sense[0], Is.EqualTo((byte)0xF0), "Valid set, error code 70h");
            Assert.That(sense[2], Is.EqualTo((byte)0x05));
            uint info = (uint)((sense[3] << 24) | (sense[4] << 16) | (sense[5] << 8) | sense[6]);
            Assert.That(info, Is.EqualTo(DiscBlocks), "information = first block off the disc (SFF-8020i 8.7)");
            Assert.That(sense[12], Is.EqualTo((byte)0x21), "LOGICAL BLOCK ADDRESS OUT OF RANGE");
            Assert.That(sense[13], Is.EqualTo((byte)0x00));

            byte[] again = RequestSense(18);
            Assert.That(again[2], Is.EqualTo((byte)0x00), "sense data is gone once read");
        }

        [Test]
        public void RequestSense_AllocationTruncates_AdditionalLengthNotAdjusted()
        {
            Packet(Read10(DiscBlocks, 1));
            byte[] sense = RequestSense(8);
            Assert.That(sense.Length, Is.EqualTo(8));
            Assert.That(sense[7], Is.EqualTo((byte)10), "additional sense length is not adjusted (10.8.20)");
        }

        // ── No disc (SFF-8020i 8.5, Table 26) ───────────────────────────────────

        [Test]
        public void NoDisc_TestUnitReady_IsNotReadyMediumNotPresent()
        {
            Assert.That(_cd.EjectMedium(), Is.True);
            AssertCheckCondition(Packet(Cdb(0x00)), 0x2, 0x3A, 0x00);
        }

        [Test]
        public void NoDisc_Read_IsNotReady_ButInquiryAndModeSenseWork()
        {
            _cd.EjectMedium();
            AssertCheckCondition(Packet(Read10(0, 1)), 0x2, 0x3A, 0x00);
            AssertGood(Packet(Cdb(0x12, 0, 0, 0, 36)));
            PacketResult modeSense = Packet(Cdb(0x5A, 0, 0x2A, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(modeSense);
            Assert.That(modeSense.Data[2], Is.EqualTo((byte)0x71), "medium type 71h: door open (Table 59)");
        }

        [Test]
        public void InsertMedium_WhenADiscIsInTheDrive_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => _cd.InsertMedium(new RamCdRomMedium(5)));
        }

        // ── INQUIRY (SFF-8020i 10.8.1) ──────────────────────────────────────────

        [Test]
        public void Inquiry_ReturnsTheStandardData()
        {
            PacketResult r = Packet(Cdb(0x12, 0, 0, 0, 96));
            AssertGood(r);
            byte[] d = r.Data;
            Assert.That(d.Length, Is.EqualTo(36), "the drive has 36 bytes and sends no more");
            Assert.That(d[0], Is.EqualTo((byte)0x05), "CD-ROM device");
            Assert.That(d[1], Is.EqualTo((byte)0x80), "RMB");
            Assert.That(d[2], Is.EqualTo((byte)0x00), "ANSI version 0");
            Assert.That(d[3], Is.EqualTo((byte)0x21), "ATAPI version 2, response data format 1");
            Assert.That(d[4], Is.EqualTo((byte)31), "additional length");
            Assert.That(System.Text.Encoding.ASCII.GetString(d, 8, 8), Is.EqualTo(AtapiCdRomDevice.InquiryVendor.PadRight(8)));
            Assert.That(System.Text.Encoding.ASCII.GetString(d, 16, 16), Is.EqualTo(AtapiCdRomDevice.InquiryProduct.PadRight(16)));
            Assert.That(System.Text.Encoding.ASCII.GetString(d, 32, 4), Is.EqualTo(AtapiCdRomDevice.InquiryRevision.PadRight(4)));
        }

        [Test]
        public void Inquiry_AllocationTruncates_AdditionalLengthNotAdjusted()
        {
            PacketResult r = Packet(Cdb(0x12, 0, 0, 0, 5));
            Assert.That(r.Data.Length, Is.EqualTo(5));
            Assert.That(r.Data[4], Is.EqualTo((byte)31), "additional length not adjusted (10.8.1.2)");
        }

        [Test]
        public void Inquiry_AllocationZero_SendsNothing()
        {
            PacketResult r = Packet(Cdb(0x12, 0, 0, 0, 0));
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(0));
        }

        // ── READ CD-ROM CAPACITY, READ(10), READ(12) ────────────────────────────

        [Test]
        public void ReadCapacity_ReturnsTheLastBlockAnd2048()
        {
            PacketResult r = Packet(Cdb(0x25));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0, 0, 0x01, 0x8F, 0, 0, 0x08, 0x00 }), "last LBA 399, block length 2048");
        }

        [Test]
        public void Read10_ReturnsTheBlocks()
        {
            PacketResult r = Packet(Read10(17, 3));
            AssertGood(r);
            AssertBlockData(r.Data, 17, 3);
        }

        [Test]
        public void Read12_ReturnsTheBlocks()
        {
            PacketResult r = Packet(Cdb(0xA8, 0, 0, 0, 0, 30, 0, 0, 0, 2));
            AssertGood(r);
            AssertBlockData(r.Data, 30, 2);
        }

        [Test]
        public void Read10_LengthZero_IsGoodWithNoData()
        {
            PacketResult r = Packet(Read10(3, 0));
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(0));
        }

        [Test]
        public void Read10_LastBlock_IsRead()
        {
            PacketResult r = Packet(Read10(DiscBlocks - 1, 1));
            AssertGood(r);
            AssertBlockData(r.Data, DiscBlocks - 1, 1);
        }

        [Test]
        public void Read12_StartOffTheDisc_IsOutOfRange()
        {
            AssertCheckCondition(Packet(Cdb(0xA8, 0, 0, 0, 0x10, 0, 0, 0, 0, 1)), 0x5, 0x21, 0x00);
        }

        // ── START STOP UNIT, PREVENT/ALLOW (SFF-8020i 10.8.25, 10.8.11) ────────

        [Test]
        public void StartStopUnit_Stop_ThenAReadSpinsTheDiscUpAgain()
        {
            AssertGood(Packet(Cdb(0x1B, 0, 0, 0, 0x00)));
            AssertGood(Packet(Cdb(0x00)));
            PacketResult r = Packet(Read10(1, 1));
            AssertGood(r);
            AssertBlockData(r.Data, 1, 1);
        }

        [Test]
        public void StartStopUnit_Eject_RemovesTheDisc()
        {
            AssertGood(Packet(Cdb(0x1B, 0, 0, 0, 0x02)));
            Assert.That(_cd.Medium, Is.Null, "the disc came out with the tray");
            Assert.That(_cd.TrayOpen, Is.True);
            AssertCheckCondition(Packet(Cdb(0x00)), 0x2, 0x3A, 0x00);

            AssertGood(Packet(Cdb(0x1B, 0, 0, 0, 0x03)));
            Assert.That(_cd.TrayOpen, Is.False, "LoEj with Start closes the tray");
        }

        [Test]
        public void StartStopUnit_StartWithNoDisc_IsNotReady()
        {
            _cd.EjectMedium();
            AssertCheckCondition(Packet(Cdb(0x1B, 0, 0, 0, 0x01)), 0x2, 0x3A, 0x00);
        }

        [Test]
        public void Prevent_StopsTheEjectCommandAndTheButton_AllowLetsThemWork()
        {
            AssertGood(Packet(Cdb(0x1E, 0, 0, 0, 0x01)));
            Assert.That(_cd.MediumRemovalPrevented, Is.True);

            AssertCheckCondition(Packet(Cdb(0x1B, 0, 0, 0, 0x02)), 0x2, 0x53, 0x02);
            Assert.That(_cd.Medium, Is.SameAs(_disc), "the disc stays in");
            Assert.That(_cd.EjectMedium(), Is.False, "the eject button does nothing while locked (Table 84)");

            PacketResult page = Packet(Cdb(0x5A, 0, 0x2A, 0, 0, 0, 0, 0, 0xFF));
            Assert.That(page.Data[8 + 6] & 0x02, Is.EqualTo(0x02), "capabilities page: Lock State 1");

            AssertGood(Packet(Cdb(0x1E, 0, 0, 0, 0x00)));
            Assert.That(_cd.EjectMedium(), Is.True);
            Assert.That(_cd.Medium, Is.Null);
        }

        [Test]
        public void HardReset_ReleasesThePrevent()
        {
            AssertGood(Packet(Cdb(0x1E, 0, 0, 0, 0x01)));
            _bus.Reset();
            Assert.That(_cd.MediumRemovalPrevented, Is.False, "a hard reset ends the prevention (10.8.11)");
        }

        [Test]
        public void SoftReset_KeepsThePrevent()
        {
            AssertGood(Packet(Cdb(0x1E, 0, 0, 0, 0x01)));
            _bus.WriteDeviceControl(0x04);
            _bus.WriteDeviceControl(0x00);
            Assert.That(_cd.MediumRemovalPrevented, Is.True);
        }

        // ── SEEK, STOP PLAY/SCAN, MECHANISM STATUS ───────────────────────────────

        [Test]
        public void Seek_InRange_IsGood_AndMovesTheHead()
        {
            AssertGood(Packet(Cdb(0x2B, 0, 0, 0, 0, 77)));
            PacketResult mech = Packet(Cdb(0xBD, 0, 0, 0, 0, 0, 0, 0, 0, 8));
            AssertGood(mech);
            Assert.That((mech.Data[2] << 16) | (mech.Data[3] << 8) | mech.Data[4], Is.EqualTo(77), "current LBA");
            Assert.That(mech.Status & 0x10, Is.EqualTo(0x10), "DSC: the seek is complete");
        }

        [Test]
        public void Seek_OffTheDisc_IsOutOfRange()
        {
            AssertCheckCondition(Packet(Cdb(0x2B, 0, 0, 0, 0x01, 0x90)), 0x5, 0x21, 0x00);
        }

        [Test]
        public void StopPlayScan_WithNothingPlaying_IsGood()
        {
            AssertGood(Packet(Cdb(0x4E)));
        }

        [Test]
        public void MechanismStatus_ReturnsTheHeaderWithNoSlotTables()
        {
            Packet(Read10(12, 2));
            PacketResult r = Packet(Cdb(0xBD, 0, 0, 0, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(8));
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0, 0, 0, 0, 13, 0, 0, 0 }), "last block read was 13; no slots");
        }

        [Test]
        public void MechanismStatus_AllocationThatCutsTheHeader_IsParameterListLengthError()
        {
            AssertCheckCondition(Packet(Cdb(0xBD, 0, 0, 0, 0, 0, 0, 0, 0, 4)), 0x5, 0x1A, 0x00);
        }

        [Test]
        public void MechanismStatus_AllocationZero_IsGoodWithNoData()
        {
            PacketResult r = Packet(Cdb(0xBD, 0, 0, 0, 0, 0, 0, 0, 0, 0));
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(0));
        }

        // ── READ TOC (SFF-8020i 10.8.19) ────────────────────────────────────────

        [Test]
        public void ReadToc_Format0_Lba()
        {
            PacketResult r = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[]
            {
                0x00, 0x12, 0x01, 0x01,
                0x00, 0x14, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00,
                0x00, 0x14, 0xAA, 0x00, 0x00, 0x00, 0x01, 0x90,
            }));
        }

        [Test]
        public void ReadToc_Format0_Msf()
        {
            PacketResult r = Packet(Cdb(0x43, 0x02, 0, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[]
            {
                0x00, 0x12, 0x01, 0x01,
                0x00, 0x14, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00,
                0x00, 0x14, 0xAA, 0x00, 0x00, 0x00, 0x07, 25,
            }), "track 1 at 00:02:00, lead-out at block 400 = 00:07:25");
        }

        [Test]
        public void ReadToc_StartingTrackAAh_ReturnsOnlyTheLeadOut()
        {
            PacketResult r = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0xAA, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0x00, 0x0A, 0x01, 0x01, 0x00, 0x14, 0xAA, 0x00, 0x00, 0x00, 0x01, 0x90 }));
        }

        [Test]
        public void ReadToc_StartingTrackNotOnTheDisc_IsInvalidField()
        {
            AssertCheckCondition(Packet(Cdb(0x43, 0, 0, 0, 0, 0, 2, 0, 0xFF)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ReadToc_AllocationTruncates_LengthNotAdjusted()
        {
            PacketResult r = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0, 0, 6));
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0x00, 0x12, 0x01, 0x01, 0x00, 0x14 }));
        }

        [Test]
        public void ReadToc_Format1_SessionInformation()
        {
            PacketResult r = Packet(Cdb(0x43, 0, 0x01, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0x00, 0x0A, 0x01, 0x01, 0x00, 0x14, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 }));
        }

        [Test]
        public void ReadToc_FormatInByte9_IsUsedWhenByte2IsZero()
        {
            PacketResult r = Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0x40));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(12), "format 01b from byte 9");
            Assert.That(r.Data[1], Is.EqualTo((byte)0x0A));
        }

        [Test]
        public void ReadToc_Format2_FullToc()
        {
            PacketResult r = Packet(Cdb(0x43, 0, 0x02, 0, 0, 0, 0, 0, 0xFF));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[]
            {
                0x00, 0x2E, 0x01, 0x01,
                0x01, 0x14, 0x00, 0xA0, 0, 0, 0, 0, 0x01, 0x00, 0x00,
                0x01, 0x14, 0x00, 0xA1, 0, 0, 0, 0, 0x01, 0x00, 0x00,
                0x01, 0x14, 0x00, 0xA2, 0, 0, 0, 0, 0x00, 0x07, 25,
                0x01, 0x14, 0x00, 0x01, 0, 0, 0, 0, 0x00, 0x02, 0x00,
            }));
        }

        [Test]
        public void ReadToc_NoDisc_IsNotReady()
        {
            _cd.EjectMedium();
            AssertCheckCondition(Packet(Cdb(0x43, 0, 0, 0, 0, 0, 0, 0, 0xFF)), 0x2, 0x3A, 0x00);
        }

        // ── READ HEADER, READ SUB-CHANNEL ────────────────────────────────────────

        [Test]
        public void ReadHeader_Lba_And_Msf()
        {
            PacketResult lba = Packet(Cdb(0x44, 0, 0, 0, 0, 100, 0, 0, 8));
            AssertGood(lba);
            Assert.That(lba.Data, Is.EqualTo(new byte[] { 0x01, 0, 0, 0, 0, 0, 0, 100 }), "Mode 1, block 100");

            PacketResult msf = Packet(Cdb(0x44, 0x02, 0, 0, 0, 100, 0, 0, 8));
            AssertGood(msf);
            Assert.That(msf.Data, Is.EqualTo(new byte[] { 0x01, 0, 0, 0, 0, 0, 3, 25 }), "block 100 = 00:03:25");
        }

        [Test]
        public void ReadHeader_OffTheDisc_IsOutOfRange()
        {
            AssertCheckCondition(Packet(Cdb(0x44, 0, 0, 0, 0x01, 0x90, 0, 0, 8)), 0x5, 0x21, 0x00);
        }

        [Test]
        public void ReadSubChannel_CurrentPosition_Lba_And_Msf()
        {
            Packet(Read10(10, 1));

            PacketResult lba = Packet(Cdb(0x42, 0, 0x40, 0x01, 0, 0, 0, 0, 16));
            AssertGood(lba);
            Assert.That(lba.Data, Is.EqualTo(new byte[] { 0, 0x00, 0, 12, 0x01, 0x14, 0x01, 0x01, 0, 0, 0, 10, 0, 0, 0, 10 }));

            PacketResult msf = Packet(Cdb(0x42, 0x02, 0x40, 0x01, 0, 0, 0, 0, 16));
            AssertGood(msf);
            Assert.That(msf.Data, Is.EqualTo(new byte[] { 0, 0x00, 0, 12, 0x01, 0x14, 0x01, 0x01, 0, 0, 2, 10, 0, 0, 0, 10 }),
                "absolute 00:02:10, track relative 00:00:10");
        }

        [Test]
        public void ReadSubChannel_SubQZero_ReturnsTheHeaderOnly()
        {
            PacketResult r = Packet(Cdb(0x42, 0, 0x00, 0x01, 0, 0, 0, 0, 16));
            AssertGood(r);
            Assert.That(r.Data, Is.EqualTo(new byte[] { 0, 0x00, 0, 0 }));
        }

        [Test]
        public void ReadSubChannel_MediaCatalogueNumber_IsNotValid()
        {
            PacketResult r = Packet(Cdb(0x42, 0, 0x40, 0x02, 0, 0, 0, 0, 24));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(24));
            Assert.That(r.Data[3], Is.EqualTo((byte)20));
            Assert.That(r.Data[4], Is.EqualTo((byte)0x02));
            Assert.That(r.Data[8] & 0x80, Is.EqualTo(0), "MCVal clear: the image has no catalogue number");
        }

        [Test]
        public void ReadSubChannel_Isrc_Track1_IsNotValid()
        {
            PacketResult r = Packet(Cdb(0x42, 0, 0x40, 0x03, 0, 0, 1, 0, 24));
            AssertGood(r);
            Assert.That(r.Data[4], Is.EqualTo((byte)0x03));
            Assert.That(r.Data[8] & 0x80, Is.EqualTo(0), "TCVal clear");
        }

        [TestCase((byte)0x03, (byte)2, TestName = "ReadSubChannel_IsrcTrackNotOnTheDisc_IsInvalidField")]
        [TestCase((byte)0x01, (byte)1, TestName = "ReadSubChannel_TrackGivenForCurrentPosition_IsInvalidField")]
        [TestCase((byte)0x00, (byte)0, TestName = "ReadSubChannel_ReservedFormat_IsInvalidField")]
        public void ReadSubChannel_BadField_IsInvalidField(byte format, byte track)
        {
            AssertCheckCondition(Packet(Cdb(0x42, 0, 0x40, format, 0, 0, track, 0, 24)), 0x5, 0x24, 0x00);
        }

        // ── READ CD, READ CD MSF (SFF-8020i 10.8.15, 10.8.16) ───────────────────

        [Test]
        public void ReadCd_UserData_ReturnsTheBlocks()
        {
            PacketResult r = Packet(Cdb(0xBE, 0, 0, 0, 0, 8, 0, 0, 2, 0x10, 0));
            AssertGood(r);
            AssertBlockData(r.Data, 8, 2);
        }

        [Test]
        public void ReadCd_Mode1ExpectedType_IsTaken()
        {
            PacketResult r = Packet(Cdb(0xBE, 0x08, 0, 0, 0, 8, 0, 0, 1, 0x10, 0));
            AssertGood(r);
            AssertBlockData(r.Data, 8, 1);
        }

        [Test]
        public void ReadCd_UserDataWithC2Flags_AddsZeroFlagBytes()
        {
            PacketResult r = Packet(Cdb(0xBE, 0, 0, 0, 0, 8, 0, 0, 2, 0x12, 0));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(2 * (2048 + 294)));
            for (int b = 0; b < 2; b++)
            {
                int start = b * (2048 + 294);
                for (int i = 0; i < 2048; i++)
                {
                    Assert.That(r.Data[start + i], Is.EqualTo(RamCdRomMedium.PatternByte((uint)(8 + b), i)));
                }
                for (int i = 2048; i < 2048 + 294; i++)
                {
                    Assert.That(r.Data[start + i], Is.EqualTo((byte)0), "C2 pointers are zero: the drive reports none (10.8.15 Table 96)");
                }
            }
        }

        [Test]
        public void ReadCd_UserDataWithBlockErrorFlags_Adds296Bytes()
        {
            PacketResult r = Packet(Cdb(0xBE, 0, 0, 0, 0, 8, 0, 0, 1, 0x14, 0));
            AssertGood(r);
            Assert.That(r.Data.Length, Is.EqualTo(2048 + 296));
        }

        [TestCase((byte)0xF8, TestName = "ReadCd_SyncHeadersUserDataEdc_IsInvalidField")]
        [TestCase((byte)0xB0, TestName = "ReadCd_SyncHeaderUserData_IsInvalidField")]
        [TestCase((byte)0x30, TestName = "ReadCd_HeaderAndUserData_IsInvalidField")]
        [TestCase((byte)0x18, TestName = "ReadCd_UserDataAndEdc_IsInvalidField")]
        [TestCase((byte)0x20, TestName = "ReadCd_HeaderOnly_IsInvalidField")]
        [TestCase((byte)0x16, TestName = "ReadCd_ReservedErrorFlags_IsInvalidField")]
        [TestCase((byte)0x02, TestName = "ReadCd_ErrorFlagsWithoutUserData_IsInvalidField")]
        public void ReadCd_FieldsAnImageCannotGive_AreInvalidField(byte flags)
        {
            AssertCheckCondition(Packet(Cdb(0xBE, 0, 0, 0, 0, 8, 0, 0, 1, flags, 0)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ReadCd_SubChannelData_IsInvalidField()
        {
            AssertCheckCondition(Packet(Cdb(0xBE, 0, 0, 0, 0, 8, 0, 0, 1, 0x10, 0x02)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ReadCd_ExpectedTypeCdda_IsIllegalModeForThisTrack()
        {
            AssertCheckCondition(Packet(Cdb(0xBE, 0x04, 0, 0, 0, 8, 0, 0, 1, 0x10, 0)), 0x5, 0x64, 0x00);
        }

        [Test]
        public void ReadCd_AllFlagsClear_IsGoodWithNoData()
        {
            PacketResult r = Packet(Cdb(0xBE, 0, 0, 0, 0, 8, 0, 0, 1, 0x00, 0));
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(0));
        }

        [Test]
        public void ReadCdMsf_ReadsFromStartUpToEnd()
        {
            PacketResult r = Packet(Cdb(0xB9, 0, 0, 0, 2, 5, 0, 2, 7, 0x10, 0));
            AssertGood(r);
            AssertBlockData(r.Data, 5, 2);
        }

        [Test]
        public void ReadCdMsf_StartEqualsEnd_IsGoodWithNoData()
        {
            PacketResult r = Packet(Cdb(0xB9, 0, 0, 0, 2, 5, 0, 2, 5, 0x10, 0));
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(0));
        }

        [Test]
        public void ReadCdMsf_StartAfterEnd_IsIllegalRequest()
        {
            AssertCheckCondition(Packet(Cdb(0xB9, 0, 0, 0, 2, 9, 0, 2, 5, 0x10, 0)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ReadCdMsf_BeforeTrack1_IsOutOfRange()
        {
            AssertCheckCondition(Packet(Cdb(0xB9, 0, 0, 0, 1, 74, 0, 2, 5, 0x10, 0)), 0x5, 0x21, 0x00);
        }

        // ── MODE SENSE(10), MODE SELECT(10) (SFF-8020i 10.8.4 to 10.8.6) ────────

        [Test]
        public void ModeSense_AllPages_CurrentValues()
        {
            PacketResult r = Packet(Cdb(0x5A, 0, 0x3F, 0, 0, 0, 0, 0x01, 0x00));
            AssertGood(r);
            byte[] d = r.Data;
            Assert.That(d.Length, Is.EqualTo(60));
            Assert.That((d[0] << 8) | d[1], Is.EqualTo(58), "mode data length");
            Assert.That(d[2], Is.EqualTo((byte)0x01), "medium type 01h: data only (Table 59)");
            Assert.That(Slice(d, 8, 8), Is.EqualTo(new byte[] { 0x01, 0x06, 0x00, 0x00, 0, 0, 0, 0 }), "read error recovery page");
            Assert.That(Slice(d, 16, 8), Is.EqualTo(new byte[] { 0x0D, 0x06, 0x00, 0x00, 0x00, 0x3C, 0x00, 0x4B }), "CD-ROM page");
            Assert.That(Slice(d, 24, 16), Is.EqualTo(new byte[] { 0x0E, 0x0E, 0x04, 0, 0, 0, 0x00, 0x4B, 0x01, 0xFF, 0x02, 0xFF, 0, 0, 0, 0 }), "audio control page");
            Assert.That(Slice(d, 40, 20), Is.EqualTo(new byte[] { 0x2A, 0x12, 0, 0, 0x30, 0x03, 0x29, 0, 0x02, 0xC2, 0, 0, 0, 0, 0x02, 0xC2, 0, 0, 0, 0 }),
                "capabilities page: byte 4 reads Mode 2 Form 1 and Form 2, byte 5 reads CD-DA with READ CD, accurately");
        }

        [Test]
        public void ModeSense_ChangeableValues_MarkTheFieldsTheHostMaySet()
        {
            PacketResult r = Packet(Cdb(0x5A, 0, 0x7F, 0, 0, 0, 0, 0x01, 0x00));
            AssertGood(r);
            byte[] d = r.Data;
            Assert.That(Slice(d, 8, 8), Is.EqualTo(new byte[] { 0x01, 0x06, 0x37, 0xFF, 0, 0, 0, 0 }));
            Assert.That(Slice(d, 16, 8), Is.EqualTo(new byte[] { 0x0D, 0x06, 0x00, 0x0F, 0, 0, 0, 0 }));
            Assert.That(Slice(d, 24, 16), Is.EqualTo(new byte[] { 0x0E, 0x0E, 0x02, 0, 0, 0, 0, 0, 0x0F, 0xFF, 0x0F, 0xFF, 0, 0, 0, 0 }));
            Assert.That(Slice(d, 40, 2), Is.EqualTo(new byte[] { 0x2A, 0x12 }));
            for (int i = 42; i < 60; i++)
            {
                Assert.That(d[i], Is.EqualTo((byte)0), $"capabilities byte {i - 40} is not changeable");
            }
        }

        [Test]
        public void ModeSense_SavedValues_AreNotSupported()
        {
            AssertCheckCondition(Packet(Cdb(0x5A, 0, 0xC1, 0, 0, 0, 0, 0, 0xFF)), 0x5, 0x39, 0x00);
        }

        [Test]
        public void ModeSense_UnknownPage_IsInvalidField()
        {
            AssertCheckCondition(Packet(Cdb(0x5A, 0, 0x05, 0, 0, 0, 0, 0, 0xFF)), 0x5, 0x24, 0x00);
        }

        [Test]
        public void ModeSense_AllocationTruncates_ModeDataLengthNotAdjusted()
        {
            PacketResult r = Packet(Cdb(0x5A, 0, 0x01, 0, 0, 0, 0, 0, 10));
            Assert.That(r.Data.Length, Is.EqualTo(10));
            Assert.That((r.Data[0] << 8) | r.Data[1], Is.EqualTo(14), "8-byte header plus 8-byte page, less the 2 length bytes");
        }

        [Test]
        public void ModeSelect_ChangesTheErrorRecoveryPage()
        {
            byte[] list = { 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x06, 0x01, 0x05, 0, 0, 0, 0 };
            PacketResult r = Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, (byte)list.Length), dataOut: list);
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(1));
            Assert.That(r.BlockSizes[0], Is.EqualTo(list.Length));
            Assert.That(r.BlockReasons[0], Is.EqualTo(0x00), "I/O=0, C/D=0 for data from the host");

            PacketResult sense = Packet(Cdb(0x5A, 0, 0x01, 0, 0, 0, 0, 0, 0xFF));
            Assert.That(Slice(sense.Data, 8, 8), Is.EqualTo(new byte[] { 0x01, 0x06, 0x01, 0x05, 0, 0, 0, 0 }));

            PacketResult defaults = Packet(Cdb(0x5A, 0, 0x81, 0, 0, 0, 0, 0, 0xFF));
            Assert.That(Slice(defaults.Data, 8, 8), Is.EqualTo(new byte[] { 0x01, 0x06, 0x00, 0x00, 0, 0, 0, 0 }), "default values unchanged");
        }

        [Test]
        public void ModeSelect_ChangingAFixedField_IsInvalidFieldInParameterList_AndChangesNothing()
        {
            byte[] list =
            {
                0, 0, 0, 0, 0, 0, 0, 0,
                0x01, 0x06, 0x01, 0x05, 0, 0, 0, 0,
                0x0D, 0x06, 0x00, 0x00, 0x00, 0x3D, 0x00, 0x4B,
            };
            AssertCheckCondition(Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, (byte)list.Length), dataOut: list), 0x5, 0x26, 0x00);
            PacketResult sense = Packet(Cdb(0x5A, 0, 0x01, 0, 0, 0, 0, 0, 0xFF));
            Assert.That(Slice(sense.Data, 8, 8), Is.EqualTo(new byte[] { 0x01, 0x06, 0x00, 0x00, 0, 0, 0, 0 }), "page 01h was not changed either");
        }

        [Test]
        public void ModeSelect_WrongPageLength_IsInvalidFieldInParameterList()
        {
            byte[] list = { 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x0A, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            AssertCheckCondition(Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, (byte)list.Length), dataOut: list), 0x5, 0x26, 0x00);
        }

        [Test]
        public void ModeSelect_ErrorRecoveryValueNotInTable66_IsInvalidFieldInParameterList()
        {
            byte[] list = { 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x06, 0x02, 0x00, 0, 0, 0, 0 };
            AssertCheckCondition(Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, (byte)list.Length), dataOut: list), 0x5, 0x26, 0x00);
        }

        [Test]
        public void ModeSelect_ListThatCutsAPage_IsParameterListLengthError()
        {
            byte[] list = { 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x06, 0x01, 0x05 };
            AssertCheckCondition(Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, (byte)list.Length), dataOut: list), 0x5, 0x1A, 0x00);
        }

        [Test]
        public void ModeSelect_SavePages_IsInvalidFieldInCommandPacket()
        {
            byte[] list = { 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x06, 0x01, 0x05, 0, 0, 0, 0 };
            PacketResult r = Packet(Cdb(0x55, 0x11, 0, 0, 0, 0, 0, 0, (byte)list.Length), dataOut: list);
            AssertCheckCondition(r, 0x5, 0x24, 0x00);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(0), "the packet is refused before any data moves");
        }

        [Test]
        public void ModeSelect_ParameterListLengthZero_IsGood()
        {
            AssertGood(Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, 0)));
        }

        [Test]
        public void ModeSelect_SplitAcrossDrqBlocks_IsTaken()
        {
            byte[] list = { 0, 0, 0, 0, 0, 0, 0, 0, 0x0E, 0x0E, 0x06, 0, 0, 0, 0x00, 0x4B, 0x02, 0x80, 0x01, 0x40, 0, 0, 0, 0 };
            PacketResult r = Packet(Cdb(0x55, 0x10, 0, 0, 0, 0, 0, 0, (byte)list.Length), byteCountLimit: 10, dataOut: list);
            AssertGood(r);
            Assert.That(r.BlockSizes.Count, Is.EqualTo(3));
            PacketResult sense = Packet(Cdb(0x5A, 0, 0x0E, 0, 0, 0, 0, 0, 0xFF));
            Assert.That(Slice(sense.Data, 8, 16), Is.EqualTo(new byte[] { 0x0E, 0x0E, 0x06, 0, 0, 0, 0x00, 0x4B, 0x02, 0x80, 0x01, 0x40, 0, 0, 0, 0 }));
        }

        // ── Commands the drive does not have (SFF-8020i Table 37, optional) ─────

        [TestCase((byte)0x45, TestName = "PlayAudio_IsInvalidOperationCode")]
        [TestCase((byte)0x47, TestName = "PlayAudioMsf_IsInvalidOperationCode")]
        [TestCase((byte)0x4B, TestName = "PauseResume_IsInvalidOperationCode")]
        [TestCase((byte)0xBA, TestName = "Scan_IsInvalidOperationCode")]
        [TestCase((byte)0xA6, TestName = "LoadUnloadCd_IsInvalidOperationCode")]
        [TestCase((byte)0xBC, TestName = "PlayCd_IsInvalidOperationCode")]
        [TestCase((byte)0x0A, TestName = "Write6_IsInvalidOperationCode")]
        public void OptionalOrUnknownPacketCommand_IsInvalidOperationCode(byte opcode)
        {
            PacketResult r = Packet(Cdb(opcode));
            Assert.That(r.Error, Is.EqualTo((byte)0x54), "ILLEGAL REQUEST with ABRT: the command code is invalid (8.21.6)");
            AssertCheckCondition(r, 0x5, 0x20, 0x00);
        }

        // ── The image medium ─────────────────────────────────────────────────────

        [Test]
        public void StreamMedium_ReadsTheBlocksOfTheStream()
        {
            byte[] image = new byte[3 * 2048];
            image[2048] = 0xAB;
            image[(2 * 2048) + 2047] = 0xCD;
            using StreamCdRomMedium medium = new StreamCdRomMedium(new MemoryStream(image), ownsStream: true);
            Assert.That(medium.BlockCount, Is.EqualTo(3u));
            byte[] block = new byte[2048];
            medium.ReadBlock(1, block);
            Assert.That(block[0], Is.EqualTo((byte)0xAB));
            medium.ReadBlock(2, block);
            Assert.That(block[2047], Is.EqualTo((byte)0xCD));
            Assert.Throws<ArgumentOutOfRangeException>(() => medium.ReadBlock(3, block));
        }

        [Test]
        public void StreamMedium_LengthNotAWholeNumberOfBlocks_IsRefused()
        {
            Assert.Throws<ArgumentException>(() => new StreamCdRomMedium(new MemoryStream(new byte[2049]), ownsStream: true));
            Assert.Throws<ArgumentException>(() => new StreamCdRomMedium(new MemoryStream(new byte[0]), ownsStream: true));
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        private sealed class PacketResult
        {
            public byte[] Data = System.Array.Empty<byte>();
            public List<int> BlockSizes = new List<int>();
            public List<int> BlockReasons = new List<int>();
            public List<bool> BlockInterrupts = new List<bool>();
            public byte Status;
            public byte Error;
            public int Reason;
            public bool InterruptAtEnd;
        }

        private struct AtaCommandResult
        {
            public byte Status;
            public byte Error;
            public bool Interrupt;
        }

        private void ClockBusy() => _bus.Clock(new SchedulerTick(0, 0, AtapiCdRomDevice.CommandBusyClocks));

        // Issue TEST UNIT READY until it is good; returns how many unit attentions it met.
        private int ClearUnitAttention()
        {
            int checks = 0;
            for (int i = 0; i < 4; i++)
            {
                PacketResult r = Packet(Cdb(0x00));
                if ((r.Status & 0x01) == 0)
                {
                    return checks;
                }
                Assert.That(r.Error >> 4, Is.EqualTo(0x6), "only unit attention is expected here");
                checks++;
            }
            Assert.Fail("the unit attention did not clear");
            return checks;
        }

        private AtaCommandResult AtaCommandNoData(byte command)
        {
            _bus.WriteRegister(AtaRegister.DriveHead, (byte)(_cdId << 4));
            _bus.WriteRegister(AtaRegister.Command, command);
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Busy, Is.EqualTo(AtaStatus.Busy), "BSY at once");
            ClockBusy();
            AtaCommandResult r;
            r.Interrupt = _bus.Interrupt;
            r.Error = _bus.ReadRegister(AtaRegister.Error);
            r.Status = _bus.ReadRegister(AtaRegister.Status);
            Assert.That(r.Status & 0x88, Is.EqualTo(0), "BSY and DRQ clear at completion");
            return r;
        }

        private void StartPacketAndSendCdb(byte[] cdb, int byteCountLimit, byte features = 0)
        {
            _bus.WriteRegister(AtaRegister.Features, features);
            _bus.WriteRegister(AtaRegister.LbaMid, (byte)byteCountLimit);
            _bus.WriteRegister(AtaRegister.LbaHigh, (byte)(byteCountLimit >> 8));
            _bus.WriteRegister(AtaRegister.DriveHead, (byte)(_cdId << 4));
            _bus.WriteRegister(AtaRegister.Command, 0xA0);
            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Busy), "BSY right after the PACKET command");
            ClockBusy();

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & (AtaStatus.Busy | AtaStatus.DataRequest), Is.EqualTo(AtaStatus.DataRequest), "ready for the packet");
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount) & 0x03, Is.EqualTo(0x01), "C/D=1 I/O=0");

            for (int i = 0; i < 6; i++)
            {
                _bus.WriteData((ushort)(cdb[i * 2] | (cdb[(i * 2) + 1] << 8)));
            }
            Assert.That((AtaStatus)_bus.ReadAltStatus() & (AtaStatus.Busy | AtaStatus.DataRequest), Is.EqualTo(AtaStatus.Busy),
                "BSY after the packet");
            ClockBusy();
        }

        private PacketResult Packet(byte[] cdb, int byteCountLimit = 0xFFFE, byte[]? dataOut = null, byte features = 0)
        {
            StartPacketAndSendCdb(cdb, byteCountLimit, features);

            PacketResult result = new PacketResult();
            List<byte> data = new List<byte>();
            int outPos = 0;
            for (int guard = 0; guard < 10000; guard++)
            {
                AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
                Assert.That(status & AtaStatus.Busy, Is.EqualTo((AtaStatus)0), "not busy between blocks");
                if ((status & AtaStatus.DataRequest) != 0)
                {
                    int reason = _bus.ReadRegister(AtaRegister.SectorCount) & 0x07;
                    result.BlockInterrupts.Add(_bus.Interrupt);
                    _bus.ReadRegister(AtaRegister.Status);
                    int count = _bus.ReadRegister(AtaRegister.LbaMid) | (_bus.ReadRegister(AtaRegister.LbaHigh) << 8);
                    result.BlockSizes.Add(count);
                    result.BlockReasons.Add(reason);
                    Assert.That(count, Is.GreaterThan(0), "a DRQ block is never empty");
                    Assert.That(count, Is.LessThanOrEqualTo(byteCountLimit == 0xFFFF ? 0xFFFE : byteCountLimit), "within the limit");
                    int words = (count + 1) / 2;
                    if (reason == 0x02)
                    {
                        for (int w = 0; w < words; w++)
                        {
                            ushort word = _bus.ReadData();
                            data.Add((byte)word);
                            if ((w * 2) + 1 < count)
                            {
                                data.Add((byte)(word >> 8));
                            }
                        }
                    }
                    else if (reason == 0x00)
                    {
                        Assert.That(dataOut, Is.Not.Null, "the drive asked for data the test has not got");
                        for (int w = 0; w < words; w++)
                        {
                            byte lo = outPos < dataOut!.Length ? dataOut[outPos] : (byte)0;
                            byte hi = outPos + 1 < dataOut.Length ? dataOut[outPos + 1] : (byte)0;
                            outPos += 2;
                            _bus.WriteData((ushort)(lo | (hi << 8)));
                        }
                    }
                    else
                    {
                        Assert.Fail($"unexpected interrupt reason {reason} with DRQ");
                    }
                    continue;
                }

                result.InterruptAtEnd = _bus.Interrupt;
                result.Reason = _bus.ReadRegister(AtaRegister.SectorCount) & 0x07;
                result.Error = _bus.ReadRegister(AtaRegister.Error);
                result.Status = _bus.ReadRegister(AtaRegister.Status);
                Assert.That(result.InterruptAtEnd, Is.True, "INTRQ at completion");
                Assert.That(result.Reason, Is.EqualTo(0x03), "I/O=1, C/D=1 at completion");
                Assert.That(result.Status & 0x40, Is.EqualTo(0x40), "DRDY at completion");
                result.Data = data.ToArray();
                return result;
            }
            Assert.Fail("the command did not complete");
            return result;
        }

        private byte[] RequestSense(byte allocation)
        {
            PacketResult r = Packet(Cdb(0x03, 0, 0, 0, allocation));
            AssertGood(r);
            return r.Data;
        }

        private static void AssertGood(PacketResult r)
        {
            Assert.That(r.Status & 0x01, Is.EqualTo(0), $"good status expected; Error register was {r.Error:X2}h");
            Assert.That(r.Error, Is.EqualTo((byte)0));
        }

        private void AssertCheckCondition(PacketResult r, int key, byte asc, byte ascq)
        {
            Assert.That(r.Status & 0x01, Is.EqualTo(0x01), "CHK set");
            Assert.That(r.Error >> 4, Is.EqualTo(key), "sense key in Error bits 7-4");
            byte[] sense = RequestSense(18);
            Assert.That(sense[2] & 0x0F, Is.EqualTo(key), "sense key");
            Assert.That(sense[12], Is.EqualTo(asc), "additional sense code");
            Assert.That(sense[13], Is.EqualTo(ascq), "additional sense code qualifier");
        }

        private void AssertPacketSignature(byte driveHead)
        {
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount), Is.EqualTo((byte)0x01), "signature sector count");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaLow), Is.EqualTo((byte)0x01), "signature sector number");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaMid), Is.EqualTo((byte)0x14), "signature cylinder low");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaHigh), Is.EqualTo((byte)0xEB), "signature cylinder high");
            Assert.That(_bus.ReadRegister(AtaRegister.DriveHead), Is.EqualTo(driveHead), "signature device/head");
        }

        private static void AssertBlockData(byte[] data, uint firstLba, int blocks)
        {
            Assert.That(data.Length, Is.EqualTo(blocks * 2048), "data length");
            for (int b = 0; b < blocks; b++)
            {
                for (int i = 0; i < 2048; i++)
                {
                    byte expected = RamCdRomMedium.PatternByte((uint)(firstLba + b), i);
                    if (data[(b * 2048) + i] != expected)
                    {
                        Assert.Fail($"block {firstLba + b} byte {i}: {data[(b * 2048) + i]:X2}h, expected {expected:X2}h");
                    }
                }
            }
        }

        private static byte[] Cdb(params byte[] bytes)
        {
            byte[] cdb = new byte[12];
            System.Array.Copy(bytes, cdb, bytes.Length);
            return cdb;
        }

        private static byte[] Read10(uint lba, int blocks)
            => Cdb(0x28, 0, (byte)(lba >> 24), (byte)(lba >> 16), (byte)(lba >> 8), (byte)lba, 0, (byte)(blocks >> 8), (byte)blocks);

        private static byte[] Slice(byte[] data, int start, int length)
        {
            byte[] part = new byte[length];
            System.Array.Copy(data, start, part, 0, length);
            return part;
        }

        private static string DecodeAtaString(ushort[] id, int wordIndex, int wordLength)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(wordLength * 2);
            for (int i = 0; i < wordLength; i++)
            {
                ushort w = id[wordIndex + i];
                sb.Append((char)(w >> 8));
                sb.Append((char)(w & 0xFF));
            }
            return sb.ToString();
        }
    }
}
