//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Intelx86.Translation;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The protected mode machine the task switch tests share: a GDT with code, data, three TSSs and task gates, an
    /// LDT that holds one more TSS descriptor, an IDT with handlers for #TS, #NP and #GP and two task gates, and a
    /// running task.
    /// </summary>
    /// <remarks>
    /// One machine for the 80286 and the 80386: 16-bit code and 16-bit interrupt gates on both, and the TSS of the
    /// processor (80286: type 1, the 44-byte layout of Figure 8-1 of the 80286 and 80287 Programmer's Reference
    /// Manual, 1987, order number 210498-005; 80386: type 9, 104 bytes, Figure 7-1 of the 386 DX Microprocessor
    /// Programmer's Reference Manual, 1990, page 7-3).
    /// </remarks>
    public static class TaskSwitchBench
    {
        internal const uint GdtBase = 0x00020000u;
        internal const uint LdtBase = 0x00030000u;
        internal const uint IdtBase = 0x00080000u;
        internal const uint TssBaseA = 0x000C0000u;     // the running task
        internal const uint TssBaseB = 0x000C1000u;     // the wanted task, descriptor DPL 0
        internal const uint TssBaseC = 0x000C2000u;     // a wanted task whose descriptor has DPL 3
        internal const uint TssBaseD = 0x000C3000u;     // a task whose descriptor lies in the LDT
        internal const uint Ring0DataBase = 0x000B0000u;
        internal const uint Ring3CodeBase = 0x000E0000u;
        internal const uint Ring0CodeBase = 0x000A0000u;

        internal const ushort SelCode0 = 0x0008;
        internal const ushort SelData0 = 0x0010;
        internal const ushort SelCode3 = 0x0018;
        internal const ushort SelData3 = 0x0020;
        internal const ushort SelTssA = 0x0028;
        internal const ushort SelTssB = 0x0030;         // TSS, DPL 0
        internal const ushort SelGate0 = 0x0038;        // task gate to B, DPL 0
        internal const ushort SelGate3 = 0x0040;        // task gate to B, DPL 3
        internal const ushort SelTssC = 0x0048;         // TSS, DPL 3
        internal const ushort SelLdt = 0x0050;          // the LDT
        internal const ushort SelFree1 = 0x0058;        // empty: a test puts its own descriptor here
        internal const ushort SelFree2 = 0x0060;        // empty: a test puts its own descriptor here
        internal const ushort SelLocalTss = 0x000C;     // slot 1 of the LDT (the local bit is set): TSS D, DPL 0

        internal const ushort GpHandler = 0xAABB;
        internal const ushort TsHandler = 0xCCDD;
        internal const ushort NpHandler = 0x9988;
        internal const ushort SsHandler = 0x7766;
        internal const ushort NewTaskIp = 0x1234;
        internal const ushort CodeStart = 0x0200;
        internal const ushort Ring0StackTop = 0x1000;
        internal const ushort NewTaskRing0StackTop = 0x0800;   // the level 0 stack in the TSS of a level 3 task (MakeRing3Task)
        internal const ushort NewTaskSp = 0x4000;              // the stack pointer in the TSS of every task SeedTask makes

        internal const byte IntGateDpl0 = 0x60;         // IDT task gate, DPL 0
        internal const byte IntGateDpl3 = 0x61;         // IDT task gate, DPL 3
        internal const byte IntFree = 0x62;             // empty: a test puts its own gate here

        internal static Cpu8086 MakeCpu(CpuLevel level, out TestBus bus)
        {
            bool tss32 = level >= CpuLevel.Intel80386;
            byte tssType = tss32 ? (byte)0x09 : (byte)0x01;
            uint tssLimit = TssLimit(level);

            bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            SeedSeg(bus, GdtBase + SelCode0, 0xFFFF, Ring0CodeBase, 0x9A);
            SeedSeg(bus, GdtBase + SelData0, 0xFFFF, Ring0DataBase, 0x92);
            SeedSeg(bus, GdtBase + SelCode3, 0xFFFF, Ring3CodeBase, 0xFA);
            SeedSeg(bus, GdtBase + SelData3, 0xFFFF, 0x000F0000, 0xF2);
            SeedSeg(bus, GdtBase + SelTssA, tssLimit, TssBaseA, (byte)(0x80 | tssType));
            SeedSeg(bus, GdtBase + SelTssB, tssLimit, TssBaseB, (byte)(0x80 | tssType));           // DPL 0
            SeedGate(bus, GdtBase + SelGate0, 0, SelTssB, 0x85);                                   // task gate, DPL 0
            SeedGate(bus, GdtBase + SelGate3, 0, SelTssB, 0xE5);                                   // task gate, DPL 3
            SeedSeg(bus, GdtBase + SelTssC, tssLimit, TssBaseC, (byte)(0xE0 | tssType));           // DPL 3
            SeedSeg(bus, GdtBase + SelLdt, 0x00FF, LdtBase, 0x82);                                 // LDT
            SeedSeg(bus, LdtBase + (SelLocalTss & 0xFFF8u), tssLimit, TssBaseD, (byte)(0x80 | tssType));

            // The stack of privilege level 0 in the running task's TSS, for the fault handler.
            if (tss32)
            {
                WriteDword(bus, TssBaseA + 0x04, Ring0StackTop);
                WriteWord(bus, TssBaseA + 0x08, SelData0);
            }
            else
            {
                WriteWord(bus, TssBaseA + 0x02, Ring0StackTop);
                WriteWord(bus, TssBaseA + 0x04, SelData0);
            }
            SeedTask(bus, TssBaseB, tss32);
            SeedTask(bus, TssBaseC, tss32);
            SeedTask(bus, TssBaseD, tss32);

            SeedGate(bus, IdtBase + 10 * 8, TsHandler, SelCode0, 0x86);                            // #TS, 16-bit interrupt gate
            SeedGate(bus, IdtBase + 11 * 8, NpHandler, SelCode0, 0x86);                            // #NP
            SeedGate(bus, IdtBase + 12 * 8, SsHandler, SelCode0, 0x86);                            // #SS
            SeedGate(bus, IdtBase + 13 * 8, GpHandler, SelCode0, 0x86);                            // #GP
            SeedGate(bus, IdtBase + (uint)IntGateDpl0 * 8, 0, SelTssB, 0x85);
            SeedGate(bus, IdtBase + (uint)IntGateDpl3 * 8, 0, SelTssB, 0xE5);

            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.LdtrSelector = SelLdt;
            s.LdtrBase = LdtBase;
            s.LdtrLimit = 0x00FF;
            s.LdtrAccess = 0x82;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            s.TrSelector = SelTssA;
            s.TrBase = TssBaseA;
            s.TrLimit = tssLimit;
            s.TrAccess = (ushort)(0x80 | tssType | 0x02);
            return cpu;
        }

        // The smallest limit a TSS of this processor may have: 43 on the 80286, 103 on the 80386.
        internal static uint TssLimit(CpuLevel level)
        {
            return level >= CpuLevel.Intel80386 ? 0x67u : 0x2Bu;
        }

        // A task that can run: privilege level 0 code at NewTaskIp.
        internal static void SeedTask(TestBus bus, uint tss, bool tss32)
        {
            if (tss32)
            {
                WriteDword(bus, tss + 0x20, NewTaskIp);
                WriteDword(bus, tss + 0x24, 0x00000002u);
                WriteDword(bus, tss + 0x38, 0x00004000u);
                WriteWord(bus, tss + 0x48, SelData0);
                WriteWord(bus, tss + 0x4C, SelCode0);
                WriteWord(bus, tss + 0x50, SelData0);
                WriteWord(bus, tss + 0x54, SelData0);
                return;
            }
            WriteWord(bus, tss + 0x0E, NewTaskIp);
            WriteWord(bus, tss + 0x10, 0x0002);
            WriteWord(bus, tss + 0x1A, 0x4000);
            WriteWord(bus, tss + 0x22, SelData0);
            WriteWord(bus, tss + 0x24, SelCode0);
            WriteWord(bus, tss + 0x26, SelData0);
            WriteWord(bus, tss + 0x28, SelData0);
        }

        // The fields of a TSS the tests change, by name.
        public enum TssField
        {
            Ldt,
            Es,
            Cs,
            Ss,
            Ds,
            Fs,     // 32-bit TSS only
            Gs,     // 32-bit TSS only
            Ip,
            Flags,
        }

        // Writes one 16-bit field of a TSS: offsets of the 32-bit TSS from Figure 7-1 of the 386 DX manual of 1990
        // (page 7-3), of the 16-bit TSS from Figure 8-1 of the 80286 manual of 1987.
        internal static void SetTssField(TestBus bus, uint tss, bool tss32, TssField field, ushort value)
        {
            uint offset = field switch
            {
                TssField.Ldt => tss32 ? 0x60u : 0x2Au,
                TssField.Es => tss32 ? 0x48u : 0x22u,
                TssField.Cs => tss32 ? 0x4Cu : 0x24u,
                TssField.Ss => tss32 ? 0x50u : 0x26u,
                TssField.Ds => tss32 ? 0x54u : 0x28u,
                TssField.Fs => 0x58u,
                TssField.Gs => 0x5Cu,
                TssField.Ip => tss32 ? 0x20u : 0x0Eu,
                _ => tss32 ? 0x24u : 0x10u,
            };
            Assert.That(tss32 || (field != TssField.Fs && field != TssField.Gs), Is.True,
                "FIXTURE BROKEN, not the code under test: a 16-bit TSS has no FS and no GS");
            WriteWord(bus, tss + offset, value);
        }

        // Turns a task made by SeedTask into a level 3 task: code, stack and data segments of level 3, and a
        // level 0 stack of its own in its TSS, which a fault handler gets when the fault is taken in this task.
        internal static void MakeRing3Task(TestBus bus, uint tss, bool tss32)
        {
            SetTssField(bus, tss, tss32, TssField.Cs, SelCode3 | 3);
            SetTssField(bus, tss, tss32, TssField.Ss, SelData3 | 3);
            SetTssField(bus, tss, tss32, TssField.Ds, SelData3 | 3);
            SetTssField(bus, tss, tss32, TssField.Es, SelData3 | 3);
            if (tss32)
            {
                WriteDword(bus, tss + 0x04, NewTaskRing0StackTop);
                WriteWord(bus, tss + 0x08, SelData0);
            }
            else
            {
                WriteWord(bus, tss + 0x02, NewTaskRing0StackTop);
                WriteWord(bus, tss + 0x04, SelData0);
            }
        }

        // A fault was taken in the NEW task, which is a level 3 task (MakeRing3Task): the processor is in the
        // wanted handler on the level 0 stack of the new task's TSS, TR names the new task and its descriptor is
        // busy, and the address saved for the handler is the new task's first instruction. 16-bit interrupt gate
        // from level 3: the stack holds, from the top, error code, IP, CS, FLAGS, SP and SS. 386 DX manual of
        // 1990, section 7.5, step 5 (page 7-9): "Any errors detected in this step occur in the context of the new
        // task. To an exception handler, the first instruction of the new task appears not to have executed."
        internal static void AssertFaultInNewTask(Cpu8086 cpu, TestBus bus, ushort handler, ushort errorCode, ushort newTss, ushort newCs)
        {
            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo(HandlerName(handler)), "the fault that was raised");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode0));
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(newTss), "TR names the new task");
            Assert.That(bus.Memory[GdtBase + newTss + 5] & 0x02, Is.EqualTo(0x02), "the new task's TSS is marked busy");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(NewTaskRing0StackTop - 12)),
                "six words on the level 0 stack that the NEW task's TSS names");
            uint top = Ring0DataBase + cpu.Registers.SP;
            Assert.That(ReadWord(bus, top), Is.EqualTo(errorCode), "error code");
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo(NewTaskIp), "saved IP = the first instruction of the new task");
            Assert.That(ReadWord(bus, top + 4), Is.EqualTo(newCs), "saved CS = the code segment selector from the new TSS");
            Assert.That(ReadWord(bus, top + 8), Is.EqualTo(NewTaskSp), "saved SP = the stack pointer from the new TSS");
        }

        internal static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0;
            bus.Memory[addr + 7] = 0;
        }

        internal static void SeedGate(TestBus bus, uint addr, ushort offset, ushort selector, byte access)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0;
            bus.Memory[addr + 7] = 0;
        }

        internal static void WriteWord(TestBus bus, uint addr, ushort v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
        }

        internal static void WriteDword(TestBus bus, uint addr, uint v)
        {
            WriteWord(bus, addr, (ushort)v);
            WriteWord(bus, addr + 2, (ushort)(v >> 16));
        }

        internal static ushort ReadWord(TestBus bus, uint addr)
        {
            return (ushort)(bus.Memory[addr] | (bus.Memory[addr + 1] << 8));
        }

        // Puts the processor at privilege level 3 (or 0) at CodeStart and lays down one instruction there.
        internal static void PlaceCode(Cpu8086 cpu, TestBus bus, bool ring3, byte b0, byte b1, byte b2, byte b3, byte b4)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            SegmentLoader.Load(ref s, 1, ring3 ? (ushort)(SelCode3 | 3) : SelCode0);
            SegmentLoader.Load(ref s, 2, ring3 ? (ushort)(SelData3 | 3) : SelData0);
            cpu.Registers.SP = ring3 ? (ushort)0x0100 : Ring0StackTop;
            cpu.Registers.IP = CodeStart;
            uint at = (ring3 ? Ring3CodeBase : Ring0CodeBase) + CodeStart;
            bus.Memory[at] = b0;
            bus.Memory[at + 1] = b1;
            bus.Memory[at + 2] = b2;
            bus.Memory[at + 3] = b3;
            bus.Memory[at + 4] = b4;
            // FIXTURE control: the checks under test compare with this level.
            Assert.That(RetroCore.CPU.Intelx86.Instructions.Instructions.CurrentCpl(ref s), Is.EqualTo(ring3 ? 3 : 0),
                "FIXTURE BROKEN, not the code under test: the privilege level is not the one the test needs");
        }

        internal static void PlaceFar(Cpu8086 cpu, TestBus bus, bool ring3, bool call, ushort selector)
        {
            // JMP ptr16:16 is EA, CALL ptr16:16 is 9A; offset first, then the selector. The offset is not used
            // for a task.
            PlaceCode(cpu, bus, ring3, call ? (byte)0x9A : (byte)0xEA, 0x00, 0x00, (byte)selector, (byte)(selector >> 8));
        }

        // Level 0 code that runs IRET with NT set, and the back link of the running task's TSS names
        // backLink: a return to that task (386 DX manual of 1990, IRET, TASK-RETURN, page 17-79).
        internal static void PlaceTaskReturn(Cpu8086 cpu, TestBus bus, ushort backLink)
        {
            PlaceCode(cpu, bus, ring3: false, 0xCF, 0x90, 0x90, 0x90, 0x90);
            WriteWord(bus, TssBaseA, backLink);
            cpu.Registers.State.Nt = true;
            // The running task's descriptor is busy in the GDT, as it is on a real machine.
            bus.Memory[GdtBase + SelTssA + 5] |= 0x02;
        }

        internal static void AssertSwitched(Cpu8086 cpu, ushort tssSelector, bool nested)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.TrSelector, Is.EqualTo(tssSelector), "TR names the new task");
            Assert.That(cpu.Registers.IP, Is.EqualTo(NewTaskIp), "the new task runs from the IP in its TSS");
            Assert.That(s.CS, Is.EqualTo(SelCode0));
            Assert.That(s.Nt, Is.EqualTo(nested));
        }

        internal static byte AvailableTss(CpuLevel level, int dpl)
        {
            return (byte)(0x80 | (dpl << 5) | (level >= CpuLevel.Intel80386 ? 0x09 : 0x01));
        }

        // The name of the fault whose handler the processor is in, for the message of a failed test.
        internal static string HandlerName(ushort ip)
        {
            return ip switch
            {
                GpHandler => "#GP",
                TsHandler => "#TS",
                NpHandler => "#NP",
                SsHandler => "#SS",
                NewTaskIp => "none: the task was switched",
                _ => $"none: IP is {ip:X4}",
            };
        }

        // The processor is in the handler of the wanted fault, entered from level 0 code, and the error code on
        // the handler's stack is the wanted one. 16-bit interrupt gate: the stack holds, from the top, error
        // code, IP, CS and FLAGS.
        internal static void AssertFault(Cpu8086 cpu, TestBus bus, ushort handler, ushort errorCode)
        {
            Assert.That(HandlerName(cpu.Registers.IP), Is.EqualTo(HandlerName(handler)), "the fault that was raised");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(SelCode0));
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(Ring0StackTop - 8)), "four words on the handler's stack");
            Assert.That(ReadWord(bus, Ring0DataBase + cpu.Registers.SP), Is.EqualTo(errorCode), "error code");
        }

        // The fault was taken in the OLD task and on the instruction: the saved address is the instruction's,
        // TR still names the running task and nothing was written into its TSS. 386 DX manual of 1990, section
        // 7.5, step 2 (page 7-9): "Any errors up to this point occur in the context of the current task. These
        // errors restore any changes made in the processor state ... This lets the return address for the
        // exception handler point to the error-generating instruction, rather than the instruction following"
        // it; the state is saved in step 3, after these checks. Section 9.9.10 (page 9-17): "Until the processor
        // has completely verified the presence of the new TSS, the exception occurs in the context of the
        // original task."
        internal static void AssertInOldTaskOnInstruction(Cpu8086 cpu, TestBus bus, bool tss32)
        {
            uint top = Ring0DataBase + cpu.Registers.SP;
            Assert.That(ReadWord(bus, top + 2), Is.EqualTo(CodeStart),
                "saved IP = the address of the instruction that asked for the switch, so it can be run again");
            Assert.That(ReadWord(bus, top + 4), Is.EqualTo(SelCode0), "saved CS = the old task's code segment");
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(SelTssA), "TR still names the running task");
            Assert.That(ReadWord(bus, TssBaseA + (tss32 ? 0x20u : 0x0Eu)), Is.EqualTo(0),
                "nothing was saved into the running task's TSS (its IP field is still 0)");
        }
    }
}
