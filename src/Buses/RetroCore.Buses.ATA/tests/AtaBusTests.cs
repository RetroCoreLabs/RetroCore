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
    /// Task-file + PIO behaviour of <see cref="AtaBus"/> driven through a
    /// RAM-backed <see cref="RamAtaDevice"/> — IDENTIFY, READ / WRITE SECTORS in
    /// LBA mode, multi-sector transfers, master/slave select, interrupt handshake
    /// and command abort.
    /// </summary>
    [TestFixture]
    [Category("ATA")]
    public class AtaBusTests
    {
        // A drive is busy for AtaDevice.CommandBusyClocks channel clocks after a command is
        // written and carries it out only then (X3T10 791D Revision 4c, §7.2.13 and §9: BSY
        // is set within 400 ns of the Command-register write). Each command write below is
        // therefore followed by the clocks that let the busy time pass. Until 2026-11-08 the
        // model ran the command inside the write and these tests read the result at once.
        private AtaBus _bus = null!;
        private RamAtaDevice _master = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new AtaBus();
            _master = new RamAtaDevice(new TestAtaConfig(), 0);
            _bus.AttachDevice(_master, 0);
            _bus.Reset();
        }

        // Set up the task file for an LBA28 transfer on the master and issue the
        // command.
        private void IssueLbaCommand(AtaCommand command, uint lba, byte sectorCount, int deviceId = 0)
        {
            _bus.WriteRegister(AtaRegister.SectorCount, sectorCount);
            _bus.WriteRegister(AtaRegister.LbaLow, (byte)(lba & 0xFF));
            _bus.WriteRegister(AtaRegister.LbaMid, (byte)((lba >> 8) & 0xFF));
            _bus.WriteRegister(AtaRegister.LbaHigh, (byte)((lba >> 16) & 0xFF));
            _bus.WriteRegister(AtaRegister.DriveHead,
                (byte)(0x40 | (int)((lba >> 24) & 0x0F) | (deviceId << 4)));
            _bus.WriteRegister(AtaRegister.Command, (byte)command);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
        }

        [Test]
        public void IdentifyDevice_ReportsModelAndCapacity()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);   // select master, LBA
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.IdentifyDevice);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            // DRQ asserted, interrupt raised.
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest,
                Is.EqualTo(AtaStatus.DataRequest), "IDENTIFY should assert DRQ");
            Assert.That(_bus.Interrupt, Is.True, "IDENTIFY should raise the interrupt");

            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++) id[i] = _bus.ReadData();

            // Word 49 bit 9 = LBA supported.
            Assert.That(id[49] & 0x0200, Is.Not.Zero, "IDENTIFY word 49 should advertise LBA");

            // Words 60-61 = total LBA28 sectors.
            uint totalSectors = (uint)(id[60] | (id[61] << 16));
            Assert.That(totalSectors, Is.EqualTo(128u));

            // Model string (words 27-46, byte-swapped per word).
            string model = DecodeAtaString(id, 27, 20);
            Assert.That(model.TrimEnd(), Is.EqualTo("RETROCORE TEST ATA"));
        }

        [Test]
        public void ReadSectors_Lba_ReturnsStoredData()
        {
            // Prefill LBA 5 with a known pattern.
            FillSector(_master.Storage, lba: 5, seed: 0xA0);

            IssueLbaCommand(AtaCommand.ReadSectors, lba: 5, sectorCount: 1);

            Assert.That(_bus.Interrupt, Is.True, "the first sector's data-ready should raise the interrupt");
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest,
                Is.EqualTo(AtaStatus.DataRequest));

            for (int i = 0; i < 256; i++)
            {
                ushort expected = (ushort)(SectorByte(0xA0, i * 2) | (SectorByte(0xA0, i * 2 + 1) << 8));
                Assert.That(_bus.ReadData(), Is.EqualTo(expected), $"word {i}");
            }

            // After the last word the transfer ends: DRQ drops.
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest,
                Is.EqualTo(AtaStatus.None), "DRQ should drop at end of transfer");
        }

        [Test]
        public void ReadSectors_TwoSectors_RaisesInterruptPerSector()
        {
            FillSector(_master.Storage, lba: 10, seed: 0x10);
            FillSector(_master.Storage, lba: 11, seed: 0x20);

            IssueLbaCommand(AtaCommand.ReadSectors, lba: 10, sectorCount: 2);

            // Drain sector 1.
            for (int i = 0; i < 256; i++) _bus.ReadData();
            // Crossing into sector 2 raises a fresh interrupt; verify its data.
            Assert.That(_bus.Interrupt, Is.True, "the second sector should raise a fresh interrupt");
            for (int i = 0; i < 256; i++)
            {
                ushort expected = (ushort)(SectorByte(0x20, i * 2) | (SectorByte(0x20, i * 2 + 1) << 8));
                Assert.That(_bus.ReadData(), Is.EqualTo(expected), $"sector 2 word {i}");
            }
        }

        // SET MULTIPLE MODE with a block of the given size, and the status read that
        // acknowledges its interrupt.
        private void SetMultiple(byte block)
        {
            _bus.WriteRegister(AtaRegister.SectorCount, block);
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.SetMultipleMode);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            _bus.ReadRegister(AtaRegister.Status);
        }

        [Test]
        public void ReadMultiple_TwentySectorsInBlocksOfSixteen_InterruptsOncePerBlock_AndGivesEverySector()
        {
            for (int s = 0; s < 20; s++)
            {
                FillSector(_master.Storage, lba: 40 + s, seed: (byte)(s * 7));
            }
            SetMultiple(16);
            IssueLbaCommand(AtaCommand.ReadMultiple, lba: 40, sectorCount: 20);

            int interrupts = 0;
            for (int s = 0; s < 20; s++)
            {
                if (_bus.Interrupt)
                {
                    interrupts++;
                    // The interrupt comes as a block starts: the first sector and the 17th.
                    Assert.That(s == 0 || s == 16, Is.True, "interrupt at sector " + s);
                    _bus.ReadRegister(AtaRegister.Status);
                }
                Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.DataRequest), "DRQ at sector " + s);
                for (int i = 0; i < 256; i++)
                {
                    ushort expected = (ushort)(SectorByte((byte)(s * 7), i * 2) | (SectorByte((byte)(s * 7), i * 2 + 1) << 8));
                    Assert.That(_bus.ReadData(), Is.EqualTo(expected), "sector " + s + " word " + i);
                }
            }
            Assert.That(interrupts, Is.EqualTo(2), "one block of 16 and a partial block of 4");
            Assert.That(_bus.Interrupt, Is.False, "no interrupt after the last block");
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.None));
        }

        [Test]
        public void ReadMultiple_WithoutSetMultipleMode_IsAborted()
        {
            IssueLbaCommand(AtaCommand.ReadMultiple, lba: 0, sectorCount: 2);
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
            Assert.That(_bus.ReadRegister(AtaRegister.Error) & 0x04, Is.EqualTo(0x04), "ABRT");
        }

        [Test]
        public void SetMultipleMode_AboveSixteen_IsAborted()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 32);
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.SetMultipleMode);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
        }

        [Test]
        public void WriteMultiple_SixSectorsInBlocksOfFour_InterruptsAfterEachBlock()
        {
            SetMultiple(4);
            IssueLbaCommand(AtaCommand.WriteMultiple, lba: 60, sectorCount: 6);
            Assert.That(_bus.Interrupt, Is.False, "no interrupt at the start of a write");
            int interrupts = 0;
            for (int s = 0; s < 6; s++)
            {
                for (int i = 0; i < 256; i++)
                {
                    _bus.WriteData((ushort)(SectorByte((byte)s, i * 2) | (SectorByte((byte)s, i * 2 + 1) << 8)));
                }
                if (_bus.Interrupt)
                {
                    interrupts++;
                    // After the first block (sector 4) and at the end (sector 6).
                    Assert.That(s == 3 || s == 5, Is.True, "interrupt after sector " + (s + 1));
                    _bus.ReadRegister(AtaRegister.Status);
                }
            }
            Assert.That(interrupts, Is.EqualTo(2));
            for (int b = 0; b < AtaDevice.SectorSize; b++)
            {
                Assert.That(_master.Storage[65 * AtaDevice.SectorSize + b], Is.EqualTo(SectorByte(5, b)), "byte " + b);
            }
        }

        [Test]
        public void WriteSectors_Lba_PersistsData()
        {
            IssueLbaCommand(AtaCommand.WriteSectors, lba: 3, sectorCount: 1);

            // A write does NOT interrupt at the start; it asserts DRQ for data.
            Assert.That(_bus.Interrupt, Is.False, "no interrupt at the start of a write");
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest,
                Is.EqualTo(AtaStatus.DataRequest));

            for (int i = 0; i < 256; i++)
                _bus.WriteData((ushort)(SectorByte(0x55, i * 2) | (SectorByte(0x55, i * 2 + 1) << 8)));

            // Completion interrupt, DRQ dropped, and the backing store updated.
            Assert.That(_bus.Interrupt, Is.True, "write completion should raise the interrupt");
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.None));

            for (int b = 0; b < AtaDevice.SectorSize; b++)
                Assert.That(_master.Storage[3 * AtaDevice.SectorSize + b], Is.EqualTo(SectorByte(0x55, b)), $"byte {b}");
        }

        [Test]
        public void ReadingStatus_AcknowledgesInterrupt()
        {
            IssueLbaCommand(AtaCommand.ReadVerifySectors, lba: 0, sectorCount: 1);
            Assert.That(_bus.Interrupt, Is.True);

            _bus.ReadRegister(AtaRegister.Status); // acknowledge
            Assert.That(_bus.Interrupt, Is.False, "reading Status must drop the interrupt");
        }

        [Test]
        public void MasterSlave_Select_RoutesToSelectedDevice()
        {
            RamAtaDevice slave = new RamAtaDevice(new TestAtaConfig(), 1);
            _bus.AttachDevice(slave, 1);

            FillSector(_master.Storage, lba: 0, seed: 0x11);
            FillSector(slave.Storage, lba: 0, seed: 0x99);

            // Select the slave (DEV bit = 1) and read LBA 0.
            IssueLbaCommand(AtaCommand.ReadSectors, lba: 0, sectorCount: 1, deviceId: 1);
            Assert.That(_bus.SelectedDevice, Is.SameAs(slave));

            ushort first = _bus.ReadData();
            ushort expected = (ushort)(SectorByte(0x99, 0) | (SectorByte(0x99, 1) << 8));
            Assert.That(first, Is.EqualTo(expected), "the slave's data should be returned");
        }

        [Test]
        public void UnknownCommand_AbortsWithError()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            _bus.WriteRegister(AtaRegister.Command, 0xFE); // not a modelled command
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & AtaStatus.Error, Is.EqualTo(AtaStatus.Error), "unknown command should set ERR");
            Assert.That((AtaError)_bus.ReadRegister(AtaRegister.Error) & AtaError.Aborted,
                Is.EqualTo(AtaError.Aborted), "unknown command should set ABRT");
        }

        [Test]
        public void ReadBeyondCapacity_AbortsWithIdNotFound()
        {
            IssueLbaCommand(AtaCommand.ReadSectors, lba: 200, sectorCount: 1); // > 128 sectors

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
            Assert.That((AtaError)_bus.ReadRegister(AtaRegister.Error) & AtaError.IdNotFound,
                Is.EqualTo(AtaError.IdNotFound));
        }

        /// <summary>
        /// A sector past the end is ID Not Found and nothing else: ABRT is for a drive status
        /// error or an invalid command code (X3T10 791D Revision 4c, §7.2.9).
        /// </summary>
        [Test]
        public void ReadBeyondCapacity_ErrorRegister_IsIdNotFoundOnly()
        {
            IssueLbaCommand(AtaCommand.ReadSectors, lba: 200, sectorCount: 1);

            Assert.That(_bus.ReadRegister(AtaRegister.Error), Is.EqualTo((byte)AtaError.IdNotFound));
        }

        /// <summary>
        /// READ VERIFY of sectors the drive has: success, no data, one interrupt.
        /// </summary>
        /// <param name="command">
        /// 40h (with retries) or 41h (without retries).
        /// </param>
        [TestCase(AtaCommand.ReadVerifySectors)]
        [TestCase(AtaCommand.ReadVerifySectorsNoRetry)]
        public void ReadVerify_InsideTheDrive_Succeeds(AtaCommand command)
        {
            IssueLbaCommand(command, lba: 120, sectorCount: 8); // sectors 120-127 of 128

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status, Is.EqualTo(AtaStatus.Ready | AtaStatus.SeekComplete), "no error, no DRQ");
            Assert.That(_bus.Interrupt, Is.True, "completion interrupt");
        }

        /// <summary>
        /// READ VERIFY that runs past the last sector stops there with ID Not Found, the task
        /// file holding the failing sector and the sectors not yet verified.
        /// </summary>
        /// <remarks>
        /// X3T10 791D Revision 4c (ATA-1) §9.19: identical to Read Sectors except that no data
        /// is transferred; on an error "the Command Block Registers contain the cylinder, head,
        /// and sector number of the sector where the error occurred. The Sector Count Register
        /// shall contain the number of sectors not yet verified."
        /// </remarks>
        [Test]
        public void ReadVerify_PastTheEnd_StopsWithIdNotFound_AtTheFirstMissingSector()
        {
            IssueLbaCommand(AtaCommand.ReadVerifySectors, lba: 125, sectorCount: 6); // 125-130, drive has 0-127

            AtaStatus status = (AtaStatus)_bus.ReadAltStatus();
            Assert.That(status & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
            Assert.That(status & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.None), "a verify never sets DRQ");
            Assert.That((AtaError)_bus.ReadRegister(AtaRegister.Error) & AtaError.IdNotFound, Is.EqualTo(AtaError.IdNotFound));
            Assert.That(_bus.ReadRegister(AtaRegister.LbaLow), Is.EqualTo(128), "the first sector not found");
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount), Is.EqualTo(3), "128, 129 and 130 not verified");
        }

        /// <summary>
        /// The case of the CS4031 board's AMI BIOS: a drive of 306 x 4 x 17 told by INITIALIZE
        /// DRIVE PARAMETERS that it has 15 heads and 17 sectors, then asked to verify cylinder
        /// 1022, head 14, sector 17 (the end of drive type 32). That sector is far past the
        /// drive's 20 808 sectors, so the verify fails with ID Not Found and the task file says
        /// where.
        /// </summary>
        [Test]
        public void ReadVerify_Chs_PastTheEndOfASmallDrive_FailsWithIdNotFound()
        {
            AtaBus bus = new AtaBus();
            RamAtaDevice drive = new RamAtaDevice(new TenMegabyteConfig(), 0);
            bus.AttachDevice(drive, 0);
            bus.Reset();
            bus.WriteRegister(AtaRegister.SectorCount, 17);
            bus.WriteRegister(AtaRegister.DriveHead, 0xA0 | 14);   // 15 heads
            bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.InitializeDeviceParameters);
            bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            bus.ReadRegister(AtaRegister.Status);

            bus.WriteRegister(AtaRegister.SectorCount, 1);
            bus.WriteRegister(AtaRegister.LbaLow, 17);
            bus.WriteRegister(AtaRegister.LbaMid, 1022 & 0xFF);
            bus.WriteRegister(AtaRegister.LbaHigh, 1022 >> 8);
            bus.WriteRegister(AtaRegister.DriveHead, 0xA0 | 14);
            bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.ReadVerifySectors);
            bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));

            Assert.That((AtaStatus)bus.ReadAltStatus() & AtaStatus.Error, Is.EqualTo(AtaStatus.Error));
            Assert.That((AtaError)bus.ReadRegister(AtaRegister.Error) & AtaError.IdNotFound, Is.EqualTo(AtaError.IdNotFound));
            Assert.That(bus.ReadRegister(AtaRegister.LbaLow), Is.EqualTo(17), "sector");
            Assert.That(bus.ReadRegister(AtaRegister.LbaMid) | (bus.ReadRegister(AtaRegister.LbaHigh) << 8), Is.EqualTo(1022), "cylinder");
            Assert.That(bus.ReadRegister(AtaRegister.DriveHead) & 0x0F, Is.EqualTo(14), "head");
            Assert.That(bus.ReadRegister(AtaRegister.SectorCount), Is.EqualTo(1), "one sector not verified");
        }

        /// <summary>
        /// Initialize Drive Parameters: the drive is busy at once after the command write,
        /// with no interrupt, and interrupts only when its busy time is over.
        /// </summary>
        /// <remarks>
        /// X3T10 791D Revision 4c, §7.2.13 (BSY "within 400 nsec of a host write of the
        /// Command Register" for Initialize Drive Parameters) and §9.12 ("the drive sets BSY,
        /// saves the parameters, clears BSY, and generates an interrupt").
        /// </remarks>
        [Test]
        public void InitializeDriveParameters_IsBusyFirst_ThenInterrupts()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 17);
            _bus.WriteRegister(AtaRegister.DriveHead, 0xA3);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.InitializeDeviceParameters);

            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Busy), "BSY is set at once");
            Assert.That(_bus.Interrupt, Is.False, "no interrupt while busy");

            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks - 1));
            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Busy), "still busy one clock before the end");

            _bus.Clock(new SchedulerTick(0, 0, 1));
            Assert.That((AtaStatus)_bus.ReadAltStatus(), Is.EqualTo(AtaStatus.Ready | AtaStatus.SeekComplete), "BSY clear, ready");
            Assert.That(_bus.Interrupt, Is.True, "the interrupt when the command is done");
        }

        /// <summary>
        /// A Status read made straight after the command write (which acknowledges any
        /// interrupt) finds the drive busy and does not stop the interrupt that comes when
        /// the command is done.
        /// </summary>
        /// <remarks>
        /// SCO Xenix 286 2.1.3 writes Initialize Drive Parameters, reads Status once and checks
        /// only ERR, then waits for IRQ 14. "Any pending interrupt is cleared whenever this
        /// register is read" (791D Revision 4c, §7.2.13), so a drive that finished inside the
        /// write lost that interrupt and Xenix waited for ever.
        /// </remarks>
        [Test]
        public void StatusReadStraightAfterTheCommand_DoesNotLoseItsInterrupt()
        {
            _bus.WriteRegister(AtaRegister.SectorCount, 17);
            _bus.WriteRegister(AtaRegister.DriveHead, 0xA3);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.InitializeDeviceParameters);

            AtaStatus first = (AtaStatus)_bus.ReadRegister(AtaRegister.Status);
            Assert.That(first & AtaStatus.Busy, Is.EqualTo(AtaStatus.Busy), "the read finds BSY");
            Assert.That(first & AtaStatus.Error, Is.EqualTo((AtaStatus)0), "and no error");

            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            Assert.That(_bus.Interrupt, Is.True, "the interrupt still comes");
        }

        /// <summary>
        /// With nIEN set in Device Control a finished command does not raise the interrupt line; clearing
        /// nIEN shows the request that is still pending, and setting it again takes the line down.
        /// </summary>
        /// <remarks>
        /// ATA-3 (X3T13 2008D Revision 7b), 5.2.7: nIEN is the enable bit for the device interrupt.
        /// </remarks>
        [Test]
        public void InterruptDisableBit_HoldsTheLineDown_AndKeepsTheRequest()
        {
            _bus.WriteDeviceControl(0x02);
            _bus.WriteRegister(AtaRegister.DriveHead, 0xA0);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.IdentifyDevice);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.DataRequest, Is.EqualTo(AtaStatus.DataRequest), "the command is done");
            Assert.That(_bus.Interrupt, Is.False, "nIEN set");

            _bus.WriteDeviceControl(0x00);
            Assert.That(_bus.Interrupt, Is.True, "nIEN clear");

            _bus.WriteDeviceControl(0x02);
            Assert.That(_bus.Interrupt, Is.False, "nIEN set again");
        }

        /// <summary>
        /// A hardware reset of the channel clears Device Control, so interrupts are on again.
        /// </summary>
        [Test]
        public void HardwareReset_ClearsTheInterruptDisableBit()
        {
            _bus.WriteDeviceControl(0x02);
            _bus.Reset();
            _bus.WriteRegister(AtaRegister.DriveHead, 0xA0);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.IdentifyDevice);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            Assert.That(_bus.Interrupt, Is.True);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// A software reset asserts BSY while SRST is held, then leaves the ATA signature.
        /// </summary>
        /// <remarks>
        /// ATA/ATAPI-4 §9.3.1 (BSY within 400 ns of SRST) and §9.1 (a non-packet device
        /// reports sector count 01h, sector number 01h, cylinder 0000h after a reset). The
        /// Bochs rombios relies on both: it waits for BSY between asserting and clearing
        /// SRST, then refuses the drive unless sector count and sector number both read 01h.
        /// </remarks>
        [Test]
        public void SoftReset_AssertsBusyThenLeavesTheAtaSignature()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0xA0);
            // Scratch pattern, as the BIOS writes before it resets the channel.
            _bus.WriteRegister(AtaRegister.SectorCount, 0x55);
            _bus.WriteRegister(AtaRegister.LbaLow, 0xAA);

            _bus.WriteDeviceControl(0x0E);   // HD15 | nIEN | SRST — reset asserted
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Busy,
                Is.EqualTo(AtaStatus.Busy), "the device must assert BSY while SRST is held");

            _bus.WriteDeviceControl(0x0A);   // SRST cleared — reset completes
            Assert.That((AtaStatus)_bus.ReadAltStatus() & AtaStatus.Busy,
                Is.EqualTo((AtaStatus)0), "BSY must clear once the reset completes");
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount), Is.EqualTo((byte)0x01), "signature sector count");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaLow), Is.EqualTo((byte)0x01), "signature sector number");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaMid), Is.EqualTo((byte)0x00), "signature cylinder low");
            Assert.That(_bus.ReadRegister(AtaRegister.LbaHigh), Is.EqualTo((byte)0x00), "signature cylinder high");
        }

        /// <summary>
        /// A software reset selects device 0 again, even when device 1 was selected before it and
        /// is not there.
        /// </summary>
        /// <remarks>
        /// ATA-3 (X3T13 2008D Revision 7b), 8.2.1 g and 8.2.2 i: after a software reset "the device
        /// shall set the Sector Count register to 01h, the Sector Number register to 01h, the Cylinder
        /// Low register to 00h, the Cylinder High register to 00h, and the Device/Head register to
        /// 00h". Found 2026-11-08: SCO Xenix 286 ends its hard-disk set-up with a Seek to device 1
        /// (Device/Head B0h) on a channel with only device 0; after the restart the Award 286 BIOS
        /// resets the channel and reads Status, still from the absent device 1, gets 00h and prints
        /// "ERROR INITIALIZING HARD DISK CONTROLLER 0".
        /// </remarks>
        [Test]
        public void SoftReset_SelectsDevice0_EvenWhenDevice1WasSelected()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0xB0);   // device 1, which is not attached
            Assert.That(_bus.ReadRegister(AtaRegister.Status), Is.EqualTo(AtaBus.AbsentDeviceRegisterValue),
                "device 1 is absent, so its registers read as zero");

            _bus.WriteDeviceControl(0x04);   // SRST set
            _bus.WriteDeviceControl(0x00);   // SRST cleared: the reset completes

            Assert.That(_bus.SelectedDevice, Is.SameAs(_master), "device 0 is selected after the reset");
            Assert.That((AtaStatus)_bus.ReadRegister(AtaRegister.Status),
                Is.EqualTo(AtaStatus.Ready | AtaStatus.SeekComplete), "device 0's status after the reset");
            Assert.That(_bus.ReadRegister(AtaRegister.DriveHead), Is.EqualTo((byte)0x00), "Device/Head after the reset");
        }

        /// <summary>
        /// Selecting an empty slot reads back zero, not all-ones, in the command block.
        /// </summary>
        /// <remarks>
        /// ATA/ATAPI-4 §9.16: on a channel that carries only device 0, a read addressed to
        /// the absent device 1 returns all bits cleared. All-ones would set BSY, and a host
        /// that samples Status before selecting its drive — the Bochs rombios does exactly
        /// that at the top of every data command — would see a channel that is busy forever.
        /// </remarks>
        [Test]
        public void AbsentDevice_ReadsAsZeroNotAllOnes()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0xB0);   // select the (absent) slave

            Assert.That(_bus.ReadRegister(AtaRegister.Status), Is.EqualTo((byte)0x00), "status of an absent device");
            Assert.That(_bus.ReadAltStatus(), Is.EqualTo((byte)0x00), "alternate status of an absent device");
            Assert.That(_bus.ReadRegister(AtaRegister.SectorCount), Is.EqualTo((byte)0x00), "sector count of an absent device");
            Assert.That((byte)(_bus.ReadRegister(AtaRegister.Status) & 0x80), Is.EqualTo((byte)0x00),
                "an absent device must not look BUSY");
        }

        /// <summary>
        /// The IDENTIFY string fields stay inside their own words, and the capability words
        /// after them keep the values the device meant to publish.
        /// </summary>
        /// <remarks>
        /// The serial number is 10 words, the firmware revision 4 and the model number 20.
        /// When those were written at twice their length the model number ran to word 66 and
        /// left a space character in word 48 — the ATA-1 "32-bit transfers supported" flag —
        /// which made the Bochs rombios move sector data with 32-bit accesses that this ISA
        /// bus splits across two registers. Word 5 (bytes per sector) must also be present:
        /// the same BIOS takes its PIO transfer size straight from it.
        /// </remarks>
        [Test]
        public void Identify_StringFieldsDoNotOverrunTheCapabilityWords()
        {
            _bus.WriteRegister(AtaRegister.DriveHead, 0x40);
            _bus.WriteRegister(AtaRegister.Command, (byte)AtaCommand.IdentifyDevice);
            _bus.Clock(new SchedulerTick(0, 0, AtaDevice.CommandBusyClocks));
            ushort[] id = new ushort[256];
            for (int i = 0; i < 256; i++) id[i] = _bus.ReadData();

            Assert.That(id[48], Is.EqualTo(0), "word 48 (32-bit transfer support) must stay clear on an ATA-1 device");
            Assert.That(id[5], Is.EqualTo(512), "word 5 = unformatted bytes per sector");
            Assert.That(id[47], Is.EqualTo(0x8010), "word 47 (max sectors per interrupt) must survive the string fields");
            Assert.That(id[49] & 0x0200, Is.Not.Zero, "word 49 must still advertise LBA");
            // Word 47 onwards must not carry ASCII spilled out of the model-number field.
            for (int w = 47; w <= 66; w++)
                Assert.That(id[w], Is.Not.EqualTo(0x2020), $"word {w} holds spaces — a string field overran into it");
        }

        private static byte SectorByte(int seed, int index) => (byte)((seed + index) & 0xFF);

        private static void FillSector(byte[] storage, int lba, byte seed)
        {
            int baseOffset = lba * AtaDevice.SectorSize;
            for (int b = 0; b < AtaDevice.SectorSize; b++)
                storage[baseOffset + b] = SectorByte(seed, b);
        }

        // Decode an ATA IDENTIFY string (two chars per word, first char in the high byte).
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

        // Drive type 1 of the AT: 306 cylinders, 4 heads, 17 sectors, 20 808 sectors in all.
        private sealed class TenMegabyteConfig : IAtaConfigurable
        {
            public uint TotalSectors => 306 * 4 * 17;
            public ushort Cylinders => 306;
            public ushort Heads => 4;
            public ushort SectorsPerTrack => 17;
            public bool Removable => false;
            public string ModelNumber => "TEN MB";
            public string SerialNumber => "SN0000002";
            public string FirmwareRevision => "1.0";
        }
    }
}
