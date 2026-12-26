//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// INVLPG is an invalid opcode before the 486 and with a register operand.
    /// </summary>
    /// <remarks>
    /// i486 PRM 1992, INVLPG (486prm.txt lines 29271-29300): "This instruction is not supported
    /// on Intel386 processors", and "An invalid-opcode exception is generated when used with a
    /// register operand". Intel SDM vol. 2, INVLPG, gives the register case in real mode too.
    /// </remarks>
    [TestFixture]
    public class InvlpgInvalidFormsTests
    {
        private const uint Code = 0x10100u;   // 1000:0100

        [Test]
        public void OnA386_IsAnInvalidOpcode()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80386, 0x0F, 0x01, 0x3F);   // invlpg [bx]

            cpu.ExecuteOne();

            AssertInvalidOpcode(cpu);
        }

        [Test]
        public void WithARegisterOperand_IsAnInvalidOpcode()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80486, 0x0F, 0x01, 0xF8);   // invlpg with mod 3

            cpu.ExecuteOne();

            AssertInvalidOpcode(cpu);
        }

        [Test]
        public void OnA486_WithAMemoryOperand_Runs()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80486, 0x0F, 0x01, 0x3F);   // invlpg [bx]

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "no exception");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0103), "the next instruction");
        }

        private static void AssertInvalidOpcode(Cpu8086 cpu)
        {
            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0600), "interrupt 6 taken");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0020));
        }

        // Real mode: CS = DS = 1000, IP = 0100, SS = 2000, SP = 0100. Vector 6 -> 0600:0020.
        private static (Cpu8086 cpu, TestBus bus) MakeRealMode(CpuLevel level, params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            Translation.SegmentLoader.Load(ref s, 1, 0x1000);
            Translation.SegmentLoader.Load(ref s, 3, 0x1000);
            Translation.SegmentLoader.Load(ref s, 2, 0x2000);
            s.EIP = 0x0100;
            s.ESP = 0x0100;
            bus.Memory[6 * 4 + 0] = 0x20;
            bus.Memory[6 * 4 + 2] = 0x00;
            bus.Memory[6 * 4 + 3] = 0x06;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[Code + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
