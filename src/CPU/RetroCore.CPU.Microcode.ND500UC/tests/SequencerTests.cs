//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Validates the sequencer against the guide §8 rules and the Appendix A code
    /// decomposition (stack bits 2-1: 00=PUSH 01=LOAD 10=POP 11=HOLD).
    /// </summary>
    [TestFixture]
    public class SequencerTests
    {
        /// <summary>
        /// NEXT (357B) takes current + 1 with the stack held.
        /// </summary>
        [Test]
        public void Next_TakesCurrentPlusOne_HoldsStack()
        {
            CpuState s = new CpuState { Mpc = 0x100, Stack1 = 0x42 };
            ushort next = Sequencer.Step(ref s, Sequencer.CodeNext, 0x1234);
            Assert.That(next, Is.EqualTo((ushort)0x101));
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x42), "HOLD leaves the stack alone");
        }

        /// <summary>
        /// JMP (307B) takes the CSA_ADDRESS field with the stack held.
        /// </summary>
        [Test]
        public void Jmp_TakesCsaAddress()
        {
            CpuState s = new CpuState { Mpc = 0x100 };
            Assert.That(Sequencer.Step(ref s, Sequencer.CodeJmp, 0x198), Is.EqualTo((ushort)0x198));
        }

        /// <summary>
        /// JMPNS/JSR (301B) jumps AND pushes current + 1 - the init path's subroutine
        /// call form (the stack bits 00 = PUSH, the appendix-proven oddity).
        /// </summary>
        [Test]
        public void JmpNs_Pushes_ReturnAddress()
        {
            CpuState s = new CpuState { Mpc = 0x198, Stack1 = 0xAA, Stack2 = 0xBB, Stack3 = 0xCC, Stack4 = 0xDD };
            ushort next = Sequencer.Step(ref s, Sequencer.CodeJmpNs, 0x19A);
            Assert.That(next, Is.EqualTo((ushort)0x19A));
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x199), "pushed return = current + 1");
            Assert.That(s.Stack2, Is.EqualTo((ushort)0xAA));
            Assert.That(s.Stack3, Is.EqualTo((ushort)0xBB));
            Assert.That(s.Stack4, Is.EqualTo((ushort)0xCC), "word 4 lost");
        }

        /// <summary>
        /// POPRET (365B) returns to stack word 1 and pops - and the target is read
        /// BEFORE the pop, so the popped address is the one jumped to. Word 4
        /// duplicates into itself on POP (guide §8.1).
        /// </summary>
        [Test]
        public void PopRet_Returns_ThenPops()
        {
            CpuState s = new CpuState { Mpc = 0x1F5, Stack1 = 0x279, Stack2 = 0x199, Stack3 = 0x33, Stack4 = 0x44 };
            ushort next = Sequencer.Step(ref s, Sequencer.CodePopRet, 0);
            Assert.That(next, Is.EqualTo((ushort)0x279), "jump target = pre-pop word 1");
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x199));
            Assert.That(s.Stack2, Is.EqualTo((ushort)0x33));
            Assert.That(s.Stack3, Is.EqualTo((ushort)0x44));
            Assert.That(s.Stack4, Is.EqualTo((ushort)0x44), "word 4 duplicated into itself");
        }

        /// <summary>
        /// JMPSTK/NOPOPRET (367B) jumps to word 1 WITHOUT popping.
        /// </summary>
        [Test]
        public void JmpStk_Returns_WithoutPop()
        {
            CpuState s = new CpuState { Mpc = 0x10, Stack1 = 0x279, Stack2 = 0x199 };
            ushort next = Sequencer.Step(ref s, Sequencer.CodeJmpStk, 0);
            Assert.That(next, Is.EqualTo((ushort)0x279));
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x279), "stack held");
        }

        /// <summary>
        /// REP (377B) repeats the current instruction - the F,REP scratch-clear loop
        /// of the init path depends on it.
        /// </summary>
        [Test]
        public void Rep_Repeats_CurrentAddress()
        {
            CpuState s = new CpuState { Mpc = 0x10EC };
            Assert.That(Sequencer.Step(ref s, Sequencer.CodeRep, 0), Is.EqualTo((ushort)0x10EC));
        }

        /// <summary>
        /// JMPNS + LOAD (303B) replaces stack word 1 with current + 1 without
        /// shifting - the guide's change-return-address idiom.
        /// </summary>
        [Test]
        public void JmpNs_WithLoad_ReplacesWord1()
        {
            CpuState s = new CpuState { Mpc = 0x50, Stack1 = 0x11, Stack2 = 0x22 };
            ushort next = Sequencer.Step(ref s, 0xC3, 0x60);    // 303B = JMPNS + LOAD
            Assert.That(next, Is.EqualTo((ushort)0x60));
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x51));
            Assert.That(s.Stack2, Is.EqualTo((ushort)0x22), "LOAD does not shift");
        }

        /// <summary>
        /// JMPMAP throws NotImplementedException (opcode-map dispatch is not modeled
        /// in milestone 1) with the octal code in the message.
        /// </summary>
        [Test]
        public void JmpMap_Throws_NotImplemented()
        {
            Assert.That(() =>
            {
                CpuState s = new CpuState { Mpc = 0x2 };
                Sequencer.Step(ref s, Sequencer.CodeJmpMap, 0);
            }, Throws.InstanceOf<NotImplementedException>().With.Message.Contains("JMPMAP"));
        }

        /// <summary>
        /// An all-zero SEQ field (a word with no sequence mnemonic - never produced
        /// by the assembler) throws instead of guessing.
        /// </summary>
        [Test]
        public void UnknownCode_Throws()
        {
            Assert.That(() =>
            {
                CpuState s = new CpuState();
                Sequencer.Step(ref s, 0, 0);
            }, Throws.InstanceOf<NotImplementedException>());
        }
    }
}
