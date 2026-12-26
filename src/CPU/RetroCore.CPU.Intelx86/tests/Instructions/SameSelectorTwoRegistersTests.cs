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
    /// Two segment registers holding the same selector VALUE with different cached descriptors:
    /// every access must use the cache of the register the instruction names.
    /// </summary>
    /// <remarks>
    /// <para>80386 Programmer's Reference Manual (1986) §5.1.4: each segment register has a
    /// visible part (the selector) and an invisible part the processor fills from the
    /// descriptor when the register is loaded; later accesses use the invisible part, and the
    /// descriptor table is not read again until the register is loaded again. So a register
    /// loaded before a descriptor-table entry was changed keeps the old base, and one loaded
    /// after it gets the new base, even though both hold the same number. The same holds in
    /// real mode on the 80386: a register loaded in protected mode keeps its cached base after
    /// CR0.PE is cleared, while one loaded in real mode gets selector × 16.</para>
    /// <para>The emulator used to find the segment by comparing the selector value against CS,
    /// DS, SS, ES, FS and GS in that order, and took the first register holding that number.
    /// With DS and ES (or DS and SS) holding the same selector it used DS's cache for an ES
    /// (or SS) access.</para>
    /// </remarks>
    [TestFixture]
    public class SameSelectorTwoRegistersTests
    {
        private const uint GdtPhysical = 0x00090000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelFlat = 0x0010;
        private const ushort SelShared = 0x0018;
        private const uint OldBase = 0x00020000u;
        private const uint NewBase = 0x00030000u;
        private const uint CodeAt = 0x00001000u;

        [Test]
        public void An_es_read_uses_the_es_cache_when_ds_holds_the_same_selector()
        {
            var (cpu, bus) = MakeProtected(0x8E, 0xD8, 0x8E, 0xC0, 0x26, 0x8A, 0x03);   // MOV DS,AX; MOV ES,AX; MOV AL,ES:[EBX]
            cpu.Registers.State.EAX = SelShared;
            cpu.Registers.State.EBX = 0x00000100u;
            bus.Memory[OldBase + 0x100u] = 0x11;
            bus.Memory[NewBase + 0x100u] = 0x22;
            cpu.ExecuteOne();                               // DS = 0018, cached base 00020000
            WriteDataDescriptor(bus, SelShared, NewBase);   // the OS moves the segment
            cpu.ExecuteOne();                               // ES = 0018, cached base 00030000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.DsBase, Is.EqualTo(OldBase), "DS keeps the base it was loaded with");
            Assert.That(cpu.Registers.State.EsBase, Is.EqualTo(NewBase), "ES has the new base");
            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x22u), "the ES access goes through ES's cache");
        }

        [Test]
        public void An_es_write_uses_the_es_cache_when_ds_holds_the_same_selector()
        {
            var (cpu, bus) = MakeProtected(0x8E, 0xD8, 0x8E, 0xC0, 0x26, 0x88, 0x03);   // MOV DS,AX; MOV ES,AX; MOV ES:[EBX],AL
            cpu.Registers.State.EAX = SelShared;
            cpu.Registers.State.EBX = 0x00000100u;
            cpu.ExecuteOne();
            WriteDataDescriptor(bus, SelShared, NewBase);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(bus.Memory[NewBase + 0x100u], Is.EqualTo((byte)SelShared), "written through ES's cache");
            Assert.That(bus.Memory[OldBase + 0x100u], Is.EqualTo((byte)0), "nothing written through DS's cache");
        }

        [Test]
        public void A_push_uses_the_ss_cache_when_ds_holds_the_same_selector()
        {
            // SS loaded first (old base), DS loaded after the entry moved (new base). DS is
            // checked before SS in the old by-value search, so the push landed in DS's segment.
            var (cpu, bus) = MakeProtected(0x8E, 0xD0, 0x8E, 0xD8, 0x53);   // MOV SS,AX; MOV DS,AX; PUSH EBX
            cpu.Registers.State.EAX = SelShared;
            cpu.Registers.State.EBX = 0xCAFEBABEu;
            cpu.ExecuteOne();                               // SS = 0018, base 00020000 (also blocks interrupts for one instruction)
            cpu.Registers.State.ESP = 0x00001000u;
            WriteDataDescriptor(bus, SelShared, NewBase);
            cpu.ExecuteOne();                               // DS = 0018, base 00030000
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00000FFCu));
            Assert.That(ReadDword(bus, OldBase + 0x0FFCu), Is.EqualTo(0xCAFEBABEu), "pushed through SS's cache");
            Assert.That(ReadDword(bus, NewBase + 0x0FFCu), Is.EqualTo(0u), "nothing pushed through DS's cache");
        }

        [Test]
        public void Real_mode_es_read_uses_selector_times_16_when_ds_kept_a_protected_mode_base()
        {
            // DS is loaded in protected mode with selector 0018 (base 00020000), then PE is
            // cleared: DS keeps that base ("unreal mode"). ES is then loaded in real mode with
            // the same number 0018, so its base is 0018 × 16 = 00000180.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            WriteDataDescriptor(bus, SelShared, OldBase);
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            SegmentLoader.Load(ref cpu.Registers.State, 1, 0x0000);   // CS = 0000 (real mode)
            cpu.Registers.State.EIP = CodeAt;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelShared);   // DS from the GDT
            cpu.Registers.State.CR0 &= ~0x1u;
            cpu.OnCr0Changed();
            Splat(bus, CodeAt, 0x8E, 0xC0, 0x26, 0x8A, 0x07, 0x8A, 0x27);   // MOV ES,AX; MOV AL,ES:[BX]; MOV AH,[BX]
            cpu.Registers.State.EAX = SelShared;
            cpu.Registers.State.EBX = 0x00000100u;
            bus.Memory[0x00000180u + 0x100u] = 0x22;
            bus.Memory[OldBase + 0x100u] = 0x11;
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EsBase, Is.EqualTo(0x00000180u), "a real-mode load gives selector x 16");
            Assert.That(cpu.Registers.State.EAX & 0xFFu, Is.EqualTo(0x22u), "the ES access uses ES's base");
            Assert.That((cpu.Registers.State.EAX >> 8) & 0xFFu, Is.EqualTo(0x11u), "the DS access still uses DS's kept base");
        }

        // An 80386 in protected mode, no paging: CS a flat 32-bit code segment, SS a flat data
        // segment with ESP = 00012000, GDT entry 0018 a 64 KB data segment at OldBase, code at
        // CodeAt.
        private static (Cpu8086 cpu, TestBus bus) MakeProtected(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            Splat(bus, GdtPhysical + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            Splat(bus, GdtPhysical + SelFlat, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            WriteDataDescriptor(bus, SelShared, OldBase);
            cpu.Registers.State.GdtrBase = GdtPhysical;
            cpu.Registers.State.GdtrLimit = 0x00FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelFlat);
            SegmentLoader.Load(ref cpu.Registers.State, 1, SelCode32);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = 0x00012000u;
            cpu.Registers.State.EIP = CodeAt;
            Splat(bus, CodeAt, code);
            return (cpu, bus);
        }

        // A present, writable, accessed data descriptor (access 93h), limit FFFF bytes, 32-bit
        // (B = 1), at the given base.
        private static void WriteDataDescriptor(TestBus bus, ushort selector, uint baseAddr)
        {
            Splat(bus, GdtPhysical + selector, 0xFF, 0xFF, (byte)baseAddr, (byte)(baseAddr >> 8), (byte)(baseAddr >> 16), 0x93, 0x40, (byte)(baseAddr >> 24));
        }

        private static void Splat(TestBus bus, uint at, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[at + (uint)i] = bytes[i];
            }
        }

        private static uint ReadDword(TestBus bus, uint at)
        {
            return (uint)(bus.Memory[at] | (bus.Memory[at + 1u] << 8) | (bus.Memory[at + 2u] << 16) | (bus.Memory[at + 3u] << 24));
        }
    }
}
