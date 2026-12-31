//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using static RetroCore.NativeCode.X64Registers;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// An <see cref="X64Block"/> written with an assembler that already made a block gives the same
    /// code as one written with a new assembler.
    /// </summary>
    [TestFixture]
    public class X64BlockTests
    {
        [Test]
        public void AReusedAssembler_GivesTheSameCode_AsANewOne()
        {
            byte[] fresh = MakeBlock(new X64Assembler(), 0x2000);

            X64Assembler reused = new X64Assembler();
            byte[] other = MakeBlock(reused, 0x9000);   // a different block first, its labels too
            byte[] again = MakeBlock(reused, 0x2000);

            Assert.That(other, Is.Not.EqualTo(fresh), "the first block on the reused assembler is a different one");
            Assert.That(again, Is.EqualTo(fresh), "nothing of the first block is left in the second");
        }

        [Test]
        public unsafe void AnExitSite_StoresWhereItIs_AndOncePatched_JumpsStraightToItsTarget()
        {
            if (!ExecutableMemory.IsSupported) Assert.Fail("generated code runs only on x86-64 Windows and Linux; this host is neither");
            using ExecutableMemory memory = new ExecutableMemory(4096);
            JitBlockCache cache = new JitBlockCache(1024);
            const int Pc = 0, Site = 8;
            X64Block block = new X64Block(Pc, cache, 0, 0, new X64Assembler());
            block.UseExitSites(Site);
            X64Label head = block.Asm.CreateLabel();
            block.Begin();
            block.Head(ref head, 0x1000, 1);
            block.Asm.jmp(block.ChainTo(0x1040));
            byte[] code = block.Finish(out _);
            Assert.That(block.SiteCount, Is.EqualTo(1));

            // The target: code that returns 99 (mov eax, 99 / ret), written first.
            nint target = memory.Write(new byte[] { 0xB8, 99, 0, 0, 0, 0xC3 });
            nint at = memory.NextAddress(code.Length);
            block.FillSites(code, at, memory.Start);
            Assert.That(memory.Write(code), Is.EqualTo(at));

            long* state = stackalloc long[4];
            state[0] = 0;
            state[1] = 0;
            delegate* unmanaged[SuppressGCTransition]<byte*, long, long> run = (delegate* unmanaged[SuppressGCTransition]<byte*, long, long>)at;
            Assert.That(run((byte*)state, 10), Is.EqualTo(1), "one instruction ran, then the exit left");
            Assert.That(state[0], Is.EqualTo(0x1040), "the exit left with PC at its target");
            int site = (int)state[1];
            Assert.That(site, Is.GreaterThan(0), "the exit stored where its site is");

            Span<byte> jump = stackalloc byte[5];
            X64Block.JumpTo(memory.Start + site, target, jump);
            memory.Patch(memory.Start + site, jump);
            state[0] = 0;
            state[1] = 0;
            Assert.That(run((byte*)state, 10), Is.EqualTo(99), "the patched site went straight to the target");
            Assert.That(state[1], Is.EqualTo(0L), "and stored nothing");
        }

        [Test]
        public void JumpTo_OutOfReach_Throws()
        {
            byte[] jump = new byte[5];
            Assert.Throws<ArgumentOutOfRangeException>(() => X64Block.JumpTo(0, unchecked((nint)0x1_0000_0000L), jump));
            X64Block.JumpTo(0x1000, 0x1010, jump);
            Assert.That(jump, Is.EqualTo(new byte[] { 0xE9, 0x0B, 0, 0, 0 }));
        }

        // A block of two segments and two exits, so the code holds labels and jumps that a
        // left-over label or instruction would change.
        private static byte[] MakeBlock(X64Assembler assembler, ulong pc)
        {
            X64Block block = new X64Block(8, null, 0, 0, assembler);
            X64Assembler a = block.Asm;
            X64Label first = a.CreateLabel();
            X64Label second = a.CreateLabel();
            block.Begin();
            block.Head(ref first, pc, 2);
            a.mov(rax, __qword_ptr[X64Block.State + 16]);
            a.test(rax, rax);
            a.jz(block.ExitTo(pc + 8));
            a.add(__qword_ptr[X64Block.State + 24], rax);
            block.Head(ref second, pc + 8, 1);
            a.jmp(block.ExitTo(pc + 12));
            return block.Finish();
        }
    }
}
