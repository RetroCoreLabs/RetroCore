//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using static RetroCore.CPU.Microcode.ND500UC.BusSelect;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The classic ND-500 microengine: executes decoded 144-bit microwords from
    /// CONT-STORE-10611 one per tick against the register files.
    /// </summary>
    /// <remarks>
    /// <para><b>Scope</b> (see <c>docs\TICK-MODEL.md</c>): milestone 1 = the real
    /// power-on init path (CS address 0 through the IDLE loop at 011014-011021
    /// octal); milestone 2 = the real activate/mailbox path against a modeled 3022
    /// (<see cref="Nd3022Model"/>); milestone 3a = real MACRO INSTRUCTION execution:
    /// the <see cref="Prefetch500"/> model fetches/decodes instructions from
    /// <see cref="Memory"/>, JMPMAP dispatches through the reconstructed
    /// <see cref="DispatchMap500"/>, the OR-logic bits deliver operands, and
    /// ST,SAVA + the main-status conditions carry the macro flag pipeline.
    /// External units (cache, TSB, MMS scratch) remain counted no-ops. Everything
    /// else throws <see cref="NotImplementedException"/> with the octal field value
    /// and CS address - the ND5000 pattern: real-microcode runs surface what is
    /// missing; never guess silently.</para>
    /// <para><b>Condition pipeline</b> (guide ND-05.012.01 §9, verified against the
    /// IDLE loop and the init cache/TSB polls): SET latches the COND code; a word
    /// with C,SEQ tests the SELECTED condition evaluated against the state as it
    /// stands at the START of that word - i.e. the previous word's ALU result drives
    /// flag conditions (the compute-at-N / test-at-N+1 idiom of 011015-011020). The
    /// C,SEQD variant may take its selection from the SAME word's SET.</para>
    /// <para><b>Tick order</b>: guards - pre-ALU condition sample - operand read -
    /// ALU + micro flags - destination write - K flag - LC decrement - CSAVE - SET -
    /// sequencer.</para>
    /// </remarks>
    public sealed partial class CpuND500UC
    {
        private const int CtxLoadAdPcWord = 0x1131; // 010461B `AD,PC` - the context-load P write (after 010460 AD,NPC)

        /// <summary>
        /// The control store (loaded via image files or, later, the 5015 CS-load path).
        /// </summary>
        public readonly ControlStore Cs;

        /// <summary>
        /// The pre-decoded microword view of the control store.
        /// </summary>
        public readonly MicrowordCache Cache;

        /// <summary>
        /// The register files, special registers and diagnostic counters.
        /// </summary>
        public readonly Registers Regs = new Registers();

        /// <summary>
        /// The microengine state (microprogram counter, sequencer stack, condition
        /// latch, micro flags). Public field per the CPU hot-path rules.
        /// </summary>
        public CpuState State;

        // ----- WAIT field codes (bits 57-55; Appendix A W,* rows: raw halfword
        // values 200B/400B/600B/1000B... >> 7 give 1..7) -----
        private const int WaitXd = 1;               // W,XD    - XD bus
        private const int WaitIo = 2;               // W,IO    - strobe the 5015 TAG-OUT transaction
        private const int WaitExt = 3;              // W,EXT   - external arithmetic unit

        // ----- PRF field codes (bits 63-60; Appendix A PRF,* rows: raw CS3
        // values 010000B..170000B >> 12 give 1..15) -----
        private const int PrfEop = 1;               // PRF,EOP   - end of operation (ISAMP + PCONT)
        private const int PrfCeopT = 2;             // PRF,CEOPT - end of operation, branch if condition TRUE
        private const int PrfFopc = 3;              // PRF,FOPC  - fetch opcode (cc)
        private const int PrfFadc = 4;              // PRF,FADC  - fetch general operand
        private const int PrfFarg = 5;              // PRF,FARG  - fetch argument (cc)
        private const int PrfStart = 6;             // PRF,START - start prefetch
        private const int PrfPcont = 7;             // PRF,PCONT - next step in prefetch
        private const int PrfAcont = 8;             // PRF,ACONT - address arithmetic continue (cc)
        private const int PrfClear = 9;             // PRF,CLEAR - clear prefetch
        private const int PrfCeopF = 10;            // PRF,CEOPF - end of operation, branch if condition FALSE
        private const int PrfFopr = 13;             // PRF,FOPR  - fetch operand (cc)
        private const int PrfWfin = 14;             // PRF,WFIN  - wait for previous prefetch finished
        private const int PrfIsamp = 15;            // PRF,ISAMP - interrupt sample

        // ----- The 5010 trap system (milestone 5) -----
        /// <summary>
        /// The control-store entry the trap hardware forces: 000627B, which is
        /// <c>JMP 011022</c> - the micro-trap sorter (deep dive: "sorter vector
        /// installed by init word 000627"; 627 is plausibly one of the four
        /// loader-patched words, making the vector configurable). INFERRED that
        /// the special-entry PROM forces THIS address; pinned end to end by the
        /// carved illegal-instruction stop (000453 sets S2 bit 1 -&gt; sorter -&gt;
        /// trap writer 011271+ -&gt; answer block).
        /// </summary>
        public const int TrapForcedEntry = 0x197;   // 000627B

        /// <summary>
        /// S2 bits that FORCE the trap entry when TRAPONOFF is armed: everything
        /// EXCEPT bit 5 (activate), bit 6 (terminate) and bit 10 (power fail) -
        /// those three are POLLED events (the IDLE dispatch 011014-011021 and the
        /// run-time re-polls 011415/011475 read them with COND,TRAP / AND-masks;
        /// forcing them would make those carved poll structures dead code).
        /// <para>PARTLY DOCUMENTED (checked 2026-09-28, plan item 6.6). The mask excludes
        /// FIVE bits, and two of them are excluded on the manual's authority rather than by
        /// inference: <b>NEC-01 §3.17.3 lists S2 bit 4 and bit 7 as "Not used"</b>, so there is
        /// nothing there to force. The remaining three - 5 activate, 6 terminate, 10 power fail -
        /// are the polled events, and the argument for them is the carved poll structures
        /// themselves: forcing them would make 011014-011021 and the re-polls at 011415/011475
        /// dead code. That is the same elimination shape used for the SAVA group clear (6.4).</para>
        /// <para>So what is actually INFERRED is narrower than "the split": it is that the three
        /// polled bits do not ALSO force. Only bit 1 (illegal instruction, set by the real entry
        /// 000453) is exercised - any other forced bit walks a sorter arm that surfaces its own
        /// NotImplementedException if uncarved.</para>
        /// </summary>
        /// <para>Bits 4 and 7 are "Not used" in NEC-01 3.17.3 and must not force
        /// either (2026-09-06). The microcode uses bit 4 itself: the trap writer
        /// plants the one-hot of the pending trap number in AL#16 (011636B), the
        /// resume path restores it into S2 (011374B `S2 := AL#16`) and reads it
        /// straight back (011375B <c>AL#16 AND BM#4</c>) to decide 011377B's restart.
        /// Forcing on it sent the CPU to the sorter with no recognised cause and
        /// into the 007744B dead park - LINKER-B01, CAT-CAT5 and the linkage
        /// loader's "ND-500 timeout". Pinned by EnttFaultRestartTests.</para>
        private const uint S2ForcingMask = 0xFFFu & ~((1u << 4) | (1u << 5) | (1u << 6) | (1u << 7) | (1u << 10));

        /// <summary>
        /// The attached memory. Null until attached; the real init path issues no
        /// memory operations, and a microword that does while nothing is attached
        /// throws (see <see cref="IMicroMemory"/>).
        /// </summary>
        public IMicroMemory? Memory
        {
            get => Mem.Memory;
            set => Mem.Memory = value;
        }

        /// <summary>
        /// The 5015 TAG-OUT dataway (the 3022 / ND-100 side). Null until attached; a
        /// microword that executes <c>W,IO</c> with nothing attached throws - the
        /// mailbox path is meaningless without an interface (milestone 2).
        /// </summary>
        public ITagOutSink? IoSink;

        /// <summary>
        /// The 5018 prefetch processor + OR-logic model (milestone 3a): decodes
        /// macro instructions from <see cref="Memory"/>, delivers OR-logic operand
        /// selects, and feeds the opcode-map output to JMPMAP. Its memory reference
        /// is synced from <see cref="Memory"/> at every PRF command that needs it.
        /// </summary>
        public readonly Prefetch500 Prefetch;

        /// <summary>
        /// Control of the external arithmetic unit.
        /// </summary>
        internal readonly ExternalArithmetic Arithmetic;

        /// <summary>
        /// Every access to memory: translation, protection, faults and the memory request of a microword.
        /// </summary>
        internal readonly MemorySystem Mem;

        /// <summary>
        /// The MM channel that took the most recent D,ITSB/D,DTSB write - the
        /// target of a following D,TSBIND strobe (the data walker's 012154 ->
        /// 012155 idiom; INFERRED item 34).
        /// </summary>
        private MmsChannel? _lastTsbWrite;

        /// <summary>
        /// Supply MISTAT bit 15 so the sequential-TSB arm at 012170B is
        /// reachable. ON by default: returning 0 is NOT a neutral default, it is
        /// a known-wrong one - it makes the sequential TSB unreachable, and the
        /// real machine demonstrably used it (with the bit supplied, the swapper
        /// reaches idle and cpu-stat runs; with it stubbed to 0, both livelock).
        /// Set ND500UC_MISTAT15=0 to restore the old stub for an A/B run.
        /// The bit's exact MEANING is still unknown - see the AselXdMistat case.
        /// </summary>
        private static readonly bool _mistatBit15Experiment =
            Environment.GetEnvironmentVariable("ND500UC_MISTAT15") != "0";

        /// <summary>
        /// Total microwords executed since construction/reset.
        /// </summary>
        public long TickCount;

        /// <summary>
        /// Per-address execution counters - the milestone-1 trace: which words the
        /// init path really executed and how often (the IDLE spin dominates). Public
        /// array per the hot-path rules; diagnostic only.
        /// </summary>
        public readonly int[] ExecCount = new int[ControlStore.WordCount];

        /// <summary>
        /// Creates the engine over a control store.
        /// </summary>
        /// <param name="controlStore">
        /// The control store to execute (typically loaded with CONT-STORE-10611).
        /// </param>
        public CpuND500UC(ControlStore controlStore)
        {
            Cs = controlStore;
            Cache = new MicrowordCache(controlStore);
            Prefetch = new Prefetch500(Regs, this);
            // Plan item 1.2: the SP latch fires because a word sits at CS 010461B, so if that
            // word is ever changed the address match becomes a claim about a word nobody
            // reasoned about. Snapshot it now, while it is still the loaded image, so a later
            // patch can be DETECTED rather than silently changing what SP means.
            _ctxLoadWordHiAtLoad = controlStore.Hi[CtxLoadAdPcWord];
            _ctxLoadWordMidAtLoad = controlStore.Mid[CtxLoadAdPcWord];
            _ctxLoadWordArgAtLoad = controlStore.Arg[CtxLoadAdPcWord];
            // Milestone 8: the prefetch-driven test conditions (COND,ENTER /
            // COND,CONOP / COND,DATOP) are evaluated live through the registers.
            Regs.Prefetch = Prefetch;
            Arithmetic = new ExternalArithmetic(Regs, Prefetch);
            Mem = new MemorySystem(this);
        }

        /// <summary>
        /// Resets the microengine to the MICRO-START 0 state: MPC = 0, stack and
        /// condition latch cleared. Registers are NOT touched - like the hardware,
        /// where register-file content survives a micro start and the microcode init
        /// path writes everything it relies on.
        /// </summary>
        public void Reset()
        {
            State = default;
            TickCount = 0;
            Array.Clear(ExecCount, 0, ExecCount.Length);
            Prefetch.Clear();
            // The AM#37 interlock instrument is diagnostic state, not register
            // content, so unlike the register files it DOES clear on a micro
            // start - a stale "last writer" from the previous run would be a
            // lie in exactly the report this exists to produce.
            Am37LastWriterCs = -1;
            Am37LastWriterValue = 0;
            Am37LastWriterTick = 0;
            Am37LastWriterP = 0;
            _am37GateCount = 0;
            _am37EngineWrites = 0;
            _setLimWrites = 0;
            _setLimFirstCs = -1;
            _unlockWrites = 0;
            _unlockFirstCs = -1;
            Regs.ResetMemDataTracking();

            // ── 2026-09-28, plan item 0.5. Everything below used to survive a micro
            // start, and each one makes a SECOND run in the same process report
            // something that is not about that run.
            //
            // _trailsFrozen is the worst of them: it latches at the first illegal-entry
            // dispatch and was never cleared, so once one run hit an illegal entry every
            // later run in the process recorded NOTHING into the windowed trails - an
            // empty trail that reads as "the routine was never entered" rather than as
            // "the instrument was switched off before you started". That exact mistake
            // cost a wrong conclusion on 2026-09-27.
            _trailsFrozen = false;

            // The pipeline latches. A stale _lastTsbWrite lets a TSB channel take a
            // TSBIND that belongs to the previous run, and the latches of Arithmetic
            // decide whether a collect word delivers a PAIR - carrying them across a
            // reset makes the first external result of the new run depend on the last one
            // of the old.
            _lastTsbWrite = null;
            Arithmetic.Reset();

            // The diagnostic trails. These are per-run evidence; keeping the previous
            // run's rows in them is the "stale diagnostic reads as a measurement" shape.
            _faultTrail.Clear();
            _trapTrail.Clear();
            _pTrail.Clear();
            _pChanges.Clear();
            _ctxPTrail.Clear();
            _capTrail.Clear();
            _callRestartTrail.Clear();
            _illegalTrail.Clear();
            _capGateTrail.Clear();
            _retAddrTrail.Clear();
            _pAnchorTrail.Clear();
            _watchLog.Clear();
            _physWatchLog.Clear();

            // Per-run, for the same reason as the trails above: a fabricated-source
            // consultation from the previous run would answer the current run's question.
            Array.Clear(_fabReadCount, 0, _fabReadCount.Length);
            Array.Clear(_fabFirstCs, 0, _fabFirstCs.Length);
            Array.Clear(_fabLastCs, 0, _fabLastCs.Length);
        }

        /// <summary>
        /// Executes microwords until <paramref name="maxTicks"/> have run.
        /// </summary>
        /// <param name="maxTicks">
        /// The number of microwords to execute.
        /// </param>
        public void Run(long maxTicks)
        {
            for (long i = 0; i < maxTicks; i++)
            {
                Tick();
            }
        }

        /// <summary>
        /// Executes microwords until the microprogram counter enters
        /// <paramref name="targetLow"/>..<paramref name="targetHigh"/> (inclusive) or
        /// <paramref name="maxTicks"/> run out.
        /// </summary>
        /// <param name="targetLow">
        /// The low end of the target address range.
        /// </param>
        /// <param name="targetHigh">
        /// The high end of the target address range.
        /// </param>
        /// <param name="maxTicks">
        /// The tick budget.
        /// </param>
        /// <returns>
        /// True when the range was reached within the budget.
        /// </returns>
        public bool RunUntil(int targetLow, int targetHigh, long maxTicks)
        {
            for (long i = 0; i < maxTicks; i++)
            {
                if (State.Mpc >= targetLow && State.Mpc <= targetHigh)
                {
                    return true;
                }
                Tick();
            }
            return State.Mpc >= targetLow && State.Mpc <= targetHigh;
        }

        /// <summary>
        /// Executes one microword.
        /// </summary>
        /// <exception cref="NotImplementedException">
        /// Thrown when the word uses a feature milestone 1 does not model (OR logic,
        /// memory requests, unimplemented ALU/COND/SEQ/select codes), with the octal
        /// field value and CS address in the message.
        /// </exception>
        public void Tick()
        {
            _csRing[_csRingCount % _csRing.Length] = (ushort)State.Mpc;
            _csRingP[_csRingCount % _csRing.Length] = Regs.P;
            _csRingCount++;
            // Every CHANGE of P, with the microword that was running when it
            // happened - a ring, so the last changes survive a whole boot.
            if (Regs.P != _lastSampledP)
            {
                if (_pChanges.Count >= 400)
                {
                    _pChanges.RemoveAt(0);
                }
                _pChanges.Add($"P 0x{_lastSampledP:X8} -> 0x{Regs.P:X8} (seen entering CS {Convert.ToString(State.Mpc, 8)}B)");
                // Same change, interleaved into the traced process's own trail
                // (off unless Prefetch.UserTrailProcess is set). cpu-stat's
                // `entd` at 0x0800453A lands back in the CALLER instead of
                // falling through to 0x0800453B, and only the microword that
                // moved P can say which of the two PRF,PCONT paths did it.
                Prefetch.UserNote(
                    $"      P 0x{_lastSampledP:X8} -> 0x{Regs.P:X8} at CS {Convert.ToString(State.Mpc, 8)}B");
                _lastSampledP = Regs.P;
            }

            // ── MON-CALL PARAMETER TRAIL (diagnostic, rides the user trail so
            // it is off unless Prefetch.UserTrailProcess is set). A MON call
            // passes its arguments as (address, value) pairs through the
            // message and the answer comes back the same way:
            //   OUT  010514B-010521B / 010522B-010526B - the argument walk.
            //        010515B/010523B `A,XD,DLADDR D,AM#20 MEM,RD1 ... AA,EA1`
            //        take the operand's ADDRESS and read its VALUE; 010516B/
            //        010520B ship them out (AL#20 is the message cursor).
            //   BACK 010303B reads an ADDRESS, 010304B `DP := AM#20`,
            //        010305B reads the VALUE, 010306B stores it at [DP].
            // Measured 2026-08-20: for MON 422B GSWSP the copy-back writes the
            // right cell (0x08000E04) with a ZERO value, so the returned
            // logical segment number never arrives and the runtime's
            // `b:= $0x8000E2C` builds B in segment 0. This names the cursor and
            // the words at every step so the OUT side and the BACK side can be
            // lined up against each other.
            int monWord = State.Mpc;
            if (monWord == 0x114C || monWord == 0x114D || monWord == 0x114E
                || monWord == 0x1150 || monWord == 0x1152 || monWord == 0x1153
                || monWord == 0x1156
                || monWord == 0x10C3 || monWord == 0x10C4 || monWord == 0x10C5
                || monWord == 0x10C6)
            {
                Prefetch.UserNote(
                    $"      MONPARM CS {Convert.ToString(monWord, 8)}B "
                    + $"AL#20=0x{Regs.Al[16]:X8} AM#20=0x{Regs.Am[16]:X8} "
                    + $"DP=0x{Regs.Dp:X8} DP2=0x{Regs.Dp2:X8} AM#12=0x{Regs.Am[10]:X8}");
            }
            // ----- 5010 trap force (milestone 5). With the trap system armed
            // (TRAPONOFF != 0) and a FORCING S2 bit pending, the special-entry
            // PROM overrides the next control-store address with the trap entry
            // (000627B -> the sorter 011022). Taking the trap DISARMS the system
            // (one-shot; INFERRED) - which is exactly why the microcode re-arms
            // it explicitly: 011402 (TRAPONOFF := 1) is called both on the
            // start-path re-entry (011342's chain, before JMPMAP) and at the end
            // of the trap writer (011327), and the IDLE head re-arms every spin.
            // Without the disarm, the sorter itself (S2 still set until the
            // TRAPCLR at 011232) would re-force in an endless loop. -----
            if (Regs.TrapOnOff != 0 && (Regs.S2 & S2ForcingMask) != 0)
            {
                // ── Milestone 9: DEFER a pure INSTRUCTION-failure force (S2
                // bit 8 alone) while the faulted decode's own microwords are
                // still running. The real prefetch fetch is ASYNCHRONOUS: the
                // words between PRF,START and the dependent JMPMAP execute
                // normally (CALL's 002346B zeroes the AM#37 interlock there -
                // the MON-call detection at 002356B requires it), and the
                // JMPMAP then STALLS on the missing map output until the trap
                // takes over (the stall latch below). Any other forcing bit
                // (data failure, illegal instruction...) forces immediately -
                // the milestone-5/6 behavior, unchanged. ──
                bool deferInstrFault = (Regs.S2 & S2ForcingMask) == (1u << 8)
                    && Prefetch.DecodeFaulted && !State.JmpmapStalled;
                if (!deferInstrFault)
                {
                    // ── Milestone 10: MID-BODY fault restart - roll P back to
                    // the instruction START. The TSB-miss walk ends in a FULL
                    // instruction restart (walk tail -> 011370 -> 011377
                    // `DP := P` -> PRF,START re-decode), and P must then hold
                    // the FAULTED instruction's start - but the entry-word /
                    // preamble PRF,PCONTs have already advanced P past the
                    // consumed operands (CALL's 002345B A,P return-address
                    // capture pins that P DOES advance mid-instruction). The
                    // swapper's INIT was the first mid-body fault ever
                    // executed: its frame write missed the TSB with P already
                    // past the whole instruction, and the restart re-decoded
                    // the NEXT instruction with a half-built frame. INFERRED:
                    // the real 5018 restores P from its instruction-start
                    // latch when the MM failure traps; rollback only on the
                    // MM-failure bits (8/9) - stop-class traps keep the
                    // milestone-5 behavior (their writers position P
                    // themselves, e.g. the MOCALL 010527B AD,PC). ──
                    // The guard is BodyInFlight, not HasInstruction: ENTT's
                    // 011666B PRF,CLEAR drops HasInstruction while its frame
                    // build is still writing, and the fault at 011673B then
                    // skipped this rollback, resuming cpu-stat's handler PAST
                    // its ENTT (2026-09-05, EnttFaultRestartTests).
                    // EXPERIMENT 2026-09-05: every trap forced from inside an
                    // instruction body, not only MM failures. cpu-stat's STO
                    // inside GETB reached the same restart chooser (011075B/
                    // 011076B -> P) with P already past GETB, so RETT resumed
                    // after GETB and it was never retried. Judged by the sweep.
                    if (Prefetch.HasInstruction || Prefetch.BodyInFlight)
                    {
                        // ── ROLLBACK PROBE (2026-08-23). MEASURED in
                        // m-run.txt: at CS 011400B (`DP := P; PRF,START`, the
                        // full-instruction restart) a fetch fault at
                        // 0x08000952 moved P from 0x08000951 to 0xF80000FF -
                        // a segment-31 monitor-call address belonging to the
                        // PREVIOUS process, from before a context switch. P
                        // landing in segment 31 with no CALL having run means
                        // AM#37 is still -1, so the capability gate at
                        // 002357B takes the ISE arm (002353B) and SINTRAN
                        // reports TRAP HANDLER MISSING. This records WHICH of
                        // InstructionStart / the re-parse anchor supplied the
                        // stale value; it writes into the uncapped load log,
                        // so there is no ring to fill and no cap to hit.
                        // Prefer the re-parse resume latch: the re-parse arm
                        // of PRF,START never decodes, so InstructionStart can
                        // still belong to another process. See
                        // Prefetch500.ReparseResumeStart for the measurement.
                        // FaultRestartStart differs from InstructionStart only
                        // inside a locally invoked trap handler's ENTT, where
                        // it still names the instruction that trapped (see the
                        // field's remarks).
                        uint rollbackTo = Prefetch.ReparseResumeStart != 0
                            ? Prefetch.ReparseResumeStart
                            : (Prefetch.FaultRestartStart != 0 ? Prefetch.FaultRestartStart : Prefetch.InstructionStart);
                        if (rollbackTo != Regs.P)
                        {
                            LoadLogEvent(
                                $"ROLLBACK P 0x{Regs.P:X8} -> 0x{rollbackTo:X8}"
                                + $" reparseResume=0x{Prefetch.ReparseResumeStart:X8}"
                                + $" instrStart=0x{Prefetch.InstructionStart:X8}"
                                + $" S2=0x{Regs.S2:X} CS={Convert.ToString(State.Mpc, 8)}B"
                                + $" lastStartDp=0x{Prefetch.LastStartDp:X8}"
                                + $" prevStart=0x{Prefetch.PreviousInstructionStart:X8}"
                                + $" decodeFault={Prefetch.DecodeFaulted}");
                        }
                        Regs.P = rollbackTo;
                        Regs.NpcLatch = rollbackTo;
                        // (Milestone 14: the milestone-12 MarkRestartPending
                        // guard is retired - PRF,CLEAR no longer moves P, so
                        // nothing can undo this rollback before the re-decode.)
                    }
                    Regs.TrapOnOff = 0;
                    Regs.TrapForces++;
                    State.Mpc = TrapForcedEntry;
                    State.JmpmapStalled = false;
                }
            }

            int address = State.Mpc;
            ExecCount[address]++;

            // ── TRAP FORCED FROM INSIDE A BODY (000627B = 0x197). The microcode
            // raises its own traps with a plain `JMP 627` (STO at 002636B, ISE
            // at 002353B, ...), so they never pass the MM-failure rollback above.
            // On the hardware P is not moved by operand consumption; only AD,PC
            // moves it. So a trap raised before this instruction's AD,PC must
            // present the instruction START as P - that is what the sorter's
            // restart chooser (011075B/011076B -> P) and the trap prelude
            // (011243B `A,P` -> ctx[240B]) read, and what RETT resumes at.
            // Measured 2026-09-05: cpu-stat's STO inside GETB recorded GETB+3,
            // RETT resumed after GETB, GETB was never retried and the program
            // used a stale W1. The prefetch pointer (NpcLatch) is left alone so a
            // later AD,PC (the MOCALL writer 010527B) still lands after the
            // instruction. INFERRED from 011735B/002344B/007530B; judged by the
            // boot.
            if (address == 0x197 && Prefetch.BodyInFlight && !Prefetch.AdPcSeen
                && Prefetch.FaultRestartStart != 0 && Regs.P != Prefetch.FaultRestartStart)
            {
                LoadLogEvent($"ROLLBACK-TRAP P 0x{Regs.P:X8} -> 0x{Prefetch.FaultRestartStart:X8}"
                    + $" instrStart=0x{Prefetch.InstructionStart:X8} S1=0x{Regs.S1:X8} S2=0x{Regs.S2:X}");
                Regs.P = Prefetch.FaultRestartStart;
            }

            // ── AM#37 GATE RECORD (see the block above Tick). Two integer
            // compares per tick, and the ring write only fires on the ~90 gate
            // visits a whole boot makes. Recorded BEFORE the word runs, because
            // 002356B's own ALU result IS the AM#37 the gate tests. ──
            if (address == MonCapGateCs || address == IseArmCs)
            {
                ref Am37GateVisit slot = ref _am37Gates[_am37GateCount % _am37Gates.Length];
                slot.Cs = (ushort)address;
                slot.WriterCs = Am37LastWriterCs;
                slot.Am37 = Regs.Am[31];
                slot.Cap = Regs.Am[28];         // AM#34 - the capability 012251B fetched
                slot.P = Regs.P;
                slot.Tick = TickCount;
                _am37GateCount++;
            }

            // ── P-BECOMES-THE-ANCHOR PROBE (2026-08-22). Three specific paths
            // have been refuted by measurement - the AM#37 restart arm, an early
            // anchor retire, and the CALL return address - so instead of naming a
            // fourth suspect, this catches WHOEVER writes it. The failure
            // precondition is exactly "P became the re-parse anchor", and the
            // microword address that did it names the path outright.
            uint _pBeforeWord = Regs.P;
            TickCount++;

            // ── CALL-RESTART TRAIL (diagnostic only, 2026-08-20). The walk tail
            // decides whether a faulted CALL resumes at its mid-instruction
            // anchor or just keeps P:
            //   012334B `ALU,AND A,AL#10 B,BM#1 COND,MZRO NEXT SET`  (select)
            //   012335B `ALU,ADIR A,AM#37 C,SEQ NEXT F,JMP 12363,0`  (latch AM#37==0)
            //   012336B `C,SEQ NEXT F,JMP 11370,0`
            //       AM#37 == 0 -> NEXT -> 012337B `A,AM#36 D,DP JMPNS 10460` (P := AM#36)
            //       AM#37 != 0 -> JMP 011370B, P kept as it stands
            // and 011370B itself then sets AM#37 := -1, so a SECOND fault inside
            // the same CALL legitimately skips the restore. A full boot's 24-word
            // fault path only shows the LAST walk, which cannot tell "the restore
            // never happened" apart from "it happened on an earlier walk". Record
            // every visit with the registers that decide it, so the boot can say
            // which. Reads registers BEFORE the word runs - that is what the
            // condition chain already latched. A RING: a boot walks the TSB
            // thousands of times.
            // ── CONTEXT P TRAIL (diagnostic only, 2026-08-20). The boot dies
            // with the context block handing P back as 0x08000009 on a process
            // START (010200B in the fault path, B = 0). The walk and the CALL
            // restart are both proven innocent, so the question is which SAVE
            // wrote that P and which LOAD read it:
            //   010330B save entry / 010363B `ALU,ADIR A,P D,AM#20`  (P -> ctx)
            //   010337B load entry / 010423B `A,AM#20 D,DP`          (ctx -> P)
            //   011074B `A,SP D,DP`   -> the hardware saved-P restart selector
            //   011076B `A,P B,AM#36 D,DP C,ALU` -> the AM#37 selector: DP
            //            becomes AM#36 when AM#37 == 0, else P. For a mid-CALL
            //            fault this hands the SWAPPER the mid-instruction
            //            anchor - which is why a stale anchor can reach the
            //            context block at all.
            // Records the registers BEFORE the word runs. A RING - a boot
            // switches context constantly.
            // 010365B (0x10F5) `A,B D,AM#20` = the B SAVE slot and 010425B
            // (0x1115) `A,AM#20 D,B` = the B LOAD slot of the same 29-entry
            // context table. cpu-stat stores into its own frame at its THIRD
            // instruction (`w1 =: b.0xC` at 0x08000010) without ever executing
            // an ENTD of its own, so the B it uses can only come from the
            // context block SINTRAN built. Measured 2026-08-20: B is 0 for the
            // whole process and that store faults. These two entries say
            // whether the block holds a zero or whether the load never ran.
            if (address == 0x10D8 || address == 0x10F3 || address == 0x10DF
                || address == 0x1113 || address == 0x123C || address == 0x123E
                || address == 0x10F5 || address == 0x1115 || address == 0x10E4
                || address == 0x1364 || address == 0x1362)
            {
                // 011542B (0x1362) `AM#23 := (AM#22 << 8) + base` and 011544B
                // (0x1364) the 32-bit store itself are the WRITE side of the
                // context block - the path MICFU 21B (3WREG, register block)
                // and MICFU 17B (3DEPR, single deposit) both end in. AM#25 is
                // the byte offset (register number * 4) and AM#20 the value,
                // so these two say WHICH register number SINTRAN seeds with
                // WHICH value - the only way to line the write side up against
                // the 29-entry LOAD table that drives B from slot 2.
                // 010344B (0x10E4) `ALU,ADIR A,DATA D,AM#20 JMPNS 10420` is the
                // per-slot READ of the context LOAD loop: AM#20 holds the word
                // just fetched out of the block and AL#23 is the slot counter,
                // so logging it dumps the WHOLE 29-slot block as SINTRAN wrote
                // it - which is the only way to tell a zero in memory apart
                // from a load that never applied it.
                if (_ctxPTrail.Count >= 1200)
                {
                    _ctxPTrail.RemoveAt(0);
                }
                _ctxPTrail.Add(
                    $"CS {Convert.ToString(address, 8)}B: P=0x{Regs.P:X8} B=0x{Regs.B:X8} SP=0x{Regs.Sp:X8} "
                    + $"AM#36=0x{Regs.Am[30]:X8} AM#37=0x{Regs.Am[31]:X8} "
                    + $"AM#20=0x{Regs.Am[16]:X8} AM#22=0x{Regs.Am[18]:X8} "
                    + $"AL#23={Regs.Al[19]} AM#23=0x{Regs.Am[19]:X8} AM#25=0x{Regs.Am[21]:X8} "
                    + $"instr=0x{Prefetch.InstructionStart:X8} tick={TickCount}"
                    // The SAVE entry gets its path too: 010330B is reached both
                    // from the ND-100 command handlers and from the process-switch
                    // compare (011473B/011474B, AM#10 vs AM#22). Which one commands
                    // the save that captures a mid-instruction P decides whether
                    // the engine is being preempted somewhere the real machine
                    // would not be.
                    + (address == 0x10D8 ? $" path=[{CsTail(40)}]" : ""));
            }

            // ── CAPABILITY-ADDRESS TRAIL (see the _capTrail declaration for the full
            // reasoning). 011454B / 011456B / 011465B are the MICFU 31B address-forming
            // words; 012106B is the capability READ. AM#<octal> maps to Am[<octal read as
            // decimal>], the same convention the context trail above uses (AM#20 -> Am[16]).
            // 012106B (0x1446) IS DELIBERATELY NOT WATCHED HERE - see the note below.
            if (address == 0x132C || address == 0x132E || address == 0x1335)
            {
                if (_capTrail.Count < 400)
                {
                    // AM#23 >> 8 is B[54]; AM#32 is that same value once 011455B has run.
                    // DOMR is printed beside it so the decisive equality can be read off a
                    // single line rather than reconstructed across two.
                    string capLine =
                        $"CS {Convert.ToString(address, 8)}B: "
                        + $"AM#20=0x{Regs.Am[16]:X8} AM#23=0x{Regs.Am[19]:X8} "
                        + $"AM#31=0x{Regs.Am[25]:X8} AM#32=0x{Regs.Am[26]:X8} "
                        + $"AM#34=0x{Regs.Am[28]:X8} AM#35=0x{Regs.Am[29]:X8} "
                        + $"DDOMR=0x{Regs.Dmm.Domr:X2} IDOMR=0x{Regs.Imm.Domr:X2} "
                        + $"tick={TickCount}";
                    _capTrail.Add(capLine);
                    if (_capTrailFile != null)
                    {
                        // Eager append: a host crash mid-boot must not lose this.
                        try { System.IO.File.AppendAllText(_capTrailFile, capLine + "\n"); }
                        catch { /* diagnostics must never break the run */ }
                    }
                }
            }

            // ── THE SEGMENT-31 MON GATE (2026-08-23) ─────────────────────────
            // cpu-stat now reaches a MON call and SINTRAN answers "TRAP HANDLER
            // MISSING at program address: 37 377B" (P = 0xF80000FF = the
            // segment-31 trampoline for MON 377B). The microcode gate is exact:
            //   012250  A,XD,ILADDR D,AM#31 MEM,RD2      form + fetch the capability
            //   012251  A,DATA D,AM#34 TYP,HW SET COND,MZRO   AM#34 := capability
            //   012252  ALU,AND A,AM#34 B,BM#17 ...            test BIT 15
            //   012253  ... T,NEXT F,JMP ADDR=002354           bit15 SET -> MOCALL arm
            // So a CALL into segment 31 reaches the monitor path ONLY when the
            // capability has bit 15. We take the normal arm, so either the entry
            // is zero (SINTRAN never wrote one for this domain) or we are reading
            // a DIFFERENT address than SINTRAN wrote - open question, task #68.
            // Both are visible here: AM#31 is the address the walk formed, AM#34
            // is the value it got.
            //
            // FILTERED HARD on purpose. The note below records that a capability
            // probe at 012106B PERTURBED the run and became the prime suspect for
            // a divergence, so this watches ONE word (012252B = 0x14AA), reads
            // registers only, and caps at 64 entries.
            // A RING, not a first-64 cap. MEASURED: a first-64 cap filled by tick
            // ~509000 - all of them IDOMR=0 swapper lookups, including the one that
            // PROVES segment 31 works (capAddr=0xF80000FF cap=0xC000 bit15=SET at
            // tick 168198) - and never reached cpu-stat's MON call at ~4.2M ticks.
            // The interesting lookup is the LAST one, so keep the tail.
            if (address == 0x14AA)
            {
                if (_capGateTrail.Count >= 64)
                {
                    _capGateTrail.RemoveAt(0);
                }
                _capGateTrail.Add(
                    $"CS 012252B: capAddr(AM#31)=0x{Regs.Am[25]:X8} cap(AM#34)=0x{Regs.Am[28]:X4} "
                    + $"bit15={((Regs.Am[28] & 0x8000) != 0 ? "SET" : "clear")} "
                    + $"capBase(AM#35)=0x{Regs.Am[29]:X8} ilc=0x{Regs.IlcLatch:X8} "
                    + $"IDOMR=0x{Regs.Imm.Domr:X2} P=0x{Regs.P:X8} tick={TickCount}");
            }

            // ── WHY cpu-stat stops, measured 2026-08-20 (the probe that
            // established it has been removed; the finding is written up in
            // $RETRO_REPOS\ND500UC\docs\CPU-STAT-B-REGISTER-ZERO-2026-08-20.md).
            //
            // The program dies on its THIRD instruction, `w1 =: b.0xC` at
            // 0x08000010, with B = 0, so the store goes to logical 0x0000000C.
            // The microcode makes that fatal by construction: the TSB walker
            // takes the segment straight off the logical address (012075B
            // `AM#34 := LA >> 27`), NOT from CSEG - and CSEG's segment field is
            // always 0 anyway, because the only word that writes it (012137B)
            // builds its value from the capability's protect bits with 012136B
            // masking everything but bits 5-7. So a B-relative address with
            // B=0 is segment 0, whose capability is zero, and the sorter
            // reports PROTECT VIOLATION (TRAPN 44B).
            //
            // B=0 cannot be what the machine intends: CALL never touches B
            // (002341B-002347B set AM#36, L, AM#37 only), ENTD with argument
            // count zero builds no frame (000323B -> 002412B), and ENTER
            // derives every frame from `[B + 8]` (002416B/002417B/002451B).
            // A one-run probe that forced B to a mapped data address carried
            // the program through two further CALLs, so B is the whole blocker
            // at this point.
            //
            // Where it SHOULD come from is OPEN. SINTRAN's 44-register image
            // (MICFU 21B, then two 17B deposits) carries only P (reg 0),
            // PS (18), THA (22), and two extended cells - B (2), R (3),
            // TOS (19), LL (20) and HL (21) are all zero. The numbering is
            // cross-verified: reg 22 THA is the trap-handler base 011623B
            // reads through AL#7, reg 19 TOS is the AM#7 that ENTER's overflow
            // check compares against (002421B), and regs 23/24 CED/CAD are the
            // AM#15/AM#14 that 011502B-011505B feed to DOMR/ADOM. So the whole
            // stack-and-limits group is missing UPSTREAM of the microcode.

            // ── The CALL re-parse state is PER-PROCESS, so it rides the context
            // switch. A CALL whose target page-faults stops the process with P on
            // the mid-instruction anchor (011076B/012426B pick AM#36 when AM#37 is
            // 0); SINTRAN switches away and restarts it at that anchor thousands
            // of ticks later. 011400B PRF,START there would decode the CALL's
            // argument-COUNT byte as an opcode unless the CALL's decode state is
            // still around - and the swapper's own CALLs destroy a global copy.
            // 010330B saves the RESIDENT process (AM#10); 010337B loads the
            // TARGET (AM#22) - the pair 011473B/011474B compares exactly those two.
            if (address == 0x10D8)
            {
                Prefetch.SaveReparseState((int)Regs.Am[8]);
            }
            else if (address == 0x10DF)
            {
                // The hardware keeps NO decoder state across the switch
                // (MICROCODE-FACTS-C section 7: 011370B PRF,CLEAR "everything
                // the decoder held from before the monitor call is gone"), so
                // drop it BEFORE the per-process re-parse state is loaded back.
                Prefetch.ResetDecodeStateForProcessSwitch();
                Prefetch.RestoreReparseState((int)Regs.Am[18]);
                // Detector only (see Prefetch500.DecodeStateIsCrossProcess):
                // tell the prefetch which process is now running so it can say
                // whether a later re-parse reuses ANOTHER process's decode
                // state. Changes no behaviour.
                Prefetch.NoteProcessSwitch((int)Regs.Am[18]);
            }

            // 012334B=0x14DC 012335B=0x14DD 012336B=0x14DE 012337B=0x14DF
            // 011370B=0x12F8 002346B=0x04E6 (the AM#37 := 0 word inside CALL).
            if (!_trailsFrozen
                && (address == 0x14DC || address == 0x14DD || address == 0x14DE
                    || address == 0x14DF || address == 0x12F8 || address == 0x04E6))
            {
                if (_callRestartTrail.Count >= 64)
                {
                    _callRestartTrail.RemoveAt(0);
                }
                // AM#37 is octal 37 = index 31; AM#36 is octal 36 = index 30.
                _callRestartTrail.Add(
                    $"CS {Convert.ToString(address, 8)}B: AM#37=0x{Regs.Am[31]:X8} "
                    + $"AM#36=0x{Regs.Am[30]:X8} P=0x{Regs.P:X8} "
                    + $"instr=0x{Prefetch.InstructionStart:X8} tick={TickCount}");
            }

            // ── 002345B = 0x4E5 `ALU,ADIR A,P D,L COND,ENTER NEXT SET PRF,START`
            // - the CALL's RETURN-ADDRESS write (2026-08-22).
            //
            // The microcode's own sequence says what P must be here:
            //   002341B `A,P D,AM#36 ; PRF,PCONT`  - AM#36 := P (the count
            //            operand's address = the anchor), and the SAME word's
            //            PCONT then advances P PAST the count operand
            //   002343B `D,LC ORB TYP,BY`          - LC := the count
            //   002345B `A,P D,L`                  - L := P = the RETURN address
            // So by 002345B, P must be argsStart (one past the count byte). If it
            // is still the ANCHOR, L is one byte short, RET lands on the count
            // operand, and the next instruction-side walk restarts there and
            // decodes it as an opcode - which is exactly the measured failure
            // (retire correct at P in the callee, then P back on the anchor).
            //
            // The suspected mechanism is PcontStep's _freshStart guard: a PCONT
            // paired with a fresh PRF,START consumes NO operand, so 002341B's
            // PCONT would not advance P.
            //
            // Filtered on the FAILURE PREDICATE (P == anchor at this word), not on
            // the category "reaches 002345B" - that category runs constantly and
            // has flooded three previous logs.
            // FILTER WIDENED 2026-08-23. The old predicate (P == anchor) recorded
            // NOTHING on the run that dies, because the failing route is the MON /
            // CALLG one, not the I-walk restart it was written for. MEASURED: the
            // MON return sets P = 0x08000017, the argument-count byte of the CALL at
            // 0x08000012 whose count is 0 - so the correct resume is 0x08000018 and
            // L is ONE BYTE SHORT. That is the same defect the predicate was looking
            // for, arriving by a path it could not see. Record EVERY capture with
            // the anchor and argsStart beside it so "short by one" is visible
            // directly instead of inferred; the trail is frozen at the first illegal
            // dispatch and capped, so it cannot flood.
            // A RING, not a first-64 cap: MEASURED, a first-64 cap filled during the
            // swapper's own boot at tick ~194000 and never reached cpu-stat's failure
            // at ~4241000. Keeping the LAST 64 before the freeze puts the window
            // exactly on the failing call.
            if (!_trailsFrozen && address == 0x4E5)
            {
                if (_retAddrTrail.Count >= 64)
                {
                    _retAddrTrail.RemoveAt(0);
                }
                bool shortByOne = Regs.P == Prefetch.ReparseAnchorForDiag;
                _retAddrTrail.Add(
                    $"L:=P at 002345B: P=0x{Regs.P:X8} anchor=0x{Prefetch.ReparseAnchorForDiag:X8} "
                    + (shortByOne ? "SHORT-BY-ONE " : "ok ")
                    + $"[{Prefetch.ReparseDiag}] tick={TickCount}");
            }

            // ── THE ILLEGAL ENTRY, 000453B = 0x12B (2026-08-22). Every undefined
            // opcode routes here (the ~69 `JMP 453` stubs in the entry region),
            // and it is what raises S2 bit 1.
            //
            // A DEDICATED ring, because the CALL-restart ring above cannot answer
            // this: its words fire thousands of times per boot and its 64-entry
            // window had already flushed the two hits that matter by the time the
            // run ended. Landing here is RARE - twice in a whole boot - so every
            // hit is kept.
            //
            // WHAT IT DECIDES. cpu-stat dies because two restarts land on a
            // MID-INSTRUCTION address: 0x08000017 is the argument-count byte of
            // the CALL at 0x08000012, i.e. exactly the re-parse anchor 002341B
            // stores into AM#36. The re-parse itself is healthy (32 good entries
            // in the same run) and its state is saved per process, so the fault
            // is upstream at 012334B-012337B, which restart at AM#36 when
            // AM#37 == 0. That arm runs 566 times and nearly all are correct.
            //
            // So the open question is why the AM#37 == 0 guard is true for a CALL
            // that already retired - either AM#37 is not re-armed to -1 on some
            // completion path, or AM#36 is being read from a process whose CALL
            // is no longer live. AM#37/AM#36 plus the prefetch's own re-parse
            // state (pending flag and anchor) separate those two outright.
            if (address == 0x12B && _illegalTrail.Count < 64)
            {
                _illegalTrail.Add(
                    $"ILLEGAL 453B: P=0x{Regs.P:X8} DP=0x{Regs.Dp:X8} "
                    + $"AM#37=0x{Regs.Am[31]:X8} AM#36=0x{Regs.Am[30]:X8} "
                    + $"instr=0x{Prefetch.InstructionStart:X8} opcode={Convert.ToString(Prefetch.Opcode, 8)}B "
                    + $"procc=0x{Regs.Dmm.Procc:X2} [{Prefetch.ReparseDiag}] tick={TickCount}");
                // THE BYTES (2026-08-23). Read while the dying process's mapping is
                // still installed - after the run it is gone. "prev" is the
                // instruction that branched here, which is the one worth reading:
                // cpu-stat's trail ended 0x4533 -> 0x0, so 0x0 holds no instruction
                // at all and 0x4533 holds whatever sent it there.
                _illegalTrail.Add(
                    $"    bytes @P     0x{Prefetch.InstructionStart:X8}: {DumpProgramBytes(Prefetch.InstructionStart, 16)}");
                _illegalTrail.Add(
                    $"    bytes @prev  0x{Prefetch.PreviousInstructionStart:X8}: {DumpProgramBytes(Prefetch.PreviousInstructionStart, 16)}");
                // 24 bytes BEFORE the previous instruction. Deciding whether the
                // previous address is a REAL instruction boundary needs the bytes
                // leading into it - if the decode desynced earlier, "prev" is just
                // another byte in the middle of something.
                _illegalTrail.Add(
                    $"    bytes @pre-24 0x{Prefetch.PreviousInstructionStart - 24:X8}: {DumpProgramBytes(Prefetch.PreviousInstructionStart - 24, 24)}");
                // THE RUN-UP, captured HERE rather than after the run. The trail is a
                // 256-entry ring and cpu-stat keeps executing after the trap (its
                // handler prints, then calls MON 0 LEAVE), so by the end of the run
                // the window has rolled past the failure entirely. MEASURED: the
                // post-run trail ended on the LEAVE, showing nothing of the fault.
                // 64 entries, not 24: the failing CALL and its whole argument walk
                // must both be inside the window. With 24 the CALL itself (five
                // bytes earlier plus its callee) fell off the front, which left the
                // stride of the walk ambiguous.
                uint[] tr = Prefetch.MacroTrail();
                var trb = new System.Text.StringBuilder("    run-up: ");
                for (int t = tr.Length >= 64 ? tr.Length - 64 : 0; t < tr.Length; t++)
                {
                    trb.Append("0x").Append(tr[t].ToString("X8")).Append(' ');
                }
                _illegalTrail.Add(trb.ToString());
                // FREEZE every other trail here. cpu-stat keeps executing after the
                // trap (its handler prints, then MON 0 LEAVE), and the CALL-restart
                // trail is a 64-entry window - MEASURED, it had rolled completely
                // past the failure by the end of the run, showing only ticks
                // 4303xxx for a fault at 4299780. Freezing aligns every trail on the
                // moment that matters.
                _trailsFrozen = true;
                // WHO MOVED THE PENDING FLAG. The failure reads "pending=False", and
                // two guesses at why have already been wrong, so print the actual
                // transitions rather than reasoning about them.
                Prefetch.PendingTrailFrozen = true;
                var pt = Prefetch.PendingTrail;
                for (int q = 0; q < pt.Count; q++)
                {
                    _illegalTrail.Add("    pending " + pt[q]);
                }
            }

            // THE LOAD LOG - one line per microword, uncapped, while armed. The
            // register set is the one the capability walk and the domain/segment
            // machinery actually use, so the transcript is replayable: AM#15 is the
            // current-domain register, AM#14 the alternative-domain register, AM#35
            // the capability-table base the walker produces, AM#31/AM#33/AM#34 the
            // address-formation and value registers of 012245B-012253B.
            if (_loadLog != null)
            {
                LoadLogWrite(
                    $"W {Convert.ToString(address, 8),-6} P={Regs.P:X8} DP={Regs.Dp:X8} "
                    + $"AM#14={Regs.Am[12]:X8} AM#15={Regs.Am[13]:X8} "
                    + $"AM#31={Regs.Am[25]:X8} AM#33={Regs.Am[27]:X8} "
                    + $"AM#34={Regs.Am[28]:X8} AM#35={Regs.Am[29]:X8} "
                    + $"AL#17={Regs.Al[15]:X8} AL#20={Regs.Al[16]:X8} "
                    + $"THA={Regs.Al[7]:X8} AM#21={Regs.Am[17]:X8} "
                    + $"IDOMR={Regs.Imm.Domr:X2} DDOMR={Regs.Dmm.Domr:X2} "
                    + $"LC={Regs.Lc:X4} t={TickCount}");

                // ── THE THA TRAP-VECTOR SEQUENCE, called out by name ─────────
                // THA is AL#7 (the microcode writes it as `D,AL#7/D,THA`). The
                // vector is 64 x 32-bit entries and the handler for trap N lives
                // at THA + 4*N (ND-05.017.01 p.152). The microcode:
                //   011622  AM#33 := trapNumber * 4        (shift of AM#21)
                //   011623  DP := THA + AM#33              the vector CELL address
                //   011624  MEM,RD4 at DP                  read the handler address
                //   011625  DP := DATA, SET COND,MZRO      IS THE HANDLER ZERO?
                //   011626  SET COND,ENTER ... PRF,START   does the target hold ENTT?
                // 011625B is the "trap handler missing" decision the manual
                // describes, and 011626B is the ENTT half of it. 010451B is the
                // only word that WRITES THA, 010411B reads it back.
                // Octal -> hex: 011622=0x1392 011623=0x1393 011624=0x1394
                //               011625=0x1395 011626=0x1396 011640=0x13A0
                //               010451=0x1129 010411=0x1109
                switch (address)
                {
                    case 0x1129:
                        LoadLogWrite($"THA-WRITE  THA := AM#20 = {Regs.Am[16]:X8} (old THA={Regs.Al[7]:X8}) t={TickCount}");
                        break;
                    // ── THE MONITOR-CALL CAPABILITY GATE (2026-08-23) ──
                    // 012253B routes an INDIRECT capability (0xC000) to
                    // 002354B; 002356B sets the condition from AM#37 and
                    // 002357B consumes it: AM#37 == 0 (a CALL ran 002346B
                    // `FZRO D,AM#37`) continues to 002360B, anything else
                    // falls into 002353B `S2 |= BM#3` = instruction sequence
                    // error. MEASURED over a whole boot: 88 gates preceded by
                    // 002346B passed, the 2 preceded by 011370B/011624B took
                    // the ISE arm - which is the whole TRAP HANDLER MISSING
                    // failure. Logging AM#37 at the gate makes that visible
                    // without re-deriving it from the microword stream.
                    // The WRITER is the fact the two failing visits needed: the
                    // gate's verdict is decided entirely by which of AM#37's
                    // seven writers ran last (002346B = a CALL is in flight =
                    // pass; anything else = ISE). Kept as O(1) engine state so
                    // the line costs nothing to produce - see the AM#37
                    // instrument block above Tick.
                    case 0x4EE:     // 002356B - AM#37 -> COND
                        LoadLogWrite($"MONGATE    002356B AM#37={Regs.Am[31]:X8} P={Regs.P:X8} "
                            + $"AM#34(cap)={Regs.Am[28]:X8} "
                            + $"writtenBy={DescribeAm37Writer(Am37LastWriterCs)} "
                            + $"writerVal={Am37LastWriterValue:X8} writerP={Am37LastWriterP:X8} "
                            + $"writerT={Am37LastWriterTick} "
                            + $"arm={(Regs.Am[31] == 0 ? "PASS" : "ISE")} t={TickCount}");
                        break;
                    case 0x4EB:     // 002353B - S2 |= BM#3 (ISE)
                        LoadLogWrite($"ISE-ARM    002353B S2|=bit3  P={Regs.P:X8} AM#31={Regs.Am[25]:X8} "
                            + $"AM#37={Regs.Am[31]:X8} "
                            + $"writtenBy={DescribeAm37Writer(Am37LastWriterCs)} "
                            + $"writerP={Am37LastWriterP:X8} writerT={Am37LastWriterTick} t={TickCount}");
                        break;
                    case 0x1109:
                        LoadLogWrite($"THA-READ   THA = {Regs.Al[7]:X8} t={TickCount}");
                        break;
                    case 0x1392:
                        LoadLogWrite($"THA-VEC    trapNo(AM#21)={Regs.Am[17]:X8} -> index calc, THA={Regs.Al[7]:X8} t={TickCount}");
                        break;
                    case 0x1393:
                        LoadLogWrite($"THA-VEC    cell = THA({Regs.Al[7]:X8}) + AM#33({Regs.Am[27]:X8}) = {Regs.Al[7] + Regs.Am[27]:X8} t={TickCount}");
                        break;
                    case 0x1394:
                        LoadLogWrite($"THA-VEC    reading handler at DP={Regs.Dp:X8} t={TickCount}");
                        break;
                    case 0x1395:
                        LoadLogWrite($"THA-VEC    handler value(DATA)={Regs.MemData:X8} <- ZERO here means TRAP HANDLER MISSING t={TickCount}");
                        break;
                    case 0x1396:
                        LoadLogWrite($"THA-VEC    ENTT test at DP={Regs.Dp:X8} t={TickCount}");
                        break;
                    case 0x13A0:
                        LoadLogWrite($"THA-VEC    011640 THA({Regs.Al[7]:X8}) + BM#10 -> AM#33 t={TickCount}");
                        break;
                }
            }

            ref readonly Microword w = ref Cache.Words[address];

            // ----- Guards: features not modeled yet -----
            // ORA/ORB/ORD/ORT are REAL since milestone 3a; ORMEM + MEMRQ (the
            // MEM,RD/MEM,WR "OR'ed type" composites) and the plain MEMRQ memory
            // channel are REAL since milestone 3b (ExecuteMemoryRequest below).
            // ORMEM without MEMRQ never occurs in CONT-STORE-10611 (the Appendix A
            // composites always pair them) - surface it if a word contradicts that.
            if (w.OrMem != 0 && w.MemRq == 0)
            {
                throw new NotImplementedException(
                    $"ORMEM without MEMRQ at CS {Convert.ToString(address, 8)}B: no such composite exists in Appendix A - check the decode");
            }

            // ----- Pre-ALU condition sample (guide §9.2: the tested value reflects
            // the PREVIOUS word's result; C,SEQD/C,ALU/CSAVE may take the selection
            // from THIS word's SET). C,MEM (conditional memory reference, guide
            // §9.4) gates the memory request on the same current-selection value. -----
            bool condDelayed = false;       // for plain C,SEQ and C,MEM
            bool condCurrent = false;       // for C,SEQD / C,ALU / CSAVE / PRF,CEOPT / PRF,CEOPF
            bool needCurrent = w.CAlu != 0 || w.CSave != 0 || (w.CSeq != 0 && w.CSeqD != 0)
                || w.Prf == PrfCeopT || w.Prf == PrfCeopF;
            if ((w.CSeq != 0 && w.CSeqD == 0) || w.CMem != 0)
            {
                // ── C,MEM uses the PREVIOUSLY latched selection like plain
                // C,SEQ - NOT a same-word SET (milestone-11 correction of the
                // 3b "C,MEM joins the current-selection consumers" reading).
                // Pinned by the BI SMOVE bit loop: 005037B `MEM,RD1 C,SEQ
                // C,MEM COND,MZRO SET ...` must gate its source-byte read on
                // the loop condition MCRY latched at 004746B (elements
                // remain), while its own SET COND,MZRO only re-arms the
                // selection for the words after; with the same-word selection
                // the read fired on the WRONG iterations (the 8 pinned BI
                // diverges). 005037B/005044B are the only words in the image
                // pairing C,MEM with a same-word SET. ──
                condDelayed = Conditions.Evaluate(State.CondSelected, in State, Regs, address);
            }
            if (needCurrent)
            {
                int selection = w.Set != 0 ? w.Cond : State.CondSelected;
                condCurrent = Conditions.Evaluate(selection, in State, Regs, address);
            }
            bool seqCondition = w.CSeqD != 0 ? condCurrent : condDelayed;

            // ----- Operand read. The OR-logic DOMINATES the microword's own
            // selects (guide ch.4): with ORA/ORB set the prefetch delivers the
            // macro instruction's register / general operand; with ORT set the
            // data type comes from the macro instruction. -----
            uint a = w.OrA != 0 ? Prefetch.ReadRegisterA(address) : ReadA(in w, address);
            // The inhibit bits ride along for the DoubleXbl EA advance
            // (milestone 19, item 97) - every other delivery mode ignores them.
            uint b = w.OrB != 0
                ? Prefetch.ReadOperandB(address, w.Ea1Inh != 0, w.Ea2Inh != 0, w.Prf == PrfPcont)
                : ReadB(w.BSelect, address);
            // ── Milestone 10: B-operand SIGN-EXTENSION modifiers (chart bits
            // 119-118, def json B_OPERAND group: BYTW = bit 119 "byte to
            // word", HWTW = bits 119+118 "halfword to word"). The conversion
            // entries ride them on an ORB delivery (WCONV BY->W 000403B
            // `ALU,BDIR BYTW ... ORB TYP,BY`, H->W 000410B `ALU,BDIR HWTW ...
            // ORB TYP,HW`) - the OR-delivered operand is sign-extended on the
            // B path before the ALU. Bits 119-118 land in BSelect bits 3-2.
            //
            // MILESTONE 21 adds the THIRD code of the same 2-bit field: bit 118
            // alone = **BYTH, byte -> halfword sign extension**. Appendix A of
            // ND-30.013.02 (via microcode-500-def.json's B_OPERAND group) spells
            // the family out: "BYTW = bit 119 (byte to word), HWTW = bits
            // 119+118 (halfword to word), BYTH = bit 118 PLUS bit 41 (byte to
            // halfword - the extra bit 41 is as printed in the appendix)". The
            // only user in this image is the BY->H conversion entry 000402B,
            // which carries bit 118 but NOT bit 41 (word 2 of 000402B is
            // 000106B against 000206B for its BY->W twin 000403B - the two
            // sign-extension bits are adjacent and exclusive there, and word 6,
            // where bit 41 lives, is 000000B). So the disassembler prints the
            // raw `BSEL=4` rather than the BYTH mnemonic; the B-MUX code is
            // still the appendix's byte-to-halfword one. Reading bit 118 alone
            // as BYTH is what makes the 2-bit field a complete code
            // (0 = none, 1 = BYTH, 2 = BYTW, 3 = HWTW).
            //
            // ── RESOLVED 2026-09-28 (plan item 6.5): THE APPENDIX IS WRONG ABOUT BIT 41,
            // and it is not a close call. ND-05.012.01's microword format table assigns:
            //
            //     | 41 - 40 | External arithmetic ident. |
            //     | 41 - 40 | Carry select alternative ALU-function. |
            //
            // Bit 41 is the HIGH BIT OF EXUNIT (this engine decodes EXUNIT as 41-40, see
            // MicroFields.ExUnit), or the carry-select overlay under C,ALU. It cannot also be
            // a B-operand sign-extension bit: setting it on an external-arithmetic word would
            // select a DIFFERENT UNIT - 0 ARITH, 1 DOUBLE, 2 BCD - and on any other word it
            // would be meaningless.
            //
            // So "BYTH = bit 118 PLUS bit 41" in ND-30.013.02's appendix is a transcription
            // error or a different word numbering, not a rule this store obeys. Three things
            // agree against it: the format table, the only real user (000402B carries bit 118
            // and word 6 is 000000B, so bit 41 is clear), and the completeness of the 2-bit
            // code. The decode is right; the appendix row is the thing to distrust.
            //
            // The widened result's TYP: BYTW/HWTW produce a WORD, BYTH a
            // HALFWORD - the entry word's own TYP tags the SOURCE width
            // (TYP,BY on all three) and must not re-truncate the extension. ──
            int typ = w.OrT != 0 ? Prefetch.OrTypSelected(address) : w.Typ;
            if (w.OrB != 0)
            {
                int bsx = (w.BSelect >> 2) & 3;
                if (bsx == 3)
                {
                    b = (uint)(int)(short)b;                // HWTW: halfword -> word SX
                    typ = 0;                                // the RESULT is the widened WORD
                }
                else if (bsx == 2)
                {
                    b = (uint)(int)(sbyte)b;                // BYTW: byte -> word SX
                    typ = 0;                                // (the word's TYP tags the SOURCE width;
                                                            // the ALU width mask must not re-truncate)
                }
                else if (bsx == 1)
                {
                    b = (uint)(int)(sbyte)b;                // BYTH: byte -> halfword SX
                    typ = 2;                                // the RESULT is a HALFWORD (TYP,HW) - the
                                                            // ALU mask keeps 16 bits, so a negative
                                                            // byte reaches AM#20 as 0x0000FFxx and the
                                                            // continuation 002701B's 2-byte write
                                                            // (MEMNBY=1, TYP,HW) stores the sign.
                }
            }

            // ----- ALU (conditional ALU picks the false function/carry from the
            // ALU_FALSE/CARRY_FALSE overlay of EXFUNC/EXUNIT) -----
            int fn = w.AluTrue;
            int carrySelect = w.Carry;
            if (w.CAlu != 0 && !condCurrent)
            {
                fn = w.ExFunc;
                carrySelect = w.ExUnit;
            }
            // CRY,STAT (code 2) = carry-in from MAIN status (the S1 C bit,
            // ND-05.009.4 §6.5.1 bit 6) - resolved HERE because the static Alu has
            // no register access. This is the add/subtract-with-carry idiom: ADDC
            // entry 000135B `ALU,A+B CRY,STAT`, SUBC 000136B `ALU,A-B-1 CRY,STAT`
            // (= A - B - 1 + C, the ND borrow convention), INVC continuation
            // 001146B `ALU,A-B-1 CRY,STAT A,AM#5` (= NOT(op) + C).
            if (carrySelect == 2)
            {
                carrySelect = (Regs.S1 & Registers.S1Carry) != 0 ? 1 : 0;
            }
            // K,1IFZ rides the PREVIOUS word's Z (same pipeline stage as C,SEQ) -
            // sample it before this word's ALU overwrites the micro flags.
            bool preAluMZro = State.MZro;
            uint result = Alu.Execute(fn, carrySelect, a, b, typ, ref State, address);

            // ----- External unit (REAL for the SINGLE-float family since
            // milestone 7; shifts + UCTF real since milestone 5). An EXACT word
            // ISSUES an operation into the ARITH unit (ExtArith - float
            // add/sub/mul, the divide pipeline, converts); XRES DELIVERS the
            // unit's result register to the result bus - either in the same
            // word (F+ entry 000050B carries both) or in a later collect word
            // (the F/ collect 001105B, the F INCR collect 001110B). The unit is
            // synchronous - the microcode's own word spacing is the hardware
            // delay (survey §1.1; the ND-5000 ran the same model). DOUBLE
            // (EXUNIT=1) and BCD (EXUNIT=2) stay unmodeled and are guarded
            // against macro destinations. NOTE: on a C,ALU word the EXFUNC/
            // EXUNIT bits are the ALU_FALSE/CARRY_FALSE overlay, never an
            // external function. -----
            bool exUnknown = !Arithmetic.Step(in w, a, b, typ, State.Mpc);
            if (w.XRes != 0)
            {
                if (w.CAlu != 0)
                {
                    // XRES under C,ALU: the EXFUNC bits are the ALU_FALSE overlay -
                    // no external function is selectable. No executed word does
                    // this; deliver 0 only where NOTHING consumes it.
                    // 2026-09-28: the guard covers the MICRO destination (D,xxx ->
                    // WriteD below) as well as the macro ones. It used to test only
                    // OrD and the memory write, so a word selecting a micro register
                    // took the 0 silently - see the plan's item 0.1 and the note at
                    // the EXUNIT-1 site, which records that exact shape having
                    // already produced one wrong answer.
                    if (w.OrD != 0 || (w.OrMem != 0 && w.MemWr != 0) || w.DSelect != 0)
                    {
                        throw new NotImplementedException(
                            $"XRES with C,ALU overlay consumed by a destination at CS {Convert.ToString(address, 8)}B "
                            + $"(ORD={w.OrD} ORMEM={w.OrMem} MEMWR={w.MemWr} DSEL={Convert.ToString(w.DSelect, 8)}B): not modeled yet");
                    }
                    result = 0;
                }
                else if (exUnknown)
                {
                    // An unmodeled external function's result consumed by ANY
                    // destination would silently deliver a wrong 0 - surface it
                    // instead (the milestone-3b guard, now covering DOUBLE/BCD and
                    // the unimplemented EXFUNC codes).
                    // 2026-09-28: extended to the MICRO destination (D,xxx ->
                    // WriteD below). The guard used to test only OrD and the memory
                    // write, so a word selecting a micro register took a silent 0 -
                    // which is what the EXUNIT-1 note below means by the D ALOG2
                    // form "completing with garbage". Plan item 0.1.
                    if (w.OrD != 0 || (w.OrMem != 0 && w.MemWr != 0) || w.DSelect != 0)
                    {
                        throw new NotImplementedException(
                            $"XRES external-unit function {Convert.ToString(w.ExFunc, 8)}B (EXUNIT {w.ExUnit}) consumed by a destination at CS {Convert.ToString(address, 8)}B "
                            + $"(ORD={w.OrD} ORMEM={w.OrMem} MEMWR={w.MemWr} DSEL={Convert.ToString(w.DSelect, 8)}B): not modeled yet");
                    }
                    result = 0;
                }
                else if (w.BSelect != BselExtResult && w.BSelect != BselExtResultLeast)
                {
                    // Same-word compute or a later collect.
                    result = Regs.Fpu.Result;
                    // D-twin shape: a single (non-pair) XRES delivery routes
                    // the XBL latch into an AD destination's LEAST half
                    // (item 98 - see the field remarks).
                    Arithmetic.LeastFromXbl = !Arithmetic.PairDelivery && w.ExAct != 0
                        && Prefetch.DoubleXblShape;
                }
                // else: BSEL 700B - the ALU already CONSUMED the external
                // result on the B bus, and the ALU output is what the
                // destination takes (milestone 13). The classic collects
                // (001104B/001105B/001110B...) are ALU,BDIR + BSEL=700 +
                // XRES - two routes to the same value, so this changes
                // nothing for them - but the GETBF/PUTBF mask words run a
                // REAL function over it (001522B `ALU,AND A,AM#32 BSEL=700`,
                // 001532B ANDCB, 001535B OR) and the old unconditional
                // result-bus override clobbered the AND with the raw shifter
                // output. INFERRED priority (XRES gates the ext result onto
                // the B bus / result bus; an ALU function wins the result
                // bus), pinned by the GETBF/PUTBF oracle.
            }

            // ----- Address arithmetic (REAL since milestone 3b - guide ch.12).
            // Runs before the memory request: "The address arithmetic activate
            // will cause address latch to be sent to the cache and the memory
            // system when it is required for read or write operations", i.e. a
            // MEMRQ in the same word uses THIS output as its address. The output
            // latches into EA1 and EA2 unless EA1INH/EA2INH inhibit the clock
            // (note the inhibit bits 30/31 overlay the argument area - words
            // carrying a 32-bit LARG cannot use them, and none do). -----
            bool aaActive = w.AaCtl != 0;
            uint aaOut = 0;
            if (aaActive)
            {
                Regs.AddressArithmeticOps++;
                aaOut = AddressArithmetic(in w, address);
                if (w.Ea1Inh == 0)
                {
                    Regs.Ea1 = aaOut;
                }
                if (w.Ea2Inh == 0)
                {
                    Regs.Ea2 = aaOut;
                }
            }

            // ----- AD,* address-destination routing (milestone 5). The AD codes
            // live in the ASEL field but ROUTE rather than read: AD,NPC (662B)
            // captures the same-word address-arithmetic output into the NPC
            // latch; AD,PC (703B) transfers the latch into P. Pinned by the
            // context-load P slot (010423 DP := ctx.P -> 010460 `AD,NPC PASSAA`
            // -> 010461 `AD,PC POPRET`) - the started program fetches from the
            // context P only through this pair. AD,ILC (666B, the instruction
            // look-ahead counter) is a counted no-op - the prefetch model
            // re-syncs from P at every PRF,START/EOP. -----
            if (w.ASelect == AselAdNpc && aaActive)
            {
                Regs.NpcLatch = aaOut;
            }
            else if (w.ASelect == AselAdPc)
            {
                // AD,PC transfers the NPC latch into P. Since milestone 8 the
                // prefetch keeps NPC in step with its consumption pointer (P
                // itself, updated at decode and each PRF,PCONT/FADC step), so
                // the AD,PC words on the CALL path (002344/002435/002446) are
                // effective no-ops here while the context-load pair (010460
                // AD,NPC PASSAA -> 010461 AD,PC) keeps its milestone-5 pin.
                //
                // ── THE MANUAL SUPPORTS THIS READING TOO (checked 2026-09-28, plan item
                // 5.1). The revert below was driven by an oracle failure, which is why the
                // plan called this "the listing overruled by the other emulator" - the most
                // load-bearing wrong-authority instance in the engine. It is not: the
                // ND-500's own Micro Program Guide backs the same conclusion structurally.
                //
                // Chapter 12 "ADDRESS ARITHMETIC" describes a SEPARATE UNIT with its own
                // operands (AA,* / AB,*), its own function control (AA+AB, PASSAA, PASSAB)
                // and its own output, "latched in the EA1 and EA2 registers". The ALU does
                // not appear in that chapter at all. The mnemonic families say the same
                // thing: AA = "ADDRESS A-OPERAND", AB = "ADDRESS B-OPERAND", AD =
                // "DESTINATION IS ...". AA/AB/AD are one unit; ALU,* and D,* are the other.
                //
                // So AD,PC takes the ADDRESS unit's output, and a word can drive BOTH units
                // at once - which is exactly what 002344B does: `D,DP` sends the ALU result
                // to DP while `AD,PC` receives the address side. Reading it as "P := the ALU
                // result" merges two units that the manual keeps apart.
                //
                // What was actually wrong was the READING of the listing, not the listing's
                // authority - and the oracle failure pointed the same way the manual does.
                //
                // ── DISPROVEN 2026-08-20, do not try this again. DETAILS.TXT
                // shows 002344B as
                //   CTRL143=1 ALU,BDIR AD,PC B,AM#31 D,DP NEXT PRF,CLEAR SLOW1
                //   AD,PC [000070 060000 ... => DEST IS PROGRAM COUNTER]
                // with NO address arithmetic enabled (group 5 = 114000 =
                // PRF,CLEAR+SLOW1 only; group 6 = 000000). That reads as "the
                // only value in the word is the ALU's AM#31, so P := AM#31",
                // and the model was implemented: P takes the ALU result on the
                // 8 words whose ALU field is non-zero (002344/002403/002414/
                // 002435/002446/002517/010503/012016), the NPC latch on the 10
                // bare ones.
                //
                // The differential oracle killed it in seconds - 18 failures,
                // the whole CALL/ENT family. The decisive one is
                // Oracle_Entd_NoFrame: `L=00005006!=00005100`. The very next
                // microword 002345B is `ALU,ADIR A,P D,L`, so L := P. The
                // functional CPU requires L = 00005006, the RETURN address;
                // loading AM#31 into P at 002344B makes L the callee 00005100
                // instead. P at 002345B is therefore the return address, and
                // 002344B does NOT deliver the ALU result to P.
                //
                // What AD,* actually is: a destination select for the ADDRESS
                // UNIT, not for the ALU result bus. The ALU value reaches DP
                // through D,DP on a separate path (that is what the prefetch
                // branches on - PRF,START fetches from DP, not P). With no AA
                // field active the address unit passes the NPC latch, which is
                // exactly the behaviour restored here.
                //
                // A RING, not a prefix - the interesting transfer is the LAST
                // one, and a boot does hundreds before it.
                if (_pTrail.Count >= 48)
                {
                    _pTrail.RemoveAt(0);
                }
                _pTrail.Add($"AD,PC at CS {Convert.ToString(address, 8)}B: P 0x{Regs.P:X8} -> 0x{Regs.NpcLatch:X8}");
                Regs.P = Regs.NpcLatch;
                if (address == CtxLoadAdPcWord)
                {
                    // SP (saved P) also follows the CONTEXT-LOAD P write (T2.1,
                    // 2026-09-19). Measured on the SINTRAN lane (CONVERT-DOM): after
                    // a domain fault the swapper is switched back in by 010460/010461
                    // (P := 0x08008255 from its context block), and while the switch
                    // microcode is still loading registers (010273...) the swapper
                    // takes a data WRITE fault. With TRAPINF bit 1 the sorter goes
                    // 011046 -> 011102 -> 011103 `A,SP D,AM#20`, so the restart
                    // address is SP. No macro instruction has been decoded since the
                    // switch, so the decode latch in Prefetch500 still held the
                    // DOMAIN's address 0x08001633 -> the swapper restarted there,
                    // mid-instruction in its own segment -> illegal instruction,
                    // "The Swapper stopped". With this latch it restarts at its own P.
                    // INFERRED: no manual or listing states when the hardware loads
                    // SP; ND-30.013.02 §8.4.1 (TST03) exercises `A,SP` but its
                    // microprogram is not on hand. Guarded by the whole package and
                    // ND500 suites plus the CONVERT-DOM microcode-lane run.
                    // ── 2026-09-28, plan item 1.2: the address match is now CHECKED rather
                    // than trusted. Keying behaviour on "the word happens to live at 010461B"
                    // breaks silently if SINTRAN patches the control store - the latch either
                    // stops firing or fires on a word nobody reasoned about, and either way SP
                    // quietly means something else. The word is snapshotted at construction and
                    // compared here, and the firings are counted, so both failure directions
                    // are visible: a changed word says so, and a run that should have loaded SP
                    // but shows zero firings says that too.
                    if (!_ctxLoadWordChecked)
                    {
                        _ctxLoadWordChecked = true;
                        _ctxLoadWordPatched = Cs.Hi[CtxLoadAdPcWord] != _ctxLoadWordHiAtLoad
                            || Cs.Mid[CtxLoadAdPcWord] != _ctxLoadWordMidAtLoad
                            || Cs.Arg[CtxLoadAdPcWord] != _ctxLoadWordArgAtLoad;
                    }
                    _spLatchLoads++;
                    Regs.Sp = Regs.P;
                }
                Prefetch.AdPcSeen = true;
                if (w.SpareBit != 0 && w.DSelect == DselDp)
                {
                    // The ENTS/ENTM argument-walk redirect idiom (002435/002403:
                    // `SPAREBIT ALU,BDIR AD,PC B,AM#31 D,DP`): the prefetch is
                    // pointed back at the caller's argument list. The engine's
                    // pre-decoded walk list stands in for the re-read (INFERRED
                    // mechanism - see Prefetch500.ArmArgWalk); arming makes the
                    // following PRF,FADC / PRF,PCONT steps consume arguments
                    // (002440 loop + the 002442 last-argument PCONT).
                    Prefetch.ArmArgWalk();
                }
            }
            else if (w.ASelect == AselAdIlc && aaActive)
            {
                // AD,ILC (milestone 6): latch the AA output as the instruction
                // look-ahead address. The I-walker's probe (012272-012275) parks
                // the fault ILADDR here and then issues a MEM,RD1 under MMOD
                // bit 5, which presents THIS address to the IMM (see
                // ExecuteMemoryRequest).
                Regs.IlcLatch = aaOut;
                // ── Milestone 12: the page-op PRESENTATION idiom. The PGU/WIP
                // instruction bodies present their PHYSICAL page/group address
                // through sub 010562: DP := address (010562), MMOD bit 5 set
                // (010565), `AD,ILC PASSAA` (010566, AA = DP1 = the address).
                // An AD,ILC under MMOD bit 5 therefore latches the broadside
                // presentation on BOTH channels (the hardware home is RADDR -
                // the manual addresses the broadside group and the STS PUS/WIP
                // bits off "the real address" - kept as a separate latch so
                // the walkers' RADDR diagnostics stay intact; INFERRED item
                // 76, pinned by the page-op family tests). The address is a
                // BYTE address here; the latch is the 24-bit HALFWORD address
                // of ND-30.013.02 §3.17.8.5. ──
                if ((Regs.Mmod & 0x20) != 0)
                {
                    uint half = (aaOut >> 1) & 0xFFFFFF;
                    Regs.Imm.BroadsideHalfAddr = half;
                    Regs.Dmm.BroadsideHalfAddr = half;
                }
            }

            // ----- Destination write (ORD dominates: the prefetch delivers the
            // macro instruction's register destination) -----
            if (w.OrD != 0)
            {
                if (w.XRes != 0 && !exUnknown && typ == 1 && w.BSelect == BselExtResultLeast)
                {
                    // 2026-09-02, the type-conversion grid's ->D cells: the pair
                    // arrives in TWO collect words, 002772B (BSEL=700, most) then
                    // 002773B (BSEL=704, least), both `ORD TYP,F ... DOUBLE XRES`.
                    // An F-typed ORD that read the external LEAST register writes
                    // the dest's AL half - without this route the second word
                    // overwrote AM#n with the least word.
                    Prefetch.WriteRegisterDLeast(result, address);
                }
                else if (Arithmetic.PairDelivery && w.XRes != 0 && !exUnknown
                    && (Prefetch.DoubleXblShape || typ == 1))
                {
                    // Milestone 19: an XRES DOUBLE delivery reaching ORD under
                    // the D-twin shape writes the 64-bit register pair (D
                    // MULAD's 002137B / the underflow arm 002141B). A1
                    // 2026-09-02: the DoublePair shape too - the D EXP/ALOG
                    // family's single delivery word 006364B `A,AM#21 B,AM#31
                    // ORD ... EX,MUL DOUBLE XRES` writes Dn as a pair - but
                    // ONLY when the delivering word is F-typed. The D->BY
                    // convert's tail 002726B `BSEL=700 ORD TYP,BY ... XRES`
                    // collects a CTI DOUBLE (a pair function) into a BYTE
                    // register, and pair-writing there put the byte into the
                    // float register too (measured 2026-09-02: A2 = 3 where the
                    // functional leaves it 0). Later the same night the ROW
                    // shape was dropped from the gate: the convert grid's ->D
                    // cells (rows typed by their BY/H/W SOURCE) deliver a pair
                    // through an F-typed word too; the word's type is the rule.
                    Prefetch.WriteRegisterDPair(result, Regs.Fpu.ResultLeast, address);
                }
                else if (Prefetch.SwapShape && w.OrMem != 0 && w.MemWr != 0 && w.AaCtl != 0)
                {
                    // SWAP (002016B/002017B): both write words carry ORD as well as
                    // the ORMEM store, and each names ITS operand by EA latch. The
                    // register half is delivered by ExecuteSwapWrite under that
                    // rule; a plain ORD here would write the DESTINATION register
                    // with whichever value the word carries - measured 2026-09-06:
                    // 002017B's ORD put operand 2's OLD value back into R1 after
                    // 002016B had just given R1 the memory value. Skip it.
                }
                else if (Prefetch.SwapShape && (address == 0x404 || address == 0x40B))
                {
                    // ── BI SWAP's REGISTER ARMS (2026-09-21). 002003B's DATOP test sends
                    // a MEMORY operand 2 to 002005B/002006B and a REGISTER one to 002004B
                    // (0x404); 002012B does the same for operand 1, picking 002013B (0x40B).
                    // Both deliver the BIT VALUE with ORD, and each belongs to a NAMED
                    // operand - 002004B to operand 2, 002013B to operand 1 - the same rule
                    // the memory pair follows. The plain ORD write below resolves "the"
                    // destination instead, which for a SWAP is ill-defined: it wrote
                    // operand 2 twice and never touched operand 1, leaving both registers
                    // at their seed values (the sweep's `BI SWAP r1, r2` off-by-1).
                    // ExecuteSwapWrite already implements the word-names-its-operand rule
                    // and writes a register target directly, so route them there. ──
                    Prefetch.ExecuteSwapWrite(result, typ, address, 0);
                }
                else
                {
                    Prefetch.WriteRegisterD(result, address, typ);
                }
            }
            else if (w.DSelect != 0)
            {
                WriteD(w.DSelect, result, address);
            }

            // ----- Memory request (REAL since milestone 3b). Executes BEFORE the
            // PRF block: the operand address belongs to the CURRENT instruction,
            // and a same-word PRF,EOP re-decodes the prefetch for the NEXT one
            // (the store entry 000011B carries both). Reads latch Regs.MemData
            // for a later word's A,DATA (the issue-then-consume idiom the W,PMEM
            // wait covers; all waits complete instantly here). -----
            if (w.MemRq != 0)
            {
                Mem.Request(in w, result, typ, condDelayed, aaActive, aaOut, address);
            }

            // ----- MV,DTODP (MVBUS code 2, "ADDR SAVE FR MEM TO DP1-DP2" -
            // milestone 8): the memory data just read moves into DP1 with the
            // usual DP1 -> DP2 push. Pinned by the ENTS frame build: 002417B
            // reads the old B.SP cell (mem[B+8]) and DTODPs it - the new frame
            // base MUST land in DP1 for the 002366B PREVB write (PASSAA at DP1)
            // to hit newB+0. The other MVBUS codes (DTOXBL/DTOXBM float-bus
            // moves, DINTOD) stay counted no-ops in MoveBusOps. -----
            if (w.MvBus == 2)
            {
                Regs.Dp2 = Regs.Dp;
                Regs.Dp = Regs.MemData;
            }

            // ----- Main-status save (REAL since milestone 3a). ST,SAVA moves the
            // ALU micro flags into the S1 data-status bits Z=5/C=6/S=7/O=9
            // (ND-05.009.4 §6.5.1) and clears the rest of the data-status group
            // ("all data status bits not mentioned are reset").
            //
            // ── THE GROUP CLEAR IS NO LONGER INFERRED (2026-09-28, plan item 6.4). It used
            // to say "INFERRED that the SAVA hardware does the group clear; flag if
            // contradicted". Settled by elimination, from a census of ALL 369 words that
            // write D,S1 in CONT-STORE-10611 - not a sample:
            //     ALU,OR 140   ALU,ANDCB 134   ALU,AND 37   ALU,ADIR 12   ANDCA 2   BDIR 1
            // and the B operand is a one-hot BM#n in every OR/ANDCB case. So every microcode
            // touch of S1 is a SINGLE-BIT set or clear (plus twelve whole-value ADIR restores
            // on the context path). NOTHING ands S1 against a composite data-status mask.
            // The macro-level rule is documented and must hold, and the microcode demonstrably
            // does not implement it - so the SAVA strobe does. Same argument shape as the
            // UNLOCK finding in 3D.2, reaching the opposite, affirmative conclusion.
            // The STCTL bits OVERLAY the composite selection (Appendix A rows
            // 704-707): STCTL=0 -> ST,SAVA, 1 -> ST,SAVAC "SAVE COMPARE STATUS",
            // 2 -> ST,SAVF (float), 3 -> ST,SAVB (BCD). The 3c oracle pinned
            // SAVAC: the COMP/TEST entries 000023B/000034B/001130B (printed
            // "K,ONE ... ST,SAVA" by the disassembler - the K,ONE token IS the
            // SAVAC overlay, not a K write) save the TRUE-COMPARISON sign
            // S := MSgn XOR MOvfl (signed order stays right across overflow -
            // same rule the ND5000 B30 ST,SAVC adjudication fixed 2026-07-27),
            // C := MCry (the no-borrow carry), Z := MZro, and O + the rest of
            // the data-status group reset (COMP's manual row lists Z, S, C
            // only). Matches the functional Comp (S = signBit ^ overflow). -----
            if (w.StSava != 0)
            {
                Regs.StatusSaves++;
                switch (w.StCtl)
                {
                    case 0:                     // ST,SAVA - raw ALU status
                    {
                        uint s1 = Regs.S1 & ~Registers.S1DataStatusMask;
                        if (State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (State.MCry)
                        {
                            s1 |= Registers.S1Carry;
                        }
                        if (State.MSgn)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        if (State.MOvfl)
                        {
                            s1 |= Registers.S1Overflow;
                        }
                        Regs.S1 = s1;
                        break;
                    }
                    case 1:                     // ST,SAVAC - compare status
                    {
                        uint s1 = Regs.S1 & ~Registers.S1DataStatusMask;
                        if (State.MZro)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (State.MCry)
                        {
                            s1 |= Registers.S1Carry;
                        }
                        if (State.MSgn ^ State.MOvfl)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        Regs.S1 = s1;           // O stays reset (not mentioned)
                        break;
                    }
                    case 2:                     // ST,SAVF - floating status (milestone 7)
                    {
                        // "SAVE FLOATING STATUS" (Appendix A row 707; the
                        // disassembler prints the overlay as "K,ZRO + ST,SAVA").
                        // Shape per the ND-5000 STATUS-6 handler precedent
                        // (survey §1.1): Z = float result zero, S = negative,
                        // C := 0 ALWAYS, O = float overflow. The sticky FU/FO
                        // trap-condition homes (S1 bits 13/14, same as the
                        // functional Registers) are written from the unit's
                        // under/overflow latches - INFERRED (the classic SAVF
                        // manual row was not read off a listing; the oracle
                        // pins Z/C/S/O against the functional CpuND500).
                        uint s1 = Regs.S1 & ~Registers.S1DataStatusMask;
                        if (Regs.Fpu.FZ)
                        {
                            s1 |= Registers.S1Zero;
                        }
                        if (Regs.Fpu.FS)
                        {
                            s1 |= Registers.S1Sign;
                        }
                        if (Regs.Fpu.FO)
                        {
                            s1 |= Registers.S1Overflow | (1u << 14);    // O + sticky FO
                        }
                        if (Regs.Fpu.FU)
                        {
                            s1 |= 1u << 13;                             // sticky FU
                        }
                        Regs.S1 = s1;           // C := 0 always
                        break;
                    }
                    default:                    // ST,SAVB - BCD status
                        throw new NotImplementedException(
                            $"ST,SAVB (BCD status save) at CS {Convert.ToString(address, 8)}B: the BCD unit's status is not modeled yet");
                }
            }
            else if (w.StCtl != 0)
            {
                // K lives in S1 bit 8 (milestone 7, PINNED - see Registers.S1K):
                // the STCTL latch write and the microcode's own ALU BM#10 -> S1
                // writes (000334/000335 etc.) are two ports onto the SAME bit,
                // and the context save/restore tables round-trip it via the S1
                // slot for free.
                switch (w.StCtl)
                {
                    case 1:                     // K,ONE (SETK entry 000454)
                        Regs.S1 |= Registers.S1K;
                        break;
                    case 2:                     // K,ZRO (CLRK entry 000455)
                        Regs.S1 &= ~Registers.S1K;
                        break;
                    default:                    // K,1IFZ - K := micro zero
                        // ── Milestone 11: K,1IFZ tests the PREVIOUS word's Z -
                        // the same one-word-delayed stage as plain C,SEQ (guide
                        // §9.2). Pinned by the SMOVE dest-full exit: 005123B
                        // `C,SEQ JMP F,NEXT K,1IFZ 5226` carries no ALU spec of
                        // its own, and K must become 1 exactly when the PREVIOUS
                        // word 005122B's `AM#31 - X#1` was zero (destination
                        // full -> K=1, ND-05.009.4 §14.2 terminating conditions;
                        // the golden dest-full vectors carry st bit 8). With
                        // same-word flags the bare word's default ALU (fn 0 =
                        // A-1) garbles Z. INFERRED timing - if a path ever needs
                        // same-word Z (the BCD block 001022B+ pairs K,1IFZ WITH
                        // a real AND extract), re-adjudicate. ──
                        if (preAluMZro)
                        {
                            Regs.S1 |= Registers.S1K;
                        }
                        else
                        {
                            Regs.S1 &= ~Registers.S1K;
                        }
                        break;
                }
            }

            // ----- Counters (LCDECR is real; IADJ counted only) -----
            if (w.LcDecr != 0)
            {
                Regs.Lc = unchecked(Regs.Lc - 1);
            }
            if (w.IAdj != 0)
            {
                Regs.IndexAdjusts++;
            }

            // ----- Condition save + select -----
            if (w.CSave != 0)
            {
                State.SavC2 = State.SavC1;
                State.SavC1 = condCurrent;
            }
            if (w.Set != 0)
            {
                State.CondSelected = w.Cond;
            }

            // ----- WAIT field. W,IO is REAL since milestone 2: it strobes the
            // pending 5015 TAG-OUT transaction (the D,TAG / W,IO / IODIN-IODOUT
            // idiom of the interface library 007540-007564 - one strobe word,
            // 007564 "POPRET W,IO", serves every access). All other waits still
            // complete instantly (nothing else asynchronous exists yet). -----
            if (w.Wait != 0)
            {
                Regs.WaitOps++;
                if (w.Wait == WaitIo)
                {
                    StrobeIo(address);
                }
            }
            // ----- PRF prefetch command (REAL since milestone 3a for the codes
            // the executed paths use). It runs BEFORE the
            // sequencer so a same-word `JMPMAP PRF,EOP` dispatches the NEXT
            // instruction's map entry. -----
            if (w.Prf != 0)
            {
                Regs.PrefetchOps++;
                switch (w.Prf)
                {
                    case PrfEop:
                        Prefetch.Memory = Memory;
                        // Milestone 14: the word's SPAREBIT (bit 142) selects
                        // the advance-past-fresh-decode EOP flavor (the
                        // 002325B/002666B out-of-line exit terminators vs the
                        // in-place 002221B) - INFERRED item 83, see
                        // Prefetch500.EndOfOperation.
                        Prefetch.EndOfOperation(address, w.SpareBit != 0);
                        break;
                    case PrfCeopT:
                    case PrfCeopF:
                        // The selection may be in this word (000270B), but the result tested is that of
                        // the word before, as for C,ALU and CSAVE (guide 9.3, 9.5). 002237B and 002240B
                        // only make a one or a zero for the CEOPT in 002234B, whose own result is
                        // -1; 002331B does the same for 002332B, where the step of the loop passes.
                        Prefetch.ConditionalEndOfOperation(condCurrent, w.Prf == PrfCeopT, address);
                        break;
                    case PrfStart:
                        Prefetch.Memory = Memory;
                        Prefetch.Start(address);
                        break;
                    case PrfClear:
                        Prefetch.Clear();
                        break;
                    case PrfPcont:
                        // PCONT = "next step in prefetch" - REAL since milestone 8:
                        // advances P past one more consumed operand (CALL's
                        // return-address capture depends on it), or fetches the
                        // next CALL argument while the walk is armed (the ENTS
                        // last-argument idiom 002442B). Clamped no-op when the
                        // operand list is exhausted (the dispatch word 011401 and
                        // the D-type second-half fetches).
                        Prefetch.Memory = Memory;
                        // Milestone 9: a PCONT word that itself selects
                        // COND,DATOP is an argument FETCH (the ENTS/MON
                        // last-argument idiom 002442B/010522B) - the re-parse
                        // mode consumes a walk argument only then (see
                        // Prefetch500.PcontStep).
                        Prefetch.PcontStep(address,
                            w.Set != 0 && w.Cond == Conditions.CondDatop);
                        break;
                    case PrfFadc:
                        // FADC = "fetch address code" (milestone 8): one CALL
                        // argument operand from the pending walk (the ENTS
                        // argument loop 002440B; EA -> EA2, DATOP flag).
                        Prefetch.Memory = Memory;
                        Prefetch.FetchArgOperand(address);
                        break;
                    case PrfWfin:
                        // WFIN = "wait for previous prefetch finished" - the
                        // synchronous model has nothing outstanding; counted.
                        break;
                    case PrfIsamp:
                        // ISAMP = interrupt sample (nothing delivers macro
                        // interrupts yet). Counted no-op.
                        break;
                    default:
                        // FOPC/FARG/FOPR/ACONT - operand-pipeline steps no
                        // executed path has needed yet.
                        throw new NotImplementedException(
                            $"PRF command {Convert.ToString(w.Prf, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet");
                }
            }
            if (w.MvBus != 0)
            {
                Regs.MoveBusOps++;
            }

            // ══════════════════════════════════════════════════════════════════
            // WALKER BRANCH TRAIL (diagnostic, 2026-08-22).
            //
            // The data TSB walker's arm selection cannot be reconciled with the
            // listing by reading alone - two static predictions came out BACKWARDS
            // against the measured execution counts:
            //
            //   012147B `AL#33 AND BM#6`  (DMSTS bit 6 TSEF, measured SET)
            //   012150B `C,SEQ JMP F,NEXT 12402` -> predicted the jump; 12402B = 0
            //
            //   012152B `AL#33 AND BM#15` (DMSTS bit 13 FAS2A, measured SET)
            //   012153B `C,SEQ NEXT F,JMP 12164` -> predicted no jump; taken 43528x
            //
            // (BM#n is OCTAL-indexed onto bit n decimal - BM#15 = bit 13,
            // BM#17 = bit 15 - confirmed by Registers.cs "BM#10 (octal = bit 8
            // decimal)". So the constants are not the discrepancy.)
            //
            // When reading predicts the opposite of what ran, the model of the
            // condition/branch encoding is what is wrong - so MEASURE the encoding
            // instead of arguing about it. This records, for each decision word of
            // the walk, both ALU operands, the resolved condition, both candidate
            // successors and the one actually taken. That pins polarity, operand
            // source and condition selection together, in one boot.
            //
            // Why it mattered: 012165B is the branch to 012170B, the SEQUENTIAL-TSB
            // write. Before the MISTAT bit-15 model (commit 647ed65fd) it NEVER
            // fired, so two logical addresses that collide in the hashed section
            // evicted each other forever - the entire `ND-500(0) timeout`. With
            // that model it now fires on a collision and the refill goes to the
            // sequential section; this trail stays as the instrument that pinned
            // the branch polarity. A RING, so the window is the LAST walks.
            if (_walkTrail != null
                && (address == 0x1466 || address == 0x1467 || address == 0x1468     // 012146/47/50
                    || address == 0x146A || address == 0x146B                        // 012152/53
                    || address == 0x1474 || address == 0x1475))                      // 012164/65
            {
                _walkTrail[(int)(_walkTrailNext % WalkTrailSize)] =
                    $"CS {Convert.ToString(address, 8)}B a=0x{a:X8} b=0x{b:X8} "
                    + $"cond={seqCondition} sel={State.CondSelected} set={w.Set} cnd={w.Cond} "
                    + $"seqT={w.SeqTrue} seqF={w.SeqFalse} csa={Convert.ToString(w.CsaAddress, 8)}B "
                    + $"DMSTS=0x{Regs.Dmm.Sts:X4} DPROCC=0x{Regs.Dmm.Procc:X2}";
                _walkTrailNext++;
            }

            // ----- Sequencer (CAR feeds JMPREL - the MICFU dispatch; the
            // prefetch's map output feeds JMPMAP - the macro dispatch) -----
            int seqCode = w.CSeq != 0 && !seqCondition ? w.SeqFalse : w.SeqTrue;
            bool jmpmapFamily = (seqCode & 0xF9) == (Sequencer.CodeJmpMap & 0xF9);

            // ── THE MACRO-INSTRUCTION TRACE (ND500UC_ITRACE_WINDOW). Its OWN `if`, ahead of the
            // branch below, so a boundary is recorded whichever way the dispatch goes - a trace
            // folded into one branch would silently omit exactly the cases that branch excludes.
            if (_iTrace != null && jmpmapFamily && w.Prf == PrfEop)
            {
                RecordITrace();
            }

            if (jmpmapFamily && Prefetch.DecodeFaulted)
            {
                // Milestone 9: JMPMAP with a FAULTED decode STALLS - the real
                // hardware has no map output to dispatch on; MPC stays put and
                // the deferred S2-bit-8 force (see the gate above) takes over
                // at the next tick. Without the stall the aborted decode's
                // illegal-entry placeholder would dispatch and raise a
                // spurious S2 bit 1.
                State.JmpmapStalled = true;
            }
            else if (jmpmapFamily && w.Prf == PrfEop && Regs.TrapOnOff != 0 && (Regs.S2 & (1u << 5)) != 0)
            {
                // ── AN ACTIVATE FROM THE ND-100 INTERRUPTS A RUNNING PROGRAM AT
                // THE INSTRUCTION BOUNDARY (2026-09-06). S2 bit 5 is not in the
                // forcing mask because the IDLE loop (011014B-011021B) and the
                // message path's re-polls (011415B/011475B) READ it - forcing it
                // there broke 58 tests. But a program that computes for millions
                // of ticks with no stop never reaches those polls: CAT-CAT5 ran
                // on while SINTRAN's liveness poll (MICFU 1) went unanswered, and
                // SINTRAN declared an ND-500 timeout. On the hardware the
                // activate is a trap-status bit and is taken when the next
                // instruction dispatches. So: at a `JMPMAP PRF,EOP` - the
                // completed instruction has advanced P - enter the sorter
                // (000627B) instead of dispatching; 011065B recognises bit 5 and
                // the activate is serviced, then the program resumes at P.
                // INFERRED placement; judged by the suite, the sweep and the boots.
                LoadLogEvent($"ACTIVATE-AT-BOUNDARY P=0x{Regs.P:X8} CS={Convert.ToString(address, 8)}B S2=0x{Regs.S2:X}");
                State.Mpc = TrapForcedEntry;
                State.JmpmapStalled = false;
            }
            else
            {
                int mapAddress = Prefetch.HasInstruction ? Prefetch.MapEntry : -1;
                State.Mpc = Sequencer.Step(ref State, seqCode, w.CsaAddress, Regs.Car, mapAddress);
                if (jmpmapFamily)
                {
                    // A JMPMAP/JSRMAP dispatch: the current instruction is now
                    // executing - a later PRF,EOP advances past it (milestone 8:
                    // clears the fresh-start state the RET/CALL tails rely on).
                    Prefetch.MarkDispatched();
                }
            }

            // The other half of the P-becomes-the-anchor probe. Filtered on the
            // failure precondition itself, so it is rare by construction: P must
            // CHANGE, and the new value must equal the live re-parse anchor.
            if (Regs.P != _pBeforeWord && Regs.P == Prefetch.ReparseAnchorForDiag
                && _pAnchorTrail.Count < 64)
            {
                _pAnchorTrail.Add(
                    $"P:=ANCHOR at CS {Convert.ToString(address, 8)}B: 0x{_pBeforeWord:X8} -> 0x{Regs.P:X8} "
                    + $"[{Prefetch.ReparseDiag}] tick={TickCount}");
            }

            // ── D6 P-RESUME FIX (2026-09-02): close the AM#37 ordering race that
            // pins P on the CALL's own argument bytes. Once a re-parsed CALL's
            // target ENTER has PUSHED its frame, B has advanced past the value
            // captured when the anchor was armed - the call transfer is OVER. The
            // microcode's own "call over" writes (010542B/002450B, AM#37 := -1) do
            // not land until AFTER the callee's first fetch, so a callee-page
            // instruction-side TSB miss meanwhile finds AM#37 == 0 and runs 012337B
            // (`P := AM#36` -> the 10460B/10461B restart) which pins P on the anchor
            // (measured: instr=DD75, P 0xDD75 -> 0xD352, tick 3536411, BEFORE 010542B
            // at 3536536). Establishing AM#37 := -1 at the frame-push boundary routes
            // that walk to 011370B (keep P at the faulting instruction) instead.
            //
            // Gated on the FRAME PUSH (B != arm-time B), so the legitimate
            // target-page-unmapped restart - whose ENTER faults BEFORE pushing a
            // frame, B unchanged - is untouched and still restarts at the anchor.
            // ── THIS IS AN ISLAND, AND IT IS NOW VISIBLE (2026-09-28, plan item 1.1).
            // It writes a machine register outside any microword, making it a NINTH
            // writer to a register whose whole semantics is "which writer ran last".
            // It is NOT deleted, because it fixes a measured failure and deleting it
            // would restore that failure - the real cause is a timing difference
            // between this engine and the hardware that nobody has traced yet. What is
            // fixed here is the part that was actively misleading: it now records
            // itself in the AM#37 instrument, so the diagnostic can no longer blame a
            // microword for a value this line wrote, and it counts its firings so its
            // reachability is a number rather than an assumption.
            if (Prefetch.ReparsePending && Prefetch.IsEnterInstruction && Regs.Am[31] == 0
                && Regs.B != Prefetch.ReparseCallB)
            {
                Regs.Am[31] = 0xFFFFFFFF;   // AM#37 := -1 ("the call transfer is over")
                Am37LastWriterCs = Am37EngineWriterCs;
                Am37LastWriterValue = 0xFFFFFFFF;
                Am37LastWriterTick = TickCount;
                Am37LastWriterP = Regs.P;
                _am37EngineWrites++;
            }
        }

        /// <summary>
        /// Computes the address arithmetic output for a word (guide ch.12).
        /// AACTL codes (bits 51-49): AA+AB = 6, PASSAA = 4, PASSAB = 7 (Appendix A
        /// rows 175/677/678). AA sources (bits 44-43): DP1 = 0, EA1 = 1, DP2 = 2,
        /// EA2 = 3. AB sources (bits 48-45): DPARG = 10B (the sign-extended short
        /// argument; also pushes DP1 -&gt; DP2 with the argument into DP1 - guide
        /// ch.12), B = 12B, R = 14B, PC = 16B; the index-register sources (IX,
        /// 1/8IX, 2IX, 4IX, 8IX, ORAB - codes 0-6B) need the OR-selected index
        /// register and throw until a path pins them.
        /// </summary>
        private uint AddressArithmetic(ref readonly Microword w, int address)
        {
            uint aaA = w.AaSel switch
            {
                0 => Regs.Dp,       // AA,DP1
                1 => Regs.Ea1,      // AA,EA1
                2 => Regs.Dp2,      // AA,DP2
                _ => Regs.Ea2,      // AA,EA2
            };

            // PASSAA never looks at the B side - do not evaluate (and do not
            // side-effect the DP stack) for it.
            if (w.AaCtl == 4)
            {
                return aaA;
            }

            uint aaB;
            switch (w.AbSel)
            {
                case 0x8:           // AB,DPARG - sign-extended short argument
                    aaB = (uint)(int)(short)w.Sarg;
                    // DPARG pushes the DP stack with the argument (guide ch.12:
                    // "The command AB,DPARG will also cause DP1 -> DP2 with new
                    // contents in DP1").
                    Regs.Dp2 = Regs.Dp;
                    Regs.Dp = aaB;
                    break;
                case 0xA:           // AB,B
                    aaB = Regs.B;
                    break;
                case 0xC:           // AB,R
                    aaB = Regs.R;
                    break;
                case 0xE:           // AB,PC
                    aaB = Regs.P;
                    break;
                case 0x0:           // AB,IX     - index register, unscaled
                case 0x1:           // AB,1/8IX  - index register / 8 (bit strings)
                case 0x2:           // AB,2IX    - x2
                case 0x4:           // AB,4IX    - x4
                case 0x6:           // AB,8IX    - x8
                {
                    // ── Milestone 10: the scaled INDEX-REGISTER AB sources
                    // (Appendix A rows 180-186; codes decoded from the value
                    // table: IX=0, 1/8IX=1, 2IX=2, 4IX=4, 8IX=6). The index
                    // register select rides the B-operand select's low bits
                    // (def json BSUB note: "bits 117-116 are ALSO the IX0-IX3
                    // index register select") - the SMOVE body pairs each
                    // AB,IX word with the matching B,X#n read (003405B
                    // `B,X#0 ... AA+AB AB,1/8IX`). INFERRED select home,
                    // pinned by the SMOVE execution. ──
                    uint ix = Regs.X[w.BSelect & 3];
                    aaB = w.AbSel switch
                    {
                        // SIGNED: ND-05.020.01 §9.11 "When p = 1/8, the three MSBs
                        // shall be loaded with BIT 31 of the selected X-register".
                        // A logical shift turned index -8 into +0x1FFFFFFF and
                        // carried the address four segments out: CONVERT-DOM's
                        // `bi test $0x800A0C0+` at 0x080069ED read segment 5
                        // (protect violation, 1 64755B). The functional CPU had the
                        // same bug (fixed in b26a1be3e, CONVERT-DOM-A03-CARVE doc).
                        0x1 => (uint)((int)ix >> 3),
                        0x2 => ix << 1,
                        0x4 => ix << 2,
                        0x6 => ix << 3,
                        _ => ix,
                    };
                    break;
                }
                case 0x3:           // AB,ORAB - index scaled by the OR'ed data type
                {
                    uint ix = Regs.X[w.BSelect & 3];
                    aaB = ix * (uint)Prefetch500.ElementSize(
                        Prefetch.HasInstruction ? Prefetch.OrTyp : 0);
                    break;
                }
                default:
                    // AB,IX / 1-8-scaled IX / ORAB: the index register select comes
                    // from the OR-logic - not modeled yet. EXCEPTION (milestone 6):
                    // under MMOD bit 5 the word is the I-walker's presentation
                    // probe (012275: PASSAB with a bare ABSEL) - its AB value is
                    // never consumed (the presented address is the AD,ILC latch,
                    // see ExecuteMemoryRequest), so deliver 0 instead of throwing.
                    if ((Regs.Mmod & 0x20) != 0)
                    {
                        aaB = 0;
                        break;
                    }
                    throw new NotImplementedException(
                        $"Address-arithmetic AB source {Convert.ToString(w.AbSel, 8)}B at CS {Convert.ToString(address, 8)}B: index-register AB sources are not modeled yet");
            }

            return w.AaCtl switch
            {
                6 => unchecked(aaA + aaB),      // AA+AB
                7 => aaB,                       // PASSAB
                _ => throw new NotImplementedException(
                    $"AACTL code {Convert.ToString(w.AaCtl, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet"),
            };
        }

        /// <summary>
        /// Executes the pending TAG-OUT transaction (a word with <c>W,IO</c>): moves
        /// the TAG-selected 16-bit half of IODOUT out, or latches the returned 16
        /// bits into the TAG-selected half of IODIN (the other half is PRESERVED -
        /// that is what assembles the two-strobe 32-bit reads of sub 007543/007552
        /// and keeps a stale MOST half across single-word reads, which the microcode
        /// masks off with TYP,HW where it matters, e.g. the MICFU extract 007632).
        /// </summary>
        private void StrobeIo(int address)
        {
            if (IoSink == null)
            {
                throw new NotImplementedException(
                    $"W,IO strobe at CS {Convert.ToString(address, 8)}B: no ITagOutSink attached (TAG={Convert.ToString(Regs.Tag, 8)}B)");
            }

            int tag = (int)Regs.Tag;
            bool most = (tag & 0x80) != 0;      // bit 7 = MOST half of the 32-bit IODIN/IODOUT
            ushort dataOut = most ? (ushort)(Regs.IodOut >> 16) : (ushort)Regs.IodOut;

            if (IoSink.TagStrobe(tag, dataOut, out ushort dataIn))
            {
                if (most)
                {
                    Regs.IodIn = (Regs.IodIn & 0x0000FFFFu) | ((uint)dataIn << 16);
                }
                else
                {
                    Regs.IodIn = (Regs.IodIn & 0xFFFF0000u) | dataIn;
                }
            }
        }

        /// <summary>
        /// Reads the A operand for a word.
        /// </summary>
        private uint ReadA(ref readonly Microword w, int address)
        {
            int sel = w.ASelect;

            // SHCFR (bit 131) rides ON TOP of a register-file select
            // (milestone 13 - see the constant remarks): strip it so the
            // underlying AM#n/AL#n read goes through. Bare SHCFR (raw ASEL
            // 100B) then reads AM#0 - harmless, the words carrying it
            // (001531B/001534B) consume no A operand.
            if (sel >= AselShcfrLow && sel <= AselShcfrHigh)
            {
                sel -= AselShcfrLow;
            }

            // Register file: AM block 0-37B, AL block 40B-77B.
            if (sel < AselAlBase)
            {
                return Regs.Am[sel];
            }
            if (sel < 0x40)
            {
                return Regs.Al[sel - AselAlBase];
            }
            // Bit masks: hardware one-hot constants on the A bus (Appendix A "BIT
            // MASK BIT n").
            if (sel >= AselBmBase && sel < AselBmBase + 32)
            {
                return 1u << (sel - AselBmBase);
            }
            // Index registers.
            if (sel >= AselXBase && sel < AselXBase + 4)
            {
                return Regs.X[sel - AselXBase];
            }

            switch (sel)
            {
                case AselXdSarg:
                    // Short argument, sign-extended to 32 bits. INFERRED but pinned by
                    // the init path: 000640B writes AD#37 := SARG 177777B and the
                    // guide-documented constant there is INTEGER -1, which requires
                    // 0xFFFFFFFF in both halves.
                    return (uint)(int)(short)w.Sarg;
                case AselXdLarg:
                    return w.Larg;
                case AselXdShc:
                    return Regs.Shc;        // A,XD,SHC 723B (milestone 13; unused by the image)
                case AselXdS1:
                    return Regs.S1;
                case AselXdS2:
                    return Regs.S2;
                case AselXdTe:
                    return Regs.Te;
                case AselXdIodIn:
                    return Regs.IodIn;
                case AselL:
                    return Regs.L;
                case AselP:
                    return Regs.P;
                case AselB:
                    return Regs.B;
                case AselR:
                    return Regs.R;
                case AselSp:
                    return Regs.Sp;

                // ----- Milestone 5: the 3START / trap-stop path sources -----
                case AselBmr:
                    // "DECODED BMR BIT": the one-hot expansion of the loaded bit
                    // number (low 5 bits select - see Registers.Bmr).
                    return 1u << (int)(Regs.Bmr & 31);
                case AselXdBmr:
                    // The RAW bit NUMBER, not the one-hot - the counterpart of
                    // D,BMR (1524B), which also takes the number. BI SWAP saves and
                    // restores BMR across the presentation of its second operand
                    // with exactly this pair: 001776B `ALU,ADIR A,XD,BMR D,AM#30`
                    // stashes operand 1's bit number, 002011B `B,AM#30 D,BMR` puts
                    // it back before the write-back at 002014B. Reading the one-hot
                    // here would restore a MASK into a register that holds a NUMBER.
                    return Regs.Bmr;
                case AselXdLl:
                    return Regs.Ll;
                case AselXdHl:
                    return Regs.Hl;
                case AselXdMmod:
                    return Regs.Mmod;
                case AselXdTrapInf:
                    return Regs.TrapInf;
                case AselXdPstat:
                    // A,XD,PSTAT 725B "PREFETCH STATUS" (milestone 9).
                    //
                    // CORRECTED 2026-09-28 (plan item 6.2). This said "a plain latch reading 0
                    // ... INFERRED default", and called 010506B's test of bit 1 "a privilege/mode
                    // arm" whose other polarity was uncarved. Both halves were wrong, and the
                    // second contradicted this project's own code:
                    //
                    //  * PSTAT IS FULLY DOCUMENTED - NEC-01 3.17.1 gives the whole 32-bit
                    //    read-only layout: 0-10 EP, 11-14 PCD, 15-16 VLB, 17-19 OPTYP, 20 REGOP,
                    //    21 CONOP, 22 DESC, 23 WR, 24 unused, 25 PFIRST, 26-27 DX, 28-29 SXSEL.
                    //    Nothing about it needed carving.
                    //  * BIT 1 IS NOT A MODE FLAG. It falls inside EP, the COMPLEMENTED operation
                    //    code, so 010506B dispatches on the opcode. The "other polarity" feeding
                    //    the special-MON arms at 010657B+ is simply the arm taken by opcodes whose
                    //    complemented bit 1 differs - not an unexplored privilege state.
                    //  * IT NO LONGER READS 0. Prefetch500 has written EP (bits 0-10) since
                    //    2026-09-22, for D SFILL's `3 AND NOT PSTAT` arm pick. This comment was
                    //    stale by six days and still described the pre-EP latch.
                    //
                    // Still counted as fabricated: EP is modelled, but PCD, VLB, OPTYP, REGOP,
                    // CONOP, DESC, WR, PFIRST, DX and SXSEL all stay zero, so a reader of any of
                    // those gets an invented value. The counter says which reads rest on that.
                    NoteFabricatedRead(FabPstat, address);
                    return Regs.Pstat;
                case AselXdDlAddr:
                    // DLADDR (652B): the DMM fault logical address - REAL since
                    // milestone 6 (the sorter saves it at 011027, the walker
                    // reloads it at 012074/012110).
                    return Regs.Dmm.LAddr;
                case AselXdIlAddr:
                    return Regs.Imm.LAddr;      // ILADDR (632B) - the IMM twin (011216/012212/012250)
                case AselXdIrAddr:
                    return Regs.Imm.RAddr;      // IRADDR (634B): last real (halfword) address
                case AselXdDrAddr:
                    return Regs.Dmm.RAddr;      // DRADDR (654B)
                case AselXdLc:
                    return Regs.Lc;
                case AselXdDisp:
                    // A,XD,DISP ("DISPLACEMENT REG", milestone 8): the prefetch's
                    // inline 4-byte address part - CALL's subroutine address
                    // (entry 000317B `A,XD,DISP D,AM#31`).
                    return Prefetch.ReadInlineAddress(address);
                case AselAdNpc:
                    // AD,* are address-DESTINATION routes (handled in Tick); the A bus
                    // reads 0 here.
                    //
                    // ── MEASURED 2026-09-28, and it corrects this comment. The old text
                    // said "no word on the carved paths consumes their ALU result". The
                    // instrument below says otherwise: on a real translated 3START,
                    // 010460B reads AD,NPC and 010461B reads AD,PC, twice each
                    // (Fas2AndStsDetailMilestoneTests prints the report). That pair is
                    // the ONLY writer of P in all 8192 words, so these are not obscure
                    // words - they are the process-start path.
                    //
                    // What is NOT established is whether the ALU result formed from this
                    // 0 is consumed. It probably is not: implementing AD,PC as "P takes
                    // the ALU result" was tried and REVERTED (18 of 268 oracle failures,
                    // Oracle_Entd_NoFrame gave L=00005006 != 00005100), and the finding
                    // then was that AD,* selects a destination for the ADDRESS unit while
                    // the ALU value reaches DP separately. So a 0 on the A bus is
                    // plausibly harmless. "Plausibly harmless" is the claim, not "nothing
                    // reads it" - that one is now disproved, and the difference is the
                    // whole reason this instrument exists.
                    NoteFabricatedRead(FabAdNpc, address);
                    return 0;
                case AselAdPc:
                    NoteFabricatedRead(FabAdPc, address);
                    return 0;
                case AselAdIlc:
                    NoteFabricatedRead(FabAdIlc, address);
                    return 0;
                case AselXdIndxcBase + 0:
                case AselXdIndxcBase + 1:
                case AselXdIndxcBase + 2:
                case AselXdIndxcBase + 3:
                    // Index counters INDXC#0-3: the prefetch's speculative index
                    // adjusts (IADJ is counted only, never applied), so the trap
                    // rollback at 012057-012066 (X#n -= INDXC#n) must subtract 0.
                    Regs.ExternalSourceReads++;
                    NoteFabricatedRead(FabIndxc0 + (sel - AselXdIndxcBase), address);
                    return 0;

                // External CACHE status sources: the cache is a no-op, so its
                // status registers read as 0 = idle. That is exactly what lets
                // the init path's "cache clear active" (DSTS1/ISTS1 bit 15) polls
                // fall through without spinning. ISTS2/DSTS2 join in milestone 6
                // (the 44B/51B hardware-fault collector reads them - parity
                // status, all clean). MISTAT (micro status) reads 0 = idle
                // (INFERRED item 38 - only the collision arm 012164 tests it).
                // Milestone B3: STS1/STS2 became REAL registers on the channel
                // (still 0 in every scenario - there is no cache/parity model -
                // but now INJECTABLE, so the 44B/51B collector's composition is
                // provable instead of trivially zero). DSTS1 bit 15 "cache clear
                // is active" stays 0, which is what lets the init polls
                // (010325B/010326B, 005376B/005400B) fall through.
                case AselXdIsts1:
                    Regs.ExternalSourceReads++;
                    return Regs.Imm.Sts1;
                case AselXdDsts1:
                    Regs.ExternalSourceReads++;
                    return Regs.Dmm.Sts1;
                case AselXdIsts2:
                    Regs.ExternalSourceReads++;
                    return Regs.Imm.Sts2;
                case AselXdDsts2:
                    Regs.ExternalSourceReads++;
                    return Regs.Dmm.Sts2;
                case AselXdIzpa:
                    Regs.ExternalSourceReads++;
                    NoteFabricatedRead(FabIzpa, address);
                    return 0;
                case AselXdDzpa:
                    Regs.ExternalSourceReads++;
                    NoteFabricatedRead(FabDzpa, address);
                    return 0;

                case AselXdMistat:
                    // ══════════════════════════════════════════════════════════
                    // EXPERIMENT, NOT A PINNED FACT (2026-08-22, ND500UC_MISTAT15).
                    //
                    // MISTAT is read at EXACTLY ONE address in all 8192 control
                    // store words - 012164B `ALU,AND A,XD,MISTAT B,BM#17
                    // COND,MZRO NEXT SET` - and 012165B routes to 012170B, the
                    // SEQUENTIAL-TSB write, only when bit 15 is NONZERO. 012170B
                    // is also the only arm that RAISES DSTSB (012171B/012175B);
                    // the other arm zeroes it at 012157B. So without bit 15 the
                    // sequential buffer can never grow, and two addresses that
                    // collide in the hashed section can never both be resident.
                    //
                    // NO BIT LAYOUT FOR MISTAT EXISTS IN ANY MANUAL WE HAVE:
                    // it is absent from NEC-01 §3.17's register reference, the
                    // Micro Program Guide gives only the name ("A-OPERAND IS
                    // MICRO STATUS REGISTER"), and ND-30.013.02's TST13 mentions
                    // reporting "micro status" without a table. Searched, not
                    // found - see ND500-MECHANISM-MODEL.md.
                    //
                    // What the evidence DOES support is a falsifiable constraint:
                    // at 012164B, with a collision pending, bit 15 must read
                    // nonzero on real hardware or the machine could not use its
                    // sequential TSB at all. This env-gated experiment supplies
                    // that bit so the constraint can be TESTED end to end. If the
                    // boot then works, the constraint is corroborated; if it does
                    // not, it is refuted. Either way the result is evidence, and
                    // the default (off) keeps the stub's behaviour.
                    //
                    // The value modelled is "the sequential buffer is not full"
                    // (§3.17.8.14: DSTSB = 0377 means full, 255 entries) - the
                    // one condition the hardware would HAVE to check before
                    // telling the microcode it may append. That specific reading
                    // is INFERRED and must not be quoted as fact.
                    Regs.ExternalSourceReads++;
                    NoteFabricatedRead(FabMistat, address);
                    if (_mistatBit15Experiment)
                    {
                        MmsChannel ch = Regs.Dmm;
                        return (ch.Stsb & 0xFF) != 0xFF ? 1u << 15 : 0u;
                    }
                    return 0;

                // ----- Milestone 6: the MM status sources are REAL -----
                case AselXdIcInhLl:
                    // 631B is the Appendix A alias row "ICINHLL / IMM STATUS":
                    // the IMSTS word (NEC-01 §3.17.8.2). Pinned by the sorter's
                    // TSEF/BUFFP tests (011134/011135) and the init TSB-clear
                    // poll (bit 12 TSBC - instant clears keep it 0).
                    // Milestone 12: under MMOD bit 5 (the page-op presentation
                    // mode) the dynamic PUS/WIP bits 3-4 of the presented page
                    // join the word - the RPGU/RWIP BIT-form read (010601/
                    // 010602 OR the two STS words, 010603/010604 extract BM#4/
                    // BM#3; ND-30.013.02 §3.17.8.2 bits 3 "PUS" / 4 "WIP").
                    // Gated on MMOD bit 5 so the sorter/walker STS consumers
                    // keep their milestone-6 values byte-exact (INFERRED gate,
                    // item 77).
                    Regs.ExternalSourceReads++;
                    return (Regs.Mmod & 0x20) != 0
                        ? Regs.Imm.Sts | Regs.Imm.PuwpStatusBits
                        : Regs.Imm.Sts;
                case AselXdDcInhLl:
                    // 651B = DMSTS (sorter 011127/011130, walker head 012073).
                    Regs.ExternalSourceReads++;
                    return (Regs.Mmod & 0x20) != 0
                        ? Regs.Dmm.Sts | Regs.Dmm.PuwpStatusBits
                        : Regs.Dmm.Sts;
                case AselXdIwipgu:
                    // 633B / 653B: the WIP/PGU broadside buffers (milestone 12)
                    // - loaded by the MCNTR bit-9 strobe; the H-form RPGU/RWIP
                    // collect 010623 ORs both, ZPGU/ZWIP read them for the
                    // clear-bit RMW (010626/010641).
                    Regs.ExternalSourceReads++;
                    return Regs.Imm.WipguBuffer;
                case AselXdDwipgu:
                    Regs.ExternalSourceReads++;
                    return Regs.Dmm.WipguBuffer;
                case AselXdIsts0:
                    // ISTS0 (623B) bit 4 = TSB fault (NEC-01 §3.17.4.1) - the
                    // sorter's first instruction-MM test (011133).
                    Regs.ExternalSourceReads++;
                    return Regs.Imm.Sts0;
                case AselXdDsts0:
                    Regs.ExternalSourceReads++;
                    return Regs.Dmm.Sts0;       // DSTS0 (643B) - the data twin (011126)

                case AselXdIcInhLu:
                case AselXdDcInhLu:
                    // 630B/650B are the Appendix A ALIAS rows "ICINHLU / ISCRF"
                    // and "DCINHLU / DSCRF" - the SCRATCH FILE read port.
                    // Milestone 6: the REAL addressed 16-slot file with
                    // post-increment (NEC-01 §3.17.8.1) - the walker requires
                    // addressed slots (slot 0 = PROCC image, slot 5 = the
                    // capability), and the start handshake 012350-012355 works
                    // as a slot scan on this model.
                    Regs.ExternalSourceReads++;
                    return sel == AselXdIcInhLu ? Regs.Imm.ScratchRead() : Regs.Dmm.ScratchRead();

                case AselData:
                    // Memory DATA-in register (REAL since milestone 3b): the value
                    // the last MEMRQ read latched, consumed after W,PMEM (instant
                    // here - the request executes synchronously at its own word).
                    return Regs.MemData;

                case AselXdIdat:
                    // A,XD,IDAT 760B "INSTRUCTION MEMORY DATA" (milestone 18): the
                    // 5018 instruction-channel data read-back. ENTT's program-memory
                    // copy sub (007555B-007560B) presents the word-aligned cursor
                    // via AD,ILC under MMOD bit 5 and issues a plain MEMRQ (007557B)
                    // - the I-side read; the data is the same MemData latch here
                    // (the request executes synchronously at its own word).
                    return Regs.MemData;
                case AselXdConst:
                    // A,XD,CONST 761B "INSTRUCTION CONSTANT" (milestone 18): the
                    // 5018 constant-port read-back, COMPLEMENTED - 007560B collects
                    // the fetched program word with `ALU,ADIRC A,XD,CONST` and only
                    // an inverted port delivers the TRUE program bytes into the
                    // ENTT frame's arg41-50 "copy of program memory" (ND-05.009.4
                    // Table 5). Same inversion family as the B,EA1/EA2 read ports
                    // (item 51). INFERRED item 92, pinned by the ENTT frame test.
                    return ~Regs.MemData;

                default:
                    throw new NotImplementedException(
                        $"ASEL code {Convert.ToString(sel, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet");
            }
        }

        /// <summary>
        /// Reads the B operand for a word.
        /// </summary>
        private uint ReadB(int sel, int address)
        {
            if (sel <= 3)
            {
                // BSEL 0 is the unassigned mux (no Appendix A mnemonic uses it) - the
                // value a word without a B mnemonic carries. The ALU functions such
                // words use never look at B; 0 keeps the read total.
                // Codes 1-3 are the bare IX1/IX2/IX3 mnemonics (Appendix A rows
                // 628-630, IXSEL bits 117-116): they only steer the address
                // arithmetic's index-register pick (AddressArithmetic reads
                // BSelect & 3) - the string write loops ride them (SMOVE 005070B
                // `IX1 ... AA+AB AB,4IX`). No B-bus value is selected; the ALU
                // never consumes B on those words (milestone 11).
                return 0;
            }
            if (sel >= BselBmBase && sel < BselBmBase + 32)
            {
                return 1u << (sel - BselBmBase);        // B,BM#n one-hot constants
            }
            if (sel == BselData)
            {
                // B,DATA 100B: the memory DATA-in register on the B bus (the B-side
                // twin of A,DATA; the stop path's context reads 012547/012550
                // consume the issued MEM,RD1 through it).
                return Regs.MemData;
            }
            if (sel == BselEa1 || sel == BselEa2)
            {
                // B,EA1 / B,EA2 (300B/301B, milestone 8): the effective-address
                // latches read back COMPLEMENTED on the B bus - every consumer in
                // CONT-STORE-10611 pairs them with ALU,BDIRC (the ENTS argument
                // collector 002455B `ALU,BDIRC B,EA2 D,AM#22`, the descriptor
                // special entries 000660B-000663B `ALU,BDIRC B,EA1`), and only
                // two inversions deliver the TRUE address the frame writer must
                // store.
                //
                // ── NOT INFERRED: THE MANUAL SAYS SO (checked 2026-09-28, plan item 5.3).
                // This used to read "INFERRED inversion (a hardware quirk of the EA read
                // port); pinned by the ENTS frame argument slots matching the functional
                // CpuND500 byte for byte" - i.e. justified by the other emulator.
                // ND-05.012.01's mnemonic table states the polarity outright:
                //
                //     B,EA1   B-OPERAND IS EA1 (EFFECTIVE ADDRESS 1. ZERO POLARITY)
                //     B,EA2   B-OPERAND IS EA2 (EFFECTIVE ADDRESS 1. ZERO POLARITY)
                //
                // "ZERO POLARITY" is the inversion, documented. And ALU,BDIRC is
                // "B-OPERAND COMPLEMENTED THROUGH ALU", so a zero-polarity port read
                // through BDIRC delivers the TRUE address - which is why every consumer in
                // the store pairs them. The functional CPU agreeing is corroboration, not
                // the source.
                // (The manual prints "ADDRESS 1" on the B,EA2 row too - a typo in the row
                // label; the polarity note is the content.)
                // 003275B (=1725) is the UNIQUE BMOVE-body source-save word
                // `ALU,BDIRC B,EA1 D,AL#32 NEXT`; the descriptor-family source
                // saves (000661B-000663B) carry COND,DATOP JMP SET and are used
                // by the swapper's LADDR/table walks, which need the generic
                // both-latch consume - so gate strictly on this one CS word.
                if (sel == BselEa1 && address == 1725 /* 003275B */
                    && Prefetch.Ea1HoldsDeliveredMemOperand())
                {
                    // EA1 already holds the SOURCE (op0, ORB'd at 000664B). Save
                    // that source into AL#32 (return old EA1) while consuming the
                    // DESTINATION into EA2 only, so EA1 stays the loop read pointer
                    // and PART 1's DATOP hook still fires at the 003277B gate.
                    uint sourceEa = Regs.Ea1;
                    if (Prefetch.ConsumeDestEa2Only())
                        return ~sourceEa;
                }
                if (Prefetch.ConsumeEa1Read(out uint operandEa))
                {
                    // Milestone 10: a B,EA1 read with a pending mid-list MEMORY
                    // operand consumes that operand as an ADDRESS delivery
                    // (RIOM's 005417B - see Prefetch500.ConsumeEa1Read).
                    // Milestone 14: B,EA2 shares the rule - the BMOVE bodies'
                    // constant-source arm consumes the DESTINATION operand's
                    // address through B,EA2 (003260B `ALU,BDIRC B,EA2
                    // D,AL#31` with op2 still undelivered); the consume
                    // latches BOTH EA registers (see ConsumeEa1Read).
                    return ~operandEa;
                }
                return ~(sel == BselEa1 ? Regs.Ea1 : Regs.Ea2);
            }
            if (sel == BselBmr)
            {
                // B,BMR 240B "DECODED BMR BIT" - the dynamic one-hot mask (the
                // trap sorter clears the serviced S2 bit with it, 011367).
                return 1u << (int)(Regs.Bmr & 31);
            }
            if (sel >= 0x140 && sel <= 0x14F)
            {
                // B,X#0-3 (500B-503B: BMUX 5, index in bits 117-116) with the
                // optional sign-extension modifiers in bits 119-118 (BYTW =
                // 2, HWTW = 3 - def json B_OPERAND group). Milestone 10: the
                // SMOVE body's remaining-count arithmetic reads the index
                // registers on the B bus (003405B/003406B `B,X#0/X#1`).
                uint v = Regs.X[sel & 3];
                int sx = (sel >> 2) & 3;
                if (sx == 3)
                {
                    return (uint)(int)(short)v;             // HWTW
                }
                if (sx == 2)
                {
                    return (uint)(int)(sbyte)v;             // BYTW
                }
                return v;
            }
            if (sel == BselExtResult)
            {
                // Raw BSEL 700B (no Appendix A mnemonic): the external ARITH
                // unit's result register on the B bus - the collect words
                // 001104B/001105B/001110B read it with `ALU,BDIR BSEL=700`
                // (they also carry XRES, which delivers the same value to the
                // result bus - two routes to one register). INFERRED source,
                // pinned by the F*/F/ oracle results (milestone 7).
                return Regs.Fpu.Result;
            }
            if (sel == BselExtResultLeast)
            {
                // Raw BSEL 704B (milestone 14, no Appendix A mnemonic either):
                // the external unit's result LEAST word - the D-store collect
                // 001107B (`ALU,BDIR BSEL=704 ... DOUBLE XRES` writing the
                // second half at dest+4). INFERRED source, pinned by the D DIV3
                // host-math oracle.
                //
                // 2026-09-28: "001107B is the only user" was WRONG, and measuring
                // it said so - 002773B reads 704B too, on the dconv path. Both
                // are live in the suite.
                //
                // Refuse when the last delivery had no least half. CtiDouble and
                // DtofDouble produce ONE 32-bit word and used to leave a COPY of
                // the most word here, so a word selecting 704B after either of
                // them read a plausible number that was never computed as a least
                // half. Verified reachable by inverting this condition: both
                // 001107B and 002773B trip it, so the guard sits on a live path
                // rather than being unreachable decoration.
                if (!Regs.Fpu.ResultLeastValid)
                {
                    throw new NotImplementedException(
                        $"BSEL 704B read the external result LEAST word at CS {Convert.ToString(address, 8)}B, "
                        + "but the last external delivery produced a ONE-WORD result (EX,CTI DOUBLE or "
                        + "EX 20B DTOFR) and has no least half. The old code answered a copy of the most "
                        + "word. Carve what the hardware puts on the least half for that function before "
                        + "making this return anything.");
                }
                return Regs.Fpu.ResultLeast;
            }
            if (sel >= BselAmBase && sel < BselAmBase + 32)
            {
                return Regs.Am[sel - BselAmBase];
            }
            if (sel >= BselAlBase && sel < BselAlBase + 32)
            {
                return Regs.Al[sel - BselAlBase];
            }
            throw new NotImplementedException(
                $"BSEL code {Convert.ToString(sel, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet");
        }

        /// <summary>
        /// Writes the destination for a word. Every write bumps
        /// <see cref="Registers.DselWrites"/> so tests can observe the no-op strobes.
        /// </summary>
        private void WriteD(int sel, uint value, int address)
        {
            Regs.DselWrites[sel]++;

            if (sel >= DselAmBase && sel < DselAmBase + 32)
            {
                Regs.Am[sel - DselAmBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Am[{sel - DselAmBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AM#)");
                // ── WHO WROTE THE CALL-TRANSFER INTERLOCK. AM#37 (DSEL 0637B)
                // has exactly EIGHT writers in CONT-STORE-10611 and which of
                // them ran last decides the 002356B/002357B gate outright -
                // 002346B (zero, a CALL is in flight) passes, 011370B / 011624B
                // / 002450B / 002453B / 010542B / 011734B (-1 or +1) take the
                // 002353B ISE arm, and 002414B restores whatever AL#37 held.
                // See the AM#37 instrument block above Tick.
                // One compare on a path that already does a DselWrites[] bump. ──
                if (sel == DselAm37)
                {
                    Am37LastWriterCs = address;
                    Am37LastWriterValue = value;
                    Am37LastWriterTick = TickCount;
                    Am37LastWriterP = Regs.P;
                }
                return;
            }
            if (sel >= DselAlBase && sel < DselAlBase + 32)
            {
                Regs.Al[sel - DselAlBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Al[{sel - DselAlBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AL#)");
                return;
            }
            if (sel >= DselAdBase && sel < DselAdBase + 32)
            {
                // D,AD#n writes BOTH 64-bit register halves with the 32-bit result.
                // INFERRED from the init path (see Registers remarks): produces both
                // float 0.0 (AD#5 := FZRO) and integer -1 (AD#37 := sign-extended
                // SARG) correctly. Milestone 12: a DOUBLE XRES delivery splits
                // the pair - AM := most, AL := least (see Arithmetic.PairDelivery).
                // Milestone 19 (item 98): a SINGLE XRES delivery under the
                // D-twin XBL shape takes the XBL latch as the LEAST half -
                // D LOOPD's 002261B keeps the index's least word through the
                // non-DOUBLE decrement (see Arithmetic.LeastFromXbl).
                Regs.Am[sel - DselAdBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Am[{sel - DselAdBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AD#)");
                Regs.Al[sel - DselAdBase] = Arithmetic.PairDelivery ? Regs.Fpu.ResultLeast
                    : Arithmetic.LeastFromXbl ? Regs.XblLatch : value;
                return;
            }
            if (sel >= DselXBase && sel < DselXBase + 4)
            {
                Regs.X[sel - DselXBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"X[{sel - DselXBase}]:={value:X8} at {Convert.ToString(address, 8)}B (DSEL D,R#)");
                return;
            }
            // Milestone 5/6: cells carved OUT of the external no-op group below -
            // the limit registers and (since milestone 6) the whole 5012/5013 MM
            // register set are REAL. See MmsChannel and the TICK-MODEL
            // milestone-6 section for the pinned semantics.
            switch (sel)
            {
                case DselLl:        // D,LL 1460B (context load slot 21, 010447)
                    Regs.Ll = value;
                    return;
                case DselHl:        // D,HL 1461B (007604 HL := LL; 012550 from ctx 124B)
                    Regs.Hl = value;
                    return;
                case DselIscrf:     // D,ISCRF 1426B - IMM scratch write (slot at ISCFA, post-inc)
                    Regs.Imm.ScratchWrite(value);
                    return;
                case DselDscrf:     // D,DSCRF 1446B - DMM scratch write
                    Regs.Dmm.ScratchWrite(value);
                    return;
                case DselIscfa:     // D,ISCFA 1427B - scratch file address (4-bit)
                    Regs.Imm.Scfa = value & 15;
                    return;
                case DselDscfa:     // D,DSCFA 1447B
                    Regs.Dmm.Scfa = value & 15;
                    return;
                case DselIprocc:    // D,IPROCC 1430B (start path 011515; walkers restore from scratch)
                    Regs.Imm.Procc = value & 0xFF;
                    return;
                case DselDprocc:    // D,DPROCC 1450B (007606 := 0 turns the walk physical)
                    Regs.Dmm.Procc = value & 0xFF;
                    return;
                case DselIdomr:     // D,IDOMR 1431B - main domain register
                    Regs.Imm.Domr = value & 0xFF;
                    return;
                case DselDdomr:     // D,DDOMR 1451B (walker restore 012160: := AM#15)
                    Regs.Dmm.Domr = value & 0xFF;
                    return;
                case DselIadom:     // D,IADOM 1432B - alternative domain (ALT unmodeled)
                    Regs.Imm.Adom = value & 0xFF;
                    return;
                case DselDadom:     // D,DADOM 1452B
                    Regs.Dmm.Adom = value & 0xFF;
                    return;
                case DselIcseg:     // D,ICSEG 1433B - current segment + protect (TSB seg-0 tag source)
                    Regs.Imm.Cseg = value & 0xFF;
                    return;
                case DselDcseg:     // D,DCSEG 1453B (walker 012137 before the TSB write)
                    Regs.Dmm.Cseg = value & 0xFF;
                    return;
                case DselItsb:      // D,ITSB 1435B - TSB page write at the presented slot; UNLOCKS
                    Regs.Imm.TsbWrite(value);
                    _lastTsbWrite = Regs.Imm;
                    return;
                case DselIwipgu:    // D,IWIPGU 1436B - broadside write-back (milestone 12:
                                    // ZPGU/ZWIP clear-bit 010643, CPGU/CWIP zero fill 010656)
                    Regs.Imm.WipguWrite(value);
                    return;
                case DselDwipgu:    // D,DWIPGU 1456B (010642 / 010655)
                    Regs.Dmm.WipguWrite(value);
                    return;
                case DselDtsb:      // D,DTSB 1455B (walker 012154/012170)
                    Regs.Dmm.TsbWrite(value);
                    _lastTsbWrite = Regs.Dmm;
                    return;
                // D,ISTSB / D,DSTSB: the SEQUENTIAL-TSB top pointer (NEC-01
                // §3.17.8.14 - "0 means that the sequential buffer is empty,
                // 0377 means that it is full ... must be set and updated by
                // software (micro program)"). REAL since milestone B3: it bounds
                // the sequential search. The walker clears it on the hashed
                // write path (012157B) and stores the incremented scratch-slot-6
                // counter on the sequential path (012175B).
                case DselIstsb:     // D,ISTSB 1437B
                    Regs.Imm.Stsb = value & 0xFF;
                    return;
                case DselDstsb:     // D,DSTSB 1457B (walker 012157B := 0, 012175B := counter)
                    Regs.Dmm.Stsb = value & 0xFF;
                    return;
                case DselImcntr:    // D,ICINHLU 1420B = IMCNTR: bit 4 clears the TSB + unlocks
                    Regs.Imm.McntrWrite(value);
                    return;
                case DselDmcntr:    // D,DCINHLU 1440B = DMCNTR (init 20B strobes; walker reset 012200)
                    Regs.Dmm.McntrWrite(value);
                    return;
                case DselTsbInd:    // D,TSBIND 1506B - set/reset the presented entry's indicator
                    (_lastTsbWrite ?? Regs.Dmm).TsbIndicator(value);
                    return;
                case DselIcon1:     // D,ICON1 1423B - channel status scrub (unlock; milestone 9)
                    Regs.Imm.Con1Write(value);
                    return;
                case DselDcon1:     // D,DCON1 1443B
                    Regs.Dmm.Con1Write(value);
                    return;
            }
            if (sel >= DselExtBase && sel <= DselExtEnd)
            {
                // Remaining external destination group (ICON0/DCON0, ICLCACH/
                // DCLCACH, ICINHLL/DCINHLL, cache configuration...): counted
                // no-ops - the cache has no behavioral model.
                return;
            }

            switch (sel)
            {
                case DselL:         // D,L 401B (context load slot 2, 010424)
                    Regs.L = value;
                    return;
                case DselR:         // D,R 402B (context load slot 4, 010426)
                    Regs.R = value;
                    return;
                case DselB:         // D,B 403B (context load slot 3, 010425)
                    Regs.B = value;
                    return;
                case DselBmr:
                    // D,BMR 1524B: loads the bit NUMBER the A,BMR/B,BMR decoder
                    // expands (the trap sorter loads the stop code 40B+bit and
                    // clears that S2 bit at 011367).
                    Regs.Bmr = value;
                    return;
                case DselS1:
                    Regs.S1 = value;
                    return;
                case DselS2:
                    // ── TRAP TRAIL (diagnostic). A trap the MICROCODE raises
                    // itself - illegal instruction code (S2 bit 1, 000453B),
                    // illegal operand specifier (bit 2, e.g. 003023B) - leaves
                    // no memory fault behind, so the MM fault trail cannot see
                    // it and the CS ring has usually rolled over by the time
                    // anything asks. Recording the path AT THE MOMENT a
                    // forcing bit first appears is the only way to see which
                    // arm of which body decided to trap.
                    if ((value & ~Regs.S2 & 0x6u) != 0 && _trapTrail.Count < 32)
                    {
                        _trapTrail.Add(
                            $"S2 := 0x{value:X} (was 0x{Regs.S2:X}) at CS {Convert.ToString(State.Mpc, 8)}B "
                            + $"P=0x{Prefetch.InstructionStart:X8} opcode={Convert.ToString(Prefetch.Opcode, 8)}B"
                            + $" path=[{CsTail(40)}]");
                    }
                    Regs.S2 = value;
                    return;
                case DselTe:
                    Regs.Te = value;
                    return;
                case DselTrapOnOff:
                    Regs.TrapOnOff = value;
                    return;
                case DselXst1:
                    // XST1 = "S1, bits 17-19, 21-24, 30-31" (Appendix A). Milestone 1
                    // keeps it as a plain latch; the sub-bit merge into S1 is wired
                    // when a consumer appears.
                    Regs.Xst1 = value;
                    return;
                case DselCar:
                    Regs.Car = value;
                    return;
                case DselDp:
                    // D,DP pushes the two-deep DP stack (guide ch.12: "destination
                    // DP ... will cause DP1 -> DP2 with new contents in DP1").
                    Regs.Dp2 = Regs.Dp;
                    Regs.Dp = value;
                    return;
                case DselLc:
                    Regs.Lc = value;
                    return;
                case DselShc:
                    // D,SHC 1520B (milestone 13): the shift-count register.
                    // GETBF loads 0 - position (001520B), PUTBF the position
                    // (001530B); the SHCFR-modified shift words consume it.
                    //
                    // MILESTONE 15: SHC is a SIX-BIT two's-complement register
                    // (-32..31) - the load truncates and sign-extends. The
                    // swapper DEPENDS on it: its shift-count byte constants
                    // encode negatives in 6 bits - `h shl r2,$72` (0x3A = -6,
                    // sub 1000077433), `w shl r1,$66` (0x36 = -10, the
                    // 1000001165 page-table directory index - EVERY fn-5
                    // Table-A walk), `w sha r1,$76` (0x3E = -2, the heap
                    // sizing 1000006064). Stored as a full byte those read
                    // +58/+54/+62, the EX shift's range guard zeroes the
                    // result, and the 1165 walk collapses every directory
                    // index to 0 (observed in-swapper before this fix: the
                    // 66411 probe leaf write landed at T0[0] and the 70054
                    // k=2 probe aliased into dir[0]). The GETBF/PUTBF
                    // positions (0-31 and their negations) fit 6 bits
                    // unchanged. (No functional discrepancy: the functional
                    // CPU's operand DECODER sign-extends short constants
                    // 0x20-0x3F per Table 13, so both worlds agree - pinned
                    // by ShiftCount_SixBitNegativeConstant_BothEnginesAgree.)
                    Regs.Shc = (uint)(((int)value << 26) >> 26);
                    return;

                case DselTag:
                    // 5015 TAG-OUT code latch; the 3022 dataway is wired at
                    // integration time.
                    Regs.Tag = value;
                    return;
                case DselIodOut:
                    Regs.IodOut = value;
                    return;
                case DselTrapClr:
                    // Trap system clear - REAL since milestone 2. Clears the S2 pending-trap
                    // bits. Pinned by the activate handler: 007574 executes D,TRAPCLR right
                    // after the TAG 5 reset-activate ("TRAPCLR (drop S2 bit 5)", deep
                    // dive §7) - without it, S2 bit 5 stays up and the IDLE loop
                    // re-dispatches the same activate forever.
                    //
                    // ── 2026-09-28: "clears ALL of S2" now has POSITIVE EVIDENCE, where it
                    // used to be an unsupported inference. Still not stated in any manual -
                    // the Micro Program Guide gives only the name, "TRAP SYSTEM CLEAR" - but
                    // the microcode settles it by having its OWN selective mechanism that a
                    // clear-one-bit primitive would make pointless:
                    //   000654  ALU,ANDCB A,XD,S2 B,AM#30  D,S2   S2 := S2 AND NOT AM#30
                    //   011352  ALU,ANDCB A,XD,S2 B,AL#20  D,S2   S2 := S2 AND NOT AL#20
                    //   011367  ALU,ANDCB A,XD,S2 B,BMR    D,S2   clear the bit BMR names
                    //   011347  ALU,FZRO  A,XD,S2 B,BM#10  D,S2   S2 := 0 outright
                    // plus the OR twins (000453, 002352, 002353, 003013, 003023, 005225,
                    // 005227) that SET individual bits the same way. So the microcode sets and
                    // clears arbitrary S2 bits itself through D,S2, by mask. If D,TRAPCLR
                    // cleared only the serviced bit, the ANDCB-against-a-register idiom would
                    // have nothing to do. Both existing side by side is what makes the broad
                    // clear the coherent reading.
                    //
                    // The usage order agrees: the dispatcher READS the S2 bits first
                    // (011015/011016/011017 test bits 12/5/6, and 011016 jumps to 010750 which
                    // is itself a TRAPCLR word), so the clear is the LAST act before servicing,
                    // never a step the following code expects to survive.
                    //
                    // This is an argument from redundancy, not a hardware measurement - it
                    // cannot exclude a hardware TRAPCLR that drops one bit while the microcode
                    // clears others for unrelated reasons. What it does do is make the current
                    // behaviour the supported reading instead of a coin toss, so nobody
                    // "corrects" it to a selective clear without new evidence. A trap arriving
                    // DURING service is still lost here; the queue walk's terminate re-poll at
                    // 011415 reads whatever arrived after.
                    Regs.S2 = 0;
                    return;

                case DselMmod:
                    // Memory modus - a REAL latch since milestone 5 (the trap
                    // prelude read-modify-writes it: 011343/011345 via
                    // A,XD,MMOD); the MODE has no behavioral model.
                    Regs.Mmod = value;
                    return;

                case DselDataIn:
                    // D,DATAIN (1510B) "DATA-IN HOLD REG. ON SLICE" - the latch
                    // B,DATA reads. Five words write it, and one meaning serves
                    // all five: 000552B/000554B/000556B/000561B stage an external
                    // FLOAT result (`B,XRESM D,DATAIN TYP,F W,EXT`) for a later
                    // B,DATA, and 005352B (`A,AM#11 D,DATAIN`) primes it on the
                    // CHAIN walk, which reads one link ahead. Before this every
                    // one of them threw. 2026-09-04.
                    // Staged, not latched by a read: it has a specific later consumer, so a
                    // clobber before that consumer runs is a defect rather than a discarded
                    // read. Plan item 1.5.
                    Regs.StageMemData(value);
                    return;

                case DselSetLim:
                    // ── D,SETLIM (1504B) "SET LIMIT CONDS FOR HL-LL" - NOT MODELLED, and it is
                    // a PROTECTION MECHANISM, so its absence is a correctness hole rather than a
                    // missing convenience. Plan item 1.3.
                    //
                    // Regs.Ll and Regs.Hl are written (D,LL / D,HL) and can be read back
                    // (A,XD,LL / A,XD,HL), but NOTHING in this engine ever compares an address
                    // against either of them. So a guest relying on a bounds trap gets none.
                    //
                    // EXACTLY FOUR microwords in CONT-STORE-10611 write it, found by scanning the
                    // disassembly rather than guessing:
                    //   007605  ALU,FZRO A,A#0/A,AM#0 D,SETLIM SET COND,ICRDY SLOW1   (the limit-arm sub)
                    //   011766  ALU,ADIR A,XD,SARG SARG=000000 D,SETLIM SLOW1
                    //   012543  ALU,FZRO A,A#0/A,AM#0 D,SETLIM POPRET SLOW1
                    //   012557  C,ALU T,ADIR F,A+1 A,AM#5/A,ZRO D,SETLIM POPRET SLOW1
                    // So the mechanism is present in the store and reachable in principle - this is
                    // NOT dead code, which is the reason it matters.
                    //
                    // Counted rather than thrown because throwing would break any path that
                    // executes it, and whether the boot does is not yet known. The count settles
                    // that: stay zero across the suites and a boot and a throw becomes safe, turning
                    // this into a loud refusal. Fire, and the conditions SETLIM should set have to be
                    // carved from those four words before anything else is decided.
                    _setLimWrites++;
                    if (_setLimFirstCs < 0)
                    {
                        _setLimFirstCs = address;
                    }
                    return;
                case DselIcClr:     // index counter clear - counters never accumulate (IADJ counted)
                case DselCsCnt:     // 5015 control-store control register
                    // Genuinely no-ops, and they need their OWN return: when D,UNLOCK below was
                    // given a body on 2026-09-28 these two silently began falling into it,
                    // incrementing the UNLOCK counter and recording their address as the first
                    // UNLOCK. Machine behaviour was unaffected - all three return - but the
                    // diagnostic lied, which is the exact defect class this counter exists to
                    // expose. Counted via DselWrites above, like the raw strobes below.
                    return;
                case DselUnlock:
                    // ── UNLOCK (1555B) "drop 3022 STATUS bit 5 (5ILOCK)" - NOT MODELLED, and it
                    // is the missing piece that makes two 3022 models contradict each other
                    // (plan item 3D.2). Measured 2026-09-28:
                    //   * TWO microwords carry it - 007775 and 011404 - and 011404 jumps to
                    //     011427, i.e. INTO the mailbox exit that Nd3022Model's comment says has
                    //     no unlock. So the microcode DOES have an unlock arm reaching the exit.
                    //   * This engine swallows it, so 5ILOCK is never dropped from the microcode
                    //     side at all.
                    //   * The production card (NDBusND500IF.ProcessTagOut) therefore clears
                    //     InterfaceLocked on TAG 5, which the test model refuses to do because it
                    //     contradicts the 2026-08-11 carve.
                    // Both models are reasonable responses to the same absence: with UNLOCK doing
                    // nothing, SOMETHING has to drop the lock or the interface stays locked
                    // forever. Implement this properly and the production TAG-5 clear becomes
                    // removable and the two models agree with the carve.
                    // Counted rather than implemented here because dropping the bit changes the
                    // production boot path, which is env-gated and slow - same order as D,SETLIM.
                    _unlockWrites++;
                    if (_unlockFirstCs < 0)
                    {
                        _unlockFirstCs = address;
                    }
                    return;
                case DselRaw1513:   // group 6 / module 4 / fn 11 - STATUS-TRAP-SLICE module
                case DselRaw1514:   // group 6 / module 4 / fn 12 - same module (see the
                                    // constants above: the "prefetch strobe" reading was
                                    // company from PRF,START, and the prefetch destinations
                                    // are a different module entirely)
                    return;         // counted via DselWrites above
                case DselRaw1762:
                    // ── 1762B IS "XDMOV D,CONST": a REAL WRITE TO THE CONSTANT REGISTER,
                    // silently discarded here. Carved 2026-09-28 (plan item 6.1).
                    //
                    // The register is genuinely shared - FIVE microwords write it: the four
                    // float-conversion words 000557B/000562B/000563B/000564B
                    // (`ALU,BDIR B,XRESL NSEXCONV D,CONST`) in the group-6 encoding 1562B,
                    // and 007557B here in the XDMOV encoding. So the SAME register write is
                    // LOUD in one encoding and SILENT in the other: 1562B has no case at all
                    // and would hit the throw below, while 1762B returns quietly. That split
                    // is an accident of which encoding happened to execute first, not a
                    // decision.
                    //
                    // It also undermines INFERRED item 92. ReadA makes A,XD,CONST return
                    // ~Regs.MemData so that 007560B's ALU,ADIRC complements it back to the
                    // true program word. But CONST is a PLAIN REGISTER loaded by XDMOV - it
                    // cannot invert anything. If a port inverts on this path it has to be the
                    // IDAT read-back at 007557B, with CONST holding whatever IDAT delivered
                    // and ADIRC doing the single documented complement. The current code
                    // lands the right value at AM#20 by cancelling an invented inversion
                    // against a real one, which is a value-level fold: correct today, and
                    // wrong the moment anything else reads CONST or IDAT.
                    //
                    // NOT fixed here rather than half-fixed: writing CONST properly needs the
                    // RAW XD operand at the destination (XDMOV bypasses the ALU, so the
                    // `result` this method receives is the wrong value to store), which means
                    // plumbing the A operand into WriteD. That is a real change to a
                    // milestone-18 pinned path and wants the boot lane to verify it.
                    return;         // counted via DselWrites above

                default:
                    throw new NotImplementedException(
                        $"DSEL code {Convert.ToString(sel, 8)}B at CS {Convert.ToString(address, 8)}B not implemented yet");
            }
        }
    }
}
