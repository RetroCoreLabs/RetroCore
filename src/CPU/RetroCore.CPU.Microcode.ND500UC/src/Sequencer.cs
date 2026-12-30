//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The classic ND-500 microprogram sequencer (board 5004): next-address selection
    /// and the 4-word stack.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The 8-bit SEQ_TRUE/SEQ_FALSE field is a composite proven by the Appendix A
    /// mnemonic rows (ND-30.013.02 / ND500-MNEMONIC-VALUES.md). Decomposition,
    /// verified against every printed sequence mnemonic:
    /// </para>
    /// <list type="bullet">
    /// <item>bits 2-1 = STACK operation: 00=PUSH, 01=LOAD, 10=POP, 11=HOLD. This is
    ///   why the bare `PUSH` mnemonic contributes no bits, why `JSR`/`JMPNS` (301B)
    ///   push, and why `POPRET` (365B) pops - the appendix rows prove it
    ///   (FIELD-EXTRACTION-NOTES.md "stack 00 = PUSH").</item>
    /// <item>the remaining bits (7-3 and 0) select the next-address source. Masking
    ///   the stack bits out (code &amp; F9 hex) groups the mnemonics exactly:
    ///   NEXT/NEXTNS -&gt; E9, JMP/JSR -&gt; C1, JMPMAP/JSRMAP -&gt; 81, JMPCAR -&gt; A1,
    ///   JMPREL -&gt; E8, REP -&gt; F9, JMPSTK/POPRET/NOPOPRET -&gt; F1, HBRET -&gt; 41,
    ///   JMPWA -&gt; 61.</item>
    /// </list>
    /// <para>
    /// Stack semantics per guide ND-05.012.01 §8.1: LOAD replaces word 1 with current
    /// address + 1; PUSH shifts down and stores current + 1 (word 4 lost); POP shifts
    /// up (word 4 duplicated into itself). POPRET/JMPSTK read word 1 as the target
    /// BEFORE this word's own stack operation is applied.
    /// </para>
    /// <para>
    /// JMPREL is real since milestone 2 (CAR-relative dispatch - the MICFU function
    /// table; see the case comment for the pinning). JMPMAP/JSRMAP are real since
    /// milestone 3a: the caller passes the opcode-map output (the reconstructed
    /// <see cref="DispatchMap500"/> table via <see cref="Prefetch500.MapEntry"/>) and
    /// the sequencer selects it as the next CSA - "jump to map address, i.e., start
    /// of next macro instruction" (guide §8.2). HBRET goes to the
    /// hardware branch register (<see cref="HardwareBranch"/>). JMPCAR and JMPWA still throw
    /// <see cref="NotImplementedException"/> until the units that feed them
    /// (CAR-as-absolute routing, 5015 WA) are modeled -
    /// real-microcode runs surface what is missing; never guess silently.
    /// </para>
    /// </remarks>
    public static class Sequencer
    {
        /// <summary>SEQ code NEXT (357B): next word, stack HOLD.</summary>
        public const int CodeNext = 0xEF;

        /// <summary>SEQ code NEXTNS (351B): next word, separate stack control (default PUSH).</summary>
        public const int CodeNextNs = 0xE9;

        /// <summary>SEQ code JMP (307B): jump to CSA_ADDRESS, stack HOLD.</summary>
        public const int CodeJmp = 0xC7;

        /// <summary>SEQ code JMPNS / JSR (301B): jump to CSA_ADDRESS with stack PUSH (subroutine call).</summary>
        public const int CodeJmpNs = 0xC1;

        /// <summary>SEQ code JMPMAP (207B): jump to the opcode-map address (macro dispatch).</summary>
        public const int CodeJmpMap = 0x87;

        /// <summary>HBRET (107B): back to the word that a hardware branch interrupted.</summary>
        public const int CodeHbRet = 0x47;

        /// <summary>SEQ code POPRET (365B): jump to stack word 1, stack POP (subroutine return).</summary>
        public const int CodePopRet = 0xF5;

        /// <summary>SEQ code JMPSTK / NOPOPRET (367B): jump to stack word 1, stack HOLD.</summary>
        public const int CodeJmpStk = 0xF7;

        /// <summary>SEQ code REP (377B): repeat the current micro instruction.</summary>
        public const int CodeRep = 0xFF;

        /// <summary>SEQ code JMPREL (356B): jump relative via the computed address register.</summary>
        public const int CodeJmpRel = 0xEE;

        /// <summary>Stack operation PUSH (bits 2-1 = 00).</summary>
        public const int StackPush = 0;

        /// <summary>Stack operation LOAD (bits 2-1 = 01).</summary>
        public const int StackLoad = 1;

        /// <summary>Stack operation POP (bits 2-1 = 10).</summary>
        public const int StackPop = 2;

        /// <summary>Stack operation HOLD (bits 2-1 = 11).</summary>
        public const int StackHold = 3;

        /// <summary>
        /// Executes the sequencer phase of one microword: applies the stack operation
        /// encoded in the chosen path's SEQ code and returns the next microprogram
        /// address.
        /// </summary>
        /// <param name="state">
        /// The microengine state; <see cref="CpuState.Mpc"/> is the address of the
        /// word being executed and the stack words are updated in place.
        /// </param>
        /// <param name="seqCode">
        /// The 8-bit SEQ_TRUE or SEQ_FALSE composite code (whichever path the
        /// condition selected).
        /// </param>
        /// <param name="csaAddress">
        /// The word's CSA_ADDRESS field (bits 29-16) - the jump target for
        /// JMP/JMPNS.
        /// </param>
        /// <param name="car">
        /// The computed address register (D,CAR) - the JMPREL displacement.
        /// </param>
        /// <param name="mapAddress">
        /// The opcode-map output (the entry address of the prefetched macro
        /// instruction, from <see cref="Prefetch500.MapEntry"/>), or -1 when no
        /// valid map output exists - a JMPMAP/JSRMAP then throws.
        /// </param>
        /// <returns>
        /// The next microprogram address (the caller stores it into
        /// <see cref="CpuState.Mpc"/>).
        /// </returns>
        /// <exception cref="NotImplementedException">
        /// Thrown for sequence sources this milestone does not model (JMPMAP, JMPCAR,
        /// JMPREL, JMPWA) and for unrecognized codes, with the octal code and
        /// control-store address in the message.
        /// </exception>
        public static ushort Step(ref CpuState state, int seqCode, ushort csaAddress, uint car = 0, int mapAddress = -1)
        {
            // Target of stack-addressed jumps is read BEFORE this word's own stack
            // operation: POPRET = "jump to word 1" + POP, and the pop must not eat the
            // address it is about to use.
            ushort stackTop = state.Stack1;

            // A JMPREL from the PREVIOUS word leaves its transfer in flight, which
            // makes THIS word its delay slot (see the JMPREL case below). Take the
            // flag down now and re-apply the target at the bottom.
            bool inRelDelaySlot = state.RelJumpPending;
            ushort relTarget = state.RelJumpTarget;
            state.RelJumpPending = false;

            ApplyStackOp(ref state, (seqCode >> 1) & 3);

            // Mask the stack bits (2-1) out: the rest selects the next-address source.
            int sourceKey = seqCode & 0xF9;
            ushort next = Select(ref state, seqCode, sourceKey, csaAddress, car, mapAddress, stackTop);

            // The delay slot has now run. If it fell through to Mpc+1 (all but one
            // slot in this store is a plain NEXT), the JMPREL's transfer takes over.
            if (inRelDelaySlot && next == ((state.Mpc + 1) & (ControlStore.WordCount - 1)))
            {
                return relTarget;
            }
            return next;
        }

        /// <summary>
        /// The next-address source select proper - everything except the JMPREL
        /// delay-slot bookkeeping <see cref="Step"/> wraps around it.
        /// </summary>
        private static ushort Select(ref CpuState state, int seqCode, int sourceKey,
            ushort csaAddress, uint car, int mapAddress, ushort stackTop)
        {
            switch (sourceKey)
            {
                case CodeNextNs:                    // NEXT (357B) and NEXTNS (351B)
                    return (ushort)((state.Mpc + 1) & (ControlStore.WordCount - 1));

                case CodeJmpNs:                     // JMP (307B) and JMPNS/JSR (301B)
                    return (ushort)(csaAddress & (ControlStore.WordCount - 1));

                case CodeJmpStk & 0xF9:             // JMPSTK/NOPOPRET (367B), POPRET (365B)
                    return stackTop;

                case CodeRep & 0xF9:                // REP (377B): re-execute this word
                    return state.Mpc;

                case CodeJmpMap & 0xF9:             // JMPMAP (207B) / JSRMAP (201B)
                    // Opcode-map dispatch: the next CSA is the map PROM output for
                    // the macro instruction the prefetch has already fetched (the
                    // canonical instruction terminator `JMPMAP PRF,EOP SLOW2` and
                    // the start-path dispatch 011401 `JMPMAP PRF,PCONT SLOW2`).
                    // The PROM is reconstructed - DispatchMap500 - and the caller
                    // reads it through the prefetch AFTER the word's PRF command
                    // ran, so a same-word PRF,EOP dispatches the NEXT instruction.
                    if (mapAddress < 0)
                    {
                        throw new NotImplementedException(
                            $"SEQ JMPMAP/JSRMAP (code {Convert.ToString(seqCode, 8)}B) at CS {Convert.ToString(state.Mpc, 8)}B: no valid opcode-map output (prefetch not started or cleared)");
                    }
                    return (ushort)(mapAddress & (ControlStore.WordCount - 1));

                case CodeJmpRel & 0xF9:             // JMPREL (356B): CAR-relative dispatch
                    // Target = current address + 1 + CAR. INFERRED but triple-pinned
                    // by CONT-STORE-10611: (1) the MICFU dispatch loads CAR := MICFU
                    // (007632) and JMPRELs at 007635 with CSA = 0 into the table the
                    // integration doc §8 places at 007636+fn ("verified three
                    // independent ways") - 007636 IS 007635+1; (2) fn 1 must land on
                    // 007637 (JMP 011430, the version answer SINTRAN verifies);
                    // (3) the same base-is-next-word idiom repeats at 010360/010361
                    // (CAR := AL#23+1, JMPREL, table at 010362+).
                    //
                    // AND IT HAS A ONE-WORD DELAY SLOT: the word at Mpc+1 executes
                    // BEFORE the transfer, so the dispatch table effectively starts
                    // at Mpc+2 and Mpc+1 is free for work the microcoder wants done
                    // on every arm. Measured 2026-09-04 - the target arithmetic
                    // above is UNCHANGED, only the slot was being skipped:
                    //
                    //  * All 21 JMPREL sites in this store have an orphan (no
                    //    predecessor) at Mpc+1. 8 of the 21 hold the bare filler
                    //    `ALU,A-1 A,A#0/A,AM#0` with no destination - which appears
                    //    at Mpc+1 for ZERO of 2229 plain JMPs, ZERO of 876 JSRs,
                    //    ZERO of 150 JMPSTKs, 231 JMPMAPs and 316 POPRETs. A NOP
                    //    that occurs only after JMPREL is a delay-slot filler.
                    //  * Every CAR loader feeding a JMPREL adds one (`ALU,A+1 ...
                    //    D,CAR`, or `A+B B,BM#0`), so CAR >= 1 and Mpc+1 is never
                    //    itself a table target. The slot is free BY DESIGN.
                    //  * 004270-004274 cannot be read any other way: 004270 sets
                    //    CAR := AM#20+1 for an index of 0..3; 004271 (the JMPREL)
                    //    pre-loads `AL#21 := AL#1`, the LOW half for case 1; the
                    //    slot 004272 pre-loads `AM#21 := AM#0`, the HIGH half for
                    //    case 0; and the arms 004273/004274 each supply the other
                    //    half of their own pair. Case 0's high half comes ONLY from
                    //    the slot. Same split-pair idiom at 005665/005666 and
                    //    006542/006543 (AM#n := LARG at the JMPREL word, AL#n := 0
                    //    in the slot - a 64-bit constant straddling the jump).
                    //  * The arctangent proves it arithmetically. 006202/006204
                    //    load +1/5 and -1/3; 006206-006211 build
                    //    z^4/5 - z^2/3 in AM#11; 006216 (the JMPREL) makes
                    //    AM#31 := AM#11 + 1.0 = 1 - z^2/3 + z^4/5; and the slot
                    //    006217 is `AM#31 := AM#31 * AM#33` = z - z^3/3 + z^5/5 =
                    //    atan(z) - the Taylor series' closing multiply by z.
                    //    Skipping it left the polynomial value ~1.0 standing, which
                    //    is EXACTLY the +/-1.0 offset ATAN and ATAN2 carried.
                    //
                    // The slot's own sequencer field: 20 of the 21 slots are plain
                    // NEXT, so honouring the pending target on fall-through is
                    // exact for them. The one exception, 005243B, carries a
                    // `COND,PDONE` retry `F,JMP 005240`; a real delay slot would
                    // ignore that, but we let the slot's own branch win when it
                    // takes one, because losing a prefetch-not-done retry is the
                    // more expensive way to be wrong. If that arm ever proves dead,
                    // simplify this to an unconditional override.
                    state.RelJumpPending = true;
                    state.RelJumpTarget = (ushort)((state.Mpc + 1 + car) & (ControlStore.WordCount - 1));
                    return (ushort)((state.Mpc + 1) & (ControlStore.WordCount - 1));

                case 0xA1:                          // JMPCAR (247B)
                    throw new NotImplementedException(
                        $"SEQ JMPCAR (code {Convert.ToString(seqCode, 8)}B) at CS {Convert.ToString(state.Mpc, 8)}B: computed address register jump not modeled yet");

                case 0x41:                          // HBRET (107B)
                    return state.HardwareBranch;

                case 0x61:                          // JMPWA (147B)
                    throw new NotImplementedException(
                        $"SEQ JMPWA (code {Convert.ToString(seqCode, 8)}B) at CS {Convert.ToString(state.Mpc, 8)}B: 5015 write-address register not modeled yet");

                default:
                    throw new NotImplementedException(
                        $"Unknown SEQ code {Convert.ToString(seqCode, 8)}B at CS {Convert.ToString(state.Mpc, 8)}B");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyStackOp(ref CpuState state, int stackOp)
        {
            switch (stackOp)
            {
                case StackPush:
                    // Word 4 is lost (guide §8.1).
                    state.Stack4 = state.Stack3;
                    state.Stack3 = state.Stack2;
                    state.Stack2 = state.Stack1;
                    state.Stack1 = (ushort)((state.Mpc + 1) & (ControlStore.WordCount - 1));
                    break;
                case StackLoad:
                    // Word 1 := current address + 1; the rest unchanged.
                    state.Stack1 = (ushort)((state.Mpc + 1) & (ControlStore.WordCount - 1));
                    break;
                case StackPop:
                    // Shift up; word 4 duplicated into itself (guide §8.1).
                    state.Stack1 = state.Stack2;
                    state.Stack2 = state.Stack3;
                    state.Stack3 = state.Stack4;
                    break;
                default:
                    // HOLD: leave the stack unchanged.
                    break;
            }
        }
    }
}
