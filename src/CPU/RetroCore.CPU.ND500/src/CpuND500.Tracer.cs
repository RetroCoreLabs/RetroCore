//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND500
{
    // Written new for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md,
    // section 7.7, row "TraceExecution").
    //
    // In the old repository the ND-500 CPU overrode the base class's trace method and wrote its own
    // lines (CpuND500.Trace.cs: address, bytes, instruction, the registers I1-I4, flags, B, L, R, and
    // a second line with the registers the instruction changed). In this repository a CPU hands out
    // a tracer object; the base class calls it before and after each instruction and stores the
    // line it writes. This file is that tracer. It makes no line of its own: it calls the old
    // trace code in CpuND500.Trace.cs, which is kept.
    public partial class CpuND500
    {
        /// <summary>
        /// The tracer for this CPU: the ND-500's own trace lines (see CpuND500.Trace.cs), not the
        /// shared one-line tracer.
        /// </summary>
        /// <returns>A tracer bound to this CPU.</returns>
        public override DisassemblyTracer CreateDisassemblyTracer()
        {
            // The header that names the columns of those lines (old code: set once in the constructor,
            // which still does it; set again here because a tracer may be made after another one
            // changed it).
            InitializeTraceHeader();
            return new RegisterChangeTracer(this);
        }

        private sealed class RegisterChangeTracer : DisassemblyTracer
        {
            private readonly CpuND500 _nd500;

            public RegisterChangeTracer(CpuND500 cpu) : base(cpu)
            {
                _nd500 = cpu;
            }

            /// <inheritdoc/>
            protected override void CaptureBefore(in CpuTraceEvent evt)
            {
                // Nothing is written before the instruction runs; the old method only saves the
                // registers and the line here. The text it is handed is not used at this stage.
                _nd500.TraceExecution(CpuTraceStage.BeforeExecution, _scratch);
            }

            /// <inheritdoc/>
            protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output)
            {
                _nd500.TraceExecution(CpuTraceStage.AfterExecution, output);
            }

            private readonly StringBuilder _scratch = new StringBuilder();
        }
    }
}
