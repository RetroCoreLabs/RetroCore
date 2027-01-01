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
    /// <see cref="CpuLevel.Intel80486DX"/> is the later Intel486 DX, an SL Enhanced part: it
    /// has the CPUID instruction, an ID flag a program can flip, its signature in EDX after
    /// reset, CR4, and the math unit always on the chip.
    /// </summary>
    /// <remarks>
    /// <para>Source for CPUID, the ID flag and the reset signature: "Intel486 Microprocessor
    /// Family Data Sheet Addendum: SL Enhanced Intel486 Microprocessor Family", order number
    /// 241696-002, November 1993, sections 5.4 and 5.4.1 (pages 2-755 and 2-756 of the data
    /// book "Intel Microprocessors Volume 2", 1994).</para>
    /// <para>The stepping digit of the signature (the 5 in 0415h) is NOT from Intel; the
    /// addendum says "Please contact Intel for stepping ID details". What CR4 does on this part
    /// is in no Intel document found (see
    /// <c>Instructions.OpMovCrFromReg_0F22</c>). Both are in BUGS.md.</para>
    /// <para>The early 486 (<see cref="CpuLevel.Intel80486"/>) has none of this:
    /// <see cref="Early486Tests"/>.</para>
    /// </remarks>
    [TestFixture]
    public class Later486DxTests
    {
        private const int CodeBase = 0x10000;

        [Test]
        public void Cpuid_Function0_AnswersGenuineIntel_AndHighestFunction1()
        {
            // "EAX 1, EBX 756E6547, ECX 6C65746E, EDX 49656E69" (addendum page 2-755).
            var (cpu, _) = Make(0x0F, 0xA2);
            cpu.Registers.EAX = 0;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EAX, Is.EqualTo(1u), "highest function");
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0x756E6547u), "Genu");
            Assert.That(cpu.Registers.EDX, Is.EqualTo(0x49656E69u), "ineI");
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0x6C65746Eu), "ntel");
            Assert.That(cpu.Registers.IP, Is.EqualTo(2), "CPUID is two bytes and raises nothing");
        }

        [Test]
        public void Cpuid_Function1_AnswersFamily4Model1_AndTheMathUnitBitOnly()
        {
            // "EAX[7:4] Model: i486 DX CPU = 1 ... EAX[11:8] Family: i486 CPU = 4 ...
            // EBX 00000000, ECX 00000000, EDX 00000001, bit 0 = FPU" (addendum page 2-756).
            var (cpu, _) = Make(0x0F, 0xA2);
            cpu.Registers.EAX = 1;

            cpu.ExecuteOne();

            Assert.That((cpu.Registers.EAX >> 8) & 0xFu, Is.EqualTo(4u), "family");
            Assert.That((cpu.Registers.EAX >> 4) & 0xFu, Is.EqualTo(1u), "model: i486 DX");
            Assert.That(cpu.Registers.EAX >> 12, Is.EqualTo(0u), "bits 12 and up");
            // The stepping digit is the owner's choice of 2026-12-26, not Intel's.
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x00000415u), "the whole signature");
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.EDX, Is.EqualTo(1u), "bit 0 = FPU, nothing else");
        }

        [TestCase(2u)]
        [TestCase(0x80000000u)]
        [TestCase(0xFFFFFFFFu)]
        public void Cpuid_FunctionAbove1_AnswersZeroInAllFourRegisters(uint function)
        {
            // "When the parameter passed in EAX is greater than one ... EAX 00000000, EBX
            // 00000000, ECX 00000000, EDX 00000000" (addendum page 2-756).
            var (cpu, _) = Make(0x0F, 0xA2);
            cpu.Registers.EAX = function;
            cpu.Registers.EBX = 0x11111111;
            cpu.Registers.ECX = 0x22222222;
            cpu.Registers.EDX = 0x33333333;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EAX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.EDX, Is.EqualTo(0u));
        }

        [Test]
        public void Cpuid_ChangesNoFlag()
        {
            // "Flags Affected: No flags are affected" (addendum page 2-756).
            var (cpu, _) = Make(0x0F, 0xA2);
            FlagCompute.UnpackEFlags(ref cpu.Registers.State, 0x00000AD7u);
            uint before = FlagCompute.PackEFlags(ref cpu.Registers.State);
            cpu.Registers.EAX = 1;

            cpu.ExecuteOne();

            Assert.That(FlagCompute.PackEFlags(ref cpu.Registers.State), Is.EqualTo(before));
        }

        [Test]
        public void Reset_LeavesTheSignatureInEdx_TheIdFlagClear_AndCr4Zero()
        {
            // "The value returned in EAX after CPUID instruction execution is identical to the
            // value loaded into EDX upon device reset" (page 2-756); "This bit is reset to zero
            // upon device reset" (page 2-755).
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486DX);
            cpu.Registers.State.Id = true;
            cpu.Registers.State.CR4 = 0x10;

            cpu.Reset();

            Assert.That(cpu.Registers.EDX, Is.EqualTo(0x00000415u), "EDX after reset");
            Assert.That(cpu.Registers.State.Id, Is.False, "ID flag after reset");
            Assert.That(cpu.Registers.State.CR4, Is.EqualTo(0u), "CR4 after reset");
        }

        [Test]
        public void Reset_OnTheEarly486_LeavesEdxZero()
        {
            // Only the later 486 DX has the signature modelled.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);

            cpu.Reset();

            Assert.That(cpu.Registers.EDX, Is.EqualTo(0u));
        }

        [Test]
        public void Popfd_CanSetAndClearTheIdFlag()
        {
            // "a user-modifiable bit in position EFLAGS.21, referred to as the EFLAGS.ID bit"
            // (addendum page 2-755). 66 9D = POPFD, twice: first with bit 21 set, then clear.
            var (cpu, bus) = Make(0x66, 0x9D, 0x66, 0x9D);
            WriteDword(bus, 0x30100, 0x00200002u);
            WriteDword(bus, 0x30104, 0x00000002u);

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.Id, Is.True, "set by POPFD");
            Assert.That(FlagCompute.PackEFlags(ref cpu.Registers.State) & FlagCompute.F_ID, Is.Not.Zero, "read back in EFLAGS");

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.Id, Is.False, "cleared by POPFD");
        }

        [Test]
        public void Iretd_CanSetTheIdFlag()
        {
            // 66 CF = IRETD in real mode: pops EIP, CS and EFLAGS as three dwords.
            var (cpu, bus) = Make(0x66, 0xCF);
            WriteDword(bus, 0x30100, 0x00000010u);
            WriteDword(bus, 0x30104, 0x00001000u);
            WriteDword(bus, 0x30108, 0x00200002u);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0010), "returned to 1000:0010");
            Assert.That(cpu.Registers.State.Id, Is.True, "set by IRETD");
        }

        [Test]
        public void TheMathUnit_IsFittedFromTheStart_AndCannotBeTakenOut()
        {
            // CPUID says "bit 0 = FPU", so the processor cannot be without the unit.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486DX);

            Assert.That(cpu.FloatUnit, Is.Not.Null, "fitted by the constructor");
            Assert.Throws<System.InvalidOperationException>(() => cpu.FitMathUnit(false));
            Assert.That(cpu.FloatUnit, Is.Not.Null, "still fitted after the refused call");
            cpu.Reset();
            Assert.That(cpu.FloatUnit, Is.Not.Null, "still fitted after reset");
        }

        [Test]
        public void MovToAndFromCr4_KeepsTheValueWritten()
        {
            // 0F 22 E0 = MOV CR4,EAX; 0F 20 E3 = MOV EBX,CR4. CR4 is a plain register
            // on this part, every bit kept (chosen, no Intel document found).
            var (cpu, _) = Make(0x0F, 0x22, 0xE0, 0x0F, 0x20, 0xE3);
            cpu.Registers.EAX = 0x00000013u;
            cpu.Registers.EBX = 0xFFFFFFFFu;

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.CR4, Is.EqualTo(0x00000013u), "stored");

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.EBX, Is.EqualTo(0x00000013u), "read back");
            Assert.That(cpu.Registers.IP, Is.EqualTo(6), "both ran without a fault");
        }

        [TestCase((byte)0x22, (byte)0xC8, "MOV CR1,EAX")]
        [TestCase((byte)0x20, (byte)0xC8, "MOV EAX,CR1")]
        [TestCase((byte)0x22, (byte)0xE8, "MOV CR5,EAX")]
        [TestCase((byte)0x20, (byte)0xF8, "MOV EAX,CR7")]
        public void MovWithCr1OrCr5ToCr7_IsStillAnInvalidInstruction(byte opcode, byte modRm, string what)
        {
            // Intel's data book for the family (241731-002, section 4.2.3.1) has CR0, CR2, CR3 and CR4
            // and calls CR1 reserved. #UD for the others is our reading (OpMovCrFromReg_0F22).
            var (cpu, bus) = Make(0x0F, opcode, modRm);
            SystemInstructionsOutsideProtectedModeTests.SeedRealModeInvalidOpcodeVector(bus);

            cpu.ExecuteOne();

            SystemInstructionsOutsideProtectedModeTests.AssertRealModeInvalidOpcode(cpu, bus, "later 486 DX " + what);
        }

        [Test]
        public void EveryInstructionButCpuid_IsThe486s_WithThe486sClockCounts()
        {
            // The later 486 DX adds one instruction, CPUID at 0F A2, and takes the 486's clock
            // counts (CpuLevel.Intel80486DX remarks).
            DispatchTable early = new DispatchTable(CpuLevel.Intel80486);
            DispatchTable later = new DispatchTable(CpuLevel.Intel80486DX);

            for (int op = 0; op < 256; op++)
            {
                Assert.That(later.Primary[op], Is.EqualTo(early.Primary[op]), "handler of " + op.ToString("X2"));
                Assert.That(later.CostReg[op], Is.EqualTo(early.CostReg[op]), "register count of " + op.ToString("X2"));
                Assert.That(later.CostMem[op], Is.EqualTo(early.CostMem[op]), "memory count of " + op.ToString("X2"));
                Assert.That(later.IsGroup[op], Is.EqualTo(early.IsGroup[op]), "group flag of " + op.ToString("X2"));
                Assert.That(later.SecondaryIsGroup[op], Is.EqualTo(early.SecondaryIsGroup[op]), "group flag of 0F " + op.ToString("X2"));
                Assert.That(later.SecondaryCostTaken[op], Is.EqualTo(early.SecondaryCostTaken[op]), "taken count of 0F " + op.ToString("X2"));
                if (op == 0xA2)
                {
                    continue;
                }
                Assert.That(later.Secondary[op], Is.EqualTo(early.Secondary[op]), "handler of 0F " + op.ToString("X2"));
                Assert.That(later.SecondaryCostReg[op], Is.EqualTo(early.SecondaryCostReg[op]), "register count of 0F " + op.ToString("X2"));
                Assert.That(later.SecondaryCostMem[op], Is.EqualTo(early.SecondaryCostMem[op]), "memory count of 0F " + op.ToString("X2"));
            }
            for (int i = 0; i < 256 * 8; i++)
            {
                Assert.That(later.GroupCostReg[i], Is.EqualTo(early.GroupCostReg[i]), "group register count " + i);
                Assert.That(later.GroupCostMem[i], Is.EqualTo(early.GroupCostMem[i]), "group memory count " + i);
                Assert.That(later.SecondaryGroupCostReg[i], Is.EqualTo(early.SecondaryGroupCostReg[i]), "0F group register count " + i);
                Assert.That(later.SecondaryGroupCostMem[i], Is.EqualTo(early.SecondaryGroupCostMem[i]), "0F group memory count " + i);
            }
            Assert.That(later.PrefetchBase, Is.EqualTo(early.PrefetchBase));
            Assert.That(later.PrefetchPerByte, Is.EqualTo(early.PrefetchPerByte));
            Assert.That(later.OverrideCost, Is.EqualTo(early.OverrideCost));
            Assert.That(later.Secondary[0xA2], Is.Not.EqualTo(early.Secondary[0xA2]), "0F A2 is CPUID on the later 486 DX only");
        }

        // Real mode at 1000:0000 with the given code, SS:SP = 3000:0100.
        private static (Cpu8086 cpu, TestBus bus) Make(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486DX);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.SP = 0x0100;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        private static void WriteDword(TestBus bus, int address, uint value)
        {
            bus.Memory[address] = (byte)value;
            bus.Memory[address + 1] = (byte)(value >> 8);
            bus.Memory[address + 2] = (byte)(value >> 16);
            bus.Memory[address + 3] = (byte)(value >> 24);
        }
    }
}
