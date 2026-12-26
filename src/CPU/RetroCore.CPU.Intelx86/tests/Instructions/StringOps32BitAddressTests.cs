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
    /// String instructions (MOVS, STOS, LODS, CMPS, INS, OUTS) in a flat 32-bit protected-mode
    /// segment, with ESI / EDI above 0xFFFF.
    /// </summary>
    /// <remarks>
    /// <para>With 32-bit addressing the 80386 uses ESI, EDI and ECX for every string
    /// instruction (80386 Programmer's Reference Manual, the MOVS, STOS, LODS, CMPS, SCAS,
    /// INS and OUTS pages, and REP: "ECX if the address-size attribute is 32").</para>
    /// <para>Found 2026-11-02 on SCO Xenix 386 2.3.4: its kernel copies the boot information
    /// with MOVSD to EDI = 0x11624. The emulator cut the index to 16 bits and wrote 0x1624,
    /// the kernel read 0 back as its first free page and tested memory over its own code.
    /// INS and OUTS used SI / DI / CX whatever the address size.</para>
    /// </remarks>
    [TestFixture]
    public class StringOps32BitAddressTests
    {
        private const uint GdtBase = 0x00020000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelData32 = 0x0010;
        private const uint CodeAt = 0x00001000u;

        [Test]
        public void Movsd_writes_at_the_full_edi_not_at_its_low_16_bits()
        {
            var (cpu, bus) = MakeFlat32(0xA5);   // MOVSD
            Splat(bus, 0x00030000u, 0x44, 0x33, 0x22, 0x11);
            cpu.Registers.State.ESI = 0x00030000u;
            cpu.Registers.State.EDI = 0x00011624u;
            cpu.ExecuteOne();
            Assert.That(ReadDword(bus, 0x00011624u), Is.EqualTo(0x11223344u), "dword at EDI = 0x11624");
            Assert.That(ReadDword(bus, 0x00001624u), Is.EqualTo(0u), "nothing at the 16-bit alias 0x1624");
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00030004u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00011628u));
        }

        [Test]
        public void Rep_stosb_fills_from_the_full_edi()
        {
            var (cpu, bus) = MakeFlat32(0xF3, 0xAA);   // REP STOSB
            cpu.Registers.State.EAX = 0x5Au;
            cpu.Registers.State.ECX = 3u;
            cpu.Registers.State.EDI = 0x00012345u;
            RepTestRun.RunWhole(cpu);
            Assert.That(bus.Memory[0x12345], Is.EqualTo((byte)0x5A));
            Assert.That(bus.Memory[0x12347], Is.EqualTo((byte)0x5A));
            Assert.That(bus.Memory[0x02345], Is.EqualTo((byte)0), "nothing at the 16-bit alias");
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00012348u));
        }

        [Test]
        public void Lodsd_reads_from_the_full_esi()
        {
            var (cpu, bus) = MakeFlat32(0xAD);   // LODSD
            Splat(bus, 0x00030010u, 0x78, 0x56, 0x34, 0x12);
            cpu.Registers.State.ESI = 0x00030010u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x12345678u));
        }

        [Test]
        public void Cmpsb_compares_the_bytes_at_the_full_esi_and_edi()
        {
            var (cpu, bus) = MakeFlat32(0xA6);   // CMPSB
            bus.Memory[0x30000] = 0x41;
            bus.Memory[0x40000] = 0x41;
            bus.Memory[0x00000] = 0x99;          // the 16-bit alias of both, different
            cpu.Registers.State.ESI = 0x00030000u;
            cpu.Registers.State.EDI = 0x00040000u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ZF, Is.True, "equal bytes at 0x30000 and 0x40000");
        }

        [Test]
        public void Rep_insb_stores_at_the_full_edi_and_counts_in_ecx()
        {
            var (cpu, bus) = MakeFlat32(0xF3, 0x6C);   // REP INSB
            bus.DefaultIOReadValue = 0xA7;
            cpu.Registers.State.DX = 0x01F0;
            cpu.Registers.State.EDI = 0x00050000u;
            cpu.Registers.State.ECX = 0x00010001u;     // CX alone would be 1
            RepTestRun.RunWhole(cpu);
            Assert.That(bus.Memory[0x50000], Is.EqualTo((byte)0xA7));
            Assert.That(bus.Memory[0x60000], Is.EqualTo((byte)0xA7), "the 65537th byte");
            Assert.That(cpu.Registers.State.ECX, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.EDI, Is.EqualTo(0x00060001u));
        }

        [Test]
        public void Outsb_reads_from_the_full_esi()
        {
            var (cpu, bus) = MakeFlat32(0x6E);   // OUTSB
            bus.Memory[0x30000] = 0x3C;
            bus.Memory[0x00000] = 0x99;
            cpu.Registers.State.DX = 0x0080;
            cpu.Registers.State.ESI = 0x00030000u;
            cpu.ExecuteOne();
            Assert.That(bus.LastWritePort, Is.EqualTo((ushort)0x0080));
            Assert.That(bus.LastWriteByte, Is.EqualTo((byte)0x3C));
            Assert.That(cpu.Registers.State.ESI, Is.EqualTo(0x00030001u));
        }

        // An 80386 in protected mode, CS a flat 32-bit code segment, DS / ES / SS flat 32-bit
        // data, code at linear 0x1000, all loaded through the descriptor walk.
        private static (Cpu8086 cpu, TestBus bus) MakeFlat32(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtBase + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtBase + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 0, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = 0x00008000u;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return (cpu, bus);
        }

        private static void Splat(TestBus bus, uint linear, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[linear + (uint)i] = bytes[i];
            }
        }

        private static uint ReadDword(TestBus bus, uint linear)
        {
            return (uint)(bus.Memory[linear] | (bus.Memory[linear + 1] << 8)
                | (bus.Memory[linear + 2] << 16) | (bus.Memory[linear + 3] << 24));
        }
    }
}
