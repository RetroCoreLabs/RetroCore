//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // Lists of what was read and written in the shared memory, for finding faults.
    public partial class NDBusOctobus
    {
        // ---- DIAGNOSTIC: trace ND-100 writes to candidate 5MPM / parameter-area addresses,
        //      so the boot harness can locate where SINTRAN actually writes the VPARP test
        //      word (the architect's Bug-B: ND-500 addresses can resolve BELOW the window). ----
        private readonly object _mpmWriteLock = new object();
        // Combined ND-100 <-> shared-MPM access trace as a RING BUFFER (addr, 16-bit value,
        // IsWrite). Reads AND writes in issue order. A ring (not a capped List) is essential:
        // the interesting event (the CS-load VPARP self-consistency check) happens LATE, long
        // after early boot would fill a forward-capped list - the ring always keeps the most
        // recent MPM_RING_LEN accesses, so the failure region is captured. Ronny: use
        // ringbuffers where appropriate.
        private const int MPM_RING_LEN = 262144; // ~2 MB of tuples; covers CS-load comfortably
        private readonly (uint Addr, ushort Val, bool IsWrite)[] _mpmAccessRing
            = new (uint, ushort, bool)[MPM_RING_LEN];
        private int _mpmAccessHead;   // index where the NEXT access is written
        private long _mpmAccessTotal; // total accesses appended ever (for wrap detection)

        /// <summary>DIAGNOSTIC: when set, RecordMpmWrite/RecordMpmRead capture ND-100 accesses in the watch range.</summary>
        public bool TraceMpmWrites { get; set; }

        // Dedicated UNBOUNDED log of the low param region only (base .. base+0x1000). This is
        // where the VPARP self-consistency test word lives; it is small and written rarely,
        // so an unbounded list never evicts it (unlike the big ring, which the CS-image +
        // swapper traffic wraps many times over). Captures reads AND writes in order.
        private const uint PARAM_REGION_BASE = NDBusND500IF.DEFAULT_SHARED_MEMORY_START; // 0x420000
        private const uint PARAM_REGION_LEN = 0x1000;
        private readonly System.Collections.Generic.List<(uint Addr, ushort Val, bool IsWrite)> _paramLog
            = new System.Collections.Generic.List<(uint, ushort, bool)>();

        /// <summary>DIAGNOSTIC: snapshot the low param-region access log (never-evicted).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val, bool IsWrite)> SnapshotParamLog()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(uint, ushort, bool)>(_paramLog);
        }

        // Dedicated UNBOUNDED log of ALL window WRITES (no address filter). The steady state on
        // the octobus path is READ polling (X5ACT / mailbox spin), so writes are RARE - the big
        // read+write ring wraps many times over during CS-load and evicts the early mailbox-init
        // writes long before the dump. A writes-only unbounded list keeps EVERY write (X5BEX,
        // N5STA, queue-node body, X5ACT clears) for the whole run so we can prove whether SINTRAN
        // ever actually posts a real ND-500-bound message (N5STA:=MSGN500(1)) or only inits the
        // free-list head. Capped generously to bound worst-case memory. [diag 2026-07-21]
        // 2026-08-29: each entry now carries the ND-100 CALLER CONTEXT alongside the value.
        // Without it the log can prove a page frame was rewritten 24 times and still not name a
        // single writer - which is exactly where the 0x45A000 investigation stopped. Ctx packs the
        // ND-100 program counter in the low half and the interrupt level in the high half, the same
        // shape NDBusND500IF.Nd100TraceContext uses for the 3022's TracingRam (commit 94c81a4c7).
        // The PIL matters as much as the PC: SINTRAN runs its disc driver and its swapper on
        // DIFFERENT levels, so the level separates "the program did this" from "a driver did this"
        // even when both land in shared code.
        private readonly System.Collections.Generic.List<(uint Addr, ushort Val, uint Ctx, ushort Lret)> _writeLog
            = new System.Collections.Generic.List<(uint, ushort, uint, ushort)>();

        /// <summary>
        /// The ND-100 context to stamp on a logged 5MPM write: program counter in the low half,
        /// interrupt level in the high half.
        /// </summary>
        /// <remarks>
        /// Both values are plain statics updated by the ND-100 instruction loop, so a read from
        /// another thread can be torn or one instruction stale. That is acceptable for a diagnostic
        /// answering "which routine is doing this", and it must NOT be relied on for exact
        /// instruction attribution.
        /// </remarks>
        private static uint Nd100WriteContext()
        {
            return (uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPC
                 | ((uint)RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL << 16);
        }

        /// <summary>
        /// The managed thread id of whoever is performing this write, truncated to 8 bits.
        /// </summary>
        /// <remarks>
        /// The PC alone is NOT enough to name a writer, and reading it as though it were
        /// produces a confident wrong answer. Measured 2026-08-29: the top entry in the PC
        /// histogram was ST0PSYS+0o50, which is a poll loop executing LDATX - a READ - yet it
        /// stood at the head of a WRITE log with 166,430 writes against it. Either the static
        /// PC was read from a thread that is not the ND-100 instruction loop, or the writes
        /// come from somewhere else entirely while the ND-100 happens to sit in that loop.
        ///
        /// The thread id settles which, and only the PAIR can: a thread id proves two
        /// different writers touched a frame but cannot name either; a PC names a routine but
        /// cannot say the write came from it. Commit 94c81a4c7 makes exactly this point about
        /// the 3022's trace, having had a frame rewritten by a non-CPU thread and no way to
        /// say by what.
        ///
        /// Truncated to 8 bits because it is a DISCRIMINATOR, not an identifier - the question
        /// is only "same writer or different writer", and 8 bits answers that in the space the
        /// packed context word has left.
        /// </remarks>
        private static uint WritingThreadTag()
        {
            return (uint)(System.Threading.Thread.CurrentThread.ManagedThreadId & 0xFF) << 20;
        }

        /// <summary>DIAGNOSTIC: master enable for the never-evicted writes-only log. Independent of
        /// the big read+write ring (TraceMpmWrites) so a test can log writes without the read noise,
        /// or turn write-logging off entirely. Default OFF. [diag 2026-07-21]</summary>
        public bool WriteLogEnabled { get; set; }

        /// <summary>DIAGNOSTIC: inclusive-low byte address of the writes-only capture window.
        /// Default = the mailbox neighbourhood base (window start). Set to 0 to capture the whole
        /// 8 MB window (risks 1M-cap saturation from CS-image / buffer fills).</summary>
        public uint WriteLogFilterLo { get; set; } = 0x00420000;

        /// <summary>DIAGNOSTIC: exclusive-high byte address of the writes-only capture window.
        /// Default excludes the bulk CS-image / buffer fills at high offsets so the log never
        /// saturates and the LATE mailbox-message writes always survive.</summary>
        public uint WriteLogFilterHi { get; set; } = 0x0042E000;

        /// <summary>DIAGNOSTIC: hard cap on writes-only-log entries (0 = use the built-in 1M cap).</summary>
        /// <remarks>
        /// MEASURED 2026-08-29, and it is why this knob now gets used rather than left at its
        /// default: at the 1M cap two runs against DIFFERENT PACKS - one bailing at
        /// define-swap-file, one running through to a place-domain stall - produced write logs
        /// whose first 575,205 lines were IDENTICAL and whose PC histograms matched to the
        /// digit. A budget that a run's common prefix eats before the run diverges cannot say
        /// anything about what made the runs differ. Raise it past the point of divergence.
        /// </remarks>
        public int WriteLogCap { get; set; }

        /// <summary>DIAGNOSTIC: snapshot the never-evicted writes-only log (every in-window write in order).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val, uint Ctx, ushort Lret)> SnapshotWriteLog()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(uint, ushort, uint, ushort)>(_writeLog);
        }

        // ── Targeted Port-A (ND-100 side) WRITE capture ──────────────────────────────
        // Independent of TraceMpmWrites: called ONLY from ND100Memory's write path, so it
        // NEVER pays the read-trace cost. The octobus steady state is millions of mailbox
        // READ-polls; routing writes-only through here lets a probe watch exactly what
        // SINTRAN / ND-500-MON WRITES into a narrow region of the shared 5MPM (e.g. the
        // swapper page tables + code) without the full-boot slowdown that TraceMpmWrites
        // brings by hooking every read. Ordered, capped, address-filtered. [diag 2026-08-18
        // swapper leaf-table-vs-code 0x96-page skew hunt]
        /// <summary>DIAGNOSTIC: enable the targeted write-only Port-A capture. Default OFF.</summary>
        public bool PortAWriteCaptureEnabled { get; set; }
        /// <summary>DIAGNOSTIC: inclusive-low byte address of the Port-A capture window.</summary>
        public uint PortACaptureLo { get; set; }
        /// <summary>DIAGNOSTIC: exclusive-high byte address of the Port-A capture window.</summary>
        public uint PortACaptureHi { get; set; }
        /// <summary>DIAGNOSTIC: when true, skip val==0 writes so a page-zeroing pass does not consume the
        /// capture budget - only the REAL content writes (page-table PFN fills, code) are kept.</summary>
        public bool PortACaptureNonZeroOnly { get; set; }
        private readonly System.Collections.Generic.List<(uint Addr, ushort Val)> _portAWrites
            = new System.Collections.Generic.List<(uint, ushort)>();

        /// <summary>
        /// DIAGNOSTIC: byte address whose writers should be captured with a managed stack trace.
        /// Zero (the default) disables the capture entirely.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a managed stack and not a guest PC</b></para>
        /// The writes log records <c>CpuND100.DiagCurrentPC</c>, and the comment on
        /// <c>Nd100WriteContext</c> explains why that cannot name a writer - a previous session
        /// measured a READ instruction standing at the head of a write log with 166,430 writes
        /// against it. The thread id does not settle it either: OUR OWN C# runs on the ND-100
        /// thread inside IOX handlers, device callbacks and the octobus station's mailbox work, so
        /// a guest instruction and the emulator servicing a device are indistinguishable by thread.
        /// A managed stack names the writer outright, and says which of the two it is.
        ///
        /// <para><b>What it is for</b></para>
        /// The swapper stall (standoff 218) turns on one cell: ND-100 physical <c>0x428DB8</c> is
        /// written <c>00 00 8E 30</c> by SINTRAN and then zeroed, all four bytes, twice, each time
        /// immediately before <c>LNEWSWAP</c>'s first gate reads zero and parks the swapper.
        /// Whoever performs that zero write is the defect.
        ///
        /// <para><b>Cost</b></para>
        /// One integer comparison per MPM write when disabled. When enabled it keeps at most
        /// <c>WriterStackCaptureMax</c> traces, so a page-clearing sweep cannot fill memory.
        /// </remarks>
        public uint WriterStackCaptureAddr { get; set; }

        /// <summary>DIAGNOSTIC: how many stack traces to keep for <see cref="WriterStackCaptureAddr"/>.</summary>
        public int WriterStackCaptureMax { get; set; } = 12;

        private readonly System.Collections.Generic.List<string> _writerStacks
            = new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: the captured writer stacks, oldest first.</summary>
        public System.Collections.Generic.List<string> SnapshotWriterStacks()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<string>(_writerStacks);
        }

        /// <summary>
        /// DIAGNOSTIC: byte address to probe on EVERY MPM access, read and write alike. Zero disables.
        /// </summary>
        /// <remarks>
        /// <para><b>Why both directions, and why object identity</b></para>
        /// The swapper stall reduces to one cell: a store puts <c>0x8E30</c> at
        /// <c>0x428DBA</c> and a later load reads <c>0</c> from it, with no intervening write
        /// (standoff 222). The existing "writes-only" log cannot help decide why - it records reads
        /// too and prints every one with a <c>W</c>, which is what made 219-220 wrong.
        ///
        /// This records the DIRECTION explicitly and the identity of the memory object that served
        /// the access, so "the read and the write touched different storage" stops being a
        /// hypothesis and becomes a comparison of two numbers.
        /// </remarks>
        public uint CellProbeAddr { get; set; }

        /// <summary>
        /// DIAGNOSTIC: how many accesses to <see cref="CellProbeAddr"/> to keep. Keep-the-first,
        /// so this must be large enough to reach the phase being investigated.
        /// </summary>
        public int CellProbeMax { get; set; } = 400;

        private readonly System.Collections.Generic.List<string> _cellProbe
            = new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: the probe records, oldest first.</summary>
        public System.Collections.Generic.List<string> SnapshotCellProbe()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<string>(_cellProbe);
        }

        /// <summary>
        /// DIAGNOSTIC: record what the memory object holds IMMEDIATELY AFTER a store to
        /// <see cref="CellProbeAddr"/>, so "the write was issued" and "the write landed" stop
        /// being the same observation.
        /// </summary>
        /// <param name="addr">Byte address that was just written.</param>
        /// <param name="stored">Byte read straight back out of the same memory object.</param>
        /// <param name="bankId">Identity of that memory object.</param>
        /// <remarks>
        /// The cell probe sits where the write is ISSUED - before the byte/halfword split and the
        /// X5ACT activation hook - so it proves intent, not effect. Standoff 223 measured a write
        /// of 0x8E followed by a read of 0x0000 from the same bank with nothing in between; this
        /// closes the only unmeasured gap in that chain.
        /// </remarks>
        public void RecordCellReadback(uint addr, byte stored, int bankId)
        {
            if (CellProbeAddr == 0 || addr != CellProbeAddr) return;
            lock (_mpmWriteLock)
            {
                if (_cellProbe.Count >= 40) return;
                _cellProbe.Add($"RB 0x{addr:X8}->0x{stored:X2} bank=#{bankId} "
                               + $"pc={RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4}");
            }
        }

        /// <summary>DIAGNOSTIC: record one access to <see cref="CellProbeAddr"/>.</summary>
        /// <param name="addr">Byte address of the access.</param>
        /// <param name="val">Value written, or value returned by the read.</param>
        /// <param name="isWrite">True for a write, false for a read.</param>
        /// <param name="bankId">Identity of the memory object that served it.</param>
        public void RecordCellProbe(uint addr, ushort val, bool isWrite, int bankId)
        {
            if (CellProbeAddr == 0 || addr != CellProbeAddr) return;
            lock (_mpmWriteLock)
            {
                // KEEP-THE-FIRST-40 WAS A TRAP, not a budget. 2026-09-06: pointed at the ND-500
                // domain message's MCNO word to find who reads it, the list filled during BOOT
                // and every access during `run` - the only ones the question was about - fell off
                // the end. A cap that truncates the END of a run puts the interesting event out
                // of reach by construction; this is the same shape as the trap-log cap noted in
                // the friction-lessons memory. Settable, and much larger by default.
                if (_cellProbe.Count >= CellProbeMax) return;
                _cellProbe.Add($"{(isWrite ? "W" : "R")} 0x{addr:X8}=0x{val:X4} bank=#{bankId} "
                               + $"pc={RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4} "
                               + $"pil={RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL}");
            }
        }

        private void CaptureWriterStack(uint addr, ushort val)
        {
            if (WriterStackCaptureAddr == 0 || addr != WriterStackCaptureAddr) return;
            lock (_mpmWriteLock)
            {
                if (_writerStacks.Count >= WriterStackCaptureMax) return;
                _writerStacks.Add($"write 0x{addr:X8}=0x{val:X4} pc={RetroCore.CPU.ND100.CpuND100.DiagCurrentPC:X4} "
                                  + $"pil={RetroCore.CPU.ND100.CpuND100.DiagCurrentPIL}\n"
                                  + System.Environment.StackTrace);
            }
        }

        /// <summary>DIAGNOSTIC: record one ND-100 (Port-A) 16-bit write, if enabled and in-window.
        /// Called from ND100Memory's write path only (reads are never routed here).</summary>
        public void RecordPortAWrite(uint addr, ushort val)
        {
            // BEFORE the enable gate on purpose: the stack capture has its own address key and
            // must work without turning on the Port-A window (which filters zeros out, and zeros
            // are exactly what is being hunted here).
            CaptureWriterStack(addr, val);
            if (!PortAWriteCaptureEnabled) return;
            if (addr < PortACaptureLo || addr >= PortACaptureHi) return;
            if (PortACaptureNonZeroOnly && val == 0) return;
            lock (_mpmWriteLock)
                if (_portAWrites.Count < 500000)
                    _portAWrites.Add((addr, val));
        }

        /// <summary>DIAGNOSTIC: snapshot the targeted Port-A write capture (in issue order).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val)> SnapshotPortAWrites()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(uint, ushort)>(_portAWrites);
        }

        // One ring append under the lock (shared by read + write records).
        private void AppendMpmAccess(uint addr, ushort val, bool isWrite)
        {
            lock (_mpmWriteLock)
            {
                _mpmAccessRing[_mpmAccessHead] = (addr, val, isWrite);
                _mpmAccessHead = (_mpmAccessHead + 1) % MPM_RING_LEN;
                _mpmAccessTotal++;
                // Param-region: unbounded (cap generously to bound worst-case memory).
                if (addr >= PARAM_REGION_BASE && addr < PARAM_REGION_BASE + PARAM_REGION_LEN
                    && _paramLog.Count < 200000)
                    _paramLog.Add((addr, val, isWrite));
                // Writes-only, gated to a CONFIGURABLE window [WriteLogFilterLo..WriteLogFilterHi).
                // Default window = the mailbox neighbourhood [0x420000..0x42E000): covers BOTH the
                // carved mailbox (header @window-base 0x420000, ext-block 0x420100, X5ACT 0x42010A)
                // AND the self-discovered candidate (header 0x428800, ext-block 0x428900) AND the
                // queue nodes (0x42BExx/0x42C1xx), while EXCLUDING the bulk CS-image / buffer fills
                // at high offsets (0x4FDxxx, 0x50Dxxx, 0xC1Fxxx) that saturated the earlier
                // whole-window log at 1M and evicted the LATE mailbox-message writes. Set the filter
                // to [0, uint.Max) to capture the whole window. [diag 2026-07-21]
                if (WriteLogEnabled && addr >= WriteLogFilterLo && addr < WriteLogFilterHi
                    && _writeLog.Count < (WriteLogCap > 0 ? WriteLogCap : 1000000))
                    _writeLog.Add((addr, val, Nd100WriteContext() | WritingThreadTag(),
                        RetroCore.CPU.ND100.CpuND100.DiagCurrentL));
            }
        }

        /// <summary>DIAGNOSTIC: record one ND-100 16-bit WRITE (called from ND100Memory's write path).</summary>
        public void RecordMpmWrite(uint addr, ushort val)
        {
            if (!TraceMpmWrites)
                return;
            AppendMpmAccess(addr, val, true);
        }

        /// <summary>DIAGNOSTIC: record one ND-100 16-bit READ (called from ND100Memory's read path).</summary>
        public void RecordMpmRead(uint addr, ushort val)
        {
            // Targeted CS-load read-back capture: the station arms a short read-capture
            // window after a CMRWC(0x15) so we can see the MPM addresses JRWCS reads the
            // control-store dump from (region 25 data + region 23 addend) - runtime addresses
            // not statically determinable [carve CMRWC/DUCS 2026-07-19]. Cheap no-op otherwise.
            for (int i = 0; i < _nd5000Stations.Count; i++)
                _nd5000Stations[i].NoteMpmRead(addr, val);
            if (!TraceMpmWrites)
                return;
            AppendMpmAccess(addr, val, false);
        }

        /// <summary>DIAGNOSTIC: snapshot the ring in oldest-&gt;newest order (address, 16-bit value, IsWrite).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val, bool IsWrite)> SnapshotMpmAccess()
        {
            lock (_mpmWriteLock)
            {
                int n = (int)System.Math.Min(_mpmAccessTotal, (long)MPM_RING_LEN);
                var result = new System.Collections.Generic.List<(uint, ushort, bool)>(n);
                // If wrapped, the oldest live entry sits at _mpmAccessHead; else at 0.
                int start = _mpmAccessTotal <= MPM_RING_LEN ? 0 : _mpmAccessHead;
                for (int i = 0; i < n; i++)
                    result.Add(_mpmAccessRing[(start + i) % MPM_RING_LEN]);
                return result;
            }
        }

        /// <summary>DIAGNOSTIC: snapshot only the WRITES (back-compat with the write-only harness view).</summary>
        public System.Collections.Generic.List<(uint Addr, ushort Val)> SnapshotMpmWrites()
        {
            var all = SnapshotMpmAccess();
            var result = new System.Collections.Generic.List<(uint, ushort)>();
            // Explicit index loop (no LINQ per project rules).
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].IsWrite)
                    result.Add((all[i].Addr, all[i].Val));
            }
            return result;
        }

        // ---- DIAGNOSTIC: trace frames delivered station -> ND-100 (what SINTRAN reads) ----
        private readonly System.Collections.Generic.List<(ushort Frame, byte Src)> _inboundFrameTrace
            = new System.Collections.Generic.List<(ushort, byte)>();

        /// <summary>DIAGNOSTIC: when set, capture every station->ND-100 frame in OnFrameFromOctobus.</summary>
        public bool TraceInboundFrames { get; set; }

        /// <summary>DIAGNOSTIC: snapshot the captured station->ND-100 frames.</summary>
        public System.Collections.Generic.List<(ushort Frame, byte Src)> SnapshotInboundFrames()
        {
            lock (_mpmWriteLock)
                return new System.Collections.Generic.List<(ushort, byte)>(_inboundFrameTrace);
        }
    }
}
