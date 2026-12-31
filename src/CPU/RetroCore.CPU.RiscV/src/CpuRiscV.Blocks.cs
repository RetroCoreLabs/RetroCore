//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;

namespace RetroCore.CPU.RiscV
{
    public partial class CpuRiscV
    {
        // Decoded runs of instructions, made on the first RunAhead (most tests never call it).
        private DecodedBlockCache? _blocks;

        /// <summary>
        /// How many times the decoded-run cache was emptied because it was full; 0 before the
        /// first <see cref="RunAhead"/>.
        /// </summary>
        public long DecodedRunRefills => _blocks?.Refills ?? 0;

        /// <summary>
        /// How many times <see cref="RunAhead"/> took one single step because of the hart's
        /// state: a budget under 2, a stopped or waiting hart, an armed execute trigger, the
        /// plug-in translator, or a tracer.
        /// </summary>
        public long BlockStepsForMode { get; private set; }

        /// <summary>
        /// How many times <see cref="RunAhead"/> took one single step because the code at PC
        /// may not be run from a decoded run: the fetch page is not known, PMP does not let the
        /// whole page run, the code is not in RAM, or somebody listens on the bus.
        /// </summary>
        public long BlockStepsForCode { get; private set; }

        /// <summary>
        /// Counts kept by the decoded-run cache, with how many of the runs it holds now were
        /// entered at least <paramref name="hotEntries"/> times.
        /// </summary>
        /// <param name="hotEntries">
        /// The entry count from which a run counts as hot.
        /// </param>
        /// <returns>
        /// All zero before the first <see cref="RunAhead"/>.
        /// </returns>
        /// <remarks>
        /// Walks the whole run table; for measurements, not for the run loop.
        /// </remarks>
        public DecodedRunStatistics GetDecodedRunStatistics(uint hotEntries)
        {
            DecodedBlockCache? cache = _blocks;
            if (cache == null) return default;
            int held = 0;
            int hot = 0;
            long hotEntriesSum = 0;
            long hotSteps = 0;
            DecodedBlockCache.Block[] blocks = cache.Blocks;
            for (int i = 0; i < blocks.Length; i++)
            {
                if (blocks[i].Key == 0) continue;
                held++;
                if (blocks[i].Entries < hotEntries) continue;
                hot++;
                hotEntriesSum += blocks[i].Entries;
                hotSteps += (long)blocks[i].Entries * blocks[i].OpCount;
            }
            return new DecodedRunStatistics(cache.Refills, cache.Decodes, cache.Entries, cache.Steps, held, hot, hotEntriesSum, hotSteps);
        }

        /// <summary>
        /// The runs the decoded-run cache holds now that were entered most often, most entered
        /// first.
        /// </summary>
        /// <param name="into">
        /// Filled from the start; its length is how many runs are wanted.
        /// </param>
        /// <returns>
        /// How many entries of <paramref name="into"/> were filled; 0 before the first
        /// <see cref="RunAhead"/>.
        /// </returns>
        /// <remarks>
        /// Entry counts start again when the cache is emptied for being full. Walks the whole run
        /// table; for measurements, not for the run loop.
        /// </remarks>
        public int GetHottestDecodedRuns(Span<DecodedRunInfo> into)
        {
            DecodedBlockCache? cache = _blocks;
            if (cache == null || into.Length == 0) return 0;
            int filled = 0;
            DecodedBlockCache.Block[] blocks = cache.Blocks;
            for (int i = 0; i < blocks.Length; i++)
            {
                ref DecodedBlockCache.Block b = ref blocks[i];
                if (b.Key == 0) continue;
                if (filled == into.Length && b.Entries <= into[filled - 1].Entries) continue;
                // Insert in order; when full, the least entered one drops off the end.
                int at = filled < into.Length ? filled++ : filled - 1;
                while (at > 0 && into[at - 1].Entries < b.Entries)
                {
                    into[at] = into[at - 1];
                    at--;
                }
                into[at] = new DecodedRunInfo(b.Key & ~1u, b.Entries, b.OpCount, b.ByteCount);
            }
            return filled;
        }

        /// <summary>
        /// Always true: without the JIT the hart still runs whole runs of decoded instructions.
        /// </summary>
        public override bool CanRunAhead => true;

