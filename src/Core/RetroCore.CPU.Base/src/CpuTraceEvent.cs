//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// Immutable trace record emitted by a CPU on each retired instruction.
    /// Declared <c>readonly struct</c> and passed by <c>in</c> to <see cref="ICpuTracer.Trace"/>
    /// so tracing incurs no heap allocation and no defensive copying on the hot path.
    ///
    /// Tracers that want formatted output (disassembly, register dump, flag string)
    /// read <see cref="Cpu"/> → <c>CpuRegisters</c> / disassembler inside <c>Trace</c>
    /// — the CPU emits only the primitive fields it already has, keeping the tracer
    /// invocation itself constant-time.
    /// </summary>
    public readonly struct CpuTraceEvent
    {
        /// <summary>PC at which the instruction was fetched (address of first opcode byte/word).</summary>
        public readonly uint Pc;

        /// <summary>Opcode word fetched at <see cref="Pc"/>. 8-bit CPUs use only the low byte.</summary>
        public readonly uint OpCode;

        /// <summary>Length of the instruction in the CPU's native fetch units (bytes on 8-bit, words on 16-bit).</summary>
        public readonly byte InstructionSize;

        /// <summary>Instruction metadata flags (call / return / branch / memory-access etc.) resolved from the instruction table.</summary>
        public readonly InstructionFlags Flags;

        /// <summary>
        /// Back-reference to the CPU that emitted the event. Lets a tracer read
        /// <c>Cpu.CpuRegisters</c> for register values, or call a disassembler without
        /// having to hold a second back-pointer.
        /// </summary>
        public readonly CpuBase Cpu;

        /// <summary>Construct a trace event. Called by the CPU's ExecuteOneCycle; callers should not need to build these directly.</summary>
        public CpuTraceEvent(uint pc, uint opCode, byte instructionSize, InstructionFlags flags, CpuBase cpu)
        {
            Pc = pc;
            OpCode = opCode;
            InstructionSize = instructionSize;
            Flags = flags;
            Cpu = cpu;
        }
    }
}
