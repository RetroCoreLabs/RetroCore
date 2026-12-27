//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// One entry in the CPU trace ring buffer. Populated by <see cref="CpuBase"/>
    /// when the bound <see cref="ICpuTracer"/> emits a line on
    /// <see cref="CpuTraceStage.AfterExecution"/>.
    /// </summary>
    public sealed class ExecutionTrace
    {
        /// <summary>Program counter at which the instruction was fetched.</summary>
        public uint Pc;

        /// <summary>Opcode word fetched at <see cref="Pc"/> (low byte only for 8-bit CPUs).</summary>
        public uint OpCode;

        /// <summary>
        /// Raw mnemonic token (e.g., "MOV", "LDA") — cheap field for debugger filtering.
        /// Implementations may leave this empty if the formatted <see cref="Text"/> already
        /// carries the mnemonic.
        /// </summary>
        public string OpCodeName = string.Empty;

        /// <summary>The full formatted trace line as produced by the bound tracer.</summary>
        public string Text = string.Empty;

        /// <summary>
        /// The record number from the machine's bus trace order counter
        /// (<see cref="CpuBase.TraceOrder"/>), shared with every bus trace of the machine, so
        /// <c>bus.dump all</c> can put this instruction between the bus records in the order they
        /// happened. 0 when the CPU has no order counter.
        /// </summary>
        public long Order;

        /// <summary>
        /// The time the entry was written: the machine's trace clock (<see cref="CpuBase.TraceClock"/>),
        /// or the CPU's cycle count (<see cref="CpuBase.TotalCycles"/>) when it has none.
        /// </summary>
        public long Cycles;
    }
}
