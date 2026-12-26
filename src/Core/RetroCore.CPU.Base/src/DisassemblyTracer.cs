//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// PC → containing function name + base address. Allocation-free
    /// (returns <see cref="System.ReadOnlySpan{T}"/> into provider-owned
    /// strings). Wired by the host at attach time from
    /// <c>ISymbolProvider.TryResolveAddressName</c> in
    /// <c>RetroCore.Debugger.Abstractions</c> — declared
    /// here as a delegate so <c>CPU.Base</c> stays free of debugger
    /// dependencies.
    /// </summary>
    public delegate bool TracerAddressNameResolver(uint address, out ReadOnlySpan<char> name, out uint baseAddress);

    /// <summary>
    /// PC → (source file, line) hot-path resolver. Same span-lifetime
    /// contract as <see cref="TracerAddressNameResolver"/>. Wired from
    /// <c>ISymbolProvider.TryGetSourceLine</c>.
    /// </summary>
    public delegate bool TracerSourceLineResolver(uint address, out ReadOnlySpan<char> filePath, out int line);

    /// <summary>
    /// Abstract base <see cref="ICpuTracer"/> for per-CPU disassembly tracers.
    /// Concrete CPU packages subclass this to format their architecture-specific
    /// register set (the 8080 prints A/B/C/D/E/H/L/SP + flags; the 68K prints
    /// D0–D7/A0–A7 + SR/IPL; ND-100 prints PID/PIL/STS/MMU; etc.).
    ///
    /// <para>The base class handles the before/after stage routing — on
    /// <see cref="CpuTraceStage.BeforeExecution"/> it calls
    /// <see cref="CaptureBefore"/> so the subclass can snapshot pre-state, and on
    /// <see cref="CpuTraceStage.AfterExecution"/> it calls <see cref="FormatAfter"/>
    /// so the subclass can emit the final formatted line (including register-change
    /// markers computed from the Before-stage snapshot).</para>
    ///
    /// <para>A CPU attaches an instance of its architecture-specific subclass via
    /// <c>cpu.Tracer = new Cpu8080DisassemblyTracer(cpu);</c>. The line sink (ring
    /// buffer / trace file / Opcodes log) is owned by <see cref="CpuBase"/> — this
    /// class never writes to those directly; it only produces the string.</para>
    ///
    /// <para>Allocations: the CPU reuses a single <see cref="StringBuilder"/> passed
    /// in on every call, so the tracer itself allocates only the final
    /// <c>StringBuilder.ToString</c> string inside CPU.Base — acceptable for
    /// debugging and validation runs, unsuitable for sustained multi-million
    /// instruction-per-second production traces.</para>
    /// </summary>
    public abstract class DisassemblyTracer : ICpuTracer
    {
        /// <summary>The CPU this tracer is bound to. Used by subclasses to read registers and call the disassembler.</summary>
        protected readonly CpuBase Cpu;

        /// <summary>
        /// Optional PC-to-function-name resolver, populated when the host
        /// has an <c>ISymbolProvider</c> attached. Null = no symbol
        /// decoration; the tracer's <see cref="FormatAfter"/> emits raw
        /// addresses only. Wired at attach time by the runner / DAP host:
        /// <c>tracer.AddressNameLookup = symbolProvider.TryResolveAddressName;</c>.
        /// Public field (not a property) per the CPU hot-path rule — JIT
        /// inlines the null check.
        /// </summary>
        public TracerAddressNameResolver? AddressNameLookup;

        /// <summary>Optional PC-to-source-line resolver. Same contract as <see cref="AddressNameLookup"/>. Wired from <c>ISymbolProvider.TryGetSourceLine</c>.</summary>
        public TracerSourceLineResolver? SourceLineLookup;

        /// <summary>Construct a tracer bound to <paramref name="cpu"/>. Subclasses may cache <c>cpu.Disassembler</c> or register accessors for zero-allocation formatting.</summary>
        protected DisassemblyTracer(CpuBase cpu)
        {
            if (cpu == null) throw new ArgumentNullException(nameof(cpu));
            Cpu = cpu;
        }

        /// <summary>
        /// Append a <c>name+0xNN</c> label for <paramref name="pc"/> to
        /// <paramref name="output"/> when <see cref="AddressNameLookup"/>
        /// resolves. Helper for concrete subclasses' <see cref="FormatAfter"/>
        /// implementations. No-op (returns <c>false</c>) when the resolver
        /// is null or the PC is below the first known symbol. Allocates
        /// only the appended characters (no intermediate strings).
        /// </summary>
        /// <returns><c>true</c> if a label was appended.</returns>
        protected bool AppendFunctionLabel(StringBuilder output, uint pc)
        {
            TracerAddressNameResolver? r = AddressNameLookup;
            if (r == null) return false;
            if (!r(pc, out ReadOnlySpan<char> name, out uint baseAddress)) return false;
            output.Append(name);
            uint offset = pc - baseAddress;
            if (offset != 0)
            {
                output.Append("+0x");
                AppendHex(output, offset);
            }
            return true;
        }

        /// <summary>
        /// Append a <c>[file:line]</c> prefix for <paramref name="pc"/> to
        /// <paramref name="output"/> when <see cref="SourceLineLookup"/>
        /// resolves. Helper for subclasses. No-op when the resolver is
        /// null or the PC has no source mapping.
        /// </summary>
        /// <returns><c>true</c> if a prefix was appended.</returns>
        protected bool AppendSourceLinePrefix(StringBuilder output, uint pc)
        {
            TracerSourceLineResolver? r = SourceLineLookup;
            if (r == null) return false;
            if (!r(pc, out ReadOnlySpan<char> filePath, out int line) || line <= 0) return false;
            output.Append('[');
            output.Append(filePath);
            output.Append(':');
            output.Append(line);
            output.Append(']');
            output.Append(' ');
            return true;
        }

        /// <summary>
        /// Append the disassembled instruction at the traced PC, padded with spaces to
        /// <paramref name="padTo"/> columns.
        /// </summary>
        /// <remarks>
        /// Uses the bound CPU's <see cref="CpuBase.DebuggerDisassembler"/> when present so
        /// every architecture with a disassembler shares one formatting path. Falls back to
        /// the raw opcode hex (from <see cref="CpuTraceEvent.OpCode"/>) when the CPU exposes
        /// no disassembler. The PC re-decoded is <see cref="CpuTraceEvent.Pc"/> — the fetch
        /// address captured before execution — so the line shows the instruction that ran,
        /// not whatever the PC advanced to.
        /// </remarks>
        /// <param name="output">
        /// Builder the formatted instruction text is appended to.
        /// </param>
        /// <param name="evt">
        /// The trace event carrying the fetch PC and opcode.
        /// </param>
        /// <param name="padTo">
        /// Minimum column width; spaces pad the instruction text out to this width. Pass 0
        /// to skip padding.
        /// </param>
        protected void AppendDisassembly(StringBuilder output, in CpuTraceEvent evt, int padTo)
        {
            int startLen = output.Length;
            DisassemblerBase? dis = Cpu.DebuggerDisassembler;
            if (dis != null)
            {
                output.Append(dis.DisassembleSingleInstruction(evt.Pc));
            }
            else
            {
                output.Append("0x");
                AppendHex(output, evt.OpCode);
            }
            int written = output.Length - startLen;
            for (int i = written; i < padTo; i++) output.Append(' ');
        }

        /// <summary>
        /// Append a fixed-width, uppercase, zero-padded hex rendering of
        /// <paramref name="value"/> (no <c>0x</c> prefix).
        /// </summary>
        /// <param name="output">
        /// Builder the digits are appended to.
        /// </param>
        /// <param name="value">
        /// Value to render.
        /// </param>
        /// <param name="digits">
        /// Exact number of hex digits to emit; the value is left-padded with <c>0</c> or
        /// truncated to the low <paramref name="digits"/> nibbles.
        /// </param>
        protected static void AppendHex(StringBuilder output, uint value, int digits)
        {
            AppendHex(output, (ulong)value, digits);
        }

        /// <summary>
        /// Append a fixed-width, uppercase, zero-padded hex rendering of a 64-bit
        /// <paramref name="value"/> (no <c>0x</c> prefix).
        /// </summary>
        /// <param name="output">
        /// Builder the digits are appended to.
        /// </param>
        /// <param name="value">
        /// Value to render.
        /// </param>
        /// <param name="digits">
        /// Exact number of hex digits to emit, up to 16; the value is left-padded with <c>0</c>
        /// or truncated to the low <paramref name="digits"/> nibbles.
        /// </param>
        protected static void AppendHex(StringBuilder output, ulong value, int digits)
        {
            for (int shift = (digits - 1) * 4; shift >= 0; shift -= 4)
            {
                int nibble = (int)((value >> shift) & 0xF);
                output.Append(nibble < 10 ? (char)('0' + nibble) : (char)('A' + nibble - 10));
            }
        }

        /// <summary>
        /// Append a <c>name=HEX</c> register token followed by a single space.
        /// </summary>
        /// <param name="output">
        /// Builder the token is appended to.
        /// </param>
        /// <param name="name">
        /// Register label (for example <c>D0</c>, <c>A</c>, <c>PC</c>).
        /// </param>
        /// <param name="value">
        /// Register value.
        /// </param>
        /// <param name="digits">
        /// Width of the zero-padded hex value, matching the register's natural width.
        /// </param>
        protected static void AppendRegister(StringBuilder output, string name, ulong value, int digits)
        {
            output.Append(name);
            output.Append('=');
            AppendHex(output, value, digits);
            output.Append(' ');
        }

        /// <summary>Append the hex digits of <paramref name="value"/> (uppercase, no <c>0x</c> prefix, no leading zeros) to <paramref name="output"/>. Zero-allocation alternative to <c>Append($"{value:X}")</c>.</summary>
        private static void AppendHex(StringBuilder output, uint value)
        {
            if (value == 0) { output.Append('0'); return; }
            // Up to 8 hex digits for uint.
            Span<char> buffer = stackalloc char[8];
            int len = 0;
            while (value != 0)
            {
                int nibble = (int)(value & 0xF);
                buffer[len++] = nibble < 10 ? (char)('0' + nibble) : (char)('A' + nibble - 10);
                value >>= 4;
            }
            // buffer holds digits low-to-high; reverse on append.
            for (int i = len - 1; i >= 0; i--) output.Append(buffer[i]);
        }

        /// <summary>
        /// Dispatch entry point — routes <paramref name="stage"/> to the appropriate
        /// subclass hook. Final so subclasses cannot accidentally bypass the stage
        /// convention.
        /// </summary>
        public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
        {
            if (stage == CpuTraceStage.BeforeExecution)
            {
                CaptureBefore(in evt);
                return;
            }
            FormatAfter(in evt, output);
        }

        /// <summary>
        /// Called once per retired instruction with <see cref="CpuTraceStage.BeforeExecution"/>.
        /// Snapshot any register or flag state that <see cref="FormatAfter"/> will want
        /// to diff against (e.g., copy D0..D7 into fields on the tracer so the post-exec
        /// formatter can highlight changed registers). Default implementation is a no-op
        /// — override only if your format needs change-markers.
        /// </summary>
        protected virtual void CaptureBefore(in CpuTraceEvent evt) { }

        /// <summary>
        /// Called once per retired instruction with <see cref="CpuTraceStage.AfterExecution"/>.
        /// Append the formatted trace line for <paramref name="evt"/> to
        /// <paramref name="output"/>. If the builder is left empty, <see cref="CpuBase"/>
        /// suppresses emission for this instruction.
        /// </summary>
        protected abstract void FormatAfter(in CpuTraceEvent evt, StringBuilder output);
    }
}
