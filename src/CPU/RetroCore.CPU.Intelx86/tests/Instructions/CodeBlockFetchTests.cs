//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// The 80486 fetches code in aligned 16-byte blocks: one page lookup per block, and a new
    /// block after every jump, even a jump to the next byte.
    /// </summary>
    /// <remarks>
    /// The i486 "prefetches aligned 128-bit blocks of instruction code", and "when a jump or call
    /// is executed, the processor prefetches the entire aligned block containing the destination
    /// address" (i486 PRM 1992, section 2.3). The prefetch unit "is flushed whenever the next
    /// instruction needed is not in numerical sequence with the previous instruction" (i486
    /// Hardware Reference Manual 1990, section 2.4).
    /// How the tests see a page lookup: after one instruction the test clears the code page's
    /// accessed bit in its page table entry and empties the TLB. A fetch that looks the page up
    /// again walks the tables and sets the bit; a fetch from the block already fetched does not.
    /// Code runs in a code segment based at linear 0x10000 (page 0x10), which maps to physical 0x3000.
    /// </remarks>
    [TestFixture]
    public class CodeBlockFetchTests
    {
        private const uint PageDirBase = 0x0000_1000u;
        private const uint PageTblBase = 0x0000_2000u;
        private const uint CodeFrame = 0x0000_3000u;
        private const uint CodePte = PageTblBase + 0x10 * 4;

        [Test]
        public void Next_byte_of_the_same_block_is_fetched_without_a_second_page_lookup()
        {
            // CS:0000 (linear 0x10000): NOP, NOP
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0x0000u, 0xFFFFu, 0x90, 0x90);

            cpu.ExecuteOne();
            ForgetThePageLookup(cpu, bus);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x0002u));
            Assert.That(bus.Memory[CodePte] & 0x20, Is.EqualTo(0),
                "the second NOP is in the block fetched for the first, so the page is not looked up again");
        }

        [Test]
        public void Jump_to_the_next_byte_fetches_its_block_again()
        {
            // CS:0000: NOP; CS:0001: JMP $+2 (EB 00); CS:0003: NOP
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0x0000u, 0xFFFFu, 0x90, 0xEB, 0x00, 0x90);

            cpu.ExecuteOne();
            cpu.ExecuteOne();
            ForgetThePageLookup(cpu, bus);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x0004u));
            Assert.That(bus.Memory[CodePte] & 0x20, Is.EqualTo(0x20),
                "a jump empties the prefetch unit even when it lands on the next byte, so the block is fetched again");
        }

        [Test]
        public void Byte_after_the_end_of_a_block_starts_a_new_block()
        {
            // CS:000F (linear 0x1000F, last byte of its block): NOP; CS:0010: NOP (first byte of the next block)
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0x000Fu, 0xFFFFu, 0x90, 0x90);

            cpu.ExecuteOne();
            ForgetThePageLookup(cpu, bus);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x0011u));
            Assert.That(bus.Memory[CodePte] & 0x20, Is.EqualTo(0x20),
                "linear 0x10010 is in the next aligned 16-byte block, which is fetched on its own");
        }

        [Test]
        public void Byte_past_the_code_segment_limit_faults_even_inside_a_fetched_block()
        {
            // Limit 0x0001: offsets 0 and 1 are inside, 2 is not.
            (Cpu8086 cpu, _) = MakeCpu(0x0000u, 0x0001u, 0x90, 0x90, 0x90);
            ref CpuState8086 s = ref cpu.Registers.State;

            MemoryAccess.FetchInstruction(ref s);
            s.EIP++;
            MemoryAccess.FetchInstruction(ref s);
            s.EIP++;

            Cpu8086FaultException? ex = Assert.Throws<Cpu8086FaultException>(
                () => MemoryAccess.FetchInstruction(ref cpu.Registers.State));
            Assert.That(ex!.Vector, Is.EqualTo((byte)13),
                "executing a byte past the limit is #GP (i486 PRM 1992, section 2.3: a prefetch past the end of the code segment faults when that byte is executed)");
        }

        [Test]
        public void Processor_before_the_486_looks_the_page_up_for_every_byte()
        {
            (Cpu8086 cpu, TestBus bus) = MakeCpu(0x0000u, 0xFFFFu, 0x90, 0x90, CpuLevel.Intel80386);

            cpu.ExecuteOne();
            ForgetThePageLookup(cpu, bus);
            cpu.ExecuteOne();

            Assert.That(bus.Memory[CodePte] & 0x20, Is.EqualTo(0x20),
                "the 16-byte block is the 486's prefetch; the 386 keeps its per-byte lookup");
        }

        private static void ForgetThePageLookup(Cpu8086 cpu, TestBus bus)
        {
            bus.Memory[CodePte] = (byte)(bus.Memory[CodePte] & ~0x20);
            ((ProtectedModeSegmenter)cpu.Registers.State.Translator!).Flush(FlushScope.All, 0, 0);
        }

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(uint eip, uint csLimit, byte b0, byte b1, CpuLevel level = CpuLevel.Intel80486)
        {
            return MakeCpu(eip, csLimit, new byte[] { b0, b1 }, level);
        }

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(uint eip, uint csLimit, byte b0, byte b1, byte b2)
        {
            return MakeCpu(eip, csLimit, new byte[] { b0, b1, b2 }, CpuLevel.Intel80486);
        }

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(uint eip, uint csLimit, byte b0, byte b1, byte b2, byte b3)
        {
            return MakeCpu(eip, csLimit, new byte[] { b0, b1, b2, b3 }, CpuLevel.Intel80486);
        }

        private static (Cpu8086 cpu, TestBus bus) MakeCpu(uint eip, uint csLimit, byte[] code, CpuLevel level)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            // A ring-0 16-bit code segment based at linear 0x10000.
            s.CS = 0x0008;
            s.CsBase = 0x10000u;
            s.CsLimit = csLimit;
            s.CsAccess = 0x9B;
            s.CR3 = PageDirBase;
            s.CR0 = 0x8000_0001u;
            cpu.OnCr0Changed();
            cpu.OnCr3Changed();
            s.EIP = eip;

            WriteDword(bus, PageDirBase, PageTblBase | 0x7u);
            WriteDword(bus, CodePte, CodeFrame | 0x3u);
            uint at = CodeFrame + eip;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[at + (uint)i] = code[i];
            }
            return (cpu, bus);
        }

        private static void WriteDword(TestBus bus, uint addr, uint value)
        {
            bus.Memory[addr] = (byte)value;
            bus.Memory[addr + 1] = (byte)(value >> 8);
            bus.Memory[addr + 2] = (byte)(value >> 16);
            bus.Memory[addr + 3] = (byte)(value >> 24);
        }
    }
}
