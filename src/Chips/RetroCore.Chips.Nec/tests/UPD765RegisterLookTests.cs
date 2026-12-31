//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Nec.Floppy.UPD765;

namespace RetroCore.Chips.Nec.Tests
{
    /// <summary>
    /// The registers of the uPD765 as the chip tools show them.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class UPD765RegisterLookTests
    {
        /// <summary>
        /// A look takes no result byte and does not wake the controller, and the values of SPECIFY show.
        /// </summary>
        [Test]
        public void ALook_TakesNoResultByte_AndWakesNothing()
        {
            UPD765FDC chip = new UPD765FDC(0x3F0, 8, "FDC");
            int wakes = 0;
            chip.AttachWake(() => wakes++, 1_000_000);
            chip.WritePort(0x3F5, 0x03); // SPECIFY
            chip.WritePort(0x3F5, 0xDF);
            chip.WritePort(0x3F5, 0x02);
            chip.WritePort(0x3F5, 0x04); // SENSE DRIVE STATUS, drive 1
            chip.WritePort(0x3F5, 0x01);
            wakes = 0;
            byte waiting = chip.PeekPort(0x3F5);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            for (int i = 0; i < registers.Length; i++) ChipRegisterInspection.TryReadRegister(chip, registers[i], 0, live: false, out _, out _);
            Assert.That(wakes, Is.EqualTo(0));
            Assert.That(chip.PeekIndirectRegister(0, (int)Upd765InternalRegister.Phase), Is.EqualTo((int)FdcPhase.Result));
            Assert.That(chip.PeekIndirectRegister(0, (int)Upd765InternalRegister.StepRate), Is.EqualTo(0x0D));
            Assert.That(chip.PeekIndirectRegister(0, (int)Upd765InternalRegister.HeadUnload), Is.EqualTo(0x0F));
            Assert.That(chip.PeekIndirectRegister(0, (int)Upd765InternalRegister.HeadLoad), Is.EqualTo(0x01));
            Assert.That(chip.PeekIndirectRegister(0, (int)Upd765InternalRegister.SelectedDrive), Is.EqualTo(1));
            Assert.That(chip.ReadPort(0x3F5), Is.EqualTo(waiting));
            Assert.That(chip.PeekIndirectRegister(0, (int)Upd765InternalRegister.Phase), Is.EqualTo((int)FdcPhase.Idle));
        }
    }
}
