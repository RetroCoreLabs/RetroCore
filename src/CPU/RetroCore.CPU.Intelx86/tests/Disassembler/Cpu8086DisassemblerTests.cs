//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Disassembler;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Disassembler
{
    /// <summary>
    /// Round-trip tests for <see cref="Intel8086Disassembler"/>. Each test
    /// hand-encodes one or more opcode bytes at a known linear address,
    /// drives <see cref="Intel8086Disassembler.DisassembleSingleInstruction(uint)"/>,
    /// and asserts the formatted text. Coverage spans every opcode family
    /// wired in Phases 1-4: MOV / arithmetic / logical / shift / stack /
    /// control-flow / string / I/O / interrupts / flags / BCD / misc plus
    /// the five group-table dispatch paths.
    /// </summary>
    [TestFixture]
    public class Cpu8086DisassemblerTests
    {
        private const uint Base = 0x10000u;

        /// <summary>Build a CPU + bus, splat <paramref name="bytes"/> at <see cref="Base"/>, return the disassembler bound to that bus.</summary>
        private static Intel8086Disassembler MakeDisassembler(params byte[] bytes) => MakeDisassemblerAt(CpuLevel.Intel8086, bytes);

        /// <summary>
        /// A disassembler for a CPU of <paramref name="level"/>. The 80186-and-later opcodes 60-6F and
        /// the 80386 prefixes 64-67 need one: on the 8086 / 8088 the bytes 60-6F are conditional
        /// jumps (2026-11-22; these tests used the 8086 default before the decoder honoured the level).
        /// </summary>
        private static Intel8086Disassembler MakeDisassemblerAt(CpuLevel level, params byte[] bytes)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, level);
            cpu.Reset();
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[Base + i] = bytes[i];
            }
            return cpu.Disassembler;
        }

        // ── MOV family ───────────────────────────────────────────────────

        [Test]
        public void Mov_RmR_Byte_RegisterDirect_88_C3()
        {
            // MOV BL, AL — opcode 0x88, ModR/M 0xC3 (mod=11 reg=000 rm=011).
            var d = MakeDisassembler(0x88, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bl, al"));
        }

        [Test]
        public void Mov_RRm_Word_8B_07()
        {
            // MOV AX, [BX] — opcode 0x8B, ModR/M 0x07 (mod=00 reg=000 rm=111).
            var d = MakeDisassembler(0x8B, 0x07);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ax, ds:[bx]"));
        }

        [Test]
        public void GetMnemonicOnly_ReturnsBareMnemonic_FromDecodedOpcode()
        {
            // Goes through the decoder, not the formatted text, so prefixes/operands
            // never leak into the mnemonic token.
            Assert.That(MakeDisassembler(0xB8, 0x34, 0x12).GetMnemonicOnly(Base), Is.EqualTo("mov"));
            Assert.That(MakeDisassembler(0x88, 0xC3).GetMnemonicOnly(Base), Is.EqualTo("mov"));
        }

        [Test]
        public void Mov_R16_Imm16_B8()
        {
            // MOV AX, 0x1234
            var d = MakeDisassembler(0xB8, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ax, 0x1234"));
        }

        [Test]
        public void Mov_R8_Imm8_B0()
        {
            // MOV AL, 0x5A
            var d = MakeDisassembler(0xB0, 0x5A);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov al, 0x5A"));
        }

        [Test]
        public void Mov_Seg_Rm_8E()
        {
            // MOV DS, AX — opcode 0x8E, ModR/M 0xD8 (mod=11 reg=011 rm=000).
            var d = MakeDisassembler(0x8E, 0xD8);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ds, ax"));
        }

        [Test]
        public void Mov_Moffs_Acc_A1()
        {
            // MOV AX, [0x1234] — moffs16 form.
            var d = MakeDisassembler(0xA1, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ax, ds:[0x1234]"));
        }

        [Test]
        public void Mov_RmImm_Byte_C6_ByteSizeHint()
        {
            // MOV byte ptr [BX], 0x42 — 0xC6, ModR/M 0x07 (mem [BX]), imm8.
            var d = MakeDisassembler(0xC6, 0x07, 0x42);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov byte ptr ds:[bx], 0x42"));
        }

        // ── Segment override ─────────────────────────────────────────────

        [Test]
        public void SegmentOverride_ES_PrefixBeforeMov()
        {
            // ES: MOV AL, [BX] — 0x26 prefix + 0x8A 0x07.
            var d = MakeDisassembler(0x26, 0x8A, 0x07);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov al, es:[bx]"));
        }

        // ── Arithmetic ──────────────────────────────────────────────────

        [Test]
        public void Add_RmR_Byte_00()
        {
            // ADD [BX], AL — 0x00 0x07.
            var d = MakeDisassembler(0x00, 0x07);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("add ds:[bx], al"));
        }

        [Test]
        public void Add_AlImm_04()
        {
            // ADD AL, 0x10.
            var d = MakeDisassembler(0x04, 0x10);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("add al, 0x10"));
        }

        [Test]
        public void Sub_AxImm_2D()
        {
            // SUB AX, 0x1234.
            var d = MakeDisassembler(0x2D, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("sub ax, 0x1234"));
        }

        [Test]
        public void Inc_R16_40()
        {
            // INC AX.
            var d = MakeDisassembler(0x40);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("inc ax"));
        }

        [Test]
        public void Dec_R16_4F()
        {
            // DEC DI.
            var d = MakeDisassembler(0x4F);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("dec di"));
        }

        // ── Logical ─────────────────────────────────────────────────────

        [Test]
        public void And_RRm_Word_23()
        {
            // AND AX, [BX+SI] — 0x23 0x00.
            var d = MakeDisassembler(0x23, 0x00);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("and ax, ds:[bx+si]"));
        }

        [Test]
        public void Or_AlImm_0C()
        {
            var d = MakeDisassembler(0x0C, 0xFF);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("or al, 0xFF"));
        }

        [Test]
        public void Xor_RmR_Word_31()
        {
            // XOR AX, AX — 0x31 0xC0 (mod=11 reg=000 rm=000).
            var d = MakeDisassembler(0x31, 0xC0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("xor ax, ax"));
        }

        [Test]
        public void Test_AlImm_A8()
        {
            var d = MakeDisassembler(0xA8, 0x01);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("test al, 0x01"));
        }

        // ── Group 1 (immediate arithmetic) ──────────────────────────────

        [Test]
        public void Group1_AddImm_Byte_80()
        {
            // ADD BL, 0x10 — 0x80, ModR/M 0xC3 (reg=000 ADD, rm=011 BL), imm 0x10.
            var d = MakeDisassembler(0x80, 0xC3, 0x10);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("add bl, 0x10"));
        }

        [Test]
        public void Group1_CmpImm_Word_81()
        {
            // CMP AX, 0x1234 — 0x81, ModR/M 0xF8 (reg=111 CMP, rm=000 AX).
            var d = MakeDisassembler(0x81, 0xF8, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("cmp ax, 0x1234"));
        }

        // ── Group 2 (shift / rotate) ────────────────────────────────────

        [Test]
        public void Group2_ShlByOne_D0()
        {
            // SHL BL, 1 — 0xD0, ModR/M 0xE3 (reg=100 SHL, rm=011 BL).
            var d = MakeDisassembler(0xD0, 0xE3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("shl bl, 1"));
        }

        [Test]
        public void Group2_RolWordByCl_D3()
        {
            // ROL AX, CL — 0xD3, ModR/M 0xC0 (reg=000 ROL, rm=000 AX).
            var d = MakeDisassembler(0xD3, 0xC0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("rol ax, cl"));
        }

        // ── Group 3 (unary + TEST imm + MUL/DIV) ────────────────────────

        [Test]
        public void Group3_TestImm_F6()
        {
            // TEST AL, 0x55 — 0xF6, ModR/M 0xC0 (reg=000 TEST, rm=000 AL).
            var d = MakeDisassembler(0xF6, 0xC0, 0x55);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("test al, 0x55"));
        }

        [Test]
        public void Group3_NotWord_F7()
        {
            // NOT AX — 0xF7, ModR/M 0xD0 (reg=010 NOT, rm=000 AX).
            var d = MakeDisassembler(0xF7, 0xD0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("not ax"));
        }

        [Test]
        public void Group3_DivByte_F6()
        {
            // DIV BL — 0xF6, ModR/M 0xF3 (reg=110 DIV, rm=011 BL).
            var d = MakeDisassembler(0xF6, 0xF3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("div bl"));
        }

        // ── Group 4 / 5 ─────────────────────────────────────────────────

        [Test]
        public void Group4_IncByte_FE()
        {
            // INC BL — 0xFE, ModR/M 0xC3 (reg=000 INC, rm=011 BL).
            var d = MakeDisassembler(0xFE, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("inc bl"));
        }

        [Test]
        public void Group5_PushWord_FF()
        {
            // PUSH [BX] — 0xFF, ModR/M 0x37 (reg=110 PUSH, rm=111 [BX]).
            var d = MakeDisassembler(0xFF, 0x37);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push ds:[bx]"));
        }

        // ── Stack / flags ───────────────────────────────────────────────

        [Test]
        public void Push_R16_50()
        {
            var d = MakeDisassembler(0x50);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push ax"));
        }

        [Test]
        public void Pop_R16_5F()
        {
            var d = MakeDisassembler(0x5F);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("pop di"));
        }

        [Test]
        public void PushSeg_ES_06()
        {
            var d = MakeDisassembler(0x06);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push es"));
        }

        [Test]
        public void Clc_F8()
        {
            var d = MakeDisassembler(0xF8);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("clc"));
        }

        // ── Control flow ────────────────────────────────────────────────

        [Test]
        public void Jmp_NearRel16_E9_TargetIsAbsolute()
        {
            // JMP +0x1000 from Base. opcode 0xE9, rel = 0x1000 (LE bytes).
            // Decoder sets Imm = length + rel = 3 + 0x1000 = 0x1003; abs = Base + 0x1003 mod 0x10000.
            var d = MakeDisassembler(0xE9, 0x00, 0x10);
            // Base & 0xFFFF == 0x0000; absolute = 0x1003.
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("jmp 0x1003"));
        }

        [Test]
        public void Jmp_ShortRel8_EB()
        {
            // JMP +5 — EB 05; length=2, target=7.
            var d = MakeDisassembler(0xEB, 0x05);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("jmp 0x0007"));
        }

        [Test]
        public void Jmp_Far_EA()
        {
            // JMP FAR 0xF000:0x1234.
            var d = MakeDisassembler(0xEA, 0x34, 0x12, 0x00, 0xF0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("jmp far 0xF000:0x1234"));
        }

        [Test]
        public void Call_NearRel16_E8()
        {
            var d = MakeDisassembler(0xE8, 0x00, 0x00);
            // length=3, rel=0, target=3.
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("call 0x0003"));
        }

        [Test]
        public void RetNear_C3()
        {
            var d = MakeDisassembler(0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("ret"));
        }

        [Test]
        public void RetNearImm_C2()
        {
            var d = MakeDisassembler(0xC2, 0x04, 0x00);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("ret 0x0004"));
        }

        [Test]
        public void RetFar_CB()
        {
            var d = MakeDisassembler(0xCB);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("retf"));
        }

        [Test]
        public void Jcc_Je_74()
        {
            // JE rel8 — 0x74 0x10; length 2, target = 0x12.
            var d = MakeDisassembler(0x74, 0x10);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("je 0x0012"));
        }

        [Test]
        public void Jcc_AllSixteen_LowNibbleMapping()
        {
            // Spot-check the conditional-mapping switch on a few representative
            // opcodes so a regression in the low-nibble-to-mnemonic mapping
            // gets caught.
            string[] expected =
            {
                "jo", "jno", "jb", "jae", "je", "jne", "jbe", "ja",
                "js", "jns", "jp", "jnp", "jl", "jge", "jle", "jg",
            };
            for (int i = 0; i < 16; i++)
            {
                var d = MakeDisassembler((byte)(0x70 + i), 0x00);
                string text = d.DisassembleSingleInstruction(Base);
                Assert.That(text.StartsWith(expected[i] + " "), Is.True,
                    $"Jcc 0x{0x70 + i:X2} expected '{expected[i]}', got '{text}'");
            }
        }

        [Test]
        public void Loop_E2()
        {
            var d = MakeDisassembler(0xE2, 0xFE);
            // length 2, rel = -2; target = 0.
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("loop 0x0000"));
        }

        [Test]
        public void Jcxz_E3()
        {
            var d = MakeDisassembler(0xE3, 0x00);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("jcxz 0x0002"));
        }

        [Test]
        public void Int_Imm8_CD()
        {
            var d = MakeDisassembler(0xCD, 0x21);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("int 0x21"));
        }

        [Test]
        public void Iret_CF()
        {
            var d = MakeDisassembler(0xCF);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("iret"));
        }

        // ── String + REP prefix ─────────────────────────────────────────

        [Test]
        public void Movsb_A4()
        {
            var d = MakeDisassembler(0xA4);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("movsb"));
        }

        [Test]
        public void Rep_Movsw_F3_A5()
        {
            var d = MakeDisassembler(0xF3, 0xA5);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("rep movsw"));
        }

        [Test]
        public void Repne_Cmpsb_F2_A6()
        {
            var d = MakeDisassembler(0xF2, 0xA6);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("repne cmpsb"));
        }

        // ── I/O ─────────────────────────────────────────────────────────

        [Test]
        public void In_AlImm_E4()
        {
            var d = MakeDisassembler(0xE4, 0x60);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("in al, 0x60"));
        }

        [Test]
        public void Out_DxAl_EE()
        {
            var d = MakeDisassembler(0xEE);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("out dx, al"));
        }

        // ── BCD ─────────────────────────────────────────────────────────

        [Test]
        public void Aaa_37()
        {
            var d = MakeDisassembler(0x37);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("aaa"));
        }

        [Test]
        public void Aam_D4()
        {
            var d = MakeDisassembler(0xD4, 0x0A);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("aam 0x0A"));
        }

        // ── Misc ────────────────────────────────────────────────────────

        [Test]
        public void Xchg_AxR16_91()
        {
            // XCHG AX, CX — opcode 0x91.
            var d = MakeDisassembler(0x91);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("xchg ax, cx"));
        }

        [Test]
        public void Lea_8D()
        {
            // LEA AX, [BX+SI] — 0x8D 0x00.
            var d = MakeDisassembler(0x8D, 0x00);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lea ax, ds:[bx+si]"));
        }

        [Test]
        public void Xlat_D7()
        {
            var d = MakeDisassembler(0xD7);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("xlat"));
        }

        [Test]
        public void Cbw_98()
        {
            var d = MakeDisassembler(0x98);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("cbw"));
        }

        [Test]
        public void Cwd_99()
        {
            var d = MakeDisassembler(0x99);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("cwd"));
        }

        // ── Disassemble range ───────────────────────────────────────────

        [Test]
        public void DisassembleRange_AdvancesByEachInstructionsLength()
        {
            // NOP; MOV AX, 0x1234; HLT — three instructions of lengths 1, 3, 1.
            var d = MakeDisassembler(0x90, 0xB8, 0x34, 0x12, 0xF4);
            var dict = d.Disassemble(Base, Base + 5);
            Assert.That(dict.Count, Is.EqualTo(3));
            Assert.That(dict[Base], Is.EqualTo("nop"));
            Assert.That(dict[Base + 1], Is.EqualTo("mov ax, 0x1234"));
            Assert.That(dict[Base + 4], Is.EqualTo("hlt"));
        }

        // ── Invalid byte → DB directive ─────────────────────────────────

        [Test]
        public void TwoByteEscape_Unknown_RendersAsDbDirective()
        {
            // Phase B-2 (2026-05-18): the disassembler now decodes 0x0F as
            // the 80286+ two-byte escape. Pick a second byte with no decoder
            // branch (0xFE) so the result falls through to the "unknown 0x0F
            // escape" path and emits db 0x0F (length=2 means the cursor still
            // advances past both bytes). The Mnemonic8086.Invalid render only
            // includes the first byte by current convention.
            var d = MakeDisassembler(0x0F, 0xFE);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("db 0x0F"));
        }

        // ── Wave 4.5b items 5a + 6 — 32-bit register names + Imm32 ─────────
        //
        // These tests pin the disassembler behavior introduced by the 0x66
        // operand-size override prefix. The decoder observes the prefix and
        // sets DecodedInstruction8086.OperandSizeOverride; the formatter
        // then renders 16-bit operand slots as 32-bit (EAX/EBX/...) and
        // widens 16-bit immediates to 32-bit (0xNNNNNNNN).
        //
        // The disassembler renders what was encoded — it does NOT gate on
        // CpuLevel, because a 0x66 prefix on a real 8086 silicon is invalid
        // but the user clearly intended 32-bit on whatever silicon they
        // were targeting when they wrote the code.

        [Test]
        public void OperandSizeOverride_Mov_R32_Imm32_66_B8()
        {
            // 0x66 prefix + MOV AX, imm16 → MOV EAX, imm32 on 80386+.
            // Bytes: 66 B8 78 56 34 12  ⇒  MOV EAX, 0x12345678
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x66, 0xB8, 0x78, 0x56, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, 0x12345678"));
        }

        [Test]
        public void OperandSizeOverride_Mov_R32_R32_RegDirect_66_89_C3()
        {
            // 0x66 prefix + MOV r/m16, r16 with mod==3 → MOV EBX, EAX on 80386+.
            // Bytes: 66 89 C3
            //   - 0x66       operand-size override
            //   - 0x89       MOV r/m16, r16
            //   - 0xC3       ModR/M (mod=11 reg=000 rm=011) — AX → BX,
            //                widened to EAX → EBX under the override.
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x66, 0x89, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ebx, eax"));
        }

        [Test]
        public void OperandSizeOverride_Add_R32_Imm32_66_05()
        {
            // 0x66 prefix + ADD AX, imm16 → ADD EAX, imm32 on 80386+.
            // Bytes: 66 05 78 56 34 12  ⇒  ADD EAX, 0x12345678
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x66, 0x05, 0x78, 0x56, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("add eax, 0x12345678"));
        }

        [Test]
        public void OperandSizeOverride_Push_R32_66_50()
        {
            // 0x66 prefix + PUSH AX → PUSH EAX on 80386+.
            // Bytes: 66 50
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x66, 0x50);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push eax"));
        }

        [Test]
        public void NoOverride_Mov_R16_Imm16_StaysSixteenBit()
        {
            // Regression guard: WITHOUT 0x66 prefix, MOV AX, imm16 stays as
            // the 16-bit form. Pins the existing baseline behavior so the
            // 32-bit additions can't silently widen the default path.
            var d = MakeDisassembler(0xB8, 0x78, 0x56);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ax, 0x5678"));
        }

        // ── Phase B-2 — 0x0F two-byte escape decoders ───────────────────

        [Test]
        public void Movzx_0FB6_RendersWithRegisterDirectByteSource()
        {
            // MOVZX AX, BL — bytes: 0F B6 C3   (reg=000 AX, rm=011 BL via 8-bit alias)
            var d = MakeDisassembler(0x0F, 0xB6, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("movzx ax, bl"));
        }

        [Test]
        public void Movsx_0FBE_RendersWithRegisterDirectByteSource()
        {
            // MOVSX CX, DH — bytes: 0F BE CE   (reg=001 CX, rm=110 DH)
            var d = MakeDisassembler(0x0F, 0xBE, 0xCE);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("movsx cx, dh"));
        }

        [Test]
        public void Movzx_0FB7_R32Rm16_RendersWithEaxDestination()
        {
            // MOVZX EAX, BX — bytes: 0F B7 C3
            //   Reg field 000 = EAX destination (decoder pins Reg32 here
            //   because the word-source variant only makes sense with a
            //   32-bit destination on real silicon).
            var d = MakeDisassembler(0x0F, 0xB7, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("movzx eax, bx"));
        }

        [Test]
        public void Setcc_0F94_SETE_RendersWithByteOperand()
        {
            // SETE BL — bytes: 0F 94 C3   (ModR/M rm=011 → BL)
            var d = MakeDisassembler(0x0F, 0x94, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("sete bl"));
        }

        [Test]
        public void Setcc_0F9F_SETG_RendersCorrectMnemonic()
        {
            // SETG DL — bytes: 0F 9F C2   (rm=010 → DL)
            var d = MakeDisassembler(0x0F, 0x9F, 0xC2);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("setg dl"));
        }

        [Test]
        public void Jcc_0F84_JE_NearForward_RendersAbsoluteTarget()
        {
            // JE near rel16 — bytes: 0F 84 0A 00
            // Base = 0x10000; instruction is 4 bytes long; rel16 = +0x000A.
            // Absolute target = 0x10000 + 4 + 0x000A = 0x1000E, lower 16 = 0x000E.
            var d = MakeDisassembler(0x0F, 0x84, 0x0A, 0x00);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("je 0x000E"));
        }

        [Test]
        public void Jcc_0F8F_JG_NearBackward_RendersWrappedTarget()
        {
            // JG near rel16 — bytes: 0F 8F F8 FF   (rel16 = -8)
            // Length 4; absolute = 0x10000 + 4 + (-8) = 0x0FFFC, low 16 = 0xFFFC.
            var d = MakeDisassembler(0x0F, 0x8F, 0xF8, 0xFF);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("jg 0xFFFC"));
        }

        [Test]
        public void Cpuid_0FA2_RendersZeroOperand()
        {
            var d = MakeDisassembler(0x0F, 0xA2);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("cpuid"));
        }

        [Test]
        public void Bswap_0FC8_RendersEaxRegister()
        {
            // BSWAP EAX — bytes: 0F C8
            var d = MakeDisassembler(0x0F, 0xC8);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bswap eax"));
        }

        [Test]
        public void Bswap_0FCD_RendersEbpRegister()
        {
            // BSWAP EBP — bytes: 0F CD   (low 3 bits = 101 = EBP)
            var d = MakeDisassembler(0x0F, 0xCD);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bswap ebp"));
        }

        [Test]
        public void Group6_0F00_SLDT_RendersWithModRm()
        {
            // SLDT BX — bytes: 0F 00 C3   (reg=000=SLDT, mod=11 rm=011 → BX)
            var d = MakeDisassembler(0x0F, 0x00, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("sldt bx"));
        }

        [Test]
        public void Group6_0F00_LTR_RendersCorrectMnemonic()
        {
            // LTR CX — bytes: 0F 00 DB   (reg=011=LTR, mod=11 rm=011 → BX)
            //   Wait — reg=011 = LTR? Let me recompute the ModR/M:
            //   0xDB = 11 011 011 → mod=11, reg=011 (LTR), rm=011 (BX).
            var d = MakeDisassembler(0x0F, 0x00, 0xDB);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("ltr bx"));
        }

        // ── Phase B-3 — BT family / BSF / BSR / SHLD / SHRD ─────────────

        [Test]
        public void Bt_0FA3_RegForm_RendersRmComma()
        {
            // BT BX, AX — bytes: 0F A3 C3
            var d = MakeDisassembler(0x0F, 0xA3, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bt bx, ax"));
        }

        [Test]
        public void Bts_0FAB_RegForm()
        {
            var d = MakeDisassembler(0x0F, 0xAB, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bts bx, ax"));
        }

        [Test]
        public void Btr_0FB3_RegForm()
        {
            var d = MakeDisassembler(0x0F, 0xB3, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("btr bx, ax"));
        }

        [Test]
        public void Btc_0FBB_RegForm()
        {
            var d = MakeDisassembler(0x0F, 0xBB, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("btc bx, ax"));
        }

        [Test]
        public void Group8_0FBA_4_BT_Imm8()
        {
            // BT BX, 0x05 — bytes: 0F BA E3 05   (reg=100=BT)
            var d = MakeDisassembler(0x0F, 0xBA, 0xE3, 0x05);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bt bx, 0x05"));
        }

        [Test]
        public void Group8_0FBA_7_BTC_Imm8()
        {
            // BTC BX, 0x10 — bytes: 0F BA FB 10   (reg=111=BTC)
            var d = MakeDisassembler(0x0F, 0xBA, 0xFB, 0x10);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("btc bx, 0x10"));
        }

        [Test]
        public void Bsf_0FBC_RegForm()
        {
            // BSF AX, BX — bytes: 0F BC C3
            var d = MakeDisassembler(0x0F, 0xBC, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bsf ax, bx"));
        }

        [Test]
        public void Bsr_0FBD_RegForm()
        {
            var d = MakeDisassembler(0x0F, 0xBD, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bsr ax, bx"));
        }

        [Test]
        public void Shld_0FA4_Imm8_RendersThreeOperands()
        {
            // SHLD BX, AX, 4 — bytes: 0F A4 C3 04
            var d = MakeDisassembler(0x0F, 0xA4, 0xC3, 0x04);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("shld bx, ax, 0x04"));
        }

        [Test]
        public void Shld_0FA5_Cl_RendersThirdAsCl()
        {
            // SHLD BX, AX, CL — bytes: 0F A5 C3
            var d = MakeDisassembler(0x0F, 0xA5, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("shld bx, ax, cl"));
        }

        [Test]
        public void Shrd_0FAC_Imm8()
        {
            var d = MakeDisassembler(0x0F, 0xAC, 0xC3, 0x08);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("shrd bx, ax, 0x08"));
        }

        [Test]
        public void Shrd_0FAD_Cl()
        {
            var d = MakeDisassembler(0x0F, 0xAD, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("shrd bx, ax, cl"));
        }

        [Test]
        public void Imul_0FAF_TwoOperand_RegForm()
        {
            // IMUL AX, BX — bytes: 0F AF C3   (reg=000=AX dest, rm=011=BX src)
            var d = MakeDisassembler(0x0F, 0xAF, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("imul ax, bx"));
        }

        // ── Phase B-5 — 80286 Group 7 ───────────────────────────────────

        [Test]
        public void Sgdt_0F01_0_RendersMemoryOperand()
        {
            // SGDT [BX] — bytes: 0F 01 07   (mod=00 reg=000=SGDT rm=111=[BX])
            var d = MakeDisassembler(0x0F, 0x01, 0x07);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("sgdt ds:[bx]"));
        }

        [Test]
        public void Sidt_0F01_1()
        {
            // SIDT [BX] — bytes: 0F 01 0F   (reg=001=SIDT)
            var d = MakeDisassembler(0x0F, 0x01, 0x0F);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("sidt ds:[bx]"));
        }

        [Test]
        public void Lgdt_0F01_2()
        {
            // LGDT [BX] — bytes: 0F 01 17   (reg=010=LGDT)
            var d = MakeDisassembler(0x0F, 0x01, 0x17);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lgdt ds:[bx]"));
        }

        [Test]
        public void Lidt_0F01_3()
        {
            var d = MakeDisassembler(0x0F, 0x01, 0x1F);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lidt ds:[bx]"));
        }

        [Test]
        public void Smsw_0F01_4_RegisterDirect()
        {
            // SMSW BX — bytes: 0F 01 E3   (mod=11 reg=100=SMSW rm=011=BX)
            var d = MakeDisassembler(0x0F, 0x01, 0xE3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("smsw bx"));
        }

        [Test]
        public void Lmsw_0F01_6_RegisterDirect()
        {
            // LMSW BX — bytes: 0F 01 F3   (reg=110=LMSW rm=011=BX)
            var d = MakeDisassembler(0x0F, 0x01, 0xF3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lmsw bx"));
        }

        // ── Phase B-6 — 80486 XADD / CMPXCHG ────────────────────────────

        [Test]
        public void Xadd_0FC0_Byte()
        {
            // XADD BL, AL — bytes: 0F C0 C3
            var d = MakeDisassembler(0x0F, 0xC0, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("xadd bl, al"));
        }

        [Test]
        public void Xadd_0FC1_Word()
        {
            var d = MakeDisassembler(0x0F, 0xC1, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("xadd bx, ax"));
        }

        [Test]
        public void Cmpxchg_0FB0_Byte()
        {
            // CMPXCHG BL, CL — bytes: 0F B0 CB
            var d = MakeDisassembler(0x0F, 0xB0, 0xCB);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("cmpxchg bl, cl"));
        }

        [Test]
        public void Cmpxchg_0FB1_Word()
        {
            var d = MakeDisassembler(0x0F, 0xB1, 0xCB);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("cmpxchg bx, cx"));
        }

        // ── Phase B-7 — 80486 INVD / WBINVD / INVLPG ────────────────────

        [Test]
        public void Invd_0F08_RendersZeroOperand()
        {
            var d = MakeDisassembler(0x0F, 0x08);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("invd"));
        }

        [Test]
        public void Wbinvd_0F09_RendersZeroOperand()
        {
            var d = MakeDisassembler(0x0F, 0x09);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("wbinvd"));
        }

        [Test]
        public void Invlpg_0F01_7_RendersMemoryOperand()
        {
            // INVLPG [BX] — bytes: 0F 01 3F   (reg=111=INVLPG, mod=00 rm=111=[BX])
            var d = MakeDisassembler(0x0F, 0x01, 0x3F);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("invlpg ds:[bx]"));
        }

        // ── Phase B-8 — 80386 segment loads ─────────────────────────────

        [Test]
        public void Push_0FA0_Fs()
        {
            var d = MakeDisassembler(0x0F, 0xA0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push fs"));
        }

        [Test]
        public void Pop_0FA1_Fs()
        {
            var d = MakeDisassembler(0x0F, 0xA1);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("pop fs"));
        }

        [Test]
        public void Push_0FA8_Gs()
        {
            var d = MakeDisassembler(0x0F, 0xA8);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push gs"));
        }

        [Test]
        public void Pop_0FA9_Gs()
        {
            var d = MakeDisassembler(0x0F, 0xA9);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("pop gs"));
        }

        [Test]
        public void Lfs_0FB4_RendersRegAndMemory()
        {
            // LFS BX, [SI] — bytes: 0F B4 1C
            var d = MakeDisassembler(0x0F, 0xB4, 0x1C);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lfs bx, ds:[si]"));
        }

        [Test]
        public void Lgs_0FB5_RendersRegAndMemory()
        {
            var d = MakeDisassembler(0x0F, 0xB5, 0x0C);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lgs cx, ds:[si]"));
        }

        [Test]
        public void Lss_0FB2_RendersRegAndMemory()
        {
            var d = MakeDisassembler(0x0F, 0xB2, 0x1C);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lss bx, ds:[si]"));
        }

        // ── Phase B-9 — 80386 MOV r, CR/DR/TR ───────────────────────────

        /// <summary>The mod field of these instructions is ignored: 0F 20 16 has no 16-bit address after it.</summary>
        [Test]
        public void MovRegFromCr2_0F20_WithModZero_RendersTheRegister()
        {
            var d = MakeDisassembler(0x0F, 0x20, 0x16, 0x90);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov esi, cr2"));
        }

        [Test]
        public void MovRegFromCr0_0F20_RendersGprThenCr()
        {
            // MOV EAX, CR0 — bytes: 0F 20 C0
            var d = MakeDisassembler(0x0F, 0x20, 0xC0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov eax, cr0"));
        }

        [Test]
        public void MovCrFromReg_0F22_RendersCrThenGpr()
        {
            // MOV CR3, EBX — bytes: 0F 22 DB   (reg=011=CR3 rm=011=EBX)
            var d = MakeDisassembler(0x0F, 0x22, 0xDB);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov cr3, ebx"));
        }

        [Test]
        public void MovRegFromDr_0F21_RendersGprThenDr()
        {
            // MOV ECX, DR7 — bytes: 0F 21 F9   (reg=111=DR7 rm=001=ECX)
            var d = MakeDisassembler(0x0F, 0x21, 0xF9);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov ecx, dr7"));
        }

        [Test]
        public void MovDrFromReg_0F23()
        {
            // MOV DR0, EAX — bytes: 0F 23 C0
            var d = MakeDisassembler(0x0F, 0x23, 0xC0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov dr0, eax"));
        }

        [Test]
        public void MovRegFromTr_0F24()
        {
            // MOV EDX, TR6 — bytes: 0F 24 F2   (reg=110=TR6 rm=010=EDX)
            var d = MakeDisassembler(0x0F, 0x24, 0xF2);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov edx, tr6"));
        }

        [Test]
        public void MovTrFromReg_0F26()
        {
            // MOV TR7, EBX — bytes: 0F 26 FB   (reg=111=TR7 rm=011=EBX)
            var d = MakeDisassembler(0x0F, 0x26, 0xFB);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov tr7, ebx"));
        }

        // ── Phase B-10 — 80286 cleanup ──────────────────────────────────

        [Test]
        public void Lar_0F02_RegisterDirect()
        {
            // LAR AX, BX — bytes: 0F 02 C3
            var d = MakeDisassembler(0x0F, 0x02, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lar ax, bx"));
        }

        [Test]
        public void Lsl_0F03_RegisterDirect()
        {
            var d = MakeDisassembler(0x0F, 0x03, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("lsl ax, bx"));
        }

        [Test]
        public void Clts_0F06_ZeroOperand()
        {
            var d = MakeDisassembler(0x0F, 0x06);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("clts"));
        }

        [Test]
        public void Arpl_63_RegisterDirect()
        {
            // ARPL BX, AX — bytes: 63 C3
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x63, 0xC3);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("arpl bx, ax"));
        }

        // ── Phase B-11 — ICEBP + LOADALL exotica ────────────────────────

        [Test]
        public void Icebp_F1_ZeroOperand()
        {
            var d = MakeDisassembler(0xF1);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("icebp"));
        }

        [Test]
        public void Loadall286_0F05()
        {
            var d = MakeDisassembler(0x0F, 0x05);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("loadall"));
        }

        [Test]
        public void Loadall386_0F07()
        {
            var d = MakeDisassembler(0x0F, 0x07);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("loadall"));
        }

        // ── Phase B-12 — 80186+ Primary 0x60-0x6F disasm gap closeout ──

        [Test]
        public void Pusha_60()
        {
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x60);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("pusha"));
        }

        [Test]
        public void Popa_61()
        {
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x61);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("popa"));
        }

        [Test]
        public void Bound_62()
        {
            // BOUND AX, [SI] — bytes: 62 04   (reg=000=AX, mod=00 rm=100=[SI])
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x62, 0x04);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("bound ax, ds:[si]"));
        }

        [Test]
        public void Push_Imm16_68()
        {
            // PUSH 0x1234 — bytes: 68 34 12
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x68, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push 0x1234"));
        }

        [Test]
        public void Push_Imm8Sx_6A()
        {
            // PUSH (sign-extended) 0xFF — bytes: 6A FF   (renders as 0xFFFF after sign-extend)
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x6A, 0xFF);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("push 0xFFFF"));
        }

        [Test]
        public void Imul_ThreeOp_Imm16_69()
        {
            // IMUL AX, BX, 0x1234 — bytes: 69 C3 34 12   (reg=000=AX, rm=011=BX)
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x69, 0xC3, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("imul ax, bx, 0x1234"));
        }

        [Test]
        public void Imul_ThreeOp_Imm8_6B()
        {
            // IMUL AX, BX, 5 — bytes: 6B C3 05
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x6B, 0xC3, 0x05);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("imul ax, bx, 0x0005"));
        }

        [Test]
        public void Insb_6C()
        {
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x6C);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("insb"));
        }

        [Test]
        public void Insw_6D()
        {
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x6D);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("insw"));
        }

        [Test]
        public void Outsb_6E()
        {
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x6E);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("outsb"));
        }

        [Test]
        public void Outsw_6F()
        {
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x6F);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("outsw"));
        }

        // ── Wave 4.5b item 5b — 32-bit addressing-mode disassembly ──────

        [Test]
        public void AddressSizeOverride_Mov_Reg_BaseOnly_RendersEax()
        {
            // 0x67 + MOV BX, [EAX] — bytes: 67 8B 18
            //   ModR/M: mod=00 reg=011=BX rm=000=[EAX] under 32-bit decode.
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x18);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[eax]"));
        }

        [Test]
        public void AddressSizeOverride_Mov_Reg_DispOnly_RendersDisp32()
        {
            // 0x67 + MOV BX, [disp32] — bytes: 67 8B 1D 78 56 34 12
            //   ModR/M: mod=00 reg=011=BX rm=101 → [disp32] direct in 32-bit table.
            //   disp32 = 0x12345678
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x1D, 0x78, 0x56, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[0x12345678]"));
        }

        [Test]
        public void AddressSizeOverride_Mov_Reg_BasePlusDisp8()
        {
            // 0x67 + MOV BX, [EAX + 0x10] — bytes: 67 8B 58 10
            //   ModR/M: mod=01 reg=011 rm=000=[EAX+disp8]
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x58, 0x10);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[eax+0x10]"));
        }

        [Test]
        public void AddressSizeOverride_Mov_Reg_BasePlusDisp32()
        {
            // 0x67 + MOV BX, [EAX + 0x12345678] — bytes: 67 8B 98 78 56 34 12
            //   ModR/M: mod=10 reg=011 rm=000=[EAX+disp32]
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x98, 0x78, 0x56, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[eax+0x12345678]"));
        }

        [Test]
        public void AddressSizeOverride_Mov_Reg_SibBaseIndexScale()
        {
            // 0x67 + MOV BX, [EAX + ESI*4] — bytes: 67 8B 1C B0
            //   ModR/M: mod=00 reg=011 rm=100=SIB
            //   SIB byte 0xB0: scale=10 (×4) index=110=ESI base=000=EAX
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x1C, 0xB0);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[eax+esi*4]"));
        }

        [Test]
        public void AddressSizeOverride_Mov_Reg_SibNoIndex()
        {
            // 0x67 + MOV BX, [EAX] via SIB with index=4 (ESP=no-index) — bytes: 67 8B 1C 20
            //   SIB byte 0x20: scale=0 index=100=ESP(no-index) base=000=EAX
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x1C, 0x20);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[eax]"));
        }

        [Test]
        public void AddressSizeOverride_Mov_Reg_SibNoBase_DispOnly()
        {
            // 0x67 + MOV BX, [ESI*2 + disp32] — bytes: 67 8B 1C 75 78 56 34 12
            //   ModR/M: mod=00 rm=100=SIB
            //   SIB 0x75: scale=01 (×2) index=110=ESI base=101 + MOD=00 → no base, disp32 follows
            //   disp32 = 0x12345678
            var d = MakeDisassemblerAt(CpuLevel.Intel80386, 0x67, 0x8B, 0x1C, 0x75, 0x78, 0x56, 0x34, 0x12);
            Assert.That(d.DisassembleSingleInstruction(Base), Is.EqualTo("mov bx, ds:[esi*2+0x12345678]"));
        }
    }
}
