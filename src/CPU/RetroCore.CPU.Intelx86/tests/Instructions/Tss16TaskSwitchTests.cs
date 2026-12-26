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
    /// Task switches to and from a 16-bit (80286) TSS on the 486.
    /// </summary>
    /// <remarks>
    /// The 16-bit TSS layout is the 80286 PRM's Figure 8-1: IP at 0E, FLAGS at 10, AX CX DX BX
    /// SP BP SI DI at 12-20, ES CS SS DS at 22-28, the LDT selector at 2A, and a limit of at
    /// least 2B. The i486 PRM 1992 gives the descriptor types 1 and 3, that CR3 is not changed
    /// and that VM is cleared. The Intel SDM vol. 3A (Task Management, page 7-16) says the upper
    /// halves of the general registers are "modified and not maintained", but not to what. The
    /// emulator sets them to FFFF and loads FS and GS with null (owner's decision of 2026-11-10,
    /// not measured on a real 486; Nuget/BUGS.md). The test that pins that choice says so.
    /// </remarks>
    [TestFixture]
    public class Tss16TaskSwitchTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint Tss32Base = 0x000C0000u;
        private const uint Tss16Base = 0x000C1000u;
        private const uint Tss16BBase = 0x000C2000u;
        private const uint InvalidTssHandler = 0x3000u;

        private const ushort Code32 = 0x08;
        private const ushort Flat32 = 0x10;
        private const ushort Tss32Sel = 0x28;
        private const ushort Tss16Sel = 0x38;
        private const ushort Tss16BSel = 0x40;
        private const ushort Data16 = 0x48;     // base 0, limit FFFF, 16-bit (B = 0)

        [Test]
        public void JmpTo286Tss_LoadsIpFlagsWordRegistersAndSegments()
        {
            var (cpu, bus) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;

            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);

            Assert.That(s.EIP, Is.EqualTo(0x1234u), "EIP is the 16-bit IP");
            Assert.That(s.EAX & 0xFFFF, Is.EqualTo(0x1111u));
            Assert.That(s.ECX & 0xFFFF, Is.EqualTo(0x2222u));
            Assert.That(s.EDX & 0xFFFF, Is.EqualTo(0x3333u));
            Assert.That(s.EBX & 0xFFFF, Is.EqualTo(0x4444u));
            Assert.That(s.ESP & 0xFFFF, Is.EqualTo(0x6000u));
            Assert.That(s.EBP & 0xFFFF, Is.EqualTo(0x5555u));
            Assert.That(s.ESI & 0xFFFF, Is.EqualTo(0x6666u));
            Assert.That(s.EDI & 0xFFFF, Is.EqualTo(0x7777u));
            Assert.That(s.CF, Is.True, "FLAGS bit 0 from the TSS");
            Assert.That(s.ZF, Is.True, "FLAGS bit 6 from the TSS");
            Assert.That(s.CS, Is.EqualTo(Code32));
            Assert.That(s.SS, Is.EqualTo(Flat32));
            Assert.That(s.DS, Is.EqualTo(Flat32));
            Assert.That(s.ES, Is.EqualTo(Flat32));
            Assert.That(s.TrSelector, Is.EqualTo(Tss16Sel));
            Assert.That(bus.Memory[GdtBase + Tss16Sel + 5], Is.EqualTo((byte)0x83), "the 286 TSS is marked busy (type 3)");
        }

        [Test]
        public void JmpTo286Tss_DoesNotChangeCr3()
        {
            // "Switching to a 286 task does not change the value of the PDBR register" (i486 PRM
            // 1992, 486prm.txt line 19965). Offset 1C of a 286 TSS holds BP, so reading it with
            // the 32-bit layout would load 5555 as CR3.
            var (cpu, _) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CR3 = 0x00055000u;

            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);

            Assert.That(s.TrSelector, Is.EqualTo(Tss16Sel), "the switch happened");
            Assert.That(s.CR3, Is.EqualTo(0x00055000u));
        }

        [Test]
        public void JmpTo286Tss_SetsUpperHalvesFfffAndNullsFsGs_OwnerDecisionNotMeasured()
        {
            // Intel: the upper halves are "modified and not maintained" (SDM vol. 3A, page 7-16),
            // value not given. FFFF and null FS/GS: owner's decision of 2026-11-10, NOT verified
            // on a real 486 (Nuget/BUGS.md). test386.asm expects the same.
            var (cpu, _) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.EAX = 0xAAAA0000u;
            s.ESP = 0xBBBB8000u;
            s.EDI = 0xCCCC0000u;
            SegmentLoader.Load(ref s, 4, Flat32);
            SegmentLoader.Load(ref s, 5, Flat32);

            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);

            Assert.That(s.EAX, Is.EqualTo(0xFFFF1111u));
            Assert.That(s.ESP, Is.EqualTo(0xFFFF6000u));
            Assert.That(s.EDI, Is.EqualTo(0xFFFF7777u));
            Assert.That(s.FS, Is.EqualTo((ushort)0));
            Assert.That(s.GS, Is.EqualTo((ushort)0));
        }

        [Test]
        public void JmpTo286Tss_ClearsVm_KeepsTheOtherUpperFlagBits()
        {
            // "The processor clears the VM flag in this case" (i486 PRM 1992, line 20973). AC (bit
            // 18) is not in a 286 TSS and keeps its value.
            var (cpu, _) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            FlagCompute.UnpackEFlags(ref s, 0x00040002u);

            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);

            Assert.That(s.TrSelector, Is.EqualTo(Tss16Sel), "the switch happened");
            uint flags = FlagCompute.PackEFlags(ref s);
            Assert.That(flags & 0x00040000u, Is.EqualTo(0x00040000u), "AC kept");
            Assert.That(flags & 0x00020000u, Is.EqualTo(0u), "VM clear");
        }

        [Test]
        public void JmpTo286Tss_WithLimitBelow2B_IsInvalidTss()
        {
            // "The limit must be at least 002BH (43)" (80286 PRM, 286prm.txt line 6825).
            var (cpu, bus) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            bus.Memory[GdtBase + Tss16Sel + 0] = 0x2A;

            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);

            Assert.That(s.EIP, Is.EqualTo(InvalidTssHandler), "#TS taken");
            Assert.That(bus.ReadMemory32(0x7FF0), Is.EqualTo((uint)Tss16Sel), "error code is the TSS selector");
            Assert.That(s.TrSelector, Is.EqualTo(Tss32Sel), "no switch");
        }

        [Test]
        public void JmpTo286Tss_WithLimit2B_Switches()
        {
            var (cpu, bus) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            bus.Memory[GdtBase + Tss16Sel + 0] = 0x2B;

            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);

            Assert.That(s.TrSelector, Is.EqualTo(Tss16Sel));
            Assert.That(s.EIP, Is.EqualTo(0x1234u));
        }

        [Test]
        public void CallFrom286Task_SavesTheWordStateIntoThe286Tss()
        {
            // Leaving a 286 task writes its 16-bit state into its own 16-bit TSS: IP, FLAGS, the
            // eight word registers, ES CS SS DS. The LDT selector at 2A is static and is not written.
            var (cpu, bus) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);
            s.EAX = 0x9999ABCDu;
            s.EDI = 0x9999DCBAu;
            s.ESP = 0x00006FF0u;
            FlagCompute.UnpackEFlags(ref s, 0x00000002u | 0x0080u);   // SF only
            WriteWord(bus, Tss16Base + 0x2A, 0xBEEF);
            WriteWord(bus, Tss16Base + 0x2C, 0xF00D);

            TaskSwitch.TryDispatchFar(ref s, Tss16BSel, isCall: true, callerCs: Code32, callerEip: 0x1240);

            Assert.That(ReadWord(bus, Tss16Base + 0x0E), Is.EqualTo((ushort)0x1240), "IP");
            Assert.That(ReadWord(bus, Tss16Base + 0x10) & 0x0080, Is.EqualTo(0x0080), "FLAGS");
            Assert.That(ReadWord(bus, Tss16Base + 0x12), Is.EqualTo((ushort)0xABCD), "AX");
            Assert.That(ReadWord(bus, Tss16Base + 0x1A), Is.EqualTo((ushort)0x6FF0), "SP");
            Assert.That(ReadWord(bus, Tss16Base + 0x20), Is.EqualTo((ushort)0xDCBA), "DI");
            Assert.That(ReadWord(bus, Tss16Base + 0x24), Is.EqualTo(Code32), "CS");
            Assert.That(ReadWord(bus, Tss16Base + 0x26), Is.EqualTo(Flat32), "SS");
            Assert.That(ReadWord(bus, Tss16Base + 0x2A), Is.EqualTo((ushort)0xBEEF), "LDT selector not written");
            Assert.That(ReadWord(bus, Tss16Base + 0x2C), Is.EqualTo((ushort)0xF00D), "nothing past the 286 TSS");
            Assert.That(ReadWord(bus, Tss16BBase + 0x00), Is.EqualTo(Tss16Sel), "back link in the new task");
            Assert.That(s.Nt, Is.True);
        }

        [Test]
        public void FaultThroughATaskGate_Into286Task_PushesTheErrorCodeAsAWord()
        {
            // i486 PRM 1992, section 9.7 (486prm.txt lines 10472-10474): the error code goes onto
            // the handler task's stack. The width for a 16-bit task is not in the i486 PRM; a
            // word, as on the 80286 (not verified on a real 486).
            var (cpu, bus) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            SeedTaskGate(bus, 0x0D, Tss16Sel);
            // A 16-bit stack, as a 286 task has: the push uses SP, not ESP (whose upper half
            // the 286 TSS load sets to FFFF).
            WriteWord(bus, Tss16Base + 0x26, Data16);
            WriteWord(bus, 0x6000, 0xAAAA);

            RaiseGp(ref s, 0x1234);

            Assert.That(s.TrSelector, Is.EqualTo(Tss16Sel), "switched to the handler task");
            Assert.That(s.EIP, Is.EqualTo(0x1234u));
            Assert.That(s.ESP & 0xFFFF, Is.EqualTo(0x5FFEu), "one word pushed");
            Assert.That(ReadWord(bus, 0x5FFE), Is.EqualTo((ushort)0x1234), "the error code");
            Assert.That(ReadWord(bus, 0x6000), Is.EqualTo((ushort)0xAAAA), "nothing above it");
        }

        [Test]
        public void FaultThroughATaskGate_Into386Task_PushesTheErrorCodeAsADoubleword()
        {
            // "The error code is pushed on the stack as a doubleword" (i486 PRM 1992, section 9.8,
            // 486prm.txt line 10514), onto the new task's stack (INT pseudocode, TASK-GATE, lines
            // 29161-29173).
            var (cpu, bus) = Make();
            ref CpuState8086 s = ref cpu.Registers.State;
            // Run in the 286 task first, so the 32-bit TSS is free to be switched to.
            TaskSwitch.TryDispatchFar(ref s, Tss16Sel, isCall: false, callerCs: Code32, callerEip: 0x5000);
            WriteDword(bus, Tss32Base + 0x20, 0x00004000u);   // EIP
            WriteDword(bus, Tss32Base + 0x24, 0x00000002u);   // EFLAGS
            WriteDword(bus, Tss32Base + 0x38, 0x00007000u);   // ESP
            WriteWord(bus, Tss32Base + 0x48, Flat32);
            WriteWord(bus, Tss32Base + 0x4C, Code32);
            WriteWord(bus, Tss32Base + 0x50, Flat32);
            WriteWord(bus, Tss32Base + 0x54, Flat32);
            SeedTaskGate(bus, 0x0D, Tss32Sel);
            WriteDword(bus, 0x6FFC, 0xFFFFFFFFu);

            RaiseGp(ref s, 0x1234);

            Assert.That(s.TrSelector, Is.EqualTo(Tss32Sel), "switched to the handler task");
            Assert.That(s.EIP, Is.EqualTo(0x4000u));
            Assert.That(s.ESP, Is.EqualTo(0x6FFCu), "one doubleword pushed");
            Assert.That(bus.ReadMemory32(0x6FFC), Is.EqualTo(0x00001234u), "the error code, upper half written");
        }

        private static void RaiseGp(ref CpuState8086 s, ushort errorCode)
        {
            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseFault(ref s,
                RetroCore.CPU.Intelx86.Instructions.Instructions.VectorGeneralProtection,
                errorCode, hasErrorCode: true);
        }

        // A task gate (type 5, DPL 0, present) in the IDT.
        private static void SeedTaskGate(TestBus bus, int vector, ushort tssSelector)
        {
            uint gate = IdtBase + (uint)vector * 8;
            WriteWord(bus, gate + 0, 0);
            WriteWord(bus, gate + 2, tssSelector);
            bus.Memory[gate + 4] = 0;
            bus.Memory[gate + 5] = 0x85;
            WriteWord(bus, gate + 6, 0);
        }

        // GDT at 20000: 08 flat 32-bit code, 10 flat data, 28 32-bit TSS (current task, busy),
        // 38 and 40 two 16-bit TSSs (type 1, limit 2B), 48 16-bit data. IDT at 10000 with vector 0A -> 08:3000.
        // The 286 TSS at C1000 holds IP 1234, FLAGS 0043, AX..DI 1111 2222 3333 4444 6000 5555
        // 6666 7777, ES CS SS DS = 10 08 10 10, LDT 0. The second one at C2000 is a copy.
        private static (Cpu8086 cpu, TestBus bus) Make()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            SeedSegment(bus, GdtBase + Code32, 0u, 0xFFFFF, 0x9A, 0xC0);
            SeedSegment(bus, GdtBase + Flat32, 0u, 0xFFFFF, 0x92, 0xC0);
            SeedSegment(bus, GdtBase + Tss32Sel, Tss32Base, 0x67, 0x8B, 0x00);
            SeedSegment(bus, GdtBase + Tss16Sel, Tss16Base, 0x2B, 0x81, 0x00);
            SeedSegment(bus, GdtBase + Tss16BSel, Tss16BBase, 0x2B, 0x81, 0x00);
            SeedSegment(bus, GdtBase + Data16, 0u, 0xFFFF, 0x92, 0x00);
            uint gate = IdtBase + 0x0A * 8;
            WriteWord(bus, gate + 0, (ushort)InvalidTssHandler);
            WriteWord(bus, gate + 2, Code32);
            bus.Memory[gate + 5] = 0x8E;
            SeedTss16(bus, Tss16Base);
            SeedTss16(bus, Tss16BBase);

            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0x4F;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref s, 1, Code32);
            SegmentLoader.Load(ref s, 2, Flat32);
            SegmentLoader.Load(ref s, 3, Flat32);
            SegmentLoader.Load(ref s, 0, Flat32);
            s.EIP = 0x5000;
            s.ESP = 0x8000;
            s.TrSelector = Tss32Sel;
            s.TrBase = Tss32Base;
            s.TrLimit = 0x67;
            s.TrAccess = 0x8B;
            return (cpu, bus);
        }

        private static void SeedTss16(TestBus bus, uint at)
        {
            WriteWord(bus, at + 0x0E, 0x1234);
            WriteWord(bus, at + 0x10, 0x0043);
            WriteWord(bus, at + 0x12, 0x1111);
            WriteWord(bus, at + 0x14, 0x2222);
            WriteWord(bus, at + 0x16, 0x3333);
            WriteWord(bus, at + 0x18, 0x4444);
            WriteWord(bus, at + 0x1A, 0x6000);
            WriteWord(bus, at + 0x1C, 0x5555);
            WriteWord(bus, at + 0x1E, 0x6666);
            WriteWord(bus, at + 0x20, 0x7777);
            WriteWord(bus, at + 0x22, Flat32);
            WriteWord(bus, at + 0x24, Code32);
            WriteWord(bus, at + 0x26, Flat32);
            WriteWord(bus, at + 0x28, Flat32);
            WriteWord(bus, at + 0x2A, 0);
        }

        private static void SeedSegment(TestBus bus, uint at, uint baseAddress, uint limit, byte access, byte flags)
        {
            bus.Memory[at + 0] = (byte)limit;
            bus.Memory[at + 1] = (byte)(limit >> 8);
            bus.Memory[at + 2] = (byte)baseAddress;
            bus.Memory[at + 3] = (byte)(baseAddress >> 8);
            bus.Memory[at + 4] = (byte)(baseAddress >> 16);
            bus.Memory[at + 5] = access;
            bus.Memory[at + 6] = (byte)(((limit >> 16) & 0x0F) | (uint)flags);
            bus.Memory[at + 7] = (byte)(baseAddress >> 24);
        }

        private static void WriteWord(TestBus bus, uint at, ushort value)
        {
            bus.Memory[at] = (byte)value;
            bus.Memory[at + 1] = (byte)(value >> 8);
        }

        private static void WriteDword(TestBus bus, uint at, uint value)
        {
            WriteWord(bus, at, (ushort)value);
            WriteWord(bus, at + 2, (ushort)(value >> 16));
        }

        private static ushort ReadWord(TestBus bus, uint at)
        {
            return (ushort)(bus.Memory[at] | (bus.Memory[at + 1] << 8));
        }
    }
}
