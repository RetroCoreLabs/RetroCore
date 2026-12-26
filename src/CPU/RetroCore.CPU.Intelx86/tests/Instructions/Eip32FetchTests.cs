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
    /// 32-bit-EIP Phase 1 (2026-09-06, pcat386-boot-plan §2) — the code-fetch
    /// path must use the full 32-bit EIP in a 32-bit code segment. Before this
    /// work the fetch translated the 16-bit IP, so flat 32-bit code above
    /// 64 KB (the Bochs rombios far-jumps to 0010:000F9E5F) fetched from
    /// low RAM instead and executed zeros forever. These tests lock:
    /// fetch above 64 KB, relative branches across the 64 KB line, the full
    /// 32-bit faulting EIP pushed by a 32-bit gate, the max-instruction-length
    /// guard with a start EIP above 64 KB, the #GP(0) on a fetch past
    /// CsLimit, and — unchanged — the 16-bit IP wrap at 0xFFFF in a 16-bit
    /// code segment that the 8086/286 SingleStep corpus locks.
    /// Intel SDM Vol 1 §3.6 (D flag), Vol 2A "JMP"/"Jcc" (op16 clears the
    /// upper half of EIP), Vol 3A §6.5 (faults save the faulting instruction).
    /// </summary>
    [TestFixture]
    public class Eip32FetchTests
    {
        /// <summary>GDT lives here; the bus is a flat 1 MB byte array.</summary>
        private const uint GdtBase = 0x00020000u;

        /// <summary>IDT lives here.</summary>
        private const uint IdtBase = 0x00080000u;

        /// <summary>Selector of the flat 32-bit code segment (base 0, limit 4 GB, D=1).</summary>
        private const ushort SelCode32 = 0x0008;

        /// <summary>Selector of the flat 32-bit data segment (base 0, limit 4 GB, B=1).</summary>
        private const ushort SelData32 = 0x0010;

        /// <summary>Selector of the 16-bit code segment (base 0, limit 0xFFFF, D=0).</summary>
        private const ushort SelCode16 = 0x0018;

        /// <summary>Selector of a 32-bit code segment with a byte-granular limit of 0x1FFFF (D=1).</summary>
        private const ushort SelCode32Limit128K = 0x0020;

        /// <summary>Linear address of the #GP handler (IDT vector 13 target).</summary>
        private const uint GpHandler = 0x00003000u;

        /// <summary>Linear address of the #UD handler (IDT vector 6 target).</summary>
        private const uint UdHandler = 0x00002000u;

        /// <summary>Stack top (SS:ESP) — linear 0x40000 + 0x1000.</summary>
        private const uint StackBase = 0x00040000u;

        /// <summary>
        /// Build an 80386 in protected mode with a GDT that carries a flat
        /// 32-bit code segment, a flat data segment, a 16-bit code segment
        /// and a limit-128 KB 32-bit code segment; an IDT with 32-bit
        /// interrupt gates for #UD (6) and #GP (13) into the flat code
        /// segment; and CS/SS/DS loaded through the real descriptor walk
        /// so the shadow (and therefore the EIP wrap mask) is what silicon
        /// would have.
        /// </summary>
        /// <param name="codeSelector">Selector to load into CS.</param>
        /// <param name="eip">Starting EIP.</param>
        private static (Cpu8086 cpu, TestBus bus) MakeCpu386Pm(ushort codeSelector, uint eip)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();

            // GDT[1] 0x08: flat 32-bit code — the exact descriptor the Bochs
            // rombios installs: FF FF 00 00 00 9B CF 00 (limit 0xFFFFF, G=1, D=1).
            WriteDescriptor(bus, GdtBase + SelCode32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0xCF, 0x00);
            // GDT[2] 0x10: flat 32-bit data — FF FF 00 00 00 93 CF 00.
            WriteDescriptor(bus, GdtBase + SelData32, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x93, 0xCF, 0x00);
            // GDT[3] 0x18: 16-bit code, base 0, limit 0xFFFF, D=0.
            WriteDescriptor(bus, GdtBase + SelCode16, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0x00, 0x00);
            // GDT[4] 0x20: 32-bit code, base 0, byte-granular limit 0x1FFFF, D=1.
            WriteDescriptor(bus, GdtBase + SelCode32Limit128K, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x9B, 0x41, 0x00);

            // IDT: 32-bit interrupt gates (type 0xE, access 0x8E) for #UD and #GP.
            WriteGate32(bus, IdtBase + 6 * 8, UdHandler, SelCode32, 0x8E);
            WriteGate32(bus, IdtBase + 13 * 8, GpHandler, SelCode32, 0x8E);

            cpu.Registers.State.GdtrBase = GdtBase;
            cpu.Registers.State.GdtrLimit = 0xFFFF;
            cpu.Registers.State.IdtrBase = IdtBase;
            cpu.Registers.State.IdtrLimit = 0x07FF;
            cpu.Registers.State.CR0 |= 0x1u;
            cpu.OnCr0Changed();

            // Load the segments through the descriptor walk so the shadow
            // (base / limit / access incl. the D bit) is real.
            SegmentLoader.Load(ref cpu.Registers.State, 2, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 3, SelData32);
            SegmentLoader.Load(ref cpu.Registers.State, 1, codeSelector);
            cpu.Registers.State.InterruptInhibit = false;
            cpu.Registers.State.ESP = StackBase + 0x1000u;
            cpu.Registers.State.EIP = eip;
            return (cpu, bus);
        }

        /// <summary>Write one 8-byte descriptor at <paramref name="addr"/>.</summary>
        private static void WriteDescriptor(TestBus bus, uint addr,
            byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7)
        {
            bus.Memory[addr + 0] = b0; bus.Memory[addr + 1] = b1;
            bus.Memory[addr + 2] = b2; bus.Memory[addr + 3] = b3;
            bus.Memory[addr + 4] = b4; bus.Memory[addr + 5] = b5;
            bus.Memory[addr + 6] = b6; bus.Memory[addr + 7] = b7;
        }

        /// <summary>Write a 32-bit gate descriptor (offset split low/high, selector, access byte).</summary>
        private static void WriteGate32(TestBus bus, uint addr, uint offset, ushort selector, byte access)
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

        /// <summary>Copy <paramref name="bytes"/> into the bus at <paramref name="linear"/>.</summary>
        private static void Splat(TestBus bus, uint linear, params byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[linear + (uint)i] = bytes[i];
            }
        }

        /// <summary>Read a little-endian dword from the bus.</summary>
        private static uint ReadDword(TestBus bus, uint linear)
        {
            return (uint)(bus.Memory[linear] | (bus.Memory[linear + 1] << 8)
                | (bus.Memory[linear + 2] << 16) | (bus.Memory[linear + 3] << 24));
        }

        [Test]
        public void Flat32Cs_FetchesAtFullEip_AboveSixtyFourK()
        {
            // The rombios case: CS=0008 flat, EIP=0x000F9E5F, `mov eax,18h`.
            var (cpu, bus) = MakeCpu386Pm(SelCode32, 0x000F9E5Fu);
            Splat(bus, 0x000F9E5Fu, 0xB8, 0x18, 0x00, 0x00, 0x00);
            // Poison the 16-bit alias address so a truncated fetch is visible.
            Splat(bus, 0x00009E5Fu, 0x00, 0x00, 0x00, 0x00, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x18u), "mov eax,18h must execute from linear 0xF9E5F");
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x000F9E64u), "EIP advances by the 5-byte instruction, high half kept");
        }

        [Test]
        public void Flat32Cs_LinearPc_IsFullEip()
        {
            var (cpu, _) = MakeCpu386Pm(SelCode32, 0x000F9E5Fu);
            Assert.That(cpu.LinearPC, Is.EqualTo(0x000F9E5Fu), "LinearPC must translate the full 32-bit EIP");
        }

        [Test]
        public void Rel32Jmp_In32BitCs_CrossesSixtyFourKBoundary()
        {
            // E9 rel32 at 0xFFF0: next EIP = 0xFFF5, rel = 0x1B → 0x10010.
            var (cpu, bus) = MakeCpu386Pm(SelCode32, 0x0000FFF0u);
            Splat(bus, 0x0000FFF0u, 0xE9, 0x1B, 0x00, 0x00, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x00010010u), "rel32 JMP in a 32-bit CS must land past the 64 KB line");
        }

        [Test]
        public void Rel8Jmp_In32BitCs_CrossesSixtyFourKBoundary()
        {
            // EB rel8 at 0xFFFE: next EIP = 0x10000, rel = +0x10 → 0x10010.
            var (cpu, bus) = MakeCpu386Pm(SelCode32, 0x0000FFFEu);
            Splat(bus, 0x0000FFFEu, 0xEB, 0x10);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x00010010u), "rel8 JMP under a 32-bit operand size uses the full EIP");
        }

        [Test]
        public void Rel16Jmp_In16BitCs_StillWrapsAtFfff()
        {
            // Same E9 in a 16-bit CS is rel16 (3 bytes): next IP = 0xFFF3,
            // rel = 0x1B → 0x1000E, wraps to 0x000E (Intel SDM "JMP", op16:
            // EIP AND 0000FFFFh). This is the 8086/286 behaviour.
            var (cpu, bus) = MakeCpu386Pm(SelCode16, 0x0000FFF0u);
            Splat(bus, 0x0000FFF0u, 0xE9, 0x1B, 0x00);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x0000000Eu), "rel16 JMP in a 16-bit CS wraps IP at 0xFFFF");
        }

        [Test]
        public void Ud2_In32BitCs_PushesFull32BitEip_ThroughGate32()
        {
            // 0F 0B (UD2) at EIP 0x00012345 → #UD via the 32-bit interrupt gate.
            var (cpu, bus) = MakeCpu386Pm(SelCode32, 0x00012345u);
            Splat(bus, 0x00012345u, 0x0F, 0x0B);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(UdHandler), "#UD must vector through IDT[6]");
            Assert.That(cpu.Registers.CS, Is.EqualTo(SelCode32));
            // 32-bit gate frame (high to low): EFLAGS, CS, EIP — EIP is the lowest dword.
            uint esp = cpu.Registers.State.ESP;
            uint pushedEip = ReadDword(bus, esp);
            Assert.That(pushedEip, Is.EqualTo(0x00012345u), "the pushed return EIP must be the full 32-bit faulting address");
        }

        [Test]
        public void GuardInstructionLength_In32BitCs_StartAboveSixtyFourK_RaisesGp()
        {
            // 16 x 0x66 prefixes then `mov eax,imm32` at EIP 0x00012345: the
            // 386's 15-byte limit is exceeded on the 16th byte → #GP(0). The
            // length is measured as (EIP - InstructionStartEip) in 32 bits;
            // a 16-bit measurement would still be correct here, so the real
            // check is that the fault rewinds to the full start EIP.
            var (cpu, bus) = MakeCpu386Pm(SelCode32, 0x00012345u);
            byte[] code = new byte[16 + 5];
            for (int i = 0; i < 16; i++) code[i] = 0x66;
            code[16] = 0xB8; code[17] = 0x18; code[18] = 0; code[19] = 0; code[20] = 0;
            Splat(bus, 0x00012345u, code);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(GpHandler), "#GP must vector through IDT[13]");
            uint esp = cpu.Registers.State.ESP;
            uint errorCode = ReadDword(bus, esp);
            uint pushedEip = ReadDword(bus, esp + 4);
            Assert.That(errorCode, Is.EqualTo(0u), "#GP(0) error code");
            Assert.That(pushedEip, Is.EqualTo(0x00012345u), "the pushed return EIP must be the full 32-bit instruction start");
        }

        [Test]
        public void FourteenPrefixes_In32BitCs_StartAboveSixtyFourK_NoFalseGp()
        {
            // Control for the guard: 14 prefixes + 1 opcode byte + imm32 =
            // 19 bytes is over the limit, so use 10 prefixes + 5 = 15 bytes,
            // which is exactly at the 386 limit and must NOT fault, even with
            // the start EIP above 64 KB (no false wrap in the subtraction).
            // The padding is the DS: prefix (3E), which has no effect on the
            // operand size. Ten 66 prefixes would NOT give back a 32-bit
            // operand: the 80386 manual's Table 17-1 "Effective Size
            // Attributes" lists only whether the prefix is present, so any
            // number of 66 in a 32-bit segment means a 16-bit operand and a
            // 2-byte immediate (see RepeatedSizePrefixTests).
            var (cpu, bus) = MakeCpu386Pm(SelCode32, 0x00012345u);
            byte[] code = new byte[10 + 5];
            for (int i = 0; i < 10; i++) code[i] = 0x3E;
            code[10] = 0xB8; code[11] = 0x18; code[12] = 0; code[13] = 0; code[14] = 0;
            Splat(bus, 0x00012345u, code);

            cpu.ExecuteOne();

            // No size prefix in a 32-bit code segment, so this is `mov eax,18h`.
            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x00012345u + 15u), "15-byte instruction executes without #GP");
            Assert.That(cpu.Registers.EAX, Is.EqualTo(0x18u));
        }

        [Test]
        public void Fetch_PastCsLimit_In32BitCs_RaisesGp0()
        {
            // CS limit is 0x1FFFF (byte granular); EIP 0x20000 is one past it.
            var (cpu, bus) = MakeCpu386Pm(SelCode32Limit128K, 0x00020000u);
            Splat(bus, 0x00020000u, 0x90);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(GpHandler), "a fetch past CsLimit must raise #GP");
            uint esp = cpu.Registers.State.ESP;
            uint errorCode = ReadDword(bus, esp);
            uint pushedEip = ReadDword(bus, esp + 4);
            Assert.That(errorCode, Is.EqualTo(0u), "#GP(0)");
            Assert.That(pushedEip, Is.EqualTo(0x00020000u), "the faulting EIP is pushed unchanged");
        }

        [Test]
        public void Fetch_AtCsLimit_In32BitCs_Executes()
        {
            // Positive control: EIP 0x1FFFF is the last valid byte.
            var (cpu, bus) = MakeCpu386Pm(SelCode32Limit128K, 0x0001FFFFu);
            Splat(bus, 0x0001FFFFu, 0x90);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x00020000u), "NOP at the limit executes");
        }

        [Test]
        public void RealMode16BitCs_IpWrapsToZero_AfterInstructionAtFffe()
        {
            // The locked 8086/286 behaviour: CS=1000, IP=FFFE, 2-byte `mov al,1`
            // at linear 0x1FFFE; IP wraps to 0x0000 and the next fetch is at
            // linear 0x10000 (`mov ah,2`).
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.State.EIP = 0x0000FFFEu;
            Splat(bus, 0x0001FFFEu, 0xB0, 0x01);
            Splat(bus, 0x00010000u, 0xB4, 0x02);

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00000000u), "IP wraps at 0xFFFF in a 16-bit code segment");
            Assert.That(cpu.Registers.State.AX & 0xFF, Is.EqualTo(0x01));

            cpu.ExecuteOne();
            Assert.That(cpu.Registers.State.EIP, Is.EqualTo(0x00000002u));
            Assert.That(cpu.Registers.State.AX >> 8, Is.EqualTo(0x02), "next fetch came from CS:0000");
        }

        [Test]
        public void Rel8Jmp_In16BitCs_WrapsAtFfff()
        {
            // 16-bit protected-mode CS: EB at 0xFFFE, next IP = 0x0000 (wrapped
            // by the fetch), rel = +0x10 → 0x0010, no 64 KB crossing.
            var (cpu, bus) = MakeCpu386Pm(SelCode16, 0x0000FFFEu);
            Splat(bus, 0x0000FFFEu, 0xEB, 0x10);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.EIP, Is.EqualTo(0x00000010u), "16-bit CS: fetch and rel8 both wrap at 0xFFFF");
        }
    }
}
