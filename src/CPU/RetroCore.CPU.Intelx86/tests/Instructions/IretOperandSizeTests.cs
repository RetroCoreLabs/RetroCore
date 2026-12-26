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
    /// IRET pops a 16-bit or a 32-bit frame by the instruction's operand size, which an
    /// operand-size prefix changes, not by the code segment's default size alone.
    /// </summary>
    /// <remarks>
    /// The i486 Programmer's Reference Manual (1992), IRET, picks the frame with
    /// "IF OperandSize = 32 (* Instruction = IRETD *)" (486prm.txt lines 29334 and 29343) and,
    /// in protected mode, "IF OperandSize=32 THEN Third word on stack must be within stack
    /// limits" (STACK-RETURN). OperandSize is the code segment's default flipped by a 66
    /// prefix. Until 2026-11-10 the core took a 32-bit frame whenever the code segment was
    /// 32-bit, so 66 CF there popped dwords.
    /// </remarks>
    [TestFixture]
    public class IretOperandSizeTests
    {
        [Test]
        public void IretWithOperandSizePrefix_In32BitSegment_PopsA16BitFrame()
        {
            // Ring 0, 32-bit code segment 08, stack at 9000: IP 1234, CS 0008, FLAGS 0002.
            var (cpu, bus) = LtrTests.Make(0x89, 0x0000);
            ref CpuState8086 s = ref cpu.Registers.State;
            bus.Memory[0x5000] = 0x66;   // operand size 16
            bus.Memory[0x5001] = 0xCF;   // iret
            bus.Memory[0x9000] = 0x34;
            bus.Memory[0x9001] = 0x12;
            bus.Memory[0x9002] = 0x08;
            bus.Memory[0x9003] = 0x00;
            bus.Memory[0x9004] = 0x02;
            bus.Memory[0x9005] = 0x00;
            bus.Memory[0x9006] = 0xFF;   // what a dword frame would read as the high halves
            bus.Memory[0x9007] = 0xFF;

            cpu.ExecuteOne();

            Assert.That(s.EIP, Is.EqualTo(0x1234u), "IP from the first word");
            Assert.That(s.CS, Is.EqualTo((ushort)0x0008), "CS from the second word");
            Assert.That(s.ESP, Is.EqualTo(0x9006u), "three words popped");
        }
    }
}
