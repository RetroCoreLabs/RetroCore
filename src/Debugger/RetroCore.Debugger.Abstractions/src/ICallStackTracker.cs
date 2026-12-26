//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Records call / return events observed during CPU execution so debuggers can
    /// render a stack trace and support STEP OUT. Invoked by the CPU's instruction
    /// handlers for <c>CALL</c>-like and <c>RET</c>-like opcodes (identified by
    /// <see cref="InstructionMetadataAttribute"/>).
    ///
    /// Hot-path policy: when no tracker is attached, the CPU performs a single
    /// null-check per CALL/RET instruction — not per cycle, and not per ALU
    /// instruction. Implementations should keep <see cref="OnCall"/> / <see cref="OnReturn"/>
    /// themselves O(1).
    /// </summary>
    public interface ICallStackTracker
    {
        /// <summary>Number of frames currently on the tracked stack.</summary>
        int Depth { get; }

        /// <summary>
        /// Record that a CALL-like instruction at <paramref name="callerPc"/> transferred
        /// control to <paramref name="targetPc"/>, with the caller's return address at
        /// <paramref name="returnPc"/>.
        /// </summary>
        void OnCall(uint callerPc, uint targetPc, uint returnPc);

        /// <summary>
        /// Record that a RET-like instruction returned to <paramref name="toPc"/>.
        /// Tracker pops its top frame (with some tolerance for unbalanced call/return —
        /// e.g., after stack pointer manipulation).
        /// </summary>
        void OnReturn(uint toPc);

        /// <summary>
        /// Record a CALL-like instruction on a CPU whose return address lives in memory on a stack
        /// that grows DOWN (6809, 6502, Z80, 68K, x86), together with the address of the return
        /// address on that stack.
        /// </summary>
        /// <remarks>
        /// <para>A frame is only real while its return address is still on the stack. Guest code
        /// often leaves a subroutine without a return instruction: it moves the stack pointer up
        /// past the return address (6809 <c>LEAS 2,S</c>, <c>LDS #top</c> on a restart) and jumps.
        /// A tracker that only counts calls and returns keeps such a frame for ever. Dragon 32
        /// Chuckie Egg piled up 67,876 of them, and the debugger hung building a row for each.</para>
        /// <para>Knowing where each return address sits lets the tracker drop exactly the frames
        /// the stack pointer has moved above: when a new call stores its return address at
        /// <paramref name="returnSlot"/>, every tracked frame whose slot is at or below that
        /// address has already been popped or overwritten by the guest.</para>
        /// <para>The default implementation ignores <paramref name="returnSlot"/> and records the
        /// call through <see cref="OnCall"/>. That is the documented behaviour for a tracker that
        /// keeps no stack model, such as a test recorder.</para>
        /// </remarks>
        /// <param name="callerPc">
        /// The address of the call instruction.
        /// </param>
        /// <param name="targetPc">
        /// The address the call transferred control to.
        /// </param>
        /// <param name="returnPc">
        /// The return address the call pushed.
        /// </param>
        /// <param name="returnSlot">
        /// The lowest memory address of the pushed return address on the stack.
        /// </param>
        void OnCallOnStack(uint callerPc, uint targetPc, uint returnPc, uint returnSlot)
        {
            OnCall(callerPc, targetPc, returnPc);
        }

        /// <summary>
        /// Record a RET-like instruction on a CPU whose stack grows DOWN in memory, together with
        /// the stack pointer after the return address was pulled.
        /// </summary>
        /// <remarks>
        /// <para>Every tracked frame whose return-address slot now lies below
        /// <paramref name="stackPointer"/> is no longer on the stack and is dropped. That pops the
        /// returning frame itself and any frames the guest abandoned by moving the stack pointer.</para>
        /// <para>The default implementation ignores <paramref name="stackPointer"/> and records the
        /// return through <see cref="OnReturn"/>.</para>
        /// </remarks>
        /// <param name="toPc">
        /// The address execution returned to.
        /// </param>
        /// <param name="stackPointer">
        /// The stack pointer after the return address was pulled.
        /// </param>
        void OnReturnFromStack(uint toPc, uint stackPointer)
        {
            OnReturn(toPc);
        }

        /// <summary>Clear the tracked stack — typically called on CPU reset.</summary>
        void Clear();

        /// <summary>
        /// Snapshot the current stack as a list of caller PCs, deepest frame last.
        /// Allocates — used by debugger UI refreshes, not by the CPU hot path.
        /// </summary>
        IReadOnlyList<uint> GetFrames();

        /// <summary>
        /// Return PC of the deepest tracked frame — where execution would
        /// resume on RET / RTS / RTI. Used by the debugger to implement
        /// <c>stepOut</c> (install a one-shot breakpoint at this PC, then
        /// continue). Returns <see langword="null"/> when no frames are tracked,
        /// or when the implementation does not carry return-PC information
        /// (e.g. the minimal <c>DapCallStackTracker</c> which stores only
        /// caller-PCs for stack-trace rendering).
        /// </summary>
        /// <returns>The deepest frame's return PC, or <see langword="null"/> when stepOut isn't possible.</returns>
        uint? GetStepOutTarget();
    }
}
