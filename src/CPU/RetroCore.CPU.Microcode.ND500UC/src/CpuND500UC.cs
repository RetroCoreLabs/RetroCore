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
        internal const int CtxLoadAdPcWord = 0x1131; // 010461B `AD,PC` - the context-load P write (after 010460 AD,NPC)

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

        /// <summary>What drives the operand buses and where results go.</summary>
        internal readonly Control1 Select;

        /// <summary>The address unit and the program counters.</summary>
        internal readonly SliceBoard Slice;

        /// <summary>Trap conditions and program status.</summary>
        internal readonly TrapBoard Trap;

        /// <summary>The ND-100 side, waits and prefetch commands.</summary>
        internal readonly Control2 Interface;

        /// <summary>
        /// Every access to memory: translation, protection, faults and the memory request of a microword.
        /// </summary>
        internal readonly MemorySystem Mem;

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
            Select = new Control1(this);
            Slice = new SliceBoard(this);
            Trap = new TrapBoard(this);
            Interface = new Control2(this);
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

            // The pipeline latches. A stale LastTsbWrite lets a TSB channel take a
            // TSBIND that belongs to the previous run, and the latches of Arithmetic
            // decide whether a collect word delivers a PAIR - carrying them across a
            // reset makes the first external result of the new run depend on the last one
            // of the old.
            Select.LastTsbWrite = null;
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
            NoteStep();
            Trap.Sample();

            int address = State.Mpc;
            ExecCount[address]++;
            Trap.PutBackProgramCounter(address);
            NoteCapabilityGate(address);

            // ── P-BECOMES-THE-ANCHOR PROBE (2026-08-22). Three specific paths
            // have been refuted by measurement - the AM#37 restart arm, an early
            // anchor retire, and the CALL return address - so instead of naming a
            // fourth suspect, this catches WHOEVER writes it. The failure
            // precondition is exactly "P became the re-parse anchor", and the
            // microword address that did it names the path outright.
            uint _pBeforeWord = Regs.P;
            TickCount++;
            NoteWord(address);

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
            NoteWordAfterSwitch(address);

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
                || w.Prf == Control2.PrfCeopT || w.Prf == Control2.PrfCeopF;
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

            // ----- The two operand buses, then the arithmetic -----
            int typ = w.Typ;
            uint a = Select.SelectA(in w, address);
            uint b = Select.SelectB(in w, ref typ, address);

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
                else if (w.BSelect != BselExtResult && w.BSelect != BselExtResultLeast
                    && w.BSelect != BselExtResultLeastRaw)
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
            uint aaOut = Slice.AddressUnit(in w, out bool aaActive, address);
            Slice.ClockProgramCounters(in w, aaActive, aaOut, address);
            Select.Store(in w, result, typ, exUnknown, address);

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

            Select.MoveOnXdBus(in w, address);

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
            Trap.SaveStatus(in w, preAluMZro, address);

            // AB,ORAB takes the index of a descriptor and ends the descriptor select. The word that does it
            // already has its own register selects.
            if (aaActive && w.AbSel == 3)
            {
                Prefetch.Board.DescriptorIndexUsed(w.IAdj != 0);
            }

            // ----- Counters -----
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
            Interface.Wait(in w, address);
            Interface.PrefetchCommand(in w, condCurrent, address);
            Regs.LastWordHadEop = w.Prf == Control2.PrfEop;
            if (w.MvBus != 0)
            {
                Regs.MoveBusOps++;
            }
            NoteWalk(in w, a, b, seqCondition, address);

            // ----- Sequencer (CAR feeds JMPREL - the MICFU dispatch; the
            // prefetch's map output feeds JMPMAP - the macro dispatch) -----
            int seqCode = w.CSeq != 0 && !seqCondition ? w.SeqFalse : w.SeqTrue;
            bool jmpmapFamily = (seqCode & 0xF9) == (Sequencer.CodeJmpMap & 0xF9);

            // ── THE MACRO-INSTRUCTION TRACE (ND500UC_ITRACE_WINDOW). Its OWN `if`, ahead of the
            // branch below, so a boundary is recorded whichever way the dispatch goes - a trace
            // folded into one branch would silently omit exactly the cases that branch excludes.
            if (_iTrace != null && jmpmapFamily && w.Prf == Control2.PrfEop)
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
            else if (jmpmapFamily && w.Prf == Control2.PrfEop && Regs.TrapOnOff != 0 && (Regs.S2 & (1u << 5)) != 0)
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

                if (jmpmapFamily || (seqCode & 0xF9) == (Sequencer.CodeHbRet & 0xF9))
                {
                    Prefetch.Board.DescriptorReady();
                }

                // The commands that take the prefetch to its next step. The operand that step presents may
                // need microwords of its own before the word chosen above.
                if (w.Prf is Control2.PrfEop or Control2.PrfPcont or Control2.PrfFadc
                    && Prefetch.Board.Present(out ushort entry))
                {
                    if (State.RelJumpPending)
                    {
                        throw new NotImplementedException(
                            $"hardware branch in the same word as a JMPREL at CS {Convert.ToString(address, 8)}B: "
                            + "how the two address sources meet is not known");
                    }

                    State.HardwareBranch = State.Mpc;
                    State.Mpc = entry;
                }
            }
            NoteAnchor(_pBeforeWord, address);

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
    }
}
