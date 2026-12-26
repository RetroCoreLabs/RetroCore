//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// LGDT, LIDT, SGDT and SIDT: the register forms, and how SGDT/SIDT store the 6 bytes.
    /// </summary>
    /// <remarks>
    /// A register operand is an invalid opcode: i486 PRM 1992, SGDT/SIDT ("Interrupt 6 if the
    /// destination operand is a register", 486prm.txt lines 33275 and 33283) and LGDT/LIDT
    /// ("#UD if the source operand is a register", lines 30368-30375); 80286 PRM, #UD case 5
    /// ("LGDT AX", 286prm.txt line 9960). SGDT/SIDT on the 386 and 486 store an aligned word
    /// followed by a doubleword, which is why a store at privilege 3 with alignment checking on
    /// faults at a multiple of 4 and not at 2 MOD 4 (486prm.txt lines 6936-6944, 11108-11112).
    /// </remarks>
    [TestFixture]
    public class DescriptorTableRegisterStoreTests
    {
        private const uint RealCode = 0x10100u;     // 1000:0100
        private const uint V86Data = 0x30000u;      // DS = 3000 in the virtual-8086 setup
        private const uint AlignmentCheckFrameError = 0x07D8u;
        private const uint AlignmentCheckFrameEip = 0x07DCu;

        [TestCase((byte)0xC0, "SGDT AX")]
        [TestCase((byte)0xC8, "SIDT AX")]
        [TestCase((byte)0xD0, "LGDT AX")]
        [TestCase((byte)0xD8, "LIDT AX")]
        public void RegisterOperand_OnA486_IsAnInvalidOpcode(byte modRm, string what)
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80486, 0x0F, 0x01, modRm);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0600), what + ": interrupt 6 taken");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0020), what);
        }

        [Test]
        public void LgdtWithARegisterOperand_LeavesTheGdtrAsItWas()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80486, 0x0F, 0x01, 0xD0);   // lgdt ax
            cpu.Registers.State.GdtrBase = 0x00012340u;
            cpu.Registers.State.GdtrLimit = 0x0077;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.GdtrBase, Is.EqualTo(0x00012340u));
            Assert.That(cpu.Registers.State.GdtrLimit, Is.EqualTo((ushort)0x0077));
        }

        [Test]
        public void LidtWithARegisterOperand_On286_IsAnInvalidOpcode()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80286, 0x0F, 0x01, 0xD8);   // lidt ax

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x0600), "interrupt 6 taken");
        }

        [Test]
        public void SgdtAtPrivilege3_AtAMultipleOf4_WithAlignmentChecking_IsAnAlignmentFault()
        {
            // The limit word at 6000 is aligned; the base doubleword at 6002 is not.
            var (cpu, bus) = MakeV86WithAlignmentChecking(0x0F, 0x01, 0x06, 0x00, 0x60);   // sgdt [6000]

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.False, "the handler was entered");
            Assert.That(s.EIP, Is.EqualTo(0x00003000u), "the #AC handler");
            Assert.That(bus.ReadMemory32(AlignmentCheckFrameError), Is.EqualTo(0u), "error code 0");
            Assert.That(bus.ReadMemory32(AlignmentCheckFrameEip), Is.EqualTo(0x0100u), "the saved IP is the SGDT");
        }

        [Test]
        public void SgdtAtPrivilege3_At2Mod4_WithAlignmentChecking_StoresWithoutAFault()
        {
            // "placing the pseudo-descriptor at an odd word address (i.e., an address which is 2
            // MOD 4). This causes the processor to store an aligned word, followed by an aligned
            // doubleword" (486prm.txt lines 6940-6944).
            var (cpu, bus) = MakeV86WithAlignmentChecking(0x0F, 0x01, 0x06, 0x02, 0x60);   // sgdt [6002]
            cpu.Registers.State.GdtrBase = 0x00ABCDEFu;
            cpu.Registers.State.GdtrLimit = 0x1234;

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.True, "no fault");
            Assert.That(s.EIP, Is.EqualTo(0x0105u), "SGDT ran");
            Assert.That(bus.Memory[V86Data + 0x6002], Is.EqualTo((byte)0x34));
            Assert.That(bus.Memory[V86Data + 0x6003], Is.EqualTo((byte)0x12));
            Assert.That(bus.ReadMemory32(V86Data + 0x6004), Is.EqualTo(0x00ABCDEFu));
        }

        [Test]
        public void SidtAtPrivilege3_AtAMultipleOf4_WithAlignmentChecking_IsAnAlignmentFault()
        {
            var (cpu, _) = MakeV86WithAlignmentChecking(0x0F, 0x01, 0x0E, 0x00, 0x60);   // sidt [6000]

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00003000u), "the #AC handler");
        }

        [Test]
        public void SgdtAtPrivilege3_AtAMultipleOf4_WithoutAlignmentChecking_Stores()
        {
            var (cpu, bus) = MakeV86WithAlignmentChecking(0x0F, 0x01, 0x06, 0x00, 0x60);   // sgdt [6000]
            cpu.Registers.State.Ac = false;
            cpu.Registers.State.GdtrBase = 0x00ABCDEFu;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.Vm, Is.True, "no fault");
            Assert.That(bus.ReadMemory32(V86Data + 0x6002), Is.EqualTo(0x00ABCDEFu));
        }

        [Test]
        public void UnalignedWordReadInVirtual8086Mode_WithAlignmentChecking_IsAnAlignmentFault()
        {
            // Virtual-8086 mode runs at privilege 3 (i486 PRM section 9.9.16: "CPL is 3").
            var (cpu, _) = MakeV86WithAlignmentChecking(0xA1, 0x01, 0x60);   // mov ax,[6001]

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00003000u), "the #AC handler");
        }

        [Test]
        public void UnalignedWordReadInRealMode_WithAmAndAcSet_DoesNotFault()
        {
            var (cpu, _) = MakeRealMode(CpuLevel.Intel80486, 0xA1, 0x01, 0x60);   // mov ax,[6001]
            cpu.Registers.State.CR0 |= 0x00040000u;
            cpu.Registers.State.Ac = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.CS, Is.EqualTo((ushort)0x1000), "no exception");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x0103));
        }

        // The virtual-8086 setup of V86TrapRestartTests (CS 1000, DS 3000, IP 0100, ring-0
        // stack at 0800) with CR0.AM and EFLAGS.AC set and vector 17 -> 0008:3000.
        private static (Cpu8086 cpu, TestBus bus) MakeV86WithAlignmentChecking(params byte[] code)
        {
            var (cpu, bus) = V86TrapRestartTests.MakeV86(code);
            uint gate = 0x00010000u + 17u * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x30;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;
            cpu.Registers.State.CR0 |= 0x00040000u;
            cpu.OnCr0Changed();
            cpu.Registers.State.Ac = true;
            return (cpu, bus);
        }

        // Real mode: CS = DS = 1000, IP = 0100, SS = 2000, SP = 0100. Vector 6 -> 0600:0020.
        private static (Cpu8086 cpu, TestBus bus) MakeRealMode(CpuLevel level, params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            SegmentLoader.Load(ref s, 1, 0x1000);
            SegmentLoader.Load(ref s, 3, 0x1000);
            SegmentLoader.Load(ref s, 2, 0x2000);
            s.EIP = 0x0100;
            s.ESP = 0x0100;
            bus.Memory[6 * 4 + 0] = 0x20;
            bus.Memory[6 * 4 + 2] = 0x00;
            bus.Memory[6 * 4 + 3] = 0x06;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[RealCode + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
