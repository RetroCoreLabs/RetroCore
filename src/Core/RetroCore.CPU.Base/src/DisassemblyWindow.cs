//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.CPU.Base
{
    /// <summary>How sure the debugger is that a disassembly line is a real instruction start.</summary>
    public enum DisassemblyLineKind : byte
    {
        /// <summary>The instruction the CPU runs next (the program counter).</summary>
        Current,

        /// <summary>The CPU really started an instruction at this address (it is in the recent-instruction history, <see cref="CpuBase.CopyRecentPcs"/>).</summary>
        Executed,

        /// <summary>Decoded forward from a known instruction start (an executed address, a symbol, the program counter, or a fixed instruction size), so it lines up; it has not been seen running.</summary>
        Decoded,

        /// <summary>Decoded forward from a GUESSED start before the program counter: the decode lands on the program counter, but the lines above it may be cut out of the middle of other instructions or of data.</summary>
        Unsure,
    }

    /// <summary>One line of a <see cref="DisassemblyWindow"/>: address, text and how sure we are of it.</summary>
    public readonly struct DisassemblyLine
    {
        /// <summary>Address of the first byte of the instruction (the debugger's address space, <see cref="CpuBase.BreakpointAddress"/>).</summary>
        public readonly uint Address;

        /// <summary>The disassembled instruction.</summary>
        public readonly string Text;

        /// <summary>How sure the line is (see <see cref="DisassemblyLineKind"/>).</summary>
        public readonly DisassemblyLineKind Kind;

        /// <summary>
        /// How many bytes the instruction takes: the distance to the start of the instruction
        /// after it. <see cref="DisassemblyWindow"/> fills it in for every line it returns, the
        /// last one included, so that nobody who shows a listing has to work a length out again
        /// (the DAP <c>disassemble</c> answer did, from the next line's address, and gave the
        /// last line one byte because it has no next line). 0 only on a line made outside the
        /// builder.
        /// </summary>
        public readonly int Length;

        /// <summary>Create a line whose length is not known yet.</summary>
        /// <param name="address">Instruction address.</param>
        /// <param name="text">Disassembled text.</param>
        /// <param name="kind">How sure the line is.</param>
        public DisassemblyLine(uint address, string text, DisassemblyLineKind kind)
            : this(address, text, kind, 0)
        {
        }

        /// <summary>Create a line.</summary>
        /// <param name="address">Instruction address.</param>
        /// <param name="text">Disassembled text.</param>
        /// <param name="kind">How sure the line is.</param>
        /// <param name="length">Bytes the instruction takes.</param>
        public DisassemblyLine(uint address, string text, DisassemblyLineKind kind, int length)
        {
            Address = address;
            Text = text;
            Kind = kind;
            Length = length;
        }
    }

    /// <summary>
    /// Builds the disassembly around an address for every CPU: some lines BEFORE it, the line
    /// itself, and some after. Shared by the RetroCore app's disassembly view and the DAP
    /// <c>disassemble</c> request (negative <c>instructionOffset</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Decoding backwards is not possible on a CPU with instructions of different lengths (the
    /// x86, the 68000, the Z80): the same bytes read from a different start give different
    /// instructions. So the lines before the address are found by decoding FORWARD from a
    /// start that is known to be an instruction, and keeping that start only when the decode
    /// lands exactly on the address:
    /// </para>
    /// <list type="number">
    /// <item><description>the addresses the CPU really ran (the recent-instruction history the
    /// shared breakpoint check keeps while a debugger is attached,
    /// <see cref="CpuBase.CopyRecentPcs"/>) and the start of the symbol the address is in;
    /// the lowest of these that lands on the address wins, and its lines are
    /// <see cref="DisassemblyLineKind.Decoded"/> (or <see cref="DisassemblyLineKind.Executed"/>
    /// where the history has them);</description></item>
    /// <item><description>above that, or when no such start exists, every start on the CPU's
    /// <see cref="DisassemblerBase.InstructionAlignment"/> step is tried from the farthest
    /// down; the first that lands gives lines marked <see cref="DisassemblyLineKind.Unsure"/>.
    /// On a CPU whose instructions all have one size
    /// (<see cref="DisassemblerBase.MaxInstructionLength"/> equals the alignment) that is exact,
    /// and the lines are <see cref="DisassemblyLineKind.Decoded"/>.</description></item>
    /// </list>
    /// <para>Cold path: allocates; call it while the CPU is stopped.</para>
    /// </remarks>
    public static class DisassemblyWindow
    {
        /// <summary>
        /// Build the window around <paramref name="address"/> for <paramref name="cpu"/>, using
        /// its disassembler, its recent-instruction history and its symbols.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="address">The centre address, normally <see cref="CpuBase.BreakpointAddress"/>.</param>
        /// <param name="linesBefore">How many lines to try to show above the address.</param>
        /// <param name="linesAfter">How many lines to show from the address on, the address line included.</param>
        /// <param name="currentPc">The program counter, marked <see cref="DisassemblyLineKind.Current"/> when it is in the window.</param>
        /// <returns>The lines, lowest address first; empty when the CPU has no disassembler.</returns>
        public static List<DisassemblyLine> Build(CpuBase cpu, uint address, int linesBefore, int linesAfter, uint currentPc)
        {
            DisassemblerBase? dis = cpu.DebuggerDisassembler;
            if (dis == null)
            {
                return new List<DisassemblyLine>();
            }
            uint[] history = new uint[CpuBase.PcHistoryCapacity];
            int n = cpu.CopyRecentPcs(history);
            uint? symbolStart = null;
            if (cpu.SymbolProvider is ISymbolProvider sp && sp.TryResolveAddress(address, out SymbolEntry sym))
            {
                symbolStart = sym.Address;
            }
            return Build(dis, new ReadOnlySpan<uint>(history, 0, n), symbolStart, address, linesBefore, linesAfter, currentPc);
        }

        /// <summary>
        /// Build the window from explicit inputs (the part <see cref="Build(CpuBase, uint, int, int, uint)"/> wraps).
        /// </summary>
        /// <param name="dis">The disassembler.</param>
        /// <param name="history">Recent instruction addresses, oldest first. The newest is taken as not run yet when it equals <paramref name="currentPc"/>.</param>
        /// <param name="symbolStart">Start of the symbol the address is in, if known.</param>
        /// <param name="address">The centre address.</param>
        /// <param name="linesBefore">Lines to try to show above the address.</param>
        /// <param name="linesAfter">Lines from the address on, the address line included.</param>
        /// <param name="currentPc">The program counter.</param>
        /// <returns>The lines, lowest address first.</returns>
        public static List<DisassemblyLine> Build(
            DisassemblerBase dis, ReadOnlySpan<uint> history, uint? symbolStart,
            uint address, int linesBefore, int linesAfter, uint currentPc)
        {
            int maxLen = dis.MaxInstructionLength < 1 ? 1 : dis.MaxInstructionLength;
            int align = dis.InstructionAlignment < 1 ? 1 : dis.InstructionAlignment;

            // What really ran. The newest entry is the current instruction, not yet run.
            HashSet<uint> executed = new HashSet<uint>();
            int histCount = history.Length;
            if (histCount > 0 && history[histCount - 1] == currentPc)
            {
                histCount--;
            }
            for (int i = 0; i < histCount; i++)
            {
                executed.Add(history[i]);
            }

            List<DisassemblyLine> result = new List<DisassemblyLine>();

            // ── Before ────────────────────────────────────────────────────
            if (linesBefore > 0)
            {
                uint backBytes = (uint)(linesBefore * maxLen);
                uint lo = address > backBytes ? address - backBytes : 0u;

                // Known starts in [lo, address), lowest first.
                List<uint> anchors = new List<uint>();
                for (int i = 0; i < histCount; i++)
                {
                    uint a = history[i];
                    if (a >= lo && a < address && !anchors.Contains(a)) anchors.Add(a);
                }
                if (symbolStart.HasValue && symbolStart.Value >= lo && symbolStart.Value < address && !anchors.Contains(symbolStart.Value))
                {
                    anchors.Add(symbolStart.Value);
                }
                anchors.Sort();

                List<DisassemblyLine> before = new List<DisassemblyLine>();
                uint top = address;   // lines found so far start here
                for (int i = 0; i < anchors.Count; i++)
                {
                    if (TryLanding(dis, anchors[i], address, DisassemblyLineKind.Decoded, executed, before))
                    {
                        top = anchors[i];
                        break;
                    }
                }

                // Fill the rest above with a guessed start (or the whole lot when no known start landed).
                if (before.Count < linesBefore && top > lo)
                {
                    bool exact = maxLen == align;
                    uint need = (uint)((linesBefore - before.Count) * maxLen);
                    uint from = top > need ? top - need : 0u;
                    from -= from % (uint)align;
                    List<DisassemblyLine> guessed = new List<DisassemblyLine>();
                    for (uint s = from; s < top; s += (uint)align)
                    {
                        guessed.Clear();
                        if (TryLanding(dis, s, top, exact ? DisassemblyLineKind.Decoded : DisassemblyLineKind.Unsure, executed, guessed))
                        {
                            guessed.AddRange(before);
                            before = new List<DisassemblyLine>(guessed);
                            break;
                        }
                    }
                }

                int skip = before.Count > linesBefore ? before.Count - linesBefore : 0;
                for (int i = skip; i < before.Count; i++) result.Add(before[i]);
            }

            // ── The address and after ────────────────────────────────────
            // The address right after the last line: where the instruction after it starts.
            // The lines before the address end at the address itself.
            long endOfLast = address;
            if (linesAfter > 0)
            {
                // One instruction more than asked for is decoded, so that the start of the
                // instruction AFTER the last line is known and the last line gets its real
                // length. (linesAfter + 1) * maxLen bytes always hold linesAfter + 1 instructions.
                Dictionary<uint, string> fwd = dis.Disassemble(address, (uint)Math.Min((long)address + ((long)linesAfter + 1) * maxLen, uint.MaxValue));
                List<uint> keys = new List<uint>(fwd.Keys);
                keys.Sort();
                int taken = 0;
                for (int i = 0; i < keys.Count && i < linesAfter; i++)
                {
                    uint a = keys[i];
                    DisassemblyLineKind kind = a == currentPc ? DisassemblyLineKind.Current
                        : executed.Contains(a) ? DisassemblyLineKind.Executed
                        : DisassemblyLineKind.Decoded;
                    result.Add(new DisassemblyLine(a, fwd[a], kind));
                    taken++;
                }

                if (taken > 0)
                {
                    if (taken < keys.Count)
                    {
                        endOfLast = keys[taken];
                    }
                    else
                    {
                        // No instruction was decoded after the last line: the decode stopped at
                        // the top of the address space. The last line then runs to that top, and
                        // never past the longest instruction this CPU has.
                        long top = Math.Min((long)keys[taken - 1] + maxLen, (long)uint.MaxValue + 1);
                        endOfLast = top;
                    }
                }
            }

            // Every line's length: the distance to the line after it; for the last, to endOfLast.
            for (int i = 0; i < result.Count; i++)
            {
                DisassemblyLine line = result[i];
                long next = i + 1 < result.Count ? result[i + 1].Address : endOfLast;
                long length = next - line.Address;
                if (length < 1 || length > maxLen)
                {
                    throw new InvalidOperationException(
                        "Disassembly window: the line at 0x" + line.Address.ToString("X") + " would be " + length
                        + " bytes long, and an instruction of this CPU is 1 to " + maxLen
                        + " bytes. The disassembler's answer and its MaxInstructionLength do not agree.");
                }
                result[i] = new DisassemblyLine(line.Address, line.Text, line.Kind, (int)length);
            }
            return result;
        }

        /// <summary>
        /// Decode from <paramref name="start"/>; when one instruction starts exactly at
        /// <paramref name="end"/>, add the lines before it to <paramref name="into"/> and return true.
        /// </summary>
        private static bool TryLanding(DisassemblerBase dis, uint start, uint end, DisassemblyLineKind kind, HashSet<uint> executed, List<DisassemblyLine> into)
        {
            Dictionary<uint, string> d = dis.Disassemble(start, end + 1);
            if (!d.ContainsKey(end))
            {
                return false;
            }
            List<uint> keys = new List<uint>(d.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                uint a = keys[i];
                if (a >= end) break;
                into.Add(new DisassemblyLine(a, d[a], executed.Contains(a) ? DisassemblyLineKind.Executed : kind));
            }
            return true;
        }
    }
}
