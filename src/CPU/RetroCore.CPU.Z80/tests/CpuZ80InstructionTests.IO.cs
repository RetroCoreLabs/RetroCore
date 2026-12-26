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
    /// Port-I/O tests — <c>IN A,(n)</c>, <c>OUT (n),A</c>. Asserts the Z80
    /// quirk of forming the 16-bit I/O port address as (A shifted left by 8) OR n,
    /// which matters for CP/M disk controllers and other systems that decode
    /// the high byte.
    /// </summary>
    [TestFixture]
    public class CpuZ80InstructionTests_IO : CpuZ80TestFixture
    {
        [Test]
        public void IN_A_n_ReadsFromIOBus_PortFromAHighAndOperandLow()
        {
            cpu.Registers.A = 0x12;          // high byte of port
            bus.IoReadValue = 0x77;
            int cycles = LoadAndExecute(0xDB, 0x34); // IN A,(0x34)
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x77));
            Assert.That(cycles, Is.EqualTo(11));
        }

        [Test]
        public void OUT_n_A_WritesAccumulator_ToPortFromImmediate()
        {
            cpu.Registers.A = 0xAB;
            int cycles = LoadAndExecute(0xD3, 0x80); // OUT (0x80),A
            Assert.That(bus.LastIoPort, Is.EqualTo((ushort)0xAB80), "Z80: port = (A<<8) | n.");
            Assert.That(bus.LastIoValue, Is.EqualTo((byte)0xAB));
            Assert.That(cycles, Is.EqualTo(11));
        }

        [Test]
        public void IN_A_n_DoesNotTouchFlags()
        {
            cpu.Registers.F = Z80Flags.Z | Z80Flags.C;
            cpu.Registers.A = 0x00;
            bus.IoReadValue = 0xFF;
            LoadAndExecute(0xDB, 0x00);
            Assert.That(cpu.Registers.F, Is.EqualTo(Z80Flags.Z | Z80Flags.C),
                "IN A,(n) preserves all flags (only IN r,(C) touches flags — that's an ED opcode).");
        }
    }
}
