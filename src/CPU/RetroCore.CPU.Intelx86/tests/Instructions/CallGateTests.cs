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
    /// Phase C-14 (2026-05-19) — verifies far CALL through a call
    /// gate: 16-bit gate (type 0x4) and 32-bit gate (type 0xC),
    /// DPL check (gate.DPL ≥ max(CPL,RPL)), target DPL ≤ CPL,
    /// stack switch + parameter copy on CPL drop, same-CPL no-switch.
    /// </summary>
    [TestFixture]
    public class CallGateTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint TssBase = 0x000C0000u;

        // GDT layout shared across tests:
        //   0x08: ring-0 code   (non-conf) base 0xA0000  access 0x9A
        //   0x10: ring-0 data                base 0xB0000  access 0x92
        //   0x18: ring-3 code   (non-conf) base 0xE0000  access 0xFA
        //   0x20: ring-3 data                base 0xF0000  access 0xF2
        //   0x28: TSS                                      access 0x89
        //   0x30: 16-bit call gate, DPL=3, target 0x08:0x1234, paramCount=2
        //   0x38: 32-bit call gate, DPL=3, target 0x08:0xDEADBEEF, paramCount=2
        //   0x40: 16-bit call gate, DPL=0, target 0x08:0x5678 (kernel-only)
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x000A0000, 0x9A, 0);
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0x000B0000, 0x92, 0);
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, 0x000E0000, 0xFA, 0);
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, 0x000F0000, 0xF2, 0);
            SeedSeg(bus, GdtBase + 0x28, 0x0067, TssBase,    0x89, 0);
            SeedCallGate(bus, GdtBase + 0x30, offset: 0x00001234, selector: 0x0008, paramCount: 2, dpl: 3, gate32: false);
            SeedCallGate(bus, GdtBase + 0x38, offset: 0xDEADBEEF, selector: 0x0008, paramCount: 2, dpl: 3, gate32: true);
            SeedCallGate(bus, GdtBase + 0x40, offset: 0x00005678, selector: 0x0008, paramCount: 0, dpl: 0, gate32: false);

            // TSS (descriptor type 9, a 386 TSS): ESP0 at +04, SS0 at +08
            // (80386 Programmer's Reference Manual, Figure 7-1). The stack
            // layout follows the TSS type, not the gate size, so the 16-bit
            // call gates below read their ring-0 stack from here too.
            bus.Memory[TssBase + 4] = 0x00;
            bus.Memory[TssBase + 5] = 0x10;    // ESP0 = 0x00001000
            bus.Memory[TssBase + 6] = 0x00;
            bus.Memory[TssBase + 7] = 0x00;
            bus.Memory[TssBase + 8] = 0x10;
            bus.Memory[TssBase + 9] = 0x00;    // SS0 = 0x0010

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

            return (cpu, bus);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(((limit >> 16) & 0x0F) | ((uint)flags << 4));
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        private static void SeedCallGate(TestBus bus, uint addr, uint offset, ushort selector, byte paramCount, byte dpl, bool gate32)
        {
            byte access = (byte)(0x80 | (dpl << 5) | (gate32 ? 0x0C : 0x04));
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = (byte)(paramCount & 0x1F);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }

        // ── far JMP through a call gate (Phase 3 mode-handling fix) ───────

        [Test]
        public void JmpThroughCallGate_SameCpl_LoadsTarget_NoPush()
        {
            var (cpu, _) = MakeCpu386Pm();
            // CPL0: CS=0x08, SS=0x10. JMP through the DPL0 gate at 0x40
            // (target 0x08:0x5678) transfers control with no return push and
            // no privilege change.
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x0100;
            cpu.Registers.IP = 0x0050;
            ushort oldSp = cpu.Registers.SP;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0040,
                callerOffset: cpu.Registers.IP, isCall: false);

            Assert.That(ok, Is.True, "selector resolved as a call gate");
            Assert.That(cpu.Registers.State.IP, Is.EqualTo((ushort)0x5678), "JMP loaded the gate target offset");
            Assert.That(cpu.Registers.State.CS & 0xFFFC, Is.EqualTo(0x0008), "CS is the gate's target code segment");
            Assert.That(cpu.Registers.SP, Is.EqualTo(oldSp), "far JMP through a gate pushes nothing");
        }

        // ── 16-bit call gate, same-CPL ───────────────────────────────────

        [Test]
        public void CallGate16_SameCpl_PushesCsIp_NoStackSwitch()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // CPL=0: load CS=0x08, SS=0x10, set SP.
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x0100;
            cpu.Registers.IP = 0x0050;
            ushort oldSs = cpu.Registers.SS;
            ushort oldSp = cpu.Registers.SP;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0030, callerOffset: cpu.Registers.IP);

            Assert.That(ok, Is.True);
            Assert.That(cpu.Registers.SS, Is.EqualTo(oldSs),
                "Same-CPL call gate must not switch SS");
            // 16-bit gate pushes CS + IP = 4 bytes; no param copy
            // because same-CPL skips it.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(oldSp - 4)),
                "Same-CPL 16-bit call gate pushes 4 bytes (CS + IP)");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x1234),
                "Target IP = gate offset");
            // Pushed values: IP at SP, CS at SP+2.
            uint stackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            ushort pushedIp = (ushort)(bus.Memory[stackPhys] | (bus.Memory[stackPhys + 1] << 8));
            ushort pushedCs = (ushort)(bus.Memory[stackPhys + 2] | (bus.Memory[stackPhys + 3] << 8));
            Assert.That(pushedIp, Is.EqualTo((ushort)0x0050));
            Assert.That(pushedCs & 0xFFFC, Is.EqualTo(0x0008));
        }

        // ── 16-bit call gate, CPL drop with param copy ───────────────────

        [Test]
        public void CallGate16_CplDrop_SwitchesStack_CopiesParams()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // CPL=3 user.
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0F00;
            cpu.Registers.IP = 0x0070;
            ushort oldSs = cpu.Registers.SS;
            ushort oldSp = cpu.Registers.SP;
            // Seed two parameter words at [SS:SP] / [SS:SP+2] in the
            // caller's stack: 0xAAAA, 0xBBBB.
            uint userStackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            bus.Memory[userStackPhys + 0] = 0xAA; bus.Memory[userStackPhys + 1] = 0xAA;
            bus.Memory[userStackPhys + 2] = 0xBB; bus.Memory[userStackPhys + 3] = 0xBB;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0033, callerOffset: cpu.Registers.IP);

            Assert.That(ok, Is.True);
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0010),
                "CPL drop must load TSS.SS0");
            // New stack layout (top to bottom, growing down from SP0=0x1000):
            //   oldSS (2), oldSP (2), param[1]=0xBBBB (2), param[0]=0xAAAA (2), CS (2), IP (2)
            //   = 12 bytes. So SP = 0x1000 - 12 = 0xFF4.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFF4),
                "Kernel SP = TSS.SP0 - (2 (oldSS) + 2 (oldSP) + 2*2 (params) + 2 (CS) + 2 (IP)) = 12 bytes");

            uint kStackPhys = cpu.Registers.State.SsBase + cpu.Registers.SP;
            ushort pushedIp = (ushort)(bus.Memory[kStackPhys] | (bus.Memory[kStackPhys + 1] << 8));
            ushort pushedCs = (ushort)(bus.Memory[kStackPhys + 2] | (bus.Memory[kStackPhys + 3] << 8));
            ushort param0 = (ushort)(bus.Memory[kStackPhys + 4] | (bus.Memory[kStackPhys + 5] << 8));
            ushort param1 = (ushort)(bus.Memory[kStackPhys + 6] | (bus.Memory[kStackPhys + 7] << 8));
            ushort pushedOldSp = (ushort)(bus.Memory[kStackPhys + 8] | (bus.Memory[kStackPhys + 9] << 8));
            ushort pushedOldSs = (ushort)(bus.Memory[kStackPhys + 10] | (bus.Memory[kStackPhys + 11] << 8));

            Assert.That(pushedIp, Is.EqualTo((ushort)0x0070), "Return IP");
            Assert.That(pushedCs & 0x3, Is.EqualTo(3), "Return CS preserves caller RPL=3");
            Assert.That(param0, Is.EqualTo((ushort)0xAAAA), "First parameter copied in order");
            Assert.That(param1, Is.EqualTo((ushort)0xBBBB), "Second parameter copied in order");
            Assert.That(pushedOldSp, Is.EqualTo(oldSp));
            Assert.That(pushedOldSs, Is.EqualTo(oldSs));

            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x1234));
            Assert.That(cpu.Registers.CS & 0x3, Is.EqualTo(0), "New CPL = 0 after CPL drop");
        }

        // ── parameters come from SP or ESP by the caller's stack, not by the gate ──
        //
        // i486 PRM 1992 section 24.1: the stack segment's B bit "specifies the size of stack
        // pointer (the 32-bit ESP register or the 16-bit SP register) used by the processor for
        // implicit stack references" (486prm.txt lines 21503-21505). OS/2 Warp 3's DOSCALL1
        // calls the kernel from 16-bit code through a 32-bit gate with ESP = 00020FF0 on a
        // 1AEF-byte stack; reading at SS:ESP handed the kernel four doublewords from past it.

        [Test]
        public void CallGate32_From16BitStack_ReadsTheParametersAtSsSp()
        {
            var (cpu, bus) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);   // 16-bit ring-3 stack, base F0000
            cpu.Registers.State.ESP = 0x00020F00u;                    // upper half not zero
            uint stack = cpu.Registers.State.SsBase + 0x0F00u;
            WriteDword(bus, stack + 0, 0x11223344u);
            WriteDword(bus, stack + 4, 0x55667788u);

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x003B, callerOffset: 0x0070);

            Assert.That(ok, Is.True);
            // Ring-0 stack from ESP0 = 1000: old SS, old ESP, param 1, param 0, CS, EIP.
            uint k = cpu.Registers.State.SsBase + cpu.Registers.State.ESP;
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x0FE8u));
            Assert.That(ReadDword(bus, k + 8), Is.EqualTo(0x11223344u), "parameter 0 from SS:SP");
            Assert.That(ReadDword(bus, k + 12), Is.EqualTo(0x55667788u), "parameter 1 from SS:SP+4");
        }

        [Test]
        public void CallGate16_From32BitStack_ReadsTheParametersAtSsEsp()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // Ring-3 32-bit ("big", B bit set) stack, base 40000, limit FFFFF.
            SeedSeg(bus, GdtBase + 0x48, 0xFFFFF, 0x00040000, 0xF2, 0x4);
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x004B);
            cpu.Registers.State.ESP = 0x00010F00u;
            uint stack = 0x00040000u + 0x00010F00u;
            bus.Memory[stack + 0] = 0xAA; bus.Memory[stack + 1] = 0xAA;
            bus.Memory[stack + 2] = 0xBB; bus.Memory[stack + 3] = 0xBB;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0033, callerOffset: 0x0070);

            Assert.That(ok, Is.True);
            uint k = cpu.Registers.State.SsBase + cpu.Registers.SP;
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0x0FF4));
            Assert.That(bus.Memory[k + 4] | (bus.Memory[k + 5] << 8), Is.EqualTo(0xAAAA), "parameter 0 from SS:ESP");
            Assert.That(bus.Memory[k + 6] | (bus.Memory[k + 7] << 8), Is.EqualTo(0xBBBB), "parameter 1 from SS:ESP+2");
        }

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint addr)
        {
            return (uint)(bus.Memory[addr] | (bus.Memory[addr + 1] << 8) | (bus.Memory[addr + 2] << 16) | (bus.Memory[addr + 3] << 24));
        }

        // ── 32-bit call gate ─────────────────────────────────────────────

        [Test]
        public void CallGate32_LoadsFullEipAndPushesDwords()
        {
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x0200;
            cpu.Registers.State.EIP = 0x00001000;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0038, callerOffset: cpu.Registers.State.EIP);

            Assert.That(ok, Is.True);
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0xDEADBEEFu),
                "32-bit call gate loads full 32-bit offset");
            // Same-CPL (no privTransition) pushes CS + EIP dwords = 8 bytes.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0x0200 - 8)));
        }

        // ── Privilege failures ───────────────────────────────────────────

        [Test]
        public void CallGate_DplLessThanCpl_FallsThroughOrFaults()
        {
            // CPL=3 trying to use a DPL=0 gate (0x40) — should fail.
            var (cpu, _) = MakeCpu386Pm();
            // Configure a #GP gate at vector 13 so the fault has somewhere
            // to land (otherwise IdtrLimit==0 logs only).
            cpu.Registers.State.IdtrBase = 0x00080000u;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            uint gpGate = 0x00080000u + 13u * 8u;
            cpu.Registers.State.Bus.WriteMemory(gpGate + 0, 0xBB);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 1, 0xAA);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 2, 0x08);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 3, 0x00);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 4, 0x00);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 5, 0x86);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 6, 0x00);
            cpu.Registers.State.Bus.WriteMemory(gpGate + 7, 0x00);

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x001B);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0023);
            cpu.Registers.SP = 0x0F00;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0040, callerOffset: 0);

            Assert.That(ok, Is.True, "Gate was recognised but failed the DPL check");
            // #GP fault delivered → CS:IP now at the #GP gate target.
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xAABB),
                "DPL fail must route to #GP handler");
        }

        // i486 PRM 1992 section 9.9.11 and the call-gate pseudo-code ("Code segment must be
        // present ELSE #NP(CS selector)"): a gate whose target code segment is not present
        // raises segment-not-present (11) naming that segment, which a guest handles by
        // loading the segment. Until 2026-11-10 it raised general protection (13).
        [Test]
        public void CallGate_TargetNotPresent_RaisesSegmentNotPresentNamingTheTarget()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // 0x48: code segment, DPL 0, readable, present bit CLEAR (access 0x1A).
            SeedSeg(bus, GdtBase + 0x48, 0xFFFF, 0x000C0000, 0x1A, 0);
            // 0x50: 16-bit call gate, DPL 3, to 0x48:0x0100.
            SeedCallGate(bus, GdtBase + 0x50, offset: 0x0100, selector: 0x0048, paramCount: 0, dpl: 3, gate32: false);

            // IDT: vector 11 to 0x08:0xCC11 and vector 13 to 0x08:0xDD13, 16-bit
            // interrupt gates (access 0x86).
            cpu.Registers.State.IdtrBase = 0x00080000u;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            SeedIdtGate(bus, 0x00080000u + 11u * 8u, 0xCC11);
            SeedIdtGate(bus, 0x00080000u + 13u * 8u, 0xDD13);

            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x0200;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0050, callerOffset: 0);

            Assert.That(ok, Is.True, "the selector is a call gate");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0xCC11),
                "a not-present target code segment goes to the segment-not-present handler, not general protection");
            uint top = cpu.Registers.State.SsBase + cpu.Registers.SP;
            ushort error = (ushort)(bus.Memory[top] | (bus.Memory[top + 1] << 8));
            Assert.That(error, Is.EqualTo((ushort)0x0048), "the error code names the target code segment");
        }

        private static void SeedIdtGate(TestBus bus, uint addr, ushort offset)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = 0x08;
            bus.Memory[addr + 3] = 0x00;
            bus.Memory[addr + 4] = 0x00;
            bus.Memory[addr + 5] = 0x86;
            bus.Memory[addr + 6] = 0x00;
            bus.Memory[addr + 7] = 0x00;
        }

        [Test]
        public void NonGateSelector_ReturnsFalse_AllowsFallthrough()
        {
            // Selector 0x08 is a plain code segment, NOT a gate.
            var (cpu, _) = MakeCpu386Pm();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0008);
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x0010);
            cpu.Registers.SP = 0x0200;

            bool ok = CallGate.TryDispatch(ref cpu.Registers.State, selector: 0x0008, callerOffset: 0);

            Assert.That(ok, Is.False,
                "Non-gate selector must not be claimed by CallGate.TryDispatch");
        }
    }
}
