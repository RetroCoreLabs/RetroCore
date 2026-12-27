//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// An <see cref="IMicroMemory"/> decorator that LOGS every guest access, into the same writer a
    /// <see cref="MicroStateTrace"/> is using, so the register trace and the memory trace come out as
    /// ONE ordered story.
    ///
    /// WHY THIS EXISTS. <see cref="MicroStateTrace"/> states its own blind spot plainly: it records
    /// registers and a window of SRF, and NOT guest memory. That is fine for "which register changed",
    /// but the thing we actually need is a REPLAY SPECIFICATION for the macrocode CPU - what the real
    /// microcode does when the control store and the swapper are loaded, in enough detail to reproduce
    /// it without guessing. Half of that behaviour is memory traffic: which PCB word was read, in which
    /// order, at what width, and what value came back. A register-only trace shows a value ARRIVING in
    /// a register and leaves its source to inference, which is exactly the kind of gap that has been
    /// filled with a plausible wrong answer on this project before.
    ///
    /// It also replaces a duplication problem. Before this class there were SEVEN near-identical
    /// private recording-memory decorators across the test files (RecordingMemory, WriteTracingMemory,
    /// RecordingMicroMemory, TraceWriteMemory, PcbReadLogMemory, LastReadMemory, ProbeMemory) - each
    /// with its own idea of the line format, so two traces could not be compared without re-reading
    /// both implementations. One decorator, one format.
    ///
    /// LINE FORMAT, chosen to sort and diff next to the state lines:
    /// <code>
    /// t=1234 MEM R w4 @00000900 = 00006000  CS=015033
    /// t=1234 MEM W w2 @00002804 = 00000003  CS=015721
    /// </code>
    /// The tick number is <see cref="MicroStateTrace.Ticks"/> PLUS ONE, because the state trace counts
    /// a tick when it ENDS while memory is touched in the middle of it: without the +1 every memory
    /// access would appear to belong to the previous microword. Addresses and values are hex (they are
    /// data addresses, not control-store addresses); CS is octal, like every microcode address.
    ///
    /// ORDERING GUARANTEE, and its one limit: accesses are written the moment they happen, so within a
    /// tick they appear in true execution order, ahead of that tick's state line (which can only be
    /// emitted once the word has finished and the sequencer has picked the next address). So a tick
    /// reads as: its memory accesses, then its register deltas. The limit is the EXUC sneak - a sneak
    /// body runs under the same Mpc, so its accesses carry the same CS as the fetched word's. The
    /// state line for that tick says <c>[EXUC sneak: ...]</c>; treat the memory lines the same way.
    ///
    /// Cost when no writer is attached is one null test per access.
    /// </summary>
    public sealed class TracingMicroMemory : IMicroMemory
    {
        private readonly IMicroMemory _inner;
        private readonly TextWriter _out;
        private readonly MicroStateTrace? _clock;

        /// <summary>Accesses seen (both directions), whether or not they passed the window filter.</summary>
        public long Accesses;

        /// <summary>Lines actually written - i.e. accesses that passed the window filter.</summary>
        public long Lines;

        /// <summary>
        /// Optional address window. When <see cref="WindowLength"/> is non-zero, only accesses inside
        /// [<see cref="WindowStart"/>, <see cref="WindowStart"/> + <see cref="WindowLength"/>) are
        /// logged. A cold boot touches memory millions of times; a window is what turns that into a
        /// readable answer about one structure (a PCB, a message, a context block).
        /// </summary>
        public uint WindowStart;

        /// <summary>Length of the address window in bytes; 0 means "log everything".</summary>
        public uint WindowLength;

        /// <summary>When false, reads are not logged. Writes-only is the usual setting when the
        /// question is "what did this routine PRODUCE".</summary>
        public bool CaptureReads = true;

        /// <summary>When false, writes are not logged.</summary>
        public bool CaptureWrites = true;

        /// <summary>
        /// Wraps <paramref name="inner"/> and logs to <paramref name="writer"/>.
        /// </summary>
        /// <param name="inner">The real memory. Every access is passed through unchanged.</param>
        /// <param name="writer">Where the lines go. Use the SAME writer as the state trace to interleave.</param>
        /// <param name="clock">
        /// The state trace whose tick counter numbers the lines. Optional: without it the lines carry
        /// t=-1, which still records ORDER but cannot be lined up against register deltas - so pass it
        /// whenever both traces are running.
        /// </param>
        public TracingMicroMemory(IMicroMemory inner, TextWriter writer, MicroStateTrace? clock = null)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _out = writer ?? throw new ArgumentNullException(nameof(writer));
            _clock = clock;
        }

        /// <summary>
        /// Optional callback on every READ, called with (byteAddress, byteWidth, value) BEFORE the
        /// window filter and regardless of <see cref="CaptureReads"/>. This is how a harness builds a
        /// structured table (e.g. "which context-block offset was read, in what order") without
        /// re-parsing the text file it is simultaneously writing - parsing your own trace back is a
        /// second chance to get the format wrong.
        /// </summary>
        public Action<uint, int, uint>? ReadObserver;

        /// <summary>The write-side counterpart of <see cref="ReadObserver"/>.</summary>
        public Action<uint, int, uint>? WriteObserver;

        /// <summary>The control-store address to stamp on each line. The harness updates this from
        /// <c>cpu.State.Mpc</c>; left at -1 the lines simply carry no CS, which is honest rather than
        /// wrong. Set it per tick, NOT per access - a sneak shares the fetched word's address.</summary>
        public int CurrentCs = -1;

        /// <inheritdoc/>
        public uint Read(uint byteAddress, int byteWidth)
        {
            uint value = _inner.Read(byteAddress, byteWidth);
            Accesses++;
            ReadObserver?.Invoke(byteAddress, byteWidth, value);
            if (CaptureReads && InWindow(byteAddress))
            {
                Emit('R', byteAddress, byteWidth, value);
            }
            return value;
        }

        /// <inheritdoc/>
        public void Write(uint byteAddress, int byteWidth, uint value)
        {
            _inner.Write(byteAddress, byteWidth, value);
            Accesses++;
            WriteObserver?.Invoke(byteAddress, byteWidth, value);
            if (CaptureWrites && InWindow(byteAddress))
            {
                Emit('W', byteAddress, byteWidth, value);
            }
        }

        /// <summary>True when the address passes the (optional) window filter.</summary>
        private bool InWindow(uint byteAddress)
        {
            if (WindowLength == 0)
            {
                return true;
            }
            return byteAddress >= WindowStart && byteAddress < WindowStart + WindowLength;
        }

        /// <summary>Writes one access line. Built with explicit appends - no interpolation allocation
        /// per access in the hot path beyond the string the writer needs.</summary>
        private void Emit(char dir, uint byteAddress, int byteWidth, uint value)
        {
            // +1: the state trace increments Ticks when a tick ENDS, and this access happened during
            // that tick. Without the +1 every memory line lands one microword too early.
            long t = _clock != null ? _clock.Ticks + 1 : -1;
            string cs = CurrentCs >= 0
                ? "  CS=" + Convert.ToString(CurrentCs, 8).PadLeft(6, '0')
                : string.Empty;
            _out.WriteLine($"t={t} MEM {dir} w{byteWidth} @{byteAddress:X8} = {value:X8}{cs}");
            Lines++;
        }
    }
}
