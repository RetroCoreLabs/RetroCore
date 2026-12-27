//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The ND-5000 microengine: executes decoded 128-bit microwords one per tick against
    /// the register files, following the flattened pipeline model.
    /// </summary>
    /// <remarks>
    /// Phase order per tick (docs\TICK-MODEL.md): memory op (previous EA latch) - operand
    /// read - ALU - destination write + status - counters - condition - sequencer - EXUC
    /// sneak handling. This class currently implements the compute core (no memory system,
    /// MMS, IDU fetch or Access Module yet - those phases throw when a word uses them, so
    /// real-microcode runs surface exactly what to build next).
    /// <para><b>Conditional ALU</b></para>
    /// A word with COND_ALU selects the true or false ALU path on the test condition
    /// evaluated from the flags BEFORE this word's ALU (the condition a conditional
    /// sequence tests is evaluated AFTER the ALU - same-word result testing, the polarity
    /// the calibrated pseudo-C decode assumes) [OPEN: to be confirmed against real
    /// routines, see TICK-MODEL.md].
    /// <para><b>EXUC sneak cycles</b></para>
    /// After a 2-cycle sequence op (NEXT/RETURN/JMPREL) or a conditional sequence, the
    /// following word is a sneak cycle: annulled unless the current word sets EXUC, in
    /// which case it executes with its own sequence/stack fields suppressed
    /// (ND-05.022.1 sections 7.3.4-7.3.5).
    /// </remarks>
    public sealed class CpuND5000UC
    {
        /// <summary>
        /// The control store (loaded via image files or the ACCP LOCSD path).
        /// </summary>
        public readonly ControlStore Cs;

        /// <summary>
        /// The pre-decoded microword view of the control store.
        /// </summary>
        public readonly MicrowordCache Cache;

        /// <summary>
        /// The register files and status flags.
        /// </summary>
        public readonly Registers Regs = new Registers();

        /// <summary>
        /// The microengine state (microprogram counter, sequencer stack, latches).
        /// Public field per the CPU hot-path rules.
        /// </summary>
        public CpuState State;

        /// <summary>
        /// Number of EXUC sneak cycles actually executed since the counters were last reset.
        /// </summary>
        /// <remarks>
        /// Diagnostic only - never read by the engine. Always on because it is a single
        /// increment inside a branch that is already taken; there is no array, no allocation
        /// and no per-word bookkeeping.
        /// </remarks>
        public long SneakFiredCount;

        /// <summary>
        /// Number of executed sneak cycles that satisfy ND-05.022.1 section 7.3.5 rule 2 -
        /// a conditional-sequence parent whose sneak word ITSELF sets EXUC, which the guide
        /// says should release a SECOND sneak (EXCYC2).
        /// </summary>
        /// <remarks>
        /// This CPU executes at most one sneak, so every count here is a microcycle where a
        /// documented rule was not applied. A static sweep of the B30 and A30 images found 47
        /// such sites in each; this counter answers the different question of whether any is
        /// ever REACHED. Zero after a representative workload means the unimplemented rule is
        /// unreachable in practice - which is a measurement, not the assumption it replaces.
        /// See <c>ExucSneakRuleSweepTests</c> and <c>ExucSecondSneakReachabilityTests</c>.
        /// </remarks>
        public long SneakSecondCycleOpportunityCount;

        /// <summary>
        /// Number of EXCYC2 second sneak cycles actually executed. Stays zero while rule 2
        /// is unimplemented.
        /// </summary>
        /// <remarks>
        /// Kept separate from <see cref="SneakSecondCycleOpportunityCount"/> so the gap
        /// between "should fire" and "did fire" is visible as a number rather than as
        /// silence. An implementation attempt on 2026-08-02 was measured and reverted - see
        /// the EXCYC2 comment in the tick loop for what was tried and why it failed.
        /// </remarks>
        public long SneakSecondCycleExecutedCount;

        /// <summary>
        /// The attached memory (plain RAM, MPM window, or a SystemBus adapter). Null until
        /// attached; a microword issuing a memory operation with no memory attached throws.
        /// </summary>
        public IMicroMemory? Memory;

        /// <summary>
        /// The MON-call exit seam. When a macro CALL targets segment 31 (a SINTRAN monitor call) and
        /// a sink is attached, the CPU hands the call to it (park + mailbox handoff to the ND-100)
        /// instead of jumping; when null, a segment-31 CALL is an honest halt/throw (no ND-100 to
        /// service it - the correct boundary for a standalone run). Attached by the octobus/mailbox
        /// lane. [MON-call seam 2026-07-24]
        /// </summary>
        public IMonitorCallSink? MonitorCallSink;

        /// <summary>
        /// How a MON call that the sink TOOK leaves the CPU. <c>false</c> (the 2026-07-24 seam):
        /// park with <c>State.Stopped = 1</c> at the return address and wait for a C# restart.
        /// <c>true</c>: hand the stop's exit to the real microcode - enter <c>LOCK_QUE</c> with
        /// <c>CALL_END9</c> pushed as the return, so the microcode itself takes the queue lock,
        /// writes N5STA := 3, rings the doorbell (GIVEINT), saves the context (CNTXTSAVE) and goes
        /// to IDLE; the later 3MONCO restart is then claimed by IDLE and run by MSG_CONMC natively.
        /// <para>
        /// WHY (ND5000UC run672, 2026-09-08, rung 10). The park takes the CPU out of the microcode's
        /// own flow: nothing saves the parked process's registers into its context block and nothing
        /// polls X5ACT. Once another process (CPU-STAT) had been started and page-faulted, the CPU
        /// was idling natively, so SINTRAN's 3MONCO for the parked swapper was claimed by IDLE and
        /// restarted through MSG_CONMC from a context block that still held the 3START values -
        /// the swapper re-ran from its entry, made a fresh MON 377B, and SINTRAN marked it free
        /// (PSWWAIT) while CPU-STAT sat at SWPPING for ever. With the exit native, the block is
        /// saved by CNTXTSAVE like every other stop and the restart finds the real registers.
        /// </para>
        /// </summary>
        public bool NativeMonitorCallExit;

        // Set by the seam when NativeMonitorCallExit is on and the sink took the call; consumed at
        // the start of the next Tick (after the trap divert), because the seam runs inside the
        // CALLG_1 word and that word's own sequencer step would overwrite an Mpc set here.
        private bool _monitorCallNativeExitPending;

        /// <summary>
        /// Selects how the ENTER/RETURN stack-frame family (ENTS, RET, ...) is executed. Both modes
        /// must produce IDENTICAL architectural results - the macro stand-in exists precisely to
        /// MODEL the real microcode's frame build/teardown, not to diverge from it.
        /// <list type="bullet">
        /// <item><see cref="FrameOpMode.Macro"/> (default) - run the functional stand-in
        ///   (<see cref="TryHandleFrameOp"/>): resolve the frame the way CpuND500 Ents.cs/Ret.cs and
        ///   the ~24k golden-vector sweep define it (newB = SP-field [oldB+8], write PREVB/RETA/SP/
        ///   AUX/N, advance B). This is the path validated by Sweep_NoRegressionsAgainstBaseline.</item>
        /// <item><see cref="FrameOpMode.Microcode"/> - let the normal microword dispatch run the real
        ///   B30 ENTS/RET control store. NOTE: the real path still needs the DAC-descriptor
        ///   indirection (the SP-field dereference at 0o663 and the B-advance) modeled before it
        ///   matches - see docs\CARVER-REQUEST-CALL-RET-FRAME-2026-07-23.md.</item>
        /// </list>
        /// Which mode is active depends on how we integrate with octobus at the moment (the mailbox
        /// lane may need the real microcode timing; the differential sweep needs the macro semantics).
        /// [ENTS configurable 2026-07-24]
        /// </summary>
        public FrameOpMode FrameOps = FrameOpMode.Macro;

        private uint _rfa1Prev;
        private uint _rfa2Prev;
        private int _pendingOrconD = -1;

        // OR,N staging slot: "OR-control for the NEXT word" is a ONE-WORD contract. The armed
        // value moves into _pendingOrconD at the start of the next word and dies at the start of
        // the word after, whether or not a REG37 destination consumed it. Proven by DIV4_COMM:
        // the shared divide-core exit @024155 carries OR,N (ORCON=0x20, ORD,IN) for callers whose
        // continuation word is a deferred REG37 quotient store, but DIV4's continuation @027475
        // is D,SC14 (no REG37 port) - the latch must EXPIRE there, or it hijacks the quotient
        // store @027476 (own ORCON.D=1 ORD,OP -> operand 3 = I4) into ORD,IN -> I1. The adjacent
        // deferred pairs (@002522->@002523 double store, @024155->caller quotient store) still
        // work: arm on word N, consume on word N+1. [DIV4 REG37 misroute 2026-08-08]
        private int _orconDArmedNext = -1;

        // OR,NE (ORCON bit 4) with OR.N: "the next word's A operand is the EXTENSION (low) part of
        // THIS word's operand" - ND-05.022.1 4.2, and the macro pair #A,OPM / #A,OPL (lines 641-642)
        // that every double operand prologue is written with. The extension read must therefore use
        // the ARMING word's ORCON.A, not its own: DIVD @002516 is "#A,OPM ORA,OP" (the divisor, an
        // operand) and @002517 is "#A,OPL" carrying ORA,IN, so taking @002517's own ORCON.A handed it
        // E of the INSTRUCTION register instead of the operand's low word. Same one-word contract as
        // _orconDArmedNext above. [operand extension source 2026-09-21]
        private int _orconAArmedNext = -1;

        private int _pendingOrconA = -1;

        // Pre-sneak micro-flag snapshot for the NEXT word's condition sample. The real pipeline
        // samples a word's test condition at I-level, BEFORE an intervening EXUC sneak cycle's
        // E-level ALU runs - so the word following a sneak must test the flags as they were
        // before the sneak, not the sneak's. Proven by the shared divide-core exit: the loop
        // break at @024145 sneak-executes the prefetched companion @024144 (SC10 walk, result 0,
        // MZro=1/MSgn=0), and @024146's COND,MSGN restore decision must still see the LAST DIVIDE
        // STEP's remainder sign - with the sneak's flags it never restores (DIV4 w1 exact-division
        // remainder came out 0x7FFFFFF6 = the /2 artifact, by1 -24/10 came out +6). Only the
        // CONDITION/C,ALU sample is shielded: the sneak's MCry/M31 stay live for ALU-to-ALU
        // chaining (DIV_64's per-iteration sneak @024410 feeds CRY,MC in the next main word).
        // [DIV4 restore branch 2026-08-08]
        private bool _condSnapValid;
        private int _condSnapMZro, _condSnapMSgn, _condSnapMSgnRaw, _condSnapMCry, _condSnapMOvfl;

        /// <summary>
        /// Byte width of a direct operand named by a G,DIR1/G,DIR2/G,DIR4 fetch control, or -1 when
        /// none is pending. Consumed one-shot by <see cref="ReadDirectDisplacement"/>.
        /// </summary>
        /// <remarks>
        /// The real IDU prefetches the literal itself; this flattened CPU reads it lazily at the
        /// branch, so all the G,DIR word can usefully hand forward is the SIZE. That size matters:
        /// for the LOOP family the operand data type and the displacement width are independent
        /// ("W LOOPI:B" = word operands, byte displacement), so inferring the width from InstrDt is
        /// wrong for the mixed variants.
        /// </remarks>
        private int _pendingDirectWidth = -1;

        private bool _orDestHandled;

        /// <summary>
        /// Set when a macro double AAP delivery has already written the result's A:E register pair
        /// explicitly, so this word's REG37 D-port must not write a second time. The hardware makes
        /// ONE write, to the pair; the explicit write plus the D-port write is an artifact of this
        /// model. Cleared every word and when consumed.
        /// </summary>
        private bool _aapDoublePairWritten;

        private bool _pendingTrap;

        // ---- MMS (Memory Management System) address translation ---------------------------------
        // The capability -> PST -> PTE walk that turns a virtual program address into a physical one.
        // See MmsUnit.cs for the walk itself (a faithful C# port of nd500x's nd500_mmu_translate).
        //
        // SCOPE (2026-08-17): wired into the INSTRUCTION FETCH path ONLY. Data-side READ/WRITE stay
        // physical for now because POF ("paging off, but WITH MMS") is ALSO how the mailbox reaches
        // 5MPM and how RIOM reaches ND-100 memory - translating data-POF is an ND-100-seam change,
        // not just an MMU one, so it gets its own careful step. Instruction fetch has no such overlap:
        // it is unambiguously program-space, and it is the access that crashed (IndexOutOfRange) when
        // the swapper fetched at the virtual P=0x08000004 with no translation in place.
        //
        // ENABLE (why a flag, and why SNAPSHOT bases): _programMmsEnabled defaults FALSE, so every
        // existing instruction-family / mailbox / boot test keeps identity addressing and is
        // unaffected. It is turned on explicitly via EnableProgramMms(...) once a real macro context
        // is loaded (the boot probe calls EnableProgramMmsFromLatches at the swapper's EXECUTE point).
        // The bases are SNAPSHOTTED at enable time rather than read live per-fetch, because Regs.Dpa
        // is reused as a scratch latch for direct-literal operands (see ExecuteBody: "Regs.Dpa =
        // literal"), and resolving the process segment through the PST on every fetch would be a
        // needless walk. BUT a later CNTXTLOAD rewriting Regs.Imm[] is NOT a clobber - it is the
        // context switch to another process, and the hardware MMS reads the latches live. So the
        // snapshot is invalidated by every MM,PSTP / MM,PS / MM,DOM write (Registers.MmsRootsDirty,
        // set in OperandRouter.WriteDest) and re-derived at the next fetch / data access
        // (RederiveMmsRootsIfDirty). Until 2026-09-08 the snapshot was kept for the whole run, so the
        // user process started by SINTRAN's `run` fetched through the swapper's tables (run660).
        // [OPEN]: the REAL hardware trigger is the program-MMS-enable microword (nd500x's PMON); we
        // have not pinned which B30 microword asserts it, so the flag is driven from the boot flow /
        // first virtual fetch for now and marked for a faithful auto-enable later.
        private readonly MmsUnit _mms = new MmsUnit();
        private bool _programMmsEnabled;

        /// <summary>
        /// Modus register bit 12 = PLOCK, "semaphore access" (ND-05.020.01 modus bit table).
        /// See <see cref="CpuState.MemoryLockHeld"/>.
        /// </summary>
        public const uint ModPlockBit = 1u << 12;

        /// <summary>Modus register bit 2 = POND, "data paging on" (ND-05.020.01 modus bit table).</summary>
        public const uint ModPondBit = 1u << 2;

        /// <summary>
        /// Data addresses translate through the DATA capability of the current domain when the MMS
        /// roots are configured AND modus POND (data paging on) is set. DMOF clears POND and the
        /// swapper then addresses physical memory directly; DMON sets it again. A user process runs
        /// with POND set and its segment 0 is a mapped segment like any other (CPU-STAT's stack,
        /// ND5000UC rung 14).
        /// </summary>
        private bool DataMappingOn => _programMmsEnabled && (Regs.Mod & ModPondBit) != 0;

        /// <summary>Test hook: the data-side address resolution for a memory op, as the memory phase does it.</summary>
        public uint ResolveDataAddressForTest(uint address, int memOp, bool isWrite) => ResolveDataAddressCore(address, memOp, isWrite);
        private uint _mmsDomain;

        // DIVF power-of-two-divisor normalize latch. The float-divide reciprocal-seed multiply
        // (DIVFI_00 router @024176 / A30 @023212: AAP2,IMULUD A,BM20 B,SC6) is handed the divisor
        // mantissa in SC6. When SC6 == 0 the divisor is an exact power of two (significand exactly
        // 0.5, reciprocal exactly 2.0), so the microcode takes the short path DIVFI_U, which builds
        // the result exponent as (dividend_ef - divisor_ef + bias) and jumps straight to QUOT_EXP,
        // SKIPPING the QUOT_UP/QUOT_DOWN normalize the long path uses. A 0.5-significand divisor makes
        // the quotient significand ALWAYS land in [1,2), so a +1 normalize is mandatory - and by the
        // QUOT_EXP design (SC5 = Q + SC2, an ADD) that +1 arrives as the CARRY of the quotient
        // significand's integer bit (bit 22) out of the mantissa field into the exponent field
        // (proven by the working long path 12/3, whose Q integer bit carries to give 4.0). The pure
        // microword listing (identical in A30 and B30) contains no such +1 on the short path; it is
        // an AAP silicon side-effect the listing cannot express: the reciprocal-2.0 delivery sets the
        // integer bit. We model exactly that here - see the IMULUD handler and the Q,F load below.
        // NOTE: this is INFERRED (20/4=5 is arithmetically certain and the functional CpuND500 +
        // nd500x both agree; a shipped ND-5000 cannot halve every power-of-two float divide), NOT a
        // real-hardware datapoint - validated instead by ZERO regressions on the microword sweep
        // baseline. See DATAPOINT-REQUEST-ND5000-FLOAT-FO-FU-THRESHOLD-2026-07-26.md for the exact
        // rows a real ND-5000 run would confirm.
        private bool _divfRecip2Normalize;

        // True while an AAP2 CTF/CTI int<->float CONVERT is in flight. It flips the REG37 dest-bank
        // rule (ConvertAwareDestBank) from "follow InstrDt (source datatype)" to "follow the delivery
        // word's own TYP", which is the only signal that separates a convert's cross-typed destination
        // (W FCONV word->float, F WCONV float->word) from a same-typed non-convert float op (ADDF).
        // Set in the CTF/CTI AAP branch, cleared at each new instruction dispatch. [Convert 2026-08-01]
        private bool _convertDestFromDeliveryType;

        // AAP2,IMULUD second-result latch. Per the ND-5000 HW Description 10.1 the AAP presents its
        // result "one word in each F-cycle", and the Microprogram Guide Appendix A grades IMULUD as
        // "TWO RESULTS" (the full 64-bit product). Our per-op model delivers only the HIGH word same-
        // word; the SECOND presented word is picked up by a LATER AAPSYNC word. Raw-word decode of the
        // reciprocal core (2026-07-31) shows the discriminator: an AAPSYNC word that does NOT load Q
        // (QReg == 0) and issues no AAP op (AapCtrl == 0) takes the presented IMULUD word onto the
        // F-bus (e.g. @024240 "ALU,XOR ... D,SC12", QReg=0 -> D,SC12 = remainder*reciprocal), whereas
        // an AAPSYNC word that DOES load Q (QReg == 1, e.g. @024235/@024225 "... Q,F ...") keeps its
        // own ALU/Q result. Latched here by the IMULUD issue, delivered to that next QReg==0 sync word.
        private uint _aapImuludHigh;
        private bool _aapImuludPending;

        // Same-word D<-AAP-product / Q<-ALU split for the QReg==1 (Q,F) AAP-multiply issue words
        // whose D destination needs the PRODUCT while Q needs the ALU value (mirrors the IMULUD
        // QReg==1 consume rule). Users: DIVF @024242 (q-hat*V, Q19 window, -> D,SC11) and the
        // EXPF/EXPD 2^k scale words @025703/@025730 (k*BM26 -> D,SC2). See the IMULU/IMUL islands
        // in ExecuteBody. [DIVF 2026-08-09; EXP zero-step 2026-08-09]
        private uint _divfQvProduct;
        private bool _divfQvPending;

        // AAP2,IMUL (ctrl 84) pending-product latch for the QReg==1 (Q,F) issue words - in all of
        // B30 that is @025703 (EXPF) and @025730 (EXPD): "ALU,A Q,F AAP2,IMUL A,BM26 B,SC2 D,SC2".
        // On these words the F-bus carries the REAL ALU,A output (BM26), which BOTH D,SC2 and Q,F
        // read same-word (single F-bus - see the QReg!=1 guard in the IMUL branch, [DIVF 2026-07-31]),
        // so the product 'BM26 * (k+1)' is presented one word LATER (ND-05.020.01 10.1 "one word in
        // each F-cycle") and must land in the ISSUING word's D destination (SC2 - the 2^k exponent
        // scale) at the next AAPSYNC. Without this latch the product was simply dropped and EXP came
        // out exactly one power of two short (1.359 for exp(1.0), wants 2.718): SC2 kept BM26 = ONE
        // exponent step where IMUL(BM26, k+1=2) = 0x800000 = TWO steps must flow via @025710 D,SRF16
        // into the @027451 FWRITE_X exponent add. The same-word override was tried and REVERTED
        // (2026-08-04) - it changes nothing because @025704/@025705 consume the un-overridden F-bus
        // first; the delivery is genuinely deferred. The issuing word itself is latched so delivery
        // reuses OperandRouter.WriteDest with the ORIGINAL D field (mirrors the IMULUD Q,F consume
        // at word.Dest routing below). Cleared at instruction dispatch so a path that never syncs
        // (e.g. the @025704 exact-2^k shortcut) cannot leak a stale product into a later
        // instruction's AAPSYNC. [EXP 2^k scale 2026-08-08]
        private uint _aapImulProduct;
        private Microword _aapImulIssueWord;
        private bool _aapImulPending;

        // AAP integer-multiply F-bus delivery has a ONE-WORD PIPELINE LATENCY that our same-word model
        // approximates. The common case carries ALU,FZRO (a placeholder 0 ALU output) so the AAP product
        // legitimately OVERRIDES the F-bus and the word's own D,xxx stores it same-word (MULW@002305 ->
        // SC5, every DIVTAB seed, @024217/@024241 ...) - and by the time the next consumer runs the value
        // already sits in a register, so the shortcut is exact. But THREE words in all of B30 are ALU,A
        // (a REAL ALU output) AND carry Q,F: @024242 "ALU,A Q,F AAP2,IMULU A,SC12 B,SC6 D,SC11" (DIVF
        // reciprocal) and @025703/@025730 "ALU,A Q,F AAP2,IMUL A,BM26 B,SC2 D,SC2" (EXPF/EXPD). Here the
        // AAP result is presented one word LATER, so THIS word's F-bus carries its ALU,A output - which
        // BOTH the D destination and Q,F read (they share the single F-bus, so they cannot differ). The
        // old code overrode the F-bus with the product, clobbering D: @024242 wrote SC11=0 instead of
        // SC12=0x50F000, and that wrong SC11 mis-steered the QUOT_UP/QUOT_DOWN refinement so DIVF dropped
        // the mantissa (100/10 -> 8.0 not 10.0). Fix: skip the override when QReg==1. [DIVF q>=8,
        // trace-grounded 2026-07-31: full tick trace of 100/10 @024174..024265 vs the green 12/3.]

        // DPA value as latched by the PREVIOUS word, for AA,DISP address arithmetic. A word
        // that writes D,DAC,DPA and does an EA-save from AA=2 in the SAME word (the block-copy
        // setup, e.g. RESIWR 015542-43) must see the PRIOR DPA, not its own just-written value
        // - otherwise the source and destination block pointers collapse to one address. This
        // is the same one-word pipeline delay the test condition already models (the ALU/DEST
        // result that feeds DPA is not available to address arithmetic until the next cycle).
        private uint _dpaForEa;

        // X index registers (X1-X4 = Wrf[0..3]) as latched by the PREVIOUS word, for the
        // AB,IX1-IX4 scaled index in address arithmetic. Same one-word pipeline delay as
        // _dpaForEa above: a word that writes D,Xn AND uses AB,IXn in the SAME word (the
        // reverse block-copy end-pointer setup MB_CALC_ADDR 006031-006032: @006032 does
        // "D,X1 = SC11" then "EA1SAVE ADACT AA=5 AB=4" indexing on that very X1) must index
        // on the PRIOR X1, not its own just-written value - otherwise the source end-pointer
        // collapses to src_base+0 instead of src_base+(count-1) and the reverse copy reads
        // zeros from the wrong address. The index register is clocked into the DAC's address
        // arithmetic before this word's ALU writeback lands (ND-05.020.01 §9.14 F-cycle timing),
        // exactly like DPA. [MOVE_BYTES reverse source-pointer 2026-07-30]
        private uint _x1ForEa, _x2ForEa, _x3ForEa, _x4ForEa;

        // AB,ADR+4 deferred second-request latch (ND-05.022.1:1440). An OCA-controlled word that
        // carries AB,ADR+4 asks the DAC - already busy resolving the OCA operand - for a SECOND
        // memory request derived from that same address, +4. The manual is explicit that this
        // second read's data is "presented by the DAC in the NEXT cycle", NOT in the issuing word.
        // So the issuing word (e.g. SFILLW entry 0o1277) still delivers the operand's OWN value
        // (descriptor[+0] = the ELEMENT COUNT) on its A/IN bus this cycle, and the +4 datum
        // (descriptor[+4] = the string BASE ADDRESS) is stashed here and dropped into Regs.Data at
        // the start of the FOLLOWING Tick, where SFILL/SMOVE's AA,DATA + EA2SAVE word (0o1300)
        // latches it into EA2 (the fill base). Modelling the +4 read as this word's own data value
        // (the earlier behaviour) fed the BASE into A,ALU,REG37/ORA,OP and thus into SC3, so the
        // fill-count register held the base instead of the count. [SFILL count/base split 2026-07-26]
        private bool _ocaPlus4Pending;
        private uint _ocaPlus4Value;

        // Set for the ONE word that consumes the AB,ADR+4 datum above. The consumer is the
        // #A,OPL / #A,WOPL half of a double operand read (ND-05.022.1 lines 642 and 645:
        // "READ + ORA + C,MEMOT + TYP,OR", no ADACT) - DIVD @002517, DIV2D @002525 and the
        // other ...M/...L pairs. It carries READ, but that READ is the DAC PRESENTING the
        // second request's datum, not a new request: the DAC is still busy with the OCA
        // operand and the microprogram may not address it (line 1440). The engine used to let
        // that READ re-read the word's own latched EA - which still names the operand's HIGH
        // half - so the low word of every memory-operand double came out equal to the high
        // word. Measured: D1 / 0x2000 with the divisor 0x32800000_00000000 put 0x32800000
        // into SC6, where the divisor's extension is 0.
        private bool _ocaPlus4Delivered;

        // AB,ADR+4 deferred second-request ADDRESS latch - the WRITE-class twin of the READ stash
        // above. The two-word double STORE ("D1 =:" @0221/0222: word 1 "TYP,DF WRITE ADACT
        // AB,ADR+4" stores the HIGH half at the operand EA, word 2 "TYP,F WRITE" - no ADACT -
        // stores the LOW half) relies on the same ND-05.022.1:1440 contract: the DAC presents
        // OcaEa+4 as the address for the NEXT cycle's request. The engine only modelled the READ
        // shape (issue the +4 read now, hand the DATA over next cycle - the SFILL descriptor
        // pattern), so word 2's WRITE fell back to LatchedEa and stored the second half OVER the
        // first at EA+0: an 8-byte double store only ever wrote 4 bytes (canaries at EA+4..+7
        // survived every Float_AssignFrom corpus vector). Consumed at the TOP of the next word's
        // memory phase (before its own OCA handling can run - word 2 carries no ADACT, so nothing
        // competes). [double store second half 2026-08-08]
        private bool _dacPlus4Pending;
        private uint _dacPlus4Address;

        // INIT (0xDC) B-latch, ARMED at dispatch, COMMITTED when INIT's body actually executes.
        // INIT must land its operand-0 bottom-of-stack in the frame-base register B (functional
        // Init.cs:110), which the real microcode body never writes. Committing B at DISPATCH is one
        // instruction too early: the terminating G,OOPS of the PRIOR instruction fetches+dispatches
        // the next instruction, so an INIT merely PREFETCHED at a branch target (e.g. a bare CALL to
        // a page that happens to hold INIT bytes, then no further execution) would corrupt B without
        // ever running (Call_ToPrefetchedInit_DoesNotCorruptB reproduces it). NOTE: this is NOT the
        // corpus sweep's Call_1100 B=0x10020 divergence - that is the CALL's own pending-ENTER frame
        // machinery processing the branch target the golden's maxInstr never reaches, a separate
        // prefetch-boundary artifact (see the nd5000-sweep-shared-memory-pollution memory note). So
        // capture the operand-0 value (Regs.Dpa,
        // valid at dispatch) here, and commit B at the TOP of the NEXT Tick - which only happens if
        // INIT's body actually runs. A prefetched-but-unexecuted INIT never ticks again, so B is left
        // untouched, matching the functional core (which sets B inside Init(), on execution).
        // [INIT B-latch deferral 2026-08-21]
        private bool _initBLatchArmed;
        private uint _initBLatchValue;

        // CALLG one-shot: when the CALLG transfer (@003714) redirects P to the callee entry, the
        // very next instruction fetch (the G,COOPS @003717) lands on the callee's ENTER. A single-
        // instruction CALLG must retire AT the entry point (P = target) with the ENTER as the NEXT
        // macro instruction, matching the functional CpuND500 answer key - so this flag makes the
        // engine SKIP that terminating fetch (the G,COOPS still marks the boundary). Skipping also
        // avoids running the ENTER's Macro frame-op stand-in inline, which would flow past it and
        // desync. Set only on the CALLG-only CS 003714 path; never affects a standalone ENTER fetch
        // or the golden-vector sweep. [CALLG transfer 2026-08-04]
        private bool _suppressFrameOpOnce;

        /// <summary>
        /// AAP integer-multiply overflow latch: set by AAP2,IMUL when the signed 64-bit
        /// product does not fit 32 bits; consumed by ST,SAVM [D].
        /// </summary>
        private int _aapMulOverflow;

        /// <summary>
        /// When set, <see cref="StepOneMacroInstruction"/> ends the step if the CPU drops into the
        /// DUMMY idle self-loop (CS 000103) - the terminal "trap raised, now idling for the trap
        /// scan" state a trap-raising macro instruction (e.g. BP -> BPT) reaches instead of retiring
        /// through G,OOPS. Opt-in so ONLY the single-instruction oracle/canary harness sees it; the
        /// golden-vector Sweep leaves it false and keeps its calibrated park-as-unsupported behaviour.
        /// Default false preserves the historical behaviour everywhere. [BP / trap-idle stop 2026-08-04]
        /// </summary>
        public bool StopOnTrapIdle;

        /// <summary>
        /// Raises a trap: the trap number lands in the IDU status low byte (where TRAP_SAM
        /// reads it) and the sequencer is forced to the fixed trap vector (CS 000100 ->
        /// TRAP_SAM at 012545) at the next tick boundary. The REAL microcode then runs the
        /// whole trap pipeline: record collection, context triage, and either a local
        /// handler or the trap-shaped mailbox stop.
        /// </summary>
        /// <param name="trapNumber">
        /// The trap number (the status-register bit number, e.g. octal 46 = page fault).
        /// </param>
        public void RaiseTrap(int trapNumber)
        {
            Regs.IduSts = (Regs.IduSts & ~0xFFu) | (uint)(trapNumber & 0xFF);
            _pendingTrap = true;
        }

        /// <summary>
        /// Drops a pending trap and the MMS fault latches WITHOUT taking the trap - what a test bed
        /// does in place of the microcode trap path + SINTRAN page-in when it re-dispatches an
        /// instruction that faulted (EnterFrameRestartableUnderPagingTests: the frame page is mapped
        /// by the test, then the ENTS is restarted at its start). Diagnostic/test support only; the
        /// machine never calls it.
        /// </summary>
        public void ClearPendingTrapForRestart()
        {
            _pendingTrap = false;
            Regs.Access.DataMmsTrapPending = 0;
            Regs.Access.InstructionMmsTrapPending = 0;
            Regs.TrapP1 = 0;
        }

        /// <summary>
        /// Delivers a page-fault / protection-violation MMS fault the way the hardware does, so the
        /// real microcode's TRAP_SAM triage routes it as an MMS fault: AFLAG bit 8 (instruction) or
        /// bit 7 (data) set, the fault information code in IMM,STS / DMM,STS (bit 31 = fault, 0x40 =
        /// I-channel, bits 3-0 = the MMWHERE code - the macro CpuND500.MMU status-word shape, e.g.
        /// 0x8000004D for "zero PST entry on the instruction side"), and the faulting logical
        /// address in IMM,LA / DMM,LA. TRAP_SAM @012562-012572 tests those AFLAG bits, reads the
        /// status into SC14 and enters TRAP_DFC / TRAP_IFC; TRAP_IFC1 @012744 loads MIC,VECT from
        /// the code, TRAP_IFC2 @012757-012763 reads IMM,LA/PHYS/CAP/WR for the trap record, and the
        /// page-fault codes end at TRAP_PGF0 @013430 -> TRAP_PGF @013446 = "stop + swapper message".
        /// Without this (only the trap NUMBER set, ND5000UC run670) the triage took TRAP_NDF/TRAP_NIF,
        /// treated the fault as a numbered trap subject to the process's trap-enable word, and with
        /// TE = 0 reported "TRAP HANDLER MISSING" to SINTRAN instead of asking the swapper to page in.
        /// </summary>
        public void RaiseMmsFault(in MmsResult fault, bool isInstruction, uint logicalAddress, bool isWrite = false)
        {
            uint sts = 0x80000000u | (isInstruction ? 0x40u : 0u) | (fault.FaultCode & MmsUnit.FaultCodeMask);
            // THE WHOLE FAULT LATCH SET, not just STS and LA (ND5000UC run676, 2026-09-09). TRAP_IFC2
            // 012757-012761 reads IMM,LA -> SC13, IMM,PHYS -> SC5, IMM,CAP -> SC6 (TRAP_DFC the DMM
            // twins), TRAP_TO_SRF parks them, and TRAP_GEN4C 013576-013604 writes them into the stop
            // record: LA at halfword 15-16, CAP (halfword) at 17, STS at 18-19. SINTRAN's page-fault
            // path copies halfword 17 into the swapper's work order as the segment to page in; the
            // swapper's own check (SWAPPER-K01 1000042246-1000042301) answers 2067B "illegal physical
            // segment number" for 0 - which is what the microword round produced while only STS and LA
            // were latched. Register indices per the DMM/IMM latch order: 2 LA, 3 WR, 4 CAP, 10 PHYS, 11 STS.
            uint[] mm = isInstruction ? Regs.Imm : Regs.Dmm;
            mm[11] = sts;
            mm[2] = logicalAddress;
            mm[3] = isWrite ? 1u : 0u;
            mm[4] = fault.Capability;
            mm[10] = fault.Psn;
            if (isInstruction)
            {
                Regs.Access.InstructionMmsTrapPending = 1;
            }
            else
            {
                Regs.Access.DataMmsTrapPending = 1;
                // A DATA fault lands in the MIDDLE of an instruction: the fetch pointer P is already
                // past its operands, but the instruction must be RESTARTED after the page-in, so the
                // trap record / stop message / saved context need its START. Arm the two-deep
                // A,IAC,P port (Registers.TrapP1): Npc is the start of the instruction in flight
                // (set at dispatch, FetchAndDispatch). The instruction-side fault needs nothing:
                // FetchAndDispatch puts P back to the faulting fetch address itself.
                Regs.TrapP1 = Regs.Npc;
                Regs.TrapP1Armed = true;
                Regs.TrapP1Reads = 0;
            }
            RaiseTrap(fault.Kind == MmsFaultKind.ProtectionViolation ? MmsUnit.TrapProtectionViolation : MmsUnit.TrapPageFault);
        }

        /// <summary>
        /// Delivers an INDIRECT-CAPABILITY MMS fault the way the hardware does, so the real
        /// microcode's own dispatcher routes it to <c>CALL_MON</c> or <c>CALL_DOM</c>.
        /// </summary>
        /// <param name="kind">
        /// Which indirect kind the walk produced - other-machine (fault code 6) or within-machine
        /// (code 7).
        /// </param>
        /// <param name="isInstruction">
        /// True for an instruction-side fault (AFLAG bit 8 + <c>A,IMM,STS</c>), false for a
        /// data-side one (AFLAG bit 7 + <c>A,DMM,STS</c>).
        /// </param>
        /// <remarks>
        /// <para><b>Why this is not just <see cref="RaiseTrap"/></b></para>
        /// <c>TRAP_SAM</c> does not read a trap NUMBER to find a monitor call. It triages the fault
        /// SOURCE from AFLAG and then reads the matching MMU status register, masking the low 4
        /// bits as the fault code:
        /// <code>
        /// 012563  ALU,AND A,BM07 B,SC13    ; AFLAG bit 7 -> data side -> A,DMM,STS -> TRAP_DFC
        /// 012570  ALU,AND A,BM10 B,SC13    ; AFLAG bit 8 -> instr side -> A,IMM,STS -> TRAP_IFC
        /// 012566/012571  SC7 := BM04-1     ; = 0x0F, so the code is the low 4 bits
        /// 012743  TRAP_IFC  SC3 := SC14 AND SC7
        /// 012740  TRAP_MONC compares SC3 against 6 then 7
        /// </code>
        /// So delivery needs BOTH halves - the AFLAG source bit and the code in the right status
        /// register. Setting only the trap number leaves the triage with nothing to find.
        /// <c>A,IMM,STS</c> is operand select 91 (<c>Regs.Imm[11]</c>) and <c>A,DMM,STS</c> is 75
        /// (<c>Regs.Dmm[11]</c>).
        /// <para>
        /// Verified end to end in <c>TrapMoncDispatchTests</c>: this delivery walks
        /// trap vector -&gt; <c>TRAP_SAM</c> -&gt; <c>TRAP_IFC</c> -&gt; <c>TRAP_MONC</c> -&gt;
        /// <c>CALL_MON</c> for code 6, and to <c>CALL_DOM</c> for code 7.
        /// </para>
        /// The trap number still goes in, because <c>TRAP_SAM</c> reads <c>A,IDU,STS</c> at 012553
        /// for the trap record; PV is the number the other two cores use for an indirect capability
        /// reached on a plain access.
        /// </remarks>
        public void RaiseIndirectCapabilityFault(MmsFaultKind kind, bool isInstruction)
        {
            uint code = kind == MmsFaultKind.IndirectOtherMachine
                ? MmsUnit.FaultCodeIndirectOtherMachine
                : MmsUnit.FaultCodeIndirectWithinMachine;

            if (isInstruction)
            {
                Regs.Imm[11] = (Regs.Imm[11] & ~MmsUnit.FaultCodeMask) | code;
                Regs.Access.InstructionMmsTrapPending = 1;
            }
            else
            {
                Regs.Dmm[11] = (Regs.Dmm[11] & ~MmsUnit.FaultCodeMask) | code;
                Regs.Access.DataMmsTrapPending = 1;
            }

            RaiseTrap(MmsUnit.TrapProtectionViolation);
        }

        /// <summary>
        /// Turns on MMS translation of the INSTRUCTION FETCH path, using the supplied table bases and
        /// domain as a stable snapshot (see the _mms field notes on why the bases are snapshotted and
        /// not read live). While enabled, every P-relative read (opcode bytes, two-byte prefixes, and
        /// inline/direct literal operands) is translated capability -> PST -> PTE; a walk fault raises
        /// the corresponding CPU trap (PGF octal 46 / PV octal 44). Data accesses are unaffected.
        /// </summary>
        /// <param name="pstBase">Guest byte address of PST[0] (= the MM,PSTP latch &lt;&lt; PageShift).</param>
        /// <param name="pcbBase">Guest byte address of PCB[0]/domain-0 (= CED_TO_DIT pcb_base).</param>
        /// <param name="domain">The current executing domain (CED) selecting the PCB.</param>
        public void EnableProgramMms(uint pstBase, uint pcbBase, uint domain)
        {
            _mms.PstBase = pstBase;
            _mms.PcbBase = pcbBase;
            _mms.Enabled = true;
            _mmsDomain = domain;
            _programMmsEnabled = true;
            Regs.MmsRootsDirty = false;
        }

        /// <summary>
        /// Re-derives the translation bases from the live MM latches when the microcode has
        /// rewritten one of the roots since the last derivation (<see cref="Registers.MmsRootsDirty"/>).
        /// Called on the fetch and data paths only while program-MMS is enabled, so every
        /// MMS-disabled path stays byte-for-byte unchanged. This is what makes a CNTXTLOAD for a
        /// SECOND process (NEW_PS_1 @015043 MM,PS := its process segment, NEW_CED @015054 MM,DOM)
        /// take effect: before 2026-09-08 the bases snapshotted at the swapper's first fetch were kept
        /// for the rest of the run, so the user process started by `run` fetched 0x08000004 through
        /// the SWAPPER's capability table (ND5000UC run660).
        /// </summary>
        private void RederiveMmsRootsIfDirty(IMicroMemory memory)
        {
            if (Regs.MmsRootsDirty && _programMmsEnabled)
            {
                EnableProgramMmsFromLatches(memory);
            }
        }

        /// <summary>
        /// Convenience enable that DERIVES the MMS bases from the currently-latched roots:
        /// PstBase = Imm[0] (MM,PSTP) &lt;&lt; PageShift, domain = Imm[7] (MM,DOM), and the capability/DIT
        /// base by RESOLVING the process-segment register MM,PS (Imm[5]) through the PST.
        /// <para>
        /// ROOT-CAUSE FIX (2026-08-18): per ND-05.020.01 ch.6 Figure 31 the domain's capability tables
        /// live ON the process segment named by the PS register (PS is itself a physical segment resolved
        /// through the PST). The OLD derivation used a FLAT <c>pcb_base = Dpa - domain*256 - 0x80</c>
        /// (inherited from the nd500x/NDIX port, which hardcodes DITBASE and never resolves PS). On the
        /// live SINTRAN swapper that read capabilities from physical page 0 and picked program_cap[seg1]
        /// = 1 -&gt; the DATA/system-table PST entry (page 0x53, empty of code) instead of 2 -&gt; the code
        /// (pages 0xE9..), stalling the first fetch with "opcode 0". Resolving PS puts the capability base
        /// on the real DIT (process segment 3 = phys page 0xE8 in that boot), where program_cap[seg1] = 2.
        /// </para>
        /// Call this at the point a real context has just been loaded and the latches are valid (the boot
        /// probe / auto-enable calls it at the swapper's first virtual fetch).
        /// </summary>
        public void EnableProgramMmsFromLatches(IMicroMemory memory)
        {
            uint domain = Regs.Imm[7];
            uint pstBase = Regs.Imm[0] << MmsUnit.PageShift;
            // PstBase must be live before we walk the PST to resolve the process segment.
            _mms.PstBase = pstBase;
            // Capability/DIT base = the PROCESS SEGMENT (MM,PS = Imm[5]) resolved through the PST.
            uint processSegment = Regs.Imm[5];
            uint pcbBase = _mms.ResolvePhysicalSegmentBase(memory, processSegment);
            EnableProgramMms(pstBase, pcbBase, domain);
        }

        /// <summary>
        /// Translates a virtual address for INSPECTION - never traps, never raises a fault, never
        /// throws. The microword counterpart of <c>CpuND500.TryTranslateForInspection</c>.
        /// </summary>
        /// <param name="virtualAddress">
        /// The segment-based virtual address to resolve.
        /// </param>
        /// <param name="isInstruction">
        /// True to walk the PROGRAM capability table (pcb_pc), false for the DATA table (pcb_dc).
        /// </param>
        /// <param name="physical">
        /// The resolved physical byte address, or 0 when the address does not translate.
        /// </param>
        /// <returns>
        /// True when translation succeeded and <paramref name="physical"/> is usable.
        /// </returns>
        /// <remarks>
        /// <para><b>Why a harness needs this, measured 2026-09-07</b></para>
        /// A probe that reads a swapper address RAW off <see cref="Memory"/> finds nothing: the
        /// backing is an MPM window plus a small local array, and a segment-based address like
        /// <c>0x08008255</c> lies in neither, so the read throws rather than returning data. The
        /// swapper's own accesses work because <see cref="ReadProgram"/> enables program-MMS and the
        /// access is TRANSLATED into the window first.
        /// <para>
        /// So an inspector must translate exactly as the CPU does, and this is the only way to do
        /// that from outside - <c>_mms</c> is private. Without it, swapper memory is readable on the
        /// macro round and unreadable on the microword round, which is the round-specific blindness
        /// that has repeatedly turned "the probe saw nothing" into a false claim about the machine.
        /// </para>
        /// <para>
        /// Returns false rather than throwing when program-MMS is not enabled, when no memory is
        /// attached, or when the walk faults - an inspector must never disturb the run.
        /// </para>
        /// </remarks>
        public bool TryTranslateForInspection(uint virtualAddress, bool isInstruction, out uint physical)
        {
            physical = 0;

            if (!_programMmsEnabled || Memory == null)
            {
                return false;
            }

            try
            {
                // Same bases the next fetch will use: a context load since the last derivation is
                // honoured here too, otherwise an inspector maps through the PREVIOUS process.
                RederiveMmsRootsIfDirty(Memory);
                MmsResult r = _mms.Translate(Memory, virtualAddress, _mmsDomain, isWrite: false, isInstruction);
                if (!r.Success)
                {
                    return false;
                }
                physical = r.PhysicalAddress;
                return true;
            }
            catch (System.Exception)
            {
                // An inspector must never disturb the run it is inspecting.
                return false;
            }
        }

        /// <summary>
        /// Diagnostic: the current process segment (MM,PS = Imm[5]) resolved through the PST
        /// (MM,PSTP = Imm[0]) and the DIT bytes TRAPSET / CED_TO_DIT read from it - offsets
        /// 0x80..0xFF of its page 0 (0x80 = CED_TO_DIT's DPA for CED 0; +0x16/+0x26/+0x3B feed
        /// the trap-enable word TE, +0x48 is pcb_pia). Added 2026-09-08 (ND5000UC run670): the
        /// microcode composed TE = 0 for the process SINTRAN's `run` started, so its page fault
        /// was routed as a "trap handler missing" stop instead of a swapper page-in; the bytes
        /// name whether the DIT was empty or mis-resolved.
        /// </summary>
        public string DescribeProcessSegmentDit()
        {
            try
            {
                IMicroMemory memory = RequireMemory();
                uint ps = Regs.Imm[5];
                uint pstBase = Regs.Imm[0] << MmsUnit.PageShift;
                uint pste = memory.Read(pstBase + ps * MmsUnit.EntrySize, (int)MmsUnit.EntrySize);
                uint saved = _mms.PstBase;
                _mms.PstBase = pstBase;
                uint segBase = _mms.ResolvePhysicalSegmentBase(memory, ps);
                _mms.PstBase = saved;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append($"DIT: MM,PS={ps} PSTP=0x{pstBase:X6} PST[PS]=0x{pste:X8} segBase=0x{segBase:X6} MM,DOM={Regs.Imm[7]} TE(mic)=0x{Regs.MicTe:X8} TE(idu)=0x{Regs.IduTe:X8} bytes[0x80..0xFF]=");
                for (uint i = 0; i < 128; i++)
                {
                    if (i % 16 == 0) sb.Append(' ');
                    sb.Append(memory.Read(segBase + 0x80u + i, 1).ToString("X2"));
                }
                return sb.ToString();
            }
            catch (System.Exception ex)
            {
                return $"DIT: (unavailable: {ex.GetType().Name})";
            }
        }

        /// <summary>Turns program-MMS translation back off (fetch reverts to identity/physical).</summary>
        public void DisableProgramMms()
        {
            _mms.Enabled = false;
            _programMmsEnabled = false;
        }

        /// <summary>True while instruction-fetch MMS translation is active.</summary>
        public bool ProgramMmsEnabled => _programMmsEnabled;

        /// <summary>
        /// The RUNNING process's activation-message address as the microcode holds it: SRF cell
        /// <c>ADR_MESS = 0o2000</c> (= 0x400), written <c>RF1 := message address</c> at MSG_LINK7
        /// (0o15176) and read back at MSG_END (0o17414) to answer the MON in place. This is a Port-B
        /// VIEW byte offset (0-based into the 5MPM window, e.g. 0x8D30); the transport converts it to
        /// the host's mailbox byte address via <c>ResolveMailboxLink</c> (base + offset). Masked to 24
        /// bits to match the microcode's own <c>&amp; 0xFFFFFF</c> link handling.
        /// <para>
        /// [2026-08-20] The MON-call transport bridge answers the swapper's OWN message here: in the
        /// microword lane the microcode's IDLE poll claims the start message itself, so the servicer's
        /// tracked ActiveProcessMessageAddress stays 0 and the MON stop was declined ("no active process
        /// message"). srf[ADR_MESS] is the authoritative source of which message to answer.
        /// </para>
        /// </summary>
        public uint ActiveMessageView => Regs.Srf[0x400] & 0xFFFFFFu;

        /// <summary>
        /// Reads <paramref name="width"/> big-endian bytes from the INSTRUCTION stream at the virtual
        /// program address <paramref name="programVirtual"/>. When program-MMS is enabled the address
        /// is translated capability -> PST -> PTE first; otherwise it is a plain physical read (today's
        /// behaviour, so every MMS-disabled path is byte-for-byte unchanged). On a translation fault
        /// the matching CPU trap is raised and 0 is returned so the caller does not index out of range
        /// - the pending trap supersedes the half-decoded word at the next Tick boundary.
        /// </summary>
        private uint ReadProgram(IMicroMemory memory, uint programVirtual, int width)
        {
            // AUTO-ENABLE [D heuristic trigger, stands in for the real PMON microword until pinned]:
            // the first time the CPU fetches a genuinely VIRTUAL program address (segment field bits
            // 31-27 non-zero, e.g. the swapper's 0x08000004) AND a context has already latched the PST
            // root (Imm[0] = MM,PSTP != 0), snapshot the bases from the live latches and turn
            // translation on. This self-configures at exactly the fetch that used to crash with
            // IndexOutOfRange, needs no external poke, and cannot fire on the existing suite: every
            // MMS-disabled path either fetches at a segment-0 physical address (>>27 == 0) or never
            // latches a PSTP (Imm[0] == 0). A real segment-0 VIRTUAL fetch would NOT auto-enable here -
            // that gap is [OPEN] pending the faithful PMON-equivalent enable signal.
            if (!_programMmsEnabled && Regs.Imm[0] != 0 && (programVirtual >> 27) != 0)
            {
                EnableProgramMmsFromLatches(memory);
            }

            if (!_programMmsEnabled)
            {
                return memory.Read(programVirtual, width);
            }

            // A context load for another process rewrote MM,PS / MM,DOM / MM,PSTP: walk THAT
            // process's tables from here on (see RederiveMmsRootsIfDirty).
            RederiveMmsRootsIfDirty(memory);

            // Instruction fetch: isWrite=false, isInstruction=true (uses pcb_pc + the indirect check).
            MmsResult r = _mms.Translate(memory, programVirtual, _mmsDomain, isWrite: false, isInstruction: true);
            if (r.Success)
            {
                return memory.Read(r.PhysicalAddress, width);
            }

            // A fetch that lands on an INDIRECT (inter-domain call) segment is a CALL, not a plain
            // fetch, and the hardware hands it to the microcode as an MMU FAULT CODE - 6 for a
            // target on another machine (the monitor call), 7 for one in this machine.
            //
            // This used to raise a PAGE FAULT for both, marked [OPEN], because the seg-31 MON CALL
            // is resolved in C# at CallG1 before the target is ever fetched, so the case looked
            // unreachable. Delivering it properly is what lets the REAL microcode take the call:
            // TRAP_SAM triages the source from AFLAG, reads the matching MMU status register and
            // dispatches at TRAP_MONC (0o12740) to CALL_MON (0o3744) or CALL_DOM (0o4020).
            // Verified end to end in TrapMoncDispatchTests.
            if (r.Kind == MmsFaultKind.IndirectOtherMachine
                || r.Kind == MmsFaultKind.IndirectWithinMachine)
            {
                RaiseIndirectCapabilityFault(r.Kind, isInstruction: true);
                return 0;
            }

            RaiseMmsFault(in r, isInstruction: true, programVirtual);
            return 0;
        }

        /// <summary>
        /// DATA-side MMS translation, the counterpart of <see cref="ReadProgram"/> for data accesses.
        /// Translates a DOM-mapped (virtual) data address through the DATA capability (DIT+0x40) when
        /// program-MMS is enabled. Only the domain-mapped memory ops translate - READ(15)/RD,DOM(13)/
        /// RD,PX(11) and WRITE(7)/WR,DOM(5); POF(9/2) and PHYS(12/4) stay physical (that is the
        /// mailbox-&gt;5MPM and RIOM-&gt;ND-100 seam), and ADOM(14/6) stays physical too (a distinct
        /// alternative-domain address space, its own step). Gated on <c>_programMmsEnabled</c> AND on a
        /// genuinely virtual address (segment field != 0), exactly like the fetch path, so every existing
        /// physical / mailbox / boot test is byte-for-byte unchanged (they never enable program-MMS, or
        /// access segment-0 physical cells). On a fault, raises PGF/PV and returns 0 so the caller does a
        /// harmless physical read while the pending trap supersedes at the next Tick boundary.
        /// [2026-08-18 data-side MMS, plan 6.2b - the boundary after the swapper fetch fix landed.]
        /// </summary>
        private uint ResolveDataAddress(uint virtualAddress, int memOp, bool isWrite)
        {
            uint resolved = ResolveDataAddressCore(virtualAddress, memOp, isWrite);
            if (DataResolveHi > DataResolveLo && Regs.P >= DataResolveLo && Regs.P < DataResolveHi
                && (!DataResolvePhysOnly || memOp == 12 || memOp == 4)
                && DataResolveLog.Count < DataResolveLogCap)
            {
                // Include B (frame base - is the swapper's stack mis-based low?) and the last D,SPEC,MOD
                // write (the MODUS/DMOF state - is a physical/alternate-domain mode active at this read?).
                DataResolveLog.Add($"P=0x{Regs.P:X8} va=0x{virtualAddress:X8} memOp={memOp} wr={(isWrite ? 1 : 0)} => phys=0x{resolved:X8} B=0x{Regs.B:X8} MOD=0x{Regs.Access.LastModWrite:X8}");
            }
            return resolved;
        }

        private uint ResolveDataAddressCore(uint virtualAddress, int memOp, bool isWrite)
        {
            // ★ DIT PROCESS-SEGMENT-BASE FIX (2026-08-19): the CED_TO_DIT RD,PHYS reads (pcb_pia @DIT+0x48,
            // and the trap-enable/limit bytes at +0x16/+0x26/+0x3B) are OFFSETS INTO THE PROCESS SEGMENT,
            // NOT absolute physical addresses. Per ND-05.009.4 §"Process Segment" (L1256) + ND-05.020.01
            // Fig 31, the DIT physical address is (PST[MM,PS].page << 11) + CED*256 + off. The B30 microcode
            // (CED_TO_DIT 0o12043 `DPA := BM07(0x80)+Q`, Q=CED*256; read 0o15075 MARG=0x48) computes ONLY the
            // low offset, and on real hardware that offset is read RELATIVE to the process segment. Our model
            // read it absolutely, so pcb_pia came from flat physical 0xC8 (=0, the mailbox page) instead of
            // the real DIT on the process segment (ram 0x4940C8 = 1) -> PIA(macrostatus bit1)=0 -> the
            // swapper's first privileged `dctsb` ILLEG-traps to microword DUMMY and hangs. Root-caused
            // 2026-08-19 by boot dump bootprobe-DITcompare.log (flat 0x4200C8=0x00 vs process-seg 0x4940C8=0x01).
            // Add the process-segment physical base (the SAME base MmsUnit resolves for the capabilities).
            // TIGHT GATE so nothing else moves: only RD,PHYS (memOp 12) at a LOW offset (< one page = the DIT
            // region) with a valid MM,PSTP latch and a resolvable process segment. The mailbox/5MPM seam uses
            // RD,POF (memOp 9), NOT RD,PHYS, so it is untouched; the ABSOLUTE RD,PHYS reads CNTXTLOAD also does
            // (register block @ND-500 phys 0x2A000, PST @0x3A000) are far above the DIT ceiling, so they stay
            // absolute. Resolve the base from the LIVE latches so it works even at the initial context-load
            // PIA-derive (before program-MMS auto-enables): PstBase = MM,PSTP<<PageShift, then walk PST[MM,PS].
            // ★ GENERALISED 2026-09-08 (ND5000UC run670): RD,PHYS (12) and WR,PHYS (4) are the
            // hardware's "physical segment address translation" (RPHS/WPHS memory references,
            // ND-05.020.01): the address is an OFFSET within the physical segment held in the
            // MM,PHS register, walked through the PST with the page indices taken from the offset.
            // The microcode keeps PHS current itself: NEW_PS_1 @015044 `MM,PHS := PS` at every
            // context load (so TRAPSET's DIT reads at 0x96/0xA6/0xBB/0xC8 hit the NEW process's
            // segment), the trap paths @013611/013726/013731 `MM,PHS := DMM,PS`, and the RPHS/WPHS
            // instructions @010671/010576 `DMM,PHS := X4 & 0o17777` (I4 = the physical segment
            // number, ND-05.009.4 §16.31/16.32) before their RD,PHYS/WR,PHYS copy loops.
            // The earlier narrow fix resolved RD,PHYS below one page against MM,PS only: reads of
            // ANOTHER segment's page (RPHS) and every WR,PHYS (WPHS - how the swapper builds a new
            // process's DIT) stayed flat-physical, so the process SINTRAN's `run` started had an
            // all-zero DIT, TRAPSET composed TE = 0 and its page fault became TRAP HANDLER MISSING.
            // (The reference's "DIT trap-enable block at physical 0x96..0xC4" was this very defect
            // observed from the memory side.) With data paging off (MOD bit 2 POND clear) or no PST
            // root latched the address is physical as before; PHS = 0 is kept physical too [D -
            // PST[0] is never a mapped segment on this bed; 017736 sets PHS := 0 at init].
            if (memOp == 12 || memOp == 4)
            {
                uint phs = Regs.Dmm[6] & 0x1FFFu;
                if (phs != 0 && (Regs.Mod & ModPondBit) != 0 && Regs.Imm[0] != 0)
                {
                    _mms.PstBase = Regs.Imm[0] << MmsUnit.PageShift;
                    MmsResult r = _mms.TranslatePhysicalSegment(RequireMemory(), phs, virtualAddress, isWrite);
                    if (r.Success)
                    {
                        return r.PhysicalAddress;
                    }
                    RaiseMmsFault(in r, isInstruction: false, virtualAddress, isWrite);
                    return 0;
                }
                return virtualAddress;
            }

            // DATA MAPPING IS A MODE, NOT A SEGMENT NUMBER (rung 14, 2026-09-09). This used to return
            // every segment-0 address untranslated ("a segment-0 physical cell"), which is how the
            // swapper reaches physical memory - but the swapper does that under DMOF (modus POND
            // clear), and a user process's segment 0 is an ordinary mapped segment: CPU-STAT's stack is
            // logical segment 0 -> data capability 0xC00D -> PSN 13. With the segment-number gate its
            // stack fill wrote 0xF0F0F0F0 over PHYSICAL 0x8DB4/0x8E30/0x2A100 (the mailbox and the
            // swapper's context block) and SINTRAN halted in ERRFATAL (ND5000UC run688/692; the
            // capability itself had landed at DIT+0x40, RAM-watch writers #37/#38). The functional
            // CpuND500 keeps one dataMMUEnabled switch toggled by DMON/DMOF (CpuND500.MMU.cs) and
            // translates every data address while it is on; the same switch here is modus bit 2.
            if (!DataMappingOn)
            {
                return virtualAddress;
            }

            bool domMapped = isWrite
                ? (memOp == 7 || memOp == 5)                    // WRITE / WR,DOM
                : (memOp == 15 || memOp == 13 || memOp == 11);  // READ / RD,DOM / RD,PX
            if (!domMapped)
            {
                return virtualAddress;                          // POF/PHYS/ADOM: keep physical, as before
            }

            return TranslateData(virtualAddress, isWrite);
        }

        // (The one-page DIT ceiling of the 2026-08-19 RD,PHYS fix is gone: RD,PHYS/WR,PHYS now
        // translate through MM,PHS for any offset - see ResolveDataAddressCore.)

        /// <summary>
        /// Translates a DOM-mapped VIRTUAL data address through the DATA capability
        /// (<c>MmsUnit.Translate</c>, isInstruction=false), the shared core used by BOTH the memory-op
        /// switch (via <see cref="ResolveDataAddress"/>) AND the operand-decode / stack-frame / OR-store
        /// sites that read or write the process's own data segment directly (the ENTER stack-demand
        /// operand, the local-indirect / post-indexed-indirect pointer fetch, the CALL/RET frame
        /// linkage, and the deferred/first-operand stores). Those sites carry no memory-op code - they
        /// are inherently domain-mapped data accesses on the running process's stack/operands - so they
        /// call this directly rather than through the memOp-aware wrapper.
        /// <para>
        /// Gated on <c>_programMmsEnabled</c> AND a genuinely virtual address (segment field bits 31-27
        /// != 0), exactly like the fetch path: with MMS off, or on a segment-0 physical cell, the address
        /// is returned unchanged, so every existing physical / mailbox / boot / oracle test is
        /// byte-for-byte unchanged (none enables program-MMS while touching a seg!=0 address). On a fault
        /// this raises PGF/PV and returns 0 so the caller does a harmless in-bounds read/write while the
        /// pending trap supersedes at the next Tick boundary. [2026-08-18 data-path coverage, plan 6.2c -
        /// the boundary after the memory-op-switch data-side fix (6.2b) landed; the swapper's operand and
        /// stack accesses are the next set of virtual data addresses that used to OOB physically.]
        /// </para>
        /// </summary>
        private uint TranslateData(uint virtualAddress, bool isWrite)
        {
            if (!DataMappingOn)   // see ResolveDataAddressCore: a mode (modus POND), not "segment != 0"
            {
                return virtualAddress;
            }

            RederiveMmsRootsIfDirty(RequireMemory());
            MmsResult r = _mms.Translate(RequireMemory(), virtualAddress, _mmsDomain, isWrite, isInstruction: false);
            if (r.Success)
            {
                return r.PhysicalAddress;
            }

            // No indirect-capability case here BY CONSTRUCTION: "indirect" is a PROGRAM-capability
            // concept only. Bit 15 of a DATA capability is DC_WRP (write permit), so MmsUnit's
            // indirect test sits under `if (isInstruction)` and this walk can only return None,
            // PageFault or ProtectionViolation. If that ever changes, the two indirect kinds must
            // be routed through RaiseIndirectCapabilityFault(..., isInstruction: false) - which
            // sets AFLAG bit 7 and A,DMM,STS - and NOT be folded into the page fault below.
            RaiseMmsFault(in r, isInstruction: false, virtualAddress, isWrite);
            return 0;
        }

        /// <summary>
        /// Translates a PROCESS (macro) virtual DATA address to a physical address for an EXTERNAL
        /// caller - the MON-call transport bridge (<c>Nd5000CpuProcessBridge</c>) - that must read or
        /// write the parked process's operand cells WITHOUT executing a microword, so it must NOT raise
        /// a CPU trap. Mirrors the data-read gate of <see cref="ResolveDataAddress"/> /
        /// <see cref="TranslateData"/>: identity when program-MMS is off or the address is a segment-0
        /// physical cell (the mailbox / RIOM / 5MPM seam); otherwise walks the DATA capability
        /// (isInstruction = false) using the parked process's still-latched MMS roots.
        /// <para>
        /// [2026-08-20 MON-arg translation] Root cause of the seg-1 IndexOutOfRange at Mpc 0o646:
        /// the bridge's <c>OnMonitorCall</c> read the MON argument VALUES, and <c>ApplyWriteBack</c>
        /// wrote the output params, at the RAW operand effective addresses (virtual seg-1 addresses like
        /// 0x08023D6C) - indexing the shared DeviceRAM out of bounds. The real B30 microcode reads each
        /// arg via a TRANSLATED data access (CALL_MON `SC2 := mem[SPEC,DACR]`, ND5000-DOM-LOAD-MONCALL
        /// reference §2.3) and writes them back through the DAC on 3MONCO restart. This gives the
        /// transport the same translation the microword data path uses, so the arg EAs stay VIRTUAL in
        /// the message (faithful to the microcode) while the actual memory touch lands on the real cell.
        /// </para>
        /// Returns <c>false</c> - so the caller SKIPS the access (reads 0 / does not write) rather than
        /// touching a bogus cell - when the address is unmapped, faults, or the walk would index out of
        /// range (the walk reads guest page tables and a garbage PFN can itself go OOB; on this transport
        /// boundary we must never let that escape onto the machine clock thread).
        /// </summary>
        /// <param name="virtualAddress">The process virtual data address (an operand EA).</param>
        /// <param name="isWrite">True for a write-back access (drives the DC_WRP protection check).</param>
        /// <param name="physical">The resolved physical address when the method returns <c>true</c>.</param>
        /// <returns><c>true</c> and a valid <paramref name="physical"/> on success; otherwise <c>false</c>.</returns>
        public bool TryTranslateProcessData(uint virtualAddress, bool isWrite, out uint physical)
        {
            // Identity when program-MMS is not running or the address is a segment-0 physical cell -
            // exactly the ResolveDataAddress gate, so the mailbox / 5MPM seam is untouched.
            if (!DataMappingOn)   // rung 14: data mapping is the modus POND mode, not "segment != 0"
            {
                physical = virtualAddress;
                return true;
            }

            try
            {
                // The bridge reads MON arguments through here: they belong to the process that made
                // the call, so a context load since the last derivation must be honoured first.
                RederiveMmsRootsIfDirty(RequireMemory());
                MmsResult r = _mms.Translate(RequireMemory(), virtualAddress, _mmsDomain, isWrite, isInstruction: false);
                if (r.Success)
                {
                    physical = r.PhysicalAddress;
                    return true;
                }
            }
            catch (IndexOutOfRangeException)
            {
                // A garbage PFN in the guest page tables made the walk itself index out of range. On
                // this transport boundary that is "unmapped", not a crash - fall through to false.
            }

            physical = 0;
            return false;
        }

        /// <summary>
        /// Reads a 4-byte stack-frame word at the VIRTUAL <paramref name="frameAddr"/> (B-relative
        /// PREVB/RETA/SP fields), translating through the DATA capability when program-MMS is running.
        /// The CALL/RET stand-ins access the running process's own stack, which is a virtual data
        /// address once the swapper is executing under MMS; with MMS off this is a plain physical read,
        /// so the existing CALL/ENTER/RET oracle tests are byte-for-byte unchanged. [data-path 2026-08-18]
        /// </summary>
        private uint FrameRead(IMicroMemory memory, uint frameAddr)
            => memory.Read(TranslateData(frameAddr, isWrite: false), 4);

        /// <summary>
        /// Writes a 4-byte stack-frame word at the VIRTUAL <paramref name="frameAddr"/>, translating
        /// through the DATA capability when program-MMS is running (identity when off / segment-0).
        /// Counterpart of <see cref="FrameRead"/> for the frame-establishment writes. [data-path 2026-08-18]
        /// </summary>
        private void FrameWrite(IMicroMemory memory, uint frameAddr, uint value)
            => memory.Write(TranslateData(frameAddr, isWrite: true), 4, value);

        /// <summary>
        /// Creates the microengine with an empty control store.
        /// </summary>
        public CpuND5000UC()
        {
            Cs = new ControlStore();
            Cache = new MicrowordCache(Cs);
        }

        /// <summary>
        /// Creates a microengine that SHARES an already-loaded, already-decoded control store
        /// and microword cache instead of allocating and decoding its own.
        /// </summary>
        /// <remarks>
        /// Intended for mass differential harnesses (e.g. the 24k-vector JSON sweep) that spin up
        /// one fresh CPU per test vector. Decoding the 16384-word control store per instance
        /// (~2 MB of <see cref="Microword"/> structs, decoded twice - once in the cache ctor, once
        /// on <see cref="ControlStore.LoadImage(System.ReadOnlySpan{byte})"/>) is the dominant
        /// allocation; multiplied by ~24000 vectors it thrashes the GC hard enough to OOM a shared
        /// build box. The decoded store is IMMUTABLE for macro-instruction execution (only the ACCP
        /// LOCSD microcode-load path writes it, which these vectors never take), so it is safe to
        /// share one instance across every vector. All MUTABLE state (registers, SRF, status,
        /// sequencer, memory, internal latches) still lives on the per-vector instance, so each
        /// vector keeps clean, isolated execution state.
        /// </remarks>
        /// <param name="sharedCs">The loaded control store to share (never written by this CPU).</param>
        /// <param name="sharedCache">The decoded microword cache over <paramref name="sharedCs"/>.</param>
        public CpuND5000UC(ControlStore sharedCs, MicrowordCache sharedCache)
        {
            Cs = sharedCs;
            Cache = sharedCache;
        }

        // ── Macro-instruction P-trace ring [2026-08-20, root-cause the swapper cold-start path].
        // When DebugPTraceEnabled, record the macro P at each instruction-fetch boundary into a ring
        // buffer so a harness can dump the EXACT control-flow path leading up to a fault (e.g. the
        // swapper's cold-start route into its page-frame allocator). Ground truth, not inference.
        // Null cost when disabled. Read DebugPTraceRing[(DebugPTraceCount-N .. DebugPTraceCount) & mask].
        /// <summary>When true, record the macro P at each instruction-fetch boundary into <see cref="DebugPTraceRing"/>.</summary>
        public bool DebugPTraceEnabled;
        /// <summary>Ring buffer of macro P values captured at instruction-fetch boundaries (see <see cref="DebugPTraceEnabled"/>).</summary>
        public readonly uint[] DebugPTraceRing = new uint[8192];
        /// <summary>Total P-trace entries written; index the ring with (DebugPTraceCount-N .. DebugPTraceCount) &amp; mask.</summary>
        public long DebugPTraceCount;

        // ── Data-address RESOLVE trace [2026-08-20]. When P is in [DataResolveLo, DataResolveHi), log each
        // ResolveDataAddress call: the virtual address, the memOp, isWrite, AND the resolved physical - so a
        // harness sees exactly how the swapper's cold-start reads are addressed (flat vs process-seg vs DMOF/
        // ADOM) and which memOp resolves the resident-PTE read to the wrong cell. The leaf of the code-13 bug.
        /// <summary>Inclusive-low / exclusive-high macro-P window in which ResolveDataAddress calls are logged to <see cref="DataResolveLog"/>.</summary>
        public uint DataResolveLo, DataResolveHi;
        /// <summary>When true only the physical-segment memory ops (RD,PHYS 12 / WR,PHYS 4 - the RPHS/WPHS
        /// and MSG_PHYSRD/MSG_PHYSWR copy loops, resolved through MM,PHS) are logged, so a whole-run window
        /// does not fill the log with ordinary loads. [rung 14, 2026-09-09]</summary>
        public bool DataResolvePhysOnly;
        /// <summary>Entries kept in <see cref="DataResolveLog"/> (the first ones win). Default 150.</summary>
        public int DataResolveLogCap = 150;
        /// <summary>Captured data-address resolutions (virtual addr, memOp, isWrite, resolved physical) while P is in [DataResolveLo, DataResolveHi).</summary>
        public readonly System.Collections.Generic.List<string> DataResolveLog = new System.Collections.Generic.List<string>();

        /// <summary>
        /// Optional microword-by-microword state-change trace. Null (the default) means no tracing
        /// and costs one null test per Tick. See <see cref="MicroStateTrace"/> for what it records
        /// and - just as important - what it does NOT record.
        /// </summary>
        public MicroStateTrace? StateTrace;

        /// <summary>
        /// Rung-18 (2026-09-10): the pending-call (CALL-&gt;ENTS) state carried across a context switch,
        /// keyed by the process's context-block base address. Stashed at CNTXTSAVE+5 and restored at
        /// CNTXTLOAD1+1 (see <see cref="CsAddr.CntxtSaveDpaSet"/> / <see cref="CsAddr.CntxtLoadLRestored"/>).
        /// Without this, a process page-faulted at its callee's ENTS fetch loses PendingCallReturn across
        /// the swapper's save/restore and the resumed ENTS builds no frame (B stays stale) -&gt; 2067B.
        /// </summary>
        private readonly System.Collections.Generic.Dictionary<uint, (uint ret, uint argCount, uint[] argAddrs)>
            _pendingCallStashByBlock = new System.Collections.Generic.Dictionary<uint, (uint, uint, uint[])>();

        /// <summary>
        /// Runs the MEMORY phase of one microword: the OCA / latched-EA address selection, the
        /// READ into <c>Regs.Data</c>, and the deferral of a WRITE to the commit point after the
        /// compute body. Extracted verbatim from <see cref="Tick"/> so the EXUC sneak word can be
        /// given the same phase; nothing about the behaviour changed in the extraction.
        /// </summary>
        private void ExecuteMemoryPhase(in Microword word, out uint pendingWriteAddress,
            out int pendingWriteMemOp, out int pendingWriteWidth, out bool pendingWrite)
        {
            // Memory phase: a READ consumes the EA latched by the PREVIOUS word's ADACT
            // (the one-word pipeline latch, TICK-MODEL.md) and loads the DATA register.
            // A WRITE stores this word's ALU result, so it runs after the compute body
            // (see below). Identity address translation until the MMS lands (P6/G4).
            pendingWriteAddress = 0;   // VIRTUAL - translated at the commit point (see the WRITE case)
            pendingWriteMemOp = 0;
            pendingWriteWidth = 0;
            pendingWrite = false;
            if (word.MemOp != 0)
            {
                // OCA-controlled operand access: an entry-style word carrying ADACT with
                // AD_ARTI = 0 takes its EA from the DECODED OPERAND SPECIFIER in the same
                // cycle ("after fetch, OR-logic is done in the same cycle as reading/
                // writing", ND-05.022.1 section 4.2); register/constant operands perform
                // no memory access at all. Micro-controlled words (AD_ARTI = 1 ADACT, the
                // whole mailbox servicer) keep the one-word LatchedEa pipeline.
                bool ocaAccess = word.Adact != 0 && word.AdArti == 0;
                bool skipAccess = false;
                uint address = Regs.LatchedEa;
                // The same three descriptor-address words resolve their OWN address this cycle
                // rather than consuming the previous word's latch. Their address is AA,EAO +
                // AB,MARG and the word that seeds the output pointer from Regs.Data is the very
                // next one, so the read cannot be a cycle late - the latched value would be read
                // by a word that performs no memory operation at all and the address word would
                // never be fetched by anybody. SCOPED: applying this to every micro-controlled
                // ADACT was measured and regressed the sweep to match 75,521 (from 75,596).
                // [decimal descriptor address fetch 2026-09-22]
                if (IsDescriptorAddressFetch(in word))
                {
                    address = ComputeEffectiveAddress(in word);
                }
                // DAC-presented +4 address from the PREVIOUS word's AB,ADR+4 (the double-store
                // second half - see _dacPlus4Pending). Consumed before this word's own OCA
                // handling; the only setter is a WRITE-class OCA word whose successor carries no
                // ADACT, so nothing below re-derives the address.
                if (_dacPlus4Pending)
                {
                    address = _dacPlus4Address;
                    Regs.LatchedEa = _dacPlus4Address;
                    _dacPlus4Pending = false;
                }
                if (ocaAccess)
                {
                    EnsureOcaDecoded(EffectiveDataType(in word));
                    // PABABM (ND-05.020.01 §9.13 @8489) latches at ADACT. For an OCA-decoded
                    // operand the byte address comes straight from the operand specifier (no
                    // micro-level p=1/8 index scaling on this path), so BABM = 0 - i.e. A,PXBM
                    // isolates bit 0 of the loaded byte. This is EXACT for every non-indexed /
                    // non-post-indexed bit operand: the functional CpuND500 answer key sets
                    // BitPosition only when IsPostIndexed and 0 otherwise (Fetch.cs:302-315), and
                    // every golden vector that reaches A,PXBM uses a non-post-indexed address code
                    // (local/record/absolute/constant), so 0 matches the answer key bit-for-bit.
                    // RESOLVED 2026-09-08: a post-indexed p=1/8 BIT operand (LOCAL_PI/ABSOLUTE_PI/
                    // POINTER_PI + TYP,BI) IS decoded now - PostIndexedEa parks 7-(Xindex&7) in
                    // _ocaBitPos and the byte address is base + idx/8 - so the latch takes that
                    // value; every other operand form still latches 0. The swapper's fn-30B worker
                    // (`bi test $1000224770+`, W4 = a getbf bit index) is the first real user.
                    Regs.Pababm = (uint)_ocaBitPos;
                    if (Regs.OcaKind == 3)
                    {
                        // AB,ADR / AB,ADR+4 on an OCA-CONTROLLED word: the DAC is busy resolving the
                        // operand, and the microcode asks for a SECOND request derived from that same
                        // address. ND-05.022.1:1440 is explicit that this is the only way to do it:
                        // "when the DAC is busy with the calculation of an OCA-controlled memory
                        // request, and the microprogram wants to perform a new memory request in the
                        // next microinstruction ... Only AB,ADR, AB,ADR+4 and the AB,EA1DIR may be
                        // used and will cause the address to be presented by the DAC in the next
                        // cycle." AB encodings (MICROCODE-FIELDS.md): 1001 AB,ADR = "EAO", 1010
                        // AB,EA1DIR = "EA1", 1011 AB,ADR+4 = "PREVIOUS ADDRESS +4".
                        //
                        // This is how a STRING DESCRIPTOR is read. The descriptor is 8 bytes -
                        // {element count @+0, base address @+4} - and every SFILL/SMOVE entry word
                        // (0o1271/1273/1275/1277/1301) is exactly "ADACT AD_ARTI=0 MemOp=15 AB,ADR+4":
                        // an OCA read displaced by +4, i.e. fetch the BASE ADDRESS half. The next word
                        // (0o1272/1274/1276/1300/1302) then does "AA,DATA ... EA2SAVE", latching that
                        // value into EA2, and the fill loop addresses through EA2 + index*scale
                        // (0o7024: AA,EA2 + AB,IX2 SCAL=2).
                        //
                        // WITHOUT the +4 the read returns descriptor[+0] - the ELEMENT COUNT - which
                        // then lands in EA2 and becomes the fill BASE. That is the exact observed
                        // failure: a live swapper SFILL of count 2872 from base 0x0802624C instead
                        // filled 2872 words starting at 0x00000B38, and 0x0B38 IS 2872. It swept the
                        // emulated mailbox and stalled the ND-500 bring-up. All 168 STRING_sfill
                        // golden vectors failed for the same reason. [SFILL descriptor fix 2026-07-26]
                        // The PRIMARY OCA request reads the operand's OWN value from its effective
                        // address (OcaEa). For a string descriptor operand that is descriptor[+0] =
                        // the ELEMENT COUNT, which this word delivers via A,ALU,REG37 (ORA,OP ->
                        // Regs.Data -> SC3, the fill-count register). This is identical to any other
                        // OCA data-operand read - the +4 form does NOT change what THIS word reads.
                        address = Regs.OcaEa;
                        Regs.LatchedEa = Regs.OcaEa;
                        if (word.Ab == 11)
                        {
                            bool writeClass = word.MemOp == 7 || word.MemOp == 4 || word.MemOp == 2
                                || word.MemOp == 5 || word.MemOp == 6;
                            if (writeClass)
                            {
                                // AB,ADR+4 on a WRITE-class OCA word: the DAC presents OcaEa+4 as
                                // the ADDRESS for the next cycle's request - the two-word double
                                // STORE's second half (see _dacPlus4Pending). Nothing is read here;
                                // the next word carries its own WRITE with its own data routing.
                                // [double store second half 2026-08-08]
                                _dacPlus4Pending = true;
                                _dacPlus4Address = Regs.OcaEa + 4;
                            }
                            else
                            {
                                // AB,ADR+4 on a READ: issue the SECOND DAC request (descriptor[+4] =
                                // the BASE ADDRESS) but defer its data to the NEXT cycle per
                                // ND-05.022.1:1440 ("presented by the DAC in the next cycle").
                                // Stash it; Tick() drops it into Regs.Data at the start of the
                                // following word (0o1300 AA,DATA + EA2SAVE), so EA2 gets the base
                                // while SC3 above keeps the count. Read at the OCA word's own
                                // access width. [SFILL count/base split 2026-07-26]
                                _ocaPlus4Pending = true;
                                // OcaEa is the operand's virtual effective address; translate the +4
                                // second half through the DATA capability when program-MMS is running
                                // (identity when off / segment-0). [data-path coverage 2026-08-18]
                                _ocaPlus4Value = RequireMemory().Read(
                                    TranslateData(Regs.OcaEa + 4, isWrite: false),
                                    AccessWidth(EffectiveDataType(in word)));
                            }
                        }
                        // EA0 is the DAC's PRIMARY effective-address output register: an OCA-controlled
                        // ADACT drives the resolved operand EA onto it even without an explicit
                        // EA_SAVE (EA1/2/3SAVE "also latch EA0", MICROCODE-FIELDS.md). BLADDR relies on
                        // this: its word 000771 (LADDR ADACT, no EA_SAVE) resolves the EA, and word
                        // 000772 reads it back via A,DAC,EAO to commit it to B (D,DAC,REG04). Without
                        // this, EA0 stays stale and BLADDR loads B=0. [BLADDR bring-up 2026-07-23]
                        Regs.Ea[0] = Regs.OcaEa;
                    }
                    else
                    {
                        skipAccess = true;
                    }
                }

                // Width is meaningful ONLY for a real memory access. When skipAccess is set the
                // operand is a REGISTER or CONSTANT (OcaKind != 3) - it performs NO memory access,
                // so both the READ and WRITE cases below are gated on !skipAccess and never touch
                // `width`. Computing AccessWidth eagerly here used to THROW for a control instruction
                // whose operand read carries TYP,DR (data type 7) while the instruction has no data
                // type (InstrDt = -1) - e.g. SETE/CLTE @0o713/0o715, whose 0o713 word is
                // "ALU,A TYP,DR ... READ ADACT ORCON=04" reading the const:S bit-number operand. The
                // width there was never used (const operand -> skipAccess). Compute it lazily so a
                // skipped access does not force an unresolvable width. This CANNOT regress a passing
                // test: whenever skipAccess is true the width was already dead. [SETE/CLTE TYP,DR
                // const-operand fix 2026-08-04]
                int width = skipAccess ? 0 : AccessWidth(EffectiveDataType(in word));
                // DECIMAL DESCRIPTOR ADDRESS FETCH - UNPACKR1 @020575, BINC1 @020577,
                // BCDC1 @020602, the three words that load a packed-decimal descriptor's
                // ADDRESS word. All three are
                //     ALU,A TYP,HW A,DATA B,X1 D,SC<n> K,ZRO ... READ ADACT AA,EAO AB,MARG
                // and the word after each is "EA2SAVE/EA1SAVE ADACT AA,DATA AB,0", which seeds
                // the output pointer FROM Regs.Data - so this read has to deliver the
                // descriptor's address word or the whole routine writes to address 0.
                // The descriptor is two words: word0 the control field (FW/SC/SGN, read
                // separately at @002075) and word1 the 32-bit target address. TYP,HW governs the
                // ALU destination SC12/SC11, not the DAC fetch of that address field.
                // MEASURED (84,517-vector sweep): match 75,596 -> 75,612, diverge 374 -> 358,
                // trap misses 10 -> 6, MATCHED-WRONG-FINAL stays 0, engine suite unchanged.
                // HONEST LIMIT, do not read more into this island than the evidence carries:
                //  - the corpus CANNOT distinguish this from reading a HALFWORD at EA+6; that
                //    variant was measured and gives byte-identical sweep numbers. A vector whose
                //    descriptor address has a nonzero HIGH half would separate them.
                //  - both generalisations were measured and are WORSE, so neither is the rule:
                //    making every micro-controlled ADACT read a word gives match 75,575 with
                //    unsupported 425; resolving every micro-controlled ADACT address in its own
                //    cycle gives match 75,521.
                // [decimal descriptor address fetch 2026-09-22]
                if (IsDescriptorAddressFetch(in word) && !skipAccess) { width = 4; }
                switch (word.MemOp)
                {
                    case 15: // READ (virtual)
                    case 12: // RD,PHYS
                    case 9:  // RD,POF - "PERFORM A PHYSICAL READ WITH MMS"
                             // (ND-05.022.1:2467); the bus request is RPOFF,
                             // "paging off read memory - physical address
                             // translation" (ND-05.020.01:5777) [V]. So paging is
                             // off but the MMS still translates. The MmsUnit is now
                             // wired into the INSTRUCTION FETCH path (see ReadProgram),
                             // but DATA reads here stay physical DELIBERATELY: POF is
                             // also how RIOM reaches ND-100 memory and how the mailbox
                             // reaches 5MPM, so translating data-POF is an ND-100-seam
                             // change, not just an MMU one - its own careful step.
                    case 13: // RD,DOM - "READ DATA MEMORY IN NORMAL DOMAIN". We ARE the normal
                             // domain in the flattened single-address-space model, so this is
                             // EXACTLY a plain read (no approximation).
                    case 14: // RD,ADOM - "READ DATA MEMORY IN ALTERNATIVE DOMAIN". The alternative
                             // domain is a distinct address space (the NUCLEUS cross-process /
                             // monitor-to-user path). APPROXIMATION: collapsed to the same flat
                             // memory as the normal domain until the MMU/domain map lands - same
                             // stance the file already takes for POF/PHYS. If cross-domain
                             // messaging reads the wrong cell, THIS is the place to add the domain
                             // select. [swapper/NUCLEUS path 2026-07-22]
                    case 11: // RD,PX - "READ DATA MEMORY, WRITE PERMIT REQUIRED". The write-permit
                             // check is a protection test we do not model, so it degrades to a
                             // plain read (a permit violation would trap, which we cannot raise
                             // until the MMU lands).
                        // A word with no ADACT that follows an AB,ADR+4 read is the #A,OPL
                        // consumer: its READ is the DAC presenting the deferred datum, which
                        // already sits in Regs.Data. Re-reading here addresses the DAC while it
                        // is still busy with the OCA operand (ND-05.022.1:1440) and hands back
                        // the operand's HIGH half a second time.
                        if (_ocaPlus4Delivered && word.Adact == 0)
                        {
                            break;
                        }
                        // A CONSTANT operand is presented on the data bus by the DAC. There is no
                        // memory cycle - skipAccess is set for every OcaKind other than 3 - but the
                        // microcode still reads the operand through A,DATA, so Regs.Data has to
                        // carry the literal.
                        //
                        // SMVUN is what needs it. "BY SMVUN 0x2000, 0x2008, $0x7F, $0x27" loads its
                        // MASK and TERMINATOR from operands 3 and 4, both constants, with two
                        // consecutive words of exactly this shape:
                        //     007213  ALU,A TYP,BY A,DATA B,X1 D,SC13 ... G,OPS READ ADACT
                        //     007214  ALU,A TYP,BY A,DATA B,X1 D,SC12 ...       READ ADACT
                        // Both left Regs.Data untouched, so SC13 (mask) and SC12 (terminator) stayed
                        // 0. The scan word @007234/@007235 then computed (byte AND 0) XOR 0 = 0, read
                        // that as "terminator found" on the very first byte, and the move copied
                        // nothing at all.
                        //
                        // SCOPED TO CONSTANTS. A register operand (OcaKind == 1) is deliberately NOT
                        // included: nothing measured asks for it, and the A,ALU,REG37 / ORA,OP port is
                        // how the microcode reads register operands.
                        if (skipAccess && Regs.OcaKind == 2) { Regs.Data = Regs.OcaConst; }
                        if (!skipAccess)
                        {
                            // DATA-side MMS: DOM-mapped virtual reads translate through the data
                            // capability; POF/PHYS/ADOM stay physical (see ResolveDataAddress).
                            Regs.Data = RequireMemory().Read(ResolveDataAddress(address, word.MemOp, isWrite: false), width);
                            // PLOCK (modus bit 12, "semaphore access"): a read under it opens a
                            // test-and-set cycle that the hardware keeps locked until the next
                            // write (see CpuState.MemoryLockHeld). LOCK_COM1 @0o25460 sets
                            // 0o10040 before its X5SEM read at 0o25462.
                            if ((Regs.Mod & ModPlockBit) != 0)
                            {
                                State.MemoryLockHeld = true;
                            }
                        }
                        break;
                    case 7: // WRITE (virtual)
                    case 4: // WR,PHYS
                    case 2: // WR,POF - "PERFORM A PHYSICAL WRITE WITH MMS"
                            // (ND-05.022.1:2460), bus request WPOFF [V]. Same
                            // approximation as RD,POF above.
                    case 5: // WR,DOM - "WRITE DATA MEMORY IN NORMAL DOMAIN". We ARE the normal
                            // domain in the flattened model, so this is EXACTLY a plain write.
                    case 6: // WR,ADOM - "WRITE DATA MEMORY IN ALTERNATIVE DOMAIN". APPROXIMATION:
                            // the alternative-domain address space is collapsed to the same flat
                            // memory as the normal domain until the MMU/domain map lands (same
                            // stance as POF/PHYS and RD,ADOM above). The NUCLEUS cross-process
                            // write path is the case that will eventually need a real domain
                            // select here. [swapper/NUCLEUS path 2026-07-22]
                        if (!skipAccess)
                        {
                            // The address stays VIRTUAL here and is translated at the commit point
                            // below, NOT now (rung 15 of the ND5000UC swapper ladder, 2026-09-09).
                            // The OR-destination routing in ExecuteBody decides whether this WRITE
                            // is a memory cycle at all: when ORD,OP/ORD,IN lands the result in a
                            // REGISTER the hardware makes no memory request (C,MEMOT "memory request
                            // if data operand") and the commit below is suppressed. Translating
                            // eagerly raised the fault of a write that never happens: the store-back
                            // tail of `w shl r1,$0x25` (0o3270 ADACT AA,EA1 - EA1 is STALE for a
                            // register operand - then 0o3271 WRITE D,ALU,REG37) translated the stale
                            // EA1 = 0x8E30 through process 1's segment-0 capability, page-faulted,
                            // and CPU-STAT died in CLTR_ERR at 0x080046DF (run696). Before the
                            // segment-0 mapping fix (rung 14) the same stale write went to PHYSICAL
                            // 0x8E30 - the swapper message - unnoticed.
                            pendingWriteAddress = address;
                            pendingWriteMemOp = word.MemOp;
                            pendingWriteWidth = width;
                            pendingWrite = true;
                            // A write cycle closes a PLOCK test-and-set whether the word's own
                            // WRITE commits later in this tick or the OR destination routes it.
                            State.MemoryLockHeld = false;
                        }
                        break;
                    case 3: // CCD - cache-control operation; no cache is modeled, so this
                            // is a no-op [D] (the CLR_DUDC1 loop is normally skipped when
                            // MOD says no cache, but a no-op keeps cache-enabled paths alive).
                        break;
                    case 8: // QVACC - "FORCE QVACC (USE WITH A,IAC AND LOADLA)"
                            // (microcode-5000-def.json MEMORY value 8). Used ONLY by the
                            // RETURN family: RET_1 (0o4406), reached from RET/RETK/RETB (RETK
                            // = macro 0o201). It is the memory access that accompanies LOADLA
                            // to prime the instruction look-ahead at the popped return address
                            // (formed here as AD_ARTI=1 AA,EA1). It resolves/verifies the fetch
                            // address but loads NO data operand - the analogue of LADDR/LOADLA.
                            // In the flattened model instruction fetch is on-demand in
                            // FetchAndDispatch, there is no look-ahead queue to fill, and no
                            // MMU/protection to trap, so QVACC has no guest-visible data effect:
                            // a no-op, exactly like the GET=15 LOADLA case. The EA it forms is
                            // still latched by the AD_ARTI address-arithmetic block below.
                            // [swapper RET path 2026-07-22]
                        break;
                    case 1: // LADDR - "load address" (the mnemonic tables' "LADDER" is an OCR
                            // artifact of "load address", ND-05.020.01:6472 [V]). It drives the
                            // DAC to RESOLVE and RETURN a general operand's effective address
                            // WITHOUT reading the operand's data value - the opposite of READ.
                            // Used to pass CALL parameters and register/constant operands by
                            // address (RDUSBI/RLADDR/BLADDR/CHAIN/string moves 000747-001202).
                            // The address itself is produced by the surrounding machinery: the
                            // OCA-controlled path above latches OcaEa->LatchedEa, and the
                            // ADACT/EA_SAVE block below computes the AA/AB EA and stores it into
                            // EA0/EAn (EA1SAVE). So the data-phase action for LADDR is precisely
                            // NOTHING - we must NOT load Regs.Data (that is what distinguishes it
                            // from READ). [ALT-prefix on LADDR -> IOS (ND-05.020.01:6472) is not
                            // modelled: ALT-prefix (ORCON ALTEN) is itself still unimplemented.]
                        break;
                    default:
                        string mnemonic = MicroMnemonics.TryLookup("MEMORY", word.MemOp, out string m)
                            ? m
                            : $"MEMORY={word.MemOp}";
                        throw new InvalidOperationException(
                            $"Memory operation {mnemonic} at CS {Convert.ToString(State.Mpc, 8)} not implemented yet");
                }
            }
        }

        /// <summary>
        /// Executes one microword at the current microprogram counter.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the word uses a feature that is not implemented yet (memory ops,
        /// SPEC/MMS/IDU operands, unimplemented status/Q operations).
        /// </exception>
        public void Tick()
        {
            if (State.Stopped != 0)
            {
                return;
            }

            // IDU constant mismatch (ECMB): the branch to the CMIS routines happens before the word
            // that would use the unconverted constant.
            if (TryConstantMismatchBeforeWord())
            {
                return;
            }

            // Capture the before-image for the state trace. Taken AFTER the stopped-check so a halted
            // CPU produces no lines, and BEFORE any of this Tick's own work so nothing is missed.
            int traceCs = State.Mpc;
            if (StateTrace != null)
            {
                StateTrace.Begin(this);
            }

            // A,BMLC "pre-decrement" compensation (§9.14 line 8555): the mask A-cycle runs before the
            // PREVIOUS word's LCDECR is clocked, so in the word right after an LCDECR the mask reads
            // 1<<LC_pre-decrement. Rotate the "did the just-executed word decrement?" flag into
            // LcDecrPrevWord here at the Tick start; A,BMLC adds it back to LC (see OperandRouter). The
            // LC counter stays immediate, so only the word immediately after an LCDECR is affected and
            // bitfield masks (no LCDECR) are untouched. [SQRTF bit-mask timing 2026-07-30]
            // Provenance: this word's address carries a hard-coded special case. See Assists.
            if (PatchedCsAddresses.Contains(State.Mpc))
            {
                NoteAssist($"cs:@{Convert.ToString(State.Mpc, 8).PadLeft(6, '0')}");
            }

            Regs.LcDecrPrevWord = Regs.LcDecrThisWord;
            Regs.LcDecrThisWord = 0;

            // Mirror the executing word's CS address into the register file so the OperandRouter
            // can scope conventions by CS range (the DIVD E=high island - see Registers.CurrentCs).
            Regs.CurrentCs = State.Mpc;

            // Is THIS word the loop-back of a loop whose break runs a complete extra iteration
            // through both sneak cycles? EXCYC1 is the word at this word's ABS_ADDR and EXCYC2 is
            // the word at EXCYC1's ABS_ADDR; when that comes back here, the two of them re-run the
            // whole loop body plus this word. Both have to set EXUC for rule 2 to fire.
            // Computed before the condition is evaluated because the LCZ / AQSLZ exit test reads
            // it - see Registers.LoopBreakRunsFullExtraPass for why the exit moves one pass.
            Regs.LoopBreakRunsFullExtraPass = false;
            {
                ref readonly Microword cur = ref Cache.Words[State.Mpc & (ControlStore.WordCount - 1)];
                if (cur.CondSeq != 0 && cur.Exuc != 0)
                {
                    ref readonly Microword body = ref Cache.Words[cur.AbsAddr & (ControlStore.WordCount - 1)];
                    if (body.Exuc != 0 && (body.AbsAddr & (ControlStore.WordCount - 1)) == State.Mpc)
                    {
                        Regs.LoopBreakRunsFullExtraPass = true;
                    }
                }
            }

            // INIT (0xDC) B-latch COMMIT (armed at dispatch - see _initBLatchArmed). Reaching this
            // Tick means INIT's body is executing, so land the captured bottom-of-stack in B now. A
            // prefetched-but-unexecuted INIT never ticks here, so its B write never happens - which is
            // exactly why the deferral kills the CALL-to-prefetched-INIT B corruption. Committed BEFORE
            // the word's memory phase so INIT's own frame-header microwords see the established B.
            // [INIT B-latch deferral 2026-08-21]
            if (_initBLatchArmed)
            {
                _initBLatchArmed = false;
                Regs.B = _initBLatchValue;
            }

            // F-bus LC-load pipeline advance (ND-05.020.01 §9.14 line 8555): a D,LC written N Ticks
            // ago becomes visible here, at the START of the Tick, before this word reads any LC
            // operand (B,LC / A,BMLC / COND,LCZ). The oldest stage commits into Lc, then every stage
            // shifts down and the input stage clears. This reproduces the "clocked at end of F-cycle"
            // deferral that the flat one-word-per-Tick model would otherwise collapse; a full pipeline
            // (not one latch) is needed because getbf keeps two loads in flight at once. See
            // Registers.LcLoadPipe.
            if (Regs.LcLoadPipeValid != 0)
            {
                if ((Regs.LcLoadPipeValid & 1) != 0)
                {
                    Regs.Lc = Regs.LcLoadPipe[0];
                }
                for (int i = 0; i < Registers.LcLoadLatency - 1; i++)
                {
                    Regs.LcLoadPipe[i] = Regs.LcLoadPipe[i + 1];
                }
                Regs.LcLoadPipeValid >>= 1;
            }

            // AB,ADR+4 deferred delivery (ND-05.022.1:1440): the SECOND DAC request issued by an
            // OCA-controlled word carrying AB,ADR+4 presents its datum ONE cycle later. Drop it into
            // Regs.Data now - at the very start of the Tick, BEFORE this word's own memory phase.
            // Ordering matters: if THIS word is itself a READ it overwrites Regs.Data with its own
            // result below (correct precedence); the SFILL/SMOVE consumer word (0o1300) does no read,
            // so it sees the base we deposit here and latches it into EA2. This is how the descriptor
            // BASE ADDRESS crosses from the entry word to the following EA2SAVE word. [SFILL 2026-07-26]
            _ocaPlus4Delivered = false;
            if (_ocaPlus4Pending)
            {
                _ocaPlus4Pending = false;
                Regs.Data = _ocaPlus4Value;
                _ocaPlus4Delivered = true;
            }

            // Trap divert: the TRAP line forces the sequencer to the fixed vector
            // CS 000100 (ND-05.020.01 chapter 4). Sampled at the tick boundary [D - exact
            // hardware sampling point is pipeline-level; boundary sampling is the
            // flattened equivalent].
            if (_pendingTrap)
            {
                _pendingTrap = false;
                State.Mpc = CsAddr.Trap; // @000100 TRAP
            }

            // The native MON-call exit (see NativeMonitorCallExit). The CALLG_1 word that carried
            // the seam has now executed; from here the real microcode owns the stop: LOCK_QUE takes
            // X5SEM and returns to CALL_END9, exactly as CALL_MON's 003754 T,PUSH would have. The
            // push mirrors Sequencer.ApplyStackOp(StackPush) with CALL_END9 in place of Mpc+1.
            if (_monitorCallNativeExitPending)
            {
                _monitorCallNativeExitPending = false;
                Regs.P = Regs.L;                  // CALL_MON9 004012: P := L, before the message leaves
                State.Stack4 = State.Stack3;
                State.Stack3 = State.Stack2;
                State.Stack2 = State.Stack1;
                State.Stack1 = (ushort)CsAddr.CallEnd9;
                State.Mpc = (ushort)CsAddr.LockQue;
            }

            ref readonly Microword word = ref Cache.Words[State.Mpc];

            // CALLG transfer (CS 003714 = CALLG_1, reached ONLY from CALLG @000650 via 000652 -
            // LABE "CALLG_1 003714* 000652"). CALLG's operand 0 is an INDIRECT memory operand (e.g.
            // b.0): @000650 reads the subroutine entry from that operand into SC12 (READ ADACT ->
            // D,SC12); @000651 arms ABR,NEXTL (ABR=3, "return address -> L"). By this word the
            // operands are consumed, so Regs.P is the return address and SC12 (= Wrf[21]) is the
            // callee entry point. The real microcode redirects the fetch via SPEC,MIB/LOADLA/G,COOPS
            // (@003714/3716/3717); this flat model has no prefetch pipeline to redirect, so we do the
            // transfer directly here - as RouteCallSubroutine does for the DIRECT-address CALL. L <-
            // return address, P <- target. _suppressFrameOpOnce makes the following G,COOPS stop at
            // the callee's ENTER instead of running its stand-in inline (see the field). Keyed on the
            // CALLG-only CS, so no other instruction or the sweep is affected. [CALLG 2026-08-04]
            if (State.Mpc == CsAddr.CallG1)
            {
                // CALLG is followed by an argcount specifier (operand 1) and that many argument
                // operand specifiers (operands 2..N) - exactly like the direct CALL. Unlike the
                // direct CALL, the flat model reaches this transfer word with those argument
                // specifiers NOT yet consumed: empirically, for a 1-arg CALLG P sat at CodeBase+7,
                // right after the argcount byte and BEFORE the arg operand (see
                // Nd5000MonServiceLoopTests.Diagnostic_NormalCallgWithOneArg_ReturnAddressInL, which
                // read L=CodeBase+7 = "arg not consumed"). So capture the arguments now - advancing P
                // past each - using the SAME loop the direct CALL uses. This makes the return address
                // correct (past the args) AND gives the callee ENTER / the seg-31 MON the right NUMPA
                // and arg EAs. operand 1 (the argcount) is the last operand the microcode decoded
                // before this word, so it is in OcaConst (the argcount=0 MonThenClr test and the
                // argcount>0 MON-with-args test guard that this holds). [CALLG arg capture 2026-08-10]
                CaptureCallArguments(Regs.OcaConst);

                // SC12 = Wrf[21] = the callee entry point the CALLG resolved from operand 0.
                uint callgTarget = Regs.Wrf[21];
                if (((callgTarget >> 27) & 0x1F) == 31 && MonitorCallSink != null)
                {
                    // A CALLG into segment 31 IS a SINTRAN MON call - the way REAL ND-500 programs
                    // (compilers, the linkage-loader; all 42 CALLG sites in nc-a06.dom) invoke the
                    // monitor. On real hardware the FETCH of the seg-31 target raises the CALL_MON
                    // trap through the indirect-segment MMU; this flat model uses identity
                    // translation (no such trap), so route it here exactly as RouteCallSubroutine
                    // does for the DIRECT-address CALL. Regs.P is already the return address (the
                    // operands are consumed by this word) - keep it as the resume point, do NOT jump
                    // to the target. [CALLG MON seam 2026-08-10]
                    Regs.L = Regs.P;
                    ushort monNumber = (ushort)(callgTarget & 0x07FFFFFF);
                    if (MonitorCallSink.OnMonitorCall(monNumber, Regs.PendingCallArgCount,
                            Regs.PendingCallArgAddresses, Regs.P))
                    {
                        // Taken to the ND-100. Either park at Regs.P (the fetch seam skips the fetch
                        // while State.Stopped != 0 and the transport resumes us here; no ENTER runs)
                        // or, with NativeMonitorCallExit, let the microcode finish the stop itself.
                        LeaveTakenMonitorCall();
                    }
                }
                else
                {
                    Regs.L = Regs.P;              // return address -> link register
                    // Arm the callee's ENTER exactly as the direct CALL does (RouteCallSubroutine) and
                    // as the functional CpuND500 Callg.cs does (PendingCallReturnAddress). Without it
                    // the ENTS stand-in takes its "no preceding CALL" (ISE) arm and builds NO frame:
                    // the callee then runs on the CALLER's B and reads the caller's locals as its own.
                    // Measured on the octobus swapper, fn-9 pass, `1000012057 callg b.40,$0` into
                    // `1000006650 ents $114`: the callee's `w2 := b.30` read the caller's b.30 (segment
                    // 0xA) instead of its own (0xB, stored by the caller at r.30), so descriptors 11 and
                    // 12 were never linked and `run` answered 2067B "Illegal physical segment"
                    // (ND5000UC rung 12, run682/683 vs the macro's run684). [CALLG arms ENTER 2026-09-09]
                    Regs.PendingCallReturn = Regs.P;
                    Regs.P = Regs.Wrf[21];        // SC12 = callee entry point (from the b.x operand)
                    _suppressFrameOpOnce = true;  // stop at the ENTER, do not run its stand-in inline
                }
            }

            // Snapshot the operand kind BEFORE this word's own OCA memory phase runs. The
            // memory phase can decode the NEXT operand, and the operand-kind conditions must
            // still see the PREVIOUS one (one-word condition delay). BMOVEW 0o1222 is the
            // proof: it carries both MemOp=15 (which decodes operand 2, the constant $3) and
            // TESTOBJ=34 COND,DATOP+CSAVE asking about operand 1, the destination.
            // [swapper bmove hang 2026-07-26]
            Regs.CondOperandKind = Regs.LastOperandKind;

            // Memory phase, extracted so a sneak word can be given one too (item 65). Behaviour
            // is identical to running the block inline: the four pendingWrite* values come back
            // out and the WRITE commit below is unchanged.
            uint pendingWriteAddress;   // VIRTUAL - translated at the commit point (see the WRITE case)
            int pendingWriteMemOp;
            int pendingWriteWidth;
            bool pendingWrite;
            // DESCRIPTOR PROLOGUE, the A-side (see IsDescriptorAddressFetch for the shape and the
            // B-side). These words are "... TYP,HW A,DATA ... D,SC11/SC12 ... READ ADACT AA,EAO
            // AB,MARG". They do TWO things at once and the engine used to collapse them into one:
            //   - their READ (EAO+4, a full word) fetches the descriptor's ADDRESS word, which the
            //     NEXT word latches with "EA1SAVE ADACT AA,DATA AB,0";
            //   - their A-OPERAND, "TYP,HW A,DATA", takes the FIRST (high) halfword of the DATA the
            //     PREVIOUS word left there - the descriptor's CONTROL word - i.e. bits 31-16, which
            //     is SGN (bits 26-24) together with SC (bits 23-16), the SCALING FACTOR.
            // So SC11/SC12 hold the operand's SCALE, not its address. Proven by the two words that
            // consume them: @023202 "ALU,AND A,BM05 B,SC11" tests BIT 5, and @023216 (and @020623 /
            // @020625 / @020654 / @020656) then does "C,ALU ALU,ANDCB ALUF,OR A,SC11 B,SC2 D,SC11
            // COND,SAVC1" with SC2 = ~31 - keep 5 bits when that bit is clear, OR in ~31 when it is
            // set. That is a six-bit two's-complement SIGN EXTENSION, which is meaningless for an
            // address and is exactly the manual's "SC: Scaling factor ... legal range -32 through
            // +31, negative values represented as a two's complement byte" (ND-05.009.4, DESCRIPTOR
            // FORMAT FOR ASCII AND BCD). Worked through on Pwconv_NegativeScaleAppendsZeros, whose
            // control word is 0x00FE0004: 0x00FE0004 >> 16 = 0x00FE, bit 5 set, so 0xFE | ~31 =
            // 0xFFFFFFFE = -2, the descriptor's SC. SC7 = SC5 - SC11 = FW - SC is then the number of
            // INTEGER digits and SC14 = SC13 - SC7 the decimal-point alignment DES_SHIFT consumes.
            // The A-side value is presented here and the word's own read is committed after the body.
            bool descriptorPrologue = IsDescriptorAddressFetch(in word);
            uint dataBeforeDescriptorFetch = Regs.Data;
            ExecuteMemoryPhase(in word, out pendingWriteAddress, out pendingWriteMemOp,
                out pendingWriteWidth, out pendingWrite);
            uint descriptorAddressWord = Regs.Data;
            if (descriptorPrologue)
            {
                Regs.Data = dataBeforeDescriptorFetch >> 16;
            }
            // IDU fetch control: instruction-boundary fetches (G,OOPS=4, G,COOPS=7,
            // G,TOOPS=14) dispatch to the IMAP entry AFTER the sequencer phase below.
            // ISAMP (3) is the interrupt-sample point at an instruction boundary - the
            // trap/interrupt hook lands here in P6; architecturally a no-op until then.
            bool instructionFetch = false;
            bool operandAdvance = false;
            switch (word.Get)
            {
                case 0: // none
                case 3: // ISAMP - interrupt sample (P6 hook point)
                    break;
                case 1: // CLEAR - reset the IDU/operand pipeline (trap entry does this
                        // before unwinding). Flattened: drop decoded-operand and deferred
                        // OR state [D].
                    Regs.OcaKind = 0;
                    Regs.Op1Kind = 0;
                    Regs.OcaIndex = 0;
                    _pendingOrconD = -1;
                    _orconDArmedNext = -1;
                    _pendingOrconA = -1;
                    _orconAArmedNext = -1;
                    break;
                case 15: // LOADLA - prime the instruction look-ahead at the new P
                         // (NEWCNTXT). The flattened model reads the stream on demand in
                         // FetchAndDispatch, so there is no prefetch QUEUE to prime - but the
                         // LA-latch itself is a readable register (A,SPEC,LA), so we latch the
                         // primed look-ahead address here (the macro fetch pointer P). The
                         // RETURN supervisor/domain path reads it back at 0o4420. [2026-07-22]
                    Regs.La = Regs.P;
                    Regs.LaValid = true;   // explicit prime sticks until the next dispatch
                    break;
                case 4:  // G,OOPS - fetch next instruction + first operand specifier
                case 5:  // G,OOPS,T - conditional fetch, break (ABR route) on true
                case 6:  // G,OOPS,F - conditional fetch, break (ABR route) on false
                case 7:  // G,COOPS - fetch enter instruction after CALL/CALLG. GRADE UPGRADED
                         // [D: same] -> [V: same] on 2026-08-31. It really does fetch AND dispatch,
                         // observed rather than assumed: the trap-entry word 014041 is a G,COOPS,
                         // and the path trace in TrapFind_DoesItEverReachTrapStart shows control go
                         // 014041 -> 000673 (ENTT's IMAP entry) -> 674 -> 675. Its jump field says
                         // ENTT1 014042 and the dispatch overrode it, which is exactly the
                         // ND-05.022.1 section 4.1 behaviour G,OOPS has.
                         // Worth stating because its neighbour G,TOOPS carried the SAME [D: same]
                         // grade and was WRONG - see case 14 below. Same note, opposite verdict;
                         // the grade is what tells them apart now.
                    instructionFetch = true;
                    break;
                case 14: // G,TOOPS - LOOK at the next instruction; do NOT dispatch to it.
                         //
                         // WAS `instructionFetch = true` (i.e. identical to G,OOPS), marked
                         // "[D: same]". It is not the same, and the difference is what made ENTT
                         // unreachable. ND-05.020.01:2432, verbatim: "G,TOOPS is used to test if
                         // the target instruction is ENTT, ENTM, etc., and it ONLY NEEDS IMAP
                         // INFORMATION." Reading the IMAP entry is not jumping to it.
                         //
                         // MEASURED, TrapFind_DoesItEverReachTrapStart. The trap-entry path is
                         //     014035 -> 014036 G,TOOPS -> 014037 COND,ENTT -> 014040 CSAVE
                         //            -> 014041 G,COOPS -> (dispatch) -> ENTT 000673 -> ENTT1
                         // and with G,TOOPS dispatching, the trace went straight
                         //     014036 -> 673 -> 674 -> 675 -> 14042 -> 14043 -> TRAP_ISE
                         // skipping 014037 and 014040 entirely, so the CSAVE never ran, COND,SAVC1
                         // at ENTT1 read 0, and the handler's ENTT was refused as an illegal
                         // sequence. The whole trap then re-entered on its own ISE, four times in
                         // 3000 microwords.
                         //
                         // P IS NOT ADVANCED EITHER. 014041's G,COOPS re-fetches the SAME
                         // instruction for real - that is how control reaches ENTT's own entry
                         // 000673, which then walks 674/675 into ENTT1 with SAVC1 already saved.
                         // Advancing P here would make G,COOPS fetch the instruction AFTER the
                         // handler's ENTT.
                         //
                         // Only InstrOpcode is published, not InstrRin/InstrDt: the sole consumers
                         // between here and the G,COOPS are the four "MACROINSTR. IS x"
                         // conditions, which need the opcode and nothing else, and the G,COOPS
                         // republishes the full IMAP set two words later. Writing the operand
                         // routing fields from a look would put half an instruction's decode into
                         // registers while the previous instruction's state is still live.
                    PeekInstructionForTest();
                    break;
                case 10: // G,OPS - advance to the next operand specifier AFTER this word's
                         // body (which still operates on the current operand).
                case 13: // G,OPSTRD - "GET SECOND OPERAND SPECIFIER FOR STRING INSTR". The
                         // string-instruction sibling of G,OPS; in this flattened model both mean
                         // the same thing: bring in the next operand specifier. [D]
                         //
                         // Evidence it is just "next operand" here: every member of the SMOVE
                         // family is the SAME two-word pair (dumped by
                         // MicrowordDecodeTests.MsgConmc_RestartPath_RawDecodeDump over
                         // 0o1235..0o1252) -
                         //   word 1 (0o1235/1237/1241/1243/1245/1247/1251):
                         //       AOp=63 Dest=10 Adact=1 AdArti=0 MemOp=15  - reads operand 1 via OCA
                         //   word 2 (0o1236/1240/1242/1244/1246/1250/1252):
                         //       AOp=0 Dest=24 MemOp=0 AdArti=1 Adact=1 -> jumps to the body
                         // Word 2 does no ALU work and no memory access; its ONLY effect is this
                         // fetch control plus the jump. So its whole job is to advance the operand
                         // stream, which is exactly what operandAdvance does.
                         //
                         // [OPEN] the real hardware distinction is presumably string DESCRIPTOR
                         // handling (a string operand is a descriptor, not a scalar). Nothing on the
                         // swapper path exercises that yet. If a string instruction ever reads the
                         // wrong operand, revisit here first. [SMOVE bring-up 2026-07-25]
                    operandAdvance = true;
                    break;
                case 8:  // G,DIR1 - "Fetch a one-byte direct operand"
                case 9:  // G,DIR2 - "Fetch a two-byte direct operand"
                case 11: // G,DIR4 - "Fetch a four-byte direct operand"
                         // (MICROCODE-FIELDS.md GET field, values 1000/1001/1011.)
                         //
                         // A "direct operand" is a bare literal embedded in the instruction stream
                         // with no address-code specifier byte - for these sites specifically, the
                         // LOOP branch displacement.
                         //
                         // NO-OP in this flattened model, deliberately. The real IDU prefetches the
                         // literal into a latch here so it is ready when the branch word executes;
                         // this CPU has no prefetch pipeline and instead reads the displacement
                         // LAZILY at the branch, in RouteBranch -> ReadDirectDisplacement(). Doing
                         // the fetch here as well would advance P TWICE and corrupt the stream.
                         //
                         // The widths agree, which is what makes the lazy read safe rather than
                         // merely convenient. ReadDirectDisplacement picks its width from InstrDt
                         // (BY -> 1, H -> 2, else 4), and the microcode pairs each LOOP variant with
                         // the matching G,DIR code - the two sequences are otherwise IDENTICAL word
                         // for word, which is about as clean a discriminator as this listing offers:
                         //     000570 LOOPIB   ... G,OPS   -> 000571 LOOPIB_0 ... G,DIR1  (byte)
                         //     000574 LOOPIH   ... G,OPS   -> 000575 LOOPIH_0 ... G,DIR2  (halfword)
                         // and the swapper's G,DIR1 stop reports InstrDt=3 (BY), i.e. width 1, which
                         // is exactly what G,DIR1 names.
                         //
                         // Sites are all LOOP/FLOOP/DLOOP family (0o571, 0o613, 0o3652, 0o3664,
                         // 0o3676, 0o27341..0o27376). Validated by the differential oracle against
                         // BRANCH_loop / BRANCH_loopi / BRANCH_loopd rather than by reasoning alone.
                         //
                         // WHAT IT DOES DO: latch the WIDTH. The G,DIR code names the direct
                         // operand's size explicitly, and that is information InstrDt cannot supply
                         // for the LOOP family, where the operand data type and the displacement
                         // width are INDEPENDENT - "W LOOPI:B" is word operands with a byte
                         // displacement. The functional CpuND500 says the same thing from the other
                         // side (Loopi.cs): "LOOPI opcode is unique per data-type/displacement-width
                         // combination ... :H variants (halfword displacement): 0xFD1E, 0xFD1F,
                         // 0x00E1, 0xFD21, 0xFD22; all other LOOPI opcodes use a 1-byte signed
                         // displacement." Deriving the width from InstrDt would therefore be wrong
                         // for exactly the mixed variants. ReadDirectDisplacement consumes this
                         // latch in preference to InstrDt.
                         //
                         // IF A PREFETCH/LATCH MODEL EVER LANDS, this must become a real fetch into
                         // that latch and ReadDirectDisplacement must read the latch instead of P.
                         // [LOOP bring-up 2026-07-25]
                    _pendingDirectWidth = word.Get == 8 ? 1 : (word.Get == 9 ? 2 : 4);
                    break;
                default:
                    string getMnemonic = MicroMnemonics.TryLookup("GET", word.Get, out string gm)
                        ? gm
                        : $"GET={word.Get}";
                    throw new InvalidOperationException(
                        $"IDU fetch control {getMnemonic} at CS {Convert.ToString(State.Mpc, 8)} not implemented yet (P5)");
            }
            if (word.AapCtrl != 0)
            {
                // AAP (floating-point coprocessor) operations are counted no-ops until the
                // AAP lands (plan gap G5) - NEWCNTXT's A/E register pushes and FP arithmetic
                // pass through without effect; Regs.AapOpsIgnored flags affected runs.
                Regs.AapOpsIgnored++;
            }

            // CONDITION TIMING [V, calibrated against B30 ACCP_READ/ACCP_WRITE]: the test
            // condition is evaluated from the flags AS LEFT BY THE PREVIOUS WORD's ALU -
            // one-word pipeline delay. Proof: 016373 spins on COND,MZRO produced by
            // 016372's "AND AFLAG,SC13" while its own ALU is the dummy "XOR BM00,X1"
            // filler (the ubiquitous delay word). The same pre-body condition feeds
            // COND_ALU path selection and the sequencer.
            bool condition = false;
            // If the PREVIOUS tick ran an EXUC sneak, this word's condition sample pre-dates the
            // sneak's ALU: evaluate against the pre-sneak flag snapshot (see _condSnapValid).
            // The swap-evaluate-swap keeps Conditions.Evaluate signature-free of alternates.
            int liveMZro = 0, liveMSgn = 0, liveMSgnRaw = 0, liveMCry = 0, liveMOvfl = 0;
            bool condShield = _condSnapValid;
            _condSnapValid = false;
            if (condShield)
            {
                liveMZro = Regs.MZro; liveMSgn = Regs.MSgn; liveMSgnRaw = Regs.MSgnRaw;
                liveMCry = Regs.MCry; liveMOvfl = Regs.MOvfl;
                Regs.MZro = _condSnapMZro; Regs.MSgn = _condSnapMSgn; Regs.MSgnRaw = _condSnapMSgnRaw;
                Regs.MCry = _condSnapMCry; Regs.MOvfl = _condSnapMOvfl;
            }
            if (word.CondSeq != 0 || word.CondAlu != 0 || word.CSave != 0
                || word.Get == 5 || word.Get == 6)
            {
                condition = Conditions.Evaluate(Regs, word.TestObj);
            }
            if (word.CSave != 0)
            {
                // CSAVE shifts the saved-condition pair (COND,SAVC1/SAVC2 read them back).
                Regs.SavedCond2 = Regs.SavedCond1;
                Regs.SavedCond1 = condition ? 1 : 0;
            }

            _orDestHandled = false;
            _aapDoublePairWritten = false;
            // Age the OR,N latch: the value armed by the PREVIOUS word becomes live for THIS word
            // only (see _orconDArmedNext - one-word scope, DIV4 quotient-store evidence).
            // COND,RF1OCT/RF2OCT ("ZERO IN RF-ADDRESS n BITS 0-2", microcode-5000-def.json) read
            // the RF address through a pipeline stage, not live. A,RF1D and D,RF1D post-decrement
            // the address, and the octet test on the FOLLOWING word still sees the value from
            // before that decrement - the same one-word delay the X registers already use for
            // address generation (_x1ForEa and friends).
            // Proof, WPCONV output-width selection: @021443 re-seeds RFA1 = 64, @021450 reads
            // A,RF1D (so RFA1 becomes 63), and @021451 CSAVEs COND,RF1OCT. That saved bit is what
            // @021461 reads back as COND,SAVC2 to choose DES_OUTR_1W over the four-word path. With
            // the live value the test saw 63, fell through to DES_OUTR_4W1 @021472 and wrote THREE
            // words at 0x2100/0x2104/0x2108 where "W1 WPCONV 0x2000" (FW = 4 digits) must write
            // two bytes at 0x2100. With the delayed value it sees 64, takes the 1W path, and the
            // output is exact.
            // [RF-address octet test is pipelined 2026-09-22]
            Regs.Rfa1Cond = _rfa1Prev; _rfa1Prev = Regs.Rfa1;
            Regs.Rfa2Cond = _rfa2Prev; _rfa2Prev = Regs.Rfa2;
            _pendingOrconD = _orconDArmedNext;
            _orconDArmedNext = -1;
            _pendingOrconA = _orconAArmedNext;
            _orconAArmedNext = -1;
            // The conditional-ALU op-select reads the ALU half of the condition, which differs
            // from the sequencer half only for SPLIT conditions (COND,AQSLZ: Q0 to the ALU, LCZ
            // to the sequencer). Only evaluated when this word actually uses C,ALU.
            bool aluCondition = word.CondAlu != 0 ? Conditions.EvaluateAlu(Regs, word.TestObj) : condition;
            // BYCONV SIGN-SELECT ISLAND (@01535, dec 861) [byconv width sign 2026-08-08]:
            // this word's C,ALU on COND,MSGN decides whether to OR the 0xFFFFFF00 sign mask over
            // the byte extracted by @01534 (TYP,BY). The corpus (and the functional zero-fill
            // register write, InstructionHelpers.WriteRegisterValue) show the mask must NOT be
            // applied for a byte like 0xAB whose 32-bit value is positive - i.e. THIS test reads
            // the RAW FBUS(31) sign, not the byte-masked bit 7. A GLOBAL raw-sign COND,MSGN was
            // tried and blew the sweep 154->613 (see the wrong-turn note in Conditions.cs), so
            // the raw read is scoped to this word. Candidate mechanisms (either fits the
            // observation): the MSGN mux taps FBUS(31) on this word, or the operand-read word
            // @01534 does not update micro-flags at all and the prologue's flags (MSgn=0) are
            // read. Revisit if a sibling convert word shows the same shape.
            // RETIRED 2026-09-08 (dispatch direction fix, IntConvertDispatchDirectionTests). The
            // "contrary observation" above was made with the convert grid dispatching in the WRONG
            // direction: the corpus vectors named "W BYCONV" (word -> byte, a truncation) were being
            // executed by BYCONVW @001534 (byte -> word, a widening), and this island made the
            // widening routine behave like a truncation - "a byte like 0xAB whose 32-bit value is
            // positive" is exactly a WORD source seen through the wrong routine. With W BYCONV now
            // dispatched to WCONVBY @001553 and BY WCONV to BYCONVW, the datatype-masked MSGN (bit 7
            // for TYP,BY) is the right sense here: BY WCONV 0x80 -> 0xFFFFFF80, as the functional
            // Wconv.cs and the ND-500 manual say. Kept as text so the wrong turn is not repeated.
            //   if (word.TestObj == 11 && State.Mpc == CsAddr.ByconvSignSelect)
            //   {
            //       condition = Regs.MSgnRaw != 0;
            //       aluCondition = condition;
            //   }
            if (condShield)
            {
                // Restore the live (post-sneak) flags: only the SAMPLE was shielded; the sneak's
                // ALU flags stay authoritative for this word's own ALU (carry chains etc).
                Regs.MZro = liveMZro; Regs.MSgn = liveMSgn; Regs.MSgnRaw = liveMSgnRaw;
                Regs.MCry = liveMCry; Regs.MOvfl = liveMOvfl;
            }
            // Snapshot DPA BEFORE ExecuteBody runs the DEST routing (which may write D,DAC,DPA).
            // The address-arithmetic block below reads this snapshot for AA=2 (AA,DISP), so a
            // same-word D,DAC,DPA write is only visible to the NEXT word's EA computation.
            _dpaForEa = Regs.Dpa;
            // Same one-word delay for the AB,IX1-IX4 scaled index (see the field comment): snapshot
            // X1-X4 BEFORE ExecuteBody so a same-word D,Xn write is only visible to the NEXT word's
            // EA computation. [MOVE_BYTES reverse source-pointer 2026-07-30]
            _x1ForEa = Regs.Wrf[0];
            _x2ForEa = Regs.Wrf[1];
            _x3ForEa = Regs.Wrf[2];
            _x4ForEa = Regs.Wrf[3];
            uint aluResult = ExecuteBody(in word, condition, aluCondition);

            // NOTE: LCZ/AQSLZ sequencer sampling stays PRE-body (the condition evaluated above,
            // like every other condition). A post-decrement variant was tried 2026-08-03 and
            // regressed LoopCounter_SpinUntilZero + RESIWR + RIOM - the calibrated loop totals
            // depend on pre-decrement sampling. The DIV_64 pass-1 in-flight-load case is covered
            // by the LCZ pipe-stage peek in Conditions.Evaluate instead.

            if (pendingWrite && !_orDestHandled)
            {
                // WRITE stores this word's F-bus result [OPEN: write-data source,
                // TICK-MODEL.md]. When the OR destination already routed the result
                // (register write, or memory write via the operand EA), the word's own
                // WRITE is suppressed - the hardware's C,MEMOT "memory request if data
                // operand" conditionality in the flattened model.
                // DATA-side MMS: DOM-mapped virtual writes translate through the data capability;
                // POF/PHYS/ADOM stay physical (see ResolveDataAddress). Translated HERE, only for a
                // write that really happens - a suppressed write must not fault (rung 15).
                RequireMemory().Write(ResolveDataAddress(pendingWriteAddress, pendingWriteMemOp, isWrite: true), pendingWriteWidth, aluResult);
                // The write cycle closes a PLOCK test-and-set (CpuState.MemoryLockHeld).
                State.MemoryLockHeld = false;
            }

            // Commit the descriptor prologue's own READ now that its A-operand has been consumed:
            // the NEXT word's "AA,DATA" needs the descriptor's ADDRESS word here.
            if (descriptorPrologue)
            {
                Regs.Data = descriptorAddressWord;
            }

            // Address arithmetic: MICRO-controlled (AD_ARTI = 1, or plain EA_SAVE words)
            // computes from the AA/AB fields; OCA-controlled ADACT (AD_ARTI = 0) was
            // resolved in the memory phase above from the decoded specifier.
            bool ocaControlled = word.Adact != 0 && word.AdArti == 0;
            if (ocaControlled && word.EaSave != 0)
            {
                // EA1SAVE on an OCA-controlled word latches the OPERAND's effective
                // address (the ADD2 pattern: word 1 saves operand 1's EA for the
                // write-back address path).
                EnsureOcaDecoded(EffectiveDataType(in word));
                if (Regs.OcaKind == 3)
                {
                    Regs.Ea[0] = Regs.OcaEa;
                    Regs.Ea[word.EaSave] = Regs.OcaEa;
                }
                else if (Regs.OcaKind == 2)
                {
                    // CONSTANT operand: the "address" the DAC carries IS the constant value -
                    // an address passed inline. FREEB is the proof case [2026-08-08, traced via
                    // Nd500xCorpus_TraceOneVector on Freeb_Basic_LogSize3]: "freeb $3, $32768"
                    // resolves the element operand with LADDR + EA1SAVE @004403, then uses EA1
                    // both as the freed block's LINK-WORD address (@004374 WRITE old-head) and as
                    // the VALUE pushed into the free-list head slot (@004375 A,DAC,EA1 WRITE).
                    // With constants skipped here EA1 stayed 0, so both writes went to/carried 0.
                    // The functional CpuND500 (canonical) reads the element address as the operand
                    // VALUE (Freeb.cs ReadOperandValue), which for a constant is exactly this.
                    Regs.Ea[0] = Regs.OcaConst;
                    Regs.Ea[word.EaSave] = Regs.OcaConst;
                }
            }
            if (!ocaControlled && (word.Adact != 0 || word.EaSave != 0))
            {
                uint ea = ComputeEffectiveAddress(in word);
                if (word.Adact != 0)
                {
                    Regs.LatchedEa = ea;

                    // EA0 is the DAC's PRIMARY effective-address OUTPUT register: EVERY ADACT drives
                    // the freshly-resolved EA onto EA0, not just the EA_SAVE words ("EA1/2/3SAVE also
                    // latch EA0", MICROCODE-FIELDS.md - EA0 is the common output all saves copy FROM).
                    // The OCA-controlled path already does this (see the BLADDR/EA0 note in the memory
                    // phase, ~line 365); the micro-controlled ADACT path must do the same, otherwise
                    // EA0 goes stale and any following AA,EAO word reads a dead address.
                    //
                    // This is exactly what the D-element (8-byte) STRING move needs. SMOVEDF's element
                    // loop (0o6660-0o6670) resolves the SOURCE-high address with a bare ADACT
                    // (0o6660 "AA,EA1 + AB,IX1 SCAL,IX8", EA_SAVE=0) and then reads the element's LOW
                    // half via "AA,EAO + AB,MARG(+4)" at 0o6662/0o6663 - i.e. it RE-USES EA0 as the
                    // just-resolved element base and displaces it by +4. With EA0 stale at the third
                    // operand's address (0x212C in the corpus D-SMOVN vector) the low half was read
                    // from - and written back to - 0x212C instead of source+4 / dest+4, so the high 32
                    // bits copied correctly while the low 32 bits were fabricated. Driving EA0 on every
                    // ADACT makes the low half faithfully track source+4 / dest+4. [D-element string
                    // move EA0 fix 2026-07-30]
                    Regs.Ea[0] = ea;

                    // D,DAC,REG05 (destination 229) = LOAD B FROM THE ADDRESS UNIT'S RESULT of this
                    // word's ADACT. Carved 2026-09-27 (DacReg05SweepTests, B31 cause 3): the B30 image
                    // has exactly 12 writers and every one is a frame-base commit - INIT_3+3,
                    // DOM_ENTM_4+21, ENTM_4+6, ENTS_N1+4, ENTS_END, ENTF_1+2, ENTF_2+3, ENTSN_END+1,
                    // ENTFN_4+1, RET_SU+8, ENTT_STARTE+10, RETT_USTS+16 - each with ADACT=1 (AA=7 or
                    // AA=5) in the same word and A,BM00 on the ALU side, i.e. the value is the
                    // address the DAC just formed, not the ALU bus. Measured on CPU-STAT's trap
                    // handler: ENTT_STARTE+10 latched EA0 := THA+256 = 0x08001728 in the same tick
                    // and B stayed 0x1A4, so `entt $0xDC,$0x300` never moved B, the `call` after it
                    // framed at old-B+0x18 and `rett` restored P from old-B+20 (= 0x000001A4). The
                    // ENTS/ENTM/RET family never reached this word because TryHandleFrameOp stands in
                    // for them; ENTT, RETT, INIT, ENTF, ENTFN, ENTB run the real microcode and need it.
                    // The router's case 229 keeps the DacReg05 mirror latch; the commit lives here
                    // because ExecuteBody (and its destination write) runs BEFORE this address phase
                    // in Tick(), when EA0 still holds the previous word's address.
                    if (word.Dest == 229)
                    {
                        Regs.B = ea;
                        Regs.DacReg05 = ea;
                    }

                    // PABABM latch (ND-05.020.01 §9.13 @8489), micro-controlled ADACT path: BABM
                    // is 0 EXCEPT when the AB index is scaled by p = 1/8 (SCAL code 4, the >>3 in
                    // Scale()) on an X-register (AB,IX1-IX4 = word.Ab 4-7). In that case the byte
                    // address discards the low 3 index bits and PABABM = the INVERTED three LSBs of
                    // the selected X-register = 7-(Xindex&7) (big-endian bit numbering). Matches the
                    // manual rule and the CpuND500 answer key (BitPosition, Fetch.cs:314). For every
                    // other addressing form BABM = 0 (A,PXBM -> mask 1 -> bit 0). [A,PXBM 2026-07-23]
                    if (word.Scal == 4 && word.Ab >= 4 && word.Ab <= 7)
                    {
                        Regs.Pababm = (~Regs.Wrf[word.Ab - 4]) & 7u;
                    }
                    else
                    {
                        // Not a micro-scaled X index: keep the bit position the OCA decode parked for
                        // a post-indexed TYP,BI operand (0 for every other operand form). The bit
                        // STORES (SET1_BI/STORE_BI/...) re-read the byte through THIS path before
                        // merging A,PXBM into it, and latching 0 here made `bi set1 $1000436606+`
                        // set bit 0 of the right byte whatever W4 said (BitStoreLoadIndexedAbsolute-
                        // Tests: bytes 01 00 00 00 for bit 1, 8, 10, 21) - the swapper's "segment in
                        // use" table was written wrong and the fn-0 pass read it as 0 -> fatal 120B.
                        // [post-indexed bit operands 2026-09-08]
                        Regs.Pababm = (uint)_ocaBitPos;
                    }
                }
                if (word.EaSave != 0)
                {
                    // EA1SAVE/EA2SAVE/EA3SAVE "also latches EA0" (MICROCODE-FIELDS.md).
                    Regs.Ea[0] = ea;
                    Regs.Ea[word.EaSave] = ea;
                }
            }

            if (operandAdvance)
            {
                // Decode the current operand (forced here so the stream position advances even when
                // no use consumed it), then latch it as the ORD,OP1 target IF it is operand 1.
                //
                // ONLY operand index 0 is latched. ORD,OP1 is documented as "OR destination (in
                // next) from FIRST operand specifier" (MICROCODE-FIELDS.md, ORCON.D = 10), not as
                // the previously-advanced operand. The two are the same thing for two-operand
                // instructions, which is why latching unconditionally worked until PUTBF: PUTBFW
                // (0o525) does G,OPS for operand 1 and 0o526 does G,OPS again for operand 2, so an
                // unconditional latch left operand 2 - the bit-offset CONSTANT - as the write-back
                // target, and the WRITE at 0o3544 threw "no stored first operand" because a
                // constant is neither a register nor a memory address.
                //
                // OcaIndex still names the operand being advanced PAST here; it is incremented
                // below. [PUTBF bring-up 2026-07-25]
                EnsureOcaDecoded(EffectiveDataType(in word));
                if (Regs.OcaIndex == 0)
                {
                    Regs.Op1Kind = Regs.OcaKind;
                    Regs.Op1Reg = Regs.OcaReg;
                    Regs.Op1Ea = Regs.OcaEa;
                }
                Regs.OcaKind = 0;
                // Move to the next operand so the direct/inline-operand lookup in
                // EnsureOcaDecoded consults the correct DirectMask/DirectSizes slot.
                Regs.OcaIndex++;
            }

            if (word.Stop != 0)
            {
                State.Stopped = 1;
                return;
            }

            // JMPREL vector source: MIC,VECT (the MICFU dispatch pattern). [OPEN: other
            // vector sources - TICK-MODEL.md.]
            ushort next = Sequencer.Step(ref State, in word, condition, (int)Regs.MicVect);

            // EXUC: execute the sneak word with sequence/stack suppressed. The sneak is
            // the word the sequencer PREFETCHED on its jump guess - i.e. the word at this
            // word's ABS_ADDR field - because the sequencer "picks the jump address from
            // the I-level and guesses that a jump is in progress" (7.2). This is the
            // CPU_READ constant-word trick: NEXT + EXUC + ADDR=CPUMODEL sneak-executes the
            // CS constant word, whose own DEST field deposits its constant (B30: word 7
            // writes SC4, read back at 017135) [dataflow-verified]. A sneak exists after
            // NEXT/RETURN/JMPREL and after any conditional sequence; a 1-cycle
            // unconditional JMP has none (7.3.4).
            if (word.Exuc != 0)
            {
                // The sneak cycle exists when the sequencer needs the extra cycle: always
                // for NEXT/RETURN/JMPREL (7.3.4), and for a conditional word ONLY on the
                // pipeline break (false path chosen) - a taken TRUE-field JMP completes in
                // one cycle with no extra cycle (7.3.1 rule 2). Calibrated against B30
                // SHIFT_ROT@017070 (EXUC + Q*ROT + LCDECR + C,SEQ JMP-self): the spin
                // passes rotate once each; the sneak fires once on loop exit. Executing
                // the sneak on every pass double-decrements LC past zero and hangs.
                bool takeTrue = word.CondSeq == 0 || (condition ^ (word.InvSeq != 0));
                int chosenType = ChosenSequenceType(in word, condition);
                bool sneakRuns = (word.CondSeq != 0 && !takeTrue) || chosenType != Sequencer.TypeJmp;

                // DIV_64's TWO QUOTIENT LOOPS RUN NO SNEAK AT ALL on the break.
                //
                // The shape (Regs.LoopBreakRunsFullExtraPass): EXCYC1 is the loop body and EXCYC2
                // is this word again, so the pair would re-run one complete iteration. This flat
                // one-word-per-Tick model has ALREADY executed that iteration as an ordinary pass,
                // because it samples the loop's exit condition with current values where the
                // hardware samples it two cycles earlier - so running the pair counts it twice.
                //
                // Until 2026-09-21 only EXCYC2 was suppressed, which was worse than either
                // extreme. EXCYC1 alone IS the loop body: at the DIV64L1 break it advanced the
                // remainder's LOW half (@024410, D,SC10) without its HIGH-half partner @024411.
                // From that point the two halves were one step apart and the bit carried out of
                // SC10 bit 31 into SC1 bit 0 was dropped on every pass after. The first wrong
                // quotient bit was 48 of 55 - only the low result word moved, which is why this
                // survived as "DIV_64 loses its last bits" for so long. Modelling the same
                // division in python against a uctrace dump put it exactly there: model and engine
                // agree on SC1, SC10 and Q for 24 steps, then the engine writes SC10 twice on the
                // loop-1 exit and its SC1 is wrong by 2, then 4, then 8 - one lost bit doubling
                // every pass. 24 random D divides: 0 of 24 exact before, 24 of 24 bit-exact
                // against the correctly rounded quotient after.
                //
                // SCOPED TO THE TWO DIV_64 LOOP WORDS, and the counter-example is why. Applying it
                // to every loop of this shape breaks Boot_WithAccpController_AssemblesCpuparFrame:
                // its CPUPAR payload word 6 goes from the [V] observed 0x0B to 0x2E (and the frame
                // check after it from 0xD3 to 0x9A), so some loop on the boot path genuinely needs
                // the EXCYC1 pass it has always had. Both readings cannot be right for every loop,
                // and the observed boot frame is hardware evidence; the divide is measured against
                // arithmetic. Each keeps what it can prove until a microcode site separates them.
                if (Regs.LoopBreakRunsFullExtraPass
                    && (State.Mpc == CsAddr.Div64L1Loop || State.Mpc == CsAddr.Div64L2Loop))
                {
                    sneakRuns = false;
                }
                if (sneakRuns)
                {
                    // Snapshot the micro-flags BEFORE the sneak's ALU runs: the next word's
                    // condition sample pre-dates the sneak in the real pipeline (see
                    // _condSnapValid - the DIV4 restore-branch evidence).
                    _condSnapMZro = Regs.MZro; _condSnapMSgn = Regs.MSgn; _condSnapMSgnRaw = Regs.MSgnRaw;
                    _condSnapMCry = Regs.MCry; _condSnapMOvfl = Regs.MOvfl;
                    _condSnapValid = true;
                    int sneakAddress = word.AbsAddr & (ControlStore.WordCount - 1);
                    ref readonly Microword sneak = ref Cache.Words[sneakAddress];
                    bool sneakCondition = false;
                    bool sneakAluCondition = false;
                    if (sneak.CondAlu != 0 || sneak.CSave != 0)
                    {
                        sneakCondition = Conditions.Evaluate(Regs, sneak.TestObj);
                        // The C,ALU op select must read the ALU half of a SPLIT condition
                        // (COND,AQSLZ -> Q0), exactly like the main path - a sneak-executed
                        // divide word (DIV_64's EXCYC2 below IS @024411/@024441) picks
                        // add/subtract by Q0, not by LCZ. [DIVD 2026-08-03]
                        sneakAluCondition = Conditions.EvaluateAlu(Regs, sneak.TestObj);
                    }
                    if (sneak.CSave != 0)
                    {
                        // A sneak word's CSAVE shifts the saved-condition pair exactly like a
                        // main-path word. Proven by the ASIND |x|=1 exit: the constant word
                        // @020170 (sneak-executed by @026337 to deposit pi/4-low -> SC10)
                        // carries CSAVE + COND,MZRO, and that THIRD shift is what moves the
                        // sign condition saved at @026302 out of SAVC1 so @026340/@026341's
                        // COND,SAVC1 legs pick the +/-pi/2 build instead of FZRO. Dropping
                        // sneak CSAVEs left SavedCond1 stale and asin/acos_D(|x|=1) stored 0.
                        // [asin_D special path 2026-08-08]
                        Regs.SavedCond2 = Regs.SavedCond1;
                        Regs.SavedCond1 = sneakCondition ? 1 : 0;
                    }
                    // Item 65: the sneak word gets the SAME memory phase as a main-path word.
                    // Before this, a sneak ran its conditions, its CSAVE shift, its ALU, its
                    // destination and its LCDECR, but the memory phase in Tick only ever operated
                    // on `word` - so a sneak word's READ or WRITE simply never happened. 20 of the
                    // 345 EXUC words in MICRO-5800-B30 have a target carrying READ or WRITE.
                    // Measured cost of the omission: PWCONV. @020660 carries EXUC to DES_INR_1
                    // @020720, which is "... LCDECR ... READ EA1SAVE ADACT AA,EA1 AB,MARG". The
                    // engine took its LCDECR (LC 1 -> 0, so the read loop exits a pass early) and
                    // dropped its READ, so the fifth source byte - the one holding both the last
                    // digit and the sign nibble - was never fetched.
                    ExecuteMemoryPhase(in sneak, out uint sneakWriteAddress, out int sneakWriteMemOp,
                        out int sneakWriteWidth, out bool sneakPendingWrite);
                    uint sneakResult = ExecuteBody(in sneak, sneakCondition, sneakAluCondition);
                    if (sneakPendingWrite && !_orDestHandled)
                    {
                        // Same commit the main path does: the OR destination may already have routed
                        // the result, in which case the word makes no memory request at all.
                        RequireMemory().Write(
                            ResolveDataAddress(sneakWriteAddress, sneakWriteMemOp, isWrite: true),
                            sneakWriteWidth, sneakResult);
                        State.MemoryLockHeld = false;
                    }
                    // ... and the MICRO-controlled address arithmetic, for the same reason. Without
                    // it the sneak's own ADACT never latches, so the read above consumes whatever EA
                    // the previous MAIN word left behind and the next word inherits a stale EA1/EA2.
                    // Mirrors the main-path block after the WRITE commit in Tick; the OCA-controlled
                    // case (AD_ARTI = 0) is deliberately NOT handled here - a sneak word never
                    // carries a decoded operand specifier.
                    if (!(sneak.Adact != 0 && sneak.AdArti == 0) && (sneak.Adact != 0 || sneak.EaSave != 0))
                    {
                        uint sneakEa = ComputeEffectiveAddress(in sneak);
                        if (sneak.Adact != 0)
                        {
                            Regs.LatchedEa = sneakEa;
                            Regs.Ea[0] = sneakEa;
                        }
                        if (sneak.EaSave != 0)
                        {
                            Regs.Ea[0] = sneakEa;
                            Regs.Ea[sneak.EaSave] = sneakEa;
                        }
                    }
                    SneakFiredCount++;

                    // EXCYC2 (7.3.5 rule 2): "If EXUC is TRUE in the conditional sequence
                    // instruction and EXUC is TRUE in the EXCYC1, the EXCYC2 is executed at
                    // all pipeline levels." The second prefetched word is EXCYC1's own
                    // predicted target (its ABS_ADDR - by convention 7.3.1/6 that is the word
                    // after it), executed with sequence/stack suppressed like EXCYC1.
                    //
                    // The LOOP-BODY exception below is unchanged: EXCYC2 is suppressed when it
                    // would re-execute the breaking word itself. For the two DIV_64 loop words
                    // this block is never reached - their break runs no sneak at all (above).
                    //
                    // Measured 2026-09-21: running it here unsuppressed doubles the integer
                    // divide's quotient (DivWord_SignMatrix expected 6, got 13) and doubles every
                    // D divide too. The suppression stays.
                    if (word.CondSeq != 0 && sneak.Exuc != 0)
                    {
                        SneakSecondCycleOpportunityCount++;
                        int sneak2Address = sneak.AbsAddr & (ControlStore.WordCount - 1);
                        if (sneak2Address != State.Mpc)
                        {
                            ref readonly Microword sneak2 = ref Cache.Words[sneak2Address];
                            bool sneak2Condition = false;
                            bool sneak2AluCondition = false;
                            if (sneak2.CondAlu != 0)
                            {
                                sneak2Condition = Conditions.Evaluate(Regs, sneak2.TestObj);
                                sneak2AluCondition = Conditions.EvaluateAlu(Regs, sneak2.TestObj);
                            }
                            ExecuteBody(in sneak2, sneak2Condition, sneak2AluCondition);
                            SneakSecondCycleExecutedCount++;
                        }
                    }
                }
            }

            // Instruction dispatch: a fetch of the next assembly instruction makes the
            // microprogram "start execution in the map address of the fetched
            // instruction" (ND-05.022.1 section 4.1) - the IMAP lookup replaces the
            // sequencer's computed target (whose jump field points at the following word
            // by convention, rule 7.3.1/6).
            if (instructionFetch)
            {
                RouteBranch(in word, condition);
                if (_suppressFrameOpOnce)
                {
                    // CALLG stop-at-entry (the G,COOPS @003717 after the CALLG transfer @003714). The
                    // G,COOPS still marks the instruction boundary (GoopsFlag below), but we do NOT
                    // fetch/dispatch the callee's ENTER here: a single-instruction CALLG must retire
                    // AT the entry point (P = target) with the ENTER as the NEXT macro instruction,
                    // matching the functional CpuND500 answer key. Skipping the fetch also avoids
                    // running the ENTER's frame-op stand-in inline (which would flow past it and
                    // desync). Only ever set on the CALLG-only CS 003714 path. [CALLG 2026-08-04]
                    //
                    // NOT harmless to leave `next` as the sequencer target (2026-09-08): that target
                    // is INIT_1 @003720, the microcode's inline frame-op continuation, whose TYP,DR
                    // reads take the type from the CURRENT instruction - CALLG, IMAP type -1 - so the
                    // very next tick threw "Data type 7 memory access not implemented" at @003721 and
                    // the station stopped the CPU (octobus swapper, fn-9 pass, `1000012057 callg
                    // b.40,$0`; ND5000UC run659). The single-step corpus never saw it because a
                    // vector ENDS on the boundary. In Macro frame-op mode the callee's ENTER is the
                    // stand-in's job, so the next tick must be an ordinary fetch: continue at the
                    // NOOP fetch word 0o202, the same "fetch the next instruction" word the MON
                    // resume uses. Pinned by CallgThenEnterTests.
                    _suppressFrameOpOnce = false;
                    next = 130;   // 0o202 - the lone G,OOPS prologue microword
                }
                // A segment-31 MON call parks the CPU inside RouteBranch (RouteCallSubroutine sets
                // State.Stopped after handing off to the MonitorCallSink). Do NOT fetch/dispatch the
                // instruction at the resume point in that case - that would advance P past the resume
                // address (P := L) and execute an instruction while parked. The transport resumes us
                // later at Regs.P. Every other fetch word leaves State.Stopped clear here. [MON seam 2026-07-24]
                else if (State.Stopped == 0)
                {
                    next = FetchAndDispatch();
                }
            }

            // RUNG-18 (2026-09-10): carry the pending-call (CALL->ENTS) state across a context switch.
            // A CALL sets PendingCallReturn (the ENTS-frame arming) but it is NOT in the ND-500 register
            // block CNTXTSAVE/CNTXTLOAD copy, so a process page-faulted at its callee's ENTS fetch loses
            // it across the swapper's save/restore and the resumed ENTS builds no frame (B stays stale ->
            // 2067B). Stash it keyed by the context-block base (DPA) when CNTXTSAVE writes that block, and
            // restore it when CNTXTLOAD restores that block's registers. traceCs is the microword that just
            // ran, so DPA/L already hold this word's results. Single-instruction ENTS ISE vectors never
            // execute these routines, so the golden-vector sweep is untouched.
            if (traceCs == CsAddr.CntxtSaveDpaSet)
            {
                if (Regs.PendingCallReturn != 0)
                {
                    uint n = Regs.PendingCallArgCount;
                    uint[] addrs = n == 0 ? System.Array.Empty<uint>() : new uint[n];
                    for (uint i = 0; i < n && i < (uint)Regs.PendingCallArgAddresses.Length; i++)
                        addrs[i] = Regs.PendingCallArgAddresses[i];
                    _pendingCallStashByBlock[Regs.Dpa] = (Regs.PendingCallReturn, n, addrs);
                }
                else
                {
                    _pendingCallStashByBlock.Remove(Regs.Dpa); // this block was saved with no pending call
                }
            }
            else if (traceCs == CsAddr.CntxtLoadLRestored
                     && _pendingCallStashByBlock.TryGetValue(Regs.Dpa, out var stashed))
            {
                Regs.PendingCallReturn = stashed.ret;
                Regs.PendingCallArgCount = stashed.argCount;
                for (uint i = 0; i < stashed.argCount && i < (uint)stashed.argAddrs.Length
                                 && i < (uint)Regs.PendingCallArgAddresses.Length; i++)
                    Regs.PendingCallArgAddresses[i] = stashed.argAddrs[i];
                _pendingCallStashByBlock.Remove(Regs.Dpa);
            }

            // The constant mismatch routine has returned to the word it was called for.
            if (_cmisReturn >= 0 && next == _cmisReturn)
            {
                _convertDestFromDeliveryType = _cmisSavedConvertDest;
                _cmisReturn = -1;
            }

            // A constant mismatch raised while this word ran (a decode the start-of-word check could
            // not foresee): the hardware branch happens after the word, and the routine returns to
            // the word the sequencer chose. See TryConstantMismatchBeforeWord for the normal case.
            if (_ecmbType >= 0)
            {
                TakeConstantMismatchBranch(next);
                next = State.Mpc;
            }

            Regs.GoopsFlag = instructionFetch ? 1 : 0;
            if (instructionFetch && DebugPTraceEnabled)
            {
                // Macro-instruction boundary: record the P about to execute (control-flow ground truth).
                DebugPTraceRing[(int)(DebugPTraceCount & 8191)] = Regs.P;
                DebugPTraceCount++;
            }

            // Emit the state-change line for the word that just ran, now that the sequencer has
            // chosen the next address (so the trace shows where control actually goes).
            if (StateTrace != null)
            {
                StateTrace.End(this, traceCs, in word, next);
            }

            State.Mpc = next;
        }

        /// <summary>
        /// Applies assembly-level branch routing on an instruction-fetch word before the
        /// next opcode is fetched (ND-05.022.1 section 4.1).
        /// </summary>
        /// <remarks>
        /// Unconditional GO: the fetch word carries TBC,NPCREL (JUMPEND@000541) - the next
        /// instruction address is NPC (the branch instruction's start) + the direct
        /// displacement. Conditional IF: G,OOPS,T/F with TBC,NEXT + ABR,NPCREL
        /// (IFEQL@000544) - true(T)/false(F) takes the ABR alternative (branch); the other
        /// state falls through sequentially. The displacement bytes are ALWAYS consumed so
        /// the sequential route lands after them. Displacement width = the instruction's
        /// data type (GOB/GOH/GOW share one entry, distinguished by IMAP OPTYP);
        /// sign-extended [D].
        /// </remarks>
        private void RouteBranch(in Microword word, bool condition)
        {
            if (word.Get == 4 || word.Get == 7 || word.Get == 14)
            {
                if (word.Tbc == 3) // TBC,NPCREL - unconditional relative branch
                {
                    Regs.P = Regs.Npc + ReadDirectDisplacement();
                }
                else if (word.Tbc == 1) // TBC,SUBR - macro CALL subroutine control transfer
                {
                    RouteCallSubroutine();
                }
                return;
            }

            // G,OOPS,T (5) / G,OOPS,F (6): break to the ABR route on the named state.
            bool taken = word.Get == 5 ? condition : !condition;
            switch (word.Abr)
            {
                case 0: // ABR,(none) - "No alternative branch" (MICROCODE-FIELDS.md ABR bits 52-51).
                {
                    // INVERTED SENSE relative to case 2, and this is the whole subtlety. With no
                    // alternative branch the ABR route is plain fall-through, so it is the
                    // PREFERRED route that carries the jump: the target cached by the preceding
                    // word's TBC,PREL. A bare `return` here would fall through ALWAYS, so every
                    // LOOP would execute exactly once - and silently, with no throw to reveal it.
                    //
                    // WHY "preferred == a P-relative branch" is safe to assume for ABR=0: it was
                    // surveyed, not guessed. The B30 image has 26 G,OOPS,T/F words; the 14 with no
                    // ABR mnemonic are ALL conditional-branch instructions whose taken path is
                    // P-relative - LOOPIB/LOOPIH/FLOOPIB (0o573, 0o577), LOOPDH/FLOOPDB (0o615,
                    // 0o621), IFSTH/IFNSTB/IFNSTH (0o3654, 0o3661, 0o3666), LOOP_IOV_B/H and
                    // LOOPB_1 (0o3673, 0o3700, 0o3705), and the FLOOP/DLOOP ends (0o27416..0o27424).
                    // Every one pairs TBC,NEXT on itself with a TBC,PREL on an earlier word.
                    //
                    // Target is Npc + displacement (the instruction START, not the post-displacement
                    // P). AUTHORITATIVE: the functional CpuND500 answer key, Loopi.cs:174 -
                    // `regs.P = (uint)((long)fi.StartAddress + displacement)`.
                    //
                    // Polarity cross-check on LOOPIB: 0o572 does CSAVE COND,MSORZ, latching signed
                    // "index <= limit" into SAVC1; 0o573 is G,OOPS,F, which breaks to the
                    // alternative (falls through) when the condition is FALSE, i.e. branches when
                    // index <= limit. That is exactly the documented LOOPI operation, "if index <=
                    // limit then P + displacement -> P". [TBC conditional-branch bring-up 2026-07-25]
                    uint displacement = ReadDirectDisplacement();
                    if (!taken)
                    {
                        Regs.P = Regs.Npc + displacement;
                    }
                    return;
                }
                case 2: // ABR,NPCREL - the alternative route IS the branch; taken selects it.
                {
                    uint displacement = ReadDirectDisplacement();
                    if (taken)
                    {
                        Regs.P = Regs.Npc + displacement;
                    }
                    return;
                }
                default:
                    // ABR 1 (ABR,NEXT) and 3 (ABR,NEXTL) reach this throw. SURVEYED 2026-08-30,
                    // not guessed, and the survey says NEITHER IS REACHABLE in the B30 image - so
                    // this throw is correct and complete for this control store, and implementing
                    // them would add unvalidatable code.
                    //
                    // Raw field counts across all 16384 words are MISLEADING (ABR=1: 20, ABR=3: 6).
                    // ABR is only consumed on fetch/branch words, so restrict to those:
                    //   ABR=1 -> 0 reachable. All 20 raw sites carry GET=0, i.e. no fetch at all.
                    //   ABR=3 -> 1 reachable, at 0o646 - but that word is GET=7 (G,COOPS) with
                    //            TBC=1 (TBC,SUBR), which this method routes to RouteCallSubroutine
                    //            and RETURNS from ABOVE this switch. So it never arrives here.
                    // 0o646 is in the CALL family (MICRO-5800-B30.LABE: CALL_1 000647* 000646), and
                    // ABR,NEXTL - "CALCULATE NEXT ADDRESS TO LINK REGISTER" - is exactly what
                    // RouteCallSubroutine already does (return address -> L). The ABR field is
                    // naming the same action the TBC,SUBR path implements.
                    //
                    // Sweep self-check: restricted to G,OOPS,T/F words the distribution is
                    // ABR=0 -> 14 and ABR=2 -> 12, total 26, which REPRODUCES the independent count
                    // in case 0's comment above ("The B30 image has 26 G,OOPS,T/F words; the 14 with
                    // no ABR mnemonic..."). Two measurements taken years apart agreeing is what says
                    // the sweep is right.
                    throw new InvalidOperationException(
                        $"Conditional fetch with ABR value {word.Abr} not implemented yet");
            }
        }

        /// <summary>
        /// What happens after the sink TOOK a segment-31 MON call. The stop record is in the
        /// message; the CPU either parks (the transport restarts it from C#) or, with
        /// <see cref="NativeMonitorCallExit"/>, continues in the real microcode at LOCK_QUE ->
        /// CALL_END9 on the next Tick. The pending-call state is dropped either way: no ENTER runs
        /// for a MON call, and the microcode's later MSG_CONMC restart resumes at P = L with a
        /// fresh EXECUTE, not through the flat model's argument-passing stand-in.
        /// </summary>
        private void LeaveTakenMonitorCall()
        {
            if (!NativeMonitorCallExit)
            {
                State.Stopped = 1;
                return;
            }

            Regs.PendingCallArgCount = 0;
            _suppressFrameOpOnce = false;
            _monitorCallNativeExitPending = true;
        }

        /// <summary>
        /// TBC,SUBR control transfer for the macro CALL family (CS 000646, the CALL fetch word
        /// carrying G,COOPS + TBC,SUBR + READ ADACT). ND-500 CALL &lt;&lt;subr addr&gt;&gt;,&lt;argcount&gt;,
        /// &lt;args...&gt; jumps to the subroutine entry point and leaves the return address in the
        /// link register L - exactly as the functional CpuND500 Call() does
        /// (regs.L = StartAddress + TotalLength; regs.P = target).
        /// </summary>
        /// <remarks>
        /// At this fetch word the memory phase has ALREADY consumed the argcount specifier, so
        /// Regs.P points at the byte AFTER the CALL's fixed operands = the return address for a
        /// 0-argument call. The subroutine target is operand[0] - a bare 4-byte direct address
        /// captured into Regs.Dpa when the DirectMask allow-list decoded it at dispatch (a
        /// constant :S argcount specifier does NOT overwrite Dpa). Verified empirically on the
        /// swapper's CALL @ P=0x08000052: entering 000646 Dpa=OcaConst=0x080081A5 (which is an
        /// ENTS entry point, opcode 0xB8), argcount byte 0x00, and P advances to the 0x08000058
        /// return address. [CALL transfer bring-up 2026-07-23]
        ///
        /// Two forms both handled here now:
        ///  - argcount != 0: the ND-500 passes N argument effective addresses. We decode each argument
        ///    operand specifier (advancing P) and stash the EAs in Regs.PendingCallArg* for the ENTER
        ///    to copy into the frame (functional CpuND500 Call.cs + Ents.cs). [CALL args 2026-07-24]
        ///  - target segment 31 (bits 31..27 == 0x1F): a SINTRAN MON monitor call - NOT a normal jump.
        ///    The microcode sets P := L and hands the call to SINTRAN on the ND-100 via the mailbox;
        ///    we route it through MonitorCallSink. When no sink is attached (standalone run) it throws.
        ///    The swapper's CALL 0xF80000FF is one: low bits = 0xFF = 255 decimal = <b>377 OCTAL</b>,
        ///    i.e. this is <b>MON 377B</b>, the swapper's self-announce (N5SWAP) - NOT "MON 255B", and
        ///    NOT PIOCM (that is the ND-100's MON 255B, an unrelated call; the old label here confused
        ///    a decimal MON number with the octal "B" notation). Verified: the disassembler decodes the
        ///    same bytes as "MON 377B" (NDInsight swapper-k01-pseg.asm:10535) and the call site
        ///    P=0x0800823F is pinned as the announce in GATE1-SWAPPER-COLDSTART-TRACE-ANALYSIS-2026-07-21.
        ///    The transport (park, mailbox answer, restart, result write-back) is the octobus lane -
        ///    see the CARVER-REQUEST doc. [MON label corrected 2026-07-25]
        /// </remarks>
        /// <summary>
        /// Captures the <paramref name="argCount"/> argument effective addresses that follow a
        /// CALL/CALLG in the instruction stream into <see cref="Registers.PendingCallArgAddresses"/>,
        /// advancing <see cref="Registers.P"/> past each specifier, then publishes
        /// <see cref="Registers.PendingCallArgCount"/>.
        /// </summary>
        /// <remarks>
        /// SHARED by the two macro control-transfer paths that pass arguments by address:
        ///  - the direct-address CALL (<see cref="RouteCallSubroutine"/>), and
        ///  - the general-operand CALLG transfer at <see cref="CsAddr.CallG1"/>.
        /// Both instructions are followed by an argcount specifier (operand 1) and that many argument
        /// operand specifiers (operands 2..N). Each names a MEMORY operand whose EFFECTIVE ADDRESS
        /// (not value) is passed to the callee; the microcode's arg loop (LC = argcount, D,LC at CS
        /// 000646) computes those EAs and the ENTER instruction copies them into the frame at
        /// [B+20 + i*4] with the count at [B+16]. We decode each specifier here with the normal
        /// operand path (advancing P past it) - mirroring functional CpuND500 Call.cs
        /// (PendingCallArgAddresses[i] = arg EA). A normal call's ENTER copies them into the frame;
        /// a segment-31 MON passes them to the sink (SINTRAN writes results back through those same
        /// addresses). After it returns, P sits at the return address (past the arguments).
        /// Extracted from RouteCallSubroutine so the CALLG path captures arguments identically rather
        /// than a copy. [CALL argument-passing 2026-07-24; shared with CALLG 2026-08-10]
        /// </remarks>
        private void CaptureCallArguments(uint argCount)
        {
            for (uint i = 0; i < argCount && i < 256; i++)
            {
                Regs.OcaKind = 0;   // force a fresh decode of the next operand specifier
                Regs.OcaIndex++;    // advance the operand slot (keeps DirectMask/DirectSizes indexing correct)
                EnsureOcaDecoded();

                // CALL/CALLG arguments MUST be memory operands - the callee receives an address. A
                // constant (OcaKind 2) or register (OcaKind 1) argument is an illegal operand specifier
                // on the ND-500 (functional Call.cs traps IOS). Throw loudly rather than pass a bogus
                // EA; no such case is reached in the swapper. [CALL argument-passing 2026-07-24]
                if (Regs.OcaKind != 3)
                {
                    throw new InvalidOperationException(
                        $"CALL argument {i} at P=0x{Regs.Npc:X8} is not a memory operand " +
                        $"(OcaKind={Regs.OcaKind}) - address-passing requires a memory operand");
                }
                Regs.PendingCallArgAddresses[i] = Regs.OcaEa;
            }

            Regs.PendingCallArgCount = argCount; // both paths publish the captured arg count
        }

        private void RouteCallSubroutine()
        {
            // Capture the fixed operands BEFORE decoding any arguments: the target is operand[0]
            // (Dpa, the direct 4-byte literal) and the count is operand[1] (OcaConst, decoded in
            // this word's memory phase). Decoding argument specifiers below advances P and reuses
            // the OCA, so read both now.
            uint target = Regs.Dpa;         // operand[0] = the subroutine entry-point address
            uint argCount = Regs.OcaConst;  // operand[1] = argcount specifier

            // Argument passing: decode the argCount argument specifiers that follow, advancing P past
            // them and stashing their effective addresses. Shared with the CALLG transfer path (see
            // CaptureCallArguments). [CALL argument-passing 2026-07-24]
            CaptureCallArguments(argCount);

            uint returnAddress = Regs.P;         // P now points past operand[0], argcount, and the arguments

            uint segment = (target >> 27) & 0x1F;
            if (segment == 31)
            {
                // SINTRAN MON monitor call (e.g. the swapper's CALL 0xF80000FF = MON 377B, the
                // self-announce; 0xFF = 255 decimal = 377 OCTAL - see the remarks above).
                // The ND-5000 does NOT jump: the microcode's indirect-segment path sets P := L (the
                // resume point after the MON returns), builds a MOCALL stop record, and hands the call
                // to SINTRAN on the ND-100 via the mailbox. The MON number is the low bits of the
                // segment-31 target. We route it out through the MonitorCallSink; the transport (park,
                // mailbox answer, 3MONCO restart, result write-back) is the octobus/mailbox lane's.
                // [MON-call seam 2026-07-24]
                Regs.L = returnAddress;   // microcode does P := L before parking [V pseudocode 3.8]
                Regs.P = returnAddress;   // resume here once the MON call has been serviced
                ushort monNumber = (ushort)(target & 0x07FFFFFF);

                if (MonitorCallSink != null &&
                    MonitorCallSink.OnMonitorCall(monNumber, argCount, Regs.PendingCallArgAddresses, returnAddress))
                {
                    // Taken to the ND-100: park (stop stepping) until the transport restarts us, or
                    // hand the exit to the microcode (NativeMonitorCallExit). The sink has recorded
                    // the stop. Do NOT arm the ENTER pending-call state - no entry-point ENTER runs
                    // for a MON call.
                    LeaveTakenMonitorCall();
                    return;
                }

                // No sink attached (standalone run - no ND-100), or the sink declined: an honest halt.
                // Servicing this needs the mailbox/SINTRAN transport (see the CARVER-REQUEST doc).
                // Print the MON number in OCTAL with the "B" suffix (ND convention) AND in decimal.
                // The old message formatted the DECIMAL value with a "B" suffix, which read as
                // "MON 255B" for what is really MON 377B - a base-notation trap that sent a whole
                // analysis session after the wrong monitor call. [MON label corrected 2026-07-25]
                throw new InvalidOperationException(
                    $"CALL to segment 31 (SINTRAN MON {Convert.ToString(monNumber, 8)}B = {monNumber} decimal) " +
                    $"target=0x{target:X8} at P=0x{Regs.Npc:X8}: " +
                    "no MonitorCallSink attached - needs the ND-100/mailbox transport to service the MON call");
            }

            // Normal subroutine call: jump to the entry point and arm the following ENTER's frame-build.
            Regs.L = returnAddress;                 // link register holds the return address (functional Call(): regs.L)
            Regs.PendingCallReturn = returnAddress; // arm the following ENTER's frame-build (ISE if absent)
            Regs.P = target;                        // jump to the subroutine entry point
            // Stop AT the callee's ENTER, exactly as the CALLG transfer @003714 already does (see
            // the _suppressFrameOpOnce block in Tick). A single-instruction CALL must retire at the
            // entry point with the ENTER as the NEXT macro instruction: the corpus pins
            // "call $4352,$0,$0" as ending at P = 4352 with B UNCHANGED, and without this the
            // CALL's own G,COOPS fetched and ran the callee's ENTS stand-in inline, moving B by the
            // frame size (0x10000 -> 0x10020) inside what the harness counts as one instruction.
            // The ENTER is not skipped, only deferred to the next boundary - the same split the
            // CALLG path has had since 2026-08-04, and PendingCallReturn above still arms it.
            _suppressFrameOpOnce = true;
        }

        /// <summary>
        /// Reads the branch instruction's direct displacement (width per the instruction
        /// data type, sign-extended) and advances P past it.
        /// </summary>
        private uint ReadDirectDisplacement()
        {
            IMicroMemory memory = RequireMemory();
            // Prefer the width the microcode NAMED via G,DIR1/2/4 over the one inferred from the
            // instruction data type. For the LOOP family the two genuinely differ - operand type
            // and displacement width are independent there ("W LOOPI:B" = word operands, byte
            // displacement) - and the G,DIR code is the authoritative statement of the latter.
            // One-shot: consumed here so a later branch cannot reuse a stale width.
            int width;
            if (_pendingDirectWidth > 0)
            {
                width = _pendingDirectWidth;
                _pendingDirectWidth = -1;
            }
            else
            {
                width = Regs.InstrDt switch
                {
                    2 => 2, // H
                    3 => 1, // BY
                    _ => 4, // W and unknown
                };
            }
            uint raw = ReadProgram(memory, Regs.P, width);
            Regs.P += (uint)width;
            return width switch
            {
                1 => (uint)(int)(sbyte)raw,
                2 => (uint)(int)(short)raw,
                _ => raw,
            };
        }

        /// <summary>
        /// Fetches the next macro opcode from the instruction stream at P (one byte, or
        /// two bytes when the first is a 0xFC-0xFF prefix), advances P, and returns the
        /// IMAP entry.
        /// </summary>
        /// <remarks>
        /// The ND-500 uses the top FOUR byte values 0xFC/0xFD/0xFE/0xFF as two-byte opcode
        /// prefixes (each opens a 256-entry extended group - the reconstructed IMAP has
        /// 170/216/229/225 entries under them, e.g. 0xFE03 = CLRK). There are NO one-byte
        /// opcodes in 0xFC-0xFF, so the range test is unambiguous. (0xF4-0xFB in this range
        /// are only ever OPERAND specifiers - pre-indexed - decoded in EnsureOcaDecoded, never
        /// fetched as an opcode.) Was previously 0xFF-only, which mis-fetched every 0xFC/FD/FE
        /// two-byte instruction as a bogus one-byte opcode - the swapper hit it at CLRK. [2026-07-22]
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the opcode is not in the reconstructed dispatch map.
        /// </exception>
        /// <summary>
        /// Reads the opcode at the current <c>P</c> into <see cref="Registers.InstrOpcode"/>
        /// without dispatching to it and without advancing <c>P</c> - the G,TOOPS "look at the
        /// target instruction" fetch.
        /// </summary>
        /// <remarks>
        /// ND-05.020.01 section 2432: "G,TOOPS is used to test if the target instruction is ENTT,
        /// ENTM, etc., and it only needs IMAP information." Its one caller is the GET switch; see
        /// the long note on <c>case 14</c> there for the measured trap-entry sequence this serves.
        ///
        /// An opcode with no dispatch-map entry is NOT an error here. This is a look, and the four
        /// conditions it feeds all answer "no, the target is not a CALL/ENTM/ENTT/JUMPG" for an
        /// unknown byte - which is the right answer, and is how the microcode detects a trap
        /// handler that does not start with an ENTT (ND-05.020.01:3222, "THM, trap handler
        /// missing"). Throwing would turn a condition the machine is designed to test into a crash.
        /// </remarks>
        private void PeekInstructionForTest()
        {
            IMicroMemory memory = RequireMemory();
            uint b0 = ReadProgram(memory, Regs.P, 1);
            Regs.InstrOpcode = b0 >= 0xFC
                ? (int)((b0 << 8) | ReadProgram(memory, Regs.P + 1, 1))
                : (int)b0;
        }

        private ushort FetchAndDispatch()
        {
            IMicroMemory memory = RequireMemory();
            // Guard the frame-op stand-in loop: a chain of ENTER/RETURN ops that never reaches a
            // real (microword-dispatched) instruction - e.g. a RET whose [B+4] points at another
            // RET/ENTS, which can happen for garbage-seeded sweep vectors - would otherwise spin
            // forever and crash the test host. Cap it and throw (surfaces as UNSUPPORTED in the
            // sweep, a clear error in real runs) rather than hang. No legitimate program chains
            // this many frame ops with no instruction between them. [ENTS/RET stand-in 2026-07-23]
            int frameOpGuard = 0;
            while (true)
            {
                Regs.Npc = Regs.P;
                uint b0 = ReadProgram(memory, Regs.P, 1);
                int opcode;
                if (b0 >= 0xFC)
                {
                    opcode = (int)((b0 << 8) | ReadProgram(memory, Regs.P + 1, 1));
                    Regs.P += 2;
                }
                else
                {
                    opcode = (int)b0;
                    Regs.P += 1;
                }

                // THE FETCH ITSELF FAULTED (page fault / protect violation on the instruction
                // side): ReadProgram raised the trap and returned 0. There is no instruction to
                // dispatch - the hardware takes the trap with P still at the faulting instruction
                // and TRAP_SAM records it. Do not decode the zero: on ND5000UC run668 (2026-09-08)
                // the first fetch of a freshly loaded process at 0x08000004, whose page SINTRAN had
                // not paged in yet, fell through to "Opcode 0 has no entry in the reconstructed
                // dispatch map" and the station stopped the CPU instead of posting the page fault
                // the swapper is waiting for.
                if (_pendingTrap)
                {
                    Regs.P = Regs.Npc;
                    return CsAddr.Trap;
                }
                // An instruction really starts here: the post-fault two-deep A,IAC,P port
                // (Registers.TrapP1) is over. NOT above the pending-trap check: a data fault's word
                // usually carries the next fetch (G,OOPS) in the same tick, so this routine is
                // entered with the trap pending and the trap path must still read the faulting
                // instruction's start from the port.
                Regs.TrapP1Armed = false;

                if (!DispatchMapB30.TryLookup(opcode, out DispatchEntry entry))
                {
                    throw new InvalidOperationException(
                        $"Opcode {Convert.ToString(opcode, 8)} (octal) at P={Regs.Npc:X8} has no entry in the reconstructed dispatch map");
                }

                // New instruction: publish the IMAP decode metadata for the OR-logic and
                // invalidate the OCA (the next operand access lazily decodes its specifier).
                Regs.InstrRin = entry.Rin;
                Regs.InstrDt = entry.DataType;
                _ecmbType = -1;   // a constant mismatch request never survives into the next instruction
                _cmisReturn = -1;
                // The instruction register itself, for the four "MACROINSTR. IS x" conditions
                // (COND,CALL/ENTM/ENTT/JUMPG). ND-05.020.01:2432 - those tests "only need IMAP
                // information", so publishing the opcode here, beside the other IMAP fields, is
                // exactly where the hardware has it. Set for G,OOPS, G,COOPS and G,TOOPS alike:
                // all three come through this fetch, and the trap-entry path at TRAP_START uses
                // G,TOOPS specifically to load the handler's first instruction before testing it.
                Regs.InstrOpcode = opcode;
                _convertDestFromDeliveryType = false;   // cleared per instruction; set when an AAP2 CTF/CTI convert issues
                _aapImulPending = false;                // a Q,F IMUL product never survives its instruction (see _aapImulPending doc)
                Regs.LaValid = false;                   // look-ahead resumes tracking the live fetch pointer (Registers.La doc)
                // Regs.Fo/Fu are deliberately NOT cleared here: the instruction's terminating
                // G,OOPS word IS the word that dispatches the next instruction, so a clear at
                // dispatch wipes the just-retired instruction's FO/FU before any observer (the
                // corpus trap checker, a future MOCALL TRAPN path) can read them. They behave as
                // ST data-status bits: set by a float op whose result saturated/flushed, held
                // until the next float op or an explicit status load rewrites them.
                Regs.DirectMask = entry.DirectMask;
                Regs.DirectSizes = entry.DirectSizes;
                Regs.OcaIndex = 0;
                Regs.OcaKind = 0;
                // Operand 1 is per-instruction state: clear it so a stale ORD,OP1 target from the
                // PREVIOUS instruction can never be written through. (Under the old
                // latch-every-advance model this was carried implicitly by the constant
                // re-latching; with the operand-index-0 guard it must be explicit.)
                Regs.Op1Kind = 0;
                // The IDU prefetches the first operand together with the opcode (G,OOPS);
                // for INIT/ENT bare-inline-literal operands, decode eagerly (see below).
                if ((entry.DirectMask & 1) != 0)
                {
                    EnsureOcaDecoded();
                }

                // ★ INIT (0xDC) B-LATCH [2026-08-21, deferred 2026-08-21]. INIT (INITIALIZE STACK,
                // Ref 13.9) is the swapper's ENTRY instruction @0x08000004; its operand 0 is the
                // bottom-of-stack, which MUST land in the frame-base register B (functional
                // Init.cs:110 `regs.B = bottomOfStack`). The real INIT microcode decodes the operands
                // and builds the frame header at the operand-0 EA (SP=bottom+main at [bottom+8] -
                // confirmed in live traces) but NEVER writes Regs.B (INIT is absent from
                // OperandRouter's B-writer set), so B stayed 0. The swapper's first ENTS then based its
                // frame at [oldB+8]=[0+8]=the mailbox page (~0xC8); the whole stack built there, every
                // B-relative frame local read 0, the page-frame resolver got a garbage descriptor ->
                // retried 3x -> SWPFATAL "13" as the swapper's FIRST MON call, before it ever announced
                // (savedP 0x08008255). The context block's saved-B slot (+0x08) is legitimately 0 for a
                // cold process - INIT is what establishes B.
                //   This dispatch runs at the terminating G,OOPS of the PRIOR instruction (it fetches
                // AND dispatches the next), so writing B HERE commits it one instruction early - which
                // corrupts B for an INIT that is only PREFETCHED at a branch target and never executed
                // (Call_ToPrefetchedInit_DoesNotCorruptB; distinct from the sweep's Call_1100 artifact).
                // So ARM the latch
                // with the eager-decoded operand 0 (Regs.Dpa, valid now) and commit at the top of the
                // NEXT Tick, which runs only if INIT's body actually executes. The microcode's operand
                // decode + frame writes are UNTOUCHED, so P/EA stay in sync
                // (Init_ConsumesInlineAddressOperand_NoDesync still holds).
                if (opcode == 0xDC && (entry.DirectMask & 1) != 0)
                {
                    _initBLatchArmed = true;
                    _initBLatchValue = Regs.Dpa;
                }

                // ENTER/RETURN stack-frame ops (ENTS/RET/...) are executed one of two CONFIGURABLE
                // ways (see FrameOps / FrameOpMode). In Macro mode we run the functional stand-in,
                // which MODELS what the real microcode does: the ND-5000 microcode builds/tears down
                // the frame via a DAC descriptor indirection (the SP-field dereference at 0o663 and
                // the B-advance) that is NOT encoded in the microword MemOp fields (ND-05.022.1 DAC/
                // descriptor chapter - see docs\CARVER-REQUEST-CALL-RET-FRAME-2026-07-23.md), so the
                // stand-in reproduces that frame build at the architectural level (matching CpuND500
                // Ents.cs/Ret.cs, the oracle that generated the golden vectors), consuming the
                // operands and flowing to the NEXT instruction. In Microcode mode we skip the
                // stand-in and let the real microword dispatch run instead. Macro is the path gated by
                // the ~24k Sweep_NoRegressionsAgainstBaseline. [ENTS/RET configurable 2026-07-24]
                // Record ONLY when the stand-in actually answered: TryHandleFrameOp is called
                // for every opcode and returns false for all but its ten, so noting it inside
                // the method marked plain microcode instructions as assisted.
                if (FrameOps == FrameOpMode.Macro && TryHandleFrameOp(opcode)
                    && NoteAssistTrue($"frame-op:0x{opcode:X2}"))
                {
                    if (++frameOpGuard > 64)
                    {
                        throw new InvalidOperationException(
                            $"ENTER/RETURN frame-op chain exceeded {frameOpGuard} ops with no dispatched " +
                            $"instruction at P={Regs.Npc:X8} (probable RET/ENTS cycle on bad frame data)");
                    }
                    continue; // handled functionally; loop to fetch the following instruction
                }

                return (ushort)entry.Entry;
            }
        }

        /// <summary>
        /// PROVENANCE OF AN ANSWER. This engine is the oracle the functional CpuND500 and nd500x
        /// are changed against, so "the microword engine says X" is only worth anything when X
        /// actually came out of the control store. It does not always: ten macro opcodes are
        /// handled by a C# stand-in (see TryHandleFrameOp) and a number of control-store addresses
        /// carry a hard-coded special case because the behaviour could not be derived from the
        /// microword fields. Every one of those is recorded here, per macro instruction, so a
        /// result can be quoted as microcode-derived ONLY when this list is empty.
        ///
        /// <para>Deliberately CONSERVATIVE: the control-store entries are noted whenever execution
        /// reaches a patched address, even if that patch's own extra condition did not fire. An
        /// over-report costs a second look; an under-report launders a guess as evidence.</para>
        ///
        /// <para>The address set is DERIVED from the source and a test re-derives it - see
        /// MicrocodePurityTests. Adding a new "State.Mpc == CsAddr.X" without adding it here makes
        /// that test fail, which is the point: a new patch cannot be added silently.</para>
        /// </summary>
        private static readonly HashSet<uint> PatchedCsAddresses = new HashSet<uint>
        {
            CsAddr.AxidExponent,
            CsAddr.AxifExponent,
            CsAddr.CallG1,
            CsAddr.ClrdLow,
            CsAddr.DecrDeliver,
            CsAddr.DecrValue,
            CsAddr.Div64L1Loop,
            CsAddr.Div64L2Loop,
            CsAddr.DivfQvIssue,
            CsAddr.DivfRecipSeed,
            CsAddr.DivfRemScale,
            CsAddr.Dummy,
            CsAddr.Dwrite0,
            CsAddr.Dwrite1,
            CsAddr.DwriteCallIntd0,
            CsAddr.DwriteCallIntd1,
            CsAddr.ExpdScaleIssue,
            CsAddr.ExpfScaleIssue,
            CsAddr.IncrDeliver,
            CsAddr.IncrValue,
            CsAddr.MuladdAddIssue,
            CsAddr.RemdQuotLow,
            CsAddr.Set1dLow,
        };

        private readonly List<string> _assists = new List<string>();

        /// <summary>
        /// The stand-ins and control-store patches this CPU has touched since it was built or
        /// since <see cref="ClearAssists"/>. Empty means every answer it has given came out of
        /// the control store and nothing else.
        ///
        /// <para>Accumulated for the life of the run rather than reset per instruction, which
        /// is what a corpus vector needs - one vector is one run - and avoids the boundary
        /// trap that a per-instruction reset has: a stand-in answers, execution flows on and
        /// FETCHES the next instruction, and a reset at the fetch erases the record before
        /// the caller can read it.</para>
        /// See <see cref="PatchedCsAddresses"/>.
        /// </summary>
        public IReadOnlyList<string> Assists => _assists;

        /// <summary>Forgets the assists recorded so far. See <see cref="Assists"/>.</summary>
        public void ClearAssists() { _assists.Clear(); }

        /// <summary>Records one departure from pure microword execution. See <see cref="Assists"/>.</summary>
        /// <summary>Records an assist and returns true, so it can be chained onto a condition
        /// that has already decided the assist happened. See <see cref="Assists"/>.</summary>
        private bool NoteAssistTrue(string site) { NoteAssist(site); return true; }

        private void NoteAssist(string site)
        {
            if (!_assists.Contains(site)) { _assists.Add(site); }
        }

        /// <summary>
        /// Functional stand-in for the ND-500 ENTER/RETURN stack-frame family (see
        /// FetchAndDispatch). Returns true if <paramref name="opcode"/> was one of these ops and
        /// was handled here (registers + frame memory updated, P advanced past its operands);
        /// false to let the normal microword dispatch run. Mirrors CpuND500 Ents.cs / Ret.cs.
        /// </summary>
        /// <remarks>
        /// Currently covers ENTS (0xB8) and RET (0x80) - the two the swapper reaches. Frame layout
        /// (ND-500 Ref. Manual 13.10/13.11): [B+0]=PREVB, [B+4]=RETA, [B+8]=SP, [B+12]=AUX,
        /// [B+16]=N, args at [B+20+]. newB = the SP field of the CURRENT frame ([oldB+8]); RETA is
        /// the link register L (set by CALL's TBC,SUBR transfer). Argument passing (argcount != 0)
        /// is not modeled (our CALL guards argcount != 0), so N=0 and no args are copied. Add ENTM/
        /// ENTF/ENTSN/RETK/... here one at a time as the swapper reaches them.
        /// </remarks>

        private bool TryHandleFrameOp(int opcode)
        {
            IMicroMemory memory = RequireMemory();
            // A FRAME ACCESS CAN PAGE-FAULT, AND THEN NOTHING MAY BE COMMITTED. FrameRead/FrameWrite
            // go through TranslateData, which on an absent page raises the data MMS fault, returns
            // 0 and lets the access land harmlessly; the trap is taken at the next boundary and the
            // instruction RESTARTS at its start (Registers.TrapP1) after SINTRAN pages the frame in.
            // The restart only rebuilds the frame if this stand-in left the pending-call state,
            // B, L and TOS untouched. Measured (B31 cause 5, 2026-09-27): CPU-STAT's trap handler
            // called its heap-grow routine, `ents $0x30` framed at 0x08001804 on a page not yet
            // resident, the writes faulted, B := newB and PendingCallReturn := 0 were committed
            // anyway, the restarted ENTS took the "no preceding CALL" arm and built nothing, and
            // the paged-in zeros served as the frame - PREVB = 0 - so the routine's `ret` took the
            // underflow arm and execution fell into the handler's `entt` with no trap. The same
            // rule as the functional Entt.cs ("commit B/TOS/L at the END, after the last faultable
            // write") and the CALL/CALLG/ENTB InstructionAborted guards there.
            bool FrameAccessFaulted() => Regs.Access.DataMmsTrapPending != 0;
            switch (opcode)
            {
                case 0xB8: // ENTS - enter stack subroutine
                {
                    // Instruction-sequence check: ENTS must be preceded by CALL/CALLG. Without a
                    // pending call (e.g. a standalone ENTS), the ND-500 raises an ISE trap and
                    // builds NO frame - the functional CpuND500 Ents.cs returns early. We must
                    // mirror that (do nothing) or the golden-vector sweep diverges on every
                    // standalone-ENTS vector. Consume the operand first so P still advances past it.
                    EnsureOcaDecoded();
                    uint stackDemand = ReadOcaOperandValue(memory);
                    if (Regs.PendingCallReturn == 0)
                    {
                        return true; // ISE: no preceding CALL - no frame built (trap not raised yet)
                    }

                    uint oldB = Regs.B;
                    uint newB = FrameRead(memory, oldB + 8);     // SP field of the current frame
                    FrameWrite(memory, newB + 0, oldB);          // PREVB = old base
                    FrameWrite(memory, newB + 4, Regs.PendingCallReturn); // RETA = return address (from CALL)
                    FrameWrite(memory, newB + 8, newB + stackDemand); // SP = end of this frame
                    FrameWrite(memory, newB + 12, 0);            // AUX
                    // N = argument count, then copy the argCount argument effective addresses the
                    // CALL captured into the frame at [newB+20 + i*4]. Mirrors functional Ents.cs
                    // steps 8-9. argCount is 0 for the swapper's early calls; nonzero once CALL
                    // argument passing is exercised (the 4-arg CALL at 0x823F). [CALL args 2026-07-24]
                    uint argCount = Regs.PendingCallArgCount;
                    FrameWrite(memory, newB + 16, argCount);     // N = argument count
                    for (uint i = 0; i < argCount && i < 256; i++)
                    {
                        FrameWrite(memory, newB + 20 + (i * 4), Regs.PendingCallArgAddresses[i]);
                    }
                    if (FrameAccessFaulted()) { return true; }   // page fault mid-frame: restart rebuilds it
                    Regs.L = Regs.PendingCallReturn;             // functional Ents.cs sets L = returnAddr
                    Regs.B = newB;                               // advance to the new frame
                    Regs.PendingCallReturn = 0;                  // consumed by this ENTER
                    Regs.PendingCallArgCount = 0;                // consumed by this ENTER
                    return true;
                }
                case 0xBA: // ENTSN - enter stack subroutine with a MAX argument count (Ref 13.10)
                {
                    // ENTSN is ENTS with a second operand: <stack demand>, <max args>. The frame build
                    // is identical to ENTS (newB = the SP field of the current frame at [oldB+8]; write
                    // PREVB/RETA/SP/AUX; L <- return address; B <- newB) EXCEPT the argument count
                    // stored in B.N is min(actual, max) rather than the full actual count, and only that
                    // many argument EAs are copied - mirrors functional Entsn.cs. The stack-overflow
                    // (STO) gate the functional core applies (newB+demand >= TOS) is NOT modelled here:
                    // the microword CpuND5000UC has no TOS register, exactly as the ENTS stand-in omits it;
                    // the oracle seeds the functional TOS high so both build the frame. Reads TWO OCA
                    // operands (the CALL arg-loop advance pattern). [ENTSN stand-in 2026-08-04]
                    EnsureOcaDecoded();
                    uint stackDemand = ReadOcaOperandValue(memory);   // operand 0
                    Regs.OcaKind = 0;                                 // advance to operand 1 (max args)
                    Regs.OcaIndex++;
                    EnsureOcaDecoded();
                    uint maxArgs = ReadOcaOperandValue(memory);       // operand 1
                    if (Regs.PendingCallReturn == 0)
                    {
                        return true; // ISE: no preceding CALL - no frame built
                    }
                    uint oldB = Regs.B;
                    uint newB = FrameRead(memory, oldB + 8);          // SP field of the current frame
                    FrameWrite(memory, newB + 0, oldB);              // PREVB = old base
                    FrameWrite(memory, newB + 4, Regs.PendingCallReturn); // RETA = return address
                    FrameWrite(memory, newB + 8, newB + stackDemand); // SP = end of this frame
                    FrameWrite(memory, newB + 12, 0);                // AUX
                    uint actual = Regs.PendingCallArgCount;
                    uint transferCount = actual < maxArgs ? actual : maxArgs;  // min(actual, max) -> B.N
                    FrameWrite(memory, newB + 16, transferCount);    // N = transferred argument count
                    for (uint i = 0; i < transferCount && i < 256; i++)
                    {
                        FrameWrite(memory, newB + 20 + (i * 4), Regs.PendingCallArgAddresses[i]);
                    }
                    if (FrameAccessFaulted()) { return true; }       // page fault mid-frame: restart rebuilds it
                    Regs.L = Regs.PendingCallReturn;                 // return address -> L
                    Regs.B = newB;                                   // advance to the new frame
                    Regs.PendingCallReturn = 0;                      // consumed
                    Regs.PendingCallArgCount = 0;
                    return true;
                }
                case 0xDF: // ENTM - enter MODULE: initialise a NEW stack (Ref 13.10 / 3.2)
                {
                    // ENTM <<bottom>>,<demand main>,<total demand> starts a fresh stack at <<bottom>>
                    // (operand 0 = a BARE 4-byte inline address, eager-decoded into Regs.Dpa exactly
                    // like INIT's operand 0 - see Entm_ConsumesInlineAddressOperand_NoDesync). newB IS
                    // that bottom address (NOT the SP field), then the same-domain frame is built:
                    // PREVB=oldB, RETA=return address, SP=bottom+demandMain, AUX=0, N=argcount, args;
                    // B<-newB, L<-return address, TOS(SRF[10])<-bottom+total. Mirrors functional Entm.cs.
                    // Operands 1/2 are read via the OCA advance pattern. STILL NOT modelled: the "save old
                    // TOS at [oldB.SP]" step, the stack-overflow (STO) trap (main>=total), and the
                    // cross-domain (PREVB=RETA=0 + DIT save) path. The STO trap is blocked on the corpus
                    // emitting per-vector TOS: the sweep only seeds the microword SRF[10] for the ~12
                    // tos-carrying vectors, so a gate keyed on SRF[10] would fire on every unseeded vector
                    // (SRF[10]=0 => newB+demand>=0) and skip the frame, diverging B/L/RAM from the golden
                    // (whose functional TOS was seeded high). See FrameContractTests.Ents_StackOverflow_
                    // Trap_KnownGap. [ENTM stand-in 2026-08-04; TOS added 2026-08-21]
                    uint bottom = Regs.Dpa;                          // operand 0 (bare-inline bottom addr)
                    Regs.OcaKind = 0; Regs.OcaIndex++;               // advance to operand 1 (demand main)
                    EnsureOcaDecoded();
                    uint demandMain = ReadOcaOperandValue(memory);
                    Regs.OcaKind = 0; Regs.OcaIndex++;               // advance to operand 2 (total demand)
                    EnsureOcaDecoded();
                    uint totalDemand = ReadOcaOperandValue(memory);  // total demand: sets the new stack's TOS limit
                    if (Regs.PendingCallReturn == 0)
                    {
                        return true; // ISE: no preceding CALL - no frame built
                    }
                    uint oldB = Regs.B;
                    uint newB = bottom;                              // the new stack starts AT bottom
                    FrameWrite(memory, newB + 0, oldB);             // PREVB = old base
                    FrameWrite(memory, newB + 4, Regs.PendingCallReturn); // RETA = return address
                    FrameWrite(memory, newB + 8, bottom + demandMain); // SP = bottom + main demand
                    FrameWrite(memory, newB + 12, 0);               // AUX
                    uint argCount = Regs.PendingCallArgCount;
                    FrameWrite(memory, newB + 16, argCount);        // N = argument count
                    for (uint i = 0; i < argCount && i < 256; i++)
                    {
                        FrameWrite(memory, newB + 20 + (i * 4), Regs.PendingCallArgAddresses[i]);
                    }
                    // TOS := bottom + total demand - the new stack's top-of-stack limit (Ref 13.10:
                    // "<<bottom of stack>> + <total stack demand>  ->  TOS"). The microword has no
                    // dedicated TOS register; its TOS home is SRF[10] (the same cell the oracle sweep
                    // seeds/reads via DiffSpecialRegs and the FrameContractTests gap detector). The
                    // functional CpuND500 Entm.cs sets regs.TOS = bottom + total, so writing it here
                    // strictly IMPROVES oracle alignment - the golden already carries this value.
                    // [ENTM TOS 2026-08-21]
                    if (FrameAccessFaulted()) { return true; }       // page fault mid-frame: restart rebuilds it
                    Regs.Srf[10] = bottom + totalDemand;
                    Regs.L = Regs.PendingCallReturn;                 // return address -> L
                    Regs.B = newB;                                   // advance to the new frame
                    Regs.PendingCallReturn = 0;                      // consumed
                    Regs.PendingCallArgCount = 0;
                    return true;
                }
                case 0x9C: // ENTD - enter DIRECT subroutine: return address -> L, NO stack frame (Ref 13.10)
                {
                    // The lightweight leaf entry (functional Entd.cs): ENTD does exactly one thing -
                    // save the return address the preceding CALL armed into L. It builds no frame,
                    // reads no operand, and requires a 0-argument CALL. Without a pending call it ISEs
                    // (builds nothing); a nonzero PendingCallArgCount is also an ISE (ENTD demands 0
                    // args). Pure register op, no DAC indirection. [ENTD stand-in 2026-08-04]
                    if (Regs.PendingCallReturn == 0 || Regs.PendingCallArgCount != 0)
                    {
                        return true; // ISE: not preceded by a 0-arg CALL - no establishment
                    }
                    Regs.L = Regs.PendingCallReturn;   // return address -> L (the whole of ENTD)
                    Regs.PendingCallReturn = 0;        // consumed
                    Regs.PendingCallArgCount = 0;
                    return true;
                }
                case 0x80: // RET - return from subroutine (clear K)
                case 0x81: // RETK - identical frame restore as RET, but SETS the K flag (Ref 13.11)
                {
                    // RET and RETK share the entire frame-restore path; the ONLY difference is the K
                    // flag polarity (RET clears K, RETK sets it - functional Ret.cs / Retk.cs). Both
                    // are pure LOCAL frame ops (PREVB/RETA reads from the current frame) with NO DAC-
                    // descriptor indirection, so the macro stand-in models them faithfully.
                    uint oldB = Regs.B;
                    uint prevB = FrameRead(memory, oldB + 0);    // PREVB
                    uint retAddr = FrameRead(memory, oldB + 4);  // RETA
                    if (FrameAccessFaulted()) { return true; }   // the frame page faulted: the values are 0, not a frame
                    Regs.K = opcode == 0x81 ? 1 : 0;             // RETK sets K, RET clears it
                    if (prevB == 0)
                    {
                        // PREVB == 0 is the bottom-of-chain sentinel INIT wrote: a RET here is a
                        // stack underflow (returning past the initial frame). Cross-domain return
                        // (CAD != CED) is not modeled. Leave B/P as-is (P is already past the RET
                        // opcode); the underflow trap itself is not raised yet. [stand-in 2026-07-23]
                        return true;
                    }
                    Regs.P = retAddr;                            // return address -> P and L
                    Regs.L = retAddr;
                    Regs.B = prevB;                              // restore the caller's frame
                    return true;
                }
                case 0x9D: // IFKRET - conditional return: if K set, restore the frame and KEEP K set
                {
                    // Ref 13.11 / functional Ifkret.cs: if K==0 do nothing (fall through); if K==1
                    // perform the RET frame restore but LEAVE K set (this is how an error propagates
                    // up a chain of "MON ...; ifkret" wrappers). Pure local frame op, no DAC indirection.
                    if (Regs.K == 0)
                    {
                        return true; // K clear -> no return, continue to the next instruction
                    }
                    uint oldB = Regs.B;
                    uint prevB = FrameRead(memory, oldB + 0);    // PREVB
                    uint retAddr = FrameRead(memory, oldB + 4);  // RETA
                    if (FrameAccessFaulted()) { return true; }   // the frame page faulted: restart re-reads it
                    if (prevB == 0)
                    {
                        return true; // underflow sentinel: leave B/P as-is (K stays set)
                    }
                    Regs.P = retAddr;
                    Regs.L = retAddr;
                    Regs.B = prevB;
                    // K deliberately NOT cleared (unlike RET) - remains set on the taken return.
                    return true;
                }
                case 0x82: // RETD - return from a DIRECT (ENTD) subroutine: L -> P, no stack frame
                {
                    // RETD is the lightweight leaf return: ENTD builds no frame, the return address
                    // lives only in L, so RETD simply reloads P from L (functional Retd.cs). No frame
                    // memory access, no DAC indirection, K/data-status unaffected. [stand-in 2026-07-30]
                    Regs.P = Regs.L;
                    return true;
                }
                case 0xFE1C: // RETB  - return from a BUDDY-allocated (ENTB) block, clears K
                case 0xFE1D: // RETBK - identical block return, but SETS K (Ref 3.3, functional Retb/Retbk.cs)
                {
                    // RETB/RETBK do the SAME return linkage as RET - PREVB/RETA read from the current
                    // frame at [B+0]/[B+4], then B <- PREVB, P <- RETA -> L - and additionally free the
                    // heap block the matching ENTB allocated back to the buddy free list (using the log
                    // size at B.LOG = [B+12]). The linkage is a pure local frame op (no DAC indirection);
                    // the buddy free-list update is a heap-management SIDE EFFECT that this stand-in does
                    // NOT model (the flat harness seeds no ENTB heap / free-list, exactly as the RET
                    // underflow-sentinel and cross-domain cases are left unmodelled above). The
                    // architecturally-visible result the oracle checks - B, L, P (and K polarity) - is the
                    // linkage, which mirrors functional Retb.cs steps 6-7 bit-for-bit. Two-byte opcode
                    // (b0>=0xFC packs to 0xFE1C/0xFE1D in FetchAndDispatch). [RETB/RETBK stand-in 2026-08-04]
                    uint oldB = Regs.B;
                    uint prevB = FrameRead(memory, oldB + 0);    // PREVB (frame offset 0)
                    uint retAddr = FrameRead(memory, oldB + 4);  // RETA  (frame offset 4)
                    if (FrameAccessFaulted()) { return true; }   // the frame page faulted: restart re-reads it
                    Regs.K = opcode == 0xFE1D ? 1 : 0;           // RETBK sets K, RETB clears it
                    if (prevB == 0 && retAddr == 0)
                    {
                        // Both zero = the bottom-of-chain sentinel: a stack underflow (returning past
                        // the initial frame). The STU trap is not raised yet; leave B/P as-is, exactly
                        // as the RET underflow path does. [stand-in 2026-08-04]
                        return true;
                    }
                    Regs.P = retAddr;                            // return address -> P and L
                    Regs.L = retAddr;
                    Regs.B = prevB;                              // restore the caller's frame base
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>
        /// Reads the value of the currently-decoded OCA operand (constant / register / memory).
        /// Used by the ENTER stand-in for the stack-demand operand.
        /// </summary>
        private uint ReadOcaOperandValue(IMicroMemory memory)
        {
            switch (Regs.OcaKind)
            {
                case 1: // register R1-R4 -> WRF X banks are not it; register operands use OcaReg
                    return Regs.Wrf[Regs.OcaReg];
                case 3: // memory operand
                    // OcaEa is the operand's virtual effective address; translate through the DATA
                    // capability when program-MMS is running. [data-path coverage 2026-08-18]
                    return memory.Read(TranslateData(Regs.OcaEa, isWrite: false), 4);
                default: // constant (kind 2) or undecoded
                    return Regs.OcaConst;
            }
        }

        /// <summary>
        /// Advances exactly one MACRO instruction: ticks microwords until the current
        /// instruction retires - i.e. until a microword performs an instruction-boundary fetch
        /// (G,OOPS / G,COOPS / G,TOOPS, which sets <see cref="Registers.GoopsFlag"/> and fetches
        /// the NEXT opcode into the IMAP). Returns the number of microwords executed.
        /// </summary>
        /// <remarks>
        /// This is the single-step primitive the instruction oracle uses to compare one macro
        /// instruction's result against the functional ND-500 CPU
        /// (ORACLE-VALIDATION-PLAN-2026-07-21.md, phase O2). Note the boundary convention: the
        /// terminating G,OOPS word of instruction N is the SAME word that fetches instruction
        /// N+1, so after this returns MPC points at instruction N+1's entry and P is past its
        /// opcode - instruction N+1 has been FETCHED but not yet executed. Starting from the
        /// NoopEntry prologue (a lone G,OOPS), the FIRST call therefore only primes the first
        /// instruction; each subsequent call retires one instruction.
        /// Stops early if the engine halts (State.Stopped); throws if the budget is exhausted,
        /// which means a hung/never-retiring instruction - itself a finding.
        /// </remarks>
        /// <param name="maxMicrowords">
        /// Runaway guard: the maximum microwords one macro instruction may take.
        /// </param>
        /// <returns>
        /// The number of microwords executed to retire the instruction.
        /// </returns>
        public int StepOneMacroInstruction(int maxMicrowords = 4096)
        {
            int ticks = 0;
            while (ticks < maxMicrowords)
            {
                Tick();
                ticks++;
                // A halt (STOP field) ends the step regardless of instruction boundary.
                if (State.Stopped != 0)
                {
                    return ticks;
                }
                // GoopsFlag is (re)set every Tick to the just-executed word's instruction-fetch
                // status, so this sees the boundary the instant it happens - no stale flag.
                if (Regs.GoopsFlag != 0)
                {
                    return ticks;
                }
                // TRAP-IDLE stop. A macro instruction that RAISES a trap (e.g. BP -> BPT sets the
                // BPT bit in MIC,STS at 012527, or an illegal opcode via ILLEG_01) does NOT retire
                // through G,OOPS: after setting its trap-status bit it drops the CPU into the DUMMY
                // idle self-loop (CS 000103, "T,JMP DUMMY"), where on real hardware SINTRAN's trap
                // scan picks the pending trap up asynchronously. The single-instruction harness runs
                // no scan, so the CPU would spin at DUMMY until the microword budget is exhausted and
                // throw a FALSE "parked" error. Reaching DUMMY IS the instruction's terminal state -
                // the trap-shaped stop - so end the step here with the architectural state intact (BP
                // touches only SC/MIC,STS/IDU,STS, never the X/A/E banks or the Z/S/C/O data status).
                // Gated behind StopOnTrapIdle (opt-in) so it changes ONLY the single-instruction
                // oracle/canary harness, which sets it. The 24k golden-vector Sweep single-steps with
                // this OFF and keeps its calibrated behaviour: a vector that reaches DUMMY (an illegal
                // or unsupported op) still parks and is counted as such against the baseline. DUMMY is
                // a JMP-to-self, a terminal state no normal instruction passes through (normal ops
                // retire at G,OOPS above, before ever reaching it). [BP / trap-idle stop 2026-08-04]
                if (StopOnTrapIdle && State.Mpc == CsAddr.Dummy) // @000103 DUMMY (the idle self-loop)
                {
                    return ticks;
                }
            }
            throw new InvalidOperationException(
                $"macro instruction did not retire within {maxMicrowords} microwords " +
                $"(parked at CS {Convert.ToString(State.Mpc, 8)})");
        }

        /// <summary>
        /// Executes microwords until the microprogram stops or the tick budget runs out.
        /// </summary>
        /// <param name="maxTicks">
        /// The maximum number of microwords to execute.
        /// </param>
        /// <returns>
        /// The number of microwords executed.
        /// </returns>
        public int Run(int maxTicks)
        {
            int ticks = 0;
            while (ticks < maxTicks && State.Stopped == 0)
            {
                Tick();
                ticks++;
            }
            return ticks;
        }

        /// <summary>
        /// Executes the compute body of one word: operand read, ALU, destination write,
        /// status operation, Q operation and counters. No sequencing (shared by normal
        /// execution and EXUC sneak cycles, where sequence/stack fields are ignored).
        /// </summary>
        /// <returns>
        /// The ALU result (F bus value), used as memory write data.
        /// </returns>
        /// <param name="word">
        /// The decoded microword to execute.
        /// </param>
        /// <param name="condition">
        /// The pre-evaluated test condition (previous word's flags - see Tick).
        /// </param>
        /// <param name="aluCondition">
        /// The condition value for the conditional-ALU op-select. Equals <paramref name="condition"/>
        /// except for SPLIT conditions (COND,AQSLZ delivers Q0 here, LCZ to the sequencer).
        /// </param>
        private uint ExecuteBody(in Microword word, bool condition, bool aluCondition)
        {
            // Conditional ALU: the false path runs when the (pre-body) ALU condition is false.
            // aluCondition == condition for all but SPLIT conditions (COND,AQSLZ delivers Q0
            // here and LCZ to the sequencer).
            int aluOp = word.AluTrueOp;
            int aluCarry = word.AluTrueCarry;
            if (word.CondAlu != 0 && !aluCondition)
            {
                aluOp = word.AluFalseOp;
                aluCarry = word.AluFalseCarry;
            }

            // Effective data type: DATATYPE value 7 (TYP,DR/TYP,OR) takes the type from
            // the OR-logic, i.e. the current macro instruction's IMAP OPTYP.
            int dataType = EffectiveDataType(in word);

            // OR-logic substitution [raw-bit V, LOADT@000206]: with OR_ENABLE set, the
            // fixed REG37 ports (A-operand select 63, destination select 31) resolve
            // through the OR-logic instead of the register file. ORCON bits on words
            // WITHOUT OR_ENABLE are inert data (e.g. 017135's ORCON=0x0F).
            // Instruction-memory read: A,IMM,MEM (select 88) reads the guest word at the IMM
            // look-ahead address (IMM,LA = Imm[2]) and latches it into IRL, which this word (or
            // a later A,SPEC,IRL) drains to the destination. Done here because OperandRouter has
            // no Memory handle. I-space and D-space share the flat guest memory in this model,
            // so IMEMWR-then-IMEMRD round-trips through the same array (IMEMRD path 015420-015427).
            if (word.AOp == 88)
            {
                Regs.Irl = RequireMemory().Read(Regs.Imm[2], AccessWidth(dataType));
            }
            // Double-precision AAP issue word (ADDD 002204 / SUBD / MULD): the A operand is fed
            // via ORA,ALTEN (ORCON.A == 3), documented as "OR A OPERAND FROM STRING SOURCE OPERAND"
            // [microcode-5000-def.json ORCON_A.3] - i.e. the ALTERNATE/second source-operand
            // register (the string/double source), which for ADDD is the OCA operand double (R2).
            // ResolveOrOperand does not model the ALTEN 32-bit half-word feed, so we source the two
            // full 64-bit operands from the register file in the AAP block below and skip the A-port
            // read here. (Net-effect model, VALIDATED 7/7 vs the functional double oracle.)
            bool doubleAapIssue = word.AapCtrl != 0 && (word.AapCtrl >> 5) == 2 && dataType == 5
                && ((word.AapCtrl & 0x1F) == 8 || (word.AapCtrl & 0x1F) == 16 || (word.AapCtrl & 0x1F) == 2);
            uint a;
            if (doubleAapIssue && word.OrEnable != 0 && word.AOp == 63 && ((word.Orcon >> 2) & 3) == 3)
            {
                a = 0; // ALTEN placeholder - real operands read in the double AAP block
            }
            else
            {
                // An armed OR,NE names the operand whose extension this word reads (see
                // _orconAArmedNext); it overrides this word's own ORCON.A.
                int orconA = _pendingOrconA >= 0 ? _pendingOrconA : (word.Orcon >> 2) & 3;
                // OR,N / OR,NE ENABLE the OR-logic for the next word, which therefore does not
                // need an OR_ENABLE bit of its own. ND-05.022.1 line 560: "OR,N tells that the
                // OR-logic is to be used in the following microinstruction. OR,NE tells that the
                // OR-logic should be used in the following microinstruction, and that the extension
                // part of a double floating operand is selected."
                a = (word.OrEnable != 0 || _pendingOrconA >= 0) && word.AOp == 63
                    ? ResolveOrOperand(orconA, word.DataType)
                    : OperandRouter.ReadA(Regs, in word);
                // (The F LOOP int-constant conversion that stood here, keyed on three microword addresses,
                // is gone: an F instruction with a :S/:B/:H constant now branches through CMIS00 and the
                // real microcode converts it. [F LOOP island removed, B39 2026-10-19])
                // (The D LOOP int-constant pair feed that stood here, keyed on fourteen microword addresses,
                // is gone: a D instruction with a :S/:B/:H constant now branches through CMIS01, which leaves
                // the double in AC and OC.DP, and the OR,NE extension read takes OC.DP. [D LOOP island
                // removed, B39 2026-10-19])
            }
            // ORB,IN (B-operand select 31): the B operand is the instruction-decoded
            // register - only instruction-code decode exists on the B side (section 4.2).
            uint b;
            if (word.OrEnable != 0 && word.BOp == 31)
            {
                if (Regs.InstrRin < 0)
                {
                    throw new InvalidOperationException(
                        "ORB,IN with no register-in-instruction metadata for the current opcode");
                }
                b = Regs.Wrf[OrOperandBank(word.DataType) + Regs.InstrRin];
            }
            else
            {
                b = OperandRouter.ReadB(Regs, in word);
            }
            // COMP/TEST byte/half operand masking. The compare/test flag words (COMP @000241
            // "ALU,B-A CRY,ONE TYP,DR ... ST,SAVC", TEST @000250 "ALU,A-B ... ST,SAVC") subtract the
            // two operands to GENERATE the comparison flags, typed to the macro datatype. For a byte or
            // halfword compare the operands must be masked to the DATATYPE width BEFORE the subtract so
            // the no-borrow CARRY reflects the sub-word compare (reg >= operand), not a full 32-bit
            // subtract of registers whose HIGH bits are dirty. Byte/half register ops normally clear the
            // upper part, but a raw-loaded register can carry garbage (e.g. the b.21845 corpus seed puts
            // i1 = 0x55555555 for a BY1 comp): the microword's full-width B-A then reads no-borrow (C=1)
            // where the byte compare 0x55 - 0x56 borrows (C=0). The functional CpuND500 Comp.cs/Test.cs
            // read the operands byte/half-masked, so this aligns the carry. SCOPED to the single-operand
            // COMP word @000241, identified as an ST,SAVC flag word (word.Status == 5) whose B operand is
            // ORB,IN (word.OrEnable != 0 && word.BOp == 31 - the instruction register i1..i4). That
            // register is the one carrying dirty high bits; the A operand (REG37) is the memory operand,
            // already byte-clean from READ ADACT. This EXCLUDES:
            //   - the ~40 op-14 (B-A) address/index users typed BY (no ST,SAVC) - masking them in the
            //     shared ALU regressed 40 vectors, 2026-07-25;
            //   - TEST @000250-252, whose ST,SAVC words take B from SCRATCH regs (B,SC14/SC5/X1) that
            //     legitimately hold full-width values - masking those regressed COMPARE_test by 48.
            // Word/float compares (dataType 0/1/5) are unaffected. [COMP byte-carry mask 2026-07-25]
            if (word.Status == 5 && word.OrEnable != 0 && word.BOp == 31)
            {
                if (dataType == 3) { a &= 0xFF; b &= 0xFF; }        // TYP,BY - byte compare
                else if (dataType == 2) { a &= 0xFFFF; b &= 0xFFFF; } // TYP,HW - halfword compare
            }

            // M31: the F-bus adder MSB latched from the PREVIOUS microword (ND-05.020.01:8381).
            // Captured before this word's own ALU overwrites DivStepSign below.
            int prevM31 = Regs.DivM31;

            // The bit ALU,A+B,/2 shifts out of F (bit 0 of the sum), taken before Alu.Execute replaces
            // MCry: the Q,Q/LOG case below puts it into Q31. [64-bit shift link 2026-09-19]
            uint sumCarryIn = aluCarry switch
            {
                1 => 1u,
                2 => Regs.Cry != 0 ? 1u : 0u,
                3 => Regs.MCry != 0 ? 1u : 0u,
                _ => 0u,
            };
            uint sumShiftedOutBit = (a + b + sumCarryIn) & 1u;

            uint result = Alu.Execute(Regs, aluOp, aluCarry, a, b, dataType);

            // TYPED +1/-1 ISLAND - INCR @000333 and DECR @000335.
            // Both are a SINGLE microword doing the whole instruction:
            //   000333 INCR: ALU,A CRY,ONE TYP,DR A,ALU,REG37 D,SC5  (then 000334 SC5 -> REG37)
            //   000335 DECR: ALU,A-1     TYP,DR A,ALU,REG37 D,SC5  (then 000336 SC5 -> REG37)
            // TYP,DR takes the type from the OR-logic, i.e. the macro's own OPTYP, so the ALU is
            // type-aware here: "F INCR A1" must add 1.0, not the integer 1. The integer ALU gave
            // A1 = 0x00000001 for "F INCR A1" on 0.0 where the answer is 0x40400000.
            // The 1.0 constants are the ND float/double encodings of 1.0 (exponent 257 = bias 256
            // plus one, mantissa 0 with the hidden bit): F 0x40400000, D 0x4040000000000000.
            // The D form moves only 32 bits - no microword routes a low half - so the operand's
            // low word is read here to form the 64-bit value and the low half of the sum is not
            // stored. Every D INCR/DECR corpus row has a zero low half and expects it unchanged.
            // [typed INCR/DECR 2026-09-22]
            if ((State.Mpc == CsAddr.IncrValue || State.Mpc == CsAddr.DecrValue)
                && (dataType == 1 || dataType == 5))
            {
                const uint OneF = 0x40400000u;
                const ulong OneD = 0x4040000000000000ul;
                bool incr = State.Mpc == CsAddr.IncrValue;
                bool ovfStep;
                bool unfStep;
                if (dataType == 5)
                {
                    uint aLow = Regs.OcaKind == 1 ? Regs.Wrf[12 + Regs.OcaReg] : 0u;
                    ulong aWide = ((ulong)a << 32) | aLow;
                    ulong dStep = incr
                        ? Aap.DoubleAdd(OneD, aWide, out ovfStep, out unfStep)
                        : Aap.DoubleSubBA(OneD, aWide, out ovfStep, out unfStep);
                    result = (uint)(dStep >> 32);
                }
                else
                {
                    result = incr
                        ? Aap.SingleAdd(OneF, a, out ovfStep, out unfStep)
                        : Aap.SingleSubBA(OneF, a, out ovfStep, out unfStep);
                }
                Regs.MZro = result == 0 ? 1 : 0;
                Regs.MSgn = (int)(result >> 31);
                Regs.MSgnRaw = Regs.MSgn;
                Regs.MCry = 0;
                Regs.MOvfl = ovfStep ? 1 : 0;
                if (ovfStep) { Regs.Fo = 1; }
                if (unfStep) { Regs.Fu = 1; }
            }

            // 64-BIT LEFT SHIFT LINK (ND-05.022.1 6.1, :868: "When both the Q-register and the F-BUS
            // are shifted in the same direction, they are controlled so that a 64-bit shift is
            // performed"). A word that doubles F (ALU,A-B,*2 / ALU,A+B,*2) AND shifts Q left
            // logically (Q,Q*LOG) shifts F:Q as one register: the bit leaving Q31 enters F bit 0.
            // The double square root depends on it - SQRTD keeps its remainder in SC2:Q (@020436,
            // @020446, @020453, @020470, @020472, @020500 all carry "*2 ... Q,Q*LOG"), and the
            // operand's low word reaches the remainder ONLY through this link. Without it D SQRT was
            // wrong from bit 24 down on every operand (relative error about 1e-7: 0 of 159 harvest
            // operands correct); with it all 159 are the correctly rounded root, the corpus sweep
            // loses its 88 D SQRT divergences and gains none, and the engine tests are unchanged.
            // The divide step (Q,Q*DIV, below) has its own serial input and is not touched; byte and
            // halfword shifts keep Table 33's rule. [64-bit shift link 2026-09-19]
            if (word.QReg == 3 && (aluOp == 11 || aluOp == 15) && dataType != 2 && dataType != 3)
            {
                result |= Regs.Q >> 31;
                if (result != 0)
                {
                    Regs.MZro = 0;
                }
            }

            // Divide serial-input link (ND-05.022.1:866,868): during the divide left shift the
            // F-bus serial input FBUS(00) is "specially controlled". In the divide step the
            // operation is SHIFT-then-add/subtract: the accumulator A is shifted left with the
            // dividend bit (M31, latched from @024144's SC10 shift) entering at bit 0, THEN the
            // divisor B is added/subtracted:  (2*R | dividend_bit) -/+ D.  This is the standard
            // non-restoring recurrence. The plain ALU,A-B,*2 form (R -/+ D)*2 would put the *2
            // OUTSIDE the operation and divide by 2*D (verified: the value sweep gave quotient =
            // a/(2D) = expected>>1); the "specially controlled serial input" is precisely what
            // reorders it to shift-then-operate. Only the divide-step word (Q,Q*DIV + a doubling
            // op) takes this path. Grade [D from ND-05.022.1:866 + non-restoring structure],
            // validated by DivideTests (14 signed/unsigned cases match integer division).
            if (word.QReg == 2 && (aluOp == 11 || aluOp == 15))
            {
                if (aluCarry == 3)
                {
                    // 64-BIT CHAINED divide step - the HIGH word of the two-word DIV_64 loop
                    // (@024411/@024441: "C,ALU ALU,A-B,*2 CRY,MC ALUF,A+B,*2 CRYF,MC Q,Q*DIV").
                    // The step is one 64-bit non-restoring iteration R' = (R +/- D) << 1 split
                    // across two 32-bit words:
                    //   low  word (@024410, QReg=0, CRY,ONE/none): plain ALU path computes
                    //        S_low = R_low +/- D_low, F = S_low << 1; its adder carry lands in
                    //        MCry and its pre-shift MSB (bit 31 of S_low) in the M31 latch.
                    //   high word (this one, CRY,MC): Alu.Execute has ALREADY produced the
                    //        correct operate-then-shift value (S_hi = R_hi +/- D_hi + MCry(low),
                    //        F = S_hi << 1) with DivStepSign = bit31(S_hi) and MCry = the 64-bit
                    //        carry out. The ONLY missing hardware is the F-bus serial input
                    //        (ND-05.022.1:866 "specially controlled"): the 64-bit left shift
                    //        must feed the LOW word's shifted-out MSB - prevM31 - into bit 0.
                    // DIVR then reads !DivStepSign = "64-bit S >= 0", the textbook quotient bit;
                    // hand-checked for 10.0/2.0: bits 1,1,0,1,0...0 -> Q = 0x1A00000, bit 24 set,
                    // which drives the @024443 BM30 normalize test and decodes to 1.25 exactly.
                    // The shift-then-operate model below (calibrated for the INTEGER divide,
                    // whose divide word is self-contained with CRY,ONE) has no carry chain and
                    // diverged all-1s here. Discriminator: the carry select IS the chain - only
                    // chained (CRY,MC) divide words take this path. [DIVD 64-bit chain 2026-08-03]
                    result |= (uint)(prevM31 & 1);
                    Regs.MZro = result == 0 ? 1 : 0;
                    // DIVR for the chained step is the HARDWARE MAJORITY GATE (ND-05.020.01:8379
                    // "DIVR = M31*MCRY + M31*Q0 + MCRY*Q0") with the inputs as this step sees
                    // them: the COMPLEMENT of the 64-bit sum's sign (bit 31 of S_hi, i.e.
                    // "remainder went non-negative"), the 64-bit adder carry out, and Q0 = the
                    // PREVIOUS quotient bit (Q not yet shifted). Unlike the plain !sign rule this
                    // emits DIRECTLY-USABLE binary quotient bits - and the DIV_64 epilogue is
                    // written for exactly that: there is no +/-1 recode pass anywhere after the
                    // loop, the restore path @024413-024417 expects an exact division to end with
                    // remainder -2D ((R>>1)+D==0 is its zero test, with @024415 re-inserting the
                    // sign via A,BM37 after the logical /2), and the @024443 BM30 test reads the
                    // quotient INTEGER bit at bit 24 (the pre-loop Q=1 seed from @024406 is the
                    // "first step subtracts" bit that the 25-pass loop pushes to bit 25).
                    // Hand-verified for 10.0/2.0: bits 1,0,1,0,...,0 -> SC13=0x3400000 -> after
                    // the two epilogue shifts + SRF3 mask -> fraction 0x100000 = 5.0 exactly.
                    // Stashed via DivStepSign (Q,Q*DIV appends !DivStepSign) so the unchained
                    // integer-divide path keeps its validated !sign behaviour. [DIVD 2026-08-03]
                    int notSign = Regs.DivStepSign ^ 1;
                    int cry = Regs.MCry != 0 ? 1 : 0;
                    int q0 = (int)(Regs.Q & 1);
                    int divr = (notSign & cry) | (notSign & q0) | (cry & q0);
                    Regs.DivStepSign = divr ^ 1;
                }
                else
                {
                    // Unchained integer divide step: F = ((A | serial_bit) -/+ B) << 1 - the
                    // serial dividend bit (prevM31, from the @024144 companion's SC10 shift)
                    // enters the ADDER's A input at bit 0 (always vacant: A is the previous
                    // step's <<1 output), the operation runs, THEN the *2 shifts. The register
                    // therefore carries the partial remainder at DOUBLE scale, which is exactly
                    // what the shared divide-core exit expects: @024146 does the logical /2,
                    // @024150 re-ORs BM37 (the sign the logical shift dropped), @024151 adds the
                    // divisor back (non-restoring restore), @024155 does the SC14 sign fixup -
                    // and DIV4_COMM @027500 then reads the TRUE remainder out of SC1. The old
                    // model stored the UN-doubled sum ((2R|bit) -/+ D); its quotients were
                    // identical (see below) but @024146's /2 then destroyed the remainder - the
                    // reason plain DIVIDE "keeps no remainder" traces showed SC1=0x7FFFFFFF
                    // (= logical /2 of a negative un-doubled remainder) and DIV4 lost I1.
                    //
                    // The quotient path is UNCHANGED by the doubling: with the invariant
                    // R_stored = 2*R_true, the pre-shift sum here equals the old model's result
                    // bit-for-bit ((R_stored|bit) -/+ D == (2*R_true|bit) -/+ D), so
                    // DivStepSign/MSgn/MZro/MCry keep their validated values (DivideTests'
                    // 14 signed/unsigned cases) - verified by 2007-case simulation of both
                    // structures, 0 mismatches on quotient AND doubled exit remainder.
                    // [DIV4 remainder scale 2026-08-08; ND-05.022.1:866 serial input]
                    uint aIn = a | (uint)(prevM31 & 1);
                    ulong wide = aluOp == 11
                        ? (ulong)aIn + ~b + 1u    // (2R|bit) - D  (subtract, Q0 = 1)
                        : (ulong)aIn + b;         // (2R|bit) + D  (add, Q0 = 0)
                    uint sum = (uint)wide;        // pre-shift sum = the old model's result
                    result = sum << 1;            // stored value: remainder at double scale
                    // Micro-status stays on the PRE-SHIFT sum so the post-loop sign branch
                    // (@024146 COND,MSGN) and DIVR read the same flags as before the doubling.
                    Regs.DivStepSign = (int)(sum >> 31);
                    Regs.MCry = (int)(wide >> 32);
                    Regs.MSgn = (int)(sum >> 31);
                    Regs.MSgnRaw = (int)(sum >> 31);   // 32-bit op: raw == width sign
                    Regs.MZro = sum == 0 ? 1 : 0;
                }
            }

            // AAP2,IMULUD second-result delivery (see _aapImuludHigh doc): a non-multiply AAPSYNC word
            // that does not load Q (QReg==0) takes the presented IMULUD high word onto the F-bus. This
            // runs before the issue block; multiply words (AapCtrl!=0) and Q-loading words (QReg!=0) are
            // excluded, so MULW and the Q,F sync words are untouched.
            if (word.AapSync != 0 && word.AapCtrl == 0 && word.QReg == 0 && _aapImuludPending)
            {
                result = _aapImuludHigh;
                _aapImuludPending = false;
            }

            // AAP2,IMUL (AAP group 2, op 20 = ctrl 84): the AAP computes the signed
            // integer product of the A and B buses and the destination receives it in
            // place of the (FZRO) ALU result - MULW@002305 writes it to SC5 this way [D,
            // validated by the W1 * macro test]. The multiply-overflow state feeds
            // ST,SAVM on the following word.
            if (word.AapCtrl == 84)
            {
                // WIDTH-CORRECT, per the ALU's datatype convention (Alu.cs: 2 = TYP,HW, 3 = TYP,BY,
                // everything else 32-bit). The inputs are sign-extended FROM the datatype width and
                // the overflow is tested against that width's SIGNED range.
                //
                // [FIXED 2026-07-25] This used to be `(long)(int)a * (int)b` with
                // `product != (int)product`, i.e. always 32-bit. That silently dropped the overflow
                // for every sub-word multiply: BY 100*100 = 10000 does not fit a signed byte, but it
                // fits an int, so the latch stayed 0 and ST,SAVM published O=0 where the hardware
                // (and the functional CpuND500) report O=1. It cost 12 ARITHMETIC_mulad vectors.
                int mulSignBit = dataType == 2 ? 15 : (dataType == 3 ? 7 : 31);
                long sa = SignExtendFromBit(a, mulSignBit);
                long sb = SignExtendFromBit(b, mulSignBit);
                long product = sa * sb;
                long mulMin = -(1L << mulSignBit);
                long mulMax = (1L << mulSignBit) - 1;
                _aapMulOverflow = (product < mulMin || product > mulMax) ? 1 : 0;
                // FZRO words (the common case): the product OVERRIDES the F-bus and the word's D dest
                // stores it same-word. But the ALU,A + Q,F words (@025703/@025730 EXPF/EXPD) do NOT
                // override: the AAP result is presented one word LATER (pipeline latency), so this word's
                // F-bus carries its ALU,A output which BOTH D and Q,F read (D and Q share one F-bus).
                // The deferred product is LATCHED with the issuing word and delivered into that word's
                // D destination at the next AAPSYNC (see _aapImulPending doc) - dropping it left EXP's
                // 2^k exponent scale (SC2) one power of two short.
                if (word.QReg != 1) { result = (uint)product; }
                else if (State.Mpc is CsAddr.ExpfScaleIssue or CsAddr.ExpdScaleIssue)
                {
                    // EXPF/EXPD 2^k scale word @025703/@025730 "ALU,A Q,F AAP2,IMUL A,BM26 B,SC2
                    // D,SC2": the SAME D<-AAP / Q<-ALU split as the DIVF @024242 island (see
                    // _divfQvPending) - Q,F must latch the ALU value (BM26, which @025704 ORs with
                    // BM36 into the 1.x significand) while D,SC2 takes the PRODUCT k*BM26 (the 2^k
                    // exponent step FWRITE_X @027451 adds). The next-AAPSYNC pending delivery below
                    // only fires on the POLLYF path (@025706); the exact-2^k shortcut @025704 jumps
                    // straight to FWRITE_X with no AAPSYNC in between, so SC2 kept the ALU fallback
                    // BM26 = ONE step - exp(0) returned 2.0 (8 corpus rows, 0xFF74/0xFFA0). With the
                    // split, k=0 stores product 0 -> no step -> exp(0) = 1.0, and k=1 stores BM26 ->
                    // one step, identical to what the @025706 delivery produced for EXP 1.0.
                    // [EXP 2^k zero-step 2026-08-09]
                    _divfQvProduct = (uint)product;
                    _divfQvPending = true;
                }
                else
                {
                    _aapImulProduct = (uint)product;
                    _aapImulIssueWord = word;
                    _aapImulPending = true;
                }
            }

            else if (word.AapCtrl == 85)          // AAP2,IMULD - SIGNED integer multiply, TWO results
            {
                // MICROCODE-FIELDS.md group 10101. MUL4 is the only user: MUL4BY @002342, MUL4HW
                // @002346, MUL4W @002352 all issue "ALU,FZRO AAP2,IMULD ... D,SC6" and the next
                // word @002343/@002347/@002353 "ALU,FZRO ... D,SC5 AAPSYNC" takes the second half,
                // then MUL4_WRITE @027123 stores SC6 to the OR destination with ST,SAVM.
                //
                // The two halves are the DATATYPE's width, not 32 and 32. The corpus pins it:
                // by1 mul4 with 100*100 = 10000 ends I1=0x27 and I4=0x10 - the two BYTES of 0x2710 -
                // while h1 mul4 with the same operands ends I1=0, I4=10000 and w1 mul4 with
                // 65536*65536 ends I1=1, I4=0. So low = product within the width, high = product
                // shifted down by the width.
                //
                // Overflow is the SINGLE-width signed range, exactly as AAP2,IMUL above computes it,
                // and ST,SAVM publishes it: by1 mul4 100*100 ends st=512 (O alone, the byte range is
                // exceeded) and w1 mul4 65536*65536 ends st=544 (O and Z, the low word being zero).
                // Without this op MUL4 wrote nothing at all - 56 corpus cases with every register
                // and flag left at zero. [MUL4 2026-09-21]
                int imuldSignBit = dataType == 2 ? 15 : (dataType == 3 ? 7 : 31);
                long imuldA = SignExtendFromBit(a, imuldSignBit);
                long imuldB = SignExtendFromBit(b, imuldSignBit);
                long imuldProduct = imuldA * imuldB;
                long imuldMin = -(1L << imuldSignBit);
                long imuldMax = (1L << imuldSignBit) - 1;
                _aapMulOverflow = (imuldProduct < imuldMin || imuldProduct > imuldMax) ? 1 : 0;

                int imuldWidth = imuldSignBit + 1;
                ulong imuldMask = imuldWidth >= 32 ? 0xFFFFFFFFUL : (1UL << imuldWidth) - 1;
                result = (uint)((ulong)imuldProduct & imuldMask);
                _aapImuludHigh = (uint)(((ulong)imuldProduct >> imuldWidth) & imuldMask);
                _aapImuludPending = true;
            }

            // AAP2,IMULU (op 22, ctrl 86) and AAP2,IMULUD (op 23, ctrl 87): UNSIGNED integer
            // multiply. These are the workhorses of the DIVF float-reciprocal core
            // (024156-024277): the mantissa Newton-Raphson loop multiplies Q32 fixed-point
            // values through the AAP and reads back either the LOW 32 bits (IMULU, single
            // width - the unsigned analogue of IMUL) or the HIGH 32 bits of the full 64-bit
            // unsigned product (IMULUD, double width - i.e. the Q32 result of a Q32*Q32
            // product, which is exactly the fixed-point value a reciprocal iteration needs).
            // Delivered in-word onto the F-bus like IMUL(84) - these words carry ALU,FZRO so
            // the 0 is a placeholder; they also carry AAPSYNC (same-cycle EXUC read) so the
            // word's own destination write picks up the product. [Trace af658c4447b768655:
            // DIVF uses IMULUD @024176/024226/024234/024237 + every DIVTAB seed row, and
            // IMULU @024217/024241/024242. Half-delivery (U=low, UD=high) is validated against
            // the functional CpuND500 float-divide oracle, not assumed.]
            else if (word.AapCtrl == 86)          // AAP2,IMULU  - unsigned, low 32 bits
            {
                uint imuluLow = (uint)((ulong)a * (ulong)b);
                // DIVF remainder words @024241/@024242. DIV_32 forms the TRUE remainder here:
                //   @024241 SC10 = IMULU(BM23 = 2^19 (BM numbers are octal), SC10) = 16(a'-V) * 2^19
                //   @024242 SC11 = IMULU(SC12 = q-hat, SC6 = V)                    = q-hat * V
                //   @024244 SC10 - SC11 = the remainder
                // each the LOW 32 bits of its product. The full values need 46 bits, but the remainder
                // itself is small (a few times V, under 2^25), so the subtraction is exact modulo 2^32
                // and its sign steers QUOT_UP @024250 / QUOT_DOWN @024246, which step the quotient by
                // +/-V until the remainder is in [0, V); QUOT_RND @024254 then rounds on the dropped
                // quotient bit and that remainder - round to nearest, even on a tie (manual 7.2.7).
                // So DIV_32 is the exactly rounded quotient.
                // UNTIL 2026-09-19 both products were taken >> 19 here (the "Q19 window"). That drops
                // the remainder's low 19 bits: a remainder just above V looked smaller than V, QUOT_UP
                // was not taken, and about 1 in 100 quotients came out one unit low (the ones whose
                // exact value lies just above a rounding half). Traced 0x41CFEFD6 / 0x3F52CE8D:
                // quotient 0x77209A remainder 0xB with >> 19; 0x77209B remainder 0x50A1 with low 32,
                // which is the exact integer division. On 3,000 random operand pairs: 26 wrong before,
                // 0 after (DivideF32ExactTests). The earlier note that low 32 made the test @024244
                // "ALWAYS negative" predates the D<-AAP / Q<-ALU product delivery below
                // (_divfQvPending); with it the low 32 bits arrive in SC11 as they should.
                // The word @024242 carries Q,F: the product goes to the D DESTINATION only (same
                // D<-AAP / Q<-ALU split as the IMULUD QReg==1 consume rule below); `result` (F-bus =
                // ALU,A = SC12 = q-hat) is untouched so Q,F still latches the quotient estimate.
                if (State.Mpc == CsAddr.DivfRemScale)
                {
                    result = imuluLow;
                }
                else if (State.Mpc == CsAddr.DivfQvIssue)
                {
                    _divfQvProduct = imuluLow;
                    _divfQvPending = true;
                }
                // FZRO words (@024217): product overrides the F-bus same-word. (A Q,F word outside the
                // islands above does NOT override: its AAP result is presented one word later, so the
                // F-bus carries the word's own ALU result.)
                else if (word.QReg != 1) { result = imuluLow; }
            }
            else if (word.AapCtrl == 87)          // AAP2,IMULUD - unsigned double-width, high 32
            {
                // TWO RESULTS, and they are DIFFERENT halves. ND-5000 HW Description 10.1: the AAP
                // presents its result "one word in each F-cycle". The issuing word's F-bus carries
                // the LOW 32 bits and the next QReg==0 AAPSYNC word takes the HIGH 32. Both used to
                // be the high word, so the low half was never produced at all and MUL4/UMUL stored
                // zero: UMUL @002570 lands SC6 (low) and @002571 lands SC5 (high), and MUL4_WRITE
                // @027123 writes SC6 to the OR destination - the third operand - which the corpus
                // pins as the LOW half (W1 UMUL I2,I3,I4 with 3*4 ends I4=12, I1=0). The DIVF
                // reciprocal core is unaffected: it consumes the LATCHED word, which is still the
                // high half. [MUL4/UMUL 2026-09-21]
                ulong imuludFull = (ulong)a * (ulong)b;
                result = (uint)imuludFull;
                _aapImuludHigh = (uint)(imuludFull >> 32); _aapImuludPending = true;

                // UNSIGNED overflow for the ST,SAVM that follows: the product does not fit the
                // datatype width. IMULD (85) above latches this and IMULUD did not, so UMUL
                // published whatever the previous signed multiply had left. Same width rule as
                // IMULD - the two halves are the DATATYPE's width, not 32 and 32 - and unsigned,
                // so the test is simply "anything above the width". Pinned by the corpus:
                // "W1 UMUL I2,I3,I4" with 65537 * 65536 = 0x1_0001_0000 ends I1 = 1, I4 = 0x10000
                // and st = 512, O alone; the same instruction with 3 * 4 ends O = 0.
                int imuludWidth = dataType == 2 ? 16 : (dataType == 3 ? 8 : 32);
                _aapMulOverflow = (imuludFull >> imuludWidth) != 0 ? 1 : 0;

                // DIVF power-of-two-divisor detect (see _divfRecip2Normalize doc). The float-divide
                // reciprocal-seed multiply is uniquely A,BM20 (a == 0x00010000) B,SC6. SC6 == 0 (b == 0)
                // means the divisor mantissa is all-zero -> exact power of two -> reciprocal exactly
                // 2.0 -> short path that omits the mandatory +1 normalize. Latch so the immediately
                // following EXUC-sneak Q,F load (DIVFI_UV body: Q = dividend mantissa) sets the
                // quotient significand's integer bit, which QUOT_EXP's Q+SC2 ADD then carries into the
                // exponent. Condition is deliberately tight (this exact IMULUD operand pair) so it
                // cannot fire on any other AAP multiply in the reciprocal core.
                // SCOPED BY CS ADDRESS as well as by operands. The operand test alone is NOT tight:
                // the decimal-conversion loop issues "AAP2,IMULUD A,BMLC B,SC1" at @024626 with
                // LC = 16, so a = BMLC = 1 << 16 = 0x00010000 - the same value as BM20 - and b = SC1
                // is zero once the digits run out. That armed this latch and the NEXT Q,F, which
                // belongs to WPCONV at @024627, came out with a spurious bit 22: "W1 WPCONV 0x2000"
                // of 123 wrote 0x12 0x7C where the answer is 0x12 0x3C. [DIVF latch leak 2026-09-22]
                if (a == 0x00010000u && b == 0u && State.Mpc == CsAddr.DivfRecipSeed)
                {
                    _divfRecip2Normalize = true;
                }
            }

            // AAP floating-point coprocessor (see Aap.cs). An AAP2,<func> word carrying a
            // FLOAT datatype issues an FPU primitive whose result is latched, then a later
            // word with AAPSYNC reads it onto the F-bus. On BOTH the issuing and the sync
            // word the ALU is ALU,FZRO - the arithmetic lives entirely in the AAP, so the
            // FZRO output (0) is a placeholder we override here. AAP_CTRL = type(bits7-5) +
            // op(bits4-0); type 2 = AAP2. [Trace: ADDF 002167/002170, MULF 002355/002356.]
            // DOUBLE (dataType 5, TYP,DF) still passes through unmodeled: it feeds two 32-bit
            // operand halves across two words and reads the 64-bit result back in two halves
            // (ADDD 002204-207 / RES2D 002404) - the operand-split plumbing is not built yet.
            int aapType = word.AapCtrl >> 5;
            int aapOp = word.AapCtrl & 0x1F;
            // AAP2,CTF (op 29 = convert-to-float) and AAP2,CTI (op 27 = convert-to-integer) - the
            // int<->float CONVERT family (WCONVF/HCONVF/BYCONVF word/half/byte->float; FCONVW/FCONVH/
            // FCONVBY float->word/half/byte). Both latch a SINGLE (32-bit) result and are delivered by
            // the normal single AAPSYNC read-out below (CTF's delivery word @002712 carries AAPSYNC +
            // D,ALU,REG37 + ST,SAVF, exactly the ADD/MUL pattern; CTI's @002730 carries AAPSYNC + D,SC7,
            // then an FL_INT/CTW range-check tail of ordinary ALU words finishes placement). Keyed on
            // aapOp (not dataType) because the CTF issue word's TYP is inconsistent - WCONVF @002711 is
            // fused and carries TYP,DR (dataType 0) while BYCONVF's CTF issue @002671 carries TYP,F
            // (dataType 1). We exclude the DOUBLE converts (TYP,DF -> dataType 5), whose CTDF/DFL_INT
            // two-half operand plumbing is not modelled yet (they fall through to the double branch,
            // which produces 0 for CTF/CTI aapOps just as before this change). The `a` operand is the
            // routed A-port value: the sign-extended integer source for CTF, the float bits for CTI.
            // [Convert dispatch-block + CTF/CTI fix 2026-08-01; see ConvertHostMathCrossCheckTests.]
            if (aapType == 2 && aapOp == 29 && dataType == 5)   // AAP2,CTF double: int -> native double
            {
                // WCONVD @002714/@002715 - "W DCONV I1,A1". The single-precision CTF/CTI branches
                // below are both guarded dataType != 5, so the DOUBLE convert issued nothing at all
                // and the CTDF delivery pair @002676/@002677 wrote a zero AAP result. It was
                // invisible in a register trace for the same reason the CLRD pair store was: the
                // value is 0 and the destination register already held 0.
                ulong dp = Aap.DoubleFromInt32((int)a);
                Regs.AapResult = dp;
                Regs.AapResultPending = true;
                Regs.AapResultIsDouble = 1;
                Regs.AapReadPhase = 0;
                Regs.AapZ = dp == 0 ? 1 : 0;
                Regs.AapS = (int)(dp >> 63);
                Regs.AapO = 0;                                  // int->double never overflows
            }
            else if (aapType == 2 && aapOp == 29 && dataType != 5)   // AAP2,CTF single: int -> native float
            {
                _convertDestFromDeliveryType = true;            // dest bank follows the delivery word TYP (float->A)
                uint fp = Aap.SingleFromInt32((int)a);
                Regs.AapResult = fp;
                Regs.AapResultPending = true;
                Regs.AapResultIsDouble = 0;
                Regs.AapReadPhase = 0;
                Regs.AapZ = fp == 0 ? 1 : 0;
                Regs.AapS = (int)(fp >> 31);
                Regs.AapO = 0;                                  // int->float never overflows a single
            }
            else if (aapType == 2 && aapOp == 27 && dataType != 5)   // AAP2,CTI single: native float -> int
            {
                _convertDestFromDeliveryType = true;            // dest bank follows the delivery word TYP (int->X)
                uint iv = (uint)Aap.SingleToInt32(a);
                Regs.AapResult = iv;
                Regs.AapResultPending = true;
                Regs.AapResultIsDouble = 0;
                Regs.AapReadPhase = 0;
                Regs.AapZ = iv == 0 ? 1 : 0;
                Regs.AapS = (int)(iv >> 31);
                Regs.AapO = 0;
            }
            else if (aapType == 2 && dataType == 1)   // AAP2 primitive, single-precision float
            {
                bool ovf = false;
                bool unf = false;
                bool handled = true;
                uint fp;
                switch (aapOp)
                {
                    case 8: fp = Aap.SingleAdd(a, b, out ovf, out unf); break;     // AAP2,ADD   A + B
                    case 16: fp = Aap.SingleSubBA(a, b, out ovf, out unf); break;  // AAP2,SUBBA B - A
                    case 2: fp = Aap.SingleMul(a, b, out ovf, out unf); break;     // AAP2,MUL   A * B
                    default: fp = 0; handled = false; break;
                }
                if (handled)
                {
                    Regs.AapResult = fp;
                    Regs.AapResultPending = true;
                    Regs.AapResultIsDouble = 0;
                    Regs.AapReadPhase = 0;
                    Regs.AapZ = fp == 0 ? 1 : 0;
                    Regs.AapS = (int)(fp >> 31);
                    Regs.AapO = ovf ? 1 : 0;
                    // FO/FU trap-condition latches, sticky per instruction (see Registers.Fo).
                    if (ovf) { Regs.Fo = 1; }
                    if (unf) { Regs.Fu = 1; }
                }
            }
            else if (aapType == 2 && dataType == 5 && word.DataType == 5
                     && !(word.OrEnable != 0 && word.AOp == 63))
            {
                // INTERNAL double-precision AAP op (raw TYP,DF, real A/B operand selects) - the
                // transcendental argument-reduction/polynomial path, NOT a macro ADDD/SUBD/MULD.
                //
                // GUARD (!(OrEnable && AOp==63)) added 2026-07-31: COMPD @002147 is the ONE macro
                // double AAP op that carries TYP,DF (word.DataType==5) instead of TYP,DR like
                // ADDD/SUBD/MULD - "AAP2,SUBBA TYP,DF A,ALU,REG37 ORB,IN ... READ ADACT ORCON=34".
                // Without the guard COMPD entered THIS transcendental branch, which just latches the
                // "high halves" and waits for a low-half feed word that never comes in the macro
                // operand-feed style (A,ALU,REG37/ORB,IN + READ ADACT), so nothing computed and the
                // double compare set NO flags (Z/S stuck at 0 - the DoubleCompare_NoFlags_OPEN red).
                // The macro feed is uniquely A,ALU,REG37 (AOp==63) + ORB,IN (OrEnable) - the same
                // predicate the doubleAapIssue ALTEN A-operand handler above keys on - and the true
                // transcendental DF words use internal selects (A,RF1D), so this guard routes COMPD
                // to the macro net-effect branch below (which the delivery side at word.Dest!=31 was
                // already built to finish) while leaving the transcendental path untouched.
                // Example: XREDU_F5 @026120 "AAP2,MUL TYP,DF A,RF1D B,SC5" then @026121 "TYP,DF
                // A,RF1D B,SC14". The 64-bit A and B operands are fed HIGH-half first on THIS word,
                // LOW-half on the following TYP,DF word; the routed a/b here are the HIGH halves
                // (a = RF1D high = pi high, b = SC5 high). Latch them + the op and defer the compute
                // to the low-half word below - we cannot compute yet without the low halves.
                // (Distinct from the macro TYP,DR path: there the operands come from InstrRin/OCA
                // via the ORB,IN/ALTEN net-effect in ONE word.)
                Regs.AapDfAHi = a;
                Regs.AapDfBHi = b;
                Regs.AapDfOp = aapOp;
                Regs.AapDfFeedPending = true;
            }
            else if (dataType == 5 && word.DataType == 5 && aapType != 2 && Regs.AapDfFeedPending)
            {
                // LOW-half feed word of an internal double AAP op (e.g. XREDU_F5 @026121 "TYP,DF
                // A,RF1D B,SC14"): the routed a/b are the LOW 32 bits of A and B. Assemble the full
                // 64-bit operands (high halves latched on the issue word) and compute now, delivering
                // over the two-phase AAPSYNC read-out just like the macro double result. ND doubles
                // are stored high word first, so (hi << 32) | lo. Aap.Double* take (A, B) in the same
                // order as the single-precision Single* primitives (SUBBA = B - A).
                ulong opA = ((ulong)Regs.AapDfAHi << 32) | a;
                ulong opB = ((ulong)Regs.AapDfBHi << 32) | b;
                bool ovfDf = false;
                bool unfDf = false;
                ulong dresDf;
                switch (Regs.AapDfOp)
                {
                    case 8: dresDf = Aap.DoubleAdd(opA, opB, out ovfDf, out unfDf); break;     // AAP2,ADD   A + B
                    case 16: dresDf = Aap.DoubleSubBA(opA, opB, out ovfDf, out unfDf); break;  // AAP2,SUBBA B - A
                    case 0: dresDf = Aap.DoubleSubBA(opB, opA, out ovfDf, out unfDf); break;   // AAP2,SUBAB A - B
                                                                                               // (REM_D remainder @027174 "AAP=0x40 TYP,DF A,SC7 B,SC5" = x - q*y;
                                                                                               // unmapped it fell to the default 0 and A1/E1 delivered zeros)
                    case 2: dresDf = Aap.DoubleMul(opA, opB, out ovfDf, out unfDf); break;     // AAP2,MUL   A * B
                    default: dresDf = 0; break;
                }
                Regs.AapDfFeedPending = false;
                Regs.AapResult = dresDf;
                Regs.AapResultPending = true;
                Regs.AapResultIsDouble = 1;
                Regs.AapReadPhase = 0;
                Regs.AapZ = dresDf == 0 ? 1 : 0;
                Regs.AapS = (int)(dresDf >> 63);
                Regs.AapO = ovfDf ? 1 : 0;
                if (ovfDf) { Regs.Fo = 1; }
                if (unfDf) { Regs.Fu = 1; }
            }
            else if (aapType == 2 && dataType == 5)   // AAP2 primitive, DOUBLE precision (64-bit), macro TYP,DR
            {
                // DOUBLE AAP (ADDD 002204-207 / SUBD / MULD): the microcode feeds the 64-bit A
                // and B operands to the AAP across two words using ORA,ALTEN ("OR A operand from
                // string source operand" - the alternate source-operand register), then reads the
                // 64-bit result back over two AAPSYNC words (high half first, low half second).
                // Rather than reverse-engineer the exact ALTEN half-by-half bus plumbing (the
                // per-word 32-bit feed is not detailed in the listing), we source
                // the two full 64-bit register operands directly here and compute the net
                // result, then deliver it over the two AAPSYNC words. This NET-EFFECT model is
                // VALIDATED against the functional CpuND500 double oracle, not assumed.
                // Operand registers: accumulator = ORB,IN (InstrRin); operand = the current OCA
                // register (R2). Convention A = HIGH 32, E = LOW 32 (functional
                // ReadDoubleRegister = (A << 32) | E, InstructionHelpers.cs:898). A = HIGH is
                // backed by 1988-libc primary evidence: 10.0 stored as 0x4110000000000000 and
                // ".float 10.0" = 0x41100000 (the top 32 bits) live in the A register. WRF banks:
                // A = base 4, E = base 12. [half-swap fix 2026-08-04: microword had E=HIGH, which
                // disagreed with the hardware-evidenced functional convention; both now A=HIGH.]
                EnsureOcaDecoded();
                // Accumulator feed. The macro double AAP words come in two styles in the
                // MICRO-5800-B30 listing:
                //   ORB,IN - the accumulator IS the register named in the instruction
                //            (ADDD @002204, SUBD @002246, MULD @002370).
                //   B,SC5 / B,SC7 - the 2- and 3-operand forms (ADD2D, SUB2D @002255-257,
                //            MUL2D, and the 3-operand ADD3D/SUB3D/MUL3D) have NO register in
                //            the instruction. Their FIRST operand is staged by the two
                //            preceding ORA,OP words into a scratch PAIR - high then low - and
                //            the AAP word names that pair on its B port:
                //              SUB2D  @002255 D,SC5   @002256 D,SC6   @002257 B,SC5
                //              COMP2D @002161 D,SC7   @002162 D,SC10  @002163 B,SC7
                //            so the low half always sits in the NEXT WRF index (SC5->SC6 = 16->17,
                //            SC7->SC10 = 18->19). Reading InstrRin for these indexed Wrf[4 + (-1)]
                //            = X4 and fed the AAP a zero accumulator, so "D SUB2 A1,A2" computed
                //            0 - A2 = -2.5 instead of 10.0 - 2.5. [D 2/3-operand acc feed 2026-09-22]
                int accIdx = Regs.InstrRin;
                ulong accVal = word.BOp == 16 || word.BOp == 18
                    ? ((ulong)Regs.Wrf[word.BOp] << 32) | Regs.Wrf[word.BOp + 1]
                    : ((ulong)Regs.Wrf[4 + accIdx] << 32) | Regs.Wrf[12 + accIdx];

                // MULAD PRODUCT-FEED ISLAND (@027224 MULADD_01, dec 11924) [MuladFD S flag
                // 2026-08-08, traced via Nd500xCorpus_TraceOneVector on MuladFD_Negative]:
                // the double MULAD's SECOND AAP op ("AAP2,ADD TYP,DR" right after the multiply's
                // delivery @027223 D,SC6 AAPSYNC) must add the just-computed PRODUCT to the third
                // operand - the accumulator register was already CONSUMED by the multiply and
                // re-reading it here computed acc+op (3.0 + 0) instead of product+op (-15 + 0),
                // giving the wrong sign AND value. Regs.AapResult still holds the delivered
                // product (delivery clears only the pending latch, never the value). The MuladFD
                // product is a SINGLE (the multiply ran in the single AAP lane) - an ND single is
                // exactly the high 32 bits of the equal-valued double (same sign/9-bit-exponent
                // layout, mantissa continues into the low word), so the widen is a plain <<32.
                if (State.Mpc == CsAddr.MuladdAddIssue)
                {
                    accVal = Regs.AapResultIsDouble != 0
                        ? Regs.AapResult
                        : (ulong)(uint)Regs.AapResult << 32;
                }

                // The OCA (second) operand may be a REGISTER (OcaKind==1) or a MEMORY double
                // (OcaKind==3). The net-effect register read only works for register operands; a
                // MEMORY operand's value is never loaded into Wrf[OcaReg], so it read 0 and the AAP
                // computed 0 - e.g. "D1 + <mem double>" produced 0 instead of the operand. When the
                // operand is memory, source it straight from OcaEa: a 64-bit ND-500 double is stored
                // big-endian, high word first (mirrors ReadDoubleRegister's (A:E) = (high:low)), so
                // the high half is at OcaEa and the low half at OcaEa+4. Register/constant operands
                // keep the register read (COMPD/SUBD/reg-reg ADDD all have OcaKind==1 here, verified).
                // [D-type mem-operand feed fix 2026-07-26; found via the e1-e4 sweep blind-spot.]
                ulong opVal;
                if (Regs.OcaKind == 3)
                {
                    IMicroMemory dmem = RequireMemory();
                    // OcaEa is a PROCESS LOGICAL data address: translate each half through the
                    // data capability like every other operand read (the +4 second-half read at
                    // the OCA word does the same). Read raw it was only right while data paging
                    // was off; under SINTRAN `d byconv b.0x1C,r1` in CPU-STAT's trap-handler call
                    // chain (B = 0x08001804, the frame in the THA area) handed 0x08001820 to the
                    // RAM array and threw IndexOutOfRange at DCONVBY 0o2733. [B31 cause 4,
                    // 2026-09-27]
                    opVal = ((ulong)dmem.Read(TranslateData(Regs.OcaEa, isWrite: false), 4) << 32)
                        | dmem.Read(TranslateData(Regs.OcaEa + 4, isWrite: false), 4);
                }
                else if (Regs.OcaKind == 2)
                {
                    // A constant operand of a D instruction is the double in AC (high word) and OC.DP (low word):
                    // the IDU put it there for a :D constant, and the CMIS routines left it there for an integer or a
                    // :W/:F constant. (The D LOOP DoubleFromInt32 feed keyed on seven microword addresses that stood
                    // here is gone. [B39 2026-10-19])
                    opVal = ((ulong)Regs.OcaConst << 32) | Regs.OcaConstLo;
                }
                else
                {
                    int opIdx = Regs.OcaReg;
                    opVal = ((ulong)Regs.Wrf[4 + opIdx] << 32) | Regs.Wrf[12 + opIdx];   // A = HIGH, E = LOW
                }
                bool ovfD = false;
                bool unfD = false;
                ulong dres;
                switch (aapOp)
                {
                    case 8: dres = Aap.DoubleAdd(opVal, accVal, out ovfD, out unfD); break;     // A + B
                    case 16: dres = Aap.DoubleSubBA(opVal, accVal, out ovfD, out unfD); break;  // B - A (acc - operand)
                    case 0: dres = Aap.DoubleSubBA(accVal, opVal, out ovfD, out unfD); break;   // AAP2,SUBAB A - B (operand - acc),
                                                                                                // mirrored from the internal-DF switch for op-space parity
                    case 2: dres = Aap.DoubleMul(opVal, accVal, out ovfD, out unfD); break;     // A * B
                    default: dres = 0; break;
                }
                if (aapOp == 30)
                {
                    // AAP2,CBF - "convert between floats", AAP2_OP value 30. The engine had NO
                    // branch for it, so it fell into the default above and produced a zero DOUBLE.
                    // That zero could not even be delivered: its consumer CTF @002672 is TYP,F and
                    // the single AAPSYNC path is gated on AapResultIsDouble == 0, so "D FCONR
                    // A1,A2" wrote nothing to A2 at all.
                    //
                    // Its user here is DCONRF @002767, "ALU,FZRO AAP2,CBF TYP,DR A,ALU,REG37 ...
                    // AB,ADR+4 OR.N OR,NE ORA,OP ORD,IN", which presents the double's HIGH half
                    // while @002770 presents the LOW half. This branch's net-effect model already
                    // holds the whole 64-bit operand in opVal, so the two-cycle feed needs no
                    // plumbing of its own.
                    //
                    // An ND-500 single IS the high 32 bits of the equal-valued double - same sign
                    // and 9-bit exponent layout, the mantissa simply continues into the low word.
                    // The MULAD product-feed island above relies on the same fact in the other
                    // direction (it widens a single to a double with a plain <<32).
                    //
                    // HONEST LIMIT: FCONR is the ROUNDED convert and this TRUNCATES. No corpus
                    // vector separates the two - both fconr_D_fortytwo and fconr_D_hundred have an
                    // all-zero low half, so rounding and truncation give the same answer. A vector
                    // whose double carries a nonzero low half would settle it.
                    // The delivery word CTF @002672 is TYP,F while the macro is D, so the OR
                    // destination bank must follow the DELIVERY word's type (float -> A bank),
                    // not InstrDt. Without this the single landed in X2 instead of A2 - the
                    // value was right and the register was wrong.
                    _convertDestFromDeliveryType = true;
                    uint cbf = (uint)(opVal >> 32);
                    Regs.AapResult = cbf;
                    Regs.AapResultPending = true;
                    Regs.AapResultIsDouble = 0;
                    Regs.AapReadPhase = 0;
                    Regs.AapZ = cbf == 0 ? 1 : 0;
                    Regs.AapS = (int)(cbf >> 31);
                    Regs.AapO = 0;
                }
                else if (aapOp == 27)
                {
                    // AAP2,CTI with the DOUBLE data type - the double-to-integer converts
                    // `d byconv` / `d hconv` / `d wconv` (DCONVBY 0o2733, DCONVH 0o2736, DCONVW
                    // 0o2741). Each issues AAP=0x5B (type 2, op 27) on its first operand word
                    // (TYP,DR high half -> SC5), reads the low half on the next (TYP,F -> SC6) and
                    // jumps to DCTW 0o27606, whose word is "A,BM00 D,SC7 ST,SAVM AAPSYNC=1": the AAP
                    // result lands in SC7, the range-check tail follows, and CTW_1+1 0o27616 stores
                    // SC7 to the destination operand (McRead 2026-09-27). Until now the double
                    // convert fell through to the arithmetic switch's `default: dres = 0` and the
                    // AAPSYNC read delivered a zero integer for EVERY double
                    // (DoubleToIntegerConvertTests: 1.0, 100.75, 300.5, 70000.25 -> 0 on all three
                    // widths). Measured on CPU-STAT (B31 cause 4): `d byconv b.0x1C,r1` at
                    // 0x080040D4 and `d byconv r4,r1` at 0x08004145 in its heap init.
                    // The whole 64-bit source is already in opVal (register pair, memory double or
                    // :D constant), so the two-cycle feed needs no plumbing here either. The result
                    // is a single 32-bit INTEGER delivered over the single AAPSYNC path with the
                    // destination bank following the delivery word's type (int -> X), exactly as
                    // the single-precision CTI above. Narrowing to byte/halfword and the IOV check
                    // are the microcode tail's own ALU work on SC7; the overflow latched here is the
                    // int32 one.
                    _convertDestFromDeliveryType = true;
                    uint cti = (uint)Aap.DoubleToInt32(opVal, out bool ctiOvf);
                    Regs.AapResult = cti;
                    Regs.AapResultPending = true;
                    Regs.AapResultIsDouble = 0;
                    Regs.AapReadPhase = 0;
                    Regs.AapZ = cti == 0 ? 1 : 0;
                    Regs.AapS = (int)(cti >> 31);
                    Regs.AapO = ctiOvf ? 1 : 0;
                }
                else
                {
                    Regs.AapResult = dres;
                    Regs.AapResultPending = true;
                    Regs.AapResultIsDouble = 1;
                    Regs.AapReadPhase = 0;
                    Regs.AapZ = dres == 0 ? 1 : 0;
                    Regs.AapS = (int)(dres >> 63);   // full-double sign (bit 63)
                    Regs.AapO = ovfD ? 1 : 0;
                    if (ovfD) { Regs.Fo = 1; }
                    if (unfD) { Regs.Fu = 1; }
                }
            }

            // The word's OWN ALU output, kept for Q,F on an AAPSYNC delivery word (see the Q,F
            // case below): the F-bus override that follows is for the DESTINATION.
            uint aluOutBeforeSync = result;
            // AAPSYNC: deliver the pending single-precision AAP result onto the F-bus so this
            // word's destination write and ST,SAVF status use it instead of the FZRO output.
            if (word.AapSync != 0 && Regs.AapResultPending && Regs.AapResultIsDouble == 0)
            {
                // D,NONE (Dest 24) means the word routes NO destination - a COMPARE delivery
                // (COMPF/COMPD @002151/@002152 "ST,SAVF" then "ALU,ANDCB A,ALU,STS B,Q ST,LOAD").
                // Those words carry their OWN ALU operation on the status word, so the AAP must
                // deliver only the STATUS latches; putting the result half on the F-bus overwrote
                // the status ANDCB mask and, once ST,LOAD became the real status write (item 81),
                // landed the float result's low half in the status register.
                if (word.Dest != 24) { result = (uint)Regs.AapResult; }
                if (word.AOp != 60)   // see the double branch: a status read-modify word keeps its own flags
                {
                    Regs.MZro = Regs.AapZ;
                    Regs.MSgn = Regs.AapS;
                    Regs.MSgnRaw = Regs.AapS;   // float result: raw == width sign (32-bit)
                    Regs.MCry = 0;              // float arithmetic sets no carry (functional Add.cs)
                    Regs.MOvfl = Regs.AapO;
                }
                Regs.AapResultPending = false;
            }
            // AAPSYNC, double: the 64-bit result is read out over two sync words (ADDD
            // 002206 phase 0, 002207 phase 1). We write BOTH register halves explicitly on the
            // FIRST sync (the decoded dest routing only names the A/low bank, so the E/high bank
            // must be written here) and set the F-bus to the LOW half so any dest write to the
            // low bank is idempotent; the phase-1 word re-delivers the low half and clears the
            // pending latch. Result survives whichever half each sync word actually routes.
            else if (word.AapSync != 0 && Regs.AapResultPending && Regs.AapResultIsDouble != 0)
            {
                uint lo = (uint)Regs.AapResult;
                uint hi = (uint)(Regs.AapResult >> 32);
                if (word.Dest == 31)
                {
                    // MACRO double delivery (D,ALU,REG37 => word.Dest == 31): both sync words route
                    // the A bank via REG37 - and A is now the HIGH half - so the E/low bank must be
                    // written explicitly here.
                    // Only COMMIT when the delivery word actually routes a destination: the double
                    // ARITHMETIC delivery words (SUBD 002250/002251, ADDD, MULD) carry D,ALU,REG37 and
                    // must write; the double COMPARE delivery words (COMPD 002151/002152) have NO D-dest
                    // (only ST,SAVF/ST,LOAD) - a compare must set flags WITHOUT clobbering the register.
                    if (Regs.AapReadPhase == 0)
                    {
                        // WHERE the pair goes is the delivery word's ORCON.D, not always the
                        // register named in the instruction. ADDD/SUBD/MULD deliver with ORD,IN
                        // (@002250/002251), but the 2- and 3-operand forms deliver through RES2D
                        // @002404-406 / @002413-414, which carry ORD,OP1 and ORD,OP - the result
                        // belongs to an OPERAND SPECIFIER. With InstrRin = -1 for those opcodes the
                        // pair landed in Wrf[3]/Wrf[11] (X4/SC4) and A1 kept its old value, which is
                        // why "D SUB2 A1,A2" left A1 untouched. [D 2/3-operand delivery 2026-09-22]
                        int orconDelivery = _pendingOrconD >= 0 ? _pendingOrconD : word.Orcon & 3;
                        int destKind = orconDelivery == 2 ? Regs.Op1Kind
                            : orconDelivery == 1 ? Regs.OcaKind
                            : 1;
                        int destReg = orconDelivery == 2 ? Regs.Op1Reg
                            : orconDelivery == 1 ? Regs.OcaReg
                            : Regs.InstrRin;
                        if (destKind == 3)
                        {
                            uint destEa = orconDelivery == 2 ? Regs.Op1Ea : Regs.OcaEa;
                            IMicroMemory dmemOut = RequireMemory();
                            dmemOut.Write(TranslateData(destEa, isWrite: true), 4, hi);
                            dmemOut.Write(TranslateData(destEa + 4, isWrite: true), 4, lo);
                        }
                        else
                        {
                            Regs.Wrf[4 + destReg] = hi;    // A bank (HIGH 32) - explicit
                            Regs.Wrf[12 + destReg] = lo;   // E bank (LOW 32) - explicit
                        }
                        Regs.AapReadPhase = 1;
                    }
                    else
                    {
                        Regs.AapResultPending = false;
                    }

                    // Suppress this word's REG37 D-port for BOTH delivery words. The pair above is
                    // the whole result, and the D-port would add a third 32-bit write. A D-lane
                    // transcendental ends at DWRITE_AAP @027466-@027470, whose two delivery words
                    // @027467 and @027470 each fired one: the second reaches the D-port through the
                    // OR,NE latch @027467 arms, so suppressing only the first moved the stray write
                    // from one word to the next instead of removing it.
                    _aapDoublePairWritten = true;
                    // The A/E register pair is written EXPLICITLY above, so the delivery word's
                    // REG37 D-port is suppressed for that word (_aapDoublePairWritten): for a DOUBLE
                    // macro (InstrDt==5) OrDestRegisterBank routes it to the X bank, which deposited
                    // the low word in the matching index register. Every D-lane transcendental ends
                    // that way through DWRITE_AAP @027466-@027470, so "D SIN A1" also wrote I1.
                    // Reported as item 32 finding 4 and measured on the corpus: FloatMath_sin_D_8
                    // expected I1 = 0x11111111 and the engine left 0x9DE4DFC5, the result's low word.
                    // The F-bus keeps the LOW half, which is what the following word reads.
                    // [spurious X-bank write removed 2026-09-21; half-swap fix 2026-08-04.]
                    if (word.Dest != 24) { result = lo; }
                }
                else
                {
                    // TRANSCENDENTAL / internal double delivery: each sync word carries its OWN direct
                    // destination (e.g. XREDU_F6 @026126 "D,SC11 AAPSYNC" then @026127 "D,SC12 AAPSYNC"),
                    // reading the 64-bit result out HIGH half first, LOW half second. We put the matching
                    // half on the F-bus and let this word's normal destination routing store it into its
                    // OWN register (SC11 := hi, SC12 := lo). The macro's A/E-bank explicit write must NOT
                    // run here - it would leave both direct dests holding the low half (SC11 == SC12 ==
                    // lo), which then feeds the following AAP2,SUBBA (A,SC11 B,SC7 / A,SC12 B,SC14) a
                    // corrupt operand. [Internal double read-out fix 2026-07-31, cos(0.5) trace.]
                    if (Regs.AapReadPhase == 0)
                    {
                        if (word.Dest != 24) { result = hi; }
                        Regs.AapReadPhase = 1;
                    }
                    else
                    {
                        if (word.Dest != 24) { result = lo; }
                        Regs.AapResultPending = false;
                    }
                }
                // ST,SAVA (STATUS 4) means "SAVE STATUS FROM ALU OPERATION"
                // [microcode-5000-def.json STATUS.4]; ST,SAVF (6) is the floating one. A word that
                // carries BOTH its own ALU operation feeding ST,SAVA and an AAPSYNC must therefore
                // keep the ALU flags - the AAPSYNC only puts the result half on the F-bus.
                // DLOOPI_END+1 @027422 and DLOOPD_END+1 @027424 are exactly that shape
                // ("ALU,A SLOW2 A,SC7 B,X1 ST,SAVA ... AAPSYNC"): they report the INDEX, and the
                // AAP flags left over from the limit compare at @027411 overwrote them, so
                // "D LOOP A1,$2,$10,$-10" ended S=1 from the negative compare instead of S=0 from
                // the index 2.0. The F forms pass because their flag word @027416 carries no
                // AAPSYNC at all - which is why only the D forms showed it.
                // [ST,SAVA keeps the ALU flags 2026-09-22]
                // A,ALU,STS (A-operand select 60) means the word's own ALU is operating ON the
                // status register - AXID_WRITE+2 @027305 "ALU,AND A,ALU,STS B,Q D,ALU,REG37 AAPSYNC"
                // masks the status with Q, and the NEXT word @027306 "C,ALU ALU,A ALUF,OR A,ALU,STS
                // B,SC5 ST,LOAD COND,MZRO" picks its arm from THAT zero test. Letting the AAP's own
                // Z overwrite it chose the OR arm on a nonzero result and set Z for a nonzero AXI.
                if (word.Status != 4 && word.AOp != 60)
                {
                    Regs.MZro = Regs.AapZ;
                    Regs.MSgn = Regs.AapS;                // full-double sign (bit 63)
                    Regs.MSgnRaw = Regs.AapS;
                    Regs.MCry = 0;
                    Regs.MOvfl = Regs.AapO;
                }
            }

            // HCONVBY value sign-extension (byte -> halfword). SCOPED to the HCONVBY value-write word
            // @001543 (octal 1543 = 867). A CONVERT of a SHORTER to a LONGER integer type is by SIGN
            // EXTENSION (ND-500 Reference Manual 15.2), so BY HCONV of 0x80 must land 0xFF80, not 0x0080.
            // The microcode carries this on @001543's typed write "ALU,A TYP,BY A,SC3 ... D,ALU,REG37
            // ST,SAVA WRITE": the TYP,BY F-bus is sign-extended onto the (halfword) destination. Our
            // Alu.Execute width-MASKS a TYP,BY result to 0xFF (zero-extend) and the ORD,OP register
            // write stores the value verbatim (no width mask), so the byte sign is lost. The later
            // SARG=0xFF80 words @001544/@003214/@003215/@003216 are STATUS-only (S/O flags) and the
            // sign-restoring rewrite @003213 is NOT on the HCONVBY path (reached only via BYCONVW) -
            // PROVEN by a per-microword single-step trace (Sweep_TraceOneVector): the dest holds 0x0080
            // from @001543 through GET_NEXT, @003213 never executes. So the value fix belongs HERE, at
            // the value-write: sign-extend the byte (bit 7) to a halfword, zero-extended into the word
            // register (0x80 -> 0x0000FF80; 0x7F -> 0x0000007F; 0xFF -> 0x0000FFFF). dataType == 3 is
            // TYP,BY. NOTE: the same shorter->longer sign extension applies to the other convert
            // value-writes (BY WCONV, H WCONV, ...) when those opcodes are gated into the corpus; add
            // their CS addresses here at that time. [BY HCONV sign-extend, trace-grounded 2026-07-27]
            // RETIRED 2026-09-08 (dispatch direction fix, IntConvertDispatchDirectionTests). The
            // trace above was taken with BY HCONV dispatched to HCONVBY @001542 - the HALFWORD-to-byte
            // routine - so "the dest holds 0x0080 from @001543" was the wrong routine truncating the
            // wrong way, and this rewrite made it look like a widening. BY HCONV now dispatches to
            // BYCONVH @001532, whose @001533 `C,ALU A,MARG MARG=200 D,SC4 COND,MSGN` and @003211
            // `OR A,SC3 B,SC4 TYP,HW WRITE` sign-extend the byte natively (MARG is sign-extended,
            // OperandRouter case 9): 0x80 -> 0xFF80 without help. The sibling note that follows was
            // written under the same reversed dispatch and describes HCONVBI, which "BI HCONV" no
            // longer runs (it runs BICONVH @001516).
            //   if (State.Mpc == CsAddr.HconvByValueWrite && dataType == 3)
            //   {
            //       result = (uint)(ushort)(sbyte)(result & 0xFF);
            //   }

            // SIBLING CONVERT NOTE - BI HCONV (bit -> halfword) of a REGISTER source is DELIBERATELY
            // NOT touched here, even though it diverges from the functional golden on one vector
            // (BI HCONV 0xFFFFFFFE -> microword 1, functional 0). Do NOT "fix" it. Why:
            //   * The ARCHITECTURE (ND-500 Ref Manual ND-05.009.4 sec 15, p.254) says "conversion FROM
            //     bit -> result is 0 if the bit is cleared, 1 if set"; a bit operand is a single bit,
            //     LSB/bit0 for a register (p.2459/p.4183). bit0 of 0xFFFFFFFE = 0, so the ARCHITECTURAL
            //     answer is 0 - which the functional CpuND500 (our architectural answer key) produces.
            //   * The MICROWORD produces 1 because it FAITHFULLY runs the real MICRO-5800 ROM: the
            //     register-BI path HCONVBI @001536 -> @001541 -> CONV_TO_RBI @003172 tests SC3 = the
            //     whole containing HALFWORD (0xFFFE != 0), NOT the isolated bit. @001536 reads TYP,HW
            //     into SC3 (= the halfword) and @001541 "ALU,A A,SC3" feeds that halfword's zero-ness to
            //     @003172's "C,ALU ALU,FZRO ALUF,A A,BM00" (COND,MZRO) which then emits BM00(=1). The
            //     correctly-isolated bit0 = 0 that @001537 (TYP,BI) computed into SC4 is left UNUSED by
            //     the ROM. A per-microword single-step (Sweep_TraceOneVector) confirmed the engine
            //     reproduces the ROM word-for-word.
            //   * Therefore microword=1 is most likely the TRUE SILICON behaviour - a real microcode
            //     quirk on the unusual register-BI-source convert that deviates from the manual - and
            //     the microword's whole PURPOSE is to be the faithful silicon oracle. Forcing it to 0
            //     (e.g. routing SC4 into CONV_TO_RBI) would make the oracle LIE about the hardware to
            //     match the manual. Owner-confirmed 2026-07-28: leave it faithful. The functional golden
            //     stays the architectural answer key; this 1 sweep diverge is EXPECTED and permanent.
            //     Only a real ND-5000 HW trace of this exact vector could make "most likely" certain.

            // EXPISO (EXPONENT ISOLATE) - AAP_CTRL = 377 octal (0xFF, all-ones). Per the ND-5000
            // Microprogram Guide (ND-05.022.1, the ALUF/EXPISO table): "ISOLATE FLOATING EXPONENT;
            // FBUS(8-0) <- F(30-22)". It is a POST-ALU F-bus transform: after the ALU computes its
            // result F, the exponent field (bits 30..22, the 9-bit biased ND-float exponent) is moved
            // down into F-bus bits 8..0 and the rest cleared, so the destination write receives the
            // isolated exponent as a small integer. The AAP unit performs it (hence the AAP_CTRL
            // encoding) but there is no separate AAPSYNC - the value replaces this word's own F-bus.
            //
            // This was previously a NO-OP (AapCtrl 0xFF decodes as aapType 7, which the AAP2 block
            // ignores), which silently broke EVERY float-to-integer path that isolates an exponent to
            // build a shift count: INTF/INTRF/INTD/INTRD (the INTEGER/INTEGER-ROUND macro ops), the
            // XREDU_F6 reduction (026124 "ALU,ANDCA ... D,SC1" then 026125 "027-SC1 -> LC"), ALOGD, and
            // - the reason this surfaced - the sin/cos/exp argument reduction. Without EXPISO, INTRF_U
            // (020343 "ALU,A A,SC5 ... D,SC1") wrote the FULL float value into SC1 instead of its
            // exponent, so 020344's "0427 - SC1" went hugely negative, COND,SORZ fired at 020345 and
            // INTRF returned the argument UN-rounded; the reduction quotient k never became an integer
            // and the reduced argument collapsed to ~0 (cos(0.5) returned the reduced arg, not cos).
            // Applied to the ALU F-bus result only (not the status flags - the EXPISO words carry
            // COND,MSEXO / no ST,SAV*, so flag polarity is unaffected). [EXPISO 2026-07-31, cos(0.5)
            // INTRF_U trace: SC5 40145F31 -> exponent 0x100 (256); 0427-256=23 >0 -> INTRF proceeds.]
            if (word.AapCtrl == 0xFF)
            {
                result = (result >> 22) & 0x1FF;
            }

            // The D-port activates with the word's own OR_ENABLE or a pending OR,N latch
            // from the previous word (the ADD2 write-back pattern: word 2 carries
            // "OR,N + ORD,OP1", word 3 just selects the port).
            // Deferred AAP2,IMUL (84) product delivery (see _aapImulPending doc): the product latched
            // by a QReg==1 issue word (@025703/@025730, D,SC2) lands in the ISSUING word's D
            // destination at the next AAPSYNC word - @025706 in the executed EXPF path. Restricted to
            // pure sync words (AapCtrl == 0) so the issue word's own AAPSYNC (it carries one) cannot
            // self-deliver in the same cycle. Runs BEFORE this word's own dest write, so if a sync
            // word ever targets the same register its own (newer) value wins. [EXP 2^k scale 2026-08-08]
            if (word.AapSync != 0 && word.AapCtrl == 0 && _aapImulPending)
            {
                OperandRouter.WriteDest(Regs, in _aapImulIssueWord, _aapImulProduct);
                _aapImulPending = false;
            }

            // EVERY D,ALU,REG37 is intercepted here. The OR-logic destination port is select 31
            // and the router below deliberately has no case for it, so a word that escapes this
            // test dies with "Operand select D,ALU,REG37 not implemented yet [DEST=31 (0o37)]".
            // It used to require OR_ENABLE or a deferred OR,N write, which left the third case -
            // OR_ENABLE OFF and nothing deferred - falling through: that is what killed F REM
            // (0xFE58), F SQRT and F INT.
            //
            // With OR_ENABLE clear the port takes its DEFAULT, ORD,IN - the register decoded
            // from the current macro opcode. That is not a new rule: the A side already states
            // and relies on exactly it for A_OP 63 (see OperandRouter case 31, "this select is
            // only ever reached with OR_ENABLE CLEAR ... the port takes its DEFAULT source:
            // ORA,IN"). ORCON on a word without OR_ENABLE is inert data, so the field is NOT
            // read in that case - ORD,IN (0) is forced instead.
            if (word.Dest == 31)
            {
                // A double result is stored to the E:A pair by a PAIR of ORD,IN writes: the first
                // carries its own OR_ENABLE + OR,N (word 1 -> E high), the second is the OR,N-deferred
                // write (word 2 -> A low). DIVD @002522 (own OrEnable, TYP,DF) then @002523 (deferred,
                // TYP,DF) do exactly this; both are ORD,IN with dataType 5, so the ONLY hi/lo signal is
                // whether this is the deferred half. Pass that through to ConvertAwareDestBank.
                // Deferred only when there IS a latched OR,N from the previous word; a bare
                // OR_ENABLE-off word is the default-port case, not the second half of a pair.
                bool deferredOrWrite = word.OrEnable == 0 && _pendingOrconD >= 0;
                int orconD = _pendingOrconD >= 0 ? _pendingOrconD
                    : (word.OrEnable != 0 ? word.Orcon & 3 : 0);   // 0 = ORD,IN, the default port
                _pendingOrconD = -1;
                ResolveOrDestination(orconD, result, dataType, deferredOrWrite);
            }
            else if (word.Dest == 40)
            {
                // D,SPEC,MIB: loading the Memory-Input-Buffer COMMITS the instruction-memory
                // write - MIB (the data) is stored to the guest word at IMM,LA (Imm[2]). The
                // preceding D,IMM,MEM (015513) is only the arming strobe. This is the real
                // IMEMWR block store (015514: MIB := SC11 data, LA set at 015511). I-space and
                // D-space alias in the flat model, so IMEMWR then IMEMRD round-trips.
                RequireMemory().Write(Regs.Imm[2], AccessWidth(dataType), result);
                Regs.Mib = result;
            }
            else if (word.AapSync != 0 && word.AapCtrl == 0 && word.QReg == 1 && word.Dest != 31
                     && _aapImuludPending)
            {
                // QReg==1 (Q,F) AAPSYNC consume word: the pending IMULUD product goes to the D
                // DESTINATION while Q,F separately keeps this word's ALU result. The general consumer
                // above handles QReg==0 words by putting the product on the F-bus (read by the D dest);
                // but the DIVF reciprocal core also consumes IMULUD on Q,F words, where the D dest and
                // Q read DIFFERENT sources (D <- AAP product, Q <- ALU) - the single F-bus model can't
                // express that, so we route the AAP result straight to the D dest here.
                //
                // Every IMULUD in the DIVF reciprocal is consumed by the very next AAPSYNC before the
                // next issue, so the single-slot _aapImuludHigh latch is sufficient:
                //   DIVFI_00 @024176 IMULUD(BM20,SC6=divisor mant) -> @024212 D,MIC,VECT (the DIVTAB
                //     JMPREL index = top 6 bits of the divisor mantissa; without this MIC,VECT took the
                //     ALU dividend-mantissa which masks to 0 -> every divisor skipped the reciprocal
                //     seed at DIVTAB base @024300, the root cause of the fractional-quotient bug);
                //   DIVTAB row @0243xx IMULUD(reciprocal const,SC12) -> @024225 D,SC12;
                //   DIVFI_X0 @024226 IMULUD(SC11,SC12)             -> @024230 D,SC11;
                //   DIVFI_V9 @024234 IMULUD(SC12,SC11)             -> @024235 D,SC12.
                // (The QReg==0 @024240 IMULUD(SC10,SC12) -> D,SC12 is still taken by the F-bus path
                // above.) IMULUD is only ever pending inside DIVF, so this rule cannot affect any other
                // instruction. Q,F keeps ALU because the QReg write below reads `result`, untouched here.
                // [DIVF reciprocal seed+product delivery 2026-08-02; reverse-engineered from the DIVTAB
                // dispatch, see FloatDivide_LargeQuotient_MantissaDropped_OPEN + TraceFloatDivide_Diag.]
                OperandRouter.WriteDest(Regs, in word, _aapImuludHigh);
                _aapImuludPending = false;
            }
            else if (_divfQvPending)
            {
                // DIVF @024242 island (see the IMULU handler): D,SC11 takes the q-hat*V product
                // (Q19 window) while Q,F below keeps `result` (ALU,A = SC12 = q-hat).
                OperandRouter.WriteDest(Regs, in word, _divfQvProduct);
                _divfQvPending = false;
            }
            else
            {
                OperandRouter.WriteDest(Regs, in word, result);
            }

            // OR,N (ORCON bit 5): latch the destination OR-control for the NEXT word - and ONLY
            // the next word (armed here, promoted to _pendingOrconD at the top of the next word,
            // gone after that - see _orconDArmedNext).
            if (word.OrEnable != 0 && (word.Orcon & 0x20) != 0)
            {
                _orconDArmedNext = word.Orcon & 3;

                // OR,NE as well: also hand the next word THIS word's A-operand selection, so its
                // extension read comes from the same operand (see _orconAArmedNext).
                if ((word.Orcon & 0x10) != 0)
                {
                    _orconAArmedNext = (word.Orcon >> 2) & 3;
                }
            }

            switch (word.Status)
            {
                case 0: // hold
                    break;
                case 1: // K,ONE
                    Regs.K = 1;
                    break;
                case 2: // K,ZRO
                    Regs.K = 0;
                    break;
                case 3: // K,1IFZ - K := 1 if the ALU result was zero.
                    Regs.K = Regs.MZro;
                    break;
                case 4: // ST,SAVA - latch micro-status into main status [D]. The ALU is typed to the
                        // macro datatype (TYP,DR - e.g. TYP,BY for a byte NEG/ADD/SUB), so S and O
                        // must reflect that WIDTH. MSgn is already width-correct (taken at the
                        // datatype sign bit); O likewise uses the WIDTH-correct overflow MOvflWidth,
                        // NOT the 32-bit MOvfl. Example: BY NEG 0x80 = 0-0x80 -> ovflBits=0x80, so byte
                        // overflow (0x80>>7)&1 = 1 (the greatest-negative negate DOES overflow per
                        // ND-500 Ref 10.12), while the 32-bit (0x80>>31)&1 = 0 wrongly cleared it.
                        // Using MOvfl here made every sub-word ADD/SUB/NEG report O at 32-bit width and
                        // diverge from the functional CpuND500 (width-correct via DetectSubOverflow);
                        // MOvflWidth recovered NEG + ~48 sub-word __add_ cases (sweep diverge 4714 ->
                        // 4666). MOvfl stays the 32-bit value the internal COND,MOVFL microloops read;
                        // only the macro-visible O is corrected. VERIFIED this does not disturb the
                        // MON-call resume address (a SavaProbe trace showed ZERO ST,SAVA width
                        // differences on that path) - the earlier MonCall regression was a confounded
                        // observation (two buggy NEG test rows), not this change.
                    Regs.Zro = Regs.MZro;
                    Regs.Sgn = Regs.MSgn;
                    Regs.Cry = Regs.MCryWidth;   // width-correct carry (BY/H sub-word ADD/SUB), see MCryWidth
                    Regs.Ovfl = Regs.MOvflWidth;
                    break;
                case 5: // ST,SAVC - the COMP/TEST compare-specific flag save. Unlike SAVA it
                        // produces the ND-500 "true comparison" CORRECTED sign S = MSgn XOR MOvfl
                        // and CLEARS O (the overflow is consumed into the sign correction, so a
                        // signed IF< after COMP is exact even when the subtract overflows).
                        // VERIFIED against the real COMP microcode @000241
                        // (ALU,B-A CRY,ONE ... ST,SAVC ... COND,MSEXO) and nd500x COMPARE.md
                        // ("S = signbit XOR Overflow ... O is CLEARED by the line-4040 rule");
                        // matches the ND-500 Reference Manual Ch 10.9 "true comparison" and the
                        // functional CpuND500 Comp.cs (S = signBit ^ overflow). Was previously
                        // modeled as a plain raw SAVA copy [OPEN] (S=raw, O=1) - the differential
                        // oracle flagged the mismatch (INT_MIN COMP) and this resolves it.
                    Regs.Zro = Regs.MZro;
                    // Corrected sign (true comparison): use the WIDTH-correct overflow (MOvflWidth,
                    // taken at the DATATYPE sign bit) - not MOvfl (always bit 31). For W/F they are
                    // equal; for BY/H COMP at the 0x80/0x8000 sign boundary the sub-word overflow is
                    // what makes S agree with the functional CpuND500 (Comp.cs DetectSubOverflow).
                    Regs.Sgn = (Regs.MSgn & 1) ^ (Regs.MOvflWidth & 1);
                    // Carry stays the 32-bit MCry here. [NOTE 2026-07-24] Trying MCryWidth (as ST,SAVA
                    // uses) BROKE COMP-BI + 40 vectors: the COMP no-borrow carry is NOT the ADD
                    // carry-width - the microword's B-A uses FULL 32-bit operands, so the byte-position
                    // carry chain is not the byte reg>=operand the functional masks for. The 28 BY/H
                    // comp-carry diverges have a DIFFERENT root cause (operands not byte-masked before
                    // the B-A?), not ST,SAVC width. Left as MCry.
                    Regs.Cry = Regs.MCry;
                    Regs.Ovfl = 0;                                   // O cleared (consumed into the sign correction)
                    // The D TEST full-operand flag recompute that stood here (keyed on TESTFD @003171 and
                    // InstrDt == 5) is gone. TESTD @003002 reads the operand through REG37 into SC1 and TESTFD
                    // @003171 (via @003003: AND SRF4,SC1) derives Z and S from SC1, so the real microcode produces the
                    // flags. Evidence: with the recompute removed, DoubleTestFlagTests (register, memory and constant
                    // operands, zero exponent, -0.0) and the 87 D TEST cases of Table13FloatConstantTests all pass.
                    // [TESTFD island removed, B39 2026-10-19]
                    break;
                case 6: // ST,SAVF - the FLOAT flag save. After an AAPSYNC delivered the AAP
                        // result, the micro flags already hold the float result's Z/S, C=0 and
                        // the floating-overflow flag; copy them into main status. Matches the
                        // functional CpuND500 Add.cs float convention exactly: Z = result==0,
                        // S = result MSB, C = false (float sets no carry), O = floating overflow.
                    Regs.Zro = Regs.MZro;
                    Regs.Sgn = Regs.MSgn;
                    Regs.Cry = 0;
                    Regs.Ovfl = Regs.MOvfl;
                    break;
                case 9: // ST,SAVM - the multiply flag save: Z/S/C from the micro flags
                        // (the word copies the AAP product through its own ALU), O from
                        // the AAP multiply-overflow latch [D].
                    Regs.Zro = Regs.MZro;
                    Regs.Sgn = Regs.MSgn;
                    Regs.Cry = Regs.MCry;
                    Regs.Ovfl = _aapMulOverflow;
                    break;
                case 12: // ST,ACCA - "SAVE AND ACCUMULATE ALU STATUS" (ND-05.022.1 Appendix A entry
                         // 424; MICROCODE-FIELDS.md ST field value 1100; Microprogram Guide "Status
                         // bits control" table). Same save as ST,SAVA above, EXCEPT that the overflow
                         // is ORed onto whatever is already latched instead of replacing it.
                         //
                         // WHAT "ACCUMULATE" MEANS HERE IS READ OFF THE REAL MICROCODE, not guessed.
                         // Every ST,ACCA site in MICRO-5800-B30 is the SECOND status write of a
                         // two-part arithmetic instruction, and the FIRST is always an ST,SAVM /
                         // ST,SAVF that saved the AAP's status. MULADW (a*b+c) is the clearest:
                         //     002627 MULADW  AAP2,IMUL ...            ; start the integer multiply
                         //     002630          ... ST,SAVM ...         ; save status FROM THE MULTIPLY
                         //     002631          ALU,A+B ... ST,ACCA     ; add the product, ACCUMULATE
                         // MULADBY/MULADH (002617/002623) and the PSUM family (002640..002653) use the
                         // identical SAVM -> ACCA pairing. The point is that a multiply-add can
                         // overflow in EITHER the multiply OR the following add, and the macro-visible
                         // O must be set if either did - a plain SAVA on the add would silently
                         // discard a multiply overflow. So O is the STICKY bit: O |= this add's
                         // overflow.
                         //
                         // Z, S and C are REPLACED, not ORed, and that is forced rather than assumed -
                         // the final result of a MULAD is the ADD's result, so its zero/sign/carry are
                         // the add's. ORing Z is provably wrong: product 0 + addend 5 = 5 would report
                         // Z=1 from the SAVM. ANDing Z is provably wrong too: product 5 + addend -5 = 0
                         // would report Z=0. Only replacement satisfies both cases.
                         //
                         // Width handling follows ST,SAVA exactly (MCryWidth / MOvflWidth, taken at the
                         // datatype sign bit) so BY/H MULAD report sub-word C and O rather than 32-bit.
                         //
                         // Reached because the swapper does "w2 mulad $4,r.0" at octal 1000110110.
                    Regs.Zro = Regs.MZro;
                    Regs.Sgn = Regs.MSgn;
                    Regs.Cry = Regs.MCryWidth;
                    Regs.Ovfl = (Regs.Ovfl | Regs.MOvflWidth) & 1;   // sticky: multiply OR add overflow
                    break;
                case 13: // ST,ACCM - "SAVE AND ACCUMULATE MULTIPLY STATUS" (STATUS field value 1101).
                         // The multiply-status counterpart of ST,ACCA: exactly ST,SAVM's Z/S/C save
                         // (the word carries the AAP product through its own ALU, so the micro flags
                         // hold the product's Z/S/C), but the OVERFLOW is ACCUMULATED (sticky OR of the
                         // AAP multiply-overflow latch) instead of replaced - the same sticky-O rule
                         // ST,ACCA uses so a multiply-overflow in a multi-step arithmetic instruction is
                         // never silently discarded by a later add's status write.
                         //
                         // Derived from the CIND multi-dimensional-index path (In := In*(upper-lower+1)+
                         // index), where it is the multiply's status write:
                         //   027116 CIND_W  ALU,A-B ... ST,SAVA   ; SC7 = upper-lower
                         //   027117         ALU,A CRY,ONE ... ST,ACCA ; SC7 = range = (upper-lower)+1
                         //   027120         AAP2,IMUL A,ALU,REG37 B,SC7 D,SC5 ST,ACCM ; SC5 = In*range
                         //   027121         ALU,A+B A,SC5 B,SC10 ... ST,ACCA ; SC5 = In*range + index
                         //   027122         ALU,A A,SC5 ... D,ALU,REG37 ST,ACCA G,OOPS ; In := result
                         // ST,ACCM mirrors ST,SAVM (Regs.MCry, _aapMulOverflow) so the AAP overflow is
                         // saved, then made sticky - matching ST,ACCA's O |= convention. [CIND 2026-07-30]
                    Regs.Zro = Regs.MZro;
                    Regs.Sgn = Regs.MSgn;
                    Regs.Cry = Regs.MCry;
                    Regs.Ovfl = (Regs.Ovfl | _aapMulOverflow) & 1;   // sticky: accumulate AAP multiply overflow
                    break;
                case 14: // ST,ACCF - "SAVE AND ACCUMULATE FLOAT STATUS" (STATUS field value 1110). The
                         // FLOAT sibling of ST,ACCA(12)/ST,ACCM(13): exactly ST,SAVF's float save
                         // (Z = result==0, S = result MSB, C = 0 - float sets no carry) EXCEPT the
                         // floating OVERFLOW is ACCUMULATED (sticky OR of whatever is already latched)
                         // instead of replaced - the same sticky-O rule ACCA/ACCM use so a float
                         // overflow earlier in a multi-step float instruction is never discarded by a
                         // later write.
                         //
                         // READ OFF THE REAL MICROCODE, not guessed. It is the SECOND float-status write
                         // of the float/double multiply-add + a*x+i family; the FIRST is always an
                         // ST,SAVF that saved the AAP MULTIPLY's float status (seeding O). MULADF is the
                         // clearest (float a*b+c):
                         //   002633 MULADF    AAP2,MUL TYP,DR ...        ; start the float multiply
                         //   002634            ... ST,SAVF ... AAPSYNC   ; save status FROM THE MULTIPLY
                         //   027220 MULADF_01  AAP2,ADD TYP,DR ...       ; float-add the product + addend
                         //   027221 MULADF_02  ... ST,ACCF ... AAPSYNC   ; deliver the add result, ACCUMULATE
                         // MULADD (double, 027226 MULADD_02) and AXIF/AXID (a*x+i, @027247/@027267) use the
                         // identical SAVF -> ACCF pairing. O must be set if EITHER the multiply OR the add
                         // overflowed - a plain SAVF on the add would silently discard a multiply overflow.
                         // Z/S are REPLACED (the final result is the ADD's result), C stays 0 (float). The
                         // AAPSYNC on the ACCF word delivers the float ADD result, so MZro/MSgn/MOvfl hold
                         // the add's float status. Float is always full-width, so no MOvflWidth is needed.
                         // WRONG TURN (2026-08-08, do not repeat): a special "read AapZ/AapS directly
                         // when AAPSYNC" case here was tried for the MuladFD S=1!=0 corpus rows and had
                         // NO effect - the AAPSYNC delivery block already copies AapZ/AapS into
                         // MZro/MSgn before the ST field is processed, so on a delivery word
                         // MZro/MSgn ARE the AAP status. The real MuladFD bug was the add-issue word
                         // @027224 recomputing acc+operand from the REGISTERS instead of feeding the
                         // delivered PRODUCT (see the MULAD product-feed island in the macro double
                         // AAP branch).
                    Regs.Zro = Regs.MZro;
                    Regs.Sgn = Regs.MSgn;
                    Regs.Cry = 0;                                    // float sets no carry (matches ST,SAVF)
                    Regs.Ovfl = (Regs.Ovfl | Regs.MOvfl) & 1;        // sticky: accumulate float overflow
                    break;
                case 8: // ST,LOAD - load the F bus into the ALU status register.
                    // ONE status register (item 81). Zro/Cry/Sgn/K/Ovfl are views onto AluSts
                    // (bits 5/6/7/8/9), so this single assignment IS the macro-flag update and a
                    // read-modify-write microword (ALU,OR A,SARG B,SC1 ... A,ALU,STS) sees what the
                    // preceding ST,SAVA saved instead of a stale copy. It replaces the per-address
                    // projection list that existed only because the two were kept apart:
                    //   @024125 INT_MIN/-1 overflow, @024135/@024137/@024142 divide-by-zero,
                    //   DES_OUTR zero/sign status @021502/@021517, the decimal status loads, and
                    //   BCDC_OVF_END+6 @023327 (PWCONV integer overflow).
                    // Status bit layout is the ND-500 one: Z=5, C=6, S=7, K=8, O=9; DZ=12 is a trap
                    // bit the microword carries but does not model as a flag.
                    Regs.AluSts = result;
                    break;
                case 15: // TE,ALU,LOAD - load the F bus into the ALU trap-enable register
                         // (NEWCNTXT restores per-process trap enables through here).
                    Regs.AluTe = result;
                    break;
                default:
                    string mnemonic = MicroMnemonics.TryLookup("STATUS", word.Status, out string m)
                        ? m
                        : $"STATUS={word.Status}";
                    throw new InvalidOperationException($"Status operation {mnemonic} not implemented yet");
            }

            switch (word.QReg)
            {
                case 0: // hold
                    break;
                case 1: // Q,F - load Q from the F bus (ALU result).
                    // On an AAPSYNC DELIVERY word Q takes the word's own ALU output, not the AAP
                    // result that went to the destination. DCTBY 0o27541 (the `d byconv` tail)
                    // is "ALU,B-A,CRY,ONE A,BM10 B,SC14 D,SC7 Q,F ST,SAVM AAPSYNC": SC7 := the
                    // AAP's integer, Q := SC14 - 0x100 (+1) = the byte range mask; 0o27542 forms
                    // SC4 := 0x80 + SC7 and 0o27550 tests SC4 AND Q = 0 for "in range", and 0o27552
                    // sets O when it is not. With Q = the AAP result (1) every in-range byte and
                    // halfword conversion raised O (DoubleToIntegerConvertTests, 2026-09-27); the
                    // word forms of the same convert have no such mask word and were right. Same
                    // shape as the IMUL/IMULUD QReg==1 words above (D<-AAP, Q<-ALU) - those are
                    // keyed by address, this is the general rule for the sync word.
                    Regs.Q = word.AapSync != 0 ? aluOutBeforeSync : result;
                    // DIVF pow2-divisor normalize: the EXUC sneak of DIVFI_UV (@024176/@023212)
                    // loads Q = dividend mantissa on the short path. For a power-of-two divisor the
                    // quotient significand is in [1,2), so its integer bit (bit 22) must be set - the
                    // AAP reciprocal-2.0 side-effect the microword listing cannot express. QUOT_EXP's
                    // SC5 = Q + SC2 then carries this into the exponent, supplying the +1 the short
                    // path structurally omits. One-shot: consumed by the very first Q,F after the
                    // reciprocal-seed multiply latched it. (Long path re-seeds/refines Q via the
                    // Newton loop and never sets this latch - SC6 != 0 there - so it is unaffected.)
                    if (_divfRecip2Normalize)
                    {
                        Regs.Q |= 0x00400000u;   // set quotient-significand integer bit (bit 22)
                        _divfRecip2Normalize = false;
                    }
                    break;
                case 3: // Q,Q*LOG - logical shift left.
                    Regs.Q <<= 1;
                    break;
                case 4: // Q,Q/ARI - arithmetic shift right (sign-preserving).
                    // WIDTH-CORRECT sign fill for a sub-word SHA (byte/half). The Q shift primitive is
                    // a bare 32-bit register op, but the SHA right loop (SHA_NSC_2 @003311:
                    // "ALU,FZRO Q,Q/ARI TYP,DR ...") shifts the operand at the MACRO datatype width, so
                    // the sign it replicates is the DATATYPE MSB (BY bit7 / H bit15), NOT bit31. Q holds
                    // only the width-wide value (a byte READ delivers 0x80, not 0xFFFFFF80), so a plain
                    // (int)Q>>1 fills from bit31 (=0) and gives 0x40 where the manual/functional cores
                    // give 0xC0. Scope is TIGHT: only the ALU,FZRO shift-loop words (aluOp==0) at byte/
                    // half width - every SHA/SHR loop word is ALU,FZRO, while bitfield/BCD/BMOVE rotates
                    // that share this Q op use ALU,XOR/OR/A/A+B and word/DF width, so they keep the
                    // 32-bit path. Word/float SHA (dataType 0/1) is unchanged. [SHA sub-word sign-fill]
                    if (aluOp == 0 && (dataType == 2 || dataType == 3))
                    {
                        int signBit = dataType == 3 ? 7 : 15;
                        uint mask = dataType == 3 ? 0xFFu : 0xFFFFu;
                        uint sign = (Regs.Q >> signBit) & 1u;
                        Regs.Q = ((Regs.Q & mask) >> 1) | (sign << signBit);
                    }
                    else
                    {
                        Regs.Q = (uint)((int)Regs.Q >> 1);
                    }
                    break;
                case 5: // Q,Q/LOG - logical shift right. Word-wide Q31 fill is "**" per
                        // ND-05.020.01 Table 33 (:8373/:8385): "** = F(0) if the result (F) is
                        // shifted to the right onto F-bus, else 0" - i.e. when the SAME word's ALU
                        // op is the right shift ALU,A,/2 (op 9), the bit FALLING OUT of that shift
                        // (A bit 0, latched as the op's carry-out, Alu.cs case 9) enters Q31,
                        // making "D,reg ALU,A,/2 + Q,Q/LOG" one 64-bit right shift of reg:Q.
                        // The DIV_64 epilogue depends on it: SHDQ64/BDIV64/BD640 (@024502/@024445/
                        // @024424/@024430) and the restore @024414 shift SC13:Q (or SC1:Q) right
                        // as a pair; inserting 0 instead dropped the quotient bits crossing the
                        // word boundary, leaving the result's LOW mantissa word right-shifted by
                        // the normalize count (1/3 gave low 0x2AAAAAAB instead of 0x55555555,
                        // 10^6/7 was off by >>2 - rel. error ~1e-7 at the hi/low seam). Word width
                        // only; byte/half Q/LOG fills 0 per Table 33. [DIVD low-word link 2026-08-03]
                        // ALU,A+B,/2 (op 12) is the other right shift onto the F-bus and links the
                        // same way: its B30 user is SQRTD @020442 ("ALU,A+B,/2 Q,Q/LOG A,SC1 B,SC5
                        // D,SC5"), which assembles the double root - the low bit of the high word
                        // must become bit 31 of the low word. [64-bit shift link 2026-09-19]
                    if (aluOp == 9 && dataType != 2 && dataType != 3)
                    {
                        Regs.Q = (Regs.Q >> 1) | ((uint)(Regs.MCry & 1) << 31);
                    }
                    else if (aluOp == 12 && dataType != 2 && dataType != 3)
                    {
                        Regs.Q = (Regs.Q >> 1) | (sumShiftedOutBit << 31);
                    }
                    else
                    {
                        Regs.Q >>= 1;
                    }
                    break;
                case 6: // Q,Q/ROT - rotate right by 1.
                    // WIDTH-CORRECT rotate for a sub-word SHR (byte/half). SHR is a ROTATE - the bit
                    // shifted out must WRAP back in at the DATATYPE width, not at bit31. The SHR right
                    // loop (SHR_NSC_2 @003330: "ALU,FZRO Q,Q/ROT TYP,DR ...") rotates at the macro
                    // width; a 32-bit rotate sends the wrapped bit to bit31 (masked off on write-back),
                    // so 0x01 rotR1 as byte gives 0x00 (logical) where the manual gives 0x80. Same tight
                    // ALU,FZRO + byte/half scope as Q,Q/ARI above. [SHR sub-word rotate wrap]
                    if (aluOp == 0 && (dataType == 2 || dataType == 3))
                    {
                        int w = dataType == 3 ? 8 : 16;
                        uint mask = (1u << w) - 1u;
                        uint v = Regs.Q & mask;
                        Regs.Q = ((v >> 1) | (v << (w - 1))) & mask;
                    }
                    else
                    {
                        Regs.Q = (Regs.Q >> 1) | (Regs.Q << 31);
                    }
                    break;
                case 7: // Q,Q*ROT - rotate left by 1 (the SHIFT_ROT LC-counted loop).
                    // WIDTH-CORRECT rotate-left for a sub-word SHR (byte/half): the MSB wraps to bit0 at
                    // the DATATYPE width (SHR_PSC_2 @003334: "ALU,FZRO Q,Q*ROT TYP,DR ..."). A 32-bit
                    // rotate-left of a byte sends bit7 to bit8 (masked off), so 0x81 rotL1 as byte gives
                    // 0x02 (logical left) where the manual gives 0x03. Same tight scope. [SHR wrap]
                    if (aluOp == 0 && (dataType == 2 || dataType == 3))
                    {
                        int w = dataType == 3 ? 8 : 16;
                        uint mask = (1u << w) - 1u;
                        uint v = Regs.Q & mask;
                        Regs.Q = ((v << 1) | (v >> (w - 1))) & mask;
                    }
                    else
                    {
                        Regs.Q = (Regs.Q << 1) | (Regs.Q >> 31);
                    }
                    break;
                case 2: // Q,Q*DIV - the non-restoring divide-step quotient shift: "Q = Q*2,
                        // Q.bit.0 = DIVR" (ND-05.020.01 Table 33, ND-05.022.1:881). With the
                        // shift-then-subtract recurrence above producing the true partial
                        // remainder, the quotient bit is the textbook non-restoring value:
                        // 1 when the new remainder is non-negative, i.e. DIVR = !M31 where M31
                        // is the divide result's sign (Regs.DivStepSign). The general DIVR
                        // majority gate (M31*MCRY + M31*Q0 + MCRY*Q0, :8379) reduces to this for
                        // a correct step. The bit becomes the NEXT step's Q0, which COND,AQSLZ
                        // reads as Q0-for-ALU to choose subtract vs add. Validated by DivideTests
                        // (quotient matches integer division across 14 signed/unsigned cases).
                    Regs.Q = (Regs.Q << 1) | (uint)(Regs.DivStepSign == 0 ? 1 : 0);
                    break;
            }

            // Counters: B,LC / B,IXC read the pre-adjust value (adjust happens after the
            // operand phase in this model). The decrement is immediate (COND,LCZ / B,LC / divide +
            // shift unchanged); we only remember that THIS word decremented, so A,BMLC in the NEXT word
            // can add it back per the §9.14 "mask samples before the decrement is clocked" rule (see
            // Regs.LcDecrPrevWord). [SQRTF bit-mask timing 2026-07-30]
            if (word.LcDecr != 0)
            {
                // NOTE (DIV_64, 2026-08-03): when a D,LC load is still in flight, this decrement
                // hits the stale counter and the load's later commit OVERWRITES it - the decrement
                // is LOST (§9.14 "end-of-F load wins"). DIV_64 depends on it: the lost first
                // decrement gives the 25-append mantissa loop 1 (LC=0o27 + the in-flight pass)
                // that puts the quotient integer bit at bit 24 for the @024443 BM30 test.
                // A "commit the pending load minus one" (commit-early) variant paired with an
                // EXCYC2 loop-exit append was tried on 2026-08-03: it makes DIV_64's loop 2
                // append its 32nd bit and the DOUBLE divide fully 55-bit exact for
                // non-terminating quotients - but the same extra append DOUBLES the integer
                // divide's quotient (DivWord_SignMatrix expected 6 got 13) because the integer
                // loop (LC=0o37) needs exactly 32 appends where loop 2 (LC=0o36) needs 32 too;
                // no uniform rule reconciles the two with identical word shapes, and getbf
                // crashed. See the DIVD handoff doc "OPEN - low-word last bits" before retrying.
                Regs.Lc = (Regs.Lc - 1) & 0xFFFFFFFF;
                // ...EXCEPT across a JMPREL. The compensation models a ONE-CYCLE delay, and a
                // JMPREL costs the sequencer an extra cycle (7.3.4 - "a sneak exists after
                // NEXT/RETURN/JMPREL"; see the EXUC block), so by the time the target word runs
                // the decrement has landed and adding it back reads one bit too high.
                //
                // MEASURED, and deliberately NOT generalised. Suppressing on JMPREL alone leaves
                // the nd500x corpus byte-identical at 76,153 match / 169 diverge and fixes the
                // W-path GETBF sign: "W1 GETBF I1,$0,$1" of 0x55555555 reaches @003370 BFW_TAB one
                // word after @003367's LCDECR+JMPREL, and A,BMLC there must be 1<<0 to test the
                // one-bit field's only bit. It was 1<<1, so S came out 0 where the manual (nd500x
                // docs/instructions/asm/getbf.md, "S = leftmost bit of extracted field") wants 1.
                // Extending the same suppression to the other two-cycle types, NEXT and RETURN,
                // costs 674 matches (76,153 -> 75,479, diverge 169 -> 843), so whatever the real
                // timing rule is, it is not simply "two-cycle ops absorb the delay". Removing the
                // compensation outright costs 1,741 (ledger item 84). JMPREL only.
                // [W-path GETBF sign, ledger item 82d, 2026-09-26]
                Regs.LcDecrThisWord = (word.CondSeq != 0
                    ? ((word.SeqTrueType == Sequencer.TypeJmpRel) || (word.SeqFalseType == Sequencer.TypeJmpRel))
                    : (word.SeqTrueType == Sequencer.TypeJmpRel)) ? 0 : 1;

                // STRAIGHT-LINE LCDECR-over-a-pending-load compose (INTRF_U / transcendental reduction,
                // 2026-08-04). When a D,LC load is still in the pipeline, the plain "decrement the stale
                // counter then let the load overwrite it" rule (above / the DIV_64 note) DROPS the
                // decrement. That is correct for the DIVIDE loops (DIV64L1 @024411, Q,Q*DIV) - they need
                // the lost first decrement for the extra mantissa pass - but it is WRONG for the
                // straight-line integer-round routine INTRF# @020344 (D,LC := 0427-exp = 23) followed by
                // INTRF_1's LCDECR @020346, whose decrement to 22 must survive: the reduced-argument
                // rounder builds its BM(LC) rounding increment at @020350 from LC. With the decrement
                // dropped LC stays 23, so BMLC = 1<<23 lands in the EXPONENT field (bumps the exponent by
                // 2) instead of 1<<22, and INTRF returns 2.0 where round(0.659)=1.0 - which is exactly
                // why cos(0.5)/exp(1.0) come out with the wrong sign/exponent while sin(0.5) (n=0, never
                // enters INTRF) is correct. The DIVIDE-step words carry Q,Q*DIV (QReg==2); every other
                // word that decrements while a load is pending is a straight-line adjust, so compose the
                // decrement INTO the pending pipeline stages there. Traced tick-by-tick: INTRF_U on
                // 0x40145F31 -> exp 0x100, LC load 23 @020344, LCDECR @020346, BMLC add @020350.
                if (word.QReg != 2 && Regs.LcLoadPipeValid != 0)
                {
                    for (int i = 0; i < Registers.LcLoadLatency; i++)
                    {
                        if ((Regs.LcLoadPipeValid & (1 << i)) != 0)
                        {
                            Regs.LcLoadPipe[i] = (Regs.LcLoadPipe[i] - 1) & 0xFFFFFFFF;
                        }
                    }
                }
            }
            if (word.IxcIncr != 0)
            {
                Regs.Ixc++;
            }

            // Refresh the M31 latch from this word's F-bus adder MSB, so the NEXT word reads it
            // (ND-05.020.01:8381 - "MSB of F latched into a 1-bit register"). DivStepSign is set
            // by the doubling ALU ops that the divide loop uses; other ops leave the last divide
            // value latched, which is harmless because only divide words consume M31.
            Regs.DivM31 = Regs.DivStepSign;

            return result;
        }

        /// <summary>
        /// Computes the address-arithmetic result: AA base + AB operand (index selects
        /// scaled by SCAL), in BYTES (MAILBOX-MICROCODE-PSEUDOCODE.md section 3.10).
        /// </summary>
        /// <remarks>
        /// AA: 0, MARG (sign-extended), DISP, DATA, EA0-EA3. AB: 0, MARG (sign-extended),
        /// B, R, IX1-IX4 (WRF X registers, scaled). When AA or AB selects MARG, the SCAL
        /// and ORCON bits ARE the MARG constant (the fields overlap), so scaling never
        /// applies to a MARG operand. DISP reads the DPA register (loaded via D,DAC,DPA,
        /// section 3.10 note). The X*ORS selects throw until their semantics are pinned.
        /// </remarks>
        /// <summary>
        /// The decimal/string DESCRIPTOR ADDRESS fetch words. Each is
        ///     ALU,A TYP,HW A,DATA B,X1 D,SC&lt;n&gt; ... READ ADACT AA,EAO AB,MARG
        /// and each is followed by an "EA&lt;n&gt;SAVE ADACT AA,DATA AB,0" word that latches the
        /// fetched value as the operand pointer. There are exactly fifteen, contiguous at
        /// @020533-@020602, and they are the entry preamble shared by the decimal and string
        /// instructions (UNPACKR1, BINC1, BCDC1, PACKBCD and their siblings).
        ///
        /// They need two things the general path does not give them: the read resolves its OWN
        /// word's address rather than the previous latch, and it reads a full WORD because the
        /// descriptor's address field is 32 bits (TYP,HW governs the ALU destination). See the
        /// call sites for the measurements and for the alternative the corpus cannot distinguish.
        ///
        /// Enumerated rather than range-tested on purpose: @020610, @020632, @022326 and @022714
        /// share the read shape but are NOT followed by an EA-from-DATA latch, so they are a
        /// different use and must keep the general path.
        /// [decimal descriptor address fetch 2026-09-22; widened from three words to all fifteen]
        /// </summary>
        private static bool IsDescriptorAddressFetch(in Microword word) =>
            word.DataType == 2 && word.AOp == 56 && word.MemOp == 15
            && word.Adact != 0 && word.Aa == 4 && word.Ab == 1;
        private uint ComputeEffectiveAddress(in Microword word)
        {
            uint aa = word.Aa switch
            {
                0 => 0,
                1 => (uint)(int)(sbyte)word.Marg,
                2 => _dpaForEa, // AA,DISP reads the PREVIOUS word's DPA (one-word pipeline delay).
                3 => Regs.Data,
                _ => Regs.Ea[word.Aa - 4],
            };

            uint ab;
            switch (word.Ab)
            {
                case 0:
                    ab = 0;
                    break;
                case 1: // AB,MARG - sign-extended byte constant; never scaled.
                    ab = (uint)(int)(sbyte)word.Marg;
                    break;
                case 2: // AB,B
                    ab = Scale(Regs.B, word.Scal);
                    break;
                case 3: // AB,R
                    ab = Scale(Regs.R, word.Scal);
                    break;
                case 4: // AB,IX1..AB,IX4 - WRF X index registers, scaled. Use the one-word-delayed
                case 5: // snapshot (_xNForEa) so a same-word D,Xn write does not feed its own index
                case 6: // (MB_CALC_ADDR 006032). [MOVE_BYTES reverse source-pointer 2026-07-30]
                case 7:
                    uint xIndex = word.Ab switch
                    {
                        4 => _x1ForEa,
                        5 => _x2ForEa,
                        6 => _x3ForEa,
                        _ => _x4ForEa,
                    };
                    ab = Scale(xIndex, word.Scal);
                    break;
                case 9:  // AB,ADR - "EAO IF RECYCLE NOT NECESSARY" (MICROCODE-FIELDS.md AB 1001).
                         // Same family as AB,EA1DIR below: one of the three B-operands usable while
                         // the DAC is busy with an OCA request (ND-05.022.1:1440). Not scaled, for
                         // the same reason - EA0 is an already-computed effective address.
                    ab = Regs.Ea[0];
                    break;
                case 11: // AB,ADR+4 - "PREVIOUS ADDRESS +4 IF RECYCLE NOT NECESSARY" (AB 1011).
                         // The +4 displacement that reads the SECOND half of an 8-byte string
                         // descriptor ({count @+0, base @+4}); see the SFILL commentary on the
                         // OCA-controlled path in the memory phase, which is where every current
                         // user of this encoding lives.
                         //
                         // [INFERRED] "previous address" is taken as EA0, matching AB,ADR directly
                         // above ("EAO"). On the OCA-controlled path the two are identical - EA0 is
                         // the operand EA just resolved - so no exercised case can tell them apart;
                         // a micro-controlled AB,ADR+4 following a DIFFERENT address would. No such
                         // site is reached today. If one appears, check it against Regs.LatchedEa.
                    ab = Regs.Ea[0] + 4u;
                    break;
                case 10: // AB,EA1DIR - "Use EA1" (ND-05.022.1:1406); the field table renders it
                         // "EA1 IF RECYCLE NOT NECESSARY" (MICROCODE-FIELDS.md AB value 1010).
                         //
                         // The "DIR" is NOT "direct operand" - it names the DIRECT BYPASS PATH to
                         // the DAC. ND-05.022.1:1440: when the DAC is busy with an OCA-controlled
                         // memory request and the microprogram wants a new request in the very next
                         // microinstruction, only a limited set of activate commands may be used -
                         // "Only AB,ADR, AB,ADR+4 and the AB,EA1DIR may be used and will cause the
                         // address to be presented by the DAC in the next cycle". So the value is
                         // just the EA1SAVE latch; the mnemonic only records which path carries it.
                         //
                         // NOT scaled, matching the AA side above (`Regs.Ea[word.Aa - 4]`), and for
                         // the same reason: EA1 is an already-computed effective address, so putting
                         // it through the SCAL index scaling a second time would be wrong.
                         //
                         // Reached from LOOPIB: 0o570 LOOPIB latches the counter's address with
                         // EA1SAVE, and 0o572 reads it back through this path to write the
                         // decremented counter home. [LOOP bring-up 2026-07-25]
                    ab = Regs.Ea[1];
                    break;
                default:
                    string mnemonic = MicroMnemonics.TryLookup("AB", word.Ab, out string m)
                        ? m
                        : $"AB={word.Ab}";
                    throw new InvalidOperationException(
                        $"Address B operand {mnemonic} not implemented yet");
            }

            return aa + ab;
        }

        /// <summary>
        /// Applies the SCAL index scaling (IX*1/2/4/8/16, IX/8).
        /// </summary>
        private static uint Scale(uint value, int scal)
        {
            return scal switch
            {
                0 => value,
                1 => value << 1,
                2 => value << 2,
                3 => value << 3,
                // SCAL=4 is p = 1/8 (the BIT-operand scale) and it is an ARITHMETIC shift: the
                // index register is SIGNED and a negative index must stay negative.
                //
                // ND-05.020.01 ch.9 §9.11 "Scaling of X-register", verbatim: "When p = 1/8, the
                // three MSBs shall be loaded with bit 31 of the selected X-register. This is done
                // by connecting XSEN31 of the chip in position 1 with XSEXN(0-2) of the same
                // chip." Sign extension is wired into the hardware. (§9.12's scaling-error check
                // applies only to p > 1, so a 1/8 scale never traps on a large result - nothing
                // downstream would have caught this.)
                //
                // As a LOGICAL shift, -8 (0xFFFFFFF8) scaled by 1/8 gave 0x1FFFFFFF instead of
                // -1. Since segment = address >> 27, that moved the reference FOUR SEGMENTS out
                // of the program's own data - it reads as a protection violation on a segment
                // that is mapped perfectly well, because the address was manufactured here.
                //
                // THE MICROCODE CANNOT SETTLE THIS, on either machine: the divide-by-8 is done in
                // hardware (a PAL feeding the WRF gate array) selected by the SCAL field, so no
                // microword performs the shift - §9.6 says "Address calculations with scaling 1/8
                // (bit) are not performed by the IDAC". The 14 SCAL=4 ADACT words in
                // MICRO-5800-B30 only NAME the scaling. This is one of the few places the manual
                // is the only available authority.
                //
                // The identical bug was live in the functional ND-500 (CpuND500.Fetch.cs BIT
                // post-index path) and is fixed there in b26a1be3e; found by nd500uc-47 running
                // the real CONVERT-DOM-A03, where `bi test $0x800A0C0+` at P=0x080069ED faulted
                // on 0x2800A0BF - operand in segment 1, reference landed in segment 5.
                4 => (uint)((int)value >> 3),
                5 => value << 4,
                _ => throw new InvalidOperationException($"SCAL value {scal} undefined"),
            };
        }

        /// <summary>
        /// Resolves the word's effective data type: DATATYPE 7 (TYP,DR / TYP,OR) with
        /// OR_ENABLE takes the current macro instruction's type (IMAP OPTYP).
        /// </summary>
        private int EffectiveDataType(in Microword word)
        {
            // TYP,DR (7) doubles as "type from the OR-logic" whenever a macro instruction
            // is in flight (OR,N-deferred words carry it without their own OR_ENABLE).
            return word.DataType == 7 && Regs.InstrDt >= 0
                ? Regs.InstrDt
                : word.DataType;
        }

        /// <summary>
        /// Sign-extends a raw 32-bit value from the given sign-bit position to a signed 64-bit
        /// value, so sub-word arithmetic can be evaluated at full precision without losing the
        /// operand's real sign.
        /// </summary>
        /// <param name="raw">The raw register/bus bits.</param>
        /// <param name="signBit">Sign-bit position: 7 = byte, 15 = halfword, 31 = word.</param>
        /// <returns>The sign-extended signed value.</returns>
        private static long SignExtendFromBit(uint raw, int signBit)
        {
            switch (signBit)
            {
                case 7: return (sbyte)raw;
                case 15: return (short)raw;
                default: return (int)raw;
            }
        }

        /// <summary>
        /// The bit position (0-7, big-endian: 0 = the MSB of the byte) selected by the LAST
        /// post-indexed TYP,BI operand decode, or 0 for every other operand form. Consumed by the
        /// OCA ADACT latch (<c>Regs.Pababm</c>), which the Bit Mask Generator turns into
        /// <c>A,PXBM</c>. [post-indexed bit operands 2026-09-08]
        /// </summary>
        private int _ocaBitPos;

        /// <summary>
        /// Effective address of a POST-INDEXED operand, <c>ea = base + p * (Rn)</c>, with the one
        /// case the element-size table cannot express: for TYP,BI the index is a BIT offset, so the
        /// byte address is <c>base + idx/8</c> and the bit inside that byte is <c>idx mod 8</c>,
        /// counted from the left (ND-500 Reference Manual p.133-134; the manual's §9.13 PABABM rule
        /// <c>7 - (Xindex &amp; 7)</c>, and the functional CpuND500's BitPosition, Fetch.cs:314).
        /// The bit position is parked in <see cref="_ocaBitPos"/> for the ADACT latch.
        /// <para>
        /// First real use: the swapper's fn-30B worker, <c>1000006324 bi test $1000224770+</c>
        /// (W4 = a bit index from <c>getbf</c>), which used to hit the "honest halt" in
        /// <see cref="PostIndexScale"/> and stopped the microword CPU for the rest of the run
        /// (ND5000UC run655, 2026-09-08). Pinned by BitTestIndexedAbsoluteTests.
        /// </para>
        /// </summary>
        private uint PostIndexedEa(uint baseAddress, uint index, int scaleType)
        {
            if (scaleType == 4)
            {
                _ocaBitPos = (int)((~index) & 7u);
                return baseAddress + (uint)((int)index >> 3);
            }
            _ocaBitPos = 0;
            return baseAddress + (uint)(PostIndexScale(scaleType) * (int)index);
        }

        /// <summary>
        /// Maps a data type to the ELEMENT SIZE in bytes - the scale factor `p` applied to an index
        /// register in post-indexed addressing (<c>ea = a + p * (Rn)</c>).
        /// </summary>
        /// <remarks>
        /// This is deliberately NOT <see cref="AccessWidth"/>. AccessWidth is the width of ONE memory
        /// transaction, which for TYP,DF is 4 because the 32-bit interface moves a double as two
        /// 4-byte halves. The post-index SCALE for a double is 8 - the size of the element being
        /// indexed. Using AccessWidth here would silently halve every double-indexed address.
        /// Values mirror the functional CpuND500 oracle (CpuND500.Fetch.cs:320-328). TYP,BI is a
        /// BIT offset, not an element count - <see cref="PostIndexedEa"/> handles it before this
        /// table is consulted, so the throw below is a guard against a new caller, not a live path.
        /// </remarks>
        /// <param name="dataType">The operand data type (TYP,* code).</param>
        /// <returns>The element size in bytes.</returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown for TYP,BI when called directly (see remarks).
        /// </exception>
        private static int PostIndexScale(int dataType)
        {
            return dataType switch
            {
                0 => 4, // TYP,W  - word
                1 => 4, // TYP,F  - single float, same size as a word
                2 => 2, // TYP,HW - halfword
                3 => 1, // TYP,BY - byte
                5 => 8, // TYP,DF - double float; ELEMENT size 8 (cf. AccessWidth's per-access 4)
                4 => throw new InvalidOperationException(
                    "Post-indexed TYP,BI: the index is a BIT offset (byte = base + idx/8, bit = " +
                    "7 - idx%8, counted from the left - ND-500 Reference Manual p.133-134). No " +
                    "bit-position model exists in this CPU yet, so this is an honest halt rather " +
                    "than a wrong address."),
                _ => throw new InvalidOperationException(
                    $"Post-index scale for data type {dataType} not implemented yet"),
            };
        }

        /// <summary>
        /// Maps a data type to the memory access width in bytes.
        /// </summary>
        /// <summary>
        /// A TYP,BI memory WRITE is a read-modify-write of the containing byte: only the bit the
        /// Bit Mask Generator selects (<c>1 &lt;&lt; PABABM</c>, the same mask <c>A,PXBM</c> hands
        /// the ALU on the read side) changes. Writing the byte whole with the bit VALUE - what the
        /// operand-directed write did until 2026-09-08 - turned every bit store into "byte := 0x01":
        /// the swapper's `bi set1 $1000436606+` (fn-30B worker tail, W4 = segment number) marked
        /// the wrong bit of its "segment in use" table, the fn-0 pass read the right bit as 0 and
        /// raised "Fatal error from Swapper, ERROR CODE 120B" (ND5000UC run657). Pinned by
        /// BitStoreLoadIndexedAbsoluteTests (bit N set -> byte pattern 0x80 &gt;&gt; (N mod 8),
        /// neighbours untouched, and the load reads it back).
        /// </summary>
        /// <param name="physical">Physical address of the byte that holds the bit.</param>
        /// <param name="value">The F-bus value; only its bit 0 is the bit to store.</param>
        private void WriteBitOperand(uint physical, uint value)
        {
            IMicroMemory memory = RequireMemory();
            uint mask = 1u << (int)(Regs.Pababm & 7u);
            uint b = memory.Read(physical, 1) & 0xFFu;
            b = (value & 1u) != 0 ? (b | mask) : (b & ~mask);
            memory.Write(physical, 1, b & 0xFFu);
        }

        private static int AccessWidth(int dataType)
        {
            return dataType switch
            {
                0 => 4, // TYP,W
                1 => 4, // TYP,F (single float, 32-bit)
                2 => 2, // TYP,HW
                3 => 1, // TYP,BY
                4 => 1, // TYP,BI - bit operand, accessed as its containing byte [D]
                5 => 4, // TYP,DF (double float, 64-bit): the 32-bit memory interface accesses a
                        // double as TWO 4-byte halves across two microwords (the ADDD/RES2D and
                        // COMP two-word pattern - TYP,DR high half then TYP,F low half), so the
                        // PER-WORD access width is 4, not 8. [double-lane bring-up 2026-07-21]
                _ => throw new InvalidOperationException(
                    $"Data type {dataType} memory access not implemented yet"),
            };
        }

        /// <summary>
        /// Decodes the operand specifier at the current OCA index if it has not been decoded
        /// yet, and latches its KIND in <see cref="Registers.LastOperandKind"/>.
        /// </summary>
        /// <param name="operandDataType">
        /// Data type to decode the operand with, or -1 to use the instruction's own type.
        /// See <see cref="DecodeOcaOperand"/> for why the two differ.
        /// </param>
        /// <remarks>
        /// <para>
        /// <see cref="Registers.OcaKind"/> is CLEARED when the operand stream advances past an
        /// operand (the G,OPS path), so it only describes the operand currently in the DAC.
        /// The operand-kind CONDITIONS (COND,DATOP / COND,CONOP) are evaluated one word LATER
        /// than the ADACT that decoded the operand they ask about - the documented one-word
        /// condition delay - by which time OcaKind has already been cleared.
        /// <c>LastOperandKind</c> is the sticky copy those conditions read.
        /// </para>
        /// <para>
        /// Proof this is required: BMOVEW's dispatch pair 0o1221/0o1222 both carry
        /// TESTOBJ=34 (COND,DATOP) with CSAVE=1 and no memory op of their own; their saved
        /// results are read back by 0o1223 (COND,SAVC2) and 0o6161 (COND,SAVC1). Reading the
        /// cleared OcaKind made both saves false, so a legal <c>w bmove $mem,$mem,$3</c> fell
        /// through to 0o3136 ILL_OP_SPEC and hung the microcode at 0o103 DUMMY.
        /// [swapper bmove hang 2026-07-26]
        /// </para>
        /// </remarks>
        private void EnsureOcaDecoded(int operandDataType = -1)
        {
            if (Regs.OcaKind != 0)
            {
                return;
            }
            _ocaBitPos = 0;   // only a post-indexed TYP,BI decode (PostIndexedEa) sets it
            DecodeOcaOperand(operandDataType);
            Regs.LastOperandKind = Regs.OcaKind;
            RaiseConstantMismatchIfNeeded(operandDataType >= 0 ? operandDataType : Regs.InstrDt);
        }

        /// <summary>
        /// The IDU rule behind the constant mismatch branch (ECMB + TPCMB, ND-05.020.01 sections
        /// 7.3.2, 8.8 and 8.8.1): returns the 4-bit mismatch type for the constant operand just
        /// decoded, or -1 when the constant needs no conversion by microcode.
        /// </summary>
        /// <remarks>
        /// DERIVED, NOT READ. No document gives the TPCMB code per (instruction type, constant
        /// form) pair; the codes are fixed by what the three real routines do (CMIS00 = CTF in an
        /// F instruction, CMIS01 = CTF plus a zeroed low half for a D instruction, CMIS02 = the 32
        /// bits as the high half of a double) and by Table 13 of ND-05.009.4:
        /// <code>
        ///            :S :B :H   :W :F   :D
        /// F          CF            NC    IOS
        /// D          CDF           32LZ  NC
        /// </code>
        /// The IOS cells and the integer rows (SX and NC cells are done by the IDU itself) raise no
        /// microcode branch here; CMIS03-CMIS17 (-> ILL_OP_SPEC) are not modelled.
        /// </remarks>
        private static int ConstantMismatchType(int instrDataType, int constForm)
        {
            if (instrDataType == 1)                      // F instruction
            {
                return constForm >= 1 && constForm <= 3 ? CsAddr.CmisIntToSingle : -1;
            }
            if (instrDataType == 5)                      // D instruction
            {
                if (constForm >= 1 && constForm <= 3)
                {
                    return CsAddr.CmisIntToDouble;
                }
                return constForm == 4 ? CsAddr.CmisWordToDouble : -1;
            }
            return -1;
        }

        /// <summary>
        /// Runs the IDU's mismatch test on the operand just decoded and, on a mismatch, latches the
        /// branch request (<see cref="_ecmbType"/>) that <see cref="Tick"/> turns into the hardware
        /// branch. The DAC presents a constant as EAO = DPA with no base added (the same reading as
        /// the EA1SAVE constant case in Tick), and that is the A,DAC,EAO operand the CMIS routines
        /// read.
        /// </summary>
        private void RaiseConstantMismatchIfNeeded(int operandType)
        {
            if (Regs.OcaKind != 2)
            {
                return;
            }
            int type = ConstantMismatchType(operandType, Regs.OcaConstForm);
            if (type < 0)
            {
                return;
            }
            Regs.Dpa = Regs.OcaConst;
            Regs.Ea[0] = Regs.OcaConst;
            _ecmbType = type;
        }

        /// <summary>
        /// The pending constant mismatch type (TPCMB) raised by the IDU, or -1. Consumed by
        /// <see cref="TakeConstantMismatchBranch"/>.
        /// </summary>
        private int _ecmbType = -1;

        /// <summary>
        /// The hardware branch itself (ND-05.020.01 8.8.1, figure 43): the MIC forces the CSA to the
        /// vector 60B + TPCMB and saves the return address on the microprogram stack. The routine at
        /// the vector ends in T,RETURN and resumes at <paramref name="returnAddress"/>. Takes one
        /// cycle (the MIC wait cycle in which the pipeline is refilled).
        /// </summary>
        /// <param name="returnAddress">The microaddress the routine returns to.</param>
        private void TakeConstantMismatchBranch(int returnAddress)
        {
            State.Stack4 = State.Stack3;
            State.Stack3 = State.Stack2;
            State.Stack2 = State.Stack1;
            State.Stack1 = (ushort)returnAddress;
            State.Mpc = (ushort)(CsAddr.CmisBase + _ecmbType);
            _ecmbType = -1;
            // Bookkeeping of the lane's own convert heuristic, not machine state: the CTF inside
            // CMIS00/CMIS01 sets _convertDestFromDeliveryType, which tells ConvertAwareDestBank that
            // a W FCONV style convert instruction is in flight. The hardware has no such flag (the
            // destination class comes from the IMAP). The routine is not a convert instruction, so
            // the flag is put back when the routine returns.
            _cmisReturn = returnAddress;
            _cmisSavedConvertDest = _convertDestFromDeliveryType;
        }

        private int _cmisReturn = -1;
        private bool _cmisSavedConvertDest;

        /// <summary>
        /// The IDU decodes the operand specifier BEFORE the microword that uses its value runs; the
        /// constant mismatch branch therefore happens before that word, and the word runs after the
        /// routine has converted the constant. This flat model decodes lazily inside the word, so it
        /// does the IDU's decode here, at the start of the word, but only for the one case that can
        /// branch: an F or D instruction whose next operand is a constant of a form that Table 13
        /// converts. Returns true when it took the branch (the word has NOT run; it runs again when
        /// the routine returns to it).
        /// </summary>
        private bool TryConstantMismatchBeforeWord()
        {
            if ((Regs.InstrDt != 1 && Regs.InstrDt != 5) || Regs.OcaKind != 0
                || _pendingTrap || _monitorCallNativeExitPending
                || ((Regs.DirectMask >> Regs.OcaIndex) & 1) != 0)
            {
                return false;
            }
            ref readonly Microword w = ref Cache.Words[State.Mpc];
            bool decodes =
                (w.Adact != 0 && w.AdArti == 0 && (w.MemOp != 0 || w.EaSave != 0))   // OCA-controlled ADACT
                || w.Get == 10 || w.Get == 13                                          // G,OPS / G,OPSTRD
                || ((w.OrEnable != 0 || _orconAArmedNext >= 0) && w.AOp == 63          // ORA,OP
                    && (_orconAArmedNext >= 0 ? _orconAArmedNext : (w.Orcon >> 2) & 3) == 1);
            // The OPERAND type is the type the decoding word accesses the operand with: the IDU takes it
            // from the O-MAP, which this model does not have, and a microword that reads an F or D
            // operand says so in its TYP field (TYP,DR = the instruction type). A word without an F or
            // D type (the string and address families, AXI exponents) names an operand that is not a
            // float, for which Table 13 gives SX or NC and no microcode.
            int opType = EffectiveDataType(in w);
            if (!decodes || (opType != 1 && opType != 5))
            {
                return false;
            }
            // Look at the specifier byte without consuming it: only a constant byte of a form that
            // Table 13 converts for this instruction type is decoded early.
            uint b0 = ReadProgram(RequireMemory(), Regs.P, 1);
            if (_pendingTrap)
            {
                return false;
            }
            int form = b0 < 0x40 ? 1 : b0 == 0xCD ? 2 : b0 == 0xCE ? 3 : b0 == 0xCF ? 4 : 0;
            if (ConstantMismatchType(opType, form) < 0)
            {
                return false;
            }
            EnsureOcaDecoded(EffectiveDataType(in w));
            if (_ecmbType < 0)
            {
                return false;
            }
            TakeConstantMismatchBranch(State.Mpc);
            Regs.GoopsFlag = 0;   // the branch cycle is not an instruction fetch
            return true;
        }

        /// <summary>
        /// Decodes the next operand specifier from the instruction stream into the OCA
        /// state. Callers go through <see cref="EnsureOcaDecoded"/>, which adds the
        /// already-decoded guard and the <see cref="Registers.LastOperandKind"/> latch.
        /// </summary>
        /// <remarks>
        /// Byte classes per ND500-adressing-modes.md (docs\TICK-MODEL.md P5 section).
        /// Slice 1 implements constant :S/:B/:H/:W, local/record :S and :B/:H/:W,
        /// absolute :W and register operands; the indexed/indirect/descriptor modes throw.
        /// </remarks>
        /// <param name="operandDataType">
        /// The data type of the OPERAND being decoded, used as the post-index scale for the
        /// 0xE0-0xE3 modes. Pass <c>EffectiveDataType(in word)</c> - the microword's own type -
        /// where the microword is in scope. Pass -1 (the default) to fall back to the INSTRUCTION
        /// type <c>Regs.InstrDt</c>.
        ///
        /// These differ, and the difference is load-bearing: `h riom` is a halfword-TRANSFER
        /// instruction (InstrDt = 2) whose COUNT operand is a 32-bit word. Scaling that operand's
        /// index by the instruction type gave ea = 0x2403C + 2*5 = 0x08024046 - a MID-WORD,
        /// unaligned address into a table of 4-byte entries - and the resulting 32-bit read
        /// returned 0x000F0000 (count 15 sitting in the high halfword) instead of an entry. The
        /// operand type gives 0x2403C + 4*5 = 0x08024050, correctly aligned.
        /// [post-index scale source corrected 2026-07-25]
        /// </param>
        private void DecodeOcaOperand(int operandDataType = -1)
        {
            IMicroMemory memory = RequireMemory();

            // Direct/inline operand: the operand at the current index carries NO address-code
            // specifier byte - it is a bare literal embedded in the instruction stream (INIT/
            // ENT bottom-of-stack address, branch/GO displacement, LOOP count). Read its
            // DirectSizes[OcaIndex] big-endian bytes straight from P. The value feeds BOTH
            // constant consumers (OcaConst / ORA,OP) and address-arithmetic consumers (DPA /
            // AA,DISP - e.g. INIT computes B from it). DirectMask is 0 for the overwhelming
            // majority of instructions, so this is a single cheap shift+mask test on the hot
            // path. [swapper operand-length desync fix 2026-07-22]
            if (((Regs.DirectMask >> Regs.OcaIndex) & 1) != 0)
            {
                int directSize = (int)((Regs.DirectSizes >> (8 * Regs.OcaIndex)) & 0xFF);
                uint literal = ReadProgram(memory, Regs.P, directSize);
                Regs.P += (uint)directSize;
                Regs.OcaConst = literal;
                Regs.OcaConstLo = 0;
                Regs.Dpa = literal;
                Regs.OcaConstForm = 0;   // a bare direct operand has no constant form, so no mismatch
                Regs.OcaKind = 2; // immediate literal: no memory access, no register
                return;
            }

            uint b0 = ReadProgram(memory, Regs.P, 1);
            Regs.P += 1;
            Regs.OcaConstForm = 0;   // set below by the constant specifiers only

            if (b0 < 0x40)
            {
                // constant :S - a 6-bit SIGNED immediate value (bit 5 = sign; 0x00-0x1F = 0..31,
                // 0x20-0x3F = -32..-1), sign-extended to 32 bits. AUTHORITATIVE: ND-500 Reference
                // Manual Table 13 specifies SX (sign-extend) for :S constants with ALL data types
                // (cited in the functional CpuND500 InstructionHelpers.SignExtendConstant); nd500x
                // does the same via nd500_sign_extend_6bit. The functional Fetch.cs "unsigned per
                // SINTRAN" comment is misleading - it stores the raw 6 bits but sign-extends at READ.
                // Was zero-extended here, so e.g. "W AND $-2" (spec 0x3E) ANDed 0x0000003E instead of
                // 0xFFFFFFFE. The 0x40-0xBF forms are local/record :S address DISPLACEMENTS (d*4), a
                // separate UNSIGNED encoding - not affected. [Ronny-adjudicated via Table 13 2026-07-24]
                Regs.OcaKind = 2;
                Regs.OcaConst = (uint)((int)(b0 << 26) >> 26);  // sign-extend the low 6 bits
                Regs.OcaConstLo = 0;
                Regs.OcaConstForm = 1;
                return;
            }
            if (b0 < 0x80)
            {
                Regs.OcaKind = 3; // local :S - ea = B + d*4
                Regs.OcaEa = Regs.B + ((b0 & 0x3F) << 2);
                return;
            }
            if (b0 < 0xC0)
            {
                Regs.OcaKind = 3; // record :S - ea = R + d*4
                Regs.OcaEa = Regs.R + ((b0 & 0x3F) << 2);
                return;
            }

            // Pre-indexed 0xF4-0xFF: ea = I[n] + unsigned displacement. The ND-500 index
            // registers I1-I4 ARE the microword X1-X4 (WRF slots 0-3; Registers.cs "index
            // registers X1-X4 ... glossed DESC(X)(I1)"). Byte 0xF4-0xFF: bits 1-0 select
            // I1-I4, bits 3-2 the displacement width (1=byte, 2=halfword, 3=word). No index
            // scaling - mirrors the functional CpuND500 decoder (baseReg + displacement).
            // First hit: swapper 0o142 "w2 := r2.(0)" = 0x0D 0xF5 0x00 (I2 + 0). [2026-07-22]
            if (b0 >= 0xF4)
            {
                int idx = (int)(b0 & 0x03);               // 0..3 -> I1..I4 = WRF X1..X4
                int lengthCode = (int)((b0 >> 2) & 0x03); // 1=byte, 2=halfword, 3=word
                Regs.OcaEa = Regs.Wrf[idx] + ReadDataPart(memory, lengthCode);
                Regs.OcaKind = 3;                     // memory operand
                return;
            }

            switch (b0)
            {
                case 0xC1: // local :B
                case 0xC2: // local :H
                case 0xC3: // local :W
                    Regs.OcaKind = 3;
                    Regs.OcaEa = Regs.B + ReadDataPart(memory, (int)b0 - 0xC0);
                    return;
                case 0xC4: // absolute :W
                    Regs.OcaKind = 3;
                    Regs.OcaEa = ReadDataPart(memory, 3);
                    return;
                case 0xC5: // local indirect :B - pointer at B + disp, EA = the 32-bit word there
                case 0xC6: // local indirect :H
                case 0xC7: // local indirect :W
                    // LOCAL_IND (functional CpuND500 ClassifyExtendedMode 0xC5-0xC7,
                    // CpuND500.Fetch.cs:635): base = B + UNSIGNED displacement (size :B/:H/:W from
                    // the low bits), then ONE level of indirection - the operand's effective
                    // address is the big-endian 32-bit word stored at (B+disp) (Fetch.cs:293
                    // ReadUInt32BE). No post-indexing for this mode. [swapper 0xC5 unblock 2026-07-23]
                    Regs.OcaKind = 3;
                    // The pointer lives on the process's own stack frame (B-relative), a virtual DATA
                    // address - translate through the DATA capability when program-MMS is running.
                    // [data-path coverage 2026-08-18]
                    Regs.OcaEa = memory.Read(
                        TranslateData(Regs.B + ReadDataPart(memory, (int)b0 - 0xC4), isWrite: false), 4);
                    return;
                case 0xC9: // record :B
                case 0xCA: // record :H
                case 0xCB: // record :W
                    Regs.OcaKind = 3;
                    Regs.OcaEa = Regs.R + ReadDataPart(memory, (int)b0 - 0xC8);
                    return;
                case 0xCC: // constant :D - an 8-byte double-float constant (ND-05.009.4 line 3624: OCCH)
                    // The data part is two big-endian words, high first. The high word goes where
                    // every 32-bit constant consumer already looks (OcaConst); the low word rides in
                    // OcaConstLo for the D-type arithmetic feed. First hit (B31, 2026-09-27):
                    // CPU-STAT 0x0800411B `5F CC 40 40 00 00 00 00 00 00` = `d4 + $2.0` - the default
                    // arm below threw for it, the station stopped the CPU, and every domain with a
                    // double constant hung at its first one on the microword lanes.
                    Regs.OcaKind = 2;
                    Regs.OcaConst = ReadDataPart(memory, 3);
                    Regs.OcaConstLo = ReadDataPart(memory, 3);
                    Regs.OcaConstForm = 5;
                    return;
                case 0xCD: // constant :B
                case 0xCE: // constant :H
                case 0xCF: // constant :W / :F (one address code, ND-05.009.4 8.12)
                    Regs.OcaKind = 2;
                    Regs.OcaConst = SignExtendConstant(ReadDataPart(memory, (int)b0 - 0xCC), (int)b0 - 0xCC, Regs.InstrDt);
                    Regs.OcaConstLo = 0;
                    Regs.OcaConstForm = b0 == 0xCF ? 4 : (int)b0 - 0xCB;   // 0xCD :B -> 2, 0xCE :H -> 3
                    return;
                case 0xD0: // register R1-R4
                case 0xD1:
                case 0xD2:
                case 0xD3:
                    Regs.OcaKind = 1;
                    Regs.OcaReg = (int)b0 - 0xD0;
                    return;

                // LOCAL POST-INDEXED, 0xD4-0xDF: `B.<displ>(Rn)`, ea = (B + d) + p * (Rn).
                // The non-indirect sibling of LOCAL IND P.I. (0xE4-0xEF): a local base (B + d, NO
                // dereference) with element-size post-index scaling. Authority = the functional
                // CpuND500 oracle (CpuND500.Fetch.cs:264-269 LOCAL_PI computes address = B +
                // displacement, then the post-index scale at :334 adds p*(Rn), with NO indirect read
                // because LOCAL_PI is not an _IND mode). Displacement SIZE is the group of four, the
                // index register is the low two bits (I1-I4 = microword X1-X4 = Wrf[0-3]):
                //     0xD4+y  1-byte displacement   (len code 1)
                //     0xD8+y  2-byte displacement   (len code 2)
                //     0xDC+y  4-byte displacement   (len code 3)
                // so the ReadDataPart length code is ((b0 - 0xD4) >> 2) + 1. First hit: 0xDC at
                // P=0x08004667 in the real dom cpu-stat's startup (NLL-P2). Scale from the OPERAND's
                // data type where the caller knows it, else the instruction type - same rule the other
                // post-index modes use. [local post-index 2026-08-10]
                case 0xD4:
                case 0xD5:
                case 0xD6:
                case 0xD7:
                case 0xD8:
                case 0xD9:
                case 0xDA:
                case 0xDB:
                case 0xDC:
                case 0xDD:
                case 0xDE:
                case 0xDF:
                {
                    int lenCode = (int)((b0 - 0xD4) >> 2) + 1;        // 1, 2 or 3 (=four bytes)
                    uint localBase = Regs.B + ReadDataPart(memory, lenCode);
                    uint index = Regs.Wrf[(int)(b0 & 0x03)];         // I1-I4
                    int scaleType = operandDataType >= 0 ? operandDataType : Regs.InstrDt;
                    Regs.OcaKind = 3;
                    Regs.OcaEa = PostIndexedEa(localBase, index, scaleType);
                    return;
                }

                // Absolute POST-indexed, 0xE0-0xE3 (octal 340B + y): `<label>(Rn)`,
                //     ea = a + p * (Rn)
                // where `a` is a 4-byte absolute address in the instruction stream, Rn is I1-I4
                // selected by the low 2 bits, and p is the ELEMENT SIZE of the operand's data type
                // (ND500-adressing-modes.md:484-516: "If R2 = 200B, data type = W (p = 4):
                // ea = 2000B + 4 x 200B"). Mirrors the functional CpuND500 oracle,
                // AddressingMode.ABSOLUTE_PI (CpuND500.Fetch.cs:690-698 + post-index scaling at
                // :298-331), which is the authority here.
                //
                // First hit: swapper 0o101213 `w2 := $1000507270+` = 0x0D 0xE0 08 02 8E B8 - the
                // disassembler's trailing `+` is exactly this post-index marker. Reached right after
                // the MON 377B self-announce is serviced. [MON restart bring-up 2026-07-25]
                //
                // The index register mapping is the one the pre-indexed path above uses: ND-500
                // I1-I4 ARE the microword X1-X4 = Wrf[0-3], so (b0 & 3) == 0 selects I1.
                case 0xE0:
                case 0xE1:
                case 0xE2:
                case 0xE3:
                {
                    uint absolute = ReadDataPart(memory, 3);      // 4-byte absolute address
                    uint index = Regs.Wrf[(int)(b0 & 0x03)];      // I1-I4
                                                                  // Scale from the OPERAND's data type where the caller knows it, falling back
                                                                  // to the instruction type. See the operandDataType parameter doc above for
                                                                  // why the two must not be conflated (the `h riom` count operand).
                    int scaleType = operandDataType >= 0 ? operandDataType : Regs.InstrDt;
                    Regs.OcaKind = 3;
                    Regs.OcaEa = PostIndexedEa(absolute, index, scaleType);
                    return;
                }
                // LOCAL INDIRECT POST-INDEXED, 0xE4-0xEF: `IND(B.<displ>)(Rn)`,
                //     ea = ((B) + d) + p * (Rn)
                // This is the array-through-a-pointer mode - ND500-adressing-modes.md gives its
                // purpose as "Access array elements through a pointer with index scaling. Used for
                // subroutine array arguments", which is exactly what the swapper is doing.
                //
                // It composes the two mechanisms already implemented separately above:
                //   - the ONE level of indirection of LOCAL IND (0xC5-0xC7): read the 32-bit pointer
                //     stored at B + d, big-endian, and
                //   - the element-size post-index scaling of ABSOLUTE P.I. (0xE0-0xE3).
                // Order matters: the index is added AFTER the dereference, to the pointed-to address,
                // NOT to the pointer's location.
                //
                // Encoding (ND500-adressing-modes.md, "LOCAL IND P.I." rows + the Binary Encoding
                // table). The displacement SIZE is the group of four, the index register is the low
                // two bits:
                //     344B + y = 0xE4 + y   1-byte displacement
                //     350B + y = 0xE8 + y   2-byte displacement
                //     354B + y = 0xEC + y   4-byte displacement
                // so the data-part length code is ((b0 - 0xE4) >> 2) + 1, giving 1, 2 and 3 for the
                // three groups - matching ReadDataPart's convention where 3 means four bytes.
                //
                // Worked example from the manual, which this reproduces exactly:
                //     H4 := IND(B.60B)(R4)   ; 013B 347B 060B
                //     B = 600B, memory[660B] = 2000B, R4 = 150B, type H (p = 2)
                //     ea = (600B + 60B) -> 2000B, then 2000B + 2 x 150B = 2320B
                //
                // First hit: 0xE5 (y=1 -> I2) at P=0x08000746, after ST,ACCA let the swapper run on.
                // The other eleven encodings are implemented together because the manual specifies
                // them identically and the formula is shared - the same way LOCAL IND (0xC5-0xC7)
                // above covers all three of its sizes at once - but note that only 0xE5 is exercised
                // by the swapper so far; the rest are covered by the differential sweep.
                case 0xE4:
                case 0xE5:
                case 0xE6:
                case 0xE7:   // 1-byte displacement
                case 0xE8:
                case 0xE9:
                case 0xEA:
                case 0xEB:   // 2-byte displacement
                case 0xEC:
                case 0xED:
                case 0xEE:
                case 0xEF:   // 4-byte displacement
                {
                    int lengthCode = (((int)b0 - 0xE4) >> 2) + 1;
                    // Pointer on the process's own stack frame (B-relative), a virtual DATA address -
                    // translate through the DATA capability when program-MMS is running.
                    // [data-path coverage 2026-08-18]
                    uint pointer = memory.Read(
                        TranslateData(Regs.B + ReadDataPart(memory, lengthCode), isWrite: false), 4);
                    uint index = Regs.Wrf[(int)(b0 & 0x03)];      // I1-I4
                                                                  // Scale from the OPERAND's data type where the caller knows it, falling back
                                                                  // to the instruction type - same rule as the absolute post-indexed case above,
                                                                  // and for the same reason (see the operandDataType parameter doc).
                    int scaleType = operandDataType >= 0 ? operandDataType : Regs.InstrDt;
                    Regs.OcaKind = 3;
                    Regs.OcaEa = PostIndexedEa(pointer, index, scaleType);
                    return;
                }
                default:
                    throw new InvalidOperationException(
                        $"Operand specifier 0x{b0:X2} at P={Regs.P - 1:X8} not implemented yet (P5 slice)");
            }
        }

        /// <summary>
        /// Reads a 1/2/4-byte specifier data part (length code 1/2/3) and advances P.
        /// </summary>
        /// <summary>
        /// A :B / :H / :W constant operand is SIGN-EXTENDED to the instruction's data type when it
        /// is shorter than that type (ND-500 Reference Manual Table 13 "Treatment of constants as
        /// operands": W/F ops - :S, :B, :H are SX, :W NC; H ops - :S, :B SX, :H NC; BY ops - :B NC;
        /// D ops - 32LZ, kept raw here). The functional CpuND500 applies the same table
        /// (InstructionHelpers.SignExtendConstant). Rung 17 of the ND5000UC swapper ladder
        /// (2026-09-09, run700): CPU-STAT's `w add2 $0x8000DF8,$0xF7FF` (CE F7 FF = -0x801) added
        /// +0xF7FF here, so the stack top became 0x30000 instead of 0x20000 and the stack fill ran
        /// off the 128 KB segment ("ADDRESS OUTSIDE DATA SEGMENT, logical 410000B, physical
        /// segment 13"); the macro control stopped at the segment end. A control instruction
        /// (InstrDt = -1: CALL argument counts and the like) keeps the raw value.
        /// </summary>
        private static uint SignExtendConstant(uint raw, int lengthCode, int instrDt)
        {
            switch (instrDt)
            {
                case 0: // TYP,W
                case 1: // TYP,F
                case 5: // TYP,DF: the IDU sign-extends a :B/:H data part to 32 bits before the
                        // constant mismatch branch converts it (ND-05.020.01 lines 6336 and 8963:
                        // "constants and direct operands are signed"). A :W constant stays raw (32LZ).
                    return lengthCode switch
                    {
                        1 => (uint)(int)(sbyte)raw,
                        2 => (uint)(int)(short)raw,
                        _ => raw,
                    };
                case 2: // TYP,HW: a byte constant extends to 16 bits, zero above (the halfword ALU width)
                    return lengthCode == 1 ? (uint)(ushort)(short)(sbyte)raw : raw;
                default:
                    return raw;
            }
        }

        private uint ReadDataPart(IMicroMemory memory, int lengthCode)
        {
            int width = lengthCode == 3 ? 4 : lengthCode;
            uint value = ReadProgram(memory, Regs.P, width);
            Regs.P += (uint)width;
            return value;
        }

        /// <summary>
        /// Maps a data type to the WRF bank base for OR register resolution: integer
        /// types use the X bank (0), single float the A bank (4) [D - float-least/E and
        /// double handling refine with OR,NE].
        /// </summary>
        private static int OrRegisterBank(int dataType)
        {
            return dataType == 1 || dataType == 5 ? 4 : 0;
        }

        /// <summary>
        /// WRF bank base for an OR *operand read* (ORA,IN / ORA,OP / ORB,IN) that selects the correct
        /// HALF of a DOUBLE register operand. A double (InstrDt==5) is the E:A pair (E=high 32 Wrf[12+n],
        /// A=low 32 Wrf[4+n]); a 32-bit OR read delivers ONE half, chosen by the READING WORD's own
        /// datatype - TYP,DF (5) reads the HIGH half, TYP,F (1) the LOW half. DIVD's plain-ALU operand
        /// words need this (@002516 TYP,DF/ORA -> SC5 high, @002517 TYP,F -> SC6 low, @002520 TYP,DF/
        /// ORB,IN -> SC7 dividend high); without it a double read returned the A-bank low word (0 for an
        /// integer-valued double like 10.0) and DIV_64 divided zeros. SCOPED to the DIVD/IMOD routine
        /// CS range so the AAP-fed doubles (ADDD/SUBD/MULD/COMPD, which read their pairs directly in the
        /// double-AAP block) keep their existing net-effect behaviour and do not regress.
        /// [double OR-operand half-select, DIVD bring-up 2026-08-02]
        /// </summary>
        private int OrOperandBank(int wordDataType)
        {
            // DIVD/DIV_64 operand prologue lives at @002516..@002540 (decimal 1358..1376); the OR reads
            // that need the half-select are @002516/@002517/@002520. Scope the double half-select to that
            // range so only DIVD is affected (AAP-fed ADDD/SUBD/MULD/COMPD are untouched).
            // An OR,NE extension read takes the LOW half of a double register pair. ND-05.022.1
            // line 560: OR,NE "tells that the OR-logic should be used in the following
            // microinstruction, and that the extension part of a double floating operand is
            // selected". _pendingOrconA is armed ONLY by OR,NE, so its being set IS the marker.
            // ATAN2D @001416 is what needed it: the engine had the right operand but read its A
            // half, so the second operand's extension came back as its own high word.
            if (Regs.InstrDt == 5 && _pendingOrconA >= 0)
            {
                return 12;   // E bank - the low half of the A:E double pair
            }

            // AXI's SECOND operand is an integer exponent, not a float. The base is read with a
            // TYP,DR word (AXIF @001437, AXID @001446) so it follows the macro's F/D type into the
            // A bank, but the exponent word carries NO TYP at all - AXIF @001440 and AXID @001450
            // are "ALU,A Q,F A,ALU,REG37 D,SC3 ... ORA,OP" - and its operand is an index register.
            // Keying the bank off Regs.InstrDt read A3 instead of I3 for "F1 AXI A2,I3", so the
            // exponent came back 0 and the square-and-multiply loop returned 1.0 for every case.
            // [AXI exponent bank 2026-09-22]
            if (State.Mpc == CsAddr.AxifExponent || State.Mpc == CsAddr.AxidExponent)
            {
                return 0;   // X/index bank
            }
            bool inDivd = State.Mpc >= CsAddr.DivdFirst && State.Mpc <= CsAddr.DivdLast;

            // ATAN2D @001413..@001416 needs the SAME half-select. It is the only D mathematical
            // function with two operands, and it reads both as #A,OPM / #A,OPL pairs:
            //   @001413 TYP,DR ... AB,ADR+4 OR.N OR,NE ORA,OP   first operand, high
            //   @001414 TYP,F  ... READ C,MEMOT                 first operand, extension
            //   @001415 TYP,DR ... AB,ADR+4 OR.N OR,NE ORA,OP   second operand, high
            //   @001416 TYP,F  ... READ C,MEMOT                 second operand, extension
            // Without the select the second extension did not read the E bank and SC6 came back
            // holding the FIRST operand's low word. Measured: atan2 cases 144-203 - every corpus
            // operand pair with a nonzero low word - diverged, while 0-143, whose low words are all
            // zero, passed. The other ten D functions take one operand and never showed it.
            bool inAtan2d = State.Mpc >= CsAddr.Atan2dFirst && State.Mpc <= CsAddr.Atan2dLast;
            if (Regs.InstrDt == 5 && inDivd)
            {
                // DIVD MIGRATED to the engine-wide A=high convention (2026-08-09, was an E=high island
                // since 2026-08-04). The DIV_64 loop @024400+ is bank-agnostic (no OR reads inside);
                // only this operand prologue (@002516 TYP,DF divisor high / @002517 TYP,F low /
                // @002520-@002521 dividend pair) and the ConvertAwareDestBank pair store (@002522/23)
                // key off the banks, and BOTH are flipped together - the 2026-08-04 "degraded low
                // mantissa" attempt flipped only one side against tests seeded E=high. The corpus
                // (nd500-conformance.json, A1=high) is the authority: with E=high the dividend's high
                // half read E1=0, DIVD took the dividend==0 tail @024531 and returned 0.0 for EVERY
                // register-pair dividend (all 28 DoubleDiv rows). [DIVD A=high migration 2026-08-09]
                return wordDataType == 5 ? 4 : 12;   // double: TYP,DF -> A (high), TYP,F -> E (low)
            }
            return OrRegisterBank(Regs.InstrDt);
        }

        /// <summary>
        /// WRF bank base for an OR *destination* register write (REG37 D-port). Unlike the
        /// A-operand read bank (<see cref="OrRegisterBank"/>), a DESTINATION that reaches the
        /// single-slot <see cref="ResolveOrDestination"/> is always a 32-bit value: a real 64-bit
        /// DOUBLE result is delivered instead through the AAPSYNC register-pair path (Wrf[4+rin]
        /// A-low + Wrf[12+rin] E-high), never here. So a D-typed (5) single-word REG37 write is NOT
        /// a double - it is an integer/address (e.g. LADDR-D: microcode LADDRD4 @000763 -> @000764
        /// EAO->SC5 -> @000765 SC5 -> D,ALU,REG37, whose delivery word carries an integer TYP), which
        /// must land in the X/index bank (0), NOT the A bank. Only single float F (1) routes a 32-bit
        /// value to the A bank (4). This mirrors the hardware keying REG37's bank off the delivery
        /// microword's own TYP rather than the instruction datatype.
        ///   Fixes SYSTEM_laddr D1-D4 (address written to A1 instead of X1); BY/H/W/F/BI already
        ///   matched (they use dispatch entry 497/datatype 0, X bank). [LADDR-D 2026-07-24]
        /// </summary>
        private static int OrDestRegisterBank(int dataType)
        {
            return dataType == 1 ? 4 : 0;
        }

        /// <summary>
        /// REG37 destination bank for an OR write, aware of the CONVERT case where the delivery
        /// word's type differs from the instruction's source datatype (InstrDt). The default keys
        /// off InstrDt (source type == dest type for every non-convert instruction). The ONLY
        /// override is STRICTLY ADDITIVE: when the delivery microword itself carries TYP,F
        /// (deliveryDataType == 1) - as W/H/BY FCONV's @002712/... AAPSYNC word does - the result
        /// is a single float and must land in the A bank even though InstrDt is the integer source
        /// type. It NEVER demotes a bank InstrDt already chose (that broke 29 float/double/loop
        /// tests when the delivery word did not carry TYP,F yet InstrDt correctly said float), so
        /// existing instructions are untouched. [Convert dest-bank fix 2026-08-01; see
        /// ConvertHostMathCrossCheckTests.FConv_IntToFloat_MatchesHostTruth]
        /// </summary>
        private int OrdOperandRegisterBank(int deliveryDataType, bool deferredDoubleLow)
        {
            // A DOUBLE register operand is the A:E pair (A = high word, E = low word). The OR-logic
            // destination ORD,OP / ORD,OP1 names that REGISTER OPERAND, so a D instruction's pair
            // store (MOVED @000235 TYP,DF high, then the OR,N-deferred TYP,F low at @000236) goes
            // high -> A and the deferred low -> E: the register analogue of the +4 memory half
            // written in ORD,OP above. A convert (D WCONV and the like) writes a cross-typed
            // result and is left to ConvertAwareDestBank. This is a rule on the operand kind and
            // the pair order, not on a microword address. [D MOVE register store, B39 2026-10-19]
            if (Regs.InstrDt == 5 && !_convertDestFromDeliveryType)
            {
                if (deferredDoubleLow)
                {
                    return 12;
                }
                if (deliveryDataType == 5)
                {
                    return 4;
                }
            }
            return ConvertAwareDestBank(deliveryDataType, deferredDoubleLow);
        }

        private int ConvertAwareDestBank(int deliveryDataType, bool deferredDoubleLow = false)
        {
            // DIVD double result store: the quotient is written to D1's A:E pair by a PAIR of ORD,IN
            // writes - @002522 (own OrEnable, ORCON=0x30 raw, A,SC5 = HIGH half) then @002523
            // (OR,N-deferred, A,SC6 = LOW half). Both are TYP,DF/ORD,IN, so the deferred flag is the
            // ONLY hi/lo signal. Scoped to the DIVD routine CS range so LADDR-D etc (which treat a
            // double REG37 write as a 32-bit int/address -> X bank) are untouched. MIGRATED to the
            // engine-wide A=high convention 2026-08-09 together with OrOperandBank (see the note
            // there) - same half-order as the DWRITE family below.
            // [DIVD result-store pair 2026-08-02; E=high 2026-08-04; A=high migration 2026-08-09.]
            if (Regs.InstrDt == 5 && State.Mpc >= CsAddr.DivdFirst && State.Mpc <= CsAddr.DivdLast)
            {
                return deferredDoubleLow ? 12 : 4;   // first write (high) -> A, deferred write (low) -> E
            }
            // The DWRITE family: the shared double-result REG37 pair store used by every D-lane
            // transcendental/sqrt exit. HIGH half first ("A,SC5 D,ALU,REG37 ORCON=0x30" - DWRITE_0
            // @020531 plus the eight DWRITE_1 callers from LABE: @020352 @020362 @020432(SQRTD)
            // @026065 @026100 @026105 @027447 @027456) -> A bank; the deferred LOW half (DWRITE_1
            // @020532, consumes the OR,N latch) -> E bank. A=high verified vs sin_D_piOver2's
            // expected A1=0x40400000 E1=0 and Sqrt_D 4.0 -> 2.0. Address-keyed ON PURPOSE: a
            // general "any D-typed OR,N pair is A=high" rule was tried 2026-08-08 and REGRESSED
            // the ADDD/SUBD/MULD double corpus (their AAPSYNC pair path is E=high/A=low, like the
            // DIVD island above) - the half-order is a per-family microcode convention, not a
            // global REG37 property. The SINGLE-write D-typed REG37 case (LADDR-D @000765,
            // ORCON=0x00 raw-verified) keeps the X-bank integer/address route below.
            // [D-lane pair store 2026-08-08]
            // SET1D @000331/@000332 (dec 217/218) is the same pair shape outside the DWRITE
            // family: @0331 "BM26|SC5 = 0x40400000 D,ALU,REG37 ORCON=0x31" (high, OR,N) then
            // @0332 FZRO deferred low - D SET1 A1 must land 1.0 in A1:E1. [SET1D 2026-08-08]
            // REM_D quotient pair @027170/@027171 (dec 11896/11897) is the same shape routed via
            // ORD,OP to the THIRD operand's register pair (d1 rem a2,a3,a4 -> q to A4:E4):
            // @027170 "TYP,DF A,SC5 D,ALU,REG37 ORCON=0x31" (high, OR,N) then @027171 "TYP,F
            // A,SC6" deferred low. [REM_D quotient store 2026-08-08]
            // CLRD @000311/@000312 (dec 201/202) is the same pair shape again, and the ONLY CLR
            // variant that needs it: "ALU,FZRO TYP,DR D,ALU,REG37 ORCON=0x30" (high, OR,N + OR,NE)
            // then the deferred FZRO low half. Without it both zeroes went to the X bank - and
            // because X1 was already zero the write was INVISIBLE, so "D1 CLR" left A1 and E1 at
            // their old values with nothing in the trace to show for it. [CLRD pair store]
            if (Regs.InstrDt == 5 && (deferredDoubleLow
                ? State.Mpc is CsAddr.Dwrite1 or CsAddr.Set1dLow or CsAddr.RemdQuotLow or CsAddr.ClrdLow
                    or CsAddr.DloopCommStoreLo
                   
                : State.Mpc is CsAddr.Dwrite0 or CsAddr.DwriteCallIntd0 or CsAddr.DwriteCallIntd1
                    or CsAddr.DwriteCallSqrtd or CsAddr.DwriteCallTand3 or CsAddr.DwriteCallTand5
                    or CsAddr.DwriteCallXredu or CsAddr.DwriteCallAaps or CsAddr.DwriteCallX
                    or CsAddr.Set1dHigh or CsAddr.RemdQuotHigh or CsAddr.ClrdHigh
                    or CsAddr.DloopCommStoreHi))
            {
                return deferredDoubleLow ? 12 : 4;   // pair: high -> A, deferred low -> E
            }
            // A CONVERT is the one instruction whose destination type differs from its source
            // datatype (InstrDt): W FCONV is word(source)->float(dest), F WCONV is float->word.
            // For a convert the DESTINATION bank must follow the DELIVERY word's own TYP (which the
            // microcode sets to the dest type: TYP,F=1->A bank for ->float, integer=0->X bank for
            // ->int) - both directions correct. For every NON-convert instruction source type ==
            // dest type, so InstrDt is authoritative AND is the ONLY reliable signal: a float ADDF's
            // delivery word carries a generic integer TYP (deliveryDataType 0) yet its result is a
            // float that must land in the A bank, so keying off the delivery TYP there wrongly sent
            // it to X (broke FloatArith/FloatCorpus). float->int and float ADDF are otherwise
            // indistinguishable (both InstrDt==1, both deliveryDataType==0) - the ONLY separator is
            // whether an AAP2 CTF/CTI convert is in flight, tracked by _convertDestFromDeliveryType.
            // [Convert dest-bank fix 2026-08-01; see ConvertHostMathCrossCheckTests]
            // INCR/DECR store their D result with a single D-typed REG37 write (@000334, @000336),
            // which the LADDR-D rule below would send to the X bank as an int/address. It is a
            // float HIGH half and belongs in the A bank. [typed INCR/DECR 2026-09-22]
            if (Regs.InstrDt == 5 && (State.Mpc == CsAddr.IncrDeliver || State.Mpc == CsAddr.DecrDeliver))
            {
                return 4;
            }
            if (_convertDestFromDeliveryType) return OrDestRegisterBank(deliveryDataType);
            return OrDestRegisterBank(Regs.InstrDt);
        }

        /// <summary>
        /// Resolves the ORed A operand (the REG37 A-port) per ORCON.A.
        /// </summary>
        private uint ResolveOrOperand(int orconA, int wordDataType)
        {
            switch (orconA)
            {
                case 0: // ORA,IN - register decoded from the instruction code.
                    if (Regs.InstrRin < 0)
                    {
                        throw new InvalidOperationException(
                            "ORA,IN with no register-in-instruction metadata for the current opcode");
                    }
                    return Regs.Wrf[OrOperandBank(wordDataType) + Regs.InstrRin];
                case 1: // ORA,OP - from the current operand specifier.
                    EnsureOcaDecoded();
                    // ORA,OP delivers the OPERAND VALUE. For a memory operand that is memory[EA]
                    // (Regs.Data, filled by the word's READ ADACT in the tick's memory phase, before
                    // ExecuteBody runs) - EXACTLY like every other ORA,OP consumer.
                    //
                    // JUMPG (entry 000542 = 354) / JUMPS (001045 = 549) are NOT special here. The
                    // microcode `000542 JUMPG: ALU,A A,ALU,REG37 D,SC4 READ ADACT` does a memory read
                    // and feeds REG37 (=this OR A-port) to SC4, then `003114 JUMPG_2: ... D,IAC,P` sets
                    // P <- SC4. REG37 is delivered UNIFORMLY, so JUMPG jumps to memory[EA] (a computed/
                    // indirect jump through a jump table) - matching the functional CpuND500
                    // `Instructions/BRANCH/Jumpg.cs` (`P := ReadOperandValue = MEM[EA]`) and Reference
                    // Manual Ch 13.2. The real swapper proves it: `JUMPG 0x08026198(I1)` (mode 0xE0)
                    // targets a DSEG jump table (0x08026198 is DATA), so the code target is MEM[EA].
                    //
                    // WAS (2026-07-30): a `jumpTargetWord ? Regs.OcaEa` special-case delivered the EA
                    // instead of the read value, on a reading of corpus vector `B4 C4 00 00 10 00` as
                    // "JUMPG to 0x1000". That broke the swapper's jump-table dispatch: it jumped to the
                    // table SLOT (0x080261AC, data) instead of the code address stored there -> P=0.
                    // Removed 2026-08-21; the sweep confirms no JUMPG vector regresses.
                    return Regs.OcaKind switch
                    {
                        1 => Regs.Wrf[OrOperandBank(wordDataType) + Regs.OcaReg],
                        // A constant operand: AC holds the (high) word. The OR,NE extension read of a
                        // double takes the low half from the operand cache, OC.DP (ND-05.020.01 line
                        // 6344) - the same OR,NE rule OrOperandBank applies to a register pair.
                        2 => Regs.InstrDt == 5 && _pendingOrconA >= 0 ? Regs.OcaConstLo : Regs.OcaConst,
                        _ => Regs.Data, // memory operand: memory[EA] (the READ ADACT value)
                    };
                default:
                    throw new InvalidOperationException(
                        $"ORCON.A value {orconA} (ALTEN/none) not implemented yet");
            }
        }

        /// <summary>
        /// Routes the ORed destination (the REG37 D-port) per ORCON.D.
        /// </summary>
        private void ResolveOrDestination(int orconD, uint value, int dataType, bool deferredDoubleLow = false)
        {
            _orDestHandled = true;
            if (_aapDoublePairWritten)
            {
                // The macro double delivery in this same word already wrote the A:E pair.
                _aapDoublePairWritten = false;
                return;
            }
            switch (orconD)
            {
                case 0: // ORD,IN - destination register from the instruction code.
                    if (Regs.InstrRin < 0)
                    {
                        throw new InvalidOperationException(
                            "ORD,IN with no register-in-instruction metadata for the current opcode");
                    }
                    Regs.Wrf[ConvertAwareDestBank(dataType, deferredDoubleLow) + Regs.InstrRin] = value;
                    return;
                case 1: // ORD,OP - destination is the current operand.
                    EnsureOcaDecoded();
                    if (Regs.OcaKind == 1)
                    {
                        Regs.Wrf[OrdOperandRegisterBank(dataType, deferredDoubleLow) + Regs.OcaReg] = value;
                        return;
                    }
                    if (Regs.OcaKind == 3)
                    {
                        // The DEFERRED half of a double STORE writes at the DAC-presented +4
                        // address ("D1 =:" @0221 TYP,DF WRITE AB,ADR+4 stores the HIGH half at
                        // EA+0, @0222's OR,N-deferred write stores the LOW half at EA+4 -
                        // ND-05.022.1:1440). Without the +4 both halves landed at EA+0 and an
                        // 8-byte store only ever changed 4 bytes. Gated on InstrDt==5: a
                        // single-width deferred OR write has no second half and stays at EA.
                        // [double-store second half 2026-08-08]
                        uint wAddr = Regs.OcaEa
                            + (deferredDoubleLow && Regs.InstrDt == 5 ? 4u : 0u);
                        // OcaEa is the operand's virtual effective address; translate the store through
                        // the DATA capability when program-MMS is running. [data-path coverage 2026-08-18]
                        if (dataType == 4)
                        {
                            WriteBitOperand(TranslateData(wAddr, isWrite: true), value);
                            return;
                        }
                        RequireMemory().Write(TranslateData(wAddr, isWrite: true), AccessWidth(dataType), value);
                        return;
                    }
                    throw new InvalidOperationException("ORD,OP with a constant operand");
                case 2: // ORD,OP1 - destination is the FIRST operand of this macro instruction
                        // ("OR destination (in next) from first operand specifier",
                        // MICROCODE-FIELDS.md ORCON.D = 10). NOT the previously-advanced operand -
                        // see the Op1Kind remarks in Registers.cs for why that distinction only
                        // starts to matter at three operands (PUTBF).
                    if (Regs.Op1Kind == 1)
                    {
                        // Same bank rule as ORD,IN and ORD,OP: a D-lane PAIR store (DIV2D's
                        // quotient @002531 high / @002532 deferred low) must reach A:E, not the
                        // X bank. ORD,OP1 used the plain OrDestRegisterBank and so dropped "D DIV2
                        // A1,A2" into X1. [ORD,OP1 pair bank 2026-09-22]
                        Regs.Wrf[OrdOperandRegisterBank(dataType, deferredDoubleLow) + Regs.Op1Reg] = value;
                        return;
                    }
                    if (Regs.Op1Kind == 3)
                    {
                        // Op1Ea is the first operand's virtual effective address; translate through the
                        // DATA capability when program-MMS is running. [data-path coverage 2026-08-18]
                        if (dataType == 4)
                        {
                            WriteBitOperand(TranslateData(Regs.Op1Ea, isWrite: true), value);
                            return;
                        }
                        RequireMemory().Write(TranslateData(Regs.Op1Ea, isWrite: true), AccessWidth(dataType), value);
                        return;
                    }
                    throw new InvalidOperationException("ORD,OP1 with no stored first operand");
                default:
                    throw new InvalidOperationException(
                        $"ORCON.D value {orconD} (ALTEN) not implemented yet");
            }
        }

        private IMicroMemory RequireMemory()
        {
            return Memory ?? throw new InvalidOperationException(
                $"Microword at CS {Convert.ToString(State.Mpc, 8)} issued a memory operation but no memory is attached");
        }

        /// <summary>
        /// Recomputes which sequence type the sequencer chose (mirrors
        /// <see cref="Sequencer.Step"/> path selection) for EXUC sneak decisions.
        /// </summary>
        private static int ChosenSequenceType(in Microword word, bool condition)
        {
            if (word.CondSeq == 0)
            {
                return word.SeqTrueType;
            }
            bool takeTrue = condition ^ (word.InvSeq != 0);
            return takeTrue ? word.SeqTrueType : word.SeqFalseType;
        }
    }
}
