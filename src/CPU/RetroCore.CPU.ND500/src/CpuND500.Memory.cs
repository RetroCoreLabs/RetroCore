//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Abstractions.Memory;

namespace RetroCore.CPU.ND500
{
    public partial class CpuND500
    {
        /// <summary>
        /// Opt-in runaway guard for attached-process execution (octobus / D4). When true,
        /// an instruction fetch attempted while the PROGRAM MMU is disabled raises a fatal
        /// Page Fault (PGF) instead of decoding physical memory - a real ND-500 process
        /// always runs mapped, so an MMU-off fetch means the CPU was activated without valid
        /// context (the reset "PC=0" runaway). OFF by default so physical-execution unit
        /// tests are unaffected; the boot/octobus harness sets it true. See FetchVirtualMemory.
        /// </summary>
        public bool TrapUnmappedFetch { get; set; } = false;

        // ── R1 physical-access routing: ONE backing store ──────────────────
        // The two-backing-store gap (CpuND500 survey 2026-07-17, architecture
        // doc R1 ground truth #1): the mailbox engine's 13B/14B downloads land
        // in the MPM RAM, while the CPU fetched only from SystemBus - code
        // downloaded via the mailbox was invisible to execution. Live-proven
        // memory model (MEM-CONF 2026-07-16): ND-500 address ZERO = the MPM
        // window start - on these systems the ND-500's memory IS the multiport
        // memory. So when MPM is attached (SetMpmMemory), physical accesses
        // route to the MPM RAM: bit-31 convention (offset = a & 0x7FFFFFFF)
        // and plain physical addresses below the window size are the SAME
        // bytes the ND-100 window exposes. SystemBus remains the fallback for
        // addresses beyond the window and the only path when no MPM is
        // attached (all pre-R1 tests construct the CPU without MPM - their
        // behavior is unchanged).

        private bool RouteToMpm(uint physicalAddress, out uint mpmOffset)
        {
            if (_mpmMemory != null)
            {
                if (IND500Cpu.IsMpmAddress(physicalAddress))
                {
                    // Bit-31 = the MPM convention, PERIOD: even out-of-window
                    // offsets stay on the MPM side so the MPM helpers' bounds
                    // guards apply (read 0xFF / dropped write with log) instead
                    // of leaking a 0x80xxxxxx address into the SystemBus where
                    // the memory mask would silently wrap it.
                    mpmOffset = physicalAddress & 0x7FFFFFFF;
                    return true;
                }
                if (physicalAddress < _mpmSize)
                {
                    mpmOffset = physicalAddress;
                    return true;
                }
            }
            mpmOffset = 0;
            return false;
        }

        private byte ReadPhysical8(uint physicalAddress, MemoryAccessType ma)
        {
            if (RouteToMpm(physicalAddress, out uint off))
            {
                byte v = ReadMpmByte(off);
                // Only the byte fetch path carries the I/D distinction (Execute = a
                // program fetch; otherwise a data load). 16/32-bit accesses are data.
                byte space = (ma & MemoryAccessType.Execute) != 0
                    ? RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceInstruction
                    : RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData;
                TraceMpm500(false, off, v, 1, space);
                return v;
            }
            return Bus.ReadMemory(physicalAddress, ma);
        }

        /// <summary>
        /// DIAGNOSTIC: ND-500 PHYSICAL byte address to watch for writes. Zero disables.
        /// </summary>
        /// <remarks>
        /// Standoff 254: SINTRAN's answer writes 0x00008E30 into the swapper's SWPINFO variable at
        /// logical 0x080240B4 / physical 0x0004D8B4, the value reads back correctly by BOTH the
        /// physical and the virtual path immediately afterwards, and the ND-500 program reads ZERO
        /// from it on its next monitor call. So it is destroyed while the guest runs.
        ///
        /// Every write width is hooked, not just the 32-bit one: a cell cleared by two byte stores
        /// and a cell never written look identical to a 32-bit-only watch, and this project has
        /// already measured that exact split on the ND-100 side.
        ///
        /// This is the technique that named the ND-100-side writer in one run (standoff 241) after
        /// several sections of theorising. Four theories have been refuted since; a stack trace
        /// cannot be fooled by which candidate sounds best.
        /// </remarks>
        public static uint Nd500PhysWatchAddr;

        /// <summary>DIAGNOSTIC: captured writer records for <see cref="Nd500PhysWatchAddr"/>.</summary>
        public static readonly System.Collections.Generic.List<string> Nd500PhysWatchLog
            = new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: how many bytes either side of the watch address to record.</summary>
        public static uint Nd500PhysWatchSpan = 3;

        /// <summary>DIAGNOSTIC: maximum records kept.</summary>
        public static int Nd500PhysWatchMax = 24;

        /// <summary>
        /// DIAGNOSTIC: ADDITIONAL physical write-watch addresses, each with the same span as
        /// <see cref="Nd500PhysWatchAddr"/>. Lets several bytes be watched in ONE run - the case it
        /// was added for (2026-09-12) is the FINDX allocate-decision discriminator: the PT-page
        /// TRAILER byte (offset 0o3777 of a page-table frame, the byte FINDX reads and compares to
        /// 0o75/0o76) for a WORKING segment vs a FAILING one, plus the two DSEG allocate bitmaps
        /// FINDX also keys on. Watching all of them together, with the writer PC/CED/PS on each hit,
        /// shows WHO stamps the working segment and never the failing one - the fix site. Empty by
        /// default; the single-address <see cref="Nd500PhysWatchAddr"/> still works on its own.
        /// </summary>
        public static readonly System.Collections.Generic.List<uint> Nd500PhysWatchAddrs
            = ParseNd500PhysWatchAddrs();

        /// <summary>
        /// Populate <see cref="Nd500PhysWatchAddrs"/> from RETROCORE_ND500_PHYSWATCH_ADDRS - a
        /// comma/space/semicolon-separated list of HEX physical byte addresses - so the extra watch
        /// points can be set from the environment without editing the shared harness. Empty/unset =
        /// no extra addresses (the single Nd500PhysWatchAddr still works on its own). Pairs with the
        /// harness's existing RETROCORE_ND500_PHYSWATCH_ADDR/_SPAN wiring (which also bumps
        /// Nd500PhysWatchMax to 4000 and clears the log).
        /// </summary>
        private static System.Collections.Generic.List<uint> ParseNd500PhysWatchAddrs()
        {
            var list = new System.Collections.Generic.List<uint>();
            string e = System.Environment.GetEnvironmentVariable("RETROCORE_ND500_PHYSWATCH_ADDRS");
            if (!string.IsNullOrEmpty(e))
            {
                string[] toks = e.Split(new[] { ',', ' ', ';' }, System.StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < toks.Length; i++)
                {
                    string t = toks[i].Trim();
                    if (t.StartsWith("0x") || t.StartsWith("0X")) t = t.Substring(2);
                    if (uint.TryParse(t, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out uint a))
                        list.Add(a);
                }
            }
            return list;
        }

