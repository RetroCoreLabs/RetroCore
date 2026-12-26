//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Intelx86.Disassembler;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Disassembler
{
    /// <summary>
    /// The disassembler on 32-bit code, and on the 80186 opcodes the 16-bit decoder did not
    /// know. Found 2026-11-22 on the COHERENT 4.0.1 kernel (pcat486-cs4031, CS = 0018, a 32-bit
    /// code segment): C1, C8 and C9 showed as "db 0xC1" / "db 0xC8" / "db 0xC9", and every
    /// 32-bit ModR/M operand showed in its 16-bit form ("ds:[di]" for [edi]).
    /// </summary>
    /// <remarks>
    /// Encodings and meanings from the i486 Programmer's Reference Manual (1990): C1 /n ib
    /// (shift / rotate r/m by imm8), C8 iw ib (ENTER), C9 (LEAVE), Table 17-3 (32-bit ModR/M)
    /// and Table 17-4 (SIB), and the 80386 Programmer's Reference Manual (1986) Table 17-1
    /// (the D bit and the 66 / 67 prefixes). The text is this disassembler's own syntax:
    /// lowercase, 0x-hex, segment written in front of every memory operand.
    /// </remarks>
    [TestFixture]
    public class Cpu8086Disassembler32BitTests
    {
        private const uint Base = 0x10000u;

        /// <summary>A 486 in protected mode, paging off, with a flat 32-bit code segment (base 0, D bit set), <paramref name="bytes"/> at <see cref="Base"/>.</summary>
        private static Intel8086Disassembler Make32(params byte[] bytes)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            s.CR0 = 0x0000_0001u;
            cpu.OnCr0Changed();
            s.Pmode = true;
            s.CS = 0x0018;
            s.CsBase = 0;
            s.CsLimit = 0xFFFF_FFFFu;
            s.CsAccess = 0x0C9B;   // access byte 9B (present, code, readable); high byte = the G and D flags (bits 11 and 10)
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[Base + i] = bytes[i];
            }
            return cpu.Disassembler;
        }

        /// <summary>A CPU of <paramref name="level"/> in real mode, <paramref name="bytes"/> at <see cref="Base"/>.</summary>
        private static Intel8086Disassembler Make16(CpuLevel level, params byte[] bytes)
        {
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, level);
            cpu.Reset();
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[Base + i] = bytes[i];
            }
            return cpu.Disassembler;
        }

        /// <summary>Instruction start addresses of a range disassembly, ascending.</summary>
        private static List<uint> Starts(Intel8086Disassembler d, uint length)
        {
            List<uint> keys = new List<uint>(d.Disassemble(Base, Base + length).Keys);
            keys.Sort();
            return keys;
        }

        // ── 80186 opcodes ────────────────────────────────────────────────

        [Test]
        public void C1_ShlRegByImm8_32Bit()
        {
            // C1 E0 04: C1 /4 ib, ModR/M E0 = mod 11 reg 100 (SHL) rm 000 (EAX).
            Assert.That(Make32(0xC1, 0xE0, 0x04).DisassembleSingleInstruction(Base), Is.EqualTo("shl eax, 0x04"));
        }

        [Test]
        public void C1_ShrMemoryThroughSib_32Bit()
        {
            // C1 6C 24 08 03: C1 /5 ib, ModR/M 6C = mod 01 reg 101 (SHR) rm 100 (SIB),
            // SIB 24 = no index, base ESP, disp8 08, count 03. ESP base -> SS.
            Assert.That(Make32(0xC1, 0x6C, 0x24, 0x08, 0x03).DisassembleSingleInstruction(Base),
                Is.EqualTo("shr dword ptr ss:[esp+0x08], 0x03"));
        }

        [Test]
        public void C0_RolByteByImm8()
        {
            // C0 C1 07: C0 /0 ib, ROL CL, 7.
            Assert.That(Make32(0xC0, 0xC1, 0x07).DisassembleSingleInstruction(Base), Is.EqualTo("rol cl, 0x07"));
        }

        [Test]
        public void C1_InRealModeOn286_IsShlWord()
        {
            Assert.That(Make16(CpuLevel.Intel80286, 0xC1, 0xE0, 0x04).DisassembleSingleInstruction(Base), Is.EqualTo("shl ax, 0x04"));
        }

        [Test]
        public void C8_Enter()
        {
            // C8 10 00 00: ENTER 0x0010, 0.
            Assert.That(Make32(0xC8, 0x10, 0x00, 0x00).DisassembleSingleInstruction(Base), Is.EqualTo("enter 0x0010, 0x00"));
        }

        [Test]
        public void C9_Leave()
        {
            Assert.That(Make32(0xC9).DisassembleSingleInstruction(Base), Is.EqualTo("leave"));
        }

        [Test]
        public void C1_C8_C9_Lengths_StepToTheNextInstruction()
        {
            // shl eax,4 (3) / enter 0x10,0 (4) / leave (1) / nop.
            List<uint> starts = Starts(Make32(0xC1, 0xE0, 0x04, 0xC8, 0x10, 0x00, 0x00, 0xC9, 0x90), 9);
            Assert.That(starts, Is.EqualTo(new List<uint> { Base, Base + 3, Base + 7, Base + 8 }));
        }

        [Test]
        public void X87_ShowsTheFpuMnemonics()
        {
            // i486 PRM opcode map: D9 C0+i FLD st(i); DD 1E disp16 FSTP qword; DE C9 FMULP st(1),st;
            // DF E0 FNSTSW AX; D9 EE FLDZ; DC E9 FSUB st(1),st; DB E3 FNINIT.
            Assert.That(Make16(CpuLevel.Intel80486, 0xD9, 0xC1).DisassembleSingleInstruction(Base), Is.EqualTo("fld st(1)"));
            Assert.That(Make16(CpuLevel.Intel80486, 0xDD, 0x1E, 0x34, 0x12).DisassembleSingleInstruction(Base), Is.EqualTo("fstp qword ptr ds:[0x1234]"));
            Assert.That(Make16(CpuLevel.Intel80486, 0xDE, 0xC9).DisassembleSingleInstruction(Base), Is.EqualTo("fmulp st(1), st"));
            Assert.That(Make16(CpuLevel.Intel80486, 0xDF, 0xE0).DisassembleSingleInstruction(Base), Is.EqualTo("fnstsw ax"));
            Assert.That(Make16(CpuLevel.Intel80486, 0xD9, 0xEE).DisassembleSingleInstruction(Base), Is.EqualTo("fldz"));
            Assert.That(Make16(CpuLevel.Intel80486, 0xDC, 0xE9).DisassembleSingleInstruction(Base), Is.EqualTo("fsub st(1), st"));
            Assert.That(Make16(CpuLevel.Intel80486, 0xDB, 0xE3).DisassembleSingleInstruction(Base), Is.EqualTo("fninit"));
        }

        [Test]
        public void Op60To6F_On8086_AreTheJccAliases()
        {
            // 0x64 repeats 0x74 (je) on the 8086 / 8088; on the 80186 it is not a jump.
            string on8086 = Make16(CpuLevel.Intel8086, 0x64, 0x02).DisassembleSingleInstruction(Base);
            string on8086Plain = Make16(CpuLevel.Intel8086, 0x74, 0x02).DisassembleSingleInstruction(Base);
            Assert.That(on8086, Is.EqualTo(on8086Plain));
            Assert.That(on8086, Does.Not.StartWith("db"));
        }

        [Test]
        public void C1_C8_C9_On8086_AreTheRetAliases()
        {
            // On the 8086 / 8088 these slots repeat C2 / C3 / CA / CB (the execution core's
            // DispatchTable does the same).
            Assert.That(Make16(CpuLevel.Intel8086, 0xC1).DisassembleSingleInstruction(Base), Is.EqualTo("ret"));
            Assert.That(Make16(CpuLevel.Intel8086, 0xC9).DisassembleSingleInstruction(Base), Is.EqualTo("retf"));
            Assert.That(Make16(CpuLevel.Intel8086, 0xC0, 0x04, 0x00).DisassembleSingleInstruction(Base), Is.EqualTo("ret 0x0004"));
        }

        // ── 32-bit ModR/M and SIB ────────────────────────────────────────

        [Test]
        public void ModRm32_EdiBase()
        {
            // 8B 07: MOV EAX, [EDI] in a 32-bit segment (it was "mov ax, ds:[bx]").
            Assert.That(Make32(0x8B, 0x07).DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, ds:[edi]"));
        }

        [Test]
        public void ModRm32_EbpDisp8_DefaultsToSs()
        {
            // 8B 45 08: MOV EAX, [EBP+8].
            Assert.That(Make32(0x8B, 0x45, 0x08).DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, ss:[ebp+0x08]"));
        }

        [Test]
        public void Sib_IndexTimesFour_NoBase_Disp32()
        {
            // 8B 04 8D 00 10 00 00: ModR/M 04 (SIB), SIB 8D = scale 4, index ECX, base 101 with
            // mod 00 = no base, disp32 0x1000.
            Intel8086Disassembler d = Make32(0x8B, 0x04, 0x8D, 0x00, 0x10, 0x00, 0x00);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, ds:[ecx*4+0x00001000]"));
            Assert.That(Starts(Make32(0x8B, 0x04, 0x8D, 0x00, 0x10, 0x00, 0x00, 0x90), 8), Is.EqualTo(new List<uint> { Base, Base + 7 }));
        }

        [Test]
        public void Sib_BaseAndIndex_Disp8()
        {
            // 89 54 9E 04: MOV [ESI+EBX*4+4], EDX. SIB 9E = scale 4, index EBX, base ESI.
            Assert.That(Make32(0x89, 0x54, 0x9E, 0x04).DisassembleSingleInstruction(Base), Is.EqualTo("mov ds:[esi+ebx*4+0x04], edx"));
        }

        [Test]
        public void FsOverride_NamesFs()
        {
            // 64 8B 03: MOV EAX, FS:[EBX] (it was written "es:").
            Assert.That(Make32(0x64, 0x8B, 0x03).DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, fs:[ebx]"));
        }

        // ── 66 / 67 in a 32-bit segment ──────────────────────────────────

        [Test]
        public void Prefix66_In32BitSegment_Selects16BitOperand()
        {
            // 66 8B 07: MOV AX, [EDI].
            Assert.That(Make32(0x66, 0x8B, 0x07).DisassembleSingleInstruction(Base), Is.EqualTo("mov ax, ds:[edi]"));
        }

        [Test]
        public void Prefix67_In32BitSegment_Selects16BitAddress()
        {
            // 67 8B 07: MOV EAX, [BX].
            Assert.That(Make32(0x67, 0x8B, 0x07).DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, ds:[bx]"));
        }

        [Test]
        public void Prefix66_In16BitSegment_Selects32BitOperand()
        {
            // 66 B8 78 56 34 12: MOV EAX, 0x12345678 in real mode on a 386.
            Assert.That(Make16(CpuLevel.Intel80386, 0x66, 0xB8, 0x78, 0x56, 0x34, 0x12).DisassembleSingleInstruction(Base),
                Is.EqualTo("mov eax, 0x12345678"));
        }

        // ── Immediates, targets and offsets ──────────────────────────────

        [Test]
        public void MovRegImm32_ReadsFourBytes()
        {
            Intel8086Disassembler d = Make32(0xB8, 0x78, 0x56, 0x34, 0x12, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, 0x12345678"));
            Assert.That(Starts(d, 6), Is.EqualTo(new List<uint> { Base, Base + 5 }));
        }

        [Test]
        public void CallRel32_TargetIsFullAddress()
        {
            // E8 FB FF FF FF: CALL to itself (end 0x10005 - 5).
            Assert.That(Make32(0xE8, 0xFB, 0xFF, 0xFF, 0xFF).DisassembleSingleInstruction(Base), Is.EqualTo("call 0x00010000"));
        }

        [Test]
        public void JccRel8_In32BitCode_IsNotWrappedTo16Bits()
        {
            // 74 FE: JE to itself.
            Assert.That(Make32(0x74, 0xFE).DisassembleSingleInstruction(Base), Is.EqualTo("je 0x00010000"));
        }

        [Test]
        public void AddEspImm8_SignExtendsToDword()
        {
            // 83 C4 F8: ADD ESP, -8.
            Assert.That(Make32(0x83, 0xC4, 0xF8).DisassembleSingleInstruction(Base), Is.EqualTo("add esp, 0xFFFFFFF8"));
        }

        [Test]
        public void MovMemImm32_DwordPtr()
        {
            // C7 45 FC 01 00 00 00: MOV DWORD PTR [EBP-4], 1.
            Intel8086Disassembler d = Make32(0xC7, 0x45, 0xFC, 0x01, 0x00, 0x00, 0x00, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov dword ptr ss:[ebp-0x04], 0x00000001"));
            Assert.That(Starts(d, 8), Is.EqualTo(new List<uint> { Base, Base + 7 }));
        }

        [Test]
        public void MovEaxMoffs32_FollowsAddressSize()
        {
            // A1 00 20 00 00: MOV EAX, [0x2000] with a 4-byte offset.
            Intel8086Disassembler d = Make32(0xA1, 0x00, 0x20, 0x00, 0x00, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, ds:[0x00002000]"));
            Assert.That(Starts(d, 6), Is.EqualTo(new List<uint> { Base, Base + 5 }));
        }

        [Test]
        public void RetImm16_StaysSixteenBits()
        {
            // C2 08 00: RET 8 — the count is 16 bits in every mode.
            Intel8086Disassembler d = Make32(0xC2, 0x08, 0x00, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("ret 0x0008"));
            Assert.That(Starts(d, 4), Is.EqualTo(new List<uint> { Base, Base + 3 }));
        }

        [Test]
        public void ImulImm32_ReadsFourBytes()
        {
            // 69 C0 10 00 00 00: IMUL EAX, EAX, 0x10.
            Intel8086Disassembler d = Make32(0x69, 0xC0, 0x10, 0x00, 0x00, 0x00, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("imul eax, eax, 0x00000010"));
            Assert.That(Starts(d, 7), Is.EqualTo(new List<uint> { Base, Base + 6 }));
        }

        [Test]
        public void JmpFarPtr16_32()
        {
            // EA 78 56 34 12 08 00: JMP 0008:12345678.
            Intel8086Disassembler d = Make32(0xEA, 0x78, 0x56, 0x34, 0x12, 0x08, 0x00, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("jmp far 0x0008:0x12345678"));
            Assert.That(Starts(d, 8), Is.EqualTo(new List<uint> { Base, Base + 7 }));
        }

        [Test]
        public void MovzxFromWord_SourceStays16Bit()
        {
            // 0F B7 C0: MOVZX EAX, AX.
            Assert.That(Make32(0x0F, 0xB7, 0xC0).DisassembleSingleInstruction(Base), Is.EqualTo("movzx eax, ax"));
        }

        // ── 32-bit mnemonic spellings ────────────────────────────────────

        [Test]
        public void SizeSpelledMnemonics_In32BitCode()
        {
            Assert.That(Make32(0xA5).DisassembleSingleInstruction(Base), Is.EqualTo("movsd"));
            Assert.That(Make32(0x60).DisassembleSingleInstruction(Base), Is.EqualTo("pushad"));
            Assert.That(Make32(0x99).DisassembleSingleInstruction(Base), Is.EqualTo("cdq"));
            Assert.That(Make32(0x98).DisassembleSingleInstruction(Base), Is.EqualTo("cwde"));
            Assert.That(Make32(0x9C).DisassembleSingleInstruction(Base), Is.EqualTo("pushfd"));
            Assert.That(Make32(0xCF).DisassembleSingleInstruction(Base), Is.EqualTo("iretd"));
        }

        [Test]
        public void PrefixBeforeUnknownOpcode_CountsInLength()
        {
            // 66 D6 (D6 is not decoded): the db line must cover both bytes, so the next
            // instruction is found at +2.
            List<uint> starts = Starts(Make32(0x66, 0xD6, 0x90), 3);
            Assert.That(starts, Is.EqualTo(new List<uint> { Base, Base + 2 }));
        }

        // ── Paging ───────────────────────────────────────────────────────

        [Test]
        public void PagingOn_DisassemblesTheMappedPage()
        {
            // Linear page 0x00400000 mapped to physical 0x00020000; the code is only at the
            // physical address. A read of the linear address straight off the bus would see 0.
            TestBus bus = new TestBus();
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80486);
            cpu.Reset();
            ref CpuState8086 s = ref cpu.Registers.State;
            const uint pd = 0x3000u, pt = 0x4000u;
            WriteDword(bus, pd + (1u << 2), pt | 0x3u);            // directory entry 1 (linear 4 MB)
            WriteDword(bus, pt + 0u, 0x0002_0000u | 0x3u);         // page 0 -> 0x20000
            bus.Memory[0x20000] = 0xC9;                            // leave
            s.CR3 = pd;
            s.CR0 = 0x8000_0001u;
            cpu.OnCr0Changed();
            s.Pmode = true;
            s.CsBase = 0;
            s.CsLimit = 0xFFFF_FFFFu;
            s.CsAccess = 0x0C9B;
            uint accessedBefore = ReadDword(bus, pt);
            Assert.That(cpu.Disassembler.DisassembleSingleInstruction(0x0040_0000u), Is.EqualTo("leave"));
            Assert.That(ReadDword(bus, pt), Is.EqualTo(accessedBefore), "the debugger's page walk must not set the accessed bit");
            Assert.That(s.CR2, Is.EqualTo(0u));
        }

        private static void WriteDword(TestBus bus, uint at, uint value)
        {
            bus.Memory[at] = (byte)value;
            bus.Memory[at + 1] = (byte)(value >> 8);
            bus.Memory[at + 2] = (byte)(value >> 16);
            bus.Memory[at + 3] = (byte)(value >> 24);
        }

        private static uint ReadDword(TestBus bus, uint at)
            => (uint)(bus.Memory[at] | (bus.Memory[at + 1] << 8) | (bus.Memory[at + 2] << 16) | (bus.Memory[at + 3] << 24));
    }
}
