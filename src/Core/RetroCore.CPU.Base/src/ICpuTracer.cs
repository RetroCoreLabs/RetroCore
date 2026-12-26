//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Attachable trace sink for CPU execution. One canonical way to observe every
    /// retired instruction — replaces hand-coded <c>Logger.IsLogEnabled(Opcodes)</c>
    /// checks scattered through every CPU implementation.
    ///
    /// <para>Zero overhead when not attached: CPUs check
    /// (TracingEnabled AND Tracer is not null) once per retired instruction
    /// (two field reads on the same cache line; the branch is branch-predictable in
    /// the off state).</para>
    ///
    /// <para><b>Pre/post pattern.</b> The CPU invokes the tracer twice per retired
    /// instruction — <see cref="CpuTraceStage.BeforeExecution"/> so the tracer can
    /// snapshot the pre-state, and <see cref="CpuTraceStage.AfterExecution"/> so it
    /// can diff against the snapshot and emit a single formatted line that includes
    /// register-change markers. Implementations append the final line to the supplied
    /// <see cref="StringBuilder"/>; if the builder is non-empty on return, CPU.Base
    /// routes it to the ring buffer, trace file, and Opcodes-level log.</para>
    ///
    /// <para>Typical attachment:</para>
    /// <code>
    /// cpu.Tracer = new Cpu8080DisassemblyTracer(cpu);
    /// cpu.EnableTraceRingBuffer(capacity: 256);
    /// cpu.SetTraceHeader("_FLAGS_ __PC__ _OPCODE_ _ASSEMBLY_ | CPU REGISTERS | Interrupt");
    /// cpu.TracingEnabled = true;
    /// </code>
    /// <para>Detach: <c>cpu.Tracer = null;</c>. Pause without detaching:
    /// <c>cpu.TracingEnabled = false;</c>.</para>
    /// </summary>
    public interface ICpuTracer
    {
        /// <summary>
        /// Called by the CPU before (<see cref="CpuTraceStage.BeforeExecution"/>) and
        /// after (<see cref="CpuTraceStage.AfterExecution"/>) every retired instruction
        /// when <see cref="CpuBase.TracingEnabled"/> is true.
        ///
        /// <para>The implementation captures pre-state on the Before call and appends
        /// the final formatted line to <paramref name="output"/> on the After call.
        /// A non-empty <paramref name="output"/> after the After call is taken by
        /// CPU.Base as the line to record; leaving the buffer empty suppresses
        /// emission for that instruction (useful when a CPU-specific tracer decides
        /// a given instruction should not be logged).</para>
        ///
        /// <para><paramref name="evt"/> is passed <c>in</c> (readonly by reference) so
        /// no heap allocation or defensive copy happens at the call site. Formatting
        /// should reuse a cached <see cref="StringBuilder"/> and a cached
        /// disassembly result to stay close to zero-allocation per instruction.</para>
        /// </summary>
        /// <param name="evt">The trace event describing the instruction about to run (Before) or that just ran (After).</param>
        /// <param name="stage">Which side of Execute we are on — drives pre-snapshot vs post-emit logic.</param>
        /// <param name="output">
        /// Scratch buffer owned by the CPU. The implementation appends the formatted
        /// line here on AfterExecution; CPU.Base reads it on return. CPU.Base clears
        /// the builder between calls, so implementations see it already empty.
        /// </param>
        void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output);
    }
}
