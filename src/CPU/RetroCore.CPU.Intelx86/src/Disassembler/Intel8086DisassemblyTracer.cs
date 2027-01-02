//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intelx86.Disassembler
{
    /// <summary>
    /// The x86 trace line: the linear address, CS:EIP, the instruction, and the registers at
    /// the width of the CPU.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Needed for 32-bit code such as the COHERENT 4.0.1 kernel (a 32-bit code segment): the
    /// shared tracer prints AX..SP only, so the top half of every register is missing, and its
    /// address column gives no way to tell the segment and offset apart. This line shows:
    /// </para>
    /// <list type="bullet">
    /// <item><description>the LINEAR address of the instruction (segment base plus EIP,
    /// <see cref="Cpu8086.BreakpointAddress"/>), the address breakpoints and the disassembly
    /// view use; with paging on, also the physical address it maps to;</description></item>
    /// <item><description>CS:EIP (CS:IP on a CPU before the 80386), taken BEFORE the
    /// instruction runs, so a jump does not show its target as its own address;</description></item>
    /// <item><description>the instruction, decoded before it runs, so the code segment size
    /// it is decoded with is the one it ran with;</description></item>
    /// <item><description>on an 80386 or later EAX, EBX, ECX, EDX, ESI, EDI, EBP, ESP, EFLAGS
    /// and the six segment registers after the instruction; before the 80386 the 16-bit set
    /// and FLAGS.</description></item>
    /// </list>
    /// <para>Cold path: exists only while tracing is on.</para>
    /// </remarks>
    public sealed class Intel8086DisassemblyTracer : DisassemblyTracer
    {
        private const int DisassemblyColumn = 36;

        private readonly Cpu8086 _cpu;
        private readonly bool _is386;
        private ushort _cs;
        private uint _eip;
        private string _text = string.Empty;

        /// <summary>Create the tracer for <paramref name="cpu"/>.</summary>
        /// <param name="cpu">The x86 CPU.</param>
        public Intel8086DisassemblyTracer(Cpu8086 cpu) : base(cpu)
        {
            _cpu = cpu;
            _is386 = cpu.Level >= CpuLevel.Intel80386;
        }

        /// <summary>The column header for the trace file.</summary>
        public string HeaderLine => _is386
            ? "LINEAR   CS:EIP        INSTRUCTION                          | EAX EBX ECX EDX ESI EDI EBP ESP EFL CS DS ES SS FS GS"
            : "LINEAR   CS:IP     INSTRUCTION                          | AX BX CX DX SI DI BP SP FL CS DS ES SS";

        /// <inheritdoc/>
        protected override void CaptureBefore(in CpuTraceEvent evt)
        {
            ref CpuState8086 s = ref _cpu.Registers.State;
            _cs = s.CS;
            // The Before stage runs after the opcode fetch; the instruction's own start is kept here.
            _eip = s.InstructionStartEip;
            _text = _cpu.Disassembler.DisassembleSingleInstruction(evt.Pc);
        }

        /// <inheritdoc/>
        protected override void FormatAfter(in CpuTraceEvent evt, StringBuilder output)
        {
            ref CpuState8086 s = ref _cpu.Registers.State;
            AppendSourceLinePrefix(output, evt.Pc);
            AppendHex(output, evt.Pc, 8);
            output.Append(' ');
            AppendHex(output, _cs, 4);
            output.Append(':');
            AppendHex(output, _is386 ? _eip : (_eip & 0xFFFFu), _is386 ? 8 : 4);
            if ((s.CR0 & 0x8000_0000u) != 0)
            {
                output.Append(" phys=");
                uint phys = _cpu.ProtectedSegmenter.PeekLinearForDebugger(evt.Pc, out uint pa) ? pa : 0xFFFFFFFFu;
                AppendHex(output, phys, 8);
            }
            output.Append("  ");
            int start = output.Length;
            output.Append(_text);
            for (int i = output.Length - start; i < DisassemblyColumn; i++) output.Append(' ');
            output.Append("| ");

            Intel8086Registers r = _cpu.Registers;
            if (_is386)
            {
                Reg(output, "EAX", s.EAX, 8);
                Reg(output, "EBX", s.EBX, 8);
                Reg(output, "ECX", s.ECX, 8);
                Reg(output, "EDX", s.EDX, 8);
                Reg(output, "ESI", s.ESI, 8);
                Reg(output, "EDI", s.EDI, 8);
                Reg(output, "EBP", s.EBP, 8);
                Reg(output, "ESP", s.ESP, 8);
                Reg(output, "EFL", r.EFLAGS, 8);
            }
            else
            {
                Reg(output, "AX", r.AX, 4);
                Reg(output, "BX", r.BX, 4);
                Reg(output, "CX", r.CX, 4);
                Reg(output, "DX", r.DX, 4);
                Reg(output, "SI", r.SI, 4);
                Reg(output, "DI", r.DI, 4);
                Reg(output, "BP", r.BP, 4);
                Reg(output, "SP", r.SP, 4);
                Reg(output, "FL", r.FLAGS16, 4);
            }
            Reg(output, "CS", s.CS, 4);
            Reg(output, "DS", s.DS, 4);
            Reg(output, "ES", s.ES, 4);
            Reg(output, "SS", s.SS, 4);
            if (_is386)
            {
                Reg(output, "FS", s.FS, 4);
                Reg(output, "GS", s.GS, 4);
            }
        }

        private static void Reg(StringBuilder output, string name, uint value, int digits)
        {
            output.Append(name).Append('=');
            AppendHex(output, value, digits);
            output.Append(' ');
        }
    }
}
