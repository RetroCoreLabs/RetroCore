//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The microprogram sequencer: next-address selection and the 4-deep stack.
    /// </summary>
    /// <remarks>
    /// Implements ND-05.022.1 chapter 7 (see <c>docs\TICK-MODEL.md</c> for the flattened
    /// model):
    ///  - sequence and stack control are SEPARATE: RETURN uses the top of stack as next
    ///    address but does NOT pop (section 7.3.1 rule 5); unwinding is RETURN + POP.
    ///  - conditional sequencing (COND_SEQ) picks the true or false field; INVSEQ inverts
    ///    the tested condition; only the CHOSEN path's stack op is applied (on a
    ///    conditional break the hardware leaves the stack per the taken route, 7.3.5).
    ///  - sequence type encodings: 0=JMP 1=JMPREL 2=RETURN 3=NEXT;
    ///    stack encodings: 0=HOLD 1=POP 2=LOAD 3=PUSH.
    /// The JMPREL relative operand (vector) is passed in by the caller; its exact source
    /// (MIC,VECT) is wired when the dispatch paths are implemented (TICK-MODEL.md [OPEN]).
    /// </remarks>
    public static class Sequencer
    {
        /// <summary>
        /// Sequence type JMP: next address is the word's ABS_ADDR field.
        /// </summary>
        public const int TypeJmp = 0;

        /// <summary>
        /// Sequence type JMPREL: next address is ABS_ADDR plus the vector operand.
        /// </summary>
        public const int TypeJmpRel = 1;

        /// <summary>
        /// Sequence type RETURN: next address is the top of the sequencer stack (no pop).
        /// </summary>
        public const int TypeReturn = 2;

        /// <summary>
        /// Sequence type NEXT: next address is the current address + 1.
        /// </summary>
        public const int TypeNext = 3;

        /// <summary>
        /// Stack op HOLD: leave the stack unchanged.
        /// </summary>
        public const int StackHold = 0;

        /// <summary>
        /// Stack op POP: shift up; word 4 is duplicated into itself.
        /// </summary>
        public const int StackPop = 1;

        /// <summary>
        /// Stack op LOAD: word 1 := current address + 1; the rest unchanged.
        /// </summary>
        public const int StackLoad = 2;

        /// <summary>
        /// Stack op PUSH: shift down (word 4 lost); word 1 := current address + 1.
        /// </summary>
        public const int StackPush = 3;

        /// <summary>
        /// Executes the sequencer phase of one microword: applies the chosen path's stack
        /// operation and returns the next microprogram address.
        /// </summary>
        /// <param name="state">
        /// The microengine state; <see cref="CpuState.Mpc"/> is the address of the word
        /// being executed and the stack words are updated in place.
        /// </param>
        /// <param name="word">
        /// The decoded microword.
        /// </param>
        /// <param name="condition">
        /// The evaluated test condition (TESTOBJ result) BEFORE the INVSEQ inversion.
        /// Ignored when the word does not use conditional sequencing.
        /// </param>
        /// <param name="vector">
        /// The relative operand for JMPREL (vectored dispatch); 0 when not vectoring.
        /// </param>
        /// <returns>
        /// The next microprogram address (not yet stored into <see cref="CpuState.Mpc"/>;
        /// the caller commits it after EXUC sneak handling).
        /// </returns>
        public static ushort Step(ref CpuState state, in Microword word, bool condition, int vector)
        {
            int seqType;
            int stackOp;
            if (word.CondSeq != 0)
            {
                // INVSEQ inverts the tested condition so the common path can stay on the
                // TRUE (predicted) route (ND-05.022.1 section 7.2).
                bool takeTrue = condition ^ (word.InvSeq != 0);
                if (takeTrue)
                {
                    seqType = word.SeqTrueType;
                    stackOp = word.SeqTrueStack;
                }
                else
                {
                    seqType = word.SeqFalseType;
                    stackOp = word.SeqFalseStack;
                }
            }
            else
            {
                // Unconditional: the TRUE field is the main instruction (7.3.1 rule 1).
                seqType = word.SeqTrueType;
                stackOp = word.SeqTrueStack;
            }

            // Stack first: LOAD/PUSH store current address + 1 (7.1), and RETURN reads the
            // stack top as it was BEFORE this word's own stack op on real hardware (the
            // stack is not stable until the following instruction, so microcode never
            // combines RETURN with a same-word LOAD/PUSH it depends on). Reading the
            // return address before applying the op preserves the RETURN + POP unwind
            // idiom (address = pre-pop top).
            ushort returnAddress = state.Stack1;
            ApplyStackOp(ref state, stackOp);

            switch (seqType)
            {
                case TypeJmp:
                    return word.AbsAddr;
                case TypeJmpRel:
                    return (ushort)((word.AbsAddr + vector) & (ControlStore.WordCount - 1));
                case TypeReturn:
                    return returnAddress;
                default:
                    return (ushort)((state.Mpc + 1) & (ControlStore.WordCount - 1));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyStackOp(ref CpuState state, int stackOp)
        {
            switch (stackOp)
            {
                case StackHold:
                    break;
                case StackPop:
                    state.Stack1 = state.Stack2;
                    state.Stack2 = state.Stack3;
                    state.Stack3 = state.Stack4;
                    // Word 4 is duplicated into itself (ND-05.022.1 section 7.1).
                    break;
                case StackLoad:
                    state.Stack1 = (ushort)(state.Mpc + 1);
                    break;
                case StackPush:
                    state.Stack4 = state.Stack3;
                    state.Stack3 = state.Stack2;
                    state.Stack2 = state.Stack1;
                    state.Stack1 = (ushort)(state.Mpc + 1);
                    break;
            }
        }
    }
}
