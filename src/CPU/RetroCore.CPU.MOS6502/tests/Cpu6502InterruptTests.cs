//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests
{
    /// <summary>
    /// Regression tests for the Phase-6 interrupt pipeline — <c>ServiceIRQ</c>,
    /// <c>ServiceNMI</c>, <c>ServiceReset</c>, <c>ServiceBRK</c>, <c>ServiceRTI</c>,
    /// and <c>CheckAndServiceInterrupt</c>'s priority logic.
    /// </summary>
    [TestFixture]
    public class Cpu6502InterruptTests : Cpu6502TestFixture
    {
        [Test]
        public void ServiceNMI_PushesPCAndFlags_JumpsThroughVector()
        {
            // Arrange: preload NMI vector at $FFFA/$FFFB → $8000
            Bus.Load(0xFFFA, 0x00, 0x80);
            Cpu.Registers.State.PC = 0x1234;
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Registers.State.I = false;

            // Act
            Cpu.Instructionset.ServiceNMI();

            // Assert: PC pushed high-byte-first, status register pushed, I set,
            // PC redirected to $8000, SP decremented by 3, 8 cycles charged.
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x8000));
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFC));
            Assert.That(Bus.Memory[0x01FF], Is.EqualTo((byte)0x12), "PCH must be on top of stack after push.");
            Assert.That(Bus.Memory[0x01FE], Is.EqualTo((byte)0x34), "PCL must be below PCH.");
            Assert.That(Cpu.Registers.State.I, Is.True);
            Assert.That(Cpu.Registers.State.Cycles, Is.EqualTo(8));
        }

        [Test]
        public void ServiceIRQ_NoOp_WhenInterruptMaskSet()
        {
            Bus.Load(0xFFFE, 0x00, 0x80);
            Cpu.Registers.State.PC = 0x1234;
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Registers.State.I = true;   // IRQs masked

            Cpu.Instructionset.ServiceIRQ();

            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x1234), "IRQ must not fire when I=1.");
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFF), "SP must be untouched when IRQ is masked.");
        }

        [Test]
        public void ServiceIRQ_Fires_WhenInterruptMaskClear()
        {
            Bus.Load(0xFFFE, 0x00, 0x90);
            Cpu.Registers.State.PC = 0x1234;
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Registers.State.I = false;

            Cpu.Instructionset.ServiceIRQ();

            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x9000));
            Assert.That(Cpu.Registers.State.I, Is.True, "IRQ entry must set I so nested IRQs do not fire.");
            Assert.That(Cpu.Registers.State.Cycles, Is.EqualTo(7));
        }

        [Test]
        public void ServiceIRQ_PushedStatusByte_HasBClear()
        {
            // IRQ entry pushes the status register with B=0; a following BRK would
            // push B=1. The RTI / trap handler inspects this bit to discriminate.
            Bus.Load(0xFFFE, 0x00, 0x90);
            Cpu.Registers.State.PC = 0x1234;
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Registers.State.I = false;
            Cpu.Registers.State.B = true;   // Deliberately set — the push must reset it.

            Cpu.Instructionset.ServiceIRQ();

            byte pushedStatus = Bus.Memory[0x01FD];
            Assert.That(pushedStatus & 0x10, Is.EqualTo(0), "IRQ-pushed status byte must have B=0.");
        }

        [Test]
        public void ServiceBRK_PushedStatusByte_HasBSet()
        {
            // BRK pushes the status register with B=1, then jumps through the IRQ
            // vector at $FFFE. Return PC is the byte AFTER the BRK padding byte.
            Bus.Load(0xFFFE, 0x00, 0xA0);
            Cpu.Registers.State.PC = 0x2001;   // Fetch already advanced past the BRK opcode.
            Cpu.Registers.State.SP = 0xFF;
            Cpu.Registers.State.B = false;

            Cpu.Instructionset.ServiceBRK();

            byte pushedStatus = Bus.Memory[0x01FD];
            Assert.That(pushedStatus & 0x10, Is.EqualTo(0x10), "BRK-pushed status byte must have B=1.");
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0xA000));
            Assert.That(Cpu.Registers.State.I, Is.True);
        }

        [Test]
        public void ServiceReset_LoadsPCFromResetVector_ClearsRegisters()
        {
            Bus.Load(0xFFFC, 0x00, 0xC0);
            Cpu.Registers.State.A = 0x42;
            Cpu.Registers.State.X = 0x55;
            Cpu.Registers.State.Y = 0x77;
            Cpu.Registers.State.D = true;

            Cpu.Instructionset.ServiceReset();

            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0xC000));
            Assert.That(Cpu.Registers.State.A, Is.EqualTo((byte)0));
            Assert.That(Cpu.Registers.State.X, Is.EqualTo((byte)0));
            Assert.That(Cpu.Registers.State.Y, Is.EqualTo((byte)0));
            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFD));
            Assert.That(Cpu.Registers.State.I, Is.True, "Reset sets I so IRQs are masked until the boot ROM clears it.");
            Assert.That(Cpu.Registers.State.D, Is.False);
            Assert.That(Cpu.Registers.State.Cycles, Is.EqualTo(8));
        }

        [Test]
        public void ServiceRTI_PopsStatusThenPC()
        {
            // Build a frame on the stack: [PCH, PCL, status]  with SP pre-pointing
            // below the frame so Pop() increments to the status byte first.
            Bus.Memory[0x01FD] = 0x21;           // status   — N=0 V=0 -=1 B=0 D=0 I=0 Z=0 C=1 → 0x21
            Bus.Memory[0x01FE] = 0x34;           // PCL
            Bus.Memory[0x01FF] = 0x12;           // PCH
            Cpu.Registers.State.SP = 0xFC;

            Cpu.Instructionset.ServiceRTI();

            Assert.That(Cpu.Registers.State.SP, Is.EqualTo((byte)0xFF));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0x1234));
            Assert.That(Cpu.Registers.State.C, Is.True, "Status byte 0x21 sets C.");
            Assert.That(Cpu.Registers.State.I, Is.False);
        }

        [Test]
        public void CheckAndServiceInterrupt_Priority_ResetOverridesNMIAndIRQ()
        {
            Bus.Load(0xFFFC, 0x00, 0xD0);   // RESET vector
            Bus.Load(0xFFFA, 0x00, 0xE0);   // NMI vector (must NOT fire)
            Bus.Load(0xFFFE, 0x00, 0xF0);   // IRQ vector (must NOT fire)
            Cpu.Registers.State.I = false;

            Cpu.Registers.SetIrqFlag(IrqType.RESET);
            Cpu.Registers.SetIrqFlag(IrqType.NMI);
            Cpu.Registers.SetIrqFlag(IrqType.IRQ);

            int cycles = Cpu.Instructionset.CheckAndServiceInterrupt();

            Assert.That(cycles, Is.EqualTo(8));
            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0xD000),
                "RESET must be serviced before NMI / IRQ.");
            Assert.That(Cpu.Registers.ReadIrqFlag(IrqType.RESET), Is.False, "RESET latch cleared after servicing.");
        }

        [Test]
        public void CheckAndServiceInterrupt_NMIOverridesIRQ()
        {
            Bus.Load(0xFFFA, 0x00, 0xE0);
            Bus.Load(0xFFFE, 0x00, 0xF0);
            Cpu.Registers.State.I = false;

            Cpu.Registers.SetIrqFlag(IrqType.NMI);
            Cpu.Registers.SetIrqFlag(IrqType.IRQ);

            Cpu.Instructionset.CheckAndServiceInterrupt();

            Assert.That(Cpu.Registers.State.PC, Is.EqualTo((ushort)0xE000));
            Assert.That(Cpu.Registers.ReadIrqFlag(IrqType.NMI), Is.False);
        }

        [Test]
        public void CheckAndServiceInterrupt_MaskedIRQ_LeavesLatchSet()
        {
            Bus.Load(0xFFFE, 0x00, 0xF0);
            Cpu.Registers.State.I = true;   // IRQ masked
            Cpu.Registers.SetIrqFlag(IrqType.IRQ);

            int cycles = Cpu.Instructionset.CheckAndServiceInterrupt();

            Assert.That(cycles, Is.EqualTo(0));
            Assert.That(Cpu.Registers.ReadIrqFlag(IrqType.IRQ), Is.True,
                "Masked IRQs must stay latched so they fire when I is cleared.");
        }
    }
}
