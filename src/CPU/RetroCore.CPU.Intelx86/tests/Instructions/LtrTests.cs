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
    /// LTR loads the task register from an available TSS descriptor in the GDT and marks that
    /// descriptor busy; any other selector faults and leaves TR as it was.
    /// </summary>
    /// <remarks>
    /// <para>i486 Programmer's Reference Manual (1992), LTR (486prm.txt lines 30929-30944):
    /// "The loaded TSS is marked busy", and the protected mode exceptions "#GP(selector) if the
    /// object named by the source selector is not a TSS or is already busy; #NP(selector) if
    /// the TSS is marked not present". "TSS descriptors only may reside in the GDT" (line 8952)
    /// and the operand "must index to a TSS descriptor in the GDT" (line 8974).</para>
    /// <para>Until 2026-11-10 LTR never set the busy bit, returned without a fault for a null
    /// selector, and loaded any present descriptor, or only the selector when the descriptor
    /// could not be read. Found comparing the core with the manual.</para>
    /// </remarks>
    [TestFixture]
    public class LtrTests
    {
        private const uint GdtBase = 0x00020000u;
        private const uint IdtBase = 0x00010000u;
        private const uint Code = 0x00005000u;
        private const ushort TssSelector = 0x18;

        // Same-privilege fault frame on the ring 0 stack (ESP 9000), 32-bit gate: error code
        // 8FF0, EIP 8FF4.
        private const uint FrameError = 0x8FF0u;
        private const uint FrameEip = 0x8FF4u;

        [Test]
        public void AvailableTss_LoadsTrAndMarksTheDescriptorBusy()
        {
            var (cpu, bus) = Make(0x89, TssSelector);   // present, 32-bit available TSS

            cpu.ExecuteOne();

            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(Code + 3u), "LTR completed");
            Assert.That(s.TrSelector, Is.EqualTo(TssSelector));
            Assert.That(s.TrBase, Is.EqualTo(0x00040000u));
            Assert.That(s.TrLimit, Is.EqualTo(0x67u));
            Assert.That(bus.Memory[GdtBase + TssSelector + 5], Is.EqualTo((byte)0x8B), "the GDT descriptor is now a busy TSS");
        }

        [Test]
        public void Available286Tss_LoadsTrAndMarksTheDescriptorBusy()
        {
            var (cpu, bus) = Make(0x81, TssSelector);   // present, 16-bit available TSS

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.TrSelector, Is.EqualTo(TssSelector));
            Assert.That(bus.Memory[GdtBase + TssSelector + 5], Is.EqualTo((byte)0x83), "the GDT descriptor is now a busy 16-bit TSS");
        }

        [Test]
        public void NullSelector_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = Make(0x89, 0x0000);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, 0x2000u, 0x0000u, "null selector");
        }

        [Test]
        public void BusyTss_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = Make(0x8B, TssSelector);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, 0x2000u, TssSelector, "busy TSS");
        }

        [Test]
        public void DataSegment_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = Make(0x89, 0x0010);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, 0x2000u, 0x0010u, "data segment");
        }

        [Test]
        public void LdtSelector_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = Make(0x89, (ushort)(TssSelector | 0x4));

            cpu.ExecuteOne();

            AssertFault(cpu, bus, 0x2000u, (uint)(TssSelector | 0x4), "selector with TI set");
        }

        [Test]
        public void SelectorPastTheGdtLimit_IsAGeneralProtectionFault()
        {
            var (cpu, bus) = Make(0x89, 0x0028);
            cpu.Registers.State.GdtrLimit = 0x1F;

            cpu.ExecuteOne();

            AssertFault(cpu, bus, 0x2000u, 0x0028u, "past the GDT limit");
        }

        [Test]
        public void TssNotPresent_IsASegmentNotPresentFault()
        {
            var (cpu, bus) = Make(0x09, TssSelector);

            cpu.ExecuteOne();

            AssertFault(cpu, bus, 0x3000u, TssSelector, "TSS not present");
            Assert.That(bus.Memory[GdtBase + TssSelector + 5], Is.EqualTo((byte)0x09), "not marked busy");
        }

        // The handler at 0008:handler was entered with the error code given, the saved EIP names
        // the LTR, and TR was not loaded.
        internal static void AssertFault(Cpu8086 cpu, TestBus bus, uint handler, uint error, string what)
        {
            ref CpuState8086 s = ref cpu.Registers.State;
            Assert.That(s.EIP, Is.EqualTo(handler), what + ": the fault handler");
            Assert.That(bus.ReadMemory32(FrameError), Is.EqualTo(error), what + ": the error code");
            Assert.That(bus.ReadMemory32(FrameEip), Is.EqualTo(Code), what + ": the saved EIP is the instruction");
            Assert.That(s.TrSelector, Is.EqualTo((ushort)0), what + ": TR not loaded");
        }

        // Protected mode at ring 0 (CS 08, SS 10, base 0), GDT[18h] = a TSS descriptor with the
        // given access byte (base 40000, limit 67), IDT[0Dh] to 0008:2000 and IDT[0Bh] to
        // 0008:3000, and 0F 00 modRm at 5000 with AX = selector: LTR AX (D8) unless another
        // group 6 form is given (LLDT AX is D0).
        internal static (Cpu8086 cpu, TestBus bus) Make(byte tssAccess, ushort selector, byte modRm = 0xD8)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            SeedDescriptor(bus, GdtBase + 0x08, 0xFFFFF, 0, 0x9A, 0xC);
            SeedDescriptor(bus, GdtBase + 0x10, 0xFFFFF, 0, 0x92, 0xC);
            SeedDescriptor(bus, GdtBase + TssSelector, 0x67, 0x00040000, tssAccess, 0x0);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.GdtrBase = GdtBase;
            s.GdtrLimit = 0xFFFF;
            s.IdtrBase = IdtBase;
            s.IdtrLimit = 0x07FF;
            s.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref s, 1, 0x08);
            SegmentLoader.Load(ref s, 2, 0x10);
            SegmentLoader.Load(ref s, 3, 0x10);
            SeedGate(bus, 0x0D, 0x2000);
            SeedGate(bus, 0x0B, 0x3000);
            s.EIP = Code;
            s.ESP = 0x9000;
            s.EAX = selector;
            bus.Memory[Code + 0] = 0x0F;
            bus.Memory[Code + 1] = 0x00;
            bus.Memory[Code + 2] = modRm;
            return (cpu, bus);
        }

        private static void SeedGate(TestBus bus, int vector, ushort offset)
        {
            uint gate = IdtBase + (uint)vector * 8u;
            bus.Memory[gate + 0] = (byte)offset;
            bus.Memory[gate + 1] = (byte)(offset >> 8);
            bus.Memory[gate + 2] = 0x08;
            bus.Memory[gate + 5] = 0x8E;
        }

        private static void SeedDescriptor(TestBus bus, uint addr, uint limit, uint baseAddr, byte access, byte flags)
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
    }
}