        /// <summary>True when <paramref name="physicalAddress"/> is within <see cref="Nd500PhysWatchSpan"/>
        /// of <paramref name="w"/>; a watch address of 0 is treated as unset.</summary>
        private static bool InNd500PhysWatchSpan(uint physicalAddress, uint w)
        {
            if (w == 0) return false;
            uint lo = w >= Nd500PhysWatchSpan ? w - Nd500PhysWatchSpan : 0;
            return physicalAddress >= lo && physicalAddress <= w + Nd500PhysWatchSpan;
        }

        private void NoteNd500PhysWrite(uint physicalAddress, uint value, int width)
        {
            if (Nd500PhysWatchLog.Count >= Nd500PhysWatchMax) return;

            bool hit = InNd500PhysWatchSpan(physicalAddress, Nd500PhysWatchAddr);
            if (!hit)
            {
                // Any of the additional watch addresses (FINDX discriminator inputs, etc.).
                var list = Nd500PhysWatchAddrs;
                for (int i = 0; i < list.Count && !hit; i++)
                    hit = InNd500PhysWatchSpan(physicalAddress, list[i]);
            }
            if (!hit) return;

            // clk stamp added [Ronny 2026-09-12]: distinguishes BOOT writes (low clk, before the 412B
            // connect) from CONNECT-window writes (clk~33-2570) - the key to "is psn14's descriptor
            // updated at connect". The C# StackTrace is dropped (it bloated the ring); the ND-500 PC is
            // the writer identity we actually use.
            lock (Nd500PhysWatchLog)   // static list, one writer thread per ND-5000 CPU
            Nd500PhysWatchLog.Add(
                $"@clk{RetroCore.CPU.ND500.Nd500EventClock.Peek()} [w{width}] phys 0x{physicalAddress:X8} := 0x{value:X8}  P=0x{regs.PC:X8} CED=0x{regs.CED:X8} PS={regs.PS}");
        }

        private void WritePhysical8(uint physicalAddress, byte value, MemoryAccessType ma)
        {
            NoteNd500PhysWrite(physicalAddress, value, 1);
            MonTraceNoteMem(true, physicalAddress, value, 1);
            if (RouteToMpm(physicalAddress, out uint off))
            {
                WriteMpmByte(off, value);
                TraceMpm500(true, off, value, 1, RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData);
                return;
            }
            Bus.WriteMemory(physicalAddress, value, ma);
        }

        private ushort ReadPhysical16(uint physicalAddress)
        {
            if (RouteToMpm(physicalAddress, out uint off))
            {
                // Big-endian halfword - the same byte pair Port A exposes.
                ushort v = (ushort)((ReadMpmByte(off) << 8) | ReadMpmByte(off + 1));
                TraceMpm500(false, off, v, 2, RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData);
                MonTraceNoteMem(false, physicalAddress, v, 2);
                return v;
            }
            ushort bv = Bus.ReadMemory16(physicalAddress);
            MonTraceNoteMem(false, physicalAddress, bv, 2);
            return bv;
        }

        private void WritePhysical16(uint physicalAddress, ushort value)
        {
            NoteNd500PhysWrite(physicalAddress, value, 2);
            MonTraceNoteMem(true, physicalAddress, value, 2);
            if (RouteToMpm(physicalAddress, out uint off))
            {
                WriteMpmByte(off, (byte)(value >> 8));
                WriteMpmByte(off + 1, (byte)(value & 0xFF));
                TraceMpm500(true, off, value, 2, RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData);
                return;
            }
            Bus.WriteMemory16(physicalAddress, value);
        }

        internal uint ReadPhysical32(uint physicalAddress)
        {
            if (RouteToMpm(physicalAddress, out uint off))
            {
                uint v = ReadMpmWord32(off);
                TraceMpm500(false, off, v, 4, RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData);
                MonTraceNoteMem(false, physicalAddress, v, 4);
                return v;
            }
            uint bv = Bus.ReadMemory32(physicalAddress);
            MonTraceNoteMem(false, physicalAddress, bv, 4);
            return bv;
        }

        internal void WritePhysical32(uint physicalAddress, uint value)
        {
            NoteNd500PhysWrite(physicalAddress, value, 4);
            MonTraceNoteMem(true, physicalAddress, value, 4);
            if (RouteToMpm(physicalAddress, out uint off))
            {
                WriteMpmWord32(off, value);
                TraceMpm500(true, off, value, 4, RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData);
                return;
            }
            Bus.WriteMemory32(physicalAddress, value);
        }

