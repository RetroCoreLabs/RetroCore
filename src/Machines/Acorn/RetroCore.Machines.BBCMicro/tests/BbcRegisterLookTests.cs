//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The registers as the chip tools show them.
    /// </summary>
    [TestFixture]
    public class BbcRegisterLookTests
    {
        private static ulong Look(object chip, string name)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, name, out ChipRegisterDescriptor? register), Is.True, name);
            return ChipRegisterInspection.ReadRegister(chip, register!, 0, live: false);
        }

        /// <summary>
        /// A write of $07 to the palette sets entry 0, and the control register shows what was written.
        /// </summary>
        [Test]
        public void VideoUla_ShowsControlAndPalette()
        {
            BbcVideoUla ula = new BbcVideoUla();
            ula.WriteByte(0xFE20, 0x9C);
            ula.WriteByte(0xFE21, 0x07);
            ula.WriteByte(0xFE21, 0xF8);
            Assert.That(Look(ula, nameof(BbcVideoUlaRegister.Control)), Is.EqualTo(0x9C));
            Assert.That(Look(ula, nameof(BbcVideoUlaPaletteEntry.Color0)), Is.EqualTo(7));
            Assert.That(Look(ula, nameof(BbcVideoUlaPaletteEntry.Color15)), Is.EqualTo(8));
        }

        /// <summary>
        /// A look at the status of the floppy chip leaves its interrupt; a read takes it away.
        /// </summary>
        [Test]
        public void Floppy_ALookAtTheStatus_LeavesTheInterrupt()
        {
            BbcAcorn1770Interface floppy = new BbcAcorn1770Interface();
            bool line = false;
            floppy.OnNmi += asserted => line = asserted;
            floppy.WriteByte(0xFE84, 0xD8);   // stop, with an interrupt at once
            floppy.WriteByte(0xFE84, 0xD0);   // from here on a read of the status lets the line go
            Assert.That(line, Is.True);
            Look(floppy, nameof(Bbc1770Register.StatusOrCommand));
            Assert.That(line, Is.True, "a look leaves the line");
            floppy.ReadByte(0xFE84);
            Assert.That(line, Is.False, "a read lets it go");
        }

        /// <summary>
        /// The control register of the Master has its bits in other places, so it is a register of its own.
        /// </summary>
        [Test]
        public void Floppy_TheMasterControlRegister_IsShownOnTheMasterOnly()
        {
            BbcAcorn1770Interface floppy = new BbcAcorn1770Interface();
            floppy.WriteByte(0xFE80, 0x06);
            Assert.That(Look(floppy, nameof(Bbc1770WrittenRegister.Control)), Is.EqualTo(6));
            Assert.That(() => Look(floppy, nameof(Bbc1770WrittenRegister.MasterControl)), Throws.InstanceOf<System.NotSupportedException>());

            floppy.IsMasterLayout = true;
            floppy.WriteMasterControl(0x12);
            Assert.That(Look(floppy, nameof(Bbc1770WrittenRegister.MasterControl)), Is.EqualTo(0x12));
        }

        /// <summary>
        /// A look at the memory of the clock chip is not counted as a read by the program.
        /// </summary>
        [Test]
        public void MasterClock_ALook_IsNoRead()
        {
            BbcMasterCmosRtc clock = new BbcMasterCmosRtc();
            clock.WriteAddress(0x0A);
            clock.WriteData(0x26);
            Assert.That(Look(clock, "RegisterA"), Is.EqualTo(0x26));
            Assert.That(clock.ReadCount, Is.Zero);
        }
    }
}
