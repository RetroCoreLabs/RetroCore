//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Coco.Chips;
using RetroCore.Machines.Coco.Floppy;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// Locks the chip-CLI decoration contract for the CoCo chip set — the
    /// <c>[Chip]</c> identity + <c>[ChipRegisterMap]</c> the <c>chip.*</c> browser
    /// reflects over — plus the debug-safe peek behaviour of the side-effecting
    /// register facets.
    /// </summary>
    [TestFixture]
    [Category("Coco")]
    [Category("ChipDecoration")]
    public class CocoChipDecorationTests
    {
        private static ChipAttribute RequireChip(Type t)
        {
            ChipAttribute? chip = (ChipAttribute?)Attribute.GetCustomAttribute(t, typeof(ChipAttribute));
            Assert.That(chip, Is.Not.Null, $"{t.Name} must carry [Chip]");
            return chip!;
        }

        private static Type RequireRegisterMap(Type t)
        {
            ChipRegisterMapAttribute? map =
                (ChipRegisterMapAttribute?)Attribute.GetCustomAttribute(t, typeof(ChipRegisterMapAttribute));
            Assert.That(map, Is.Not.Null, $"{t.Name} must carry [ChipRegisterMap]");
            return map!.RegisterEnum;
        }

        [Test]
        public void CocoDiskController_IsDecorated()
        {
            ChipAttribute chip = RequireChip(typeof(CocoDiskController));
            Assert.That(chip.Name, Is.EqualTo("CoCo-FDC"));

            Type regs = RequireRegisterMap(typeof(CocoDiskController));
            Assert.That(regs, Is.EqualTo(typeof(CocoFdcRegister)));

            // Offsets the browser uses against the $FF40 base.
            Assert.That((int)CocoFdcRegister.DskReg, Is.EqualTo(0x00));
            Assert.That((int)CocoFdcRegister.StatusCommand, Is.EqualTo(0x08));
            Assert.That((int)CocoFdcRegister.Data, Is.EqualTo(0x0B));
        }

        [Test]
        public void Gime_RegisterFacet_IsDecorated()
        {
            ChipAttribute chip = RequireChip(typeof(GimeRegisters));
            Assert.That(chip.Name, Is.EqualTo("GIME TCC1014"));
            Assert.That(chip.PartNumber, Is.EqualTo("TCC1014"));

            Type regs = RequireRegisterMap(typeof(GimeRegisters));
            Assert.That(regs, Is.EqualTo(typeof(GimeRegister)));

            Assert.That((int)GimeRegister.Init0, Is.EqualTo(0x00));
            Assert.That((int)GimeRegister.IrqEnable, Is.EqualTo(0x02));
        }

        [Test]
        public void GimeRegisters_Peek_DoesNotAcknowledgeInterrupt()
        {
            Gime gime = new Gime(512 * 1024);
            GimeRegisters facet = new GimeRegisters(gime);

            // Enable the timer IRQ source + master IRQ, then latch one.
            facet.WriteByte(0xFF92, (byte)GimeInterruptSource.Timer);
            facet.WriteByte(0xFF90, 0x20);          // INIT0 IEN
            facet.WriteByte(0xFF95, 0x01);          // timer reload = 1
            facet.WriteByte(0xFF94, 0x00);          // the write to $FF94 starts the timer
            gime.TimerTick(1);                       // underflow → IRQ latched
            Assert.That(gime.IrqAsserted, Is.True);

            // Peeking $FF92 must NOT acknowledge — the IRQ stays asserted.
            byte peeked = facet.PeekByte(0xFF92);
            Assert.That(peeked, Is.EqualTo((byte)GimeInterruptSource.Timer), "peek shows the source that has fired");
            Assert.That(((IIndirectRegisterFile)facet).PeekIndirectRegister(0, (int)GimeWrittenRegister.IrqEnable),
                Is.EqualTo((byte)GimeInterruptSource.Timer), "the sources allowed are shown on their own");
            Assert.That(gime.IrqAsserted, Is.True, "peek must not clear the IRQ");

            // A live read acknowledges.
            byte live = facet.ReadByte(0xFF92);
            Assert.That(live & (byte)GimeInterruptSource.Timer, Is.Not.Zero, "live read returns the pending source");
            Assert.That(gime.IrqAsserted, Is.False, "live read clears the IRQ");
        }

        [Test]
        public void CocoFdc_Peek_ReturnsDskRegWithoutDisturbingIt()
        {
            CocoDiskController fdc = new CocoDiskController();
            fdc.WriteByte(0xFF40, 0x21);            // drive 0 + density/NMI-enable
            Assert.That(fdc.PeekByte(0xFF40), Is.EqualTo((byte)0x21));
            // Peek is idempotent.
            Assert.That(fdc.PeekByte(0xFF40), Is.EqualTo((byte)0x21));
            Assert.That(fdc.DskReg, Is.EqualTo((byte)0x21), "peek must not mutate DSKREG");
        }
    }
}
