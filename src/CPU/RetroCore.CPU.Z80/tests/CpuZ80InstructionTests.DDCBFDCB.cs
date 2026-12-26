//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests
{
    /// <summary>
    /// Single-step tests for DDCB / FDCB — bit-manipulation on (IX+d) /
    /// (IY+d). 4-byte instructions: DD CB d op / FD CB d op.
    /// </summary>
    [TestFixture]
    public class CpuZ80InstructionTests_DDCBFDCB : CpuZ80TestFixture
    {
        [Test]
        public void DDCB_RLC_IXplusD_RotatesMemoryByte()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4005] = 0x81;
            int cycles = LoadAndExecute(0xDD, 0xCB, 0x05, 0x06); // RLC (IX+5), no reg copy
            Assert.That(bus.Memory[0x4005], Is.EqualTo((byte)0x03));
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.C), Is.True);
            Assert.That(cycles, Is.EqualTo(23));
        }

        [Test]
        public void DDCB_BIT_7_IXplusD_TestsBitWithoutWriting()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4000] = 0x80;
            int cycles = LoadAndExecute(0xDD, 0xCB, 0x00, 0x7E); // BIT 7,(IX+0)
            Assert.That(bus.Memory[0x4000], Is.EqualTo((byte)0x80), "BIT never modifies memory.");
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.Z), Is.False);
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.S), Is.True);
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.H), Is.True);
            Assert.That(cycles, Is.EqualTo(20));
        }

        [Test]
        public void DDCB_BIT_0_IXplusD_ZSetWhenBitClear()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4001] = 0xFE;
            LoadAndExecute(0xDD, 0xCB, 0x01, 0x46); // BIT 0,(IX+1)
            Assert.That(cpu.Registers.F.HasFlag(Z80Flags.Z), Is.True);
        }

        [Test]
        public void DDCB_RES_3_IXplusD_ClearsBit()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4000] = 0xFF;
            int cycles = LoadAndExecute(0xDD, 0xCB, 0x00, 0x9E); // RES 3,(IX+0)
            Assert.That(bus.Memory[0x4000], Is.EqualTo((byte)0xF7));
            Assert.That(cycles, Is.EqualTo(23));
        }

        [Test]
        public void DDCB_SET_7_IXplusD_SetsBit()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4000] = 0x00;
            int cycles = LoadAndExecute(0xDD, 0xCB, 0x00, 0xFE); // SET 7,(IX+0)
            Assert.That(bus.Memory[0x4000], Is.EqualTo((byte)0x80));
            Assert.That(cycles, Is.EqualTo(23));
        }

        [Test]
        public void FDCB_RLC_IYplusD_RotatesMemoryByte()
        {
            cpu.Registers.IY = 0x5000;
            bus.Memory[0x5003] = 0x55;
            LoadAndExecute(0xFD, 0xCB, 0x03, 0x06); // RLC (IY+3)
            Assert.That(bus.Memory[0x5003], Is.EqualTo((byte)0xAA));
        }

        [Test]
        public void FDCB_SET_0_IYplusD_SetsBit()
        {
            cpu.Registers.IY = 0x5000;
            bus.Memory[0x5000] = 0x00;
            LoadAndExecute(0xFD, 0xCB, 0x00, 0xC6); // SET 0,(IY+0)
            Assert.That(bus.Memory[0x5000], Is.EqualTo((byte)0x01));
        }

        [Test]
        public void DDCB_RES_WithRegisterCopy_WritesBothMemoryAndRegister()
        {
            // Opcode 0x80 = RES 0,B also copies to B (undocumented).
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x4000] = 0xFF;
            cpu.Registers.B = 0x00;
            LoadAndExecute(0xDD, 0xCB, 0x00, 0x80);
            Assert.That(bus.Memory[0x4000], Is.EqualTo((byte)0xFE), "Memory cleared bit 0.");
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0xFE), "Undoc: result also copied to B.");
        }

        [Test]
        public void DDCB_WithNegativeDisplacement_AddressesBackward()
        {
            cpu.Registers.IX = 0x4000;
            bus.Memory[0x3FFD] = 0x00;
            LoadAndExecute(0xDD, 0xCB, 0xFD, 0xFE); // SET 7,(IX-3)
            Assert.That(bus.Memory[0x3FFD], Is.EqualTo((byte)0x80));
        }
    }
}