        /// <summary>
        /// Executes up to <paramref name="most"/> instructions from one run decoded earlier,
        /// each exactly as <see cref="ExecuteOne"/> would; falls back to one
        /// <see cref="ExecuteOne"/> when there is no run to use.
        /// </summary>
        /// <param name="most">
        /// The most steps to take. The caller passes its distance to the next device deadline,
        /// so a deadline falls after the same instruction as it does with single steps.
        /// </param>
        /// <returns>
        /// The steps taken, each one cycle: instructions run (a trapping one included), an
        /// interrupt taken, or a stalled cycle. 0 when a debugger breakpoint stopped the hart
        /// before anything ran.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Each instruction still runs its own handler, with the same PC update, x0 reset,
        /// counters and trap entry as in <see cref="ExecuteOne"/>, and is fetched over the bus
        /// just before. What the run saves is the checks of the fetch, the C expansion and the decode lookup. The debugger's breakpoint check is made
        /// before the first instruction, and before each of the others while
        /// <see cref="CpuBase.BreakpointChecksArmed"/> is true. Generated code does not ask: a breakpoint set
        /// from another thread makes it leave at the end of the block it runs, or at the next turn of a loop in it.
        /// </para>
        /// <para>
        /// An interrupt is taken before the run, as <see cref="ExecuteOne"/> takes it before an
        /// instruction. Inside a run nothing can make one takeable without ending the run first:
        /// mstatus, mie, mideleg and the privilege change only by SYSTEM instructions and traps,
        /// which end it; mip changes by a device, which is reached through the bus and so ends
        /// it, or by time passing, which the caller's limit stops at. The run also ends when mip
        /// and mie disagree with how they stood at its start, whatever changed them.
        /// </para>
        /// <para>
        /// The run ends early after an instruction that trapped, wrote a counter, reached an address
        /// outside RAM (a device may have powered the machine off, reset it or
        /// raised a line), left PC anywhere but the next instruction, or stopped the hart for the
        /// debugger.
        /// </para>
        /// <para>
        /// A store into the run being executed is seen at once, as with single steps: the word the bus
        /// gives is compared with the one decoded, and when they differ the fetched one runs and
        /// the run ends.
        /// </para>
        /// <para>
        /// No run is used while the hart waits in WFI, a tracer or an execute trigger is armed,
        /// the plug-in translator is set, the fetch page is not known, PMP does not let the whole
        /// page run, the code is not in RAM, or somebody listens on the bus: those take the
        /// <see cref="ExecuteOne"/> path.
        /// </para>
        /// </remarks>
        public sealed override unsafe int RunAhead(int most)
        {
            ref CpuStateRiscV s = ref _regs.State;
            CSRFile csrs = s.Csrs;
            if (most < 2 || s.stopMode != StopMode.NONE || (csrs.TriggerArm & CSRFile.MCONTROL_EXECUTE) != 0
                || s.Translator != null || TraceActive)
            {
                BlockStepsForMode++;
                return StepOne();
            }

            ulong pc = s.PC;
            if (!CodeAddress(ref s, pc, out uint pa) || _systemBus == null || _systemBus.IsObserved)
            {
                BlockStepsForCode++;
                return StepOne();
            }
            DecodedBlockCache cache = _blocks ??= new DecodedBlockCache();

            // Generated code is looked for first: when there is code for this PC that runs at least
            // one instruction, the decoded run is not looked up (nor its bytes compared) unless the
            // code ends up running nothing. Never while somebody watches (JitStop).
            byte[] ram = null!;
            int offset = 0;
            uint ramStart = 0;
            bool jit = _jitOn && ((Volatile.Read(ref s.JitStop) & (JitWatched | JitOtherCode)) == 0 || JitMayRun(ref s)) && InJitRam(ref s, pa, out ram, out ramStart, out offset) && FindJitBlock(ref s, ram, offset);
            if (jit && s.JitExitSite != 0) PatchJitExit(ref s);
            ref DecodedBlockCache.Block block = ref Unsafe.NullRef<DecodedBlockCache.Block>();
            if (!jit)
            {
                block = ref DecodedRunAt(cache, pa);
                if (Unsafe.IsNullRef(ref block)) return StepOne();
            }

            // From here on this is ExecuteOne's start, for the run's first instruction.
            if (CheckBreakpointAndHaltIfHit()) return 0;
            uint pending = csrs.Mip & csrs.Mie;
            if (pending != 0 && (s.PrivMode != CpuStateRiscV.PRIV_M || (csrs.Mstatus & CSRFile.MSTATUS_MIE) != 0)
                && TrapHandling.TryServiceInterrupt(ref s, pending))
            {
                csrs.Mcycle += csrs.CycleStep;
                AccountInstruction(1);
                return 1;
            }

            // Generated code is entered here: the fetch, PMP and RAM checks above have passed, the
            // breakpoint check is made and any interrupt taken. When the code ran nothing (too
            // little budget for its first segment, or somebody began to watch), the decoded run below runs
            // instead. The breakpoint and interrupt checks made above stand for it too.
            if (jit)
            {
                int ran = RunJitBlock(ref s, most, ram, ramStart, offset);
                if (ran != 0)
                {
                    if (ran < most) return ChainJitBlocks(ref s, pc, ran, most, pending);
                    s.JitRecheck = 0;
                    return ran;
                }
                block = ref DecodedRunAt(cache, pa);
                // None is there when a debugger began to watch the data just now: the hart then has no RAM for runs.
                if (Unsafe.IsNullRef(ref block)) return StepOne();
            }

            if (block.Entries != uint.MaxValue) block.Entries++;
            cache.Entries++;
            int count = block.OpCount < most ? block.OpCount : most;
            // When generated code for this PC translates nothing, the run goes on through the
            // straight line after that instruction. Running only that one instruction and looking
            // the next PC up again was tried and measured 2026-11-02 over 40 billion desktop-boot
            // instructions: the share of instructions run here did not change (10.7% against 11.1%
            // in the 10th billion, 15.1% against 15.1% in the 20th), since the code after such an
            // instruction is mostly not hot either, and the lookups rose from 706 to 802 million.
            ref DecodedOp first = ref cache.Ops[block.FirstOp];
            s.LeftRam = 0;
            int done = 0;
            while (true)
            {
                ref DecodedOp op = ref Unsafe.Add(ref first, done);
                uint ir = MemoryAccess.FetchInRun(ref s, pa, pc, _hasC);
                if (ir != op.Ir || s.TrapPending != 0)
                {
                    // The code has changed since it was decoded, or nothing answered: what the bus
                    // gave is what runs, and the run is decoded again next time.
                    block.Key = 0;
                    cache.Steps += done;
                    return done + ExecuteFetched(ref s, ir);
                }
                pa += op.Length;
                ulong next = pc + op.Length;
                s.IR = op.Ir;
                s.InstrPc = pc;
                s.PC = next;
                op.Exec(ref s, op.Word);
                s.X0 = 0;
                done++;

                if ((s.TrapPending | csrs.CounterWritten) == 0)
                {
                    csrs.Minstret += csrs.InstretStep;
                    csrs.Mcycle += csrs.CycleStep;
                }
                else
                {
                    FinishTrapOrCounterWrite(ref s, pc);
                    s.TotalInstructionsExecuted++;
                    AccountInstruction(1);
                    cache.Steps += done;
                    return done;
                }
                s.TotalInstructionsExecuted++;
                AccountInstruction(1);

                if (done == count || s.PC != next || s.LeftRam != 0 || (csrs.Mip & csrs.Mie) != pending
                    || s.stopMode != StopMode.NONE || StopMode != StopMode.NONE)
                {
                    cache.Steps += done;
                    return done;
                }
                pc = next;
                // Looked at each time: a breakpoint or a trace may be switched on meanwhile. A trace is
                // not made here, so it ends the run.
                // CheckBreakpointAndHaltIfHit also keeps the address for the list of the last instructions.
                if (IsObserved && (TraceActive || CheckBreakpointAndHaltIfHit()))
                {
                    cache.Steps += done;
                    return done;
                }
            }
        }

