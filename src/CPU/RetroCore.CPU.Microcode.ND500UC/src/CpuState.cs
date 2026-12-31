//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The microengine state: microprogram counter, the 4-word sequencer stack, the
    /// condition-select latch and the micro status flags.
    /// </summary>
    /// <remarks>
    /// Mutable struct with public fields per the CPU hot-path rules.
    /// <para><b>Condition model (guide ND-05.012.01 §9)</b></para>
    /// SET latches the COND field into <see cref="CondSelected"/>. A later C,SEQ tests
    /// the SELECTED condition evaluated against the machine state as it stands at the
    /// START of the testing word - i.e. "result from previous micro instruction
    /// affecting selected condition" (§9.2). The micro status flags below are updated
    /// by EVERY ALU cycle, which is what makes the compute-in-word-N /
    /// test-in-word-N+1 pipeline of the real microcode work (e.g. the IDLE loop's
    /// chained S2 bit tests at 011015-011020).
    /// </remarks>
    public struct CpuState
    {
        /// <summary>
        /// The microprogram counter: control-store address of the word to execute
        /// next, 0..8191.
        /// </summary>
        public ushort Mpc;

        /// <summary>
        /// Sequencer stack word 1 (top - the return address POPRET/JMPSTK jump to).
        /// </summary>
        public ushort Stack1;

        /// <summary>
        /// True while a JMPREL's transfer is in flight - i.e. the word about to
        /// execute is that JMPREL's delay slot.
        /// </summary>
        /// <remarks>
        /// JMPREL has a ONE-WORD DELAY SLOT: the word at Mpc+1 executes before the
        /// transfer to Mpc+1+CAR. See <see cref="Sequencer"/>'s JMPREL case for the
        /// evidence. Holding the target here rather than branching immediately is
        /// what lets that slot word run.
        /// </remarks>
        public bool RelJumpPending;

        /// <summary>
        /// The control-store address a pending JMPREL will transfer to once its
        /// delay slot has executed. Only meaningful while
        /// <see cref="RelJumpPending"/> is true.
        /// </summary>
        public ushort RelJumpTarget;

        /// <summary>
        /// The hardware branch register: the control store address the microprogram would have gone to
        /// when the hardware broke in. HBRET goes there. See <see cref="ND500UC.HardwareBranch"/>.
        /// </summary>
        public ushort HardwareBranch;


        /// <summary>
        /// Sequencer stack word 2.
        /// </summary>
        public ushort Stack2;

        /// <summary>
        /// Sequencer stack word 3.
        /// </summary>
        public ushort Stack3;

        /// <summary>
        /// Sequencer stack word 4 (bottom; POP duplicates it into itself, PUSH loses it).
        /// </summary>
        public ushort Stack4;

        /// <summary>
        /// The currently SELECTED test condition (5-bit COND code), latched by SET.
        /// 0 until the first SET - the real microcode never tests before selecting.
        /// </summary>
        public byte CondSelected;

        /// <summary>
        /// Micro status: last ALU result was zero (within the word's data-type width).
        /// Tested by COND,MZRO.
        /// </summary>
        public bool MZro;

        /// <summary>
        /// Micro status: sign bit of the last ALU result (within the data-type width).
        /// Tested by COND,MSGN.
        /// </summary>
        public bool MSgn;

        /// <summary>
        /// Micro status: carry out of the last arithmetic ALU operation. Tested by
        /// COND,MCRY; feeds CRY,MISTAT.
        /// </summary>
        public bool MCry;

        /// <summary>
        /// Micro status: ODD parity of the last ALU result within the data-type
        /// width (an odd number of one bits). Tested by COND,PARITY (700B,
        /// "PARITY OF ALU OUTPUT"). Added 2026-09-02 for SSPAR's even/odd arms
        /// (004657B/004664B `ALU,ADIR A,DATA D,AL#34 TYP,BY COND,PARITY SET`, then
        /// a C,ALU word that flips bit 7 when the condition holds).
        /// </summary>
        public bool MPar;

        /// <summary>
        /// Micro status: signed overflow of the last arithmetic ALU operation. Tested
        /// by COND,MOVFL.
        /// </summary>
        public bool MOvfl;

        // (The K flag is NOT engine state: milestone 7 moved it into S1 bit 8
        // (Registers.S1K) where the microcode itself homes it - SETK/CLRK write
        // it via K,ONE/K,ZRO AND via ALU BM#10 -> S1, and the context tables
        // save/restore it inside the S1 slot. See Registers.S1K.)

        /// <summary>
        /// Saved condition 1 (CSAVE target; tested by COND,SAVC1).
        /// </summary>
        public bool SavC1;

        /// <summary>
        /// Saved condition 2 (CSAVE pushes SavC1 here; tested by COND,SAVC2).
        /// </summary>
        public bool SavC2;

        /// <summary>
        /// Milestone 9: a JMPMAP stalled on a FAULTED instruction decode (the
        /// real hardware waits for the missing map output). The deferred
        /// instruction-failure trap force (S2 bit 8) fires at the next tick -
        /// see the force gate in <see cref="CpuND500UC.Tick"/>.
        /// </summary>
        public bool JmpmapStalled;

        /// <summary>
        /// W,XD holds the clock (flip-flop 17F, 5107 sheet 4). No word is run until the start pulse or the master clear.
        /// </summary>
        public bool ClockStopped;

        /// <summary>
        /// The start pulse has let the clock go, and the word with W,XD is to be run.
        /// </summary>
        public bool StartPulseSeen;

        /// <summary>
        /// The time the microprogram has run since the master clear, in nanoseconds: the sum of the lengths of its words.
        /// </summary>
        public long Nanoseconds;
    }
}
