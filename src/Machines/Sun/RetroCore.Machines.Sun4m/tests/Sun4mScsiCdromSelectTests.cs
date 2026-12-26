//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;
using RetroCore.Devices.SCSI;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SCSI commands the SPARCstation LX PROM sends during <c>boot cdrom</c>, sent through
    /// an NCR 53C90 to the device presets the LX puts on its SCSI bus.
    /// </summary>
    /// <remarks>
    /// The PROM's first command to the CD on target 6 is INQUIRY with 5 bytes asked for
    /// (12 00 00 00 05 00), read from memory at the DMA select. Against the disk on target 3 the
    /// ESP reports the DATA IN phase after the select; against the CD it reported STATUS, so the
    /// PROM never got its INQUIRY or MODE SENSE data and gave up with "Trap # (hex) be".
    /// </remarks>
    [TestFixture]
    [Category("SCSI")]
    public class Sun4mScsiCdromSelectTests
    {
        private const int ClockSpeed = 25_000_000;
        private const byte OwnId = 7;
        private const byte TargetId = 6;
        // NCR 53C90 register offsets: 2 FIFO, 3 command, 4 status (read) and destination id
        // (write), 5 interrupt (read).
        private const byte RegFifo = 2;
        private const byte RegCommand = 3;
        private const byte RegStatus = 4;
        private const byte RegDestination = 4;
        private const byte RegInterrupt = 5;
        // Status register bits 2-0 are the bus phase (MSG, C/D, I/O): 1 = DATA IN, 3 = STATUS.
        private const byte PhaseMask = 0x07;
        private const byte PhaseDataIn = 1;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            SCSIConfigurableHDDRegistration.Register();
            SCSICDROMRegistration.Register();
        }

        [Test]
        public void Inquiry_ToTheLxDisk_GoesToDataIn()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.Sun3Disk;
            config.CapacityFromImage = true;
            Assert.That(PhaseAfterSelect(config, 0x12, 5), Is.EqualTo(PhaseDataIn));
        }

        [Test]
        public void Inquiry_ToTheLxCdrom_GoesToDataIn()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.GenericCDROM;
            config.SectorBytes = 512;
            Assert.That(PhaseAfterSelect(config, 0x12, 5), Is.EqualTo(PhaseDataIn));
        }

        [Test]
        public void ModeSense_ToTheLxCdrom_GoesToDataIn()
        {
            SCSIDeviceConfig config = SCSIDevicePresets.GenericCDROM;
            config.SectorBytes = 512;
            Assert.That(PhaseAfterSelect(config, 0x1A, 0x0C), Is.EqualTo(PhaseDataIn));
        }

        // Selects the target without ATN with a six-byte CDB (opcode, 0, 0, 0, length, 0) in the
        // FIFO, runs the bus until the select ends, and returns the bus phase the ESP reports.
        private static int PhaseAfterSelect(SCSIDeviceConfig config, byte opcode, byte length)
        {
            SCSIBus bus = new SCSIBus();
            NCR53C90 esp = new NCR53C90(bus, OwnId, ClockSpeed);
            SCSIFullDevice device = SCSIDeviceFactory.Create(bus, TargetId, ClockSpeed, config);
            byte[] image = new byte[2048 * 64];
            device.ControllerId = "scsi0";
            device.DeviceUnit = TargetId;
            device.BlockReadCallback = (controllerId, unit, offset, count) =>
            {
                byte[] block = new byte[count];
                Array.Copy(image, (int)offset, block, 0, Math.Min(count, image.Length - (int)offset));
                return block;
            };
            device.IsMountedCallback = (controllerId, unit) => true;
            device.DeviceInfoCallback = (controllerId, unit) =>
                new DeviceInfo { FilePath = ":memory:", Size = image.Length, IsReadOnly = true };
            device.DeviceStart();

            esp.Write(RegDestination, TargetId);
            esp.Write(RegFifo, opcode);
            esp.Write(RegFifo, 0);
            esp.Write(RegFifo, 0);
            esp.Write(RegFifo, 0);
            esp.Write(RegFifo, length);
            esp.Write(RegFifo, 0);
            esp.Write(RegCommand, (byte)CommandCode.SelectWithoutATN);
            for (int i = 0; i < 200_000; i++)
            {
                bus.Clock();
            }
            int phase = esp.Read(RegStatus) & PhaseMask;
            TestContext.Out.WriteLine($"[cd] {config.DeviceType} opcode {opcode:X2}: phase {phase}, interrupt {esp.Read(RegInterrupt):X2}");
            return phase;
        }
    }
}
