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
    /// Where an interrupt from ring 3 finds its ring-0 stack in the TSS, for each TSS type,
    /// and what it pushes there.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual, Figure 7-1 (386 TSS: ESP0 at +04, SS0 at
    /// +08) and Figure 7-2 / the 80286 manual (286 TSS: SP0 at +02, SS0 at +04). The layout
    /// follows the TSS type in TR, not the size of the gate. The INT page: a 32-bit gate
    /// pushes the old SS and the whole old ESP as dwords. A stack entry past the TSS limit
    /// is #TS with the TSS selector as the error code.</para>
    /// <para>Found 2026-11-02 on SCO Xenix 386 2.3.4: the CPU always read the 286 offsets,
    /// so on Xenix's 386 TSS the first system call from user mode took SS0 = 0x0800 (the low
    /// word of ESP0) and raised #SS.</para>
    /// </remarks>
    [TestFixture]
    public class TssStackLayoutTests
    {
        private const uint GdtBase = 0x00010000u;
        private const uint IdtBase = 0x00011000u;
        private const uint TssBase = 0x00012000u;
        private const ushort SelCode0 = 0x0008;
        private const ushort SelData0 = 0x0010;
        private const ushort SelCode3 = 0x0018;
        private const ushort SelData3 = 0x0020;
        private const ushort SelTss = 0x0028;
        private const byte UserVector = 0x80;

        [Test]
        public void Int_from_ring3_with_a_386_tss_reads_esp0_at_4_and_ss0_at_8()
        {
            var (cpu, bus) = Make(CpuLevel.Intel80386, tss32: true, gate32: true, tssLimit: 0x67);
            WriteDword(bus, TssBase + 4, 0x00003000u);   // ESP0
            WriteWord(bus, TssBase + 8, SelData0);         // SS0
            // A 286-layout decoy: SP0 = 0x0BAD at +2, and +4 is the low word of ESP0 anyway.
            WriteWord(bus, TssBase + 2, 0x0BAD);
            cpu.Registers.State.ESP = 0x00000F00u;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(ref cpu.Registers.State, UserVector);

            Assert.That(cpu.Registers.State.SS, Is.EqualTo(SelData0), "SS0 from +08");
            // 32-bit gate from ring 3: SS, ESP, EFLAGS, CS, EIP as dwords = 20 bytes.
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00003000u - 20u), "ESP0 from +04, minus the five dwords");
            Assert.That(cpu.Registers.State.FaultDepth, Is.EqualTo(0), "no fault");
        }

        [Test]
        public void Int_from_ring3_with_a_286_tss_reads_sp0_at_2_and_ss0_at_4()
        {
            var (cpu, bus) = Make(CpuLevel.Intel80286, tss32: false, gate32: false, tssLimit: 0x2B);
            WriteWord(bus, TssBase + 2, 0x3000);           // SP0
            WriteWord(bus, TssBase + 4, SelData0);         // SS0
            cpu.Registers.State.SP = 0x0F00;

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(ref cpu.Registers.State, UserVector);

            Assert.That(cpu.Registers.State.SS, Is.EqualTo(SelData0), "SS0 from +04");
            // 16-bit gate from ring 3: SS, SP, FLAGS, CS, IP as words = 10 bytes.
            Assert.That(cpu.Registers.State.SP, Is.EqualTo((ushort)(0x3000 - 10)), "SP0 from +02, minus the five words");
            Assert.That(cpu.Registers.State.FaultDepth, Is.EqualTo(0), "no fault");
        }

        [Test]
        public void Int_through_a_32_bit_gate_pushes_the_whole_old_esp()
        {
            var (cpu, bus) = Make(CpuLevel.Intel80386, tss32: true, gate32: true, tssLimit: 0x67);
            WriteDword(bus, TssBase + 4, 0x00003000u);
            WriteWord(bus, TssBase + 8, SelData0);
            cpu.Registers.State.ESP = 0x00012344u;         // high half set: the user stack is above 64 KB

            RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(ref cpu.Registers.State, UserVector);

            // Ring-0 data base 0x00040000. Old SS at ESP0-4, old ESP at ESP0-8.
            uint frame = 0x00040000u + 0x00003000u;
            Assert.That(ReadDword(bus, frame - 4u) & 0xFFFFu, Is.EqualTo((uint)(SelData3 | 3)), "old SS");
            Assert.That(ReadDword(bus, frame - 8u), Is.EqualTo(0x00012344u), "old ESP, all 32 bits");
        }

        [Test]
        public void Ring0_stack_past_the_tss_limit_raises_ts_with_the_tss_selector()
        {
            // A 386 TSS cut short to 8 bytes: SS0 at +08..+09 lies past the limit.
            var (cpu, bus) = Make(CpuLevel.Intel80386, tss32: true, gate32: true, tssLimit: 0x07);
            WriteDword(bus, TssBase + 4, 0x00003000u);
            cpu.Registers.State.ESP = 0x00000F00u;
            // A #TS gate (vector 10) to ring-0 code, offset 0x0A0A.
            SeedGate(bus, IdtBase + 10 * 8, 0x00000A0Au, SelCode0, 0x8E);

            uint esp3 = cpu.Registers.State.ESP;
            try
            {
                RetroCore.CPU.Intelx86.Instructions.Instructions.RaiseSoftwareInterrupt(ref cpu.Registers.State, UserVector);
                Assert.Fail("the #TS must abandon the INT");
            }
            catch (Cpu8086FaultException fault)
            {
                Assert.That(fault.Vector, Is.EqualTo((byte)10), "#TS");
                Assert.That(fault.ErrorCode, Is.EqualTo((ushort)SelTss), "error code = the TSS selector");
            }
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(esp3), "nothing pushed");
        }

        // A CPU in protected mode at CPL 3 with a TSS in TR. GDT: ring-0 code at 0x30000,
        // ring-0 data at 0x40000, ring-3 code at 0x50000, ring-3 data at 0x60000, the TSS.
        // IDT vector 0x80: a DPL-3 interrupt gate (32-bit or 16-bit) to ring-0 code.
        private static (Cpu8086 cpu, TestBus bus) Make(CpuLevel level, bool tss32, bool gate32, uint tssLimit)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            byte tssType = tss32 ? (byte)0x89 : (byte)0x81;   // available 386 / 286 TSS
            SeedSeg(bus, GdtBase + SelCode0, 0xFFFF, 0x00030000u, 0x9A);
            SeedSeg(bus, GdtBase + SelData0, 0xFFFF, 0x00040000u, 0x92);
            SeedSeg(bus, GdtBase + SelCode3, 0xFFFF, 0x00050000u, 0xFA);
            SeedSeg(bus, GdtBase + SelData3, 0xFFFF, 0x00060000u, 0xF2);
            SeedSeg(bus, GdtBase + SelTss, tssLimit, TssBase, tssType);
            SeedGate(bus, IdtBase + UserVector * 8u, 0x00000100u, SelCode0, gate32 ? (byte)0xEE : (byte)0xE6);

            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0x00FF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            s.TrSelector = SelTss;
            s.TrBase = TssBase;
            s.TrLimit = tssLimit;
            s.TrAccess = tssType;
            SegmentLoader.Load(ref s, 1, (ushort)(SelCode3 | 3));
            SegmentLoader.Load(ref s, 2, (ushort)(SelData3 | 3));
            s.InterruptInhibit = false;
            s.EIP = 0x0010;
            return (cpu, bus);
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

        private static void SeedGate(TestBus bus, uint addr, uint offset, ushort selector, byte access)
        {
            bus.Memory[addr] = (byte)offset;
            bus.Memory[addr + 1] = (byte)(offset >> 8);
            bus.Memory[addr + 2] = (byte)selector;
            bus.Memory[addr + 3] = (byte)(selector >> 8);
            bus.Memory[addr + 4] = 0;
            bus.Memory[addr + 5] = access;
            bus.Memory[addr + 6] = (byte)(offset >> 16);
            bus.Memory[addr + 7] = (byte)(offset >> 24);
        }

        private static void WriteWord(TestBus bus, uint addr, ushort value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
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
            return (uint)(bus.Memory[addr] | (bus.Memory[addr + 1] << 8)
                | (bus.Memory[addr + 2] << 16) | (bus.Memory[addr + 3] << 24));
        }
    }
}
