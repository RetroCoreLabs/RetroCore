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
    /// Far RET and IRET in protected mode: the stack pointer after RET with an immediate, and
    /// the data segment registers a return to a less privileged level clears.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), IRET RETURN-OUTER-LEVEL (486prm.txt
    /// lines 29540-29549): "FOR each of ES, FS, GS, and DS DO; IF the current value of the
    /// register is not valid for the outer level; THEN zero the register and clear the valid
    /// flag", where valid means "Selector index must be within descriptor table limits; AR
    /// byte must indicate data or readable code segment; IF segment is data or non-conforming
    /// code, THEN DPL must be >= CPL, or DPL must be >= RPL" (the 80386 manual's wording; the
    /// i486 scan garbles the operators). RET has the same block.</para>
    /// <para>The selectors used here have RPL 3 and DPL 0, which fail both halves of that
    /// last line, so the result does not depend on how its "or" is read.</para>
    /// <para>Each test starts at ring 0 with a 32-bit code segment (08) and stack (10) and
    /// returns to ring 3: code 23 (GDT 20h, DPL 3) and stack 2B (GDT 28h, DPL 3). DS = 13h
    /// (ring 0 data, RPL 3) must be cleared; ES = 2Bh (ring 3 data) must stay. Until
    /// 2026-11-10 neither return cleared anything.</para>
    /// </remarks>
    [TestFixture]
    public class ReturnInstructionTests
    {
        private const uint GdtBase = 0x00020000u;

        [Test]
        public void Iret_ToRing3_ClearsARing0DataSegment_KeepsARing3One()
        {
            var (cpu, bus) = Make(0xCF);   // iret (32-bit)
            WriteFrame(bus, 0x9000, 0x1000u, 0x23u, 0x00000002u, 0x8000u, 0x2Bu);

            cpu.ExecuteOne();

            AssertOuterReturn(cpu);
        }

        [Test]
        public void RetFar_ToRing3_ClearsARing0DataSegment_KeepsARing3One()
        {
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            WriteFrame(bus, 0x9000, 0x1000u, 0x23u, 0x8000u, 0x2Bu);

            cpu.ExecuteOne();

            AssertOuterReturn(cpu);
        }

        [Test]
        public void RetFarImmediate_SameLevel_On32BitStack_AddsToTheWholeEsp()
        {
            // "IF instruction has immediate operand THEN eSP <- eSP + imm16" (RET; the 32-bit
            // stack's B bit makes the stack pointer ESP). ESP = FFF0 pops EIP and CS to FFF8,
            // and + 10h crosses 64 KB to 10008. Until 2026-11-10 only SP was moved, giving 0008.
            var (cpu, bus) = Make(0xCA);   // retf 10h
            bus.Memory[0x5001] = 0x10;
            bus.Memory[0x5002] = 0x00;
            ref CpuState8086 s = ref cpu.Registers.State;
            s.ESP = 0xFFF0;
            WriteFrame(bus, 0xFFF0, 0x1000u, 0x08u);

            cpu.ExecuteOne();

            Assert.That(s.EIP, Is.EqualTo(0x1000u), "at the return address");
            Assert.That(s.ESP, Is.EqualTo(0x00010008u), "the whole ESP moved past the parameters");
        }

        [Test]
        public void RetFarImmediate_ToRing3_ReadsTheOuterStackPointerPastTheParameters()
        {
            // RET RETURN-TO-OUTER-PRIVILEGE-LEVEL: "Load CS:EIP from stack; ... Increment eSP by
            // 8 plus the immediate offset if it exists; Load SS:eSP from stack" (i486
            // Programmer's Reference Manual (1992), 486prm.txt lines 32710-32714; the 80386
            // manual reads the same). retf 8 over two dword parameters: the outer SS:ESP is
            // the pair after them. Until 2026-11-10 it was read from the parameters.
            // The outer ESP then also moves past the caller's copy of the parameters (8000 +
            // 8): Intel's later manuals print that step ("Release parameters from calling
            // procedure's stack"), the 80386 and i486 pseudo-code do not.
            var (cpu, bus) = Make(0xCA);   // retf 8
            bus.Memory[0x5001] = 0x08;
            bus.Memory[0x5002] = 0x00;
            WriteFrame(bus, 0x9000, 0x1000u, 0x23u, 0x11111111u, 0x22222222u, 0x8000u, 0x2Bu);

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.CS, Is.EqualTo((ushort)0x23), "returned to ring 3");
            Assert.That(s.SS, Is.EqualTo((ushort)0x2B), "SS from after the parameters");
            Assert.That(s.ESP, Is.EqualTo(0x8008u), "ESP from after the parameters, past the caller's copy");
        }

        [Test]
        public void Iret_SameLevel_OffsetPastTheCodeLimit_IsAGeneralProtectionFault()
        {
            // RETURN-SAME-LEVEL: "Instruction pointer must be within code segment boundaries,
            // else #GP(0)" (i486 Programmer's Reference Manual (1992), IRET, 486prm.txt line
            // 29456). Code segment 30h has limit FFFh; the frame returns to 0030:2000. The
            // #GP is a fault on the IRET: nothing is popped and the saved EIP names it.
            var (cpu, bus) = Make(0xCF);   // iret (32-bit)
            SeedSmallCode(bus, GdtBase + 0x30);
            SeedGpGate(cpu, bus);
            WriteFrame(bus, 0x9000, 0x2000u, 0x30u, 0x00000002u);

            cpu.ExecuteOne();

            AssertGpOnTheReturn(cpu, bus, 0u);
        }

        [Test]
        public void RetFar_SameLevel_OffsetPastTheCodeLimit_IsAGeneralProtectionFault()
        {
            // RET: "IP must be in code segment limit ELSE #GP(0)" (486prm.txt line 32657, RET
            // RETURN-TO-SAME-PRIVILEGE-LEVEL).
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedSmallCode(bus, GdtBase + 0x30);
            SeedGpGate(cpu, bus);
            WriteFrame(bus, 0x9000, 0x2000u, 0x30u);

            cpu.ExecuteOne();

            AssertGpOnTheReturn(cpu, bus, 0u);
        }

        [Test]
        public void RetFar_SameLevel_NotPresentCodeSegment_IsSegmentNotPresent_BeforeTheLimitCheck()
        {
            // RET RETURN-TO-SAME-PRIVILEGE-LEVEL lists "Code segment must be present ELSE
            // #NP(selector)" before "IP must be in code segment limit ELSE #GP(0)" (i486
            // Programmer's Reference Manual (1992), 486prm.txt lines 32653-32657). Code segment
            // 30h is not present and its limit FFFh is below the return offset 2000h: the
            // presence check comes first, so the fault is #NP(30h). Windows reloads a discarded
            // code segment from that #NP. Until 2026-11-10 the limit was checked first, a
            // #GP(0) came instead, and Windows 95 Setup stopped with "SUWIN caused a General
            // Protection Fault in module SETUPX.DLL at 0002:2126", a RETF 8.
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedSmallCode(bus, GdtBase + 0x30);
            bus.Memory[GdtBase + 0x30 + 5] = 0x1A;   // code, not present
            SeedGate(cpu, bus, 0x0B);
            WriteFrame(bus, 0x9000, 0x2000u, 0x30u);

            cpu.ExecuteOne();

            AssertFaultOnTheReturn(cpu, bus, 0x30u, "the #NP handler");
        }

        [Test]
        public void Iret_SameLevel_NotPresentCodeSegment_IsSegmentNotPresent_BeforeTheLimitCheck()
        {
            // IRET RETURN-SAME-LEVEL: "Segment must be present, else #NP(Return selector);
            // Instruction pointer must be within code segment boundaries, else #GP(0)"
            // (486prm.txt lines 29452-29456).
            var (cpu, bus) = Make(0xCF);   // iret (32-bit)
            SeedSmallCode(bus, GdtBase + 0x30);
            bus.Memory[GdtBase + 0x30 + 5] = 0x1A;   // code, not present
            SeedGate(cpu, bus, 0x0B);
            WriteFrame(bus, 0x9000, 0x2000u, 0x30u, 0x00000002u);

            cpu.ExecuteOne();

            AssertFaultOnTheReturn(cpu, bus, 0x30u, "the #NP handler");
        }

        [Test]
        public void RetFar_NullCodeSelector_IsGeneralProtectionWithErrorCodeZero()
        {
            // "Return selector must be non-null ELSE #GP(0)" (RET, 486prm.txt line 32643).
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedGpGate(cpu, bus);
            WriteFrame(bus, 0x9000, 0x1000u, 0x00u);

            cpu.ExecuteOne();

            AssertGpOnTheReturn(cpu, bus, 0u);
        }

        [Test]
        public void RetFar_ToADataSegment_IsGeneralProtectionWithTheSelector()
        {
            // "Descriptor AR byte must indicate code segment ELSE #GP(selector)" (RET,
            // 486prm.txt line 32646). Selector 10h is the ring 0 data segment.
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedGpGate(cpu, bus);
            WriteFrame(bus, 0x9000, 0x1000u, 0x10u);

            cpu.ExecuteOne();

            AssertGpOnTheReturn(cpu, bus, 0x10u);
        }

        [Test]
        public void RetFar_SameLevel_ToNonConformingCodeOfAnotherDpl_IsGeneralProtectionWithTheSelector()
        {
            // "IF non-conforming THEN code segment DPL must equal CPL ELSE #GP(selector)" (RET
            // SAME-LEVEL, 486prm.txt lines 32647-32649). Selector 20h has RPL 0 = CPL, but the
            // segment at GDT 20h is ring 3 code (DPL 3).
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedGpGate(cpu, bus);
            WriteFrame(bus, 0x9000, 0x1000u, 0x20u);

            cpu.ExecuteOne();

            AssertGpOnTheReturn(cpu, bus, 0x20u);
        }

        [Test]
        public void RetFar_ToRing3_StackSelectorOfACodeSegment_IsGeneralProtectionWithTheStackSelector()
        {
            // RET OUTER-PRIVILEGE-LEVEL, the return SS: "Descriptor AR byte must indicate a
            // writable data segment ELSE #GP(selector)" (486prm.txt lines 32700-32701). The
            // outer SS is 23h, the ring 3 CODE segment.
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedGpGate(cpu, bus);
            WriteFrame(bus, 0x9000, 0x1000u, 0x23u, 0x8000u, 0x23u);

            cpu.ExecuteOne();

            AssertGpOnTheReturn(cpu, bus, 0x20u);
        }

        [Test]
        public void RetFar_ToRing3_NotPresentStackSegment_IsSegmentNotPresentWithTheStackSelector()
        {
            // RET OUTER-PRIVILEGE-LEVEL, the return SS: "Segment must be present ELSE
            // #NP(selector)" (486prm.txt line 32704). GDT 38h is ring 3 data, not present.
            var (cpu, bus) = Make(0xCB);   // retf (32-bit)
            SeedDescriptor(bus, GdtBase + 0x38, 0x72);
            SeedGate(cpu, bus, 0x0B);
            WriteFrame(bus, 0x9000, 0x1000u, 0x23u, 0x8000u, 0x3Bu);

            cpu.ExecuteOne();

            AssertFaultOnTheReturn(cpu, bus, 0x38u, "the #NP handler");
        }

        // The #GP handler (0008:7000) runs with the given error code; its frame (pushed below
        // ESP 9000 on the ring 0 stack: error, EIP, CS, EFLAGS) names the return at 5000.
        private static void AssertGpOnTheReturn(Cpu8086 cpu, TestBus bus, uint error)
        {
            AssertFaultOnTheReturn(cpu, bus, error, "the #GP handler");
        }

        // The handler at 0008:7000 runs with the given error code; its frame (pushed below
        // ESP 9000 on the ring 0 stack: error, EIP, CS, EFLAGS) names the return at 5000.
        private static void AssertFaultOnTheReturn(Cpu8086 cpu, TestBus bus, uint error, string handler)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(0x7000u), handler);
            Assert.That(bus.ReadMemory32(0x8FF0), Is.EqualTo(error), "the error code");
            Assert.That(bus.ReadMemory32(0x8FF4), Is.EqualTo(0x5000u), "the saved EIP is the return instruction");
        }

        // GDT entry: ring 0 32-bit code, base 0, limit FFFh, byte granular.
        private static void SeedSmallCode(TestBus bus, uint addr)
        {
            bus.Memory[addr] = 0xFF;
            bus.Memory[addr + 1] = 0x0F;
            bus.Memory[addr + 5] = 0x9A;
            bus.Memory[addr + 6] = 0x40;
        }

        // IDT at 10000 with vector 0Dh a 32-bit interrupt gate to 0008:7000.
        private static void SeedGpGate(Cpu8086 cpu, TestBus bus)
        {
            SeedGate(cpu, bus, 0x0D);
        }

        // IDT at 10000 with the given vector a 32-bit interrupt gate to 0008:7000.
        private static void SeedGate(Cpu8086 cpu, TestBus bus, uint vector)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            s.IdtrBase = 0x00010000u;
            s.IdtrLimit = 0x07FF;
            uint gate = 0x00010000u + vector * 8u;
            bus.Memory[gate] = 0x00;
            bus.Memory[gate + 1] = 0x70;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;
        }

        private static void AssertOuterReturn(Cpu8086 cpu)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.CS, Is.EqualTo((ushort)0x23), "returned to ring 3");
            Assert.That(s.EIP, Is.EqualTo(0x1000u), "at the return address");
            Assert.That(s.SS, Is.EqualTo((ushort)0x2B), "on the ring 3 stack");
            Assert.That(s.DS, Is.EqualTo((ushort)0), "the ring 0 data segment is cleared");
            Assert.That(s.ES, Is.EqualTo((ushort)0x2B), "the ring 3 data segment stays");
        }

        // Ring 0 protected mode, the given one-byte instruction at 5000, ESP = 9000.
        private static (Cpu8086 cpu, TestBus bus) Make(byte opcode)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            SeedDescriptor(bus, GdtBase + 0x08, 0x9A);   // ring 0 code
            SeedDescriptor(bus, GdtBase + 0x10, 0x92);   // ring 0 data
            SeedDescriptor(bus, GdtBase + 0x20, 0xFA);   // ring 3 code
            SeedDescriptor(bus, GdtBase + 0x28, 0xF2);   // ring 3 data
            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref s, 1, 0x08);
            SegmentLoader.Load(ref s, 2, 0x10);
            SegmentLoader.Load(ref s, 3, 0x13);
            SegmentLoader.Load(ref s, 0, 0x2B);
            s.EIP = 0x5000;
            s.ESP = 0x9000;
            bus.Memory[0x5000] = opcode;
            return (cpu, bus);
        }

        private static void WriteFrame(TestBus bus, uint at, params uint[] dwords)
        {
            for (int i = 0; i < dwords.Length; i++)
            {
                uint a = at + (uint)(i * 4);
                bus.Memory[a] = (byte)dwords[i];
                bus.Memory[a + 1] = (byte)(dwords[i] >> 8);
                bus.Memory[a + 2] = (byte)(dwords[i] >> 16);
                bus.Memory[a + 3] = (byte)(dwords[i] >> 24);
            }
        }

        // Base 0, limit 4 GB, 32-bit, with the given access byte.
        private static void SeedDescriptor(TestBus bus, uint addr, byte access)
        {
            bus.Memory[addr] = 0xFF;
            bus.Memory[addr + 1] = 0xFF;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0xCF;
        }
    }
}
