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
    /// A far JMP or far CALL in virtual-8086 mode loads CS the real-mode way (base = segment
    /// times 16). The segment value is not a selector: no descriptor is read, no call gate or
    /// task gate is looked for, and nothing faults.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986) section 15.1.2: in virtual-8086 mode
    /// "the segment registers are used in the same way as on an 8086", the linear address is
    /// the segment value shifted left four bits plus the offset. The far transfer checks
    /// tested only CR0.PE and treated the segment as a protected-mode selector. Windows 3.11
    /// in 386 enhanced mode ran DOS code with jmp far cs:[23E4] at 04FD:16CD; the CPU read the
    /// segment as a selector, raised a general protection fault, and Windows went back to DOS
    /// (traced 2026-11-09).</para>
    /// </remarks>
    [TestFixture]
    public class V86FarTransferTests
    {
        private const ushort CodeSeg = 0x1000;     // code at linear 10500
        private const ushort StackSeg = 0x2000;    // stack at linear 20000 + SP

        [Test]
        public void JmpFarIndirect_InV86_LoadsCsAsASegment()
        {
            // 2E FF 2E 00 06 - jmp far cs:[0600]; the pointer there is 5678:1234.
            var (cpu, bus) = MakeV86(0x2E, 0xFF, 0x2E, 0x00, 0x06);
            WritePointer(bus, 0x10600, 0x1234, 0x5678);

            cpu.ExecuteOne();

            AssertAt(cpu, 0x5678, 0x1234);
            Assert.That(cpu.Registers.State.SP, Is.EqualTo(0x0100), "a jump pushes nothing");
        }

        [Test]
        public void JmpFarDirect_InV86_LoadsCsAsASegment()
        {
            // EA 34 12 78 56 - jmp 5678:1234.
            var (cpu, _) = MakeV86(0xEA, 0x34, 0x12, 0x78, 0x56);

            cpu.ExecuteOne();

            AssertAt(cpu, 0x5678, 0x1234);
        }

        [Test]
        public void CallFarDirect_InV86_LoadsCsAsASegmentAndPushesTheReturn()
        {
            // 9A 34 12 78 56 - call 5678:1234.
            var (cpu, bus) = MakeV86(0x9A, 0x34, 0x12, 0x78, 0x56);

            cpu.ExecuteOne();

            AssertAt(cpu, 0x5678, 0x1234);
            AssertReturnPushed(cpu, bus, 0x0505);
        }

        [Test]
        public void CallFarIndirect_InV86_LoadsCsAsASegmentAndPushesTheReturn()
        {
            // 2E FF 1E 00 06 - call far cs:[0600]; the pointer there is 5678:1234.
            var (cpu, bus) = MakeV86(0x2E, 0xFF, 0x1E, 0x00, 0x06);
            WritePointer(bus, 0x10600, 0x1234, 0x5678);

            cpu.ExecuteOne();

            AssertAt(cpu, 0x5678, 0x1234);
            AssertReturnPushed(cpu, bus, 0x0505);
        }

        private static void AssertAt(Cpu8086 cpu, ushort cs, ushort ip)
        {
            Assert.That(cpu.Registers.State.Vm, Is.True, "still in virtual-8086 mode");
            Assert.That(cpu.Registers.State.CS, Is.EqualTo(cs), "CS is the segment");
            Assert.That(cpu.Registers.State.CsBase, Is.EqualTo((uint)cs << 4), "CS base is the segment times 16");
            Assert.That(cpu.Registers.IP, Is.EqualTo(ip), "IP is the offset");
        }

        // The return CS:IP below the starting SP (0100): IP at 00FC, CS at 00FE.
        private static void AssertReturnPushed(Cpu8086 cpu, TestBus bus, ushort returnIp)
        {
            Assert.That(cpu.Registers.State.SP, Is.EqualTo(0x00FC), "two words pushed");
            uint top = ((uint)StackSeg << 4) + 0x00FC;
            int ip = bus.Memory[top] | (bus.Memory[top + 1] << 8);
            int cs = bus.Memory[top + 2] | (bus.Memory[top + 3] << 8);
            Assert.That(ip, Is.EqualTo(returnIp), "the return IP");
            Assert.That(cs, Is.EqualTo(CodeSeg), "the return CS");
        }

        private static void WritePointer(TestBus bus, int addr, ushort offset, ushort segment)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)segment;
            bus.Memory[addr + 3] = (byte)(segment >> 8);
        }

        // Protected mode with VM = 1: CS = 1000, SS = 2000, SP = 0100, IP = 0500. The GDT and
        // IDT are empty, so a segment taken for a selector cannot be found.
        private static (Cpu8086 cpu, TestBus bus) MakeV86(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            cpu.Registers.State.Vm = true;
            SegmentLoader.Load(ref cpu.Registers.State, 1, CodeSeg);
            SegmentLoader.Load(ref cpu.Registers.State, 2, StackSeg);
            SegmentLoader.Load(ref cpu.Registers.State, 3, CodeSeg);
            cpu.Registers.State.ESP = 0x0100;
            cpu.Registers.State.EIP = 0x0500;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[0x10500 + i] = code[i];
            }
            return (cpu, bus);
        }
    }
}
