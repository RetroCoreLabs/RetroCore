//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// Hot-path microengine state: the microprogram counter and the 4-deep sequencer stack.
    /// </summary>
    /// <remarks>
    /// Mutable struct with public fields per the CPU hot-path rules. Pipeline-visible
    /// semantics are documented in <c>docs\TICK-MODEL.md</c> (from ND-05.022.1 chapter 7):
    /// the stack ops operate on <see cref="Stack1"/>..<see cref="Stack4"/> and RETURN reads
    /// <see cref="Stack1"/> without popping. The ADACT EA latch lives in
    /// <see cref="Registers.LatchedEa"/> (it is also readable as A,DAC,XFER).
    /// </remarks>
    public struct CpuState
    {
        /// <summary>
        /// The microprogram counter (current control-store address, 0-16383).
        /// </summary>
        public ushort Mpc;

        /// <summary>
        /// Sequencer stack word 1 (top of stack; the RETURN address source).
        /// </summary>
        public ushort Stack1;

        /// <summary>
        /// Sequencer stack word 2.
        /// </summary>
        public ushort Stack2;

        /// <summary>
        /// Sequencer stack word 3.
        /// </summary>
        public ushort Stack3;

        /// <summary>
        /// Sequencer stack word 4 (bottom; duplicated into itself on POP).
        /// </summary>
        public ushort Stack4;

        /// <summary>
        /// Nonzero when the microprogram has executed a STOP word.
        /// </summary>
        public int Stopped;

        /// <summary>
        /// True between a memory READ executed with modus bit 12 (PLOCK, "semaphore access")
        /// set and the microprogram's next memory WRITE - the hardware's test-and-set cycle:
        /// "the memory is locked between the read and write cycles to guarantee that only one
        /// process reserves a free semaphore" (ND-05.020.01 ch. 5, Shared Memory; modus bit
        /// table: bit 12 PLOCK = semaphore access). The B30's LOCK_COM1 @0o25457-0o25467 saves
        /// MOD, ORs 0o10040 (PLOCK + DISDC) into it, reads X5SEM, restores MOD, then writes
        /// (read value | 0xFF00) back. A host that interleaves another bus master (the ND-100,
        /// the C# servicer) between that read and write breaks the semaphore: on the octobus
        /// ladder the ND-100's SUNLOCK (STZTX 0) landed inside the window and the microcode's
        /// stale write-back put 0xFFFF over it, so nobody owned X5SEM and every later
        /// ACTIVATE -> LOCK_QUE spun (ND5000UC run663-665, 2026-09-08). The station keeps
        /// ticking the microprogram while this is set instead of ending its slice.
        /// </summary>
        public bool MemoryLockHeld;
    }
}
