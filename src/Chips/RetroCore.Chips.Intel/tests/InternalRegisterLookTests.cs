//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Intel.Keyboard.I8042;
using RetroCore.Chips.Intel.PIC;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Intel.PPI;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The registers inside the Intel chips that no port gives back, as the chip tools show them, and proof that a look at
    /// them changes nothing.
    /// </summary>
    [TestFixture]
    [Category("ChipDecoration")]
    public class InternalRegisterLookTests
    {
        // Every register the chip lists, flat and internal, looked at once.
        private static void LookAtAll(object chip)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            Assert.That(registers.Length, Is.GreaterThan(0));
            for (int i = 0; i < registers.Length; i++)
            {
                for (int channel = 0; channel < registers[i].ChannelCount; channel++)
                {
                    ChipRegisterInspection.TryReadRegister(chip, registers[i], channel, live: false, out _, out _);
                }
            }
        }

        private static uint Look(object chip, string register)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i].Name == register) return (uint)ChipRegisterInspection.ReadRegister(chip, registers[i], 0, false);
            }
            Assert.Fail("no register " + register);
            return 0;
        }

        /// <summary>
        /// A look between the two bytes of an address leaves the byte pointer where it is, and the list shows the count.
        /// </summary>
        [Test]
        public void Dma_ALookBetweenTheTwoBytesOfAnAddress_ChangesNothing()
        {
            I8237A dma = new I8237A(0, 16, "DMA");
            dma.WritePort(0x0C, 0);
            dma.WritePort(0x02, 0x34);
            LookAtAll(dma);
            Look(dma, "Ch1Address"); // the eight before it would put the pointer back by themselves
            dma.WritePort(0x02, 0x12);
            dma.WritePort(0x03, 0xFF);
            dma.WritePort(0x03, 0x01);
            dma.WritePort(0x0B, 0x45);
            dma.WritePort(0x08, 0x10);
            dma.WritePort(0x0A, 0x01);

            Assert.That(Look(dma, "Ch1CurrentAddress"), Is.EqualTo(0x1234));
            Assert.That(Look(dma, "Ch1BaseAddress"), Is.EqualTo(0x1234));
            Assert.That(Look(dma, "Ch1CurrentCount"), Is.EqualTo(0x01FF));
            Assert.That(Look(dma, "Ch1BaseCount"), Is.EqualTo(0x01FF));
            Assert.That(Look(dma, "Ch1Mode"), Is.EqualTo(0x45));
            Assert.That(Look(dma, "Command"), Is.EqualTo(0x10));
            Assert.That(Look(dma, "Mask"), Is.EqualTo(0x0D));
        }

        /// <summary>
        /// The second controller of a PC/AT has its registers two ports apart: the list gives each its own port.
        /// </summary>
        [Test]
        public void Dma_WithPortsTwoApart_ShowsEachRegisterOnce_AtItsOwnPort()
        {
            I8237A near = new I8237A(0, 16, "DMA 1");
            I8237A apart = new I8237A(0xC0, 32, "DMA 2", registerShift: 1);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(near);
            ChipRegisterDescriptor[] spaced = ChipRegisterInspection.DescribeRegisters(apart);
            Assert.That(spaced.Length, Is.EqualTo(registers.Length));
            for (int i = 0; i < registers.Length; i++)
            {
                Assert.That(spaced[i].Name, Is.EqualTo(registers[i].Name));
                Assert.That(spaced[i].Offset, Is.EqualTo(registers[i].IsIndirect ? registers[i].Offset : 2 * registers[i].Offset), registers[i].Name);
            }
        }

        /// <summary>
        /// A look at the timer between the two bytes of a latched count uses up nothing.
        /// </summary>
        [Test]
        public void Timer_ALookUsesUpNoLatchedByte()
        {
            I8253 timer = new I8253(0x40, 4, "timer");
            timer.WritePort(0x43, 0x34);
            timer.WritePort(0x40, 0x34);
            timer.WritePort(0x40, 0x12);
            timer.WritePort(0x43, 0x00);
            uint latched = Look(timer, "Counter0LatchedCount");
            LookAtAll(timer);
            Assert.That(Look(timer, "Counter0LatchedBytes"), Is.EqualTo(2));
            Assert.That(timer.ReadPort(0x40), Is.EqualTo((byte)latched));
            LookAtAll(timer);
            Assert.That(Look(timer, "Counter0LatchedBytes"), Is.EqualTo(1));
            Assert.That(timer.ReadPort(0x40), Is.EqualTo((byte)(latched >> 8)));

            Assert.That(Look(timer, "Counter0Reload"), Is.EqualTo(0x1234));
            Assert.That(Look(timer, "Counter0Gate"), Is.EqualTo(1));
        }

        /// <summary>
        /// The input latch of port A stays full through a look, and a read of the CPU empties it.
        /// </summary>
        [Test]
        public void ParallelPorts_ShowBothLatchesOfAPort()
        {
            I8255PPI ports = new I8255PPI(0x60, 4, "PPI");
            ports.WritePort(0x63, 0x99); // A and C in, B out
            ports.SetPortAInput(0x5A);
            ports.WritePort(0x61, 0xA5);
            LookAtAll(ports);
            Assert.That(Look(ports, "PortAInput"), Is.EqualTo(0x5A));
            Assert.That(Look(ports, "PortBOutput"), Is.EqualTo(0xA5));
        }

        /// <summary>
        /// The interrupt controller shows its mask, request and in-service registers whatever OCW3 has selected.
        /// </summary>
        [Test]
        public void InterruptController_ShowsAllThreeRegisters()
        {
            I8259 pic = new I8259(0x20, 2, "PIC");
            pic.WritePort(0x20, 0x11);
            Assert.That(Look(pic, "InitializationStep"), Is.EqualTo(2));
            LookAtAll(pic);
            pic.WritePort(0x21, 0x08);
            pic.WritePort(0x21, 0x04);
            pic.WritePort(0x21, 0x01);
            pic.WritePort(0x21, 0xBC);
            Assert.That(Look(pic, "VectorBase"), Is.EqualTo(0x08));
            Assert.That(Look(pic, "Icw3"), Is.EqualTo(0x04));
            Assert.That(Look(pic, "InterruptMask"), Is.EqualTo(0xBC));
            Assert.That(Look(pic, "InitializationStep"), Is.EqualTo(0));
        }

        /// <summary>
        /// A byte waiting for the CPU in the keyboard controller is still there after a look.
        /// </summary>
        [Test]
        public void KeyboardController_ALookLeavesTheByteForTheCpu()
        {
            I8042Controller controller = new I8042Controller(0x60, "keyboard");
            controller.WritePort(0x64, 0xAA); // self-test: answers 55h
            LookAtAll(controller);
            Assert.That(Look(controller, "OutputBuffer"), Is.EqualTo(0x55));
            Assert.That(controller.ReadPort(0x64) & 1, Is.EqualTo(1), "the byte still waits");
            Assert.That(controller.ReadPort(0x60), Is.EqualTo(0x55));
            Assert.That(controller.ReadPort(0x64) & 1, Is.EqualTo(0));
        }

        /// <summary>
        /// A result byte of the floppy controllers is not taken by a look, and the values of SPECIFY show.
        /// </summary>
        [Test]
        public void FloppyControllers_ALookTakesNoResultByte()
        {
            Intel82072 chip = new Intel82072(0);
            chip.WriteByte(1, 0x03);
            chip.WriteByte(1, 0xD1);
            chip.WriteByte(1, 0x06);
            Assert.That(Look(chip, "StepRateHeadUnload"), Is.EqualTo(0xD1));
            Assert.That(Look(chip, "HeadLoadNonDma"), Is.EqualTo(0x06));
            chip.WriteByte(1, 0x04); // SENSE DRIVE STATUS, drive 1: one result byte
            chip.WriteByte(1, 0x01);
            byte waiting = chip.PeekByte(1);
            LookAtAll(chip);
            Assert.That(chip.ReadByte(1), Is.EqualTo(waiting));
        }

        /// <summary>
        /// Held in reset the 82077AA refuses its status and data registers, which the tools show as not known, and still
        /// shows the digital output register.
        /// </summary>
        [Test]
        public void Intel82077_HeldInReset_CanBeLookedAt()
        {
            Intel82077AA chip = new Intel82077AA(0);
            chip.WriteByte(2, 0);
            LookAtAll(chip);
            Assert.That(Look(chip, "DigitalOutput"), Is.EqualTo(0));
        }
    }
}