        // The physical address of the code at pc, when a run may be used there: the fetch page
        // the hart keeps (paging on, below M-mode), or pc itself (paging off, or M-mode) with
        // PMP letting the whole page run; and the address is in RAM. Under these conditions Fetch
        // makes no check that can fail, so every instruction of a run, all in this one page, is
        // fetched from the same place as it would be one at a time.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CodeAddress(ref CpuStateRiscV s, ulong pc, out uint pa)
        {
            CSRFile csrs = s.Csrs;
            byte priv = s.PrivMode;
            if (csrs.PagingMode != 0 && priv != CpuStateRiscV.PRIV_M)
            {
                TranslationCache tlb = csrs.Tlb;
                bool known = (tlb.FetchTag == (pc >> 12) + 1 && tlb.FetchPriv == priv) || RememberFetchPage(csrs, pc, priv);
                pa = (uint)(tlb.FetchPage | (pc & 0xFFFul));
                if (!known) return false;
            }
            else
            {
                pa = (uint)pc;
                if ((pc >> 32) != 0) return false;
                if ((priv != CpuStateRiscV.PRIV_M || csrs.PmpLocksMachine) && !csrs.PmpPageAllows(pa >> 12, priv, CSRFile.PMP_X)) return false;
            }
            return pa - s.RamStart < s.RamLength;
        }

