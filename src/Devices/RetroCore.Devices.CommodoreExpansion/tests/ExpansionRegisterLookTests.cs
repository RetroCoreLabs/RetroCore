//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// The registers of the RAM units as the chip tools show them: a look changes nothing.
    /// </summary>
    [TestFixture]
    public class ExpansionRegisterLookTests
    {
        /// <summary>
        /// The addresses of the unit are shown as one number, low byte first, and looks at all registers keep the
        /// end-of-block bit that a real read of the status clears.
        /// </summary>
        [Test]
        public void ReuRegisters_AreShownWhole_AndTheStatusKeepsItsBits()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            reu.PluggedIn(new FakeExpansionPort());
            reu.WriteIo(0xDF01, 0x90);
            reu.WriteIo(0xDF02, 0x34);
            reu.WriteIo(0xDF03, 0x12);

            Assert.That(Look(reu, "ComputerAddress"), Is.EqualTo(0x1234));
            for (int round = 0; round < 3; round++) LookAtAll(reu);
            Assert.That(reu.ReadIo(0xDF00) & 0x40, Is.EqualTo(0x40), "end of block is still there for the program");
            Assert.That(reu.PeekIo(0xDF00) & 0x40, Is.Zero, "and the program's read cleared it");
        }

        /// <summary>
        /// The two registers of the geoRAM, which a program cannot read back, are shown.
        /// </summary>
        [Test]
        public void GeoRamRegisters_ShowPageAndBlock()
        {
            GeoRam unit = new GeoRam(512);
            unit.WriteIo(0xDFFE, 0x15);
            unit.WriteIo(0xDFFF, 0x0A);
            Assert.That(Look(unit, "Page"), Is.EqualTo(0x15));
            Assert.That(Look(unit, "Block"), Is.EqualTo(0x0A));
        }

        private static ulong Look(object unit, string register)
        {
            ChipRegisterInspection.TryResolveRegister(unit, register, out ChipRegisterDescriptor? found);
            Assert.That(found, Is.Not.Null, register);
            return ChipRegisterInspection.ReadRegister(unit, found!, 0, live: false);
        }

        private static void LookAtAll(object unit)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(unit);
            for (int i = 0; i < registers.Length; i++) ChipRegisterInspection.ReadRegister(unit, registers[i], 0, live: false);
        }
    }
}
