//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.Chips.WesternDigital.SCSI.WD33C93;
using RetroCore.Testing;
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// The registers of the disk controllers as the chip tools show them: a look changes nothing.
    /// </summary>
    [TestFixture]
    public class DiskChipRegisterLookTests
    {
        /// <summary>
        /// A program that reads the status over and over turns the disk a little with each read; a look does not. So a
        /// chip that is looked at 200 times gives the same row of status bytes afterwards as one that is left alone.
        /// </summary>
        [Test]
        public void LooksAtTheFloppyStatus_DoNotTurnTheDisk()
        {
            WD17XXFDC looked = FloppyWithDisk();
            WD17XXFDC alone = FloppyWithDisk();
            for (int i = 0; i < 200; i++) looked.PeekPort(0);
            int withIndex = 0;
            for (int i = 0; i < 130; i++)
            {
                byte expected = alone.ReadPort(0);
                Assert.That(looked.PeekPort(0) & ~0x02, Is.EqualTo(expected & ~0x02), "look before read " + i);
                Assert.That(looked.ReadPort(0), Is.EqualTo(expected), "read " + i);
                Assert.That(looked.PeekPort(0), Is.EqualTo(expected), "look after read " + i);
                if ((expected & 0x02) != 0) withIndex++;
            }
            Assert.That(withIndex, Is.InRange(1, 129), "the index hole went by");
        }

        /// <summary>
        /// The WD33C93A shows its registers by their numbers, and a look at the status keeps the interrupt and the
        /// address register.
        /// </summary>
        [Test]
        public void LooksAtTheScsiChip_KeepTheInterruptAndTheAddress()
        {
            SCSIBus bus = new SCSIBus();
            WD33C93A chip = new WD33C93A(bus, 8_000_000);
            bus.Run(10);
            Assert.That(chip.InterruptRequest, Is.True, "the reset interrupt waits");
            chip.Write(false, 0x03);

            byte first = ChipRegister(chip, WD33C93Register.ScsiStatus);
            for (int i = 0; i < 10; i++)
            {
                for (int register = 0; register < 0x20; register++) chip.PeekIndirectRegister(0, register);
            }
            Assert.That(chip.InterruptRequest, Is.True, "the interrupt still waits");
            Assert.That(ChipRegister(chip, WD33C93Register.ScsiStatus), Is.EqualTo(first));

            chip.Write(true, 0xA5);
            Assert.That(chip.PeekIndirectRegister(0, 3), Is.EqualTo(0xA5), "the address register stood at 3");
            chip.Write(false, 0x17);
            Assert.That(chip.Read(true), Is.EqualTo(first), "the real read gives the same byte");
            Assert.That(chip.InterruptRequest, Is.False, "and takes the interrupt away");
        }

        private static byte ChipRegister(WD33C93A chip, WD33C93Register register)
        {
            ChipRegisterInspection.TryResolveRegister(chip, register.ToString(), out ChipRegisterDescriptor? found);
            Assert.That(found, Is.Not.Null, register + " is listed");
            return (byte)ChipRegisterInspection.ReadRegister(chip, found!, 0, live: false);
        }

        private static WD17XXFDC FloppyWithDisk()
        {
            WD17XXFDC fdc = new WD17XXFDC(0, 4, "WD1772", FdcChipType.WD1772);
            fdc.Reset();
            FloppyTestHarness.WireInMemory(fdc, new byte[80 * 2 * 10 * 512], "disk.d81", false);
            fdc.WritePort(0, 0x00); // Restore, so that the status is that of a Type I command
            fdc.ReadPort(0);
            return fdc;
        }
    }
}
