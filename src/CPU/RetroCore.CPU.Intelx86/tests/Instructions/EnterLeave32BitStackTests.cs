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
    /// ENTER and LEAVE on a 32-bit stack (80386 protected mode, SS.B = 1).
    /// </summary>
    /// <remarks>
    /// <para>The stack-address size, not the operand size, decides whether ENTER takes its
    /// frame pointer from SP or from the whole ESP and whether it subtracts the locals from
    /// SP or ESP; LEAVE likewise copies EBP into the whole ESP (80386 Programmer's Reference
    /// Manual, ENTER and LEAVE).</para>
    /// <para>Found 2026-11-03 on QNX 4.0: with ESP = 0F7C0F48 the emulator's ENTER kept
    /// only SP, left EBP = 00000F58, and the next <c>[EBP-4]</c> read landed on a page
    /// that is not mapped. Every stack in these tests sits above 64 KB, so the high half
    /// of ESP is not zero and a 16-bit frame pointer shows up.</para>
    /// </remarks>
    [TestFixture]
    public class EnterLeave32BitStackTests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelData32 = 0x0010;
        private const uint CodeAt = 0x00001000u;

        [Test]
        public void Enter_level_0_uses_the_whole_esp()
        {
            var (cpu, bus) = Make(0xC8, 0x08, 0x00, 0x00);   // ENTER 8, 0
            cpu.Registers.State.ESP = 0x00012000u;
            cpu.Registers.State.EBP = 0x00011111u;
            cpu.ExecuteOne();
            Assert.That(ReadDword(bus, 0x00011FFCu), Is.EqualTo(0x00011111u), "old EBP pushed at ESP-4");
            Assert.That(cpu.Registers.State.EBP, Is.EqualTo(0x00011FFCu), "EBP = the whole ESP after the push");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00011FF4u), "locals taken off the whole ESP");
        }

        [Test]
        public void Enter_level_2_walks_the_display_through_the_whole_ebp()
        {
            var (cpu, bus) = Make(0xC8, 0x04, 0x00, 0x02);   // ENTER 4, 2
            cpu.Registers.State.ESP = 0x00012000u;
            cpu.Registers.State.EBP = 0x00013000u;
            WriteDword(bus, 0x00012FFCu, 0xAAAA0001u);       // the outer frame's display entry
            cpu.ExecuteOne();
            // push EBP -> 11FFC; frame = 11FFC; EBP -= 4 -> 12FFC; push [12FFC] -> 11FF8;
            // push frame -> 11FF4; EBP = frame; ESP -= 4 -> 11FF0.
            Assert.That(ReadDword(bus, 0x00011FFCu), Is.EqualTo(0x00013000u), "old EBP");
            Assert.That(ReadDword(bus, 0x00011FF8u), Is.EqualTo(0xAAAA0001u), "display entry copied from [EBP-4]");
            Assert.That(ReadDword(bus, 0x00011FF4u), Is.EqualTo(0x00011FFCu), "the new frame pointer");
            Assert.That(cpu.Registers.State.EBP, Is.EqualTo(0x00011FFCu));
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00011FF0u));
        }

        [Test]
        public void Leave_copies_the_whole_ebp_into_esp()
        {
            var (cpu, bus) = Make(0xC9);                       // LEAVE
            // ESP and EBP differ in their high halves, so copying only BP into SP shows.
            cpu.Registers.State.ESP = 0x00021F00u;
            cpu.Registers.State.EBP = 0x00011FFCu;
            WriteDword(bus, 0x00011FFCu, 0x00055555u);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EBP, Is.EqualTo(0x00055555u), "EBP popped");
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00012000u), "ESP = the whole EBP + 4");
        }

        // An 80386 in protected mode, no paging: CS a flat 32-bit code segment, DS / ES / SS
        // flat 32-bit data segments (SS.B = 1, so the stack is 32-bit). Code at CodeAt.
        private static (Cpu8086 cpu, TestBus bus) Make(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 0, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return (cpu, bus);
        }

        private static void Splat(TestBus bus, uint physical, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[physical + (uint)i] = bytes[i];
            }
        }

        private static void WriteDword(TestBus bus, uint physical, uint value)
        {
            bus.Memory[physical] = (byte)value;
            bus.Memory[physical + 1] = (byte)(value >> 8);
            bus.Memory[physical + 2] = (byte)(value >> 16);
            bus.Memory[physical + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint physical)
        {
            return (uint)(bus.Memory[physical] | (bus.Memory[physical + 1] << 8)
                | (bus.Memory[physical + 2] << 16) | (bus.Memory[physical + 3] << 24));
        }
    }
}