        // The RAM array generated code works in, its first address and the offset of pa in it; false when the
        // bus has the window closed. The array is taken once and used for the whole call: a debugger that starts
        // to watch may close the window at any moment.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool InJitRam(ref CpuStateRiscV s, uint pa, out byte[] ram, out uint start, out int offset)
        {
            ram = null!;
            start = 0;
            offset = 0;
            DirectMemoryWindow? window = s.DirectRam;
            if (window == null) return false;
            byte[]? data = window.Data;
            start = window.Start;
            uint at = pa - start;
            if (data == null || at > (uint)(data.Length - 2)) return false;
            ram = data;
            offset = (int)at;
            return true;
        }

        // After a block of generated code ran `done` of maxSteps steps: calls the code for the PC it
        // left at, and the next, while each has code that runs something and budget is left, and
        // returns the steps taken in all. Each further block is entered as RunAhead would enter
        // it: the fetch, PMP and RAM checks of CodeAddress, then the block lookup. What RunAhead
        // checks besides cannot have changed since its own checks: generated code changes no
        // privilege and no device, and of the CSRs only sstatus (an instruction that could change
        // anything else ends the block before it), so the pending and enabled interrupts are as
        // they were (mip and mie are compared all the same), and the
        // device deadlines are still covered by maxSteps. An sstatus write that turned SIE on, and
        // so may have made a pending interrupt takeable, or changed the mode word, leaves its
        // block with JitRecheck set, which stops this loop for RunAhead to look again. The
        // hart is not stopped and nobody watches while JitStop is 0, and RunAhead made the one
        // breakpoint check the first instruction needs.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int ChainJitBlocks(ref CpuStateRiscV s, ulong started, int done, int maxSteps, uint pending)
        {
            CSRFile csrs = s.Csrs;
            ulong last = started;
            while (done < maxSteps && Volatile.Read(ref s.JitStop) == 0 && s.JitRecheck == 0 && (csrs.Mip & csrs.Mie) == pending && s.stopMode == StopMode.NONE)
            {
                if (!CodeAddress(ref s, s.PC, out uint pa) || !InJitRam(ref s, pa, out byte[] ram, out uint ramStart, out int offset)) break;
                bool found = FindJitBlock(ref s, ram, offset);
                CountJitReturn(ref s, last, s.PC, found, ram, offset);
                if (!found) break;
                if (s.JitExitSite != 0) PatchJitExit(ref s);
                last = s.PC;
                int ran = RunJitBlock(ref s, maxSteps - done, ram, ramStart, offset);
                if (ran == 0) break;
                done += ran;
            }
            s.JitRecheck = 0;
            return done;
        }

        // The decoded run starting at pa, decoded when it is not held. A null reference when not even
        // its first instruction lies wholly in this page (see Decode).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ref DecodedBlockCache.Block DecodedRunAt(DecodedBlockCache cache, uint pa)
        {
            ref DecodedBlockCache.Block block = ref cache.Blocks[DecodedBlockCache.SetOf(pa)];
            if (block.Key != (pa | 1u))
            {
                if (!Decode(cache, ref block, pa)) return ref Unsafe.NullRef<DecodedBlockCache.Block>();
                cache.Decodes++;
            }
            return ref block;
        }

