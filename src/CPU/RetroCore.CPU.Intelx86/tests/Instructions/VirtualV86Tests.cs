//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;
using Insn = RetroCore.CPU.Intelx86.Instructions.Instructions;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Phase 6 of the 286/386/486 mode-handling fix (docs/protected-mode.md).
    /// Validates virtual-8086 mode: entry via a 32-bit IRET at CPL 0 with VM = 1
    /// (real-mode-style segment bases, CPL pinned to 3), and the exit path where
    /// an interrupt taken in V86 is delivered to the CPL-0 monitor with the
    /// extended V86 frame (VM cleared, EFLAGS image keeps VM = 1 for the
    /// monitor's resuming IRET). 80386 PRM sections 15.3 and 15.3.2.
    /// </summary>
    [TestFixture]
    public class VirtualV86Tests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint TssBase = 0x00040000u;

        private static (Cpu8086 cpu, TestBus bus) MakePm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFFF, 0, 0x9A, 0xC);   // ring0 32-bit code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFFF, 0, 0x92, 0xC);   // ring0 32-bit data/stack
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x08);   // CS = ring0 (CPL0)
            SegmentLoader.Load(ref cpu.Registers.State, 2, 0x10);   // SS = ring0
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

        private static void WriteDword(TestBus bus, uint addr, uint v)
        {
            bus.Memory[addr] = (byte)v; bus.Memory[addr + 1] = (byte)(v >> 8);
            bus.Memory[addr + 2] = (byte)(v >> 16); bus.Memory[addr + 3] = (byte)(v >> 24);
        }

        // ── Entry via 32-bit IRET (VM=1) ─────────────────────────────────

        [Test]
        public void IretIntoV86_EntersV86_RealModeBases_Cpl3()
        {
            var (cpu, bus) = MakePm();
            // Ring0 stack (SS base 0). Build the IRETD-to-V86 frame at ESP:
            // EIP, CS, EFLAGS(VM), ESP, SS, ES, DS, FS, GS (9 dwords).
            cpu.Registers.State.ESP = 0x1000;
            WriteDword(bus, 0x1000, 0x00000100);    // EIP
            WriteDword(bus, 0x1004, 0x00003000);    // CS = 0x3000 (V86)
            WriteDword(bus, 0x1008, 0x00020202);    // EFLAGS: VM(0x20000) | IF | bit1
            WriteDword(bus, 0x100C, 0x0000FFF0);    // ESP
            WriteDword(bus, 0x1010, 0x00004000);    // SS
            WriteDword(bus, 0x1014, 0x00005000);    // ES
            WriteDword(bus, 0x1018, 0x00006000);    // DS
            WriteDword(bus, 0x101C, 0x00007000);    // FS
            WriteDword(bus, 0x1020, 0x00008000);    // GS
            cpu.Registers.State.OperandSize = 4;    // IRETD

            Insn.OpIret_CF(ref cpu.Registers.State);

            ref var s = ref cpu.Registers.State;
            Assert.That(s.Vm, Is.True, "entered virtual-8086 mode");
            Assert.That(Insn.CurrentCpl(ref s), Is.EqualTo(3), "V86 pins CPL to 3");
            Assert.That(s.CS, Is.EqualTo((ushort)0x3000));
            Assert.That(s.IP, Is.EqualTo((ushort)0x0100));
            Assert.That(s.CsBase, Is.EqualTo(0x00030000u), "CS base = selector << 4");
            Assert.That(s.SS, Is.EqualTo((ushort)0x4000));
            Assert.That(s.SsBase, Is.EqualTo(0x00040000u));
            Assert.That(s.ESP, Is.EqualTo(0x0000FFF0u));
            Assert.That(s.DsBase, Is.EqualTo(0x00060000u));
            Assert.That(s.GsBase, Is.EqualTo(0x00080000u));
        }

        // ── Exit: interrupt in V86 delivered to the CPL-0 monitor ────────

        [Test]
        public void InterruptInV86_DeliversToMonitor_ClearsVm_FrameKeepsVm()
        {
            var (cpu, bus) = MakePm();
            ref var s = ref cpu.Registers.State;

            // Put the CPU into V86 manually (real-mode-style segs, CPL3, IOPL3).
            s.Vm = true;
            s.Iopl = 3;
            SegmentLoader.Load(ref s, 1, 0x3000);   // CS (V86, base 0x30000)
            SegmentLoader.Load(ref s, 2, 0x4000);   // SS
            SegmentLoader.Load(ref s, 3, 0x6000);   // DS
            s.IP = 0x0100;
            s.SP = 0xFFF0;

            // 32-bit TSS: ESP0 @ +4 = 0x0800, SS0 @ +8 = 0x10.
            s.TrBase = TssBase; s.TrLimit = 0x67; s.TrAccess = 0x8B;
            WriteDword(bus, TssBase + 4, 0x00000800);
            bus.Memory[TssBase + 8] = 0x10; bus.Memory[TssBase + 9] = 0x00;

            // 32-bit interrupt gate at IDT[0x80] → monitor 0x08:0x00002000.
            uint gate = IdtBase + 0x80u * 8u;
            bus.Memory[gate + 0] = 0x00; bus.Memory[gate + 1] = 0x20;   // offset 0x2000
            bus.Memory[gate + 2] = 0x08; bus.Memory[gate + 3] = 0x00;   // selector 0x08
            // P, DPL3, 32-bit int gate. A software INT from virtual-8086 mode (CPL 3) needs a
            // gate of privilege 3: "IF gate descriptor DPL < CPL THEN #GP" (i486 PRM 1992,
            // 486prm.txt lines 28993-28996). Until 2026-11-10 this used DPL 0, which the core
            // wrongly let through.
            bus.Memory[gate + 5] = 0xEE;
            bus.Memory[gate + 6] = 0x00; bus.Memory[gate + 7] = 0x00;

            Insn.RaiseSoftwareInterrupt(ref s, 0x80);

            Assert.That(s.Vm, Is.False, "monitor delivery clears VM");
            Assert.That(s.CS & 0xFFFC, Is.EqualTo(0x08), "monitor CS loaded");
            Assert.That(s.EIP, Is.EqualTo(0x00002000u), "monitor entry offset");
            Assert.That(s.SS, Is.EqualTo((ushort)0x10), "switched to monitor stack");
            // The monitor's IRET will resume V86 from the pushed EFLAGS — its VM
            // bit must be set. Push order is GS,FS,DS,ES,SS,ESP,EFLAGS,CS,EIP;
            // EFLAGS is the 7th dword pushed, so with ESP0=0x800 it lands at
            // 0x800 - 7*4 = 0x7E4.
            uint pushedEflags = bus.ReadMemory32(0x07E4);
            Assert.That(pushedEflags & FlagCompute.F_VM, Is.EqualTo(FlagCompute.F_VM),
                "pushed EFLAGS keeps VM=1 so the monitor can resume V86");
        }

        // ── Entry via task switch into a V86 task ────────────────────────

        [Test]
        public void TaskSwitch_IntoV86Task_EntersV86_RealModeBases()
        {
            // A task switch whose target TSS has EFLAGS.VM = 1 enters V86: the
            // EFLAGS unpack sets VM, and SegmentLoader then installs real-mode
            // bases for the loaded segments (80386 PRM section 15.3.1: VM is
            // updated before the segment registers are loaded). Here it is an
            // emergent property of the Phase 1 EFLAGS unpack + Phase 6 V86
            // segment routing.
            var (cpu, bus) = MakePm();
            ref var s = ref cpu.Registers.State;

            const uint tssA = 0x00050000u;   // current (outgoing) TSS
            const uint tssV86 = 0x00060000u; // incoming V86 task TSS
            SeedSeg(bus, GdtBase + 0x28, 0x67, tssA,   0x89, 0);   // 32-bit TSS available
            SeedSeg(bus, GdtBase + 0x30, 0x67, tssV86, 0x89, 0);

            // Current TR = 0x28.
            s.TrSelector = 0x28; s.TrBase = tssA; s.TrLimit = 0x67; s.TrAccess = 0x89;

            // Incoming TSS: EFLAGS.VM=1, V86 segment selectors, 16-bit SP.
            WriteDword(bus, tssV86 + 0x1C, 0);             // CR3
            WriteDword(bus, tssV86 + 0x20, 0x00000100);    // EIP
            WriteDword(bus, tssV86 + 0x24, 0x00020002);    // EFLAGS: VM | bit1
            WriteDword(bus, tssV86 + 0x38, 0x0000FFF0);    // ESP
            bus.Memory[tssV86 + 0x48] = 0x00; bus.Memory[tssV86 + 0x49] = 0x50;   // ES = 0x5000
            bus.Memory[tssV86 + 0x4C] = 0x00; bus.Memory[tssV86 + 0x4D] = 0x30;   // CS = 0x3000
            bus.Memory[tssV86 + 0x50] = 0x00; bus.Memory[tssV86 + 0x51] = 0x40;   // SS = 0x4000
            bus.Memory[tssV86 + 0x54] = 0x00; bus.Memory[tssV86 + 0x55] = 0x60;   // DS = 0x6000

            bool ok = TaskSwitch.TryDispatchFar(ref s, 0x30, isCall: false, callerCs: s.CS, callerEip: s.EIP);

            Assert.That(ok, Is.True, "TaskSwitch claimed the TSS selector");
            Assert.That(s.Vm, Is.True, "entered V86 via the task switch");
            Assert.That(Insn.CurrentCpl(ref s), Is.EqualTo(3));
            Assert.That(s.CS, Is.EqualTo((ushort)0x3000));
            Assert.That(s.CsBase, Is.EqualTo(0x00030000u), "V86 CS base = selector << 4");
            Assert.That(s.SsBase, Is.EqualTo(0x00040000u));
            Assert.That(s.DsBase, Is.EqualTo(0x00060000u));
        }

        // ── Round-trip of the stored VME/ID EFLAGS bits ──────────────────

        [Test]
        public void Pushfd_Popfd_RoundTripsVifVipId()
        {
            // VIF/VIP/ID are stored (not behaviourally modelled):
            // they must survive a PUSHFD → POPFD round trip. ID + AC are also
            // user-settable via POPFD on a 486.
            var s = new CpuState8086();
            s.Level = (byte)CpuLevel.Intel80486;
            s.FlagsBaseline = 0x0002;
            s.Vif = true; s.Vip = true; s.Id = true; s.Ac = true;
            uint image = FlagCompute.PackEFlags(ref s);
            Assert.That(image & FlagCompute.F_VIF, Is.EqualTo(FlagCompute.F_VIF));
            Assert.That(image & FlagCompute.F_VIP, Is.EqualTo(FlagCompute.F_VIP));
            Assert.That(image & FlagCompute.F_ID, Is.EqualTo(FlagCompute.F_ID));

            var s2 = new CpuState8086();
            s2.Level = (byte)CpuLevel.Intel80486;
            FlagCompute.UnpackEFlags(ref s2, image);
            Assert.That(s2.Vif, Is.True);
            Assert.That(s2.Vip, Is.True);
            Assert.That(s2.Id, Is.True);
            Assert.That(s2.Ac, Is.True);
        }

        // ── Software INT IOPL gate in V86 ────────────────────────────────

        [Test]
        public void SoftwareInt_InV86_Iopl3_DeliversNormally()
        {
            // With IOPL=3 the software INT is delivered to the monitor (no #GP).
            var (cpu, bus) = MakePm();
            ref var s = ref cpu.Registers.State;
            s.Vm = true; s.Iopl = 3;
            SegmentLoader.Load(ref s, 1, 0x3000);
            SegmentLoader.Load(ref s, 2, 0x4000);
            s.SP = 0xFFF0;
            s.TrBase = TssBase; s.TrLimit = 0x67; s.TrAccess = 0x8B;
            WriteDword(bus, TssBase + 4, 0x00000800);
            bus.Memory[TssBase + 8] = 0x10;
            uint gate = IdtBase + 0x21u * 8u;
            bus.Memory[gate + 0] = 0x34; bus.Memory[gate + 1] = 0x12;
            // A privilege 3 gate: from CPL 3 a privilege 0 gate is #GP (486prm.txt lines
            // 28993-28996). Until 2026-11-10 this used 0x8E (DPL 0).
            bus.Memory[gate + 2] = 0x08; bus.Memory[gate + 5] = 0xEE;

            Insn.RaiseSoftwareInterrupt(ref s, 0x21);

            Assert.That(s.Vm, Is.False, "delivered to monitor");
            Assert.That(s.EIP, Is.EqualTo(0x00001234u));
        }
    }
}
