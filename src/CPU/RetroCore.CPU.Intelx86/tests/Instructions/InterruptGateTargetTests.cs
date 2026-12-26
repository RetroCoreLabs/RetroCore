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
    /// The code segment an interrupt or trap gate names is checked before the interrupt is
    /// delivered through it.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), INT, TRAP-GATE-OR-INTERRUPT-GATE
    /// (486prm.txt lines 29008-29025):</para>
    ///  - "Selector must be non-null, else #GP (EXT)".
    ///  - "Selector must be within its descriptor table limits ELSE #GP(selector+EXT)".
    ///  - "Descriptor AR byte must indicate code segment ELSE #GP(selector + EXT)".
    ///  - "Segment must be present, else #NP(selector+EXT)".
    ///  - "IF code segment is non-conforming AND DPL less than CPL THEN GOTO
    ///    INTERRUPT-TO-INNER-PRIVILEGE; ELSE IF code segment is conforming OR code segment
    ///    DPL = CPL THEN GOTO INTERRUPT-TO-SAME-PRIVILEGE-LEVEL; ELSE #GP(CS selector + EXT)".
    /// <para>Each test runs INT 40h at 0008:5000 at privilege 0, through a 32-bit interrupt
    /// gate whose code selector is the one under test. The #GP and #NP gates go to the good
    /// handler at 0008:7000. Software INT is not an external event, so EXT is 0. Until
    /// 2026-11-10 none of these checks was made: an unusable target was loaded as it was.</para>
    /// </remarks>
    [TestFixture]
    public class InterruptGateTargetTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;

        [Test]
        public void Int_GateToANullSelector_IsGeneralProtectionWithErrorCodeZero()
        {
            var (cpu, bus) = Make(0x0000);

            cpu.ExecuteOne();

            AssertFaultOnTheInt(cpu, bus, 0u, "the #GP handler");
        }

        [Test]
        public void Int_GateToADataSegment_IsGeneralProtectionWithTheSelector()
        {
            var (cpu, bus) = Make(0x0010);

            cpu.ExecuteOne();

            AssertFaultOnTheInt(cpu, bus, 0x10u, "the #GP handler");
        }

        [Test]
        public void Int_GateToASelectorPastTheGdtLimit_IsGeneralProtectionWithTheSelector()
        {
            var (cpu, bus) = Make(0x0100);
            cpu.Registers.State.GdtrLimit = 0x00FF;

            cpu.ExecuteOne();

            AssertFaultOnTheInt(cpu, bus, 0x100u, "the #GP handler");
        }

        [Test]
        public void Int_GateToANotPresentCodeSegment_IsSegmentNotPresentWithTheSelector()
        {
            var (cpu, bus) = Make(0x0030);
            SeedDescriptor(bus, GdtBase + 0x30, 0x1A);   // ring 0 code, not present

            cpu.ExecuteOne();

            AssertFaultOnTheInt(cpu, bus, 0x30u, "the #NP handler");
        }

        [Test]
        public void Int_GateToNonConformingCodeOfAHigherDpl_IsGeneralProtectionWithTheSelector()
        {
            // Ring 3 code (DPL 3) named from privilege 0: neither inner nor same level.
            var (cpu, bus) = Make(0x0020);

            cpu.ExecuteOne();

            AssertFaultOnTheInt(cpu, bus, 0x20u, "the #GP handler");
        }

        [Test]
        public void Int_GateToConformingCodeOfAHigherDpl_IsEnteredAtTheSameLevel()
        {
            // "IF code segment is conforming OR code segment DPL = CPL THEN GOTO
            // INTERRUPT-TO-SAME-PRIVILEGE-LEVEL": a conforming target is entered at the
            // caller's privilege whatever its DPL, with CS RPL set to CPL.
            var (cpu, bus) = Make(0x0038);
            SeedDescriptor(bus, GdtBase + 0x38, 0xFE);   // ring 3 conforming code

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(0x6000u), "the INT 40h handler");
            Assert.That(s.CS, Is.EqualTo((ushort)0x0038), "CS RPL is the caller's CPL, 0");
            Assert.That(s.SS, Is.EqualTo((ushort)0x0010), "no stack switch");
            Assert.That(bus.ReadMemory32(0x8FF4), Is.EqualTo(0x5002u), "the saved EIP is past the INT");
        }

        // The handler at 0008:7000 runs with the given error code; its frame (pushed below
        // ESP 9000: error, EIP, CS, EFLAGS) names the INT at 5000, since the fault is on it.
        private static void AssertFaultOnTheInt(Cpu8086 cpu, TestBus bus, uint error, string handler)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(0x7000u), handler);
            Assert.That(bus.ReadMemory32(0x8FF0), Is.EqualTo(error), "the error code");
            Assert.That(bus.ReadMemory32(0x8FF4), Is.EqualTo(0x5000u), "the saved EIP is the INT");
        }

        // Ring 0 protected mode, INT 40h at 0008:5000, ESP = 9000. Gate 40h is a 32-bit
        // interrupt gate (DPL 0) to target:6000; gates 0Bh and 0Dh go to 0008:7000.
        private static (Cpu8086 cpu, TestBus bus) Make(ushort target)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            SeedDescriptor(bus, GdtBase + 0x08, 0x9A);   // ring 0 code
            SeedDescriptor(bus, GdtBase + 0x10, 0x92);   // ring 0 data
            SeedDescriptor(bus, GdtBase + 0x20, 0xFA);   // ring 3 code
            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref s, 1, 0x08);
            SegmentLoader.Load(ref s, 2, 0x10);
            SegmentLoader.Load(ref s, 3, 0x10);
            SegmentLoader.Load(ref s, 0, 0x10);
            SeedGate(bus, 0x40, target, 0x6000);
            SeedGate(bus, 0x0B, 0x0008, 0x7000);
            SeedGate(bus, 0x0D, 0x0008, 0x7000);
            s.EIP = 0x5000;
            s.ESP = 0x9000;
            bus.Memory[0x5000] = 0xCD;   // int 40h
            bus.Memory[0x5001] = 0x40;
            return (cpu, bus);
        }

        // A 32-bit interrupt gate, DPL 0, present.
        private static void SeedGate(TestBus bus, uint vector, ushort selector, uint offset)
        {
            uint gate = IdtBase + vector * 8u;
            bus.Memory[gate] = (byte)offset;
            bus.Memory[gate + 1] = (byte)(offset >> 8);
            bus.Memory[gate + 2] = (byte)selector;
            bus.Memory[gate + 3] = (byte)(selector >> 8);
            bus.Memory[gate + 5] = 0x8E;
            bus.Memory[gate + 6] = (byte)(offset >> 16);
            bus.Memory[gate + 7] = (byte)(offset >> 24);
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
