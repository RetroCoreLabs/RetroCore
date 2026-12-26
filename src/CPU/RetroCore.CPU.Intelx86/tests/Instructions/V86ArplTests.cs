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
    /// ARPL (opcode 63) in virtual-8086 mode is an invalid opcode: interrupt 6 goes to the
    /// ring 0 monitor, with the saved CS:IP naming the ARPL.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986), ARPL (386INTEL.PT2 lines 3103-3109):
    /// "Real Address Mode Exceptions: Interrupt 6; ARPL is not recognized in Real Address
    /// Mode" and "Virtual 8086 Mode Exceptions: Same exceptions as in Real Address
    /// Mode".</para>
    /// <para>Windows 3.x in 386 enhanced mode finds a 63h byte in the BIOS ROM and sends
    /// virtual-8086 code there to get back into its own 32-bit code through this fault. The
    /// CPU ran ARPL as an instruction instead, execution went on past the 63h byte at
    /// FE4B:1632, and Windows went back to DOS (traced 2026-11-09).</para>
    /// </remarks>
    [TestFixture]
    public class V86ArplTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint TssBase = 0x00040000u;

        [Test]
        public void Arpl_InV86_RaisesInvalidOpcodeToTheMonitor()
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            SeedSeg(bus, GdtBase + 0x08, 0x9A);   // ring 0 32-bit code
            SeedSeg(bus, GdtBase + 0x10, 0x92);   // ring 0 32-bit data / stack
            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // 32-bit TSS: ESP0 = 0800, SS0 = 10.
            s.TrBase = TssBase;
            s.TrLimit = 0x67;
            s.TrAccess = 0x8B;
            WriteDword(bus, TssBase + 4, 0x00000800);
            bus.Memory[TssBase + 8] = 0x10;

            // IDT[6]: 32-bit interrupt gate to 0008:00002000.
            uint gate = IdtBase + 6u * 8u;
            bus.Memory[gate + 0] = 0x00;
            bus.Memory[gate + 1] = 0x20;
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;

            // Virtual-8086 mode at 3000:0100, ARPL BX, AX (63 C3) there.
            s.Vm = true;
            s.Iopl = 3;
            SegmentLoader.Load(ref s, 1, 0x3000);
            SegmentLoader.Load(ref s, 2, 0x4000);
            SegmentLoader.Load(ref s, 3, 0x6000);
            s.EIP = 0x0100;
            s.ESP = 0xFFF0;
            bus.Memory[0x30100] = 0x63;
            bus.Memory[0x30101] = 0xC3;
            s.EBX = 0x1000;
            s.EAX = 0x0003;

            cpu.ExecuteOne();

            Assert.That(s.Vm, Is.False, "the fault went to the monitor");
            Assert.That(s.CS & 0xFFFC, Is.EqualTo(0x08), "monitor CS");
            Assert.That(s.EIP, Is.EqualTo(0x00002000u), "the interrupt 6 handler");
            Assert.That(s.EBX, Is.EqualTo(0x1000u), "BX not touched");
            // The monitor frame: EIP is the last dword pushed, at 0800 - 9 * 4 = 07DC;
            // CS is next to it.
            Assert.That(bus.ReadMemory32(0x07DC), Is.EqualTo(0x0100u), "the saved IP is the ARPL");
            Assert.That(bus.ReadMemory32(0x07E0) & 0xFFFF, Is.EqualTo(0x3000u), "the saved CS");
        }

        // Base 0, limit 4 GB, 32-bit.
        private static void SeedSeg(TestBus bus, uint addr, byte access)
        {
            bus.Memory[addr] = 0xFF;
            bus.Memory[addr + 1] = 0xFF;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = 0xCF;
        }

        private static void WriteDword(TestBus bus, uint addr, uint v)
        {
            bus.Memory[addr] = (byte)v;
            bus.Memory[addr + 1] = (byte)(v >> 8);
            bus.Memory[addr + 2] = (byte)(v >> 16);
            bus.Memory[addr + 3] = (byte)(v >> 24);
        }
    }
}
