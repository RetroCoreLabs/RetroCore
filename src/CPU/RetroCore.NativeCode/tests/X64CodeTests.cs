//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 64 and IA-32 Architectures Software Developer's Manual, Volume 2: JMP rel8 (EB cb) and
//   rel32 (E9 cd), Jcc rel8 (70+cc cb) and rel32 (0F 80+cc cd), NOP (90), RET (C3). Every
//   expected byte below is worked out from those encodings by hand.
//

using System;
using NUnit.Framework;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// <see cref="X64Code.Assemble(X64Assembler)"/> lays the jumps out itself: short when the target
    /// is in reach, long otherwise, with the right condition and distance both ways.
    /// </summary>
    [TestFixture]
    public unsafe class X64CodeTests
    {
        [Test]
        public void AJumpForwardInReach_IsShort_AndLandsOnItsLabel()
        {
            X64Assembler a = new X64Assembler();
            X64Label to = a.CreateLabel();
            a.jmp(to);
            for (int i = 0; i < 10; i++) a.nop();
            a.Label(ref to);
            a.ret();

            byte[] code = X64Code.Assemble(a);

            Assert.That(code.Length, Is.EqualTo(2 + 10 + 1));
            Assert.That(code[0], Is.EqualTo(0xEB), "JMP rel8");
            Assert.That(code[1], Is.EqualTo(10), "past the ten NOPs");
            Assert.That(code[12], Is.EqualTo(0xC3), "the label is the RET");
        }

        [Test]
        public void AJumpForwardOutOfShortReach_IsLong()
        {
            X64Assembler a = new X64Assembler();
            X64Label to = a.CreateLabel();
            a.jmp(to);
            for (int i = 0; i < 200; i++) a.nop();
            a.Label(ref to);
            a.ret();

            byte[] code = X64Code.Assemble(a);

            Assert.That(code.Length, Is.EqualTo(5 + 200 + 1));
            Assert.That(code[0], Is.EqualTo(0xE9), "JMP rel32");
            Assert.That(BitConverter.ToInt32(code, 1), Is.EqualTo(200));
        }

        [Test]
        public void AJumpBackward_GetsANegativeDistanceFromItsOwnEnd()
        {
            X64Assembler a = new X64Assembler();
            X64Label back = a.CreateLabel();
            a.Label(ref back);
            a.nop();
            a.nop();
            a.jmp(back);

            byte[] code = X64Code.Assemble(a);

            Assert.That(code, Is.EqualTo(new byte[] { 0x90, 0x90, 0xEB, 0xFC }), "from the jump's end at 4 back to 0");
        }

        [Test]
        public void TheShortReach_EndsAt127Forward()
        {
            Assert.That(JumpOver(127)[0], Is.EqualTo(0xEB), "127 bytes on: short");
            Assert.That(JumpOver(128)[0], Is.EqualTo(0xE9), "128 bytes on does not fit a signed byte: long");
        }

        [TestCase(0, 0x74, TestName = "JE")]
        [TestCase(1, 0x75, TestName = "JNE")]
        [TestCase(2, 0x7C, TestName = "JL")]
        [TestCase(3, 0x7D, TestName = "JGE")]
        [TestCase(4, 0x72, TestName = "JB")]
        [TestCase(5, 0x73, TestName = "JAE")]
        [TestCase(6, 0x77, TestName = "JA")]
        [TestCase(7, 0x76, TestName = "JBE")]
        [TestCase(8, 0x7F, TestName = "JG")]
        [TestCase(9, 0x7E, TestName = "JLE")]
        public void AConditionalJump_KeepsItsCondition_ShortAndLong(int which, int shortOpcode)
        {
            byte[] near = ConditionalOver(which, 3);
            Assert.That(near[0], Is.EqualTo(shortOpcode), "short form");
            Assert.That(near[1], Is.EqualTo(3));

            byte[] far = ConditionalOver(which, 300);
            Assert.That(far[0], Is.EqualTo(0x0F), "long form");
            Assert.That(far[1], Is.EqualTo(shortOpcode + 0x10), "0F 80+cc");
            Assert.That(BitConverter.ToInt32(far, 2), Is.EqualTo(300));
        }

        [Test]
        public void TheLabelAsked_IsWhereItLanded()
        {
            X64Assembler a = new X64Assembler();
            X64Label skip = a.CreateLabel();
            X64Label asked = a.CreateLabel();
            a.jmp(skip);
            a.mov(rax, 0x1122_3344_5566_7788);       // 10 bytes
            a.Label(ref skip);
            a.nop();
            a.Label(ref asked);
            a.ret();

            byte[] code = X64Code.Assemble(a, asked, out int offset);

            Assert.That(offset, Is.EqualTo(2 + 10 + 1));
            Assert.That(code[offset], Is.EqualTo(0xC3));
        }

        [Test]
        public void OffsetOf_GivesEveryLabelWhereItLanded_AfterTheJumpsAreLaidOut()
        {
            X64Assembler a = new X64Assembler();
            X64Label skip = a.CreateLabel();
            X64Label middle = a.CreateLabel();
            X64Label end = a.CreateLabel();
            a.jmp(skip);                             // short: 2 bytes
            a.Label(ref middle);
            a.mov(rax, 0x1122_3344_5566_7788);       // 10 bytes
            a.Label(ref skip);
            a.ret();
            a.Label(ref end);

            byte[] code = X64Code.Assemble(a);

            Assert.That(a.OffsetOf(middle), Is.EqualTo(2));
            Assert.That(a.OffsetOf(skip), Is.EqualTo(12));
            Assert.That(a.OffsetOf(end), Is.EqualTo(code.Length));
        }

        [Test]
        public void OffsetOf_BeforeAnyLayout_OrForALabelNotPlaced_Throws()
        {
            X64Assembler a = new X64Assembler();
            X64Label placed = a.CreateLabel();
            X64Label notPlaced = a.CreateLabel();
            a.Label(ref placed);
            a.ret();
            Assert.Throws<InvalidOperationException>(() => a.OffsetOf(placed), "nothing laid out yet");
            X64Code.Assemble(a);
            Assert.Throws<InvalidOperationException>(() => a.OffsetOf(notPlaced));
            a.nop();
            X64Label late = a.CreateLabel();
            a.Label(ref late);
            Assert.Throws<InvalidOperationException>(() => a.OffsetOf(late), "placed after the layout");
        }

        [Test]
        public void AJumpToALabelNeverPlaced_Throws()
        {
            X64Assembler a = new X64Assembler();
            X64Label nowhere = a.CreateLabel();
            a.jmp(nowhere);
            a.ret();
            Assert.Throws<InvalidOperationException>(() => X64Code.Assemble(a));
        }

        [Test]
        public void ALoopWithALongJumpBack_Runs()
        {
            if (!ExecutableMemory.IsSupported) Assert.Fail("generated code runs only on x86-64 Windows and Linux; this host is neither");
            // rax = n + (n - 1) + ... + 1, n the second argument, with 300 NOPs in the loop so the
            // jump back is long.
            X64Reg64 n = X64Code.SecondArgument;
            X64Assembler a = new X64Assembler();
            X64Label loop = a.CreateLabel();
            a.xor(eax, eax);
            a.Label(ref loop);
            a.add(rax, n);
            for (int i = 0; i < 300; i++) a.nop();
            a.dec(n);
            a.jne(loop);
            a.ret();
            byte[] code = X64Code.Assemble(a);
            using ExecutableMemory memory = new ExecutableMemory(4096);
            nint at = memory.Write(code);

            long sum = ((delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)at)(null, 10);

            Assert.That(sum, Is.EqualTo(55));
        }

        // JMP over `nops` NOPs to a RET.
        private static byte[] JumpOver(int nops)
        {
            X64Assembler a = new X64Assembler();
            X64Label to = a.CreateLabel();
            a.jmp(to);
            for (int i = 0; i < nops; i++) a.nop();
            a.Label(ref to);
            a.ret();
            return X64Code.Assemble(a);
        }

        // One conditional jump (by `which`, in the order of the test cases) over `nops` NOPs.
        private static byte[] ConditionalOver(int which, int nops)
        {
            X64Assembler a = new X64Assembler();
            X64Label to = a.CreateLabel();
            switch (which)
            {
                case 0: a.je(to); break;
                case 1: a.jne(to); break;
                case 2: a.jl(to); break;
                case 3: a.jge(to); break;
                case 4: a.jb(to); break;
                case 5: a.jae(to); break;
                case 6: a.ja(to); break;
                case 7: a.jbe(to); break;
                case 8: a.jg(to); break;
                default: a.jle(to); break;
            }
            for (int i = 0; i < nops; i++) a.nop();
            a.Label(ref to);
            a.ret();
            return X64Code.Assemble(a);
        }
    }
}
