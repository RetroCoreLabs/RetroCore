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
    /// A repeated operand-size (66) or address-size (67) prefix still means the non-default
    /// size; the second copy does not switch it back.
    /// </summary>
    /// <remarks>
    /// The 80386 Programmer's Reference Manual, section 16.2, says the prefixes "reverse the
    /// default size selected by the D-bit", and Table 17-1 "Effective Size Attributes" lists
    /// only whether each prefix is present (Y or N), never a count. Windows 3.1's VGA.DRV
    /// carries 67 67 2E FF A2 5A 1B 00 00 at segment 2 offset 1B4D (jmp cs:[edx+1B5A]); a
    /// CPU that counted the prefixes as a toggle read it as jmp cs:[bp+si+1B5A] and Windows
    /// Setup stopped with a General Protection Fault in VGA.DRV at 0002:1B4D.
    /// </remarks>
    [TestFixture]
    public class RepeatedSizePrefixTests
    {
        private const int CodeBase = 0x10000; // CS=0x1000, IP=0.
        private const int DataBase = 0x20000; // DS=0x2000.

        [Test]
        public void TwoAddressSizePrefixes_InA16BitSegment_Use32BitAddressing()
        {
            // 67 67 8B 18 — mov bx, [eax]. Read as two toggles it would be mov bx, [bx+si].
            var (cpu, bus) = MakeCpu(0x67, 0x67, 0x8B, 0x18);
            cpu.Registers.EAX = 0x00000020;
            cpu.Registers.BX = 0x0000;
            cpu.Registers.SI = 0x0040;
            bus.Memory[DataBase + 0x20] = 0x34;
            bus.Memory[DataBase + 0x21] = 0x12;
            bus.Memory[DataBase + 0x40] = 0x78;
            bus.Memory[DataBase + 0x41] = 0x56;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BX, Is.EqualTo(0x1234), "the word at DS:[EAX], not DS:[BX+SI]");
            Assert.That(cpu.Registers.IP, Is.EqualTo(4));
        }

        [Test]
        public void TwoOperandSizePrefixes_InA16BitSegment_Use32BitOperands()
        {
            // 66 66 B8 78 56 34 12 — mov eax, 0x12345678 (a 4-byte immediate).
            var (cpu, _) = MakeCpu(0x66, 0x66, 0xB8, 0x78, 0x56, 0x34, 0x12);
            cpu.Registers.EAX = 0;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x12345678u));
            Assert.That(cpu.Registers.IP, Is.EqualTo(7), "the immediate is a dword");
        }

        [Test]
        public void Disassembler_TwoAddressSizePrefixes_Shows32BitAddress()
        {
            var (cpu, _) = MakeCpu(0x67, 0x67, 0x8B, 0x18);

            Assert.That(cpu.Disassembler.DisassembleSingleInstruction(CodeBase), Is.EqualTo("mov bx, ds:[eax]"));
        }

        /// <summary>
        /// Builds an 80386-level CPU in real mode with the code at CS:IP.
        /// </summary>
        /// <param name="code">
        /// The instruction bytes.
        /// </param>
        /// <returns>
        /// The CPU and its bus.
        /// </returns>
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