        // pc is not in the fetch page the hart keeps (paging on, below M-mode): makes its page the
        // fetch page, as Fetch would on the next fetch, when that fetch would answer from the
        // translation cache (no walk, so no trap and no A/D update), land in the 32-bit physical
        // space, and find PMP letting the whole page run: then Fetch would set the same three
        // fields. Before this, the first instruction after every jump into another page took the
        // single-step path to set them; measured 2026-11-01 on the first 2 billion instructions
        // of the Debian desktop boot with the JIT on, 31.6 million of the 135 million calls to
        // RunAhead. False, with nothing changed, when Fetch would walk or fault.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RememberFetchPage(CSRFile csrs, ulong pc, byte priv)
        {
            if (!PageTranslation.CachedFetchPage(csrs, pc, priv, out ulong page)) return false;
            if ((page >> 32) != 0 || !csrs.PmpPageAllows((uint)(page >> 12), priv, CSRFile.PMP_X)) return false;
            TranslationCache tlb = csrs.Tlb;
            tlb.FetchTag = (pc >> 12) + 1;
            tlb.FetchPage = page;
            tlb.FetchPriv = priv;
            return true;
        }

        // One ExecuteOne, for the cases where no run is used. ExecuteOne is AggressiveInlining,
        // so calling it straight from RunAhead copies the whole single step (fetch, page
        // walk, PMP, dispatch) into RunAhead three times. Measured 2026-10-31 with the
        // hardware counters on the first 2 billion instructions of the Debian desktop boot: the
        // copies made RunAhead 18,126 bytes with a 1,104-byte stack frame that its prologue
        // zeroed on every one of the 330 million run entries, a quarter of all the machine
        // instructions RunAhead ran. Kept out of line, the frame holds only what runs use.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int StepOne() => ExecuteOne();

        // Decodes the run starting at pa into block, as ExecuteOne would decode each of its
        // instructions. It looks ahead without a bus access: what is found only saves the decoding,
        // since RunAhead fetches every instruction over the bus before it runs and compares.
        // False when not even the first instruction lies wholly in this page: a 32-bit instruction
        // across a page end is fetched one parcel at a time by ExecuteOne, each parcel checked on
        // its own. Out of line for the same reason as StepOne: it runs on 0.13% of run entries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private unsafe bool Decode(DecodedBlockCache cache, ref DecodedBlockCache.Block block, uint pa)
        {
            ref CpuStateRiscV s = ref _regs.State;
            uint pageLeft = 0x1000 - (pa & 0xFFFu);
            uint ramLeft = s.RamLength - (pa - s.RamStart);
            int limit = (int)(pageLeft < ramLeft ? pageLeft : ramLeft);

            cache.Reserve();
            int firstOp = cache.OpsUsed;
            int bytes = 0;
            int n = 0;
            while (n < DecodedBlockCache.MaxOps && bytes + 2 <= limit)
            {
                uint ir = LookAhead16(pa + (uint)bytes);
                uint word;
                int length;
                if (_hasC && (ir & 0x3u) != 0x3u)
                {
                    word = _expand16[ir];
                    length = 2;
                }
                else
                {
                    if (bytes + 4 > limit) break;
                    ir |= LookAhead16(pa + (uint)bytes + 2) << 16;
                    word = ir;
                    length = 4;
                }

                ref DecodeEntry e = ref RiscVInstructionset.Lookup(_decode, word);
                bool legal = (word & e.Mask) == e.Match;
                ref DecodedOp op = ref cache.Ops[firstOp + n];
                op.Exec = legal ? e.Exec : &Instructions.OpILLEGAL;
                op.Word = legal ? word : ir;
                op.Ir = ir;
                op.Length = (byte)length;
                n++;
                bytes += length;
                if (!legal || EndsRun(word)) break;
            }
            if (n == 0) return false;

            block.Key = pa | 1u;
            block.FirstOp = firstOp;
            block.ByteCount = (ushort)bytes;
            block.OpCount = (byte)n;
            cache.OpsUsed += n;
            return true;
        }

        private uint LookAhead16(uint pa) => _systemBus!.PeekMemory(pa) | ((uint)_systemBus.PeekMemory(pa + 1) << 8);

        // True for the instructions after which a run stops: those that can send PC elsewhere
        // (BRANCH, JAL, JALR), SYSTEM (CSR access, ECALL, EBREAK, MRET, SRET, WFI, SFENCE.VMA),
        // which can change privilege, interrupt enables, paging or PMP, and MISC-MEM, which
        // holds FENCE.I. C instructions are tested in their 32-bit form.
        private static bool EndsRun(uint word)
        {
            uint opcode = word & 0x7Fu;
            return opcode == 0x63u || opcode == 0x6Fu || opcode == 0x67u || opcode == 0x73u || opcode == 0x0Fu;
        }
    }
}
