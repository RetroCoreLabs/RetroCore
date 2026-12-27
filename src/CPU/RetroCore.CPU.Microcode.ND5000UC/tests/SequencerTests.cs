//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Validates the sequencer against the ND-05.022.1 chapter 7 rules: stack ops,
    /// RETURN-without-pop, conditional path selection with INVSEQ, and the RETURN + POP
    /// unwind idiom from the manual's own example.
    /// </summary>
    [TestFixture]
    public class SequencerTests
    {
        /// <summary>
        /// Builds a decoded word with the given sequencer fields via raw bit insertion,
        /// so the test exercises the same decode path as real microcode.
        /// </summary>
        private static Microword Word(
            int trueType, int trueStack, int falseType = 0, int falseStack = 0,
            int condSeq = 0, int invSeq = 0, int absAddr = 0)
        {
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 68, 67, (ulong)trueType);
            Bits128.Insert(ref hi, ref lo, 66, 65, (ulong)trueStack);
            Bits128.Insert(ref hi, ref lo, 64, 63, (ulong)falseType);
            Bits128.Insert(ref hi, ref lo, 62, 61, (ulong)falseStack);
            Bits128.Insert(ref hi, ref lo, 69, 69, (ulong)condSeq);
            Bits128.Insert(ref hi, ref lo, 60, 60, (ulong)invSeq);
            Bits128.Insert(ref hi, ref lo, 31, 16, (ulong)absAddr);
            return new Microword(hi, lo);
        }

        /// <summary>
        /// JMP takes the ABS_ADDR field; NEXT takes current + 1.
        /// </summary>
        [Test]
        public void Jmp_And_Next_ComputeTargets()
        {
            CpuState s = new CpuState { Mpc = 0x100 };

            Microword jmp = Word(Sequencer.TypeJmp, Sequencer.StackHold, absAddr: 0x1E58);
            Assert.That(Sequencer.Step(ref s, in jmp, condition: false, vector: 0),
                Is.EqualTo((ushort)0x1E58));

            Microword next = Word(Sequencer.TypeNext, Sequencer.StackHold);
            Assert.That(Sequencer.Step(ref s, in next, condition: false, vector: 0),
                Is.EqualTo((ushort)0x101));
        }

        /// <summary>
        /// JMPREL adds the vector operand to ABS_ADDR (the MICFU dispatch pattern).
        /// </summary>
        [Test]
        public void JmpRel_AddsVector()
        {
            CpuState s = new CpuState { Mpc = 0 };
            Microword w = Word(Sequencer.TypeJmpRel, Sequencer.StackHold, absAddr: 0x1A94);
            Assert.That(Sequencer.Step(ref s, in w, condition: false, vector: 0x13),
                Is.EqualTo((ushort)(0x1A94 + 0x13)));
        }

        /// <summary>
        /// PUSH stores current + 1 and shifts down; RETURN uses the top WITHOUT popping
        /// (ND-05.022.1 section 7.3.1 rule 5), so two consecutive RETURN+HOLD words both
        /// see the same address.
        /// </summary>
        [Test]
        public void Return_DoesNotPop()
        {
            CpuState s = new CpuState { Mpc = 0x200 };
            Microword push = Word(Sequencer.TypeNext, Sequencer.StackPush);
            Sequencer.Step(ref s, in push, condition: false, vector: 0);
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x201));

            s.Mpc = 0x300;
            Microword ret = Word(Sequencer.TypeReturn, Sequencer.StackHold);
            Assert.That(Sequencer.Step(ref s, in ret, condition: false, vector: 0),
                Is.EqualTo((ushort)0x201));
            Assert.That(Sequencer.Step(ref s, in ret, condition: false, vector: 0),
                Is.EqualTo((ushort)0x201), "RETURN must not consume the stack");
        }

        /// <summary>
        /// The RETURN + POP unwind idiom: the return address is the pre-pop top, and the
        /// stack shifts up with word 4 duplicated (section 7.1).
        /// </summary>
        [Test]
        public void ReturnPlusPop_UnwindsWithPrePopTop()
        {
            CpuState s = new CpuState
            {
                Mpc = 0x400,
                Stack1 = 0xAAA,
                Stack2 = 0xBBB,
                Stack3 = 0xCCC,
                Stack4 = 0xDDD,
            };

            Microword retPop = Word(Sequencer.TypeReturn, Sequencer.StackPop);
            ushort target = Sequencer.Step(ref s, in retPop, condition: false, vector: 0);

            Assert.That(target, Is.EqualTo((ushort)0xAAA), "return address = pre-pop top");
            Assert.That(s.Stack1, Is.EqualTo((ushort)0xBBB));
            Assert.That(s.Stack2, Is.EqualTo((ushort)0xCCC));
            Assert.That(s.Stack3, Is.EqualTo((ushort)0xDDD));
            Assert.That(s.Stack4, Is.EqualTo((ushort)0xDDD), "word 4 duplicated into itself");
        }

        /// <summary>
        /// LOAD replaces word 1 only (the manual's "change return address" example, ch 7
        /// example d).
        /// </summary>
        [Test]
        public void Load_ReplacesTopOnly()
        {
            CpuState s = new CpuState
            {
                Mpc = 0x500,
                Stack1 = 0x111,
                Stack2 = 0x222,
            };
            Microword load = Word(Sequencer.TypeNext, Sequencer.StackLoad);
            Sequencer.Step(ref s, in load, condition: false, vector: 0);
            Assert.That(s.Stack1, Is.EqualTo((ushort)0x501));
            Assert.That(s.Stack2, Is.EqualTo((ushort)0x222), "rest of stack unchanged");
        }

        /// <summary>
        /// Conditional sequencing picks the true path on (condition XOR INVSEQ) and applies
        /// ONLY the chosen path's stack op (section 7.3.5 rule 3: stack follows the taken
        /// route).
        /// </summary>
        [Test]
        public void ConditionalSequence_PicksPathAndStackTogether()
        {
            // True path: JMP 0x1000 + HOLD. False path: NEXT + PUSH.
            Microword w = Word(
                Sequencer.TypeJmp, Sequencer.StackHold,
                Sequencer.TypeNext, Sequencer.StackPush,
                condSeq: 1, absAddr: 0x1000);

            CpuState sTrue = new CpuState { Mpc = 0x600 };
            Assert.That(Sequencer.Step(ref sTrue, in w, condition: true, vector: 0),
                Is.EqualTo((ushort)0x1000));
            Assert.That(sTrue.Stack1, Is.EqualTo((ushort)0), "true path held the stack");

            CpuState sFalse = new CpuState { Mpc = 0x600 };
            Assert.That(Sequencer.Step(ref sFalse, in w, condition: false, vector: 0),
                Is.EqualTo((ushort)0x601));
            Assert.That(sFalse.Stack1, Is.EqualTo((ushort)0x601), "false path pushed");
        }

        /// <summary>
        /// INVSEQ swaps which condition state takes the true path (keeps JMP on the common
        /// route - the polarity that decoded the IDLE loop correctly).
        /// </summary>
        [Test]
        public void InvSeq_InvertsConditionSelection()
        {
            Microword w = Word(
                Sequencer.TypeJmp, Sequencer.StackHold,
                Sequencer.TypeNext, Sequencer.StackHold,
                condSeq: 1, invSeq: 1, absAddr: 0x2000);

            CpuState s = new CpuState { Mpc = 0x700 };
            // condition true + INVSEQ -> false path (NEXT).
            Assert.That(Sequencer.Step(ref s, in w, condition: true, vector: 0),
                Is.EqualTo((ushort)0x701));
            // condition false + INVSEQ -> true path (JMP).
            Assert.That(Sequencer.Step(ref s, in w, condition: false, vector: 0),
                Is.EqualTo((ushort)0x2000));
        }

        /// <summary>
        /// An unconditional word uses the TRUE field regardless of the condition input.
        /// </summary>
        [Test]
        public void Unconditional_IgnoresCondition()
        {
            Microword w = Word(
                Sequencer.TypeJmp, Sequencer.StackHold,
                Sequencer.TypeNext, Sequencer.StackPush,
                condSeq: 0, absAddr: 0x3000);
            CpuState s = new CpuState { Mpc = 0x800 };
            Assert.That(Sequencer.Step(ref s, in w, condition: false, vector: 0),
                Is.EqualTo((ushort)0x3000));
            Assert.That(s.Stack1, Is.EqualTo((ushort)0), "false-field stack op not applied");
        }
    }
}