        /// <summary>
        /// FETCH instruction from ND Memory (ie read memory for execution)
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <returns></returns>
        public uint FetchVirtualMemory(uint virtualAddress)
        {
            if (Bus == null) return 0;

            // ALREADY ABORTED - bail without raising a SECOND trap (2026-08-24, measured).
            //
            // Both RaiseTrap calls below end `return 0x00; // unreached: PGF is fatal, RaiseTrap
            // threw above`. That is true only with NO TrapSink attached. With one, a fatal trap
            // does NOT throw: it parks StopMode.WAIT, hands the trap record to the ND-100 and
            // RETURNS - so the fetch falls through to `return 0x00`, the decoder takes that zero
            // as an opcode byte, fetches the NEXT byte, and faults again on the same
            // instruction.
            //
            // Measured on the cpu-stat domain, whose first instruction fetch page-faults (which
            // is correct - demand paging):
            //     TRAP-STOP trap=46B pc=0x08000004 addr=0x08000004 -> msgByte=0x00420E30
            //     TRAP-STOP DECLINED trap=46B pc=0x08000004 addr=0x08000004
            // back to back, with no SINTRAN message between them. The FIRST report is correct;
            // the second arrives after the answer has consumed ActiveProcessMessageAddress, so
            // it is dropped - and the process is left hanging, which SINTRAN reports as
            // "The Swapper stopped".
            //
            // RaiseTrap already sets InstructionAborted for the non-ignorable/fatal class, and
            // the split data accesses in this file all check it between bytes. The instruction
            // FETCH path was the one place that did not.
            if (InstructionAborted) return 0;

            MemoryAccessType ma = MemoryAccessType.Read | MemoryAccessType.Execute;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            // Opt-in runaway guard (attached-process execution, e.g. octobus/D4).
            // A real ND-500 process ALWAYS runs mapped: the swapper and every domain
            // turn the program MMU on at entry. So if we are fetching an instruction
            // while the program MMU is DISABLED, the CPU was activated without valid
            // context (the reset/master-clear "PC=0" state) and, with the MMU off, the
            // identity map would let it decode physical zeros forever = the documented
            // "run away to PC=0" crash. Treat it as a program Page Fault (PGF, fatal)
            // so the CPU STOPS and reports to the ND-100 instead of running away.
            // OFF by default so physical-execution unit tests (which legitimately run
            // MMU-off) are unaffected; only the attached-process harness opts in.
            if (TrapUnmappedFetch && !programMMUEnabled)
            {
                RaiseTrap(TrapCondition.PGF, regs.PC, virtualAddress,
                    "instruction fetch with program MMU disabled - no mapped area (CPU not properly started)");
                return 0x00; // unreached: PGF is fatal, RaiseTrap threw above
            }

            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // Instruction fetch whose PC does not resolve to a present mapping.
                // Per ND-500 Reference Manual ND-05.009.4 chapter 6 (Table 10 bit 38):
                // an unmapped/not-present PROGRAM reference is a Page Fault (PGF) -
                // category FATAL, timing "During" - which ABORTS the instruction and is
                // reported to the I/O processor (the ND-100); it must NOT silently read
                // 0 and keep decoding. The real B30 microcode does the same
                // (MmsUnit.Translate PageFault -> CpuND5000UC.RaiseTrap(0o46)).
                // The previous "return 0x00 (Memory Management disabled)" fall-through
                // let the CPU decode zero opcodes forever = the "run away to PC=0" bug.
                // RaiseTrap(PGF) is FATAL so it throws CPUException here: TickCpu catches
                // it and StopCpuWithReason(CRASHED) - or, with a TrapSink, parks WAIT and
                // hands the trap record (STOPR=TRAPCODE, TRAPN=0o46) to the ND-100. PC is
                // preserved at the faulting instruction (restartable), per the manual.
                // THE WALK MAY HAVE ALREADY RAISED AND REPORTED THIS FAULT.
                //
                // TryMapVirtualToPhysical -> TranslateVirtualAddress -> TranslateThroughPst
                // calls SetMmuFault and TriggerPageFault itself for a zero PST entry, which
                // raises PGF with the full MMU context. With a TrapSink attached RaiseTrap
                // does NOT throw - it parks WAIT, hands the record to the ND-100 and RETURNS,
                // clearing the fault latch on the way out. Control then unwinds to here with
                // the translate having returned false, and raising a SECOND PGF overwrites a
                // good report with an information-free one: no SetMmuFault runs on this path,
                // so mms and psn are both zero.
                //
                // MEASURED on cpu-stat: two traps at 0x08000004, both faultSeq=1 - the walk
                // latched exactly once - the second carrying mms=0x0000 psn=0. SINTRAN decoded
                // that empty record as "Physical segment no. 0B" and "Contents of Physical
                // segment Table = 0", had nothing to page in, and stopped the swapper.
                //
                // The `// unreached` comment below was the same wrong assumption that hid this:
                // it is only true with NO sink attached. InstructionAborted is set by RaiseTrap
                // for the non-ignorable/fatal class, so it is exactly the flag that says "a trap
                // for this access has already been delivered".
                if (InstructionAborted) return 0x00;

                RaiseTrap(TrapCondition.PGF, regs.PC, virtualAddress,
                    "instruction fetch: address not present / unmapped (program page fault)");
                return 0x00; // only reached with NO TrapSink, where RaiseTrap throws above
            }

            return ReadPhysical8(physicalAddress, ma);
        }




        /// <summary>
        /// READ instruction from ND-500 Memory (ie read memory for data)
        /// </summary>
        /// <param name="virtualAddress"></param>
        /// <returns></returns>
        public uint ReadVirtualMemory(uint virtualAddress)
        {
            if (Bus == null) return 0;
            NoteDataAddress(virtualAddress, false);
            WatchRead(virtualAddress, 1);

            MemoryAccessType ma = MemoryAccessType.Read;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // COUNT IT. This branch means the translation reported a fault but the trap
                // was never dispatched, so InstructionAborted stays clear and the caller
                // treats the ZERO returned below as a real value it just read. That is
                // indistinguishable from "the cell holds zero" at the instruction level -
                // and Logger.Dbg at LogLevel.Machine reaches no capture on the Gate5R lane,
                // so the only existing report of it was invisible where it matters.
                // Recorded into the ring in CpuND500.UncaughtFaults.cs, not just counted:
                // "was THIS access one of them" is the question a counter cannot answer.
                NoteUncaughtProtectionFault(virtualAddress, 1, isWrite: false);
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return 0x00; // In case we hade a Memory Protection but it wasn't caught => Memory Management disabled
            }

