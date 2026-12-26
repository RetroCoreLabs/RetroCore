//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Execution tracer for the RISC-V hart: one line per instruction with the PC, the
    /// instruction word, the disassembly, the registers it changed and any trap it took.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Line layout:
    /// <code>
    /// 80000004  00110113  addi sp, sp, 1               sp=00000002
    /// 80000010  0000007F  ? 0x0000007F                 trap mcause=00000002 mtval=0000007F pc=00000800
    /// interrupt mcause=80000007 mepc=80000020 | 00000800  ...
    /// </code>
    /// </para>
    /// <para>
    /// An interrupt is taken between instructions and has no line of its own. The next line
    /// starts with it: before that instruction runs, mcause and mepc still hold the interrupt.
    /// A change of privilege mode prints as <c>priv=U</c> or <c>priv=M</c>.
    /// </para>
    /// <para>
    /// Values show XLEN bits: 8 hex digits on RV32, 16 on RV64. The PC and the instruction
    /// word stay 8 digits: an RV64 hart cannot fetch above 4 GiB until Sv39 exists.
    /// This is a cold path; it exists only while tracing is on.
    /// </para>
    /// </remarks>
    public sealed class RiscVTracer : DisassemblyTracer
    {
        private const int DisassemblyColumn = 30;
        // Hex digits of an XLEN value: 8 on RV32, 16 on RV64.
        private readonly int _digits;

        private readonly CpuRiscV _cpu;
        private readonly ulong[] _before = new ulong[32];
        private byte _privBefore;
        private ulong _trapsBefore;
        private ulong _trapsSeen;
        private bool _interruptBefore;
        private ulong _interruptCause;
        private ulong _interruptMepc;

        /// <summary>
        /// Creates a tracer for <paramref name="cpu"/>.
        /// </summary>
        /// <param name="cpu">
        /// The hart whose instructions are traced.
        /// </param>
        public RiscVTracer(CpuRiscV cpu) : base(cpu)
        {
            _cpu = cpu;
            _digits = cpu.Xlen == Xlen.Rv64 ? 16 : 8;
            _trapsSeen = cpu.State.TrapCount;   // traps before tracing started are not reported
        }

        /// <inheritdoc/>
        protected override void CaptureBefore(in CpuTraceEvent evt)
        {
            ref CpuStateRiscV s = ref _cpu.State;
            for (int i = 1; i < 32; i++) _before[i] = RegisterAccess.ReadX(ref s, i);
            _privBefore = s.PrivMode;
            _trapsBefore = s.TrapCount;

            // A trap since the last line, before this instruction ran, was an interrupt.
            _interruptBefore = s.TrapCount != _trapsSeen;
            if (_interruptBefore)
            {
                _interruptCause = s.Csrs.Mcause;
                _interruptMepc = s.Csrs.Mepc;
            }
        }

        /// <inheritdoc/>
        protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output)
        {
            ref CpuStateRiscV s = ref _cpu.State;

            if (_interruptBefore)
            {
                output.Append("interrupt mcause=");
                AppendHex(output, _interruptCause, _digits);
                output.Append(" mepc=");
                AppendHex(output, _interruptMepc, _digits);
                output.Append(" | ");
            }

            AppendSourceLinePrefix(output, evt.Pc);
            AppendHex(output, evt.Pc, 8);
            output.Append("  ");
            AppendHex(output, evt.OpCode, 8);
            output.Append("  ");
            int start = output.Length;
            output.Append(_cpu.Disassembler.DisassembleSingleInstruction(evt.Pc, evt.OpCode));
            for (int i = output.Length - start; i < DisassemblyColumn; i++) output.Append(' ');
            output.Append(' ');

            for (int i = 1; i < 32; i++)
            {
                ulong now = RegisterAccess.ReadX(ref s, i);
                if (now != _before[i])
                    AppendRegister(output, CpuRiscVDisassembler.AbiNames[i], now, _digits);
            }

            if (s.TrapCount != _trapsBefore)
            {
                output.Append("trap mcause=");
                AppendHex(output, s.Csrs.Mcause, _digits);
                output.Append(" mtval=");
                AppendHex(output, s.Csrs.Mtval, _digits);
                output.Append(" pc=");
                AppendHex(output, s.PC, _digits);
                output.Append(' ');
            }

            if (s.PrivMode != _privBefore)
            {
                output.Append("priv=");
                output.Append(s.PrivMode == CpuStateRiscV.PRIV_M ? 'M' : s.PrivMode == CpuStateRiscV.PRIV_S ? 'S' : 'U');
            }

            // Trim the separator space left by the last field.
            while (output.Length > 0 && output[output.Length - 1] == ' ') output.Length--;
            _trapsSeen = s.TrapCount;
        }
    }
}
