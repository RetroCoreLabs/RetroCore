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
    /// CPU faults found by the test386.asm ROM on 2026-11-10, each pinned by the manual rule it
    /// broke.
    /// </summary>
    /// <remarks>
    /// <para>test386.asm says of itself that it "was never tested on real hardware", so each
    /// expectation here cites Intel's manuals, not the ROM.</para>
    /// <para>Sources: the i486 Programmer's Reference Manual (1992) as 486prm.txt, and the Intel
    /// SDM volume 2 instruction pages for the cases the i486 manual leaves open.</para>
    /// </remarks>
    [TestFixture]
    public class Test386FindingsTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint CodeBase = 0x00005000u;
        private const uint SmallStackBase = 0x00030000u;

        private const ushort Code32 = 0x08;
        private const ushort Flat32 = 0x10;
        private const ushort Small16 = 0x18;   // base 30000, limit 0FFF, 16-bit (B = 0)

        /// <summary>
        /// A read-only data segment, base 0, limit 4 GB, in <see cref="MakeRing0"/>'s GDT.
        /// </summary>
        internal const ushort ReadOnly32 = 0x20;

        // #SS handler at 0008:00003000, #GP handler at 0008:00002000.
        private const uint StackFaultHandler = 0x3000u;
        internal const uint GeneralProtectionHandler = 0x2000u;

        [Test]
        public void MovSs_WithASelectorPastTheGdtLimit_IsGeneralProtection_WithTheSelector()
        {
            // i486 PRM, MOV (486prm.txt lines 31023-31027): an index outside the table is
            // #GP(selector); only a not-present SS segment is #SS.
            var (cpu, bus) = MakeRing0(0x8E, 0xD0);   // mov ss,ax
            cpu.Registers.State.EAX = 0xFFF8;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(GeneralProtectionHandler), "#GP, not #SS");
            Assert.That(bus.ReadMemory32(0x7FF0), Is.EqualTo(0xFFF8u), "error code is the selector");
        }

        [Test]
        public void AnOperandThroughSs_PastItsLimit_IsAStackFault()
        {
            // i486 PRM, MOV (486prm.txt lines 31057-31060): "#SS(0) for an illegal address in
            // the SS segment".
            var (cpu, bus) = MakeRing0(0x36, 0xA1, 0x00, 0x20, 0x00, 0x00);   // mov eax,[ss:00002000]
            UseSmallStack(cpu, 0x0F00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(StackFaultHandler), "#SS");
            Assert.That(bus.ReadMemory32(SmallStackBase + 0x0F00 - 16), Is.EqualTo(0u), "error code 0");
        }

        [Test]
        public void TheSameOperandThroughDs_IsGeneralProtection()
        {
            // Same rule: "#GP(0) for an illegal memory operand effective address in the CS, DS,
            // ES, FS, or GS segments".
            var (cpu, bus) = MakeRing0(0xA1, 0x00, 0x20, 0x00, 0x00);   // mov eax,[00002000]
            SegmentLoader.Load(ref cpu.Registers.State, 3, Small16);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(GeneralProtectionHandler), "#GP");
            Assert.That(bus.ReadMemory32(0x7FF0), Is.EqualTo(0u), "error code 0");
        }

        [Test]
        public void Enter32_OnA16BitStack_TakesTheWholeEspAsTheFramePointer()
        {
            // i486 PRM, ENTER (486prm.txt lines 25662-25685): "frame-ptr <- eSP ... ELSE EBP <-
            // frame-ptr". The pushes move SP only, but EBP gets the whole ESP.
            var (cpu, bus) = MakeRing0(0xC8, 0x08, 0x00, 0x00);   // enter 8,0 (32-bit operand size)
            UseSmallStack(cpu, 0x00010F00);
            cpu.Registers.State.EBP = 0x12345678;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EBP, Is.EqualTo(0x00010EFCu), "EBP is the whole ESP after the push");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00010EF4u), "SP moved, the upper half did not");
            Assert.That(bus.ReadMemory32(SmallStackBase + 0x0EFC), Is.EqualTo(0x12345678u), "old EBP pushed");
        }

        [Test]
        public void Enter_WhoseFinalStackPointerIsPastTheLimit_FaultsBeforeChangingAnything()
        {
            // Intel SDM vol. 2, ENTER: "#SS(0) If the new value of the SP or ESP register is
            // outside the stack segment limit", and a write at the final stack pointer is checked.
            // SP 0010 minus 4 minus 20h wraps to FFEC, past the 0FFF limit.
            var (cpu, bus) = MakeRing0(0xC8, 0x20, 0x00, 0x00);   // enter 20h,0
            UseSmallStack(cpu, 0x0010);
            cpu.Registers.State.EBP = 0x12345678;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(StackFaultHandler), "#SS");
            Assert.That(cpu.Registers.State.EBP, Is.EqualTo(0x12345678u), "EBP unchanged");
            Assert.That(bus.ReadMemory32(SmallStackBase + 0x0000), Is.EqualTo(0u), "error code 0");
            Assert.That(bus.ReadMemory32(SmallStackBase + 0x0004), Is.EqualTo(CodeBase), "the saved EIP is the ENTER");
        }

        [Test]
        public void Smsw_IntoA32BitRegister_StoresAllOfCr0()
        {
            // Intel calls the upper half "undefined"; silicon is reported to store all of CR0
            // (see InstructionsSystem SmswImpl for the sources and what is not verified).
            var (cpu, _) = MakeRing0(0x0F, 0x01, 0xE0);   // smsw eax
            cpu.Registers.State.CR0 |= 0x00010000u;   // WP, in the upper half
            cpu.Registers.State.EAX = 0xDEADBEEF;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(cpu.Registers.State.CR0));
        }

        [Test]
        public void AnInterruptFromV86_ThroughA16BitGate_PushesWords()
        {
            // Intel SDM vol. 2, INT n, INTERRUPT-FROM-VIRTUAL-8086-MODE: "Following pushes are
            // 16 bits for 16-bit IDT gates and 32 bits for 32-bit IDT gates". The monitor stack
            // starts at 0800 (V86TrapRestartTests.MakeV86); nine words take it to 07EE.
            var (cpu, bus) = V86TrapRestartTests.MakeV86(0xCD, 0x21);   // int 21h
            cpu.Registers.State.Iopl = 3;
            uint gate = IdtBase + 0x21u * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x30;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0xE6;   // present, DPL 3 (INT n from CPL 3), 16-bit interrupt gate

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.False, "the monitor was entered");
            Assert.That(s.EIP, Is.EqualTo(0x3000u));
            Assert.That(s.ESP, Is.EqualTo(0x07EEu), "18 bytes pushed");
            Assert.That(ReadWord(bus, 0x07EE), Is.EqualTo((ushort)0x0102), "IP after the INT");
            Assert.That(ReadWord(bus, 0x07F0), Is.EqualTo((ushort)0x1000), "CS");
            Assert.That(ReadWord(bus, 0x07F4), Is.EqualTo((ushort)0xFFF0), "SP");
            Assert.That(ReadWord(bus, 0x07F6), Is.EqualTo((ushort)0x2000), "SS");
            Assert.That(ReadWord(bus, 0x07F8), Is.EqualTo((ushort)0x3000), "ES");
            Assert.That(ReadWord(bus, 0x07FA), Is.EqualTo((ushort)0x3000), "DS");
        }

        [Test]
        public void IntN_LoadsCs_WithItsPrivilegeBitsSetToTheNewCpl()
        {
            // i486 PRM, INT n (486prm.txt lines 29088-29089 and 29153): "Set RPL of CS to CPL".
            // The gate names 000B (privilege bits 3) for a ring 0 segment; CS must read 0008.
            var (cpu, bus) = MakeRing0(0xCD, 0x40);   // int 40h
            SeedGate(bus, 0x40, 0x4000);
            bus.Memory[IdtBase + 0x40u * 8u + 2] = (byte)(Code32 | 3);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x4000u));
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(Code32), "privilege bits are the CPL, 0");
        }

        [Test]
        public void IntN_ThroughA16BitGate_UsesOnlyTheLowOffsetWord()
        {
            // i486 PRM, INT n (486prm.txt lines 29147-29151): a 16-bit gate gives
            // "CS:IP <- selector:offset"; its upper offset bytes are not part of the target.
            var (cpu, bus) = MakeRing0(0xCD, 0x41);   // int 41h
            uint gate = IdtBase + 0x41u * 8u;
            SeedGate(bus, 0x41, 0x4000);
            bus.Memory[gate + 5] = 0x86;   // present, DPL 0, 16-bit interrupt gate
            bus.Memory[gate + 6] = 0x34;
            bus.Memory[gate + 7] = 0x12;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x4000u), "bytes 6 and 7 of the gate are ignored");
        }

        private static void UseSmallStack(Cpu8086 cpu, uint esp)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            SegmentLoader.Load(ref s, 2, Small16);
            s.ESP = esp;
        }

        private static ushort ReadWord(TestBus bus, uint address)
        {
            return (ushort)(bus.Memory[address] | (bus.Memory[address + 1] << 8));
        }

        // An 80486 in protected mode at ring 0, paging off: CS = 0008 (flat, 32-bit) at
        // EIP = 5000, SS = DS = ES = 0010 (flat, 32-bit), ESP = 8000. Selector 0018 is a 16-bit
        // data segment at 30000 with limit 0FFF, and 0020 a flat read-only data segment. IDT 0Ch
        // and 0Dh are 32-bit interrupt gates. The #GP error code lands at 7FF0.
        internal static (Cpu8086 cpu, TestBus bus) MakeRing0(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            SeedSegment(bus, GdtBase + Code32, 0x00000000u, 0xFFFFF, 0x9A, 0xC0);
            SeedSegment(bus, GdtBase + Flat32, 0x00000000u, 0xFFFFF, 0x92, 0xC0);
            SeedSegment(bus, GdtBase + Small16, SmallStackBase, 0x00FFF, 0x92, 0x00);
            SeedSegment(bus, GdtBase + ReadOnly32, 0x00000000u, 0xFFFFF, 0x90, 0xC0);
            SeedGate(bus, 0x0C, StackFaultHandler);
            SeedGate(bus, 0x0D, GeneralProtectionHandler);

            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0x27;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref s, 1, Code32);
            SegmentLoader.Load(ref s, 2, Flat32);
            SegmentLoader.Load(ref s, 3, Flat32);
            SegmentLoader.Load(ref s, 0, Flat32);
            s.EIP = CodeBase;
            s.ESP = 0x8000;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        private static void SeedSegment(TestBus bus, uint at, uint baseAddress, uint limit, byte access, byte flags)
        {
            bus.Memory[at + 0] = (byte)limit;
            bus.Memory[at + 1] = (byte)(limit >> 8);
            bus.Memory[at + 2] = (byte)baseAddress;
            bus.Memory[at + 3] = (byte)(baseAddress >> 8);
            bus.Memory[at + 4] = (byte)(baseAddress >> 16);
            bus.Memory[at + 5] = access;
            bus.Memory[at + 6] = (byte)(flags | ((limit >> 16) & 0x0F));
            bus.Memory[at + 7] = (byte)(baseAddress >> 24);
        }

        private static void SeedGate(TestBus bus, int vector, uint handler)
        {
            uint gate = IdtBase + (uint)vector * 8u;
            bus.Memory[gate + 0] = (byte)handler;
            bus.Memory[gate + 1] = (byte)(handler >> 8);
            bus.Memory[gate + 2] = (byte)Code32;
            bus.Memory[gate + 5] = 0x8E;   // present, DPL 0, 32-bit interrupt gate
        }
    }
}
