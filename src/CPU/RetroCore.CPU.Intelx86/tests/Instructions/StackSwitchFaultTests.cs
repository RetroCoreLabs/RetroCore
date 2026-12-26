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
    /// A page fault on the more privileged stack, AFTER an interrupt or a far CALL through a
    /// call gate has switched to it, is reported with the program's own SS:SP.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986) §9.1 (page 153): a fault detected
    /// during an instruction "is reported with the machine restored to a state that permits
    /// the instruction to be restarted". Table 9-6 (pages 172-173) marks the page fault
    /// restartable for any memory reference. The page fault handler returns with IRET to the
    /// SS:SP its frame holds, so only the program's own SS:SP lets the program go on.</para>
    /// <para>Before 2026-11-08 the emulator put SP back but kept the new SS, so the page fault
    /// frame held the level-1 SS with the user's SP (Nuget/BUGS.md "Intel x86, a fault after
    /// a stack switch keeps the new SS").</para>
    /// <para>The fixture runs user code at level 3. INT 80h and the call gate go to level 1,
    /// whose stack page is not present; the page fault handler runs at level 0 on a stack
    /// that is present, so the fault frame can be read.</para>
    /// </remarks>
    [TestFixture]
    public class StackSwitchFaultTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint PageDir = 0x00070000u;
        private const uint PageTable = 0x00071000u;
        private const uint IdtBase = 0x00080000u;
        private const uint Ring0StackBase = 0x000B0000u;
        private const uint TssBase = 0x000C0000u;
        private const uint Level1StackBase = 0x000C8000u;   // the page the test marks not present
        private const uint UserCodeBase = 0x000E0000u;
        private const uint UserStackBase = 0x000F0000u;
        private const ushort UserCs = 0x001B;
        private const ushort UserSs = 0x0023;
        private const ushort UserSp = 0x0F00;
        private const ushort UserIp = 0x0100;
        private const ushort Level1Ss = 0x0039;
        private const ushort PageFaultHandler = 0x0C0C;
        private const ushort InterruptTarget = 0x1234;
        private const ushort CallGateTarget = 0x5678;

        /// <summary>
        /// INT 80h to level 1: the first push onto the level-1 stack faults. The page fault
        /// frame holds the user's SS and SP, and the INT itself as the place to restart.
        /// </summary>
        [Test]
        public void Interrupt_page_fault_on_the_new_stack_reports_the_interrupted_stack()
        {
            Cpu8086 cpu = MakeCpu(0xCD, 0x80);   // INT 80h

            cpu.ExecuteOne();

            AssertPageFaultFrame(cpu);
        }

        /// <summary>
        /// CALL FAR through a call gate to level 1: the first push onto the level-1 stack
        /// faults. The page fault frame holds the caller's SS and SP, and the CALL as the place
        /// to restart.
        /// </summary>
        [Test]
        public void CallGate_page_fault_on_the_new_stack_reports_the_callers_stack()
        {
            Cpu8086 cpu = MakeCpu(0x9A, 0x00, 0x00, 0x4B, 0x00);   // CALL FAR 004B:0000

            cpu.ExecuteOne();

            AssertPageFaultFrame(cpu);
        }

        // The page fault handler runs at level 0 through a 16-bit interrupt gate, so its stack
        // holds, from 0x1000 down: the old SS, the old SP, FLAGS, CS, IP and the error code.
        private static void AssertPageFaultFrame(Cpu8086 cpu)
        {
            TestBus bus = (TestBus)cpu.Registers.State.Bus;
            Assert.That(cpu.Registers.CS, Is.EqualTo((ushort)0x0008), "the page fault handler runs");
            Assert.That(cpu.Registers.IP, Is.EqualTo(PageFaultHandler), "the page fault handler runs");
            Assert.That(cpu.Registers.State.CR2 & 0xFFFFF000u, Is.EqualTo(Level1StackBase), "the fault is on the level-1 stack page");
            Assert.That(cpu.Registers.SS, Is.EqualTo((ushort)0x0010), "the handler runs on the level-0 stack");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FFE), Is.EqualTo(UserSs),
                "the frame holds the user's SS, not the level-1 SS the instruction had switched to");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FFC), Is.EqualTo(UserSp), "the frame holds the user's SP");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FF8), Is.EqualTo(UserCs), "the saved CS is the user's");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FF6), Is.EqualTo(UserIp), "the saved IP is the faulting instruction");
            Assert.That(ReadWord(bus, Ring0StackBase + 0x0FF4) & 0x2, Is.EqualTo(0x2), "error code: a write");
        }

        private static ushort ReadWord(TestBus bus, uint address)
        {
            return (ushort)(bus.Memory[address] | (bus.Memory[address + 1] << 8));
        }

        // GDT:
        //   0x08 level-0 code, base 0xA0000.
        //   0x10 level-0 data, base 0xB0000, limit 0xFFFF (the page fault handler's stack).
        //   0x18 level-3 code, base 0xE0000.
        //   0x20 level-3 data, base 0xF0000 (the user stack).
        //   0x28 a 386 TSS.
        //   0x30 level-1 code, base 0xA0000.
        //   0x38 level-1 data, base 0xC8000, limit 0x0FFF (the level-1 stack).
        //   0x48 a 16-bit call gate, DPL 3, to 0x30:0x5678, copying two words.
        // IDT: 0x80 a 16-bit interrupt gate, DPL 3, to 0x30:0x1234; the page fault (14) to
        // level-0 code.
        // Paging: the first 1 MB is mapped one to one (present, writable, user), except the
        // level-1 stack page at 0xC8000, which is not present.
        private static Cpu8086 MakeCpu(params byte[] code)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0xFFFF, 0x000A0000, 0x9A);
            SeedSeg(bus, GdtBase + 0x10, 0xFFFF, Ring0StackBase, 0x92);
            SeedSeg(bus, GdtBase + 0x18, 0xFFFF, UserCodeBase, 0xFA);
            SeedSeg(bus, GdtBase + 0x20, 0xFFFF, UserStackBase, 0xF2);
            SeedSeg(bus, GdtBase + 0x28, 0x0067, TssBase, 0x89);
            SeedSeg(bus, GdtBase + 0x30, 0xFFFF, 0x000A0000, 0xBA);
            SeedSeg(bus, GdtBase + 0x38, 0x0FFF, Level1StackBase, 0xB2);
            SeedGate(bus, GdtBase + 0x48, CallGateTarget, 0x0030, 0xE4, paramCount: 2);

            SeedGate(bus, IdtBase + 0x80 * 8, InterruptTarget, 0x0030, 0xE6, paramCount: 0);
            SeedGate(bus, IdtBase + 14 * 8, PageFaultHandler, 0x0008, 0x86, paramCount: 0);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            cpu.Registers.State.TrSelector = 0x0028;
            cpu.Registers.State.TrBase = TssBase;
            cpu.Registers.State.TrLimit = 0x67;
            cpu.Registers.State.TrAccess = 0x89;

            WriteTssStack(bus, level: 0, ss: 0x0010, esp: 0x1000);
            WriteTssStack(bus, level: 1, ss: Level1Ss, esp: 0x0800);

            SegmentLoader.Load(ref cpu.Registers.State, 1, UserCs);
            SegmentLoader.Load(ref cpu.Registers.State, 2, UserSs);
            cpu.Registers.State.ESP = UserSp;
            cpu.Registers.IP = UserIp;
            cpu.Registers.State.InterruptInhibit = false;
            // The two words a call gate copies, on the user stack.
            bus.Memory[UserStackBase + UserSp] = 0x11;
            bus.Memory[UserStackBase + UserSp + 2] = 0x22;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[UserCodeBase + UserIp + (uint)i] = code[i];
            }

            // Page directory entry 0 -> the page table; the page table maps 0x00000-0xFFFFF
            // one to one, present + writable + user (7), except the level-1 stack page.
            WriteDword(bus, PageDir, PageTable | 0x7u);
            for (uint page = 0; page < 0x100u; page++)
            {
                WriteDword(bus, PageTable + (page << 2), (page << 12) | 0x7u);
            }
            WriteDword(bus, PageTable + ((Level1StackBase >> 12) << 2), 0u);
            cpu.Registers.State.CR3 = PageDir;
            cpu.Registers.State.CR0 |= 0x80000000u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            return cpu;
        }

        // A 386 TSS keeps ESPn at 4 + 8n and SSn at 8 + 8n (80386 Programmer's Reference
        // Manual, Figure 7-1).
        private static void WriteTssStack(TestBus bus, int level, ushort ss, uint esp)
        {
            uint espAt = TssBase + 4u + (uint)(8 * level);
            uint ssAt = TssBase + 8u + (uint)(8 * level);
            WriteDword(bus, espAt, esp);
            bus.Memory[ssAt] = (byte)ss;
            bus.Memory[ssAt + 1] = (byte)(ss >> 8);
        }

        private static void WriteDword(TestBus bus, uint physical, uint value)
        {
            bus.Memory[physical] = (byte)value;
            bus.Memory[physical + 1] = (byte)(value >> 8);
            bus.Memory[physical + 2] = (byte)(value >> 16);
            bus.Memory[physical + 3] = (byte)(value >> 24);
        }

        private static void SeedSeg(TestBus bus, uint addr, uint limit, uint baseAddr, byte access)
        {
            bus.Memory[addr] = (byte)limit;
            bus.Memory[addr + 1] = (byte)(limit >> 8);
            bus.Memory[addr + 2] = (byte)baseAddr;
            bus.Memory[addr + 3] = (byte)(baseAddr >> 8);
            bus.Memory[addr + 4] = (byte)(baseAddr >> 16);
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)((limit >> 16) & 0x0F);
            bus.Memory[addr + 7] = (byte)(baseAddr >> 24);
        }

        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector, byte access, byte paramCount)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = paramCount;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }
    }
}
