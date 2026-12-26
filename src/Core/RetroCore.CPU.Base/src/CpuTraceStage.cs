//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Trace invocation point relative to the instruction's execute call. The CPU
    /// invokes a bound <see cref="ICpuTracer"/> twice per retired instruction when
    /// tracing is enabled — once before Execute (<see cref="BeforeExecution"/>) so the
    /// tracer can snapshot pre-state, and once after (<see cref="AfterExecution"/>) so
    /// the formatted line (now able to show which registers changed) can be emitted.
    /// </summary>
    public enum CpuTraceStage
    {
        /// <summary>
        /// Called immediately before the instruction's Execute runs. Typical use:
        /// snapshot registers / flags / effective-address state on the tracer so the
        /// post-execute callback can diff against it. The tracer is expected to
        /// leave the output buffer empty at this stage — no line is emitted.
        /// </summary>
        BeforeExecution,

        /// <summary>
        /// Called immediately after the instruction's Execute returns (and before the
        /// cycle/instruction counters are advanced). Typical use: append the final
        /// formatted trace line — including any register-change markers — to the
        /// supplied output buffer. If the buffer is non-empty on return, CPU.Base
        /// routes the line to the ring buffer, trace file, and Opcodes-level logger.
        /// </summary>
        AfterExecution
    }
}
