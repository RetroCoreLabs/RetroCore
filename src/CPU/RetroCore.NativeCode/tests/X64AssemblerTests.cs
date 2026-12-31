//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Iced (https://github.com/icedland/iced, MIT): the reference each form is compared with, byte for
//   byte, for every register and a spread of displacements and immediates (the edges of the 8-bit
//   and 32-bit ranges). The Intel manual Vol 2 is the authority for the bytes; Iced is an
//   independent encoder of the same manual, so a difference means one of the two is wrong and
//   the manual decides.
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 2, 2.1.5 and 2.2.1: the
//   base registers that need a SIB byte (rsp, r12) or a displacement (rbp, r13), checked by name
//   below, and the byte registers 4 to 7 that need a REX prefix.
//

using System;
using System.IO;
using Iced.Intel;
using NUnit.Framework;
using Ice = Iced.Intel.AssemblerRegisters;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// Every instruction form <see cref="X64Assembler"/> writes gives the bytes Iced gives for the
    /// same call.
    /// </summary>
    [TestFixture]
    public class X64AssemblerTests
    {
        private static readonly int[] s_displacements = { 0, 1, -1, 127, -128, 128, -129, 0x7FF, 0x12345678, int.MinValue, int.MaxValue };
        private static readonly int[] s_immediates = { 0, 1, -1, 2, 127, -128, 128, -129, 255, 0xFF, 0x7FFF, -0x8000, 0xFFFF, 0x12345678, 0x7F7F_7F7F, unchecked((int)0x8080_8080u), int.MinValue, int.MaxValue };
        private static readonly long[] s_longs = { 0, 1, -1, 127, int.MaxValue, int.MinValue, 0x8000_0000L, 0xFFFF_FFFFL, -0x8000_0001L, 0x7F7F_7F7F_7F7F_7F7FL, unchecked((long)0x8080_8080_8080_8080UL), long.MinValue, long.MaxValue };
        private static readonly byte[] s_counts = { 0, 1, 2, 7, 31, 32, 63 };

        private delegate void Mine(X64Assembler a);
        private delegate void Theirs(Assembler a);
        private delegate void MineRR(X64Assembler a, int d, int s);
        private delegate void TheirsRR(Assembler a, int d, int s);
        private delegate void MineR(X64Assembler a, int r);
        private delegate void TheirsR(Assembler a, int r);
        private delegate void MineRM(X64Assembler a, int r, int b, int disp);
        private delegate void TheirsRM(Assembler a, int r, int b, int disp);
        private delegate void MineRI(X64Assembler a, int r, int value);
        private delegate void TheirsRI(Assembler a, int r, int value);
        private delegate void MineMI(X64Assembler a, int b, int disp, int value);
        private delegate void TheirsMI(Assembler a, int b, int disp, int value);

        #region Register-register forms

        [Test]
        public void RegisterRegister64_AreIcedsBytes()
        {
            RR("mov", (a, d, s) => a.mov(Reg64(d), Reg64(s)), (a, d, s) => a.mov(R64(d), R64(s)));
            RR("add", (a, d, s) => a.add(Reg64(d), Reg64(s)), (a, d, s) => a.add(R64(d), R64(s)));
            RR("or", (a, d, s) => a.or(Reg64(d), Reg64(s)), (a, d, s) => a.or(R64(d), R64(s)));
            RR("and", (a, d, s) => a.and(Reg64(d), Reg64(s)), (a, d, s) => a.and(R64(d), R64(s)));
            RR("sub", (a, d, s) => a.sub(Reg64(d), Reg64(s)), (a, d, s) => a.sub(R64(d), R64(s)));
            RR("xor", (a, d, s) => a.xor(Reg64(d), Reg64(s)), (a, d, s) => a.xor(R64(d), R64(s)));
            RR("cmp", (a, d, s) => a.cmp(Reg64(d), Reg64(s)), (a, d, s) => a.cmp(R64(d), R64(s)));
            RR("test", (a, d, s) => a.test(Reg64(d), Reg64(s)), (a, d, s) => a.test(R64(d), R64(s)));
            RR("imul", (a, d, s) => a.imul(Reg64(d), Reg64(s)), (a, d, s) => a.imul(R64(d), R64(s)));
            RR("cmova", (a, d, s) => a.cmova(Reg64(d), Reg64(s)), (a, d, s) => a.cmova(R64(d), R64(s)));
            RR("cmovb", (a, d, s) => a.cmovb(Reg64(d), Reg64(s)), (a, d, s) => a.cmovb(R64(d), R64(s)));
            RR("cmovg", (a, d, s) => a.cmovg(Reg64(d), Reg64(s)), (a, d, s) => a.cmovg(R64(d), R64(s)));
            RR("cmovl", (a, d, s) => a.cmovl(Reg64(d), Reg64(s)), (a, d, s) => a.cmovl(R64(d), R64(s)));
            RR("cmovne", (a, d, s) => a.cmovne(Reg64(d), Reg64(s)), (a, d, s) => a.cmovne(R64(d), R64(s)));
            RR("bsf", (a, d, s) => a.bsf(Reg64(d), Reg64(s)), (a, d, s) => a.bsf(R64(d), R64(s)));
            RR("bsr", (a, d, s) => a.bsr(Reg64(d), Reg64(s)), (a, d, s) => a.bsr(R64(d), R64(s)));
            RR("popcnt", (a, d, s) => a.popcnt(Reg64(d), Reg64(s)), (a, d, s) => a.popcnt(R64(d), R64(s)));
            RR("movsxd", (a, d, s) => a.movsxd(Reg64(d), Reg32(s)), (a, d, s) => a.movsxd(R64(d), R32(s)));
            RR("movsx r64,r8", (a, d, s) => a.movsx(Reg64(d), Reg8(s)), (a, d, s) => a.movsx(R64(d), R8(s)));
            RR("movsx r64,r16", (a, d, s) => a.movsx(Reg64(d), Reg16(s)), (a, d, s) => a.movsx(R64(d), R16(s)));
        }

        [Test]
        public void RegisterRegister32_AreIcedsBytes()
        {
            RR("mov", (a, d, s) => a.mov(Reg32(d), Reg32(s)), (a, d, s) => a.mov(R32(d), R32(s)));
            RR("add", (a, d, s) => a.add(Reg32(d), Reg32(s)), (a, d, s) => a.add(R32(d), R32(s)));
            RR("or", (a, d, s) => a.or(Reg32(d), Reg32(s)), (a, d, s) => a.or(R32(d), R32(s)));
            RR("and", (a, d, s) => a.and(Reg32(d), Reg32(s)), (a, d, s) => a.and(R32(d), R32(s)));
            RR("sub", (a, d, s) => a.sub(Reg32(d), Reg32(s)), (a, d, s) => a.sub(R32(d), R32(s)));
            RR("xor", (a, d, s) => a.xor(Reg32(d), Reg32(s)), (a, d, s) => a.xor(R32(d), R32(s)));
            RR("cmp", (a, d, s) => a.cmp(Reg32(d), Reg32(s)), (a, d, s) => a.cmp(R32(d), R32(s)));
            RR("test", (a, d, s) => a.test(Reg32(d), Reg32(s)), (a, d, s) => a.test(R32(d), R32(s)));
            RR("imul", (a, d, s) => a.imul(Reg32(d), Reg32(s)), (a, d, s) => a.imul(R32(d), R32(s)));
            RR("cmova", (a, d, s) => a.cmova(Reg32(d), Reg32(s)), (a, d, s) => a.cmova(R32(d), R32(s)));
            RR("cmovb", (a, d, s) => a.cmovb(Reg32(d), Reg32(s)), (a, d, s) => a.cmovb(R32(d), R32(s)));
            RR("cmovg", (a, d, s) => a.cmovg(Reg32(d), Reg32(s)), (a, d, s) => a.cmovg(R32(d), R32(s)));
            RR("cmovl", (a, d, s) => a.cmovl(Reg32(d), Reg32(s)), (a, d, s) => a.cmovl(R32(d), R32(s)));
            RR("bsf", (a, d, s) => a.bsf(Reg32(d), Reg32(s)), (a, d, s) => a.bsf(R32(d), R32(s)));
            RR("bsr", (a, d, s) => a.bsr(Reg32(d), Reg32(s)), (a, d, s) => a.bsr(R32(d), R32(s)));
            RR("popcnt", (a, d, s) => a.popcnt(Reg32(d), Reg32(s)), (a, d, s) => a.popcnt(R32(d), R32(s)));
            RR("adc", (a, d, s) => a.adc(Reg32(d), Reg32(s)), (a, d, s) => a.adc(R32(d), R32(s)));
            RR("sbb", (a, d, s) => a.sbb(Reg32(d), Reg32(s)), (a, d, s) => a.sbb(R32(d), R32(s)));
            RR("movzx r32,r8", (a, d, s) => a.movzx(Reg32(d), Reg8(s)), (a, d, s) => a.movzx(R32(d), R8(s)));
            RR("movzx r32,r16", (a, d, s) => a.movzx(Reg32(d), Reg16(s)), (a, d, s) => a.movzx(R32(d), R16(s)));
        }

        #endregion

        #region One-register forms

        [Test]
        public void OneRegister_AreIcedsBytes()
        {
            R("jmp r64", (a, r) => a.jmp(Reg64(r)), (a, r) => a.jmp(R64(r)));
            R("imul r64", (a, r) => a.imul(Reg64(r)), (a, r) => a.imul(R64(r)));
            R("mul r64", (a, r) => a.mul(Reg64(r)), (a, r) => a.mul(R64(r)));
            R("div r64", (a, r) => a.div(Reg64(r)), (a, r) => a.div(R64(r)));
            R("div r32", (a, r) => a.div(Reg32(r)), (a, r) => a.div(R32(r)));
            R("idiv r64", (a, r) => a.idiv(Reg64(r)), (a, r) => a.idiv(R64(r)));
            R("idiv r32", (a, r) => a.idiv(Reg32(r)), (a, r) => a.idiv(R32(r)));
            R("neg r64", (a, r) => a.neg(Reg64(r)), (a, r) => a.neg(R64(r)));
            R("neg r32", (a, r) => a.neg(Reg32(r)), (a, r) => a.neg(R32(r)));
            R("not r64", (a, r) => a.not(Reg64(r)), (a, r) => a.not(R64(r)));
            R("not r32", (a, r) => a.not(Reg32(r)), (a, r) => a.not(R32(r)));
            R("inc r64", (a, r) => a.inc(Reg64(r)), (a, r) => a.inc(R64(r)));
            R("dec r64", (a, r) => a.dec(Reg64(r)), (a, r) => a.dec(R64(r)));
            R("bswap r64", (a, r) => a.bswap(Reg64(r)), (a, r) => a.bswap(R64(r)));
            R("bswap r32", (a, r) => a.bswap(Reg32(r)), (a, r) => a.bswap(R32(r)));
            R("push", (a, r) => a.push(Reg64(r)), (a, r) => a.push(R64(r)));
            R("pop", (a, r) => a.pop(Reg64(r)), (a, r) => a.pop(R64(r)));
            R("seto", (a, r) => a.seto(Reg8(r)), (a, r) => a.seto(R8(r)));
            R("add r8,127", (a, r) => a.add(Reg8(r), 127), (a, r) => a.add(R8(r), (sbyte)127));
            R("add r8,-128", (a, r) => a.add(Reg8(r), -128), (a, r) => a.add(R8(r), (sbyte)-128));
            R("bt r32,0", (a, r) => a.bt(Reg32(r), 0), (a, r) => a.bt(R32(r), 0));
            R("bt r32,31", (a, r) => a.bt(Reg32(r), 31), (a, r) => a.bt(R32(r), 31));
            R("setb", (a, r) => a.setb(Reg8(r)), (a, r) => a.setb(R8(r)));
            R("setl", (a, r) => a.setl(Reg8(r)), (a, r) => a.setl(R8(r)));
            R("shl r64,cl", (a, r) => a.shl(Reg64(r), cl), (a, r) => a.shl(R64(r), Ice.cl));
            R("shl r32,cl", (a, r) => a.shl(Reg32(r), cl), (a, r) => a.shl(R32(r), Ice.cl));
            R("shr r64,cl", (a, r) => a.shr(Reg64(r), cl), (a, r) => a.shr(R64(r), Ice.cl));
            R("shr r32,cl", (a, r) => a.shr(Reg32(r), cl), (a, r) => a.shr(R32(r), Ice.cl));
            R("sar r64,cl", (a, r) => a.sar(Reg64(r), cl), (a, r) => a.sar(R64(r), Ice.cl));
            R("sar r32,cl", (a, r) => a.sar(Reg32(r), cl), (a, r) => a.sar(R32(r), Ice.cl));
            R("rol r64,cl", (a, r) => a.rol(Reg64(r), cl), (a, r) => a.rol(R64(r), Ice.cl));
            R("rol r32,cl", (a, r) => a.rol(Reg32(r), cl), (a, r) => a.rol(R32(r), Ice.cl));
            R("ror r64,cl", (a, r) => a.ror(Reg64(r), cl), (a, r) => a.ror(R64(r), Ice.cl));
            R("ror r32,cl", (a, r) => a.ror(Reg32(r), cl), (a, r) => a.ror(R32(r), Ice.cl));
        }

        [Test]
        public void ShiftsByAnImmediate_AreIcedsBytes()
        {
            for (int c = 0; c < s_counts.Length; c++)
            {
                byte n = s_counts[c];
                R($"shl r64,{n}", (a, r) => a.shl(Reg64(r), n), (a, r) => a.shl(R64(r), n));
                R($"shl r32,{n}", (a, r) => a.shl(Reg32(r), n), (a, r) => a.shl(R32(r), n));
                R($"shr r64,{n}", (a, r) => a.shr(Reg64(r), n), (a, r) => a.shr(R64(r), n));
                R($"shr r32,{n}", (a, r) => a.shr(Reg32(r), n), (a, r) => a.shr(R32(r), n));
                R($"sar r64,{n}", (a, r) => a.sar(Reg64(r), n), (a, r) => a.sar(R64(r), n));
                R($"sar r32,{n}", (a, r) => a.sar(Reg32(r), n), (a, r) => a.sar(R32(r), n));
                R($"ror r64,{n}", (a, r) => a.ror(Reg64(r), n), (a, r) => a.ror(R64(r), n));
                R($"ror r32,{n}", (a, r) => a.ror(Reg32(r), n), (a, r) => a.ror(R32(r), n));
            }
        }

        [Test]
        public void NoOperand_AreIcedsBytes()
        {
            Same("ret", a => a.ret(), a => a.ret());
            Same("nop", a => a.nop(), a => a.nop());
            Same("cdq", a => a.cdq(), a => a.cdq());
            Same("cqo", a => a.cqo(), a => a.cqo());
            Same("lahf", a => a.lahf(), a => a.lahf());
            Same("sahf", a => a.sahf(), a => a.sahf());
        }

        #endregion

        #region Immediate forms

        [Test]
        public void RegisterImmediate_AreIcedsBytes()
        {
            RI("add r64", (a, r, v) => a.add(Reg64(r), v), (a, r, v) => a.add(R64(r), v));
            RI("add r32", (a, r, v) => a.add(Reg32(r), v), (a, r, v) => a.add(R32(r), v));
            RI("or r64", (a, r, v) => a.or(Reg64(r), v), (a, r, v) => a.or(R64(r), v));
            RI("and r64", (a, r, v) => a.and(Reg64(r), v), (a, r, v) => a.and(R64(r), v));
            RI("and r32", (a, r, v) => a.and(Reg32(r), v), (a, r, v) => a.and(R32(r), v));
            RI("sub r64", (a, r, v) => a.sub(Reg64(r), v), (a, r, v) => a.sub(R64(r), v));
            RI("xor r64", (a, r, v) => a.xor(Reg64(r), v), (a, r, v) => a.xor(R64(r), v));
            RI("cmp r64", (a, r, v) => a.cmp(Reg64(r), v), (a, r, v) => a.cmp(R64(r), v));
            RI("cmp r32", (a, r, v) => a.cmp(Reg32(r), v), (a, r, v) => a.cmp(R32(r), v));
            RI("or r32", (a, r, v) => a.or(Reg32(r), v), (a, r, v) => a.or(R32(r), v));
            RI("sub r32", (a, r, v) => a.sub(Reg32(r), v), (a, r, v) => a.sub(R32(r), v));
            RI("xor r32", (a, r, v) => a.xor(Reg32(r), v), (a, r, v) => a.xor(R32(r), v));
            RI("test r32", (a, r, v) => a.test(Reg32(r), v), (a, r, v) => a.test(R32(r), v));
            RI("mov r32", (a, r, v) => a.mov(Reg32(r), v), (a, r, v) => a.mov(R32(r), v));
            RI("imul r64,rcx", (a, r, v) => a.imul(Reg64(r), rcx, v), (a, r, v) => a.imul(R64(r), Ice.rcx, v));
            RI("imul r64,r13", (a, r, v) => a.imul(Reg64(r), r13, v), (a, r, v) => a.imul(R64(r), Ice.r13, v));
            RI("imul r32,ecx", (a, r, v) => a.imul(Reg32(r), ecx, v), (a, r, v) => a.imul(R32(r), Ice.ecx, v));
            RI("imul r32,r9d", (a, r, v) => a.imul(Reg32(r), r9d, v), (a, r, v) => a.imul(R32(r), Ice.r9d, v));
        }

        [Test]
        public void Move64BitImmediate_LoadsTheValue_InItsShortestForm()
        {
            for (int i = 0; i < s_longs.Length; i++)
            {
                long v = s_longs[i];
                for (int r = 0; r < 16; r++)
                {
                    X64Assembler a = new X64Assembler();
                    a.mov(Reg64(r), v);
                    byte[] code = a.Assemble();
                    Instruction m = DecodeOne(code, $"mov r{r},{v}", "ours");
                    ulong loaded = Loaded(m, out Register full);
                    Assert.That(m.Mnemonic, Is.EqualTo(Mnemonic.Mov), Convert.ToHexString(code));
                    Assert.That(full, Is.EqualTo(Register.RAX + r), Convert.ToHexString(code));
                    Assert.That(loaded, Is.EqualTo((ulong)v), Convert.ToHexString(code));
                    int expected = (ulong)v <= uint.MaxValue ? 5 + (r >= 8 ? 1 : 0) : v >= int.MinValue && v <= int.MaxValue ? 7 : 10;
                    Assert.That(code.Length, Is.EqualTo(expected), $"mov r{r},{v}: {Convert.ToHexString(code)}");
                }
            }
        }

        [Test]
        public void MemoryImmediate_AreIcedsBytes()
        {
            MI("cmp byte", 1, (a, b, d, v) => a.cmp(__byte_ptr[Reg64(b) + d], v), (a, b, d, v) => a.cmp(Ice.__byte_ptr[R64(b) + d], v));
            MI("cmp word", 2, (a, b, d, v) => a.cmp(__word_ptr[Reg64(b) + d], v), (a, b, d, v) => a.cmp(Ice.__word_ptr[R64(b) + d], v));
            MI("cmp dword", 4, (a, b, d, v) => a.cmp(__dword_ptr[Reg64(b) + d], v), (a, b, d, v) => a.cmp(Ice.__dword_ptr[R64(b) + d], v));
            MI("cmp qword", 4, (a, b, d, v) => a.cmp(__qword_ptr[Reg64(b) + d], v), (a, b, d, v) => a.cmp(Ice.__qword_ptr[R64(b) + d], v));
            MI("mov byte", 1, (a, b, d, v) => a.mov(__byte_ptr[Reg64(b) + d], v), (a, b, d, v) => a.mov(Ice.__byte_ptr[R64(b) + d], v));
            MI("mov word", 2, (a, b, d, v) => a.mov(__word_ptr[Reg64(b) + d], v), (a, b, d, v) => a.mov(Ice.__word_ptr[R64(b) + d], v));
            MI("mov dword", 4, (a, b, d, v) => a.mov(__dword_ptr[Reg64(b) + d], v), (a, b, d, v) => a.mov(Ice.__dword_ptr[R64(b) + d], v));
            MI("mov qword", 4, (a, b, d, v) => a.mov(__qword_ptr[Reg64(b) + d], v), (a, b, d, v) => a.mov(Ice.__qword_ptr[R64(b) + d], v));
        }

        #endregion

        #region Memory forms

        [Test]
        public void RegisterMemory_AreIcedsBytes()
        {
            RM("mov r64,m64", (a, r, b, d) => a.mov(Reg64(r), __qword_ptr[Reg64(b) + d]), (a, r, b, d) => a.mov(R64(r), Ice.__qword_ptr[R64(b) + d]));
            RM("mov r32,m32", (a, r, b, d) => a.mov(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.mov(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("mov m64,r64", (a, r, b, d) => a.mov(__qword_ptr[Reg64(b) + d], Reg64(r)), (a, r, b, d) => a.mov(Ice.__qword_ptr[R64(b) + d], R64(r)));
            RM("mov m32,r32", (a, r, b, d) => a.mov(__dword_ptr[Reg64(b) + d], Reg32(r)), (a, r, b, d) => a.mov(Ice.__dword_ptr[R64(b) + d], R32(r)));
            RM("mov m16,r16", (a, r, b, d) => a.mov(__word_ptr[Reg64(b) + d], Reg16(r)), (a, r, b, d) => a.mov(Ice.__word_ptr[R64(b) + d], R16(r)));
            RM("mov m8,r8", (a, r, b, d) => a.mov(__byte_ptr[Reg64(b) + d], Reg8(r)), (a, r, b, d) => a.mov(Ice.__byte_ptr[R64(b) + d], R8(r)));
            RM("add r64,m64", (a, r, b, d) => a.add(Reg64(r), __qword_ptr[Reg64(b) + d]), (a, r, b, d) => a.add(R64(r), Ice.__qword_ptr[R64(b) + d]));
            RM("add m64,r64", (a, r, b, d) => a.add(__qword_ptr[Reg64(b) + d], Reg64(r)), (a, r, b, d) => a.add(Ice.__qword_ptr[R64(b) + d], R64(r)));
            RM("cmp r64,m64", (a, r, b, d) => a.cmp(Reg64(r), __qword_ptr[Reg64(b) + d]), (a, r, b, d) => a.cmp(R64(r), Ice.__qword_ptr[R64(b) + d]));
            RM("cmp m64,r64", (a, r, b, d) => a.cmp(__qword_ptr[Reg64(b) + d], Reg64(r)), (a, r, b, d) => a.cmp(Ice.__qword_ptr[R64(b) + d], R64(r)));
            RM("lea", (a, r, b, d) => a.lea(Reg64(r), __[Reg64(b) + d]), (a, r, b, d) => a.lea(R64(r), Ice.__[R64(b) + d]));
            RM("movsxd r64,m32", (a, r, b, d) => a.movsxd(Reg64(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.movsxd(R64(r), Ice.__dword_ptr[R64(b) + d]));
            RM("movsx r64,m8", (a, r, b, d) => a.movsx(Reg64(r), __byte_ptr[Reg64(b) + d]), (a, r, b, d) => a.movsx(R64(r), Ice.__byte_ptr[R64(b) + d]));
            RM("movsx r64,m16", (a, r, b, d) => a.movsx(Reg64(r), __word_ptr[Reg64(b) + d]), (a, r, b, d) => a.movsx(R64(r), Ice.__word_ptr[R64(b) + d]));
            RM("movzx r32,m8", (a, r, b, d) => a.movzx(Reg32(r), __byte_ptr[Reg64(b) + d]), (a, r, b, d) => a.movzx(R32(r), Ice.__byte_ptr[R64(b) + d]));
            RM("movzx r32,m16", (a, r, b, d) => a.movzx(Reg32(r), __word_ptr[Reg64(b) + d]), (a, r, b, d) => a.movzx(R32(r), Ice.__word_ptr[R64(b) + d]));
            RM("add r32,m32", (a, r, b, d) => a.add(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.add(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("or r32,m32", (a, r, b, d) => a.or(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.or(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("and r32,m32", (a, r, b, d) => a.and(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.and(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("sub r32,m32", (a, r, b, d) => a.sub(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.sub(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("xor r32,m32", (a, r, b, d) => a.xor(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.xor(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("cmp r32,m32", (a, r, b, d) => a.cmp(Reg32(r), __dword_ptr[Reg64(b) + d]), (a, r, b, d) => a.cmp(R32(r), Ice.__dword_ptr[R64(b) + d]));
            RM("jmp m64", (a, r, b, d) => a.jmp(__qword_ptr[Reg64(b) + d]), (a, r, b, d) => a.jmp(Ice.__qword_ptr[R64(b) + d]));
            RM("inc m64", (a, r, b, d) => a.inc(__qword_ptr[Reg64(b) + d]), (a, r, b, d) => a.inc(Ice.__qword_ptr[R64(b) + d]));
            RM("inc m8", (a, r, b, d) => a.inc(__byte_ptr[Reg64(b) + d]), (a, r, b, d) => a.inc(Ice.__byte_ptr[R64(b) + d]));
        }

        // Every base with every index register and scale, for each way the assembler writes a memory operand.
        [Test]
        public void AScaledIndex_IsIcedsBytes()
        {
            int[] displacements = { 0, 1, -128, 128, int.MaxValue };
            for (int b = 0; b < 16; b++)
            {
                for (int x = 0; x < 16; x++)
                {
                    if (x == 4) continue;
                    for (int s = 1; s <= 8; s *= 2)
                    {
                        for (int i = 0; i < displacements.Length; i++)
                        {
                            int bb = b, xx = x, n = s, d = displacements[i];
                            string at = $"[{b}+{x}*{s}+{d}]";
                            AssemblerMemoryOperand Theirs(AssemblerMemoryOperandFactory of) => of[R64(bb) + R64(xx) * n + d];
                            Same("mov r9d," + at, a => a.mov(r9d, __dword_ptr[Reg64(bb) + Reg64(xx) * n + d]), a => a.mov(Ice.r9d, Theirs(Ice.__dword_ptr)));
                            Same("mov " + at + ",sil", a => a.mov(__byte_ptr[Reg64(bb) + Reg64(xx) * n + d], sil), a => a.mov(Theirs(Ice.__byte_ptr), Ice.sil));
                            Same("mov " + at + ",r9w", a => a.mov(__word_ptr[Reg64(bb) + Reg64(xx) * n + d], r9w), a => a.mov(Theirs(Ice.__word_ptr), Ice.r9w));
                            Same("movzx eax," + at, a => a.movzx(eax, __byte_ptr[Reg64(bb) + Reg64(xx) * n + d]), a => a.movzx(Ice.eax, Theirs(Ice.__byte_ptr)));
                            Same("cmp " + at + ",300", a => a.cmp(__dword_ptr[Reg64(bb) + Reg64(xx) * n + d], 300), a => a.cmp(Theirs(Ice.__dword_ptr), 300));
                            Same("mov " + at + ",5", a => a.mov(__qword_ptr[Reg64(bb) + Reg64(xx) * n + d], 5), a => a.mov(Theirs(Ice.__qword_ptr), 5));
                            Same("jmp " + at, a => a.jmp(__qword_ptr[Reg64(bb) + Reg64(xx) * n + d]), a => a.jmp(Theirs(Ice.__qword_ptr)));
                            Same("lea r13," + at, a => a.lea(r13, __[Reg64(bb) + Reg64(xx) * n + d]), a => a.lea(Ice.r13, Theirs(Ice.__)));
                        }
                    }
                }
            }
        }

        [Test]
        public void AnIndexThatCannotBeEncoded_IsRefused()
        {
            Assert.That(() => rsp * 1, Throws.ArgumentException);
            Assert.That(() => rax * 3, Throws.ArgumentException);
        }

        [Test]
        public void AMemoryOperandWithNoDisplacement_IsIcedsBytes()
        {
            for (int b = 0; b < 16; b++)
            {
                int bb = b;
                Same($"mov rax,[r{b}]", a => a.mov(rax, __qword_ptr[Reg64(bb)]), a => a.mov(Ice.rax, Ice.__qword_ptr[R64(bb)]));
            }
        }

        [Test]
        public void TheBasesThatNeedASibByteOrADisplacement_AreEncodedAsTheManualSays()
        {
            X64Assembler a = new X64Assembler();
            a.mov(rax, __qword_ptr[rsp]);
            a.mov(rax, __qword_ptr[r12]);
            a.mov(rax, __qword_ptr[rbp]);
            a.mov(rax, __qword_ptr[r13]);
            Assert.That(a.Assemble(), Is.EqualTo(new byte[]
            {
                0x48, 0x8B, 0x04, 0x24,          // rm 100: SIB 0x24 (no index, base rsp)
                0x49, 0x8B, 0x04, 0x24,          // the same with REX.B: base r12
                0x48, 0x8B, 0x45, 0x00,          // rm 101 at mod 00 is RIP-relative: mod 01, disp8 0
                0x49, 0x8B, 0x45, 0x00,          // the same with REX.B: base r13
            }));
        }

        [Test]
        public void TheByteRegistersFourToSeven_TakeARex_ToBeSplBplSilDil()
        {
            X64Assembler a = new X64Assembler();
            a.setb(spl);
            a.movzx(eax, dil);
            a.mov(__byte_ptr[rax], sil);
            Assert.That(a.Assemble(), Is.EqualTo(new byte[]
            {
                0x40, 0x0F, 0x92, 0xC4,          // without the 40 this is SETB ah
                0x40, 0x0F, 0xB6, 0xC7,          // MOVZX eax, dil (bh without it)
                0x40, 0x88, 0x30,                // MOV [rax], sil (dh without it)
            }));
        }

        #endregion

        #region Labels and the instruction count

        [Test]
        public void EveryJumpForm_IsIcedsLayout_ShortAndLong()
        {
            int[] gaps = { 0, 1, 120, 125, 126, 127, 128, 129, 130, 300 };
            for (int g = 0; g < gaps.Length; g++)
            {
                int gap = gaps[g];
                Same($"jumps over {gap}", a => Jumps(a, gap), a => Jumps(a, gap));
            }
        }

        [Test]
        public void TheInstructionCount_CountsEveryInstruction_JumpsIncluded()
        {
            X64Assembler a = new X64Assembler();
            X64Label to = a.CreateLabel();
            a.mov(rax, rcx);
            a.jne(to);
            a.Label(ref to);
            a.ret();
            Assert.That(a.InstructionCount, Is.EqualTo(3));
            a.Reset();
            Assert.That(a.InstructionCount, Is.EqualTo(0));
            Assert.That(a.Assemble(), Is.Empty, "Reset throws the code away");
        }

        [Test]
        public void AssembleWithALabel_GivesWhereTheLabelLanded()
        {
            X64Assembler a = new X64Assembler();
            X64Label skip = a.CreateLabel();
            X64Label at = a.CreateLabel();
            a.jmp(skip);                       // short: 2 bytes
            a.nop();
            a.Label(ref skip);
            a.Label(ref at);
            a.ret();
            byte[] code = a.Assemble(at, out int offset);
            Assert.That(offset, Is.EqualTo(3));
            Assert.That(code[offset], Is.EqualTo(0xC3));
        }

        [Test]
        public void AJumpToALabelThatIsNotPlaced_Throws()
        {
            X64Assembler a = new X64Assembler();
            X64Label nowhere = a.CreateLabel();
            a.jmp(nowhere);
            Assert.Throws<InvalidOperationException>(() => a.Assemble());
        }

        [Test]
        public void ALabelFromBeforeAReset_IsRefused()
        {
            X64Assembler a = new X64Assembler();
            X64Label old = a.CreateLabel();
            a.Reset();
            Assert.Throws<ArgumentException>(() => a.jmp(old));
        }

        [Test]
        public void ALabelPlacedTwice_IsRefused()
        {
            X64Assembler a = new X64Assembler();
            X64Label l = a.CreateLabel();
            a.Label(ref l);
            Assert.Throws<ArgumentException>(() => a.Label(ref l));
        }

        #endregion

        // Every jump form forward and back over gap NOPs, written the same way to either assembler.
        private static void Jumps(X64Assembler a, int gap)
        {
            X64Label back = a.CreateLabel();
            X64Label forward = a.CreateLabel();
            a.Label(ref back);
            a.ja(forward);
            a.jae(forward);
            a.jb(forward);
            a.je(forward);
            a.jz(forward);
            a.jne(forward);
            a.jnz(forward);
            a.jge(forward);
            a.jl(forward);
            a.jbe(forward);
            a.jg(forward);
            a.jle(forward);
            a.jo(forward);
            a.jno(forward);
            a.js(forward);
            a.jns(forward);
            for (int i = 0; i < gap; i++) a.nop();
            a.jmp(forward);
            a.jmp(back);
            a.jne(back);
            a.Label(ref forward);
            a.ret();
        }

        private static void Jumps(Assembler a, int gap)
        {
            Label back = a.CreateLabel();
            Label forward = a.CreateLabel();
            a.Label(ref back);
            a.ja(forward);
            a.jae(forward);
            a.jb(forward);
            a.je(forward);
            a.jz(forward);
            a.jne(forward);
            a.jnz(forward);
            a.jge(forward);
            a.jl(forward);
            a.jbe(forward);
            a.jg(forward);
            a.jle(forward);
            a.jo(forward);
            a.jno(forward);
            a.js(forward);
            a.jns(forward);
            for (int i = 0; i < gap; i++) a.nop();
            a.jmp(forward);
            a.jmp(back);
            a.jne(back);
            a.Label(ref forward);
            a.ret();
        }

        private static void RR(string name, MineRR mine, TheirsRR theirs)
        {
            for (int d = 0; d < 16; d++)
            {
                for (int s = 0; s < 16; s++)
                {
                    int dd = d, ss = s;
                    Same($"{name} {d},{s}", a => mine(a, dd, ss), a => theirs(a, dd, ss));
                }
            }
        }

        private static void R(string name, MineR mine, TheirsR theirs)
        {
            for (int r = 0; r < 16; r++)
            {
                int rr = r;
                Same($"{name} {r}", a => mine(a, rr), a => theirs(a, rr));
            }
        }

        private static void RI(string name, MineRI mine, TheirsRI theirs)
        {
            for (int r = 0; r < 16; r++)
            {
                for (int i = 0; i < s_immediates.Length; i++)
                {
                    int rr = r, v = s_immediates[i];
                    Same($"{name} {r},{v}", a => mine(a, rr, v), a => theirs(a, rr, v));
                }
            }
        }

        private static void RM(string name, MineRM mine, TheirsRM theirs)
        {
            for (int r = 0; r < 16; r++)
            {
                for (int b = 0; b < 16; b++)
                {
                    for (int i = 0; i < s_displacements.Length; i++)
                    {
                        int rr = r, bb = b, d = s_displacements[i];
                        Same($"{name} {r},[{b}{d:+0;-0}]", a => mine(a, rr, bb, d), a => theirs(a, rr, bb, d));
                    }
                }
            }
        }

        // Memory with an immediate: the immediates that fit the operand's size (a quadword takes a
        // signed 32-bit one, so 4 there).
        private static void MI(string name, int size, MineMI mine, TheirsMI theirs)
        {
            for (int b = 0; b < 16; b++)
            {
                for (int i = 0; i < s_displacements.Length; i++)
                {
                    for (int k = 0; k < s_immediates.Length; k++)
                    {
                        int v = s_immediates[k];
                        if (size == 1 && (v < sbyte.MinValue || v > byte.MaxValue)) continue;
                        if (size == 2 && (v < short.MinValue || v > ushort.MaxValue)) continue;
                        int bb = b, d = s_displacements[i];
                        Same($"{name} [{b}{d:+0;-0}],{v}", a => mine(a, bb, d, v), a => theirs(a, bb, d, v));
                    }
                }
            }
        }

        private static void Same(string what, Mine mine, Theirs theirs)
        {
            X64Assembler m = new X64Assembler();
            mine(m);
            byte[] ours = m.Assemble();

            Assembler t = new Assembler(64);
            theirs(t);
            MemoryStream stream = new MemoryStream();
            t.Assemble(new StreamCodeWriter(stream), 0);
            byte[] iced = stream.ToArray();

            if (ours.AsSpan().SequenceEqual(iced)) return;

            // A shorter form of the same instruction (an 8-bit immediate where Iced wrote a 32-bit
            // one): the same mnemonic and operands once decoded, immediates compared as the
            // sign-extended values they are.
            Instruction o = DecodeOne(ours, what, "ours");
            Instruction i = DecodeOne(iced, what, "Iced");
            string why = Differs(o, i);
            if (why != null) Assert.Fail($"{what}: ours {Convert.ToHexString(ours)} ({o}), Iced {Convert.ToHexString(iced)} ({i}): {why}");
            Assert.That(ours.Length, Is.LessThan(iced.Length), $"{what}: the same instruction in another form must be shorter, ours {Convert.ToHexString(ours)}, Iced {Convert.ToHexString(iced)}");
        }

        private static Instruction DecodeOne(byte[] code, string what, string whose)
        {
            Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(code));
            decoder.Decode(out Instruction instruction);
            if (instruction.IsInvalid || instruction.Length != code.Length) Assert.Fail($"{what}: {whose} {Convert.ToHexString(code)} is not one instruction");
            return instruction;
        }

        private static string Differs(Instruction o, Instruction i)
        {
            if (o.Mnemonic != i.Mnemonic) return "mnemonic";
            if (o.OpCount != i.OpCount) return "operand count";
            for (int k = 0; k < o.OpCount; k++)
            {
                OpKind ok = o.GetOpKind(k);
                OpKind ik = i.GetOpKind(k);
                if (ok == OpKind.Register || ik == OpKind.Register)
                {
                    if (ok != ik || o.GetOpRegister(k) != i.GetOpRegister(k)) return $"operand {k} register";
                }
                else if (ok == OpKind.Memory || ik == OpKind.Memory)
                {
                    if (ok != ik || o.MemoryBase != i.MemoryBase || o.MemoryIndex != i.MemoryIndex || o.MemoryDisplacement64 != i.MemoryDisplacement64 || o.MemorySize != i.MemorySize) return $"operand {k} memory";
                }
                else if ((o.GetImmediate(k) & Width(o)) != (i.GetImmediate(k) & Width(i)))
                {
                    return $"operand {k} immediate";
                }
            }
            return null!;
        }

        // The operation's width as a mask, from its first operand: an immediate counts only that far
        // (an 8-bit one sign-extended to 32 bits is the same value as the 32-bit one).
        private static ulong Width(Instruction x)
        {
            int bytes = x.Op0Kind == OpKind.Register ? x.Op0Register.GetSize() : x.MemorySize.GetSize();
            return bytes >= 8 ? ulong.MaxValue : (1UL << (bytes * 8)) - 1;
        }

        // What a register holds after a decoded MOV r, imm: a 32-bit destination zero-extends, a
        // 64-bit one takes the (sign-extended) immediate.
        private static ulong Loaded(Instruction m, out Register full)
        {
            Register r = m.Op0Register;
            full = r.GetFullRegister();
            ulong v = m.GetImmediate(1);
            return r.GetSize() == 4 ? (uint)v : v;
        }

        private static AssemblerRegister64 R64(int n) => new AssemblerRegister64(Register.RAX + n);

        private static AssemblerRegister32 R32(int n) => new AssemblerRegister32(Register.EAX + n);

        private static AssemblerRegister16 R16(int n) => new AssemblerRegister16(Register.AX + n);

        private static AssemblerRegister8 R8(int n) => new AssemblerRegister8(n < 4 ? Register.AL + n : n < 8 ? Register.SPL + (n - 4) : Register.R8L + (n - 8));
    }
}
