//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Symbols
{
    /// <summary>
    /// One frame on the tracked call stack — captured at <c>OnCall</c> time
    /// by <see cref="CallStackTracker"/>. Carries the three PCs every
    /// debugger needs (caller / target / return) plus a function name
    /// resolved lazily through whichever <see cref="Abstractions.Symbols.ISymbolProvider"/>
    /// the tracker was constructed with.
    /// </summary>
    /// <remarks>
    /// Immutable. Returned by value from <see cref="CallStackTracker.GetFramesDetailed"/>
    /// — debugger UIs that need the names + addresses use that; the plain
    /// <see cref="Abstractions.ICallStackTracker.GetFrames"/> returns just
    /// the caller-PC list for tools that don't care about names.
    /// </remarks>
    public readonly struct CallStackFrame
    {
        /// <summary>PC of the call instruction that pushed this frame.</summary>
        public uint CallerPc { get; }

        /// <summary>PC of the call target — the function entry point.</summary>
        public uint TargetPc { get; }

        /// <summary>Return PC — where execution resumes when this frame is popped.</summary>
        public uint ReturnPc { get; }

        /// <summary>
        /// Enclosing-function name for this frame — resolved by looking up
        /// <see cref="CallerPc"/> in the attached symbol provider at
        /// <c>OnCall</c> time (nearest-preceding match). The value labels
        /// the function the frame's call site lives in (e.g. "MAIN" for a
        /// frame whose call originated inside MAIN), which is the
        /// DAP / IDE / gdb stack-trace convention.
        /// </summary>
        /// <remarks>
        /// To find the function this frame's CALL went into (the call
        /// destination), resolve <see cref="TargetPc"/> through the symbol
        /// provider separately — it is not cached on the frame because
        /// stack-trace UIs rarely need both.
        /// </remarks>
        public string? FunctionName { get; }

        /// <summary>
        /// The lowest memory address of this frame's return address on the CPU's stack, or
        /// <see langword="null"/> when the CPU did not report it (link-register CPUs, or a call
        /// recorded through the plain <c>OnCall</c>).
        /// </summary>
        public uint? ReturnSlot { get; }

        /// <summary>Construct a call-stack frame. Use named arguments — the three PCs are easy to swap by mistake.</summary>
        public CallStackFrame(uint callerPc, uint targetPc, uint returnPc, string? functionName)
            : this(callerPc, targetPc, returnPc, functionName, null)
        {
        }

        /// <summary>Construct a call-stack frame that knows where its return address sits on the stack.</summary>
        /// <param name="callerPc">
        /// PC of the call instruction.
        /// </param>
        /// <param name="targetPc">
        /// PC of the call target.
        /// </param>
        /// <param name="returnPc">
        /// Return PC.
        /// </param>
        /// <param name="functionName">
        /// Enclosing-function name, or <see langword="null"/>.
        /// </param>
        /// <param name="returnSlot">
        /// Lowest address of the return address on the stack, or <see langword="null"/> when unknown.
        /// </param>
        public CallStackFrame(uint callerPc, uint targetPc, uint returnPc, string? functionName, uint? returnSlot)
        {
            CallerPc = callerPc;
            TargetPc = targetPc;
            ReturnPc = returnPc;
            FunctionName = functionName;
            ReturnSlot = returnSlot;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            string label = FunctionName ?? ("$" + TargetPc.ToString("X4"));
            return label + "  (from $" + CallerPc.ToString("X4") + " -> $" + TargetPc.ToString("X4") + ", ret $" + ReturnPc.ToString("X4") + ")";
        }
    }
}
