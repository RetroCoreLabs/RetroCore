//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 2 (the authority for every
//   byte written here):
//     2.1 "Instruction Format": prefixes, opcode, ModR/M, SIB, displacement, immediate, in that order;
//     2.1.5, Table 2-2 "32-Bit Addressing Forms with the ModR/M Byte": mod 00 no displacement (rm 101
//       means RIP-relative instead, so a base of rbp or r13 takes mod 01 with a displacement of 0),
//       mod 01 an 8-bit displacement, mod 10 a 32-bit one, mod 11 a register; rm 100 means a SIB byte
//       follows, so a base of rsp or r12 takes SIB 0x24 (no index, that base);
//     2.2.1 "REX Prefixes": 0100WRXB, W a 64-bit operand, R bit 3 of the ModR/M reg field, X of the
//       SIB index, B of the rm or base; any REX turns byte registers 4 to 7 from ah, ch, dh, bh into
//       spl, bpl, sil, dil; a mandatory prefix (66, F3) goes before the REX;
//     the instruction pages for each opcode used: ADD/OR/AND/SUB/XOR/CMP (00-3D, 80, 81, 83),
//     TEST (85, A9, F7 /0), MOV (88, 89, 8B, B8+r, C6, C7), LEA (8D), MOVSXD (63), MOVSX (0F BE,
//     0F BF), MOVZX (0F B6, 0F B7), IMUL (0F AF, 69, 6B, F7 /5), MUL/DIV/IDIV/NEG/NOT (F7 /4, /6,
//     /7, /3, /2), INC (FE /0, FF /0), SHL/SHR/SAR/ROL/ROR (C1, D1, D3 /4, /5, /7, /0, /1), CMOVcc
//     (0F 40+cc), SETcc (0F 90+cc), BSF/BSR (0F BC, 0F BD), POPCNT (F3 0F B8), BSWAP (0F C8+r),
//     CDQ/CQO (99), RET (C3), JMP (EB, E9, FF /4), Jcc (70+cc, 0F 80+cc);
//     Appendix B.1.4.7, "Condition Test (tttn) Field": the condition numbers.
//   AMD64 Architecture Programmer's Manual, Volume 3: General-Purpose and System Instructions, publication
//   24594, revision 3.10, for the forms with an index register (1.4 "ModRM and SIB Bytes", REX.X) and for ADC (11), SBB
//   (19), BT (0F BA /4), PUSH (50+r), POP (58+r), LAHF (9F), SAHF (9E), SETO (0F 90) and JMP m64 (FF /4).
//   Iced (https://github.com/icedland/iced, MIT): the assembler this one replaces; its method names
//   and operand forms are kept so the translators read the same, and it stays in the test projects
//   as the reference every form here is checked against.
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.NativeCode
{
    /// <summary>
    /// An x86-64 assembler that writes each instruction's bytes as it is called, for generated
    /// code: <see cref="Assemble()"/> lays the jumps out and returns the code.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It knows only the instruction forms the translators use, with the method names x86 gives
    /// them (<c>mov</c>, <c>add</c>, <c>jne</c>, ...), registers from <see cref="X64Registers"/>,
    /// and memory operands of a base register, an optional scaled index register and a displacement. A form it does not know is a
    /// compile error, not a wrong byte.
    /// </para>
    /// <para>
    /// Each form is encoded as the Intel manual gives it, in its shortest form: an 8-bit immediate
    /// when the value fits one, the accumulator's short form when it does not, the shortest
    /// displacement, and for MOV r64, imm a 32-bit move when the value allows. Iced, which this
    /// replaces, wrote <c>add rax, imm</c> always with a 32-bit immediate and <c>mov r64, imm</c>
    /// always with a 64-bit one (10 bytes, where 5 or 7 load the same value). The tests check
    /// every form against Iced: the same bytes, or, where the form is shorter, the same
    /// instruction with the same operands once decoded.
    /// </para>
    /// <para>
    /// Jumps to labels are not written as they are called. Each is laid out at the end: short
    /// (2 bytes) when its target is within reach even with every jump at its long size, otherwise
    /// long (5 or 6 bytes). Shortening a jump only brings any two places closer, so a jump that
    /// reaches short in the long layout still reaches in the final one. The code is
    /// position-independent: it holds no address of its own.
    /// </para>
    /// <para>
    /// Why: making a block with Iced cost 64 to 77 µs on the RISC-V desktop boot, 65% of it in
    /// Iced's encoder at 64 ns per x86 instruction (measured 2026-11-02), because Iced builds an
    /// instruction object per call and encodes it afterwards. Writing the bytes at once skips both.
    /// </para>
    /// <para>
    /// One assembler is reused block after block (<see cref="Reset"/>); its buffers keep the room
    /// they grew to. Not thread-safe: one block at a time.
    /// </para>
    /// </remarks>
    public sealed class X64Assembler
    {
        // The bytes of every instruction but the jumps to labels, in order.
        private byte[] _code = new byte[4096];
        private int _length;

        // Jumps to labels: where in _code each would go, its condition (-1 for JMP) and its label.
        private int[] _jumpAt = new int[256];
        private int[] _jumpCondition = new int[256];
        private int[] _jumpLabel = new int[256];
        private int _jumps;

        // Labels by id - 1: where in _code each is placed (-1 not placed) and how many jumps came
        // before it, which places it after those jumps' bytes.
        private int[] _labelAt = new int[256];
        private int[] _labelJumps = new int[256];
        private int _labels;

        // Layout scratch: each jump's size, then the sum of the sizes of the jumps before it.
        private int[] _size = new int[256];
        private int[] _before = new int[257];

        // The jumps and code bytes the last layout covered, for OffsetOf; -1 when nothing has been
        // laid out since the last reset.
        private int _laidOutJumps = -1;
        private int _laidOutLength;

        private int _instructions;

        // The condition numbers, Intel manual Vol 2 Appendix B.1.4.7.
        private const int CcO = 0x0, CcNo = 0x1, CcS = 0x8, CcNs = 0x9;
        private const int CcB = 0x2, CcAe = 0x3, CcE = 0x4, CcNe = 0x5, CcBe = 0x6, CcA = 0x7, CcL = 0xC, CcGe = 0xD, CcLe = 0xE, CcG = 0xF;

        // The ModR/M reg field of the arithmetic group (80, 81, 83) for each operation, which is
        // also its opcode divided by 8 in the 00-3F block.
        private const int AluAdd = 0, AluOr = 1, AluAnd = 4, AluSub = 5, AluXor = 6, AluCmp = 7;

        // The reg field of the shift group (C1, D1, D3).
        private const int ShiftRol = 0, ShiftRor = 1, ShiftShl = 4, ShiftShr = 5, ShiftSar = 7;

        /// <summary>
        /// How many instructions have been written since <see cref="Reset"/>, jumps included.
        /// </summary>
        public int InstructionCount => _instructions;

        /// <summary>
        /// Throws everything written away and forgets every label, keeping the buffers.
        /// </summary>
        public void Reset()
        {
            _length = 0;
            _jumps = 0;
            _labels = 0;
            _laidOutJumps = -1;
            _instructions = 0;
        }

        #region Labels and layout

        /// <summary>
        /// A new label, not placed yet.
        /// </summary>
        /// <returns>The label.</returns>
        public X64Label CreateLabel()
        {
            if (_labels == _labelAt.Length)
            {
                Array.Resize(ref _labelAt, _labels * 2);
                Array.Resize(ref _labelJumps, _labels * 2);
            }
            _labelAt[_labels] = -1;
            _labels++;
            return new X64Label(_labels);
        }

        /// <summary>
        /// Places <paramref name="label"/> here, before the next instruction.
        /// </summary>
        /// <param name="label">A label made by this assembler and not placed yet.</param>
        /// <exception cref="ArgumentException">
        /// The label was not made by this assembler since its last reset, or is placed already.
        /// </exception>
        public void Label(ref X64Label label)
        {
            int i = LabelIndex(label);
            if (_labelAt[i] >= 0) throw new ArgumentException($"label {label.Id} is placed already", nameof(label));
            _labelAt[i] = _length;
            _labelJumps[i] = _jumps;
        }

        /// <summary>
        /// The machine code, assembled for address 0 (it runs wherever it is copied).
        /// </summary>
        /// <returns>The bytes.</returns>
        /// <exception cref="InvalidOperationException">A jump goes to a label that is not placed.</exception>
        public byte[] Assemble() => Layout(0, out _);

        /// <summary>
        /// The machine code, assembled for address 0, and where <paramref name="label"/> landed.
        /// </summary>
        /// <param name="label">A placed label.</param>
        /// <param name="labelOffset">The label's offset in the bytes.</param>
        /// <returns>The bytes.</returns>
        /// <exception cref="InvalidOperationException">
        /// A jump goes to a label that is not placed, or <paramref name="label"/> is not placed.
        /// </exception>
        public byte[] Assemble(X64Label label, out int labelOffset)
        {
            byte[] bytes = Layout(label.Id, out labelOffset);
            if (labelOffset < 0) throw new InvalidOperationException($"label {label.Id} is not placed in the assembler");
            return bytes;
        }

        /// <summary>
        /// Where <paramref name="label"/> landed in the bytes the last <see cref="Assemble()"/>
        /// returned.
        /// </summary>
        /// <param name="label">A label placed before that call.</param>
        /// <returns>The label's offset in those bytes.</returns>
        /// <exception cref="ArgumentException">
        /// The label was not made by this assembler since its last reset.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// The label is not placed, or nothing has been assembled since it was.
        /// </exception>
        public int OffsetOf(X64Label label)
        {
            int i = LabelIndex(label);
            if (_labelAt[i] < 0) throw new InvalidOperationException($"label {label.Id} is not placed in the assembler");
            if (_laidOutJumps < 0 || _labelJumps[i] > _laidOutJumps || _labelAt[i] > _laidOutLength) throw new InvalidOperationException($"label {label.Id} was placed after the last layout");
            return LabelOffset(i);
        }

        #endregion

        #region Jumps

#pragma warning disable IDE1006 // lower case, as x86 names them
        /// <summary>JMP to a label.</summary>
        /// <param name="target">The label.</param>
        public void jmp(X64Label target) => Jump(-1, target);

        /// <summary>JMP to the address in a register (FF /4).</summary>
        /// <param name="target">The register.</param>
        public void jmp(X64Reg64 target)
        {
            Rex(false, 0, target.Number, false);
            Byte(0xFF);
            Byte(0xC0 | 4 << 3 | (target.Number & 7));
            _instructions++;
        }

        /// <summary>JA (unsigned above) to a label.</summary>
        /// <param name="target">The label.</param>
        public void ja(X64Label target) => Jump(CcA, target);

        /// <summary>JAE (unsigned above or equal) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jae(X64Label target) => Jump(CcAe, target);

        /// <summary>JB (unsigned below) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jb(X64Label target) => Jump(CcB, target);

        /// <summary>JE (equal) to a label.</summary>
        /// <param name="target">The label.</param>
        public void je(X64Label target) => Jump(CcE, target);

        /// <summary>JZ (zero; the same instruction as JE) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jz(X64Label target) => Jump(CcE, target);

        /// <summary>JNE (not equal) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jne(X64Label target) => Jump(CcNe, target);

        /// <summary>JNZ (not zero; the same instruction as JNE) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jnz(X64Label target) => Jump(CcNe, target);

        /// <summary>JL (signed less) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jl(X64Label target) => Jump(CcL, target);

        /// <summary>JGE (signed greater or equal) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jge(X64Label target) => Jump(CcGe, target);

        /// <summary>JBE (unsigned below or equal) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jbe(X64Label target) => Jump(CcBe, target);

        /// <summary>JG (signed greater) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jg(X64Label target) => Jump(CcG, target);

        /// <summary>JLE (signed less or equal) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jle(X64Label target) => Jump(CcLe, target);

        /// <summary>JO (overflow) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jo(X64Label target) => Jump(CcO, target);

        /// <summary>JNO (no overflow) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jno(X64Label target) => Jump(CcNo, target);

        /// <summary>JS (the sign flag set) to a label.</summary>
        /// <param name="target">The label.</param>
        public void js(X64Label target) => Jump(CcS, target);

        /// <summary>JNS (the sign flag clear) to a label.</summary>
        /// <param name="target">The label.</param>
        public void jns(X64Label target) => Jump(CcNs, target);

        /// <summary>JMP m64 (FF /4): goes to the address held in memory.</summary>
        /// <param name="target">Where the address is.</param>
        public void jmp(X64Memory target)
        {
            if (target.Size != 8) throw new ArgumentException($"the memory operand is {target.Size} bytes, the instruction takes 8", nameof(target));
            Prefixes(4, 0, target, false);
            Byte(0xFF);
            Address(4, target);
            _instructions++;
        }

        /// <summary>NOP (90).</summary>
        public void nop()
        {
            Byte(0x90);
            _instructions++;
        }

        /// <summary>RET (C3).</summary>
        public void ret()
        {
            Byte(0xC3);
            _instructions++;
        }

        #endregion

        #region MOV, LEA, MOVSXD, MOVSX, MOVZX

        /// <summary>MOV r64, r64 (89 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void mov(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x89, src.Number, dst.Number);

        /// <summary>MOV r32, r32 (89 /r); clears bits 63:32 of the destination.</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void mov(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x89, src.Number, dst.Number);

        /// <summary>MOV r64, m64 (8B /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">A quadword memory operand.</param>
        public void mov(X64Reg64 dst, X64Memory src) => RegMem(8, 0x8B, dst.Number, src, 8);

        /// <summary>MOV r32, m32 (8B /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">A doubleword memory operand.</param>
        public void mov(X64Reg32 dst, X64Memory src) => RegMem(4, 0x8B, dst.Number, src, 4);

        /// <summary>MOV m64, r64 (89 /r).</summary>
        /// <param name="dst">A quadword memory operand.</param>
        /// <param name="src">Source.</param>
        public void mov(X64Memory dst, X64Reg64 src) => RegMem(8, 0x89, src.Number, dst, 8);

        /// <summary>MOV m32, r32 (89 /r).</summary>
        /// <param name="dst">A doubleword memory operand.</param>
        /// <param name="src">Source.</param>
        public void mov(X64Memory dst, X64Reg32 src) => RegMem(4, 0x89, src.Number, dst, 4);

        /// <summary>MOV m16, r16 (66 89 /r).</summary>
        /// <param name="dst">A word memory operand.</param>
        /// <param name="src">Source.</param>
        public void mov(X64Memory dst, X64Reg16 src) => RegMem(2, 0x89, src.Number, dst, 2);

        /// <summary>MOV m8, r8 (88 /r).</summary>
        /// <param name="dst">A byte memory operand.</param>
        /// <param name="src">Source.</param>
        public void mov(X64Memory dst, X64Reg8 src) => RegMem(1, 0x88, src.Number, dst, 1, src.Number >= 4);

        /// <summary>
        /// MOV r64, imm, in the shortest form that loads the value: MOV r32, imm32 (B8+r id, which
        /// clears bits 63:32) when it is 0 to 0xFFFFFFFF, the sign-extended form (REX.W C7 /0 id)
        /// when it fits a signed 32-bit value, else the 64-bit form (REX.W B8+r io).
        /// </summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value.</param>
        public void mov(X64Reg64 dst, long value)
        {
            if ((ulong)value <= uint.MaxValue)
            {
                Rex(false, 0, dst.Number, false);
                Byte(0xB8 | (dst.Number & 7));
                Int32((int)value);
            }
            else if (value >= int.MinValue && value <= int.MaxValue)
            {
                Rex(true, 0, dst.Number, false);
                Byte(0xC7);
                Byte(0xC0 | (dst.Number & 7));
                Int32((int)value);
            }
            else
            {
                Rex(true, 0, dst.Number, false);
                Byte(0xB8 | (dst.Number & 7));
                Int64(value);
            }
            _instructions++;
        }

        /// <summary>MOV r32, imm32 (B8+r id); clears bits 63:32.</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value.</param>
        public void mov(X64Reg32 dst, int value)
        {
            Rex(false, 0, dst.Number, false);
            Byte(0xB8 | (dst.Number & 7));
            Int32(value);
            _instructions++;
        }

        /// <summary>
        /// MOV m, imm at the operand's size: C6 /0 ib, 66 C7 /0 iw, C7 /0 id, or REX.W C7 /0 id
        /// (sign-extended).
        /// </summary>
        /// <param name="dst">A byte, word, doubleword or quadword memory operand.</param>
        /// <param name="value">The value; it must fit the size (a quadword takes a signed 32-bit one).</param>
        public void mov(X64Memory dst, int value)
        {
            int size = dst.Size;
            CheckFits(size, value);
            Prefixes(size, 0, dst, false);
            Byte(size == 1 ? 0xC6 : 0xC7);
            Address(0, dst);
            Immediate(size == 8 ? 4 : size, value);
            _instructions++;
        }

        /// <summary>LEA r64, m (REX.W 8D /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">An address (<see cref="X64Registers.__"/>).</param>
        public void lea(X64Reg64 dst, X64Memory src) => RegMem(8, 0x8D, dst.Number, src, 0);

        /// <summary>MOVSXD r64, r32 (REX.W 63 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void movsxd(X64Reg64 dst, X64Reg32 src) => RegReg(8, 0x63, dst.Number, src.Number);

        /// <summary>MOVSXD r64, m32 (REX.W 63 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">A doubleword memory operand.</param>
        public void movsxd(X64Reg64 dst, X64Memory src) => RegMem(8, 0x63, dst.Number, src, 4);

        /// <summary>MOVSX r64, r8 (REX.W 0F BE /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void movsx(X64Reg64 dst, X64Reg8 src) => RegReg(8, 0x0FBE, dst.Number, src.Number);

        /// <summary>MOVSX r64, r16 (REX.W 0F BF /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void movsx(X64Reg64 dst, X64Reg16 src) => RegReg(8, 0x0FBF, dst.Number, src.Number);

        /// <summary>MOVSX r64, m8 or m16 (REX.W 0F BE or 0F BF /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">A byte or word memory operand.</param>
        public void movsx(X64Reg64 dst, X64Memory src)
        {
            if (src.Size != 1 && src.Size != 2) throw new ArgumentException($"MOVSX reads a byte or a word, not {src.Size} bytes", nameof(src));
            RegMem(8, src.Size == 1 ? 0x0FBE : 0x0FBF, dst.Number, src, src.Size);
        }

        /// <summary>MOVZX r32, r8 (0F B6 /r); clears bits 63:32.</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void movzx(X64Reg32 dst, X64Reg8 src) => RegReg(4, 0x0FB6, dst.Number, src.Number, src.Number >= 4);

        /// <summary>MOVZX r32, r16 (0F B7 /r); clears bits 63:32.</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void movzx(X64Reg32 dst, X64Reg16 src) => RegReg(4, 0x0FB7, dst.Number, src.Number);

        /// <summary>MOVZX r32, m8 or m16 (0F B6 or 0F B7 /r); clears bits 63:32.</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">A byte or word memory operand.</param>
        public void movzx(X64Reg32 dst, X64Memory src)
        {
            if (src.Size != 1 && src.Size != 2) throw new ArgumentException($"MOVZX reads a byte or a word, not {src.Size} bytes", nameof(src));
            RegMem(4, src.Size == 1 ? 0x0FB6 : 0x0FB7, dst.Number, src, src.Size);
        }

        #endregion

        #region ADD, OR, AND, SUB, XOR, CMP, TEST

        /// <summary>ADD r64, r64 (01 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void add(X64Reg64 dst, X64Reg64 src) => RegReg(8, AluAdd * 8 + 1, src.Number, dst.Number);

        /// <summary>ADD r32, r32 (01 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void add(X64Reg32 dst, X64Reg32 src) => RegReg(4, AluAdd * 8 + 1, src.Number, dst.Number);

        /// <summary>ADD r64, m64 (03 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">A quadword memory operand.</param>
        public void add(X64Reg64 dst, X64Memory src) => RegMem(8, AluAdd * 8 + 3, dst.Number, src, 8);

        /// <summary>ADD m64, r64 (01 /r).</summary>
        /// <param name="dst">A quadword memory operand.</param>
        /// <param name="src">Source.</param>
        public void add(X64Memory dst, X64Reg64 src) => RegMem(8, AluAdd * 8 + 1, src.Number, dst, 8);

        /// <summary>ADD r64, imm (83 /0 ib, 05 id for rax, else 81 /0 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value, sign-extended.</param>
        public void add(X64Reg64 dst, int value) => AluImmediate(8, AluAdd, dst.Number, value);

        /// <summary>ADD r32, imm (83 /0 ib, 05 id for eax, else 81 /0 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value.</param>
        public void add(X64Reg32 dst, int value) => AluImmediate(4, AluAdd, dst.Number, value);

        /// <summary>OR r64, r64 (09 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void or(X64Reg64 dst, X64Reg64 src) => RegReg(8, AluOr * 8 + 1, src.Number, dst.Number);

        /// <summary>OR r32, r32 (09 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void or(X64Reg32 dst, X64Reg32 src) => RegReg(4, AluOr * 8 + 1, src.Number, dst.Number);

        /// <summary>OR r64, imm (83 /1 ib, 0D id for rax, else 81 /1 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value, sign-extended.</param>
        public void or(X64Reg64 dst, int value) => AluImmediate(8, AluOr, dst.Number, value);

        /// <summary>AND r64, r64 (21 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void and(X64Reg64 dst, X64Reg64 src) => RegReg(8, AluAnd * 8 + 1, src.Number, dst.Number);

        /// <summary>AND r32, r32 (21 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void and(X64Reg32 dst, X64Reg32 src) => RegReg(4, AluAnd * 8 + 1, src.Number, dst.Number);

        /// <summary>AND r64, imm (83 /4 ib, 25 id for rax, else 81 /4 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value, sign-extended.</param>
        public void and(X64Reg64 dst, int value) => AluImmediate(8, AluAnd, dst.Number, value);

        /// <summary>AND r32, imm (83 /4 ib, 25 id for eax, else 81 /4 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value.</param>
        public void and(X64Reg32 dst, int value) => AluImmediate(4, AluAnd, dst.Number, value);

        /// <summary>SUB r64, r64 (29 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void sub(X64Reg64 dst, X64Reg64 src) => RegReg(8, AluSub * 8 + 1, src.Number, dst.Number);

        /// <summary>SUB r32, r32 (29 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void sub(X64Reg32 dst, X64Reg32 src) => RegReg(4, AluSub * 8 + 1, src.Number, dst.Number);

        /// <summary>SUB r64, imm (83 /5 ib, 2D id for rax, else 81 /5 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value, sign-extended.</param>
        public void sub(X64Reg64 dst, int value) => AluImmediate(8, AluSub, dst.Number, value);

        /// <summary>XOR r64, r64 (31 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void xor(X64Reg64 dst, X64Reg64 src) => RegReg(8, AluXor * 8 + 1, src.Number, dst.Number);

        /// <summary>XOR r32, r32 (31 /r); clears bits 63:32.</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void xor(X64Reg32 dst, X64Reg32 src) => RegReg(4, AluXor * 8 + 1, src.Number, dst.Number);

        /// <summary>XOR r64, imm (83 /6 ib, 35 id for rax, else 81 /6 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">The value, sign-extended.</param>
        public void xor(X64Reg64 dst, int value) => AluImmediate(8, AluXor, dst.Number, value);

        /// <summary>CMP r64, r64 (39 /r).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        public void cmp(X64Reg64 a, X64Reg64 b) => RegReg(8, AluCmp * 8 + 1, b.Number, a.Number);

        /// <summary>CMP r32, r32 (39 /r).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        public void cmp(X64Reg32 a, X64Reg32 b) => RegReg(4, AluCmp * 8 + 1, b.Number, a.Number);

        /// <summary>CMP r64, m64 (3B /r).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">A quadword memory operand.</param>
        public void cmp(X64Reg64 a, X64Memory b) => RegMem(8, AluCmp * 8 + 3, a.Number, b, 8);

        /// <summary>CMP m64, r64 (39 /r).</summary>
        /// <param name="a">A quadword memory operand.</param>
        /// <param name="b">Second operand.</param>
        public void cmp(X64Memory a, X64Reg64 b) => RegMem(8, AluCmp * 8 + 1, b.Number, a, 8);

        /// <summary>CMP r64, imm (83 /7 ib, 3D id for rax, else 81 /7 id).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="value">The value, sign-extended.</param>
        public void cmp(X64Reg64 a, int value) => AluImmediate(8, AluCmp, a.Number, value);

        /// <summary>CMP r32, imm (83 /7 ib, 3D id for eax, else 81 /7 id).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="value">The value.</param>
        public void cmp(X64Reg32 a, int value) => AluImmediate(4, AluCmp, a.Number, value);

        /// <summary>
        /// CMP m, imm at the operand's size: 80 /7 ib, or (66, none, REX.W) 83 /7 ib or 81 /7 iw/id.
        /// </summary>
        /// <param name="a">A byte, word, doubleword or quadword memory operand.</param>
        /// <param name="value">The value; it must fit the size.</param>
        public void cmp(X64Memory a, int value) => AluMemoryImmediate(AluCmp, a, value);

        /// <summary>TEST r64, r64 (85 /r).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        public void test(X64Reg64 a, X64Reg64 b) => RegReg(8, 0x85, b.Number, a.Number);

        /// <summary>TEST r32, r32 (85 /r).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="b">Second operand.</param>
        public void test(X64Reg32 a, X64Reg32 b) => RegReg(4, 0x85, b.Number, a.Number);

        /// <summary>TEST r32, imm32 (A9 id for eax, else F7 /0 id).</summary>
        /// <param name="a">First operand.</param>
        /// <param name="value">The value.</param>
        public void test(X64Reg32 a, int value)
        {
            Rex(false, 0, a.Number, false);
            if (a.Number == 0)
            {
                Byte(0xA9);
            }
            else
            {
                Byte(0xF7);
                Byte(0xC0 | (a.Number & 7));
            }
            Int32(value);
            _instructions++;
        }

        #endregion

        #region Shifts and rotates

        /// <summary>SHL r64, imm8 (REX.W D1 /4 for 1, else C1 /4 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void shl(X64Reg64 dst, byte count) => ShiftImmediate(8, ShiftShl, dst.Number, count);

        /// <summary>SHL r32, imm8 (D1 /4 for 1, else C1 /4 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void shl(X64Reg32 dst, byte count) => ShiftImmediate(4, ShiftShl, dst.Number, count);

        /// <summary>SHL r64, cl (REX.W D3 /4).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void shl(X64Reg64 dst, X64Reg8 count) => ShiftCl(8, ShiftShl, dst.Number, count);

        /// <summary>SHL r32, cl (D3 /4).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void shl(X64Reg32 dst, X64Reg8 count) => ShiftCl(4, ShiftShl, dst.Number, count);

        /// <summary>SHR r64, imm8 (REX.W D1 /5 for 1, else C1 /5 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void shr(X64Reg64 dst, byte count) => ShiftImmediate(8, ShiftShr, dst.Number, count);

        /// <summary>SHR r32, imm8 (D1 /5 for 1, else C1 /5 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void shr(X64Reg32 dst, byte count) => ShiftImmediate(4, ShiftShr, dst.Number, count);

        /// <summary>SHR r64, cl (REX.W D3 /5).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void shr(X64Reg64 dst, X64Reg8 count) => ShiftCl(8, ShiftShr, dst.Number, count);

        /// <summary>SHR r32, cl (D3 /5).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void shr(X64Reg32 dst, X64Reg8 count) => ShiftCl(4, ShiftShr, dst.Number, count);

        /// <summary>SAR r64, imm8 (REX.W D1 /7 for 1, else C1 /7 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void sar(X64Reg64 dst, byte count) => ShiftImmediate(8, ShiftSar, dst.Number, count);

        /// <summary>SAR r32, imm8 (D1 /7 for 1, else C1 /7 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void sar(X64Reg32 dst, byte count) => ShiftImmediate(4, ShiftSar, dst.Number, count);

        /// <summary>SAR r64, cl (REX.W D3 /7).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void sar(X64Reg64 dst, X64Reg8 count) => ShiftCl(8, ShiftSar, dst.Number, count);

        /// <summary>SAR r32, cl (D3 /7).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void sar(X64Reg32 dst, X64Reg8 count) => ShiftCl(4, ShiftSar, dst.Number, count);

        /// <summary>ROL r64, cl (REX.W D3 /0).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void rol(X64Reg64 dst, X64Reg8 count) => ShiftCl(8, ShiftRol, dst.Number, count);

        /// <summary>ROL r32, cl (D3 /0).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void rol(X64Reg32 dst, X64Reg8 count) => ShiftCl(4, ShiftRol, dst.Number, count);

        /// <summary>ROR r64, imm8 (REX.W D1 /1 for 1, else C1 /1 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void ror(X64Reg64 dst, byte count) => ShiftImmediate(8, ShiftRor, dst.Number, count);

        /// <summary>ROR r32, imm8 (D1 /1 for 1, else C1 /1 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">The count.</param>
        public void ror(X64Reg32 dst, byte count) => ShiftImmediate(4, ShiftRor, dst.Number, count);

        /// <summary>ROR r64, cl (REX.W D3 /1).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void ror(X64Reg64 dst, X64Reg8 count) => ShiftCl(8, ShiftRor, dst.Number, count);

        /// <summary>ROR r32, cl (D3 /1).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="count">cl.</param>
        public void ror(X64Reg32 dst, X64Reg8 count) => ShiftCl(4, ShiftRor, dst.Number, count);

        #endregion

        #region Multiply, divide, one-operand forms

        /// <summary>IMUL r64, r64 (REX.W 0F AF /r): the low 64 bits.</summary>
        /// <param name="dst">Destination and first factor.</param>
        /// <param name="src">Second factor.</param>
        public void imul(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0FAF, dst.Number, src.Number);

        /// <summary>IMUL r32, r32 (0F AF /r).</summary>
        /// <param name="dst">Destination and first factor.</param>
        /// <param name="src">Second factor.</param>
        public void imul(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0FAF, dst.Number, src.Number);

        /// <summary>IMUL r64, r64, imm (REX.W 6B /r ib or 69 /r id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">First factor.</param>
        /// <param name="value">Second factor, sign-extended.</param>
        public void imul(X64Reg64 dst, X64Reg64 src, int value) => MultiplyImmediate(8, dst.Number, src.Number, value);

        /// <summary>IMUL r32, r32, imm (6B /r ib or 69 /r id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">First factor.</param>
        /// <param name="value">Second factor.</param>
        public void imul(X64Reg32 dst, X64Reg32 src, int value) => MultiplyImmediate(4, dst.Number, src.Number, value);

        /// <summary>IMUL r64 (REX.W F7 /5): rdx:rax = rax * r64, signed.</summary>
        /// <param name="src">The factor.</param>
        public void imul(X64Reg64 src) => Group3(8, 5, src.Number);

        /// <summary>MUL r64 (REX.W F7 /4): rdx:rax = rax * r64, unsigned.</summary>
        /// <param name="src">The factor.</param>
        public void mul(X64Reg64 src) => Group3(8, 4, src.Number);

        /// <summary>DIV r64 (REX.W F7 /6): rdx:rax by r64, unsigned.</summary>
        /// <param name="src">The divisor.</param>
        public void div(X64Reg64 src) => Group3(8, 6, src.Number);

        /// <summary>DIV r32 (F7 /6): edx:eax by r32, unsigned.</summary>
        /// <param name="src">The divisor.</param>
        public void div(X64Reg32 src) => Group3(4, 6, src.Number);

        /// <summary>IDIV r64 (REX.W F7 /7): rdx:rax by r64, signed.</summary>
        /// <param name="src">The divisor.</param>
        public void idiv(X64Reg64 src) => Group3(8, 7, src.Number);

        /// <summary>IDIV r32 (F7 /7): edx:eax by r32, signed.</summary>
        /// <param name="src">The divisor.</param>
        public void idiv(X64Reg32 src) => Group3(4, 7, src.Number);

        /// <summary>NEG r64 (REX.W F7 /3).</summary>
        /// <param name="dst">The operand.</param>
        public void neg(X64Reg64 dst) => Group3(8, 3, dst.Number);

        /// <summary>NEG r32 (F7 /3).</summary>
        /// <param name="dst">The operand.</param>
        public void neg(X64Reg32 dst) => Group3(4, 3, dst.Number);

        /// <summary>NOT r64 (REX.W F7 /2).</summary>
        /// <param name="dst">The operand.</param>
        public void not(X64Reg64 dst) => Group3(8, 2, dst.Number);

        /// <summary>NOT r32 (F7 /2).</summary>
        /// <param name="dst">The operand.</param>
        public void not(X64Reg32 dst) => Group3(4, 2, dst.Number);

        /// <summary>INC r64 (REX.W FF /0).</summary>
        /// <param name="dst">The operand.</param>
        public void inc(X64Reg64 dst)
        {
            Rex(true, 0, dst.Number, false);
            Byte(0xFF);
            Byte(0xC0 | (dst.Number & 7));
            _instructions++;
        }

        /// <summary>DEC r64 (REX.W FF /1).</summary>
        /// <param name="dst">The operand.</param>
        public void dec(X64Reg64 dst)
        {
            Rex(true, 0, dst.Number, false);
            Byte(0xFF);
            Byte(0xC0 | 1 << 3 | (dst.Number & 7));
            _instructions++;
        }

        /// <summary>INC m at the operand's size (FE /0, or 66, none, REX.W FF /0).</summary>
        /// <param name="dst">A byte, word, doubleword or quadword memory operand.</param>
        public void inc(X64Memory dst)
        {
            CheckSized(dst);
            Prefixes(dst.Size, 0, dst, false);
            Byte(dst.Size == 1 ? 0xFE : 0xFF);
            Address(0, dst);
            _instructions++;
        }

        /// <summary>CDQ (99): edx = the sign of eax.</summary>
        public void cdq()
        {
            Byte(0x99);
            _instructions++;
        }

        /// <summary>CQO (REX.W 99): rdx = the sign of rax.</summary>
        public void cqo()
        {
            Byte(0x48);
            Byte(0x99);
            _instructions++;
        }

        #endregion

        #region CMOVcc, SETcc, bit scans, byte swap

        /// <summary>CMOVA r64, r64 (REX.W 0F 47 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmova(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0F40 | CcA, dst.Number, src.Number);

        /// <summary>CMOVA r32, r32 (0F 47 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmova(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0F40 | CcA, dst.Number, src.Number);

        /// <summary>CMOVB r64, r64 (REX.W 0F 42 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovb(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0F40 | CcB, dst.Number, src.Number);

        /// <summary>CMOVB r32, r32 (0F 42 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovb(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0F40 | CcB, dst.Number, src.Number);

        /// <summary>CMOVG r64, r64 (REX.W 0F 4F /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovg(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0F40 | CcG, dst.Number, src.Number);

        /// <summary>CMOVG r32, r32 (0F 4F /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovg(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0F40 | CcG, dst.Number, src.Number);

        /// <summary>CMOVL r64, r64 (REX.W 0F 4C /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovl(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0F40 | CcL, dst.Number, src.Number);

        /// <summary>CMOVL r32, r32 (0F 4C /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovl(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0F40 | CcL, dst.Number, src.Number);

        /// <summary>CMOVNE r64, r64 (REX.W 0F 45 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void cmovne(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0F40 | CcNe, dst.Number, src.Number);

        /// <summary>SETB r8 (0F 92 /0).</summary>
        /// <param name="dst">Destination.</param>
        public void setb(X64Reg8 dst) => RegReg(1, 0x0F90 | CcB, 0, dst.Number, dst.Number >= 4);

        /// <summary>SETL r8 (0F 9C /0).</summary>
        /// <param name="dst">Destination.</param>
        public void setl(X64Reg8 dst) => RegReg(1, 0x0F90 | CcL, 0, dst.Number, dst.Number >= 4);

        /// <summary>ADD r32, m32 (03 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void add(X64Reg32 dst, X64Memory src) => RegMem(4, AluAdd * 8 + 3, dst.Number, src, 4);

        /// <summary>OR r32, m32 (0B /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void or(X64Reg32 dst, X64Memory src) => RegMem(4, AluOr * 8 + 3, dst.Number, src, 4);

        /// <summary>AND r32, m32 (23 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void and(X64Reg32 dst, X64Memory src) => RegMem(4, AluAnd * 8 + 3, dst.Number, src, 4);

        /// <summary>SUB r32, m32 (2B /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void sub(X64Reg32 dst, X64Memory src) => RegMem(4, AluSub * 8 + 3, dst.Number, src, 4);

        /// <summary>XOR r32, m32 (33 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void xor(X64Reg32 dst, X64Memory src) => RegMem(4, AluXor * 8 + 3, dst.Number, src, 4);

        /// <summary>CMP r32, m32 (3B /r).</summary>
        /// <param name="a">One operand.</param>
        /// <param name="b">The other.</param>
        public void cmp(X64Reg32 a, X64Memory b) => RegMem(4, AluCmp * 8 + 3, a.Number, b, 4);

        /// <summary>OR r32, imm (83 /1 ib, or 81 /1 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">Immediate.</param>
        public void or(X64Reg32 dst, int value) => AluImmediate(4, AluOr, dst.Number, value);

        /// <summary>SUB r32, imm (83 /5 ib, or 81 /5 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">Immediate.</param>
        public void sub(X64Reg32 dst, int value) => AluImmediate(4, AluSub, dst.Number, value);

        /// <summary>XOR r32, imm (83 /6 ib, or 81 /6 id).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">Immediate.</param>
        public void xor(X64Reg32 dst, int value) => AluImmediate(4, AluXor, dst.Number, value);

        /// <summary>ADD r8, imm8 (04 ib for AL, or 80 /0 ib).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="value">Immediate, -128 to 127.</param>
        public void add(X64Reg8 dst, sbyte value)
        {
            Prefixes(1, 0, dst.Number, dst.Number >= 4);
            if (dst.Number == 0)
            {
                Byte(0x04);
            }
            else
            {
                Byte(0x80);
                Byte(0xC0 | (dst.Number & 7));
            }
            Byte(value);
            _instructions++;
        }

        /// <summary>ADC r32, r32 (11 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void adc(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x11, src.Number, dst.Number);

        /// <summary>SBB r32, r32 (19 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void sbb(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x19, src.Number, dst.Number);

        /// <summary>BT r32, imm8 (0F BA /4 ib): copies one bit to the carry flag.</summary>
        /// <param name="a">The bits.</param>
        /// <param name="bit">Which, 0 to 31.</param>
        public void bt(X64Reg32 a, byte bit)
        {
            RegReg(4, 0x0FBA, 4, a.Number);
            Byte(bit);
        }

        /// <summary>PUSH r64 (50+r).</summary>
        /// <param name="src">The register.</param>
        public void push(X64Reg64 src)
        {
            Rex(false, 0, src.Number, false);
            Byte(0x50 | (src.Number & 7));
            _instructions++;
        }

        /// <summary>POP r64 (58+r).</summary>
        /// <param name="dst">The register.</param>
        public void pop(X64Reg64 dst)
        {
            Rex(false, 0, dst.Number, false);
            Byte(0x58 | (dst.Number & 7));
            _instructions++;
        }

        /// <summary>LAHF (9F): SF, ZF, AF, PF and CF to bits 7, 6, 4, 2 and 0 of AH.</summary>
        public void lahf()
        {
            Byte(0x9F);
            _instructions++;
        }

        /// <summary>SAHF (9E): bits 7, 6, 4, 2 and 0 of AH to SF, ZF, AF, PF and CF.</summary>
        public void sahf()
        {
            Byte(0x9E);
            _instructions++;
        }

        /// <summary>SETO r8 (0F 90 /0).</summary>
        /// <param name="dst">Destination.</param>
        public void seto(X64Reg8 dst) => RegReg(1, 0x0F90 | CcO, 0, dst.Number, dst.Number >= 4);

        /// <summary>BSF r64, r64 (REX.W 0F BC /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void bsf(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0FBC, dst.Number, src.Number);

        /// <summary>BSF r32, r32 (0F BC /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void bsf(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0FBC, dst.Number, src.Number);

        /// <summary>BSR r64, r64 (REX.W 0F BD /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void bsr(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0FBD, dst.Number, src.Number);

        /// <summary>BSR r32, r32 (0F BD /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void bsr(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0FBD, dst.Number, src.Number);

        /// <summary>POPCNT r64, r64 (F3 REX.W 0F B8 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void popcnt(X64Reg64 dst, X64Reg64 src) => RegReg(8, 0x0FB8, dst.Number, src.Number, false, 0xF3);

        /// <summary>POPCNT r32, r32 (F3 0F B8 /r).</summary>
        /// <param name="dst">Destination.</param>
        /// <param name="src">Source.</param>
        public void popcnt(X64Reg32 dst, X64Reg32 src) => RegReg(4, 0x0FB8, dst.Number, src.Number, false, 0xF3);

        /// <summary>BSWAP r64 (REX.W 0F C8+r).</summary>
        /// <param name="dst">The operand.</param>
        public void bswap(X64Reg64 dst)
        {
            Rex(true, 0, dst.Number, false);
            Byte(0x0F);
            Byte(0xC8 | (dst.Number & 7));
            _instructions++;
        }

        /// <summary>BSWAP r32 (0F C8+r).</summary>
        /// <param name="dst">The operand.</param>
        public void bswap(X64Reg32 dst)
        {
            Rex(false, 0, dst.Number, false);
            Byte(0x0F);
            Byte(0xC8 | (dst.Number & 7));
            _instructions++;
        }
#pragma warning restore IDE1006

        #endregion

        // A jump to a label, laid out by Layout; -1 is JMP, else the condition number.
        private void Jump(int condition, X64Label target)
        {
            LabelIndex(target);
            if (_jumps == _jumpAt.Length)
            {
                int n = _jumps * 2;
                Array.Resize(ref _jumpAt, n);
                Array.Resize(ref _jumpCondition, n);
                Array.Resize(ref _jumpLabel, n);
            }
            _jumpAt[_jumps] = _length;
            _jumpCondition[_jumps] = condition;
            _jumpLabel[_jumps] = target.Id - 1;
            _jumps++;
            _instructions++;
        }

        private int LabelIndex(X64Label label)
        {
            int i = label.Id - 1;
            if ((uint)i >= (uint)_labels) throw new ArgumentException($"label {label.Id} was not made by this assembler since its last reset", nameof(label));
            return i;
        }

        // The code with every jump laid out; wanted is a label id whose offset is asked for (0 none).
        private byte[] Layout(int wanted, out int wantedOffset)
        {
            int n = _jumps;
            if (_size.Length < n)
            {
                _size = new int[_jumpAt.Length];
                _before = new int[_jumpAt.Length + 1];
            }
            int[] size = _size;
            int[] before = _before;
            for (int i = 0; i < n; i++)
            {
                if (_labelAt[_jumpLabel[i]] < 0) throw new InvalidOperationException($"jump {i} goes to label {_jumpLabel[i] + 1}, which is not placed");
                size[i] = _jumpCondition[i] < 0 ? 5 : 6;
            }

            // Every jump long, then each one short where that layout already reaches.
            Before(n);
            for (int i = 0; i < n; i++)
            {
                int end = _jumpAt[i] + before[i] + size[i];
                int reach = LabelOffset(_jumpLabel[i]) - end;
                if (reach >= sbyte.MinValue && reach <= sbyte.MaxValue) size[i] = 2;
            }
            Before(n);

            byte[] code = new byte[_length + before[n]];
            int from = 0;
            int to = 0;
            for (int i = 0; i < n; i++)
            {
                int at = _jumpAt[i];
                int run = at - from;
                Buffer.BlockCopy(_code, from, code, to, run);
                to += run;
                from = at;
                int rel = LabelOffset(_jumpLabel[i]) - (to + size[i]);
                int condition = _jumpCondition[i];
                if (size[i] == 2)
                {
                    code[to] = condition < 0 ? (byte)0xEB : (byte)(0x70 | condition);
                    code[to + 1] = (byte)(sbyte)rel;
                }
                else
                {
                    int p = to;
                    if (condition < 0)
                    {
                        code[p++] = 0xE9;
                    }
                    else
                    {
                        code[p++] = 0x0F;
                        code[p++] = (byte)(0x80 | condition);
                    }
                    code[p] = (byte)rel;
                    code[p + 1] = (byte)(rel >> 8);
                    code[p + 2] = (byte)(rel >> 16);
                    code[p + 3] = (byte)(rel >> 24);
                }
                to += size[i];
            }
            Buffer.BlockCopy(_code, from, code, to, _length - from);
            _laidOutJumps = n;
            _laidOutLength = _length;

            wantedOffset = wanted > 0 && wanted <= _labels && _labelAt[wanted - 1] >= 0 ? LabelOffset(wanted - 1) : -1;
            return code;
        }

        // before[i] = the size of jumps 0 to i - 1; before[n] all of them.
        private void Before(int n)
        {
            int[] size = _size;
            int[] before = _before;
            before[0] = 0;
            for (int i = 0; i < n; i++) before[i + 1] = before[i] + size[i];
        }

        // Where label index i lands in the laid-out code.
        private int LabelOffset(int i) => _labelAt[i] + _before[_labelJumps[i]];

        // op reg, rm with rm a register: prefixes, opcode (one byte, or 0F xx), ModR/M mod 11.
        private void RegReg(int size, int opcode, int reg, int rm, bool byteRex = false, int mandatory = 0)
        {
            if (mandatory != 0) Byte(mandatory);
            Prefixes(size, reg, rm, byteRex || (size == 1 && rm >= 4));
            Opcode(opcode);
            Byte(0xC0 | (reg & 7) << 3 | (rm & 7));
            _instructions++;
        }

        // op reg, [base + displacement]; access is the size the operand must have (0 for LEA).
        private void RegMem(int size, int opcode, int reg, X64Memory m, int access, bool byteRex = false)
        {
            if (m.Size != access) throw new ArgumentException($"the memory operand is {m.Size} bytes, the instruction takes {access}", nameof(m));
            Prefixes(size, reg, m, byteRex);
            Opcode(opcode);
            Address(reg, m);
            _instructions++;
        }

        // The arithmetic group with an immediate: 83 /op ib when it fits a signed byte, else the
        // accumulator's short form (op*8 + 5, id) for rax/eax, else 81 /op id.
        private void AluImmediate(int size, int op, int rm, int value)
        {
            Prefixes(size, 0, rm, false);
            if (value >= sbyte.MinValue && value <= sbyte.MaxValue)
            {
                Byte(0x83);
                Byte(0xC0 | op << 3 | (rm & 7));
                Byte(value);
            }
            else if (rm == 0)
            {
                Byte(op * 8 + 5);
                Int32(value);
            }
            else
            {
                Byte(0x81);
                Byte(0xC0 | op << 3 | (rm & 7));
                Int32(value);
            }
            _instructions++;
        }

        // The arithmetic group on memory with an immediate, at the operand's size.
        private void AluMemoryImmediate(int op, X64Memory m, int value)
        {
            int size = m.Size;
            CheckFits(size, value);
            Prefixes(size, 0, m, false);
            if (size == 1)
            {
                Byte(0x80);
                Address(op, m);
                Byte(value);
            }
            else if (value >= sbyte.MinValue && value <= sbyte.MaxValue)
            {
                Byte(0x83);
                Address(op, m);
                Byte(value);
            }
            else
            {
                Byte(0x81);
                Address(op, m);
                Immediate(size == 8 ? 4 : size, value);
            }
            _instructions++;
        }

        // The shift group by an immediate: D1 /op for a count of 1, else C1 /op ib.
        private void ShiftImmediate(int size, int op, int rm, byte count)
        {
            Prefixes(size, 0, rm, false);
            if (count == 1)
            {
                Byte(0xD1);
                Byte(0xC0 | op << 3 | (rm & 7));
            }
            else
            {
                Byte(0xC1);
                Byte(0xC0 | op << 3 | (rm & 7));
                Byte(count);
            }
            _instructions++;
        }

        // The shift group by cl: D3 /op.
        private void ShiftCl(int size, int op, int rm, X64Reg8 count)
        {
            if (count.Number != 1) throw new ArgumentException("a shift count in a register must be in cl", nameof(count));
            Prefixes(size, 0, rm, false);
            Byte(0xD3);
            Byte(0xC0 | op << 3 | (rm & 7));
            _instructions++;
        }

        // IMUL reg, rm, imm: 6B /r ib when it fits a signed byte, else 69 /r id.
        private void MultiplyImmediate(int size, int reg, int rm, int value)
        {
            Prefixes(size, reg, rm, false);
            bool small = value >= sbyte.MinValue && value <= sbyte.MaxValue;
            Byte(small ? 0x6B : 0x69);
            Byte(0xC0 | (reg & 7) << 3 | (rm & 7));
            if (small) Byte(value);
            else Int32(value);
            _instructions++;
        }

        // The F7 group on a register: /2 NOT, /3 NEG, /4 MUL, /5 IMUL, /6 DIV, /7 IDIV.
        private void Group3(int size, int op, int rm)
        {
            Prefixes(size, 0, rm, false);
            Byte(0xF7);
            Byte(0xC0 | op << 3 | (rm & 7));
            _instructions++;
        }

        // 66 for a word operand, then REX when any of W, R, B is needed or a byte register 4 to 7
        // is used (byteRex).
        private void Prefixes(int size, int reg, int rm, bool byteRex)
        {
            if (size == 2) Byte(0x66);
            Rex(size == 8, reg, rm, byteRex);
        }

        // The same for a memory operand, whose index register takes the REX.X bit.
        private void Prefixes(int size, int reg, X64Memory m, bool byteRex)
        {
            if (size == 2) Byte(0x66);
            int rex = 0x40 | (size == 8 ? 8 : 0) | (reg >> 3 & 1) << 2 | (m.HasIndex ? m.Index >> 3 & 1 : 0) << 1 | (m.Base >> 3 & 1);
            if (rex != 0x40 || byteRex) Byte(rex);
        }

        // REX = 0100WR0B; written only when it is not 0x40, or when a byte register 4 to 7 needs it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Rex(bool w, int reg, int rm, bool force)
        {
            int rex = 0x40 | (w ? 8 : 0) | (reg >> 3 & 1) << 2 | (rm >> 3 & 1);
            if (rex != 0x40 || force) Byte(rex);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Opcode(int opcode)
        {
            if (opcode > 0xFF) Byte(opcode >> 8);
            Byte(opcode);
        }

        // ModR/M (and SIB) and displacement for [base + index * scale + displacement], reg in the reg
        // field. A base of rsp or r12 needs the SIB byte too, with index 100, which means none.
        private void Address(int reg, X64Memory m)
        {
            int b = m.Base & 7;
            int d = m.Displacement;
            int mod = d == 0 && b != 5 ? 0 : d >= sbyte.MinValue && d <= sbyte.MaxValue ? 1 : 2;
            Byte(mod << 6 | (reg & 7) << 3 | (m.HasIndex ? 4 : b));
            if (m.HasIndex) Byte(m.ScaleBits << 6 | (m.Index & 7) << 3 | b);
            else if (b == 4) Byte(0x24);
            if (mod == 1) Byte(d);
            else if (mod == 2) Int32(d);
        }

        private void Immediate(int bytes, int value)
        {
            if (bytes == 1) Byte(value);
            else if (bytes == 2)
            {
                Byte(value);
                Byte(value >> 8);
            }
            else Int32(value);
        }

        private static void CheckSized(X64Memory m)
        {
            if (m.Size == 0) throw new ArgumentException("the memory operand has no size", nameof(m));
        }

        private static void CheckFits(int size, int value)
        {
            if (size == 0) throw new ArgumentException("the memory operand has no size");
            if (size == 1 && (value < sbyte.MinValue || value > byte.MaxValue)) throw new ArgumentOutOfRangeException(nameof(value), value, "does not fit a byte");
            if (size == 2 && (value < short.MinValue || value > ushort.MaxValue)) throw new ArgumentOutOfRangeException(nameof(value), value, "does not fit a word");
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Byte(int value)
        {
            if (_length == _code.Length) Array.Resize(ref _code, _code.Length * 2);
            _code[_length++] = (byte)value;
        }

        private void Int32(int value)
        {
            if (_length + 4 > _code.Length) Array.Resize(ref _code, _code.Length * 2);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(_code.AsSpan(_length), value);
            _length += 4;
        }

        private void Int64(long value)
        {
            if (_length + 8 > _code.Length) Array.Resize(ref _code, _code.Length * 2);
            System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(_code.AsSpan(_length), value);
            _length += 8;
        }
    }
}
