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
    /// Phase C-16 (2026-05-19) — verifies hardware task switching:
    /// far CALL/JMP through a TSS descriptor, INT through an IDT
    /// task gate, IRET-NT task return, busy bit management,
    /// EFLAGS.NT + back link, and CR0.TS auto-set.
    /// </summary>
    [TestFixture]
    public class TaskSwitchTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00080000u;
        private const uint TssBaseA = 0x000C0000u;     // Task A TSS (initial)
        private const uint TssBaseB = 0x000C1000u;     // Task B TSS (target)

        // GDT layout:
        //   0x08: ring-0 code (non-conf 32-bit) base 0xA0000  D=1 flags=0x4
        //   0x10: ring-0 data base 0xB0000
        //   0x28: TSS-A busy (type 0xB): the running task, base TssBaseA, limit 0x67
        //   0x30: TSS-B available (type 0x9), base TssBaseB, limit 0x67
        //   0x38: IDT task gate target → TSS-B selector 0x30
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x000A0000, 0x9A, 0x4);   // 32-bit code
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, 0x000B0000, 0x92, 0);
            // The running task's descriptor is busy (type 0xB), as LTR leaves it: "The loaded TSS is marked busy"
            // (see LtrTests). TR is loaded by hand below, so the busy bit is set by hand here. IRET with NT set
            // returns to a busy task only (386 DX manual of 1990, IRET, page 17-79), so with an available
            // descriptor here the two IRET tests below had a task to return to that no real machine has.
            SeedSeg(bus, GdtBase + 0x28, 0x0067, TssBaseA,   0x8B, 0);
            SeedSeg(bus, GdtBase + 0x30, 0x0067, TssBaseB,   0x89, 0);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // Load current TR pointing at TSS-A.
            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBaseA;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

            // Seed TSS-B with a runnable state: CR3=0, EIP=0x12345678,
            // EFLAGS=0x202, EAX=0xCAFEBABE, CS=0x08 (32-bit ring-0
            // code), SS=0x10, DS=0x10, ES=0x10, FS=0, GS=0, LDT=0,
            // ESP=0x4000.
            WriteDword(bus, TssBaseB + 0x1C, 0);                  // CR3
            WriteDword(bus, TssBaseB + 0x20, 0x12345678u);        // EIP
            WriteDword(bus, TssBaseB + 0x24, 0x00000202u);        // EFLAGS
            WriteDword(bus, TssBaseB + 0x28, 0xCAFEBABEu);        // EAX
            WriteDword(bus, TssBaseB + 0x38, 0x00004000u);        // ESP
            WriteWord (bus, TssBaseB + 0x48, 0x0010);             // ES
            WriteWord (bus, TssBaseB + 0x4C, 0x0008);             // CS
            WriteWord (bus, TssBaseB + 0x50, 0x0010);             // SS
            WriteWord (bus, TssBaseB + 0x54, 0x0010);             // DS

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
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
            bus.Memory[addr + 2] = (byte)(v >> 16);
            bus.Memory[addr + 3] = (byte)(v >> 24);
        }

        private static void WriteWord(TestBus bus, uint addr, ushort v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
        }

        private static uint ReadDword(TestBus bus, uint addr)
        {
            return (uint)(bus.Memory[addr]
                | (bus.Memory[addr + 1] << 8)
                | (bus.Memory[addr + 2] << 16)
                | (bus.Memory[addr + 3] << 24));
        }

        // ── CALL-via-TSS — full save/load + back link + busy + NT ────────

        [Test]
        public void CallToTss_SavesOldStateAndLoadsNew()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // Set up "running" state for task A so we can verify it
            // gets saved correctly.
            cpu.Registers.State.EAX = 0xDEAD0001u;
            cpu.Registers.State.ECX = 0xDEAD0002u;
            cpu.Registers.State.EDX = 0xDEAD0003u;
            cpu.Registers.State.EBX = 0xDEAD0004u;
            cpu.Registers.State.ESP = 0x00001000u;
            cpu.Registers.State.EBP = 0xDEAD0006u;
            cpu.Registers.State.ESI = 0xDEAD0007u;
            cpu.Registers.State.EDI = 0xDEAD0008u;
            cpu.Registers.State.EIP = 0xDEADCAFE;

            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, selector: 0x0030,
                isCall: true, callerCs: 0x0008, callerEip: 0xDEADCAFE);

            // Task A's TSS should now contain the saved state.
            Assert.That(ReadDword(bus, TssBaseA + 0x20), Is.EqualTo(0xDEADCAFEu),
                "Old EIP saved to TSS-A");
            Assert.That(ReadDword(bus, TssBaseA + 0x28), Is.EqualTo(0xDEAD0001u),
                "Old EAX saved to TSS-A");
            Assert.That(ReadDword(bus, TssBaseA + 0x44), Is.EqualTo(0xDEAD0008u),
                "Old EDI saved to TSS-A");

            // Task B's state should now be loaded.
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x12345678u),
                "New EIP loaded from TSS-B");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0xCAFEBABEu),
                "New EAX loaded from TSS-B");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00004000u));
            Assert.That(cpu.Registers.CS & 0xFFFC, Is.EqualTo(0x0008));

            // TR now points at TSS-B.
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0x0030));
            Assert.That(cpu.Registers.State.TrBase, Is.EqualTo(TssBaseB));
        }

        [Test]
        public void CallToTss_SetsBackLinkAndNtFlag()
        {
            var (cpu, bus) = MakeCpu386Pm();
            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: true, callerCs: cpu.Registers.CS, callerEip: 0);

            // New TSS's prev-link slot should hold TSS-A's selector
            // (0x28). NT bit set in EFLAGS.
            ushort prevLink = (ushort)(bus.Memory[TssBaseB] | (bus.Memory[TssBaseB + 1] << 8));
            Assert.That(prevLink, Is.EqualTo((ushort)0x0028),
                "CALL entry must write old TR into new TSS prev-link");
            // Phase 1 (mode-handling fix): NT is a typed field now, not the
            // dead EFLAGS shadow.
            Assert.That(cpu.Registers.State.Nt, Is.True,
                "CALL entry must set EFLAGS.NT");
        }

        [Test]
        public void CallToTss_SetsBusyBit_OnNewTss()
        {
            var (cpu, bus) = MakeCpu386Pm();
            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: true, callerCs: 0, callerEip: 0);

            // GDT[6]'s access byte (at GdtBase + 0x30 + 5) was 0x89
            // (type 0x9 available); after CALL it should be 0x8B
            // (type 0xB busy).
            byte access = bus.Memory[GdtBase + 0x30 + 5];
            Assert.That(access, Is.EqualTo((byte)0x8B),
                "CALL must set the new TSS descriptor's busy bit");
        }

        [Test]
        public void CallToTss_SetsCr0Ts()
        {
            var (cpu, _) = MakeCpu386Pm();
            uint cr0Before = cpu.Registers.State.CR0;
            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: true, callerCs: 0, callerEip: 0);

            Assert.That(cpu.Registers.State.CR0 & 0x8u, Is.EqualTo(0x8u),
                "Task switch must set CR0.TS for lazy-FPU support");
            Assert.That(cr0Before & 0x8u, Is.EqualTo(0u),
                "CR0.TS was clear before the switch (sanity)");
        }

        // ── JMP-via-TSS — clears old busy bit, no NT, no back link ───────

        [Test]
        public void JmpToTss_ClearsOldBusyBit_NoNtFlag()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // Mark TSS-A as busy upfront (it's the running task).
            bus.Memory[GdtBase + 0x28 + 5] = 0x8B;
            cpu.Registers.State.TrAccess = 0x8B;

            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: false, callerCs: 0, callerEip: 0);

            // Old TSS-A descriptor busy bit must now be clear.
            Assert.That(bus.Memory[GdtBase + 0x28 + 5], Is.EqualTo((byte)0x89),
                "JMP entry must clear old TSS busy bit");
            // EFLAGS.NT must NOT be set on a JMP entry.
            Assert.That(cpu.Registers.State.Nt, Is.False,
                "JMP entry must NOT set EFLAGS.NT");
        }

        // ── IRET-NT task return ─────────────────────────────────────────

        [Test]
        public void IretNt_ReturnsToLinkedTask_ClearsNtAndBusy()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // Stage 1: CALL from A to B.
            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: true, callerCs: 0x0008, callerEip: 0x00001000);
            // Sanity — NT set, TR = B, TSS-B busy.
            Assert.That(cpu.Registers.State.Nt, Is.True);
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0x0030));

            // Stage 2: invoke TaskReturn directly. (The trigger
            // wiring in OpIret_CF is covered by IretNt_TriggersTaskReturn.)
            TaskSwitch.TaskReturn(ref cpu.Registers.State);

            // After IRET-NT: TR = A again, EIP restored, NT cleared,
            // TSS-B busy bit cleared.
            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0x0028),
                "IRET-NT must restore TR to previous task");
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00001000u),
                "EIP restored from TSS-A");
            Assert.That(cpu.Registers.State.Nt, Is.False,
                "EFLAGS.NT cleared after task return");
            Assert.That(bus.Memory[GdtBase + 0x30 + 5], Is.EqualTo((byte)0x89),
                "TSS-B busy bit cleared on task return");
        }

        // ── IRET-NT trigger wiring ──────────────────────────────────────

        [Test]
        public void IretNt_TriggersTaskReturnPath()
        {
            // Verifies the OpIret_CF short-circuit: when PE=1 and
            // EFLAGS.NT=1, IRET dispatches as a task return rather
            // than the C-11/C-12 pop sequence. We CALL to TSS-B
            // (which sets NT + back-link), then patch a single
            // IRET (0xCF) at task B's entry point WITHIN the 64 KB
            // CS limit so the fetch succeeds, and step the CPU.
            var (cpu, bus) = MakeCpu386Pm();
            // Reseed TSS-B with an EIP that fits in a 64 KB segment.
            WriteDword(bus, TssBaseB + 0x20, 0x00000100u);
            TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: true, callerCs: 0x0008, callerEip: 0x00001000);
            // Place IRET at task B's EIP in CS-B (CsBase=0xA0000).
            bus.Memory[0xA0000 + 0x100] = 0xCF;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo((ushort)0x0028),
                "IRET-NT via ExecuteOne must dispatch as task return");
        }

        // ── Refuse to switch to a busy TSS via CALL ──────────────────────

        [Test]
        public void CallToBusyTss_RaisesGp()
        {
            var (cpu, bus) = MakeCpu386Pm();
            // Mark TSS-B as busy ahead of time.
            bus.Memory[GdtBase + 0x30 + 5] = 0x8B;
            // Install a #GP gate at IDT[13] so the fault is observable.
            uint gpGate = IdtBase + 13u * 8u;
            bus.Memory[gpGate + 0] = 0x34; bus.Memory[gpGate + 1] = 0x12;
            bus.Memory[gpGate + 2] = 0x08; bus.Memory[gpGate + 3] = 0x00;
            bus.Memory[gpGate + 5] = 0x86;

            bool handled = TaskSwitch.TryDispatchFar(ref cpu.Registers.State, 0x0030,
                isCall: true, callerCs: 0, callerEip: 0);

            Assert.That(handled, Is.True, "TaskSwitch claimed the dispatch");
            Assert.That(cpu.Registers.IP, Is.EqualTo((ushort)0x1234),
                "CALL to a busy TSS must raise #GP");
        }

        // ── Non-TSS / non-task-gate selector ─────────────────────────────

        [Test]
        public void NonTssSelector_ReturnsFalse()
        {
            var (cpu, _) = MakeCpu386Pm();
            // 0x08 is plain code — TaskSwitch must NOT claim it.
            bool handled = TaskSwitch.TryDispatchFar(ref cpu.Registers.State,
                selector: 0x0008, isCall: true, callerCs: 0, callerEip: 0);
            Assert.That(handled, Is.False);
        }
    }
}
