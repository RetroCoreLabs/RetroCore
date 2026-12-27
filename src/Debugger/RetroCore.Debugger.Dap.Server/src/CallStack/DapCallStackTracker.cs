//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;

namespace RetroCore.Debugger.Dap.Server.CallStack
{
    /// <summary>
    /// Simple in-memory call stack tracker. Pushes on CALL-like instructions,
    /// pops on RET-like instructions; tolerates unbalanced flows (stack pointer
    /// manipulation, setjmp / longjmp) by clamping <see cref="OnReturn"/> on
    /// empty rather than throwing.
    /// </summary>
    /// <remarks>
    /// <para>When the CPU reports where each return address sits on its stack
    /// (<see cref="OnCallOnStack"/> / <see cref="OnReturnFromStack"/>), a frame is kept
    /// only while its return address is still on the stack. That is what the hardware
    /// does: once the stack pointer has moved above a return address, the subroutine is
    /// gone whether or not a return instruction ran. Without this, a guest that leaves
    /// subroutines by moving S (Dragon 32 Chuckie Egg) grew this list by tens of
    /// thousands of frames, and the debugger window hung building a row for each.</para>
    /// <para>Frames recorded through the plain <see cref="OnCall"/> carry no slot and
    /// are only removed by <see cref="OnReturn"/>, as before.</para>
    /// </remarks>
    public sealed class DapCallStackTracker : ICallStackTracker
    {
        /// <summary>Marks a frame whose return-address slot is not known.</summary>
        private const long NoSlot = -1;

        private readonly List<uint> _frames = new List<uint>(32);

        /// <summary>
        /// The return-address slot of each frame in <see cref="_frames"/>, same index, or
        /// <see cref="NoSlot"/>. Kept as a parallel list so <see cref="GetFrames"/> can keep
        /// handing out the caller-PC list without copying.
        /// </summary>
        private readonly List<long> _slots = new List<long>(32);

        /// <summary>
        /// The return address of each frame in <see cref="_frames"/>, same index: where the
        /// CPU said the subroutine comes back to. "Step out" stops there.
        /// </summary>
        private readonly List<uint> _returns = new List<uint>(32);

        /// <inheritdoc/>
        public int Depth => _frames.Count;

        /// <inheritdoc/>
        public void OnCall(uint callerPc, uint targetPc, uint returnPc)
        {
            _frames.Add(callerPc);
            _slots.Add(NoSlot);
            _returns.Add(returnPc);
        }

        /// <inheritdoc/>
        public void OnCallOnStack(uint callerPc, uint targetPc, uint returnPc, uint returnSlot)
        {
            // The new return address was just written at returnSlot. Any tracked frame whose
            // return address sat at or below that address has been popped or overwritten.
            DropFramesBelow((long)returnSlot + 1);
            _frames.Add(callerPc);
            _slots.Add(returnSlot);
            _returns.Add(returnPc);
        }

        /// <inheritdoc/>
        public void OnReturn(uint toPc)
        {
            if (_frames.Count > 0)
            {
                _frames.RemoveAt(_frames.Count - 1);
                _slots.RemoveAt(_slots.Count - 1);
                _returns.RemoveAt(_returns.Count - 1);
            }
        }

        /// <inheritdoc/>
        public void OnReturnFromStack(uint toPc, uint stackPointer)
        {
            // A frame recorded without a slot cannot be judged by the stack pointer; treat this
            // return the way the plain path does.
            int top = _frames.Count - 1;
            if (top >= 0 && _slots[top] == NoSlot)
            {
                OnReturn(toPc);
                return;
            }

            DropFramesBelow(stackPointer);
        }

        /// <inheritdoc/>
        public void Clear()
        {
            _frames.Clear();
            _slots.Clear();
            _returns.Clear();
        }

        /// <inheritdoc/>
        public IReadOnlyList<uint> GetFrames() => _frames;

        /// <inheritdoc/>
        /// <remarks>
        /// The return address of the deepest frame, as the CPU reported it with the call; null
        /// when no call is tracked. (Until 2026-12-28 this tracker kept caller addresses only and
        /// always answered null, so "step out" had a target only when a test had put the
        /// <c>RetroCore.Debugger.Symbols.CallStackTracker</c> on the CPU.) The address is the
        /// one recorded at the call: a subroutine that changes its return address on the way
        /// comes back somewhere else, and the stop is then not reached.
        /// </remarks>
        public uint? GetStepOutTarget() => _returns.Count == 0 ? null : _returns[_returns.Count - 1];

        /// <summary>
        /// Drop frames from the top of the stack while their return address lies below
        /// <paramref name="limit"/>, i.e. above the stack pointer on a stack that grows down.
        /// </summary>
        /// <remarks>
        /// Frames are ordered deepest last, and on a down-growing stack a deeper frame's slot is
        /// lower, so the dead frames are always a run at the top. The walk stops at the first
        /// frame still on the stack, or at a frame with no slot.
        /// </remarks>
        /// <param name="limit">
        /// The lowest address still on the stack.
        /// </param>
        private void DropFramesBelow(long limit)
        {
            int top = _frames.Count - 1;
            while (top >= 0)
            {
                long slot = _slots[top];
                if (slot == NoSlot || slot >= limit)
                {
                    break;
                }

                top--;
            }

            int remove = _frames.Count - 1 - top;
            if (remove > 0)
            {
                _frames.RemoveRange(top + 1, remove);
                _slots.RemoveRange(top + 1, remove);
                _returns.RemoveRange(top + 1, remove);
            }
        }
    }
}
