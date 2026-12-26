//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Debugger.Symbols
{
    /// <summary>
    /// Default <see cref="ICallStackTracker"/> implementation. Records
    /// call / return events the CPU reports from its <c>CALL</c>-like and
    /// <c>RET</c>-like instruction handlers; the debugger then renders the
    /// tracked frames as a stack trace and uses the top frame's return PC
    /// for STEP OUT.
    /// </summary>
    /// <remarks>
    /// <para>Architecture-agnostic by design: the CPU resolves call-site
    /// PC, target PC, and return PC according to its own ISA semantics
    /// (stack-based push for x86 / 68K / 6502 / Z80, link-register copy
    /// for ND-100 / RISC-V) and hands the resulting three PCs in via
    /// <see cref="OnCall"/>. The tracker carries no architecture detail.</para>
    /// <para>Return-PC matching is forgiving — if <see cref="OnReturn"/>
    /// is called with a <c>toPc</c> that doesn't match the top frame's
    /// return PC (e.g. the guest manipulated the stack directly, or a
    /// co-routine swap re-entered through a different path), the tracker
    /// walks down the frame stack looking for a match.
    /// If no frame matches it pops the top frame anyway — better to drift
    /// than to keep an unwinnable stale frame around.</para>
    /// <para>Function-name resolution is lazy through the optional
    /// <see cref="ISymbolProvider"/> handed to the constructor — names are
    /// looked up once at <see cref="OnCall"/> and cached on the frame.
    /// Replacing the symbol provider mid-session does not retroactively
    /// rename existing frames; only frames pushed after the swap pick up
    /// the new names.</para>
    /// <para>Thread-safety: an internal lock protects every read and
    /// write. The CPU hot path calls <see cref="OnCall"/> /
    /// <see cref="OnReturn"/> at most once per executed CALL/RET, not per
    /// cycle — lock contention is negligible. The lock matters because
    /// the DAP server can pull the frame list while the CPU thread is
    /// still pushing / popping.</para>
    /// </remarks>
    public sealed class CallStackTracker : ICallStackTracker
    {
        private readonly List<CallStackFrame> _frames = new List<CallStackFrame>();
        private readonly object _lock = new object();
        private ISymbolProvider? _symbolProvider;

        /// <summary>Construct a tracker with no symbol provider — frames have no <see cref="CallStackFrame.FunctionName"/>.</summary>
        public CallStackTracker()
        {
        }

        /// <summary>Construct a tracker that resolves function names through <paramref name="symbolProvider"/>.</summary>
        /// <param name="symbolProvider">Symbol provider for name resolution. May be <see langword="null"/> — equivalent to the no-argument constructor.</param>
        public CallStackTracker(ISymbolProvider? symbolProvider)
        {
            _symbolProvider = symbolProvider;
        }

        /// <summary>
        /// Swap the symbol provider used for name resolution on subsequent
        /// <see cref="OnCall"/> calls. Existing frames keep their resolved
        /// names — only newly pushed frames pick up the new provider.
        /// </summary>
        /// <param name="symbolProvider">New provider, or <see langword="null"/> to disable name resolution.</param>
        public void SetSymbolProvider(ISymbolProvider? symbolProvider)
        {
            lock (_lock) _symbolProvider = symbolProvider;
        }

        /// <inheritdoc/>
        public int Depth
        {
            get
            {
                lock (_lock) return _frames.Count;
            }
        }

        /// <inheritdoc/>
        public void OnCall(uint callerPc, uint targetPc, uint returnPc)
        {
            Push(callerPc, targetPc, returnPc, null);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Frames whose return address sat at or below <paramref name="returnSlot"/> have been
        /// popped or overwritten by the guest (it moved the stack pointer instead of returning),
        /// so they are dropped before the new frame is pushed. See
        /// <see cref="ICallStackTracker.OnCallOnStack"/>.
        /// </remarks>
        public void OnCallOnStack(uint callerPc, uint targetPc, uint returnPc, uint returnSlot)
        {
            lock (_lock)
            {
                DropFramesBelow((long)returnSlot + 1);
            }

            Push(callerPc, targetPc, returnPc, returnSlot);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Drops every frame whose return address now lies below <paramref name="stackPointer"/>.
        /// A frame recorded without a slot falls back to the return-PC matching of
        /// <see cref="OnReturn"/>.
        /// </remarks>
        public void OnReturnFromStack(uint toPc, uint stackPointer)
        {
            lock (_lock)
            {
                int top = _frames.Count - 1;
                if (top < 0)
                {
                    return;
                }

                if (_frames[top].ReturnSlot.HasValue)
                {
                    DropFramesBelow(stackPointer);
                    return;
                }
            }

            OnReturn(toPc);
        }

        /// <summary>
        /// Drop frames from the top while their return address lies below <paramref name="limit"/>.
        /// Caller holds <see cref="_lock"/>.
        /// </summary>
        /// <remarks>
        /// On a stack that grows down a deeper frame has a lower slot, so the dead frames are a
        /// run at the top. The walk stops at the first live frame or at a frame with no slot.
        /// </remarks>
        /// <param name="limit">
        /// The lowest address still on the stack.
        /// </param>
        private void DropFramesBelow(long limit)
        {
            int top = _frames.Count - 1;
            while (top >= 0)
            {
                uint? slot = _frames[top].ReturnSlot;
                if (!slot.HasValue || slot.Value >= limit)
                {
                    break;
                }

                top--;
            }

            int remove = _frames.Count - 1 - top;
            if (remove > 0)
            {
                _frames.RemoveRange(top + 1, remove);
            }
        }

        /// <summary>
        /// Resolve the frame's function name and push it.
        /// </summary>
        /// <param name="callerPc">
        /// PC of the call instruction.
        /// </param>
        /// <param name="targetPc">
        /// PC of the call target.
        /// </param>
        /// <param name="returnPc">
        /// Return PC.
        /// </param>
        /// <param name="returnSlot">
        /// Where the return address sits on the stack, or <see langword="null"/> when unknown.
        /// </param>
        private void Push(uint callerPc, uint targetPc, uint returnPc, uint? returnSlot)
        {
            // FunctionName is the *enclosing* function the call originated
            // from — i.e. the function the frame "lives in" from a stack-
            // trace UI perspective. Resolving the callerPc nearest-preceding
            // gives that. (Resolving targetPc would give the call DESTINATION
            // which is one level up in the stack — wrong for the frame's own
            // label.) This matches DAP / IDE / gdb conventions and matches
            // the fallback path in DapTestReporter that resolves caller-PCs
            // directly through the symbol provider.
            string? functionName = null;
            ISymbolProvider? sp;
            lock (_lock) sp = _symbolProvider;
            if (sp != null)
            {
                if (sp.TryResolveAddress(callerPc, out SymbolEntry entry))
                {
                    functionName = entry.Name;
                }
            }
            lock (_lock)
            {
                _frames.Add(new CallStackFrame(callerPc, targetPc, returnPc, functionName, returnSlot));
            }
        }

        /// <inheritdoc/>
        public void OnReturn(uint toPc)
        {
            lock (_lock)
            {
                if (_frames.Count == 0) return;

                // Fast path: the top frame's return PC matches.
                int top = _frames.Count - 1;
                if (_frames[top].ReturnPc == toPc)
                {
                    _frames.RemoveAt(top);
                    return;
                }

                // Walk down looking for a matching frame — covers cases
                // where the guest unwound multiple levels in one go
                // (e.g. setjmp/longjmp, exception unwind, tail-call
                // optimised tail-RET chains).
                for (int i = top; i >= 0; i--)
                {
                    if (_frames[i].ReturnPc == toPc)
                    {
                        _frames.RemoveRange(i, _frames.Count - i);
                        return;
                    }
                }

                // No match — pop the top frame anyway. Beats keeping a
                // permanently stuck stale frame.
                _frames.RemoveAt(top);
            }
        }

        /// <inheritdoc/>
        public void Clear()
        {
            lock (_lock) _frames.Clear();
        }

        /// <inheritdoc/>
        public IReadOnlyList<uint> GetFrames()
        {
            lock (_lock)
            {
                int n = _frames.Count;
                if (n == 0) return Array.Empty<uint>();
                uint[] arr = new uint[n];
                for (int i = 0; i < n; i++) arr[i] = _frames[i].CallerPc;
                return arr;
            }
        }

        /// <summary>
        /// Snapshot the current call stack with full frame detail (caller
        /// PC, target PC, return PC, resolved function name). The frames
        /// are ordered shallowest-first; the top of the stack (the function
        /// currently executing) is the last entry.
        /// </summary>
        /// <returns>A new array containing every tracked frame.</returns>
        public IReadOnlyList<CallStackFrame> GetFramesDetailed()
        {
            lock (_lock)
            {
                int n = _frames.Count;
                if (n == 0) return Array.Empty<CallStackFrame>();
                CallStackFrame[] arr = new CallStackFrame[n];
                for (int i = 0; i < n; i++) arr[i] = _frames[i];
                return arr;
            }
        }

        /// <summary>
        /// Return PC of the deepest frame — where execution would resume
        /// if the CPU returned from the current function. Used by the
        /// debugger to implement STEP OUT: set a one-shot breakpoint at
        /// this PC, then continue.
        /// </summary>
        /// <returns>The top frame's return PC, or <see langword="null"/> when no calls are tracked.</returns>
        public uint? GetStepOutTarget()
        {
            lock (_lock)
            {
                if (_frames.Count == 0) return null;
                return _frames[_frames.Count - 1].ReturnPc;
            }
        }
    }
}
