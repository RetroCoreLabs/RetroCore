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
    /// Which system and gate descriptor types LAR and LSL accept.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986), LAR (page 325): every code and data
    /// descriptor is valid, and of the system and gate types 1, 2, 3, 4, 5, 6, 7, 9, B, C, E
    /// and F are valid, 0, 8, A and D invalid. "If the selector is invisible or of the wrong
    /// type, ZF is cleared."</para>
    /// <para>LSL (page 342) and Table 6-4 (§6.3.6, page 125): code and data descriptors and
    /// the system types 1, 2, 3, 9 and B (the TSSs and the LDT) are valid; no gate is. On a
    /// type LSL refuses, "ZF is cleared to 0, and the destination register is
    /// unchanged."</para>
    /// <para>Before 2026-11-08 both instructions accepted every present descriptor, so LSL
    /// returned a "limit" for a call gate and LAR set ZF for the invalid types.</para>
    /// </remarks>
    [TestFixture]
    public class LarLslDescriptorTypeTests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelFlat = 0x0010;
        private const ushort SelCallGate386 = 0x0018;
        private const ushort SelType8 = 0x0020;
        private const ushort SelTss386 = 0x0028;
        private const ushort SelType0 = 0x0030;
        private const ushort SelTaskGate = 0x0038;
        private const uint CodeAt = 0x00001000u;

        /// <summary>
        /// LAR on an 80386 call gate (type C, valid in the LAR table) sets ZF and returns the
        /// access byte.
        /// </summary>
        [Test]
        public void Lar_accepts_a_386_call_gate()
        {
            Cpu8086 cpu = Make(0x0F, 0x02, 0xC3);   // LAR EAX, EBX
            cpu.Registers.State.EBX = SelCallGate386;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.True, "type C is valid for LAR");
            Assert.That(cpu.Registers.State.EAX & 0x0000FF00u, Is.EqualTo(0x00008C00u), "access byte 8C in bits 8-15");
        }

        /// <summary>
        /// LAR on a present system descriptor of type 8 (invalid in the LAR table) clears ZF.
        /// </summary>
        [Test]
        public void Lar_refuses_type_8()
        {
            Cpu8086 cpu = Make(0x0F, 0x02, 0xC3);   // LAR EAX, EBX
            cpu.Registers.State.EBX = SelType8;
            cpu.Registers.State.ZF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.False, "type 8 is invalid for LAR");
        }

        /// <summary>
        /// LAR on a present system descriptor of type 0 (invalid in the LAR table) clears ZF.
        /// </summary>
        [Test]
        public void Lar_refuses_type_0()
        {
            Cpu8086 cpu = Make(0x0F, 0x02, 0xC3);   // LAR EAX, EBX
            cpu.Registers.State.EBX = SelType0;
            cpu.Registers.State.ZF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.False, "type 0 is invalid for LAR");
        }

        /// <summary>
        /// LSL on an 80386 call gate clears ZF and leaves the destination register unchanged:
        /// gates are never valid for LSL.
        /// </summary>
        [Test]
        public void Lsl_refuses_a_call_gate_and_leaves_the_register()
        {
            Cpu8086 cpu = Make(0x0F, 0x03, 0xC3);   // LSL EAX, EBX
            cpu.Registers.State.EBX = SelCallGate386;
            cpu.Registers.State.EAX = 0xA5A5A5A5u;
            cpu.Registers.State.ZF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.False, "a gate is invalid for LSL");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0xA5A5A5A5u), "the destination register is unchanged");
        }

        /// <summary>
        /// LSL on a task gate (type 5) clears ZF and leaves the destination register unchanged.
        /// </summary>
        [Test]
        public void Lsl_refuses_a_task_gate()
        {
            Cpu8086 cpu = Make(0x0F, 0x03, 0xC3);   // LSL EAX, EBX
            cpu.Registers.State.EBX = SelTaskGate;
            cpu.Registers.State.EAX = 0xA5A5A5A5u;
            cpu.Registers.State.ZF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.False, "a task gate is invalid for LSL");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0xA5A5A5A5u), "the destination register is unchanged");
        }

        /// <summary>
        /// LSL on type 8 clears ZF (Table 6-4: "8 (invalid) NO").
        /// </summary>
        [Test]
        public void Lsl_refuses_type_8()
        {
            Cpu8086 cpu = Make(0x0F, 0x03, 0xC3);   // LSL EAX, EBX
            cpu.Registers.State.EBX = SelType8;
            cpu.Registers.State.ZF = true;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.False, "type 8 is invalid for LSL");
        }

        /// <summary>
        /// LSL on an available 80386 TSS (type 9, valid) sets ZF and returns its limit.
        /// </summary>
        [Test]
        public void Lsl_accepts_a_386_tss()
        {
            Cpu8086 cpu = Make(0x0F, 0x03, 0xC3);   // LSL EAX, EBX
            cpu.Registers.State.EBX = SelTss386;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.ZF, Is.True, "type 9 is valid for LSL");
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x00000067u), "the TSS limit");
        }

        // An 80386 in protected mode at CPL 0, no paging, CS a flat 32-bit code segment. GDT:
        //   0018 an 80386 call gate (type C), DPL 0, present, to 0008:00002000.
        //   0020 a system descriptor of type 8, DPL 0, present.
        //   0028 an available 80386 TSS (type 9), base 000C0000, limit 0067.
        //   0030 a system descriptor of type 0, DPL 0, present.
        //   0038 a task gate (type 5), DPL 0, present, naming TSS 0028.
        private static Cpu8086 Make(params byte[] code)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelFlat, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelCallGate386, 0x00, 0x20, 0x08, 0x00, 0x00, 0x8C, 0x00, 0x00);
            Splat(bus, GdtPhysical + SelType8, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x88, 0x00, 0x00);
            Splat(bus, GdtPhysical + SelTss386, 0x67, 0x00, 0x00, 0x00, 0x0C, 0x89, 0x00, 0x00);
            Splat(bus, GdtPhysical + SelType0, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x00);
            Splat(bus, GdtPhysical + SelTaskGate, 0x00, 0x00, 0x28, 0x00, 0x00, 0x85, 0x00, 0x00);
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelFlat);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelFlat);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = 0x00012000u;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return cpu;
        }

        private static void Splat(TestBus bus, uint at, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[at + (uint)i] = bytes[i];
            }
        }
    }
}