            uint value8 = ReadPhysical8(physicalAddress, ma);
            // Data-read trail - see CpuND500.ReadTrail.cs. No-op unless ReadTrailDepth is set.
            NoteDataRead(virtualAddress, physicalAddress, 1, value8, dataMMUEnabled);
            return value8;

        }

        /// <summary>
        /// Opt-in data watchpoint: ND500_WATCH_ADDR=&lt;hex virtual address&gt; logs every write
        /// touching that byte (value + PC + instruction start) at Machine level. Built for the
        /// LINKER-B01 hunt: a static DATA byte held 0x30 after load but read 0x20 at run time,
        /// and neither the PC-gated instruction trace nor the MON log can see which store did it -
        /// the frame/instruction logs show operands, not every effective address. Watch range is
        /// a single byte; multi-byte writes report when they cover it. Zero cost when unset
        /// (nullable check only).
        /// </summary>
        private static readonly uint? WatchWriteAddr = ParseWatchAddr();

        // ── WHERE THE WATCHPOINT ACTUALLY WRITES [ND500_WATCH_LOG=<path>] ──────
        //
        // The Logger.Log calls above emit at LogLevel.Machine, and MEASURED 2026-08-26 that
        // level reaches NO Gate5R capture: a boot log contains zero Machine-level lines, so a
        // watchpoint armed on this lane produced a confident EMPTY answer. That is the third
        // instrument this session found writing where the lane does not read (the MON-ROLE
        // first-sighting lines and the servicer log were the others), and the failure mode is
        // always the same: the probe looks armed, the run looks clean, and the absence gets
        // reported as evidence.
        //
        // So it also writes to a plain file when ND500_WATCH_LOG names one - the same shape as
        // ND500_MONLOG and ND500_HEAPLOG, which ARE read. STAMPED with the shared event
        // sequence, so a load from a watched cell can be ordered against the MON call that
        // wrote it and the trap that followed - which is the entire reason this watch is being
        // armed (does reg 2 at the divide-by-zero derive from a MON answer, or not).
        private static System.IO.StreamWriter s_watchLog;
        private static bool s_watchLogTried;

        private static void WatchLog(string line)
        {
            if (!s_watchLogTried)
            {
                s_watchLogTried = true;
                string path = Environment.GetEnvironmentVariable("ND500_WATCH_LOG");
                if (!string.IsNullOrWhiteSpace(path))
                {
                    try
                    {
                        s_watchLog = new System.IO.StreamWriter(path, false) { AutoFlush = true };
                        s_watchLog.WriteLine("# ND-500 data watchpoint - [seq] then the access");
                    }
                    catch (System.IO.IOException) { s_watchLog = null; }
                    catch (UnauthorizedAccessException) { s_watchLog = null; }
                }
            }
            if (s_watchLog == null) return;
            try { s_watchLog.WriteLine($"[{Nd500EventClock.Next()}] {line}"); }
            catch (System.IO.IOException) { }
        }
        private static uint? ParseWatchAddr()
        {
            string t = Environment.GetEnvironmentVariable("ND500_WATCH_ADDR");
            if (string.IsNullOrEmpty(t)) return null;
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t.Substring(2);
            return uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out uint v) ? v : (uint?)null;
        }

        private void WatchWrite(uint virtualAddress, int span, ulong value)
        {
            if (WatchWriteAddr is uint w && virtualAddress <= w && w < virtualAddress + (uint)span)
            {
                // NAME THE PROCESS, NOT JUST THE PC. The watch address is a VIRTUAL address and
                // every ND-500 process has its own low addresses, so the swapper (PS=3) and the
                // user domain (PS=10) both write cell 0x24 and a PC-only line cannot say which.
                // Same attribution gap that made a stale operand record read as a live one
                // [standoff 275] - carry PS/CED and the frame base with every hit.
                string wctx = $"PS={regs.PS} CED={regs.CED} B=0x{regs.B:X8} L=0x{regs.L:X8}";
                Logger.Log($"[WATCH] write 0x{value:X} ({span}B) at 0x{virtualAddress:X8} covers watch 0x{w:X8} PC=0x{regs.PC:X8} instr=0x{_currentInstructionAddress:X8} {wctx}", Logger.LogLevel.Machine);
                WatchLog($"write 0x{value:X} ({span}B) at 0x{virtualAddress:X8} covers watch 0x{w:X8} PC=0x{regs.PC:X8} instr=0x{_currentInstructionAddress:X8} {wctx}");
            }
            RecordWatchHit(virtualAddress, span, value, true);
        }

        /// <summary>Read side of the ND500_WATCH_ADDR instrument - same address, logs consumers.</summary>
        private void WatchRead(uint virtualAddress, int span)
        {
            if (WatchWriteAddr is uint w && virtualAddress <= w && w < virtualAddress + (uint)span)
            {
                // Same context as the write side - see the note there.
                string rctx = $"PS={regs.PS} CED={regs.CED} B=0x{regs.B:X8} L=0x{regs.L:X8}";
                Logger.Log($"[WATCH] read ({span}B) at 0x{virtualAddress:X8} covers watch 0x{w:X8} PC=0x{regs.PC:X8} instr=0x{_currentInstructionAddress:X8} {rctx}", Logger.LogLevel.Machine);
                WatchLog($"read  ({span}B) at 0x{virtualAddress:X8} covers watch 0x{w:X8} PC=0x{regs.PC:X8} instr=0x{_currentInstructionAddress:X8} {rctx}");
            }
            RecordWatchHit(virtualAddress, span, 0, false);
        }

        // ── RECORDING WATCHPOINT (2026-08-23) ────────────────────────────────
        // The env-var watch above LOGS. A test harness cannot read a log line, and
        // the boot fixture runs the whole machine, so the answer has to come back
        // as data on the CPU object. Same address-cover test, but it lands in a
        // small fixed array the test dumps afterwards.
        //
        // WHY IT EXISTS. On the real-CPU boot lane the swapper reads its own DSEG
        // cell 0x0802620C and finds ZERO, so R:=0, so the deliberate MMU-off read
        // at R+0x18 collapses to physical 0x18 (page 0, never mappable), returns
        // the 0x55555555 unmapped fill, and the swapper fatal-errors. The DSEG
        // image on disk has that cell zero BY DESIGN, so the swapper is supposed
        // to fill it in during its own init. The open question is exactly two
        // possibilities and this instrument separates them:
        //   - a write to that address IS attempted (then the value or the timing
        //     is wrong, and the recorded PC names the store), or
        //   - no write is ever attempted (then the code that fills it never ran,
        //     and the branch that skipped it is the defect).
        // Nine theories were burned inferring this from a ring buffer. Do not
        // infer it again - read the recorded hits.
        //
        // Cost when off (WatchRecordAddress == 0): one compare per memory access.

        /// <summary>One recorded access covering <see cref="WatchRecordAddress"/>.</summary>
        public struct WatchHit
        {
            /// <summary>Virtual address the instruction actually asked for (may be below the watch).</summary>
            public uint VirtualAddress;
            /// <summary>Access width in bytes - 1, 2 or 4.</summary>
            public int Span;
            /// <summary>
            /// Value written. **Only meaningful when <see cref="IsWrite"/> is true** - the read
            /// path has no value at the point this is recorded, so a read stores 0 here.
            /// Use <see cref="HasValue"/> before printing it: a literal 0 on a read line was
            /// quoted as evidence that a cell read zero (2026-08-29), which this field cannot say.
            /// </summary>
            public ulong Value;

            /// <summary>True when <see cref="Value"/> means anything - i.e. this was a write.</summary>
            /// <remarks>
            /// A blank or a zero where a number belongs reads as an answer. Printing "n/a" for a
            /// question the instrument cannot answer is the whole point of this flag.
            /// </remarks>
            public readonly bool HasValue => IsWrite;
            /// <summary>
            /// P at the moment of the access. NOTE: this is already the NEXT instruction -
            /// measured 2026-08-23, the write from the 7-byte store at 0x08008713 reported
            /// P=0x0800871A. Cross-check against the retired-instruction trace, do not read
            /// it as the address of the storing instruction.
            /// </summary>
            public uint Pc;
            /// <summary>B at the moment of the access - turns a b.NN operand into a real address.</summary>
            public uint B;
            /// <summary>true = write, false = read.</summary>
            public bool IsWrite;

            /// <summary>
            /// Position on the SHARED <see cref="Nd500EventClock"/> - lets this access be
            /// ordered against the MON trail, the trap records and the page-fault ring.
            /// </summary>
            public long EventSeq;
        }

        /// <summary>
        /// When non-zero, every read or write covering this virtual byte is recorded
        /// into the hit list. 0 (default) disables it. Independent of the env-var
        /// watch, which only logs.
        /// </summary>
        public uint WatchRecordAddress { get; set; }

        // 64 is deliberate: this cell is expected to be touched a handful of times,
        // and a small array keeps the instrument from becoming another saturated
        // ring that reports its oldest survivor as though it were the first event.
        private readonly WatchHit[] _watchHits = new WatchHit[64];
        private int _watchHitCount;

        /// <summary>Number of recorded hits held (capped at 64 - see <see cref="WatchHitsDropped"/>).</summary>
        public int WatchHitCount => _watchHitCount < _watchHits.Length ? _watchHitCount : _watchHits.Length;

        /// <summary>Hits that did not fit. Non-zero means the list below is the FIRST 64, not all of them.</summary>
        public int WatchHitsDropped => _watchHitCount > _watchHits.Length ? _watchHitCount - _watchHits.Length : 0;

        /// <summary>Recorded hit <paramref name="index"/>, oldest first.</summary>
        public WatchHit GetWatchHit(int index) => _watchHits[index];

        private void RecordWatchHit(uint virtualAddress, int span, ulong value, bool isWrite)
        {
            uint watch = WatchRecordAddress;
            if (watch == 0) return;
            if (virtualAddress > watch || watch >= virtualAddress + (uint)span) return;

            // Keep the FIRST 64 and count the rest. Overwriting the oldest would
            // hide the very thing we are looking for - the first attempted write.
            if (_watchHitCount < _watchHits.Length)
            {
                _watchHits[_watchHitCount].VirtualAddress = virtualAddress;
                _watchHits[_watchHitCount].Span = span;
                _watchHits[_watchHitCount].Value = value;
                _watchHits[_watchHitCount].Pc = regs.P;
                _watchHits[_watchHitCount].B = regs.B;
                _watchHits[_watchHitCount].IsWrite = isWrite;
                _watchHits[_watchHitCount].EventSeq = Nd500EventClock.Peek();
            }
            _watchHitCount++;
        }

        public bool WriteVirtualMemory(uint virtualAddress, byte data)
        {
            if (Bus == null) return false;
            NoteDataAddress(virtualAddress, true);
            WatchWrite(virtualAddress, 1, data);

            MemoryAccessType ma = MemoryAccessType.Write;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // COUNT IT. This branch means the translation reported a fault but the trap
                // was never dispatched, so InstructionAborted stays clear and the caller
                // treats the ZERO returned below as a real value it just read. That is
                // indistinguishable from "the cell holds zero" at the instruction level -
                // and Logger.Dbg at LogLevel.Machine reaches no capture on the Gate5R lane,
                // so the only existing report of it was invisible where it matters.
                // Recorded into the ring in CpuND500.UncaughtFaults.cs, not just counted:
                // "was THIS access one of them" is the question a counter cannot answer.
                NoteUncaughtProtectionFault(virtualAddress, 1, isWrite: true);
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return false; // In case we hade a Memory Protection but it wasn't caught => Memory Management disabled
            }

            WritePhysical8(physicalAddress, data, ma);
            // Data-access trail - see CpuND500.ReadTrail.cs. No-op unless ReadTrailDepth is set.
            NoteDataWrite(virtualAddress, physicalAddress, 1, data, dataMMUEnabled);
            return true;
        }



        /// <summary>
        /// The memory cycle of TSET: store all ones in one byte and hand back what was there,
        /// as one operation no other CPU can come between.
        /// </summary>
        /// <remarks>
        /// ND-500 Reference Manual (ND-05.009.4) section 16.3: "lock / read operand and set
        /// status bits / set operand to all ones / unlock", "uninterruptible by other
        /// processors". With several ND-5000 CPUs on one shared memory, each on its own host
        /// thread, a ReadVirtualMemory followed by a WriteVirtualMemory is two operations and
        /// two CPUs can both read "free". The store is therefore an exchange on the shared
        /// memory (<see cref="RetroCore.SystemBus.Memory.RAM.Exchange"/>), under the memory's
        /// test-and-set lock so an octobus station's X5SEM take is excluded too.
        ///
        /// Memory that is not the shared memory belongs to this CPU alone, and there a read
        /// and a write are enough.
        ///
        /// Returns false, with nothing stored, when the address did not translate; the trap
        /// has then been raised by the translation, as for any other store.
        /// </remarks>
        public bool TestAndSetVirtualMemory8(uint virtualAddress, out byte oldValue)
        {
            oldValue = 0;
            if (Bus == null) return false;
            NoteDataAddress(virtualAddress, true);
            WatchWrite(virtualAddress, 1, 0xFF);

            MemoryAccessType ma = MemoryAccessType.Write;
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                NoteUncaughtProtectionFault(virtualAddress, 1, isWrite: true);
                return false;
            }

            NoteNd500PhysWrite(physicalAddress, 0xFF, 1);
            MonTraceNoteMem(true, physicalAddress, 0xFF, 1);
            if (RouteToMpm(physicalAddress, out uint off))
            {
                if (off >= _mpmSize)
                {
                    oldValue = 0xFF;   // outside the window: reads 0xFF, a store is dropped
                    return true;
                }
                lock (_mpmMemory.TestAndSetLock)
                {
                    Nd500PortBDepth++;
                    try { oldValue = _mpmMemory.Exchange(_mpmStartAddress + off, 0xFF); }
                    finally { Nd500PortBDepth--; }
                }
                TestAndSetExchanges++;
                TraceMpm500(true, off, 0xFF, 1, RetroCore.CPU.ND500.SharedMemory.MpmAccessTrace.SpaceData);
            }
            else
            {
                oldValue = Bus.ReadMemory(physicalAddress, MemoryAccessType.Read);
                Bus.WriteMemory(physicalAddress, 0xFF, ma);
            }
            NoteDataWrite(virtualAddress, physicalAddress, 1, 0xFF, dataMMUEnabled);
            return true;
        }

        /// <summary>TSET cycles this CPU made on the shared memory (a counter for tests and runs).</summary>
        public long TestAndSetExchanges;

        /// <summary>
        /// True when a multi-byte DATA access starting at <paramref name="virtualAddress"/> and
        /// spanning <paramref name="span"/> bytes crosses a 2KB (NBPG) page boundary while the
        /// data MMU is on, and must therefore be split into per-byte accesses.
        /// </summary>
        /// <remarks>
        /// A multi-byte access is translated ONCE, for its first byte, and the tail bytes are then
        /// read/written at paddr+1..N-1. That is only valid while the whole access stays inside one
        /// NBPG page: consecutive VIRTUAL pages are NOT physically contiguous, so a straddling
        /// access must be split and each byte translated on its own.
        ///
        /// Found in the NDIX multiuser boot (nd500x, C reference): ino_close()'s
        /// "cfunc = cdevsw[major(dev)].d_close" stores a word to the kernel stack at u-area
        /// virtual address 0xE8000FFE. Bytes 0-1 belong to virtual page 0xE8000800 and bytes 2-3 to
        /// virtual page 0xE8001000, but the tail two bytes landed in the frame that physically
        /// FOLLOWS page 0xE8000800's frame - which was another process' u-area page 0 - and shredded
        /// the high half of its u_pcb (0xE0000300 -> 0xD5640300). The kernel then dereferenced the
        /// wild pointer and died.
        ///
        /// A store translates both pages before it writes (see WritePagesPresent): a fault on the
        /// second page stores nothing.
        ///
        /// Only DATA accesses go through the 16/32-bit helpers, so only dataMMUEnabled matters.
        /// With the MMU off the identity map IS contiguous and no split is needed.
        /// The 64-bit paths already issue two 32-bit accesses, so they inherit this.
        /// </remarks>
        private bool CrossesPageBoundary(uint virtualAddress, uint span)
        {
            return dataMMUEnabled && ((virtualAddress & (uint)PAGE_OFFSET_MASK) + span) > (uint)NBPG;
        }

        /// <summary>
        /// Translate both pages of a store that crosses a page boundary before any byte is
        /// written, so that a fault on the second page leaves the first page unchanged
        /// (ND-05.009.4 6.5.4: an instruction with one destination operand "will not have
        /// stored a result"). The fault of the second page is reported for its first byte.
        /// </summary>
        private bool WritePagesPresent(uint virtualAddress, uint span)
        {
            uint secondPage = (virtualAddress + span - 1) & ~(uint)PAGE_OFFSET_MASK;
            if (!TryMapVirtualToPhysical(virtualAddress, MemoryAccessType.Write, out _))
            {
                NoteUncaughtProtectionFault(virtualAddress, (byte)span, isWrite: true);
                return false;
            }
            if (!TryMapVirtualToPhysical(secondPage, MemoryAccessType.Write, out _))
            {
                NoteUncaughtProtectionFault(secondPage, (byte)span, isWrite: true);
                return false;
            }
            return true;
        }

        /// <summary>
        /// How many times a data access found its translation reported as FAILED while the
        /// trap machinery had not marked the instruction aborted. Every one of these hands
        /// the executing instruction a ZERO that it cannot tell apart from real memory
        /// content - so a register that "reads back zero" may never have been read at all.
        /// Zero here means every fault on this run was properly dispatched.
        /// </summary>
        public long UncaughtProtectionFaults;

        /// <summary>Virtual address of the most recent uncaught protection fault.</summary>
        public uint LastUncaughtProtectionVirtual;

        /// <summary>Program counter at the most recent uncaught protection fault.</summary>
        public uint LastUncaughtProtectionPc;

        /// <summary>
        /// True when the translation just attempted latched an MMU fault code. Distinguishes
        /// "the walk reported a reason" from "the walk gave up without reporting one" - the two
        /// look identical once the trap dispatch has cleared the latch.
        /// </summary>
        internal bool LastTranslateLatchedFault;
        private bool TryMapVirtualToPhysical(uint virtualAddress, MemoryAccessType ma, out uint pa)
        {
            // Determine if this is a write or instruction fetch
            bool isWrite = (ma & MemoryAccessType.Write) != 0;
            bool isInstruction = (ma & MemoryAccessType.Execute) != 0;

            // Use MMU translation (in CpuND500.MMU.cs)
            // If MMU is disabled, this returns virtualAddress directly
            // SNAPSHOT THE LATCH COUNTER FIRST. MmuFaultSeq only ever counts up, so comparing
            // it across the walk says whether THIS access latched a fault - which reading
            // MmuFaultWhere afterwards cannot, because the trap dispatch clears that field
            // inside the walk. See MmuFaultWhereLatched for what that cost.
            uint faultSeqBefore = MmuFaultSeq;
            pa = TranslateVirtualAddress(virtualAddress, isWrite, isInstruction);
            LastTranslateLatchedFault = MmuFaultSeq != faultSeqBefore;

            // If translation returns 0, it means a fault occurred
            if (pa == 0 && virtualAddress != 0)
            {
                // Translation failed - trap was triggered in MMU
                return false;
            }

            return true;
        }

        /// <summary>
        /// Read 16-bit halfword from virtual memory (uses SystemBus endianness)
        /// </summary>
        public ushort ReadVirtualMemory16(uint virtualAddress)
        {
            WatchRead(virtualAddress, 2);
            if (Bus == null) return 0;
            NoteDataAddress(virtualAddress, false);

            // Page-straddling access: translate each byte on its own. See CrossesPageBoundary.
            if (CrossesPageBoundary(virtualAddress, 2))
            {
                bool checks = SuspendDataChecks();
                uint hi = ReadVirtualMemory(virtualAddress);
                // STOP AT THE FIRST FAULT. The first byte's translation may have page-faulted and
                // DISPATCHED a handler (which cleared the live trap state and installed the handler
                // PC). Reading the second byte now would run from INSIDE the handler - a double
                // fault. Restart-safe: the whole access re-executes after pagein. Mirrors nd500x
                // nd_split_faulted (instruction_helpers.c). See CpuND500.Trap.cs InstructionAborted.
                if (InstructionAborted) return (ushort)((hi & 0xFF) << 8);
                uint lo = ReadVirtualMemory(virtualAddress + 1);
                ResumeDataChecks(checks);
                return (ushort)(((hi & 0xFF) << 8) | (lo & 0xFF));
            }

            MemoryAccessType ma = MemoryAccessType.Read;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // COUNT IT. This branch means the translation reported a fault but the trap
                // was never dispatched, so InstructionAborted stays clear and the caller
                // treats the ZERO returned below as a real value it just read. That is
                // indistinguishable from "the cell holds zero" at the instruction level -
                // and Logger.Dbg at LogLevel.Machine reaches no capture on the Gate5R lane,
                // so the only existing report of it was invisible where it matters.
                // Recorded into the ring in CpuND500.UncaughtFaults.cs, not just counted:
                // "was THIS access one of them" is the question a counter cannot answer.
                NoteUncaughtProtectionFault(virtualAddress, 2, isWrite: false);
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return 0;
            }

            ushort value16 = ReadPhysical16(physicalAddress);
            // Data-read trail - see CpuND500.ReadTrail.cs. No-op unless ReadTrailDepth is set.
            NoteDataRead(virtualAddress, physicalAddress, 2, value16, dataMMUEnabled);
            // ── HALFWORD VALUE TRIGGER (2026-08-23). The 32-bit trigger below caught
            // the swapper's fill contamination at P=0x0800878B, but the retired trace
            // showed W1 already holding 0x00005555 fifty instructions EARLIER, at a
            // 16-bit read. A 32-bit-only trigger therefore names the wrong instruction:
            // it reports the first read WIDE enough to match, not the first read that
            // brought the fill in. Same freeze, same reporting fields, half the width.
            if (TraceFreezeOnDataValue16 != 0 && value16 == TraceFreezeOnDataValue16 && !TraceFrozen)
            {
                DataValueTriggerVirtualAddress = virtualAddress;
                DataValueTriggerPhysicalAddress = physicalAddress;
                DataValueTriggerPc = regs.P;
                DataValueTriggerWidth = 2;
                FreezeTraceNow();
            }
            return value16;
        }

        /// <summary>
        /// Read 32-bit word from virtual memory (uses SystemBus endianness)
        /// </summary>
        public uint ReadVirtualMemory32(uint virtualAddress)
        {
            if (Bus == null) return 0;
            // Watch the WHOLE 32-bit access. On the page-straddling path below this
            // reports again per byte, so a straddling read shows up twice - the same
            // way the 16-bit path has always behaved. Harmless for the hunt: we are
            // asking WHETHER the cell is touched and by which instruction, not
            // counting accesses.
            WatchRead(virtualAddress, 4);
            NoteDataAddress(virtualAddress, false);

            // Page-straddling access: translate each byte on its own. See CrossesPageBoundary.
            if (CrossesPageBoundary(virtualAddress, 4))
            {
                uint v = 0;
                bool checks = SuspendDataChecks();
                for (uint i = 0; i < 4; i++)
                {
                    v = (v << 8) | (ReadVirtualMemory(virtualAddress + i) & 0xFF);
                    // STOP AT THE FIRST FAULT - see the 16-bit split above and nd_split_faulted.
                    // The remaining bytes must not run from inside a dispatched handler.
                    if (InstructionAborted) return v;
                }
                ResumeDataChecks(checks);
                return v;
            }

            MemoryAccessType ma = MemoryAccessType.Read;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // COUNT IT. This branch means the translation reported a fault but the trap
                // was never dispatched, so InstructionAborted stays clear and the caller
                // treats the ZERO returned below as a real value it just read. That is
                // indistinguishable from "the cell holds zero" at the instruction level -
                // and Logger.Dbg at LogLevel.Machine reaches no capture on the Gate5R lane,
                // so the only existing report of it was invisible where it matters.
                // Recorded into the ring in CpuND500.UncaughtFaults.cs, not just counted:
                // "was THIS access one of them" is the question a counter cannot answer.
                NoteUncaughtProtectionFault(virtualAddress, 4, isWrite: false);
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return 0;
            }

            uint value32 = ReadPhysical32(physicalAddress);
            // Data-read trail - see CpuND500.ReadTrail.cs. No-op unless ReadTrailDepth is set.
            NoteDataRead(virtualAddress, physicalAddress, 4, value32, dataMMUEnabled);
            // ── VALUE TRIGGER (2026-08-23). Freeze the instruction trace the
            // FIRST time a 32-bit data read RETURNS a chosen value, and record
            // where it came from. Diagnostic only: costs one compare per 32-bit
            // read and does nothing at all unless TraceFreezeOnDataValue has
            // been set (default 0 = off).
            //
            // WHY IT EXISTS. The real-CPU boot lane's swapper ends up holding
            // 0x55555555 - the unmapped-memory fill - with TRAPS POSTED = 0, and
            // then fatal-errors. Three theories about WHERE that value comes
            // from were refuted by measurement (unmapped segment 13; an
            // out-of-range walk past the mapped DSEG through uninitialised
            // PTEs; a bad 21B register image, which the dump proved clean).
            // Each of those was an attempt to INFER the origin from a ring
            // buffer, and twice the ring was SATURATED - reporting its oldest
            // surviving entry as though it were the first instruction, which
            // made a long-standing value look like it appeared mid-run.
            // Enlarging the ring is not the answer either: see the note on
            // TraceFreezeAtAddress, "a large ring destabilised this harness".
            // So stop inferring and let the machine name the address.
            if (TraceFreezeOnDataValue != 0 && value32 == TraceFreezeOnDataValue && !TraceFrozen)
            {
                DataValueTriggerVirtualAddress = virtualAddress;
                DataValueTriggerPhysicalAddress = physicalAddress;
                DataValueTriggerPc = regs.P;
                DataValueTriggerWidth = 4;
                FreezeTraceNow();
            }
            return value32;
        }

        /// <summary>
        /// When non-zero, the first 32-bit DATA read returning this value freezes
        /// the instruction trace, so the ring ends ON the producing read instead
        /// of wherever it happened to be. 0 (default) disables the check.
        /// </summary>
        public uint TraceFreezeOnDataValue { get; set; }

        /// <summary>Virtual address of the read that tripped <see cref="TraceFreezeOnDataValue"/>.</summary>
        public uint DataValueTriggerVirtualAddress { get; private set; }

        /// <summary>Physical address it resolved to - says whether the mapping or the CONTENT is wrong.</summary>
        public uint DataValueTriggerPhysicalAddress { get; private set; }

        /// <summary>P at the moment of that read - names the instruction that asked for it.</summary>
        public uint DataValueTriggerPc { get; private set; }

        /// <summary>
        /// Access width in bytes of the read that tripped a value trigger, so a report
        /// cannot silently mix up the 16-bit and 32-bit hits. 0 = nothing tripped yet.
        /// </summary>
        public int DataValueTriggerWidth { get; private set; }

        /// <summary>
        /// When non-zero, the first 16-bit DATA read returning this halfword freezes the
        /// instruction trace, exactly like <see cref="TraceFreezeOnDataValue"/> does for
        /// 32-bit reads. Both write the same DataValueTrigger* fields;
        /// <see cref="DataValueTriggerWidth"/> says which one fired. 0 (default) disables.
        /// </summary>
        public ushort TraceFreezeOnDataValue16 { get; set; }

        /// <summary>
        /// Write 16-bit halfword to virtual memory (uses SystemBus endianness)
        /// </summary>
        public bool WriteVirtualMemory16(uint virtualAddress, ushort value)
        {
            if (Bus == null) return false;
            WatchWrite(virtualAddress, 2, value);
            NoteDataAddress(virtualAddress, true);

            // Page-straddling access: translate each byte on its own. See CrossesPageBoundary.
            if (CrossesPageBoundary(virtualAddress, 2))
            {
                if (!WritePagesPresent(virtualAddress, 2)) return false;
                bool checks = SuspendDataChecks();
                bool ok0 = WriteVirtualMemory(virtualAddress, (byte)((value >> 8) & 0xFF));
                // STOP AT THE FIRST FAULT - see the read splits and nd_split_faulted. Do not write
                // the second byte from inside a dispatched handler; the store re-runs after pagein.
                if (InstructionAborted) return ok0;
                bool ok1 = WriteVirtualMemory(virtualAddress + 1, (byte)(value & 0xFF));
                ResumeDataChecks(checks);
                return ok0 && ok1;
            }

            MemoryAccessType ma = MemoryAccessType.Write;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // COUNT IT. This branch means the translation reported a fault but the trap
                // was never dispatched, so InstructionAborted stays clear and the caller
                // treats the ZERO returned below as a real value it just read. That is
                // indistinguishable from "the cell holds zero" at the instruction level -
                // and Logger.Dbg at LogLevel.Machine reaches no capture on the Gate5R lane,
                // so the only existing report of it was invisible where it matters.
                // Recorded into the ring in CpuND500.UncaughtFaults.cs, not just counted:
                // "was THIS access one of them" is the question a counter cannot answer.
                NoteUncaughtProtectionFault(virtualAddress, 2, isWrite: true);
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return false;
            }

            WritePhysical16(physicalAddress, value);
            // Data-access trail - see CpuND500.ReadTrail.cs. No-op unless ReadTrailDepth is set.
            NoteDataWrite(virtualAddress, physicalAddress, 2, value, dataMMUEnabled);
            return true;
        }

        /// <summary>
        /// Write 32-bit word to virtual memory (uses SystemBus endianness)
        /// </summary>
        public bool WriteVirtualMemory32(uint virtualAddress, uint value)
        {
            if (Bus == null) return false;
            WatchWrite(virtualAddress, 4, value);
            NoteDataAddress(virtualAddress, true);

            // Page-straddling access: translate each byte on its own. See CrossesPageBoundary.
            if (CrossesPageBoundary(virtualAddress, 4))
            {
                if (!WritePagesPresent(virtualAddress, 4)) return false;
                bool ok = true;
                bool checks = SuspendDataChecks();
                for (int i = 0; i < 4; i++)
                {
                    ok &= WriteVirtualMemory(virtualAddress + (uint)i, (byte)((value >> (24 - 8 * i)) & 0xFF));
                    // STOP AT THE FIRST FAULT - see the read splits and nd_split_faulted.
                    if (InstructionAborted) return ok;
                }
                ResumeDataChecks(checks);
                return ok;
            }

            MemoryAccessType ma = MemoryAccessType.Write;
#if ENABLE_BREAKPOINTS
// check with breakpoint manager
#endif
            if (!TryMapVirtualToPhysical(virtualAddress, ma, out uint physicalAddress))
            {
                // COUNT IT. This branch means the translation reported a fault but the trap
                // was never dispatched, so InstructionAborted stays clear and the caller
                // treats the ZERO returned below as a real value it just read. That is
                // indistinguishable from "the cell holds zero" at the instruction level -
                // and Logger.Dbg at LogLevel.Machine reaches no capture on the Gate5R lane,
                // so the only existing report of it was invisible where it matters.
                // Recorded into the ring in CpuND500.UncaughtFaults.cs, not just counted:
                // "was THIS access one of them" is the question a counter cannot answer.
                NoteUncaughtProtectionFault(virtualAddress, 4, isWrite: true);
                Logger.Dbg("Memory Protection!! But it wasn't caught. Should have been aborted!", Logger.LogLevel.Machine);
                return false;
            }

            WritePhysical32(physicalAddress, value);
            // Data-access trail - see CpuND500.ReadTrail.cs. No-op unless ReadTrailDepth is set.
            NoteDataWrite(virtualAddress, physicalAddress, 4, value, dataMMUEnabled);
            return true;
        }

        /// <summary>
        /// Read a 64-bit doubleword from virtual memory as two 32-bit halves, ND-500 BIG-ENDIAN:
        /// the HIGH 32 bits live at the lower address and the LOW 32 bits at address+4 (matching
        /// the D register pair En=high, An=low).
        /// </summary>
        /// <remarks>
        /// The two halves normally sit in the SAME page, so this is not the page-straddle case, but
        /// the FIRST 32-bit half can still page-fault (and each half can itself straddle). When the
        /// first half faults the dispatched handler clears the live trap state and installs the
        /// handler PC, so we MUST stop before issuing the second half - otherwise the second access
        /// runs from inside the handler (a double fault). Restart-safe: the whole 64-bit access
        /// re-executes after pagein. Mirrors nd500x nd500_read_memory_64
        /// (instruction_helpers.c:483/700, guarded by nd_split_faulted). See InstructionAborted.
        /// </remarks>
        public ulong ReadVirtualMemory64(uint virtualAddress)
        {
            uint high = ReadVirtualMemory32(virtualAddress);
            if (InstructionAborted) return (ulong)high << 32;   // stop at the first fault
            uint low = ReadVirtualMemory32(virtualAddress + 4);
            return ((ulong)high << 32) | low;
        }

        /// <summary>
        /// Write a 64-bit doubleword to virtual memory as two 32-bit halves, ND-500 BIG-ENDIAN:
        /// HIGH 32 bits to the lower address, LOW 32 bits to address+4. Mirror image of
        /// <see cref="ReadVirtualMemory64"/>.
        /// </summary>
        /// <remarks>
        /// If the first (high) half faults, the dispatched handler has taken over; do not write the
        /// low half from inside it. The store re-runs after pagein. Mirrors nd500x
        /// nd500_write_memory_64 (instruction_helpers.c:491/706). See InstructionAborted.
        /// </remarks>
        public bool WriteVirtualMemory64(uint virtualAddress, ulong value)
        {
            if (CrossesPageBoundary(virtualAddress, 8) && !WritePagesPresent(virtualAddress, 8)) return false;
            bool okHigh = WriteVirtualMemory32(virtualAddress, (uint)((value >> 32) & 0xFFFFFFFF));
            if (InstructionAborted) return okHigh;   // stop at the first fault
            bool okLow = WriteVirtualMemory32(virtualAddress + 4, (uint)(value & 0xFFFFFFFF));
            return okHigh && okLow;
        }
    }
}
