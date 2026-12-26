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
    /// LGDT, LIDT, SGDT, SIDT, BOUND and INVLPG with a memory operand above 0xFFFF in a flat
    /// 32-bit protected-mode segment: the operand is at the full 32-bit offset. Also POP r/m
    /// with an ESP-based address, which Slackware 3.3 reached next.
    /// </summary>
    /// <remarks>
    /// <para>With 32-bit addressing the effective address is 32 bits wide (80386 Programmer's
    /// Reference Manual, chapter 17, the 32-bit addressing forms of the ModR/M byte); nothing
    /// in the LGDT/LIDT, SGDT/SIDT, BOUND or INVLPG pages narrows it.</para>
    /// <para>Found 2026-11-06 on Slackware 3.3 (Linux 2.0.30): its head.S runs
    /// <c>lgdt 0x106862</c> (bytes 0F 01 15 62 68 10 00) right after turning paging on. The
    /// emulator read the six bytes at offset 0x6862 instead, loaded a GDTR of E9B5A13C/D4C6 in
    /// place of C0106870/203F, and the far jump that follows shut the CPU down. The same
    /// 16-bit cut was in SGDT/SIDT, BOUND and INVLPG.</para>
    /// </remarks>
    [TestFixture]
    public class SystemOperands32BitAddressTests
    {
        private const uint GdtBase = 0x00020000u;
        private const ushort SelCode32 = 0x0008;
        private const ushort SelData32 = 0x0010;
        private const uint CodeAt = 0x00001000u;

        [Test]
        public void Lgdt_reads_the_operand_at_the_full_32_bit_address()
        {
            // lgdt 0x106862 - the Slackware 3.3 kernel's own instruction.
            var (cpu, bus) = MakeFlat32(0x0F, 0x01, 0x15, 0x62, 0x68, 0x10, 0x00);
            Splat(bus, 0x00106862u, 0x3F, 0x20, 0x70, 0x68, 0x10, 0xC0);
            Splat(bus, 0x00006862u, 0xC6, 0xD4, 0x3C, 0xA1, 0xB5, 0xE9);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.GdtrLimit, Is.EqualTo((ushort)0x203F), "GDTR limit");
            Assert.That(cpu.Registers.State.GdtrBase, Is.EqualTo(0xC0106870u), "GDTR base");
        }

        [Test]
        public void Lidt_reads_the_operand_at_the_full_32_bit_address()
        {
            // lidt 0x106052 - the next instruction of the same kernel.
            var (cpu, bus) = MakeFlat32(0x0F, 0x01, 0x1D, 0x52, 0x60, 0x10, 0x00);
            Splat(bus, 0x00106052u, 0xFF, 0x07, 0x60, 0x60, 0x10, 0xC0);
            Splat(bus, 0x00006052u, 0x8C, 0xC9, 0x08, 0x52, 0x40, 0xC2);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.IdtrLimit, Is.EqualTo((ushort)0x07FF), "IDTR limit");
            Assert.That(cpu.Registers.State.IdtrBase, Is.EqualTo(0xC0106060u), "IDTR base");
        }

        [Test]
        public void Sgdt_and_Sidt_write_at_the_full_32_bit_address()
        {
            // sgdt [0x30000]; sidt [0x30010]
            var (cpu, bus) = MakeFlat32(0x0F, 0x01, 0x05, 0x00, 0x00, 0x03, 0x00, 0x0F, 0x01, 0x0D, 0x10, 0x00, 0x03, 0x00);
            cpu.Registers.State.IdtrBase = 0xC0106060u;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            AssertBytes(bus, 0x00030000u, 0xFF, 0x00, 0x00, 0x00, 0x02, 0x00);
            AssertBytes(bus, 0x00030010u, 0xFF, 0x07, 0x60, 0x60, 0x10, 0xC0);
            AssertBytes(bus, 0x00000000u, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            AssertBytes(bus, 0x00000010u, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
        }

        [Test]
        public void Bound_reads_the_bounds_at_the_full_32_bit_address()
        {
            // bound eax, [0x30000] with bounds 0..10 there, and 0..0 at the 16-bit alias 0x0000.
            // EAX = 5 is inside the real bounds: no #BR, so the instruction completes.
            var (cpu, bus) = MakeFlat32(0x62, 0x05, 0x00, 0x00, 0x03, 0x00);
            Splat(bus, 0x00030000u, 0x00, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x00, 0x00);
            cpu.Registers.State.EAX = 5u;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(CodeAt + 6u), "BOUND completed without raising #BR");
        }

        [Test]
        public void Invlpg_drops_the_page_at_the_full_32_bit_address()
        {
            // Paging on, the first 1 MB identity mapped. The CPU caches ONE page translation
            // (ProtectedModeSegmenter), so the code runs from the same page as the data: page
            // 0x12, code at 0x12100, data at 0x12000. mov eax,[0x12000] leaves page 0x12 cached;
            // the page table entry is then pointed at frame 0x40000 (which holds the same code
            // at 0x40100), invlpg [0x12000] must drop the cached page, and the second mov must
            // read the new frame. Cutting the address to 16 bits dropped page 0x2 instead and
            // the second mov read the old frame.
            byte[] code =
            {
                0xA1, 0x00, 0x20, 0x01, 0x00,
                0x0F, 0x01, 0x3D, 0x00, 0x20, 0x01, 0x00,
                0xA1, 0x00, 0x20, 0x01, 0x00,
            };
            // On a 486: the 386 has no INVLPG ("This instruction is not supported on Intel386
            // processors", i486 PRM 1992, INVLPG, 486prm.txt lines 29271-29300). Until
            // 2026-11-10 this test ran it on a 386.
            var (cpu, bus) = MakeFlat32(CpuLevel.Intel80486, 0x90);
            Splat(bus, 0x00012100u, code);
            Splat(bus, 0x00040100u, code);
            cpu.Registers.State.EIP = 0x00012100u;
            const uint pageDir = 0x00080000u;
            const uint pageTable = 0x00081000u;
            WriteDword(bus, pageDir, pageTable | 0x7u);
            for (uint page = 0; page < 0x100; page++)
            {
                WriteDword(bus, pageTable + page * 4u, (page << 12) | 0x7u);
            }
            WriteDword(bus, 0x00012000u, 0x11111111u);
            WriteDword(bus, 0x00040000u, 0x22222222u);
            cpu.Registers.State.CR3 = pageDir;
            cpu.OnCr3Changed();
            cpu.Registers.State.CR0 |= 0x80000000u;
            cpu.OnCr0Changed();

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x11111111u), "first read, old frame");
            WriteDword(bus, pageTable + 0x12u * 4u, 0x00040000u | 0x7u);
            cpu.ExecuteOne();
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x22222222u), "after INVLPG the new page table entry is used");
        }

        [Test]
        public void Pop_dword_with_an_esp_based_address_stores_after_the_increment()
        {
            // pop dword [esp+0x10] (8F 44 24 10), the instruction Linux 2.0.30's printk runs.
            // Intel SDM Vol. 2, POP: with ESP as the base the address is computed after ESP is
            // incremented, so the value goes to 0x8004 + 0x10 = 0x8014, not 0x8010.
            var (cpu, bus) = MakeFlat32(0x8F, 0x44, 0x24, 0x10);
            WriteDword(bus, 0x00008000u, 0xAABBCCDDu);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00008004u), "ESP after the pop");
            AssertBytes(bus, 0x00008014u, 0xDD, 0xCC, 0xBB, 0xAA);
            AssertBytes(bus, 0x00008010u, 0x00, 0x00, 0x00, 0x00);
        }

        [Test]
        public void Pop_word_with_an_esp_based_address_stores_after_the_increment()
        {
            // pop word [esp+0x10] (66 8F 44 24 10): ESP moves by 2, the word goes to 0x8012.
            var (cpu, bus) = MakeFlat32(0x66, 0x8F, 0x44, 0x24, 0x10);
            WriteDword(bus, 0x00008000u, 0x0000BEEFu);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.ESP, Is.EqualTo(0x00008002u), "ESP after the pop");
            AssertBytes(bus, 0x00008012u, 0xEF, 0xBE);
            AssertBytes(bus, 0x00008010u, 0x00, 0x00);
        }

        // An 80386 with 2 MB of memory (the Slackware operands sit above 1 MB) in protected
        // mode, CS a flat 32-bit code segment, DS / ES / SS flat 32-bit
        // data, code at linear 0x1000, all loaded through the descriptor walk (as in
        // StringOps32BitAddressTests).
        private static (Cpu8086 cpu, TestBus bus) MakeFlat32(params byte[] code)
        {
            return MakeFlat32(CpuLevel.Intel80386, code);
        }

        // The same with another CPU level.
        private static (Cpu8086 cpu, TestBus bus) MakeFlat32(CpuLevel level, params byte[] code)
        {
            var bus = new TestBus(0x200000);
            var cpu = new Cpu8086(bus, level);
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

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }

        private static void AssertBytes(TestBus bus, uint linear, params byte[] expected)
        {
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(bus.Memory[linear + (uint)i], Is.EqualTo(expected[i]), "byte at " + (linear + (uint)i).ToString("X8"));
            }
        }
    }
}
