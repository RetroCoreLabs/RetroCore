//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The classic ND-500 register files and CPU-visible special registers.
    /// </summary>
    /// <remarks>
    /// <para><b>Register file</b></para>
    /// 32 registers of 64 bits, addressed as most/least 32-bit halves AM#n / AL#n
    /// (Appendix A: AM block ASEL 0-37B, AL block 40B-77B). A D,AD#n destination
    /// writes BOTH halves. <b>DOCUMENTED, not inferred (2026-09-28, plan item 6.7):</b>
    /// ND-05.012.01's mnemonic table gives <c>D,AD</c> as "DEST IS FLOATING DOUBLE REGISTER", and
    /// §"destination" says "Floating double and floating most registers may be directly selected as
    /// destination" - so <c>D,AD#n</c> names the 64-bit DOUBLE register, which is both halves by
    /// definition, as distinct from <c>D,AM#n</c> (the most half alone). The init-path argument below
    /// is corroboration and was previously the only justification:
    /// INFERRED from the init path, where it must produce both
    /// float 0.0 (AD#5 := FZRO) and integer -1 (AD#37 := sign-extended SARG 177777B),
    /// and both are correct 64-bit values when the 32-bit result lands in each half.
    /// Guide ch. 2 allocates AM/AL#4-7 to the microprogram constants -1.0/0.0/+1.0
    /// and AD#37 to integer -1.
    /// <para><b>Diagnostics</b></para>
    /// <see cref="DselWrites"/> counts every destination write by DSEL code, which is
    /// how the milestone tests observe the external-unit no-ops (cache clears, TSB
    /// strobes, UNLOCK) without modeling the units.
    /// </remarks>
    public sealed class Registers
    {
        /// <summary>S1 data-status bit Z (zero), bit 5 - ND-05.009.4 §6.5.1.</summary>
        public const uint S1Zero = 1u << 5;

        /// <summary>S1 data-status bit C (carry), bit 6.</summary>
        public const uint S1Carry = 1u << 6;

        /// <summary>S1 data-status bit S (sign), bit 7.</summary>
        public const uint S1Sign = 1u << 7;

        /// <summary>
        /// S1 bit 8 = the K flag (milestone 7 - PINNED, survey doc
        /// ND500UC-LEARNINGS-FROM-ND5000-AND-FUNCTIONAL-2026-08-11 §2.1):
        /// SETK/CLRK entries 000454/000455 are bare K,ONE/K,ZRO; the microcode
        /// ALSO writes the same bit through the ALU as BM#10 (octal = bit 8
        /// decimal) at 000334/000335 and the conditional K idioms 002171/002211/
        /// 010220/010231/015716; the branch entries 000276/000277 test COND,K;
        /// and the context save/restore tables carry K inside the S1 slot.
        /// NOT part of <see cref="S1DataStatusMask"/> - ST,SAVA/SAVAC/SAVF do
        /// not touch K (ND-05.009.4 §6.5.1 lists Z/C/S/O + the trap-status
        /// group; K is the signalling flag, bit 8, its own thing).
        /// </summary>
        public const uint S1K = 1u << 8;

        /// <summary>S1 bit 25: descriptor range (DR), ND-05.009.4, 6.5.1.</summary>
        public const uint S1DescriptorRange = 1u << 25;

        /// <summary>S1 data-status bit O (integer overflow), bit 9.</summary>
        public const uint S1Overflow = 1u << 9;

        /// <summary>
        /// Mask of all S1 DATA-status bits (Z=5, C=6, S=7, O=9, IVO=11, DZ=12,
        /// FU=13, FO=14, BO=15 - ND-05.009.4 §6.5.1 table 7). ST,SAVA rewrites
        /// this group ("all data status bits not mentioned are reset").
        /// </summary>
        public const uint S1DataStatusMask =
            S1Zero | S1Carry | S1Sign | S1Overflow | (1u << 11) | (1u << 12) | (1u << 13) | (1u << 14) | (1u << 15);

        /// <summary>
        /// Register file, most significant halves AM#0-37 (octal indexing in the
        /// microcode; plain 0-31 here). Public array per the hot-path rules.
        /// AM#0-3 are the MACRO float accumulators A1-A4 - pinned by the context
        /// save/restore JMPREL tables at CS 010362-010417/010422-010447 (slot
        /// order P, L, B, R, X#0-3, AM#0-3, AL#0-3, S1, ...) and guide ch.2
        /// ("AM#0:AL#0 = D1 register").
        /// </summary>
        public readonly uint[] Am = new uint[32];

        /// <summary>
        /// Register file, least significant halves AL#0-37. AL#0-3 are the macro
        /// double-float extension registers E1-E4 (same context-table pin).
        /// </summary>
        public readonly uint[] Al = new uint[32];

        /// <summary>
        /// Index registers X#0-3 = the MACRO integer registers I1-I4 (used as
        /// integer accumulators AND address-arithmetic index registers,
        /// ND-05.009.4 ch.2). Pinned by the context save/restore tables at CS
        /// 010362+/010422+ where X#0-3 sit in the I-register context slots, and by
        /// the OR-logic paths: the W-type register instructions read/write them.
        /// </summary>
        public readonly uint[] X = new uint[4];

        /// <summary>
        /// Status register 1 (main process status ST1; cleared by the init path).
        /// Bits 5/6/7/9 are the macro data-status flags Z/C/S/O that ST,SAVA
        /// writes and the M-less conditions (COND,ZRO/CRY/SGN/OVFL/SORZ/CNZ)
        /// test - the flag pipeline the conditional branches ride on.
        /// </summary>
        public uint S1;

        /// <summary>
        /// Status register 2 - the 12-bit trap status register (NEC-01 §3.17.3):
        /// bit 5 = ACTIVATE from the ND-100, bit 6 = TERMINATE, bit 10 = power fail.
        /// The IDLE loop spins on this being zero.
        /// </summary>
        public uint S2;

        /// <summary>
        /// XST1 destination register ("S1, bits 17-19, 21-24, 30-31" per Appendix A) -
        /// modeled as a plain latch for milestone 1.
        /// </summary>
        public uint Xst1;

        /// <summary>
        /// Local trap enable register TE.
        /// </summary>
        public uint Te;

        /// <summary>
        /// Loop counter LC (D,LC / LCDECR / COND,LCZ).
        /// </summary>
        public uint Lc;

        /// <summary>
        /// Computed address register CAR - the JMPREL displacement (real since
        /// milestone 2: the MICFU dispatch loads it at 007632 and JMPRELs into the
        /// function table at 007636+fn). JMPCAR sequencing is still unimplemented.
        /// </summary>
        public uint Car;

        /// <summary>
        /// Displacement register DP1 (the top of the two-deep DP stack). Guide ch.12:
        /// "The DP1 and DP2 registers are coupled as a stack and destination DP
        /// (D,DP or MV,TDPP) will cause DP1 -&gt; DP2 with new contents in DP1. The
        /// command AB,DPARG will also cause DP1 -&gt; DP2 with new contents in DP1."
        /// </summary>
        public uint Dp;

        /// <summary>
        /// Displacement register DP2 (the second DP stack slot; AA,DP2 source).
        /// </summary>
        public uint Dp2;

        /// <summary>
        /// Effective address register EA1 (address-arithmetic latch; AA,EA1 source).
        /// Guide ch.12: the address arithmetic output is latched here every activation
        /// unless EA1INH is set. The PREFETCH also leaves a memory operand's effective
        /// address here (INFERRED - see Prefetch500: entry 000154's `PASSAA AA,EA1`
        /// recomputing the ORMEM write address only works if EA1 held the operand EA).
        /// </summary>
        public uint Ea1;

        /// <summary>
        /// Effective address register EA2 (latched like EA1 unless EA2INH; the
        /// prefetch uses EA2 for its own address calculation - guide ch.12).
        /// </summary>
        public uint Ea2;

        /// <summary>
        /// Memory DATA-in register (the A,DATA source, ASEL 200B): a MEMRQ read
        /// latches the fetched value here; a later word consumes it with A,DATA
        /// after W,PMEM (the read-issue / consume-next-word idiom of guide ch.12's
        /// examples). Value is right-aligned, zero-extended from the access width.
        /// </summary>
        /// <remarks>
        /// One register, 20B on the slice (5108 sheet 2). Data from memory, <c>D,DATAIN</c> and a constant from the
        /// prefetch all go into it. 005347B shows it: it reads <c>A,DATA</c> both after a read from memory and after
        /// 005352B, which has <c>D,DATAIN</c>. Data from instruction memory does not come here, see
        /// <see cref="InstructionData"/>.
        /// <para>The setter counts how often a value is OVERWRITTEN BEFORE ANYTHING READS IT: see
        /// <see cref="MemDataLostWrites"/>.</para>
        /// </remarks>
        public uint MemData
        {
            get
            {
                _memDataRead = true;
                return _memData;
            }
            set
            {
                if (!_memDataRead && _memDataWritten)
                {
                    _memDataLostWrites++;
                    System.Threading.Interlocked.Increment(ref _memDataLostWritesAllInstances);
                    if (_memDataStaged)
                    {
                        // A STAGED value had an intended consumer and never reached it - this is
                        // the loss that can actually change behaviour.
                        _memDataStagedLost++;
                        System.Threading.Interlocked.Increment(ref _memDataStagedLostAllInstances);
                    }
                }
                _memData = value;
                _memDataWritten = true;
                _memDataRead = false;
                _memDataStaged = false;
            }
        }

        /// <summary>
        /// Writes <see cref="MemData"/> as a STAGED value - one put there for a specific later
        /// consumer rather than latched by a memory read.
        /// </summary>
        /// <remarks>
        /// <para>Used by <c>D,DATAIN</c> and by the prefetch's packed-descriptor staging. The
        /// distinction matters for plan item 1.5: a plain read whose result nobody consumes is
        /// overwritten harmlessly all the time, while a STAGED value that is overwritten before its
        /// consumer reads it means the consumer got somebody else's number. Only the second is a
        /// defect, so only the second is worth counting separately.</para>
        /// </remarks>
        /// <param name="value">
        /// The value to stage.
        /// </param>
        public void StageMemData(uint value)
        {
            MemData = value;
            _memDataStaged = true;
        }

        /// <summary>
        /// The constant register of control 1 (5111 sheet 1). It holds the least half of a double constant;
        /// the most half, or a shorter constant, is in the data-in register (<see cref="MemData"/>).
        /// </summary>
        /// <remarks>
        /// The conversion words show where the halves are: 000551B reads the constant with B,DATA, and
        /// 000563B makes a single float into a double by clearing this register only.
        /// </remarks>
        public uint Constant;

        /// <summary>
        /// The word that the last request to instruction memory gave (<c>A,XD,IDAT</c>), as it is in memory.
        /// </summary>
        /// <remarks>
        /// The bus to instruction memory is active low, and its drivers on control 1 do not invert (5111 sheet 1, 28A
        /// to 34A). So the microprogram sees the complement, both here and in what it gives with <c>D,IDAT</c>.
        /// </remarks>
        public uint InstructionData;

        /// <summary>
        /// The index counters of the sequencer (5106 sheet 5), one per index register: how many times the running
        /// instruction has stepped it through a descriptor. The trap microcode subtracts them (012057B to
        /// 012066B) when the instruction must start again. PRF,EOP, PRF,ISAMP and D,ICCLR clear them.
        /// </summary>
        public readonly uint[] IndexCount = new uint[4];

        /// <summary>
        /// Staged values overwritten before their consumer read them, in this instance.
        /// </summary>
        public int MemDataStagedLost => _memDataStagedLost;

        /// <summary>
        /// Staged values overwritten before their consumer read them, across every instance.
        /// </summary>
        public static int MemDataStagedLostAllInstances => _memDataStagedLostAllInstances;

        /// <summary>
        /// How many times <see cref="MemData"/> was overwritten before anything read it.
        /// </summary>
        /// <remarks>
        /// A read that nobody uses is overwritten all the time and does no harm. See
        /// <see cref="MemDataStagedLost"/> for the ones that matter.
        /// </remarks>
        public int MemDataLostWrites => _memDataLostWrites;

        /// <summary>Clears the <see cref="MemData"/> loss tracking.</summary>
        public void ResetMemDataTracking()
        {
            _memDataLostWrites = 0;
            _memDataStagedLost = 0;
            _memDataWritten = false;
            _memDataRead = false;
            _memDataStaged = false;
        }

        /// <summary>
        /// Values lost to the shared MemData latch across EVERY <see cref="Registers"/> instance in
        /// the process.
        /// </summary>
        /// <remarks>
        /// A per-instance count cannot answer "did ANY vector anywhere lose a value", because the
        /// golden sweep builds a fresh CPU per vector and throws it away. This aggregate can, which
        /// is what plan item 1.5 needs before the latch is split. Incremented with
        /// <c>Interlocked</c> so a parallel fixture cannot corrupt it; it can only undercount if a
        /// runner races, and for a "was it ever non-zero" question undercounting is the safe
        /// direction. Diagnostic only - nothing in the engine reads it.
        /// </remarks>
        public static int MemDataLostWritesAllInstances => _memDataLostWritesAllInstances;

        /// <summary>Clears the cross-instance MemData loss aggregate.</summary>
        public static void ResetMemDataLostWritesAllInstances()
        {
            System.Threading.Interlocked.Exchange(ref _memDataLostWritesAllInstances, 0);
            System.Threading.Interlocked.Exchange(ref _memDataStagedLostAllInstances, 0);
        }

        private static int _memDataLostWritesAllInstances;

        private static int _memDataStagedLostAllInstances;

        private uint _memData;

        private int _memDataLostWrites;

        private int _memDataStagedLost;

        private bool _memDataStaged;

        private bool _memDataWritten;

        private bool _memDataRead;

        /// <summary>
        /// TAG register (5015 TAG-OUT dataway code: 0/1 = read/write 3022 MAR, 2/3 =
        /// read/write STATUS, 4 = read CONTROL, 5 = reset activate, 6/7 = DMA
        /// read/write of ND-100 memory at MAR; +200B selects the MOST half of
        /// IODIN/IODOUT). Real since milestone 2: a word with <c>W,IO</c> strobes
        /// the latched operation against <see cref="CpuND500UC.IoSink"/>.
        /// </summary>
        public uint Tag;

        /// <summary>
        /// IODOUT latch (data toward the ND-100 interface). 32 bits; a W,IO strobe
        /// moves the 16-bit half the TAG value selects (bit 7 = MOST).
        /// </summary>
        public uint IodOut;

        /// <summary>
        /// IODIN latch (data from the ND-100 interface; A,XD,IODIN source). 32 bits;
        /// a read strobe loads the TAG-selected half and PRESERVES the other - the
        /// microcode's two-strobe idiom (subs 007543/007552) assembles 32-bit values
        /// MOST half first, and single-word reads deliberately leave the MOST half
        /// stale (masked off with TYP,HW where it matters, e.g. 007617/007632).
        /// </summary>
        public uint IodIn;

        /// <summary>
        /// TRAPONOFF, the switch of the trap system (5109 sheet 5, flip-flop 11F): bit 0 of the bus, written by D,TRAPONOFF only. The IDLE
        /// loop writes 1 here every iteration, and no word writes 0.
        /// </summary>
        public uint TrapOnOff;

        /// <summary>
        /// LTRAP: a trap has been taken, and D,TRAPCLR has not come yet (5109 sheet 5, 11E).
        /// </summary>
        public bool TrapLatched;

        /// <summary>
        /// The conditions that trap at once, as they were at the trap gate in the word before.
        /// </summary>
        internal uint TrapGateBefore;

        /// <summary>
        /// Pointer register L (link).
        /// </summary>
        public uint L;

        /// <summary>
        /// Pointer register P (program counter).
        /// </summary>
        public uint P;

        /// <summary>
        /// Pointer register B (base).
        /// </summary>
        public uint B;

        /// <summary>
        /// Pointer register R (record/stack).
        /// </summary>
        public uint R;

        /// <summary>
        /// Saved P register SP: the P before the last P clock (5108 sheet 4). See <see cref="ClockProgramCounter"/>.
        /// </summary>
        public uint Sp;

        /// <summary>
        /// Microword bit 142 of the word that runs: "SP (old program counter) clock inhibit" (ND-05.012.01). Saved P keeps its value.
        /// </summary>
        public bool HoldSavedP;

        /// <summary>
        /// The prefetch has met a program page that is not there. Status register 2 gets the fault (bit 8) with the next PRF,PCONT or PRF,EOP,
        /// so the word after that is trapped (5109 sheets 4 and 5). PRF,CLEAR and PRF,START begin again without it.
        /// </summary>
        public bool ProgramPageMissing;

        // The address PRF,START was given, until the instruction is taken.
        private uint _startedAt;
        private bool _startWaitsForClock;

        /// <summary>
        /// The clock of P. Saved P takes the old P on the same clock (5108 sheet 4). So after the end of an instruction P is the next one and
        /// saved P is the one that ended: a store that met a fault in its last word is started again at saved P (011103B).
        /// </summary>
        /// <param name="next">The new P.</param>
        public void ClockProgramCounter(uint next)
        {
            _startWaitsForClock = false;
            if (!HoldSavedP)
            {
                Sp = P;
            }

            P = next;
        }

        /// <summary>
        /// PRF,START. P does not move: the clock is in the PRF,EOP that takes the instruction (<see cref="TakeStartedInstruction"/>).
        /// </summary>
        /// <param name="next">The address of the instruction that is started.</param>
        public void StartProgramCounter(uint next)
        {
            _startedAt = next;
            _startWaitsForClock = true;
        }

        /// <summary>
        /// The first command after PRF,START takes the instruction. PRF,EOP clocks P, PRF,PCONT does not. The microprogram shows it: a trap
        /// handler and a called routine are taken with PRF,PCONT (011630B, 002347B), and when they do not begin with an ENTER the
        /// microprogram clocks P itself with AD,PC (011631B, 002350B). ENTT keeps P on the instruction that trapped until its last word
        /// (011735B). A page fault in ENTT is started again at P with AM#37 = -1 (011370B, 011377B), and ENTT does not accept that
        /// (000330B, 011640B), so P has to be the instruction that trapped.
        /// </summary>
        /// <param name="clock">The command is PRF,EOP.</param>
        public void TakeStartedInstruction(bool clock)
        {
            if (_startWaitsForClock && clock)
            {
                ClockProgramCounter(_startedAt);
            }

            _startWaitsForClock = false;
        }

        /// <summary>
        /// MMS lower limit register LL (milestone 5). Written by D,LL (1460B), read
        /// by A,XD,LL (660B) - the limit pair the start path re-arms at 007604
        /// (HL := LL) and the context load fills from the context block's 120B cell
        /// (load slot 21 at 010447). Limit CHECKING itself is not modeled -
        /// D,SETLIM stays a counted no-op.
        /// </summary>
        public uint Ll;

        /// <summary>
        /// MMS higher limit register HL (milestone 5). Written by D,HL (1461B; the
        /// start path's 007604 and the load-slot tail 010462 set HL := LL, the trap
        /// stop path 012550 loads it from the context block's 124B cell), read by
        /// A,XD,HL (661B, the 012556 limit compare).
        /// </summary>
        public uint Hl;

        /// <summary>
        /// Bit mask register BMR (milestone 5): D,BMR (1524B) loads a bit NUMBER,
        /// A,BMR (440B) / B,BMR (240B) read the DECODED one-hot mask
        /// (Appendix A "DECODED BMR BIT"). The trap sorter uses it to clear the
        /// serviced S2 trap bit (011364/011367: BMR := trap code, S2 &amp;= ~BMR).
        /// Stored as the raw number; the 5-bit truncation happens at read
        /// (INFERRED - the trap codes are 40B+bit so only the low 5 bits can
        /// select the S2 bit the sorter must clear).
        /// </summary>
        public uint Bmr;

        /// <summary>
        /// The SHC shift-count register (milestone 13). Loaded by <c>D,SHC</c>
        /// (DSEL 1520B, Appendix A row 533 "SHIFT COUNT REGISTER"), read back
        /// by <c>A,XD,SHC</c> (ASEL 723B, row 171), and consumed by the ARITH
        /// shifts when the <c>SHCFR</c> modifier (bit 131, row 699 "SHIFT
        /// COUNT FROM SH COUNT RG") is set - the shift count then comes from
        /// SHC instead of the short argument. The GETBF/PUTBF bit-field
        /// bodies are the only users in CONT-STORE-10611: GETBF's 001520B
        /// loads <c>SHC := 0 - position</c> (negative = shift right) and
        /// 001521B shifts the source with <c>SHCFR EX,SHL</c>; PUTBF's
        /// 001530B loads <c>SHC := position</c> and 001531B/001534B shift the
        /// mask/value left. Stored as the full 32-bit ALU result and consumed
        /// as a SIGNED count (the ND shift convention) - the register's real
        /// hardware width is not documented (INFERRED item 80; only small
        /// signed counts are ever loaded).
        /// </summary>
        public uint Shc;

        /// <summary>
        /// Memory modus register MMOD (milestone 5): now a REAL latch - the trap
        /// prelude reads it back for read-modify-writes (011343 <c>MMOD |= BM#5</c>
        /// / 011345 <c>MMOD &amp;= ~BM#5</c> via A,XD,MMOD 704B).
        /// <para>CORRECTED 2026-09-28 (plan item 3D.7). This used to say "the MODE ITSELF has no
        /// behavioral model (addressing stays physical)". Both halves are now false: <b>bit 0</b> is
        /// read as the data-side ALT default area (<c>DataAltDefault</c>), <b>bit 1</b> is AIMMOD on
        /// the instruction side, and <b>bit 5</b> steers the I-walker's probe - and addressing is not
        /// physical, since operand accesses go through the MMS channels.</para>
        /// </summary>
        public uint Mmod;

        /// <summary>
        /// The IMM - the instruction-side memory-management channel (milestone 6:
        /// 5013 board model - PROCC/DOMR/CSEG, scratch file, IMSTS, ILADDR, the
        /// instruction TSB). See <see cref="MmsChannel"/>.
        /// </summary>
        public readonly MmsChannel Imm = new MmsChannel(true);

        /// <summary>
        /// The DMM - the data-side memory-management channel (5012 board model:
        /// DPROCC/DDOMR/DCSEG, scratch file, DMSTS, DLADDR, the data TSB).
        /// </summary>
        public readonly MmsChannel Dmm = new MmsChannel(false);

        /// <summary>
        /// The engine's prefetch processor (milestone 8): the prefetch-driven
        /// test conditions (COND,ENTER / COND,CONOP / COND,DATOP - the CALL/ENTS
        /// handshake) are evaluated live through this reference. Wired by the
        /// <see cref="CpuND500UC"/> constructor.
        /// </summary>
        public Prefetch500? Prefetch;

        /// <summary>
        /// The external ARITH unit (milestone 7): float add/sub/mul/divide
        /// pipeline, converts, and the float status the ST,SAVF composite and
        /// the COND,MDZ/MFO/MFU/MFUFO conditions read. See <see cref="ExtArith"/>.
        /// </summary>
        public readonly ExtArith Fpu = new ExtArith();

        /// <summary>
        /// TRAPINF - the 5010 trap board's trap information register (A,XD,TRAPINF
        /// = 706B, Appendix A "TRAP INFORMATION"). Milestone 6: bits 1 and 4 are COMPUTED
        /// from the MM channel lock state.
        /// <para>
        /// Bit 0 = EOP: the trapped word had PRF,EOP. 5109 sheet 6 (22G) gives the bits from 0: EOP,
        /// SWR (a write), IGNTR, SALT, PEOP (the word after has EOP), LOOP, EXT, ATDLY. This
        /// bit was "data trap pending" here until 2026-12-30, a guess, and it made the undo of
        /// the index steps (011132B, 012067B) skip every read that failed inside an instruction.
        /// Still a guess: bit 4 = instruction trap pending, where the drawing has PEOP. Bits 2, 3, 5, 6
        /// and 7 are not built and read 0.
        /// </para>
        /// <para>
        /// Bit 1 = the DMM lock came from a WRITE access (T2.1, 2026-09-19). Three
        /// readers: the 46B record's composed status (TRAPINF&lt;&lt;8 | subtype - the
        /// swapper tests message bit 9 as "write fault" before it asks for LALLOPAGE),
        /// the sorter at 011045/011046 (a write fault takes 011102, whose 011103
        /// loads the restart address from SP), and the walker at 012067/012070 (a
        /// write fault runs the INDXC roll-back 012057-012066). The 2026-09-18
        /// attempt at this bit broke 11 package tests only because SP was never
        /// latched, so the 011103 restart went to P = 0; with SP modelled (see
        /// Prefetch500) the whole suite passes.
        /// </para>
        /// </summary>
        /// <remarks>
        /// <para><b>COMPUTED, WHERE THE REAL TRAPINF IS A LATCH ON THE 5010 - checked 2026-09-28,
        /// plan item 3D.6, and equivalent on every path in this control store.</b></para>
        /// <para>The worry is that deriving it from the channel lock lets an unlock retroactively
        /// change what a reader sees. Tracing the window says that cannot happen here:</para>
        /// <para><c>Locked</c> is <c>(Sts &amp; StsMwtr) != 0</c>, and <c>Sts</c> is mutated in exactly
        /// three places - <c>Reset</c>, <c>LatchFault</c> (which always sets MWTR) and <c>Unlock</c>,
        /// which runs ONLY from <c>Con1Write</c> with bit 4 set. So the fault state persists from the
        /// latch until the microcode explicitly unlocks, which is itself a latch's behaviour.</para>
        /// <para>All fourteen microwords that read <c>A,XD,TRAPINF</c> run BEFORE that unlock: the
        /// sorter arms 011025-011132, and the two walker heads 012067 (data, testing bit 1 for the
        /// INDXC roll-back) and 012207 (instruction). The CON1 unlock is late in the walker, after
        /// every one of them.</para>
        /// <para><b>What a real latch would still do differently:</b> retain the value PAST the
        /// unlock until separately cleared. Here it drops to 0 the moment MWTR clears. Nothing reads
        /// it there today, so this is latent - but a new post-unlock reader would silently get 0
        /// where the hardware has a value, and that is the case to watch for.</para>
        /// </remarks>
        public uint TrapInf => (TrappedAtEop ? 1u : 0u) | (Dmm.Locked && Dmm.FaultWasWrite ? 1u << 1 : 0u)
            | (Imm.Locked ? 1u << 4 : 0u);

        /// <summary>The word that a trap came after had PRF,EOP; kept from the trap until the next one.</summary>
        public bool TrappedAtEop;

        /// <summary>The last word executed had PRF,EOP.</summary>
        public bool LastWordHadEop;

        /// <summary>
        /// The word that just ran has a sample point: PRF,EOP or PRF,ISAMP. Only after such a word can a trap that a program can switch off, or a
        /// request from outside, take the next word (5109 sheet 5, SMP).
        /// </summary>
        public bool LastWordSampled;

        /// <summary>
        /// PSTAT - the 5018 "PREFETCH STATUS" register (A,XD,PSTAT = 725B,
        /// Appendix A row 167). Milestone 9: a plain latch reading 0 - the
        /// MON-call writer tests bit 1 at 010506B and 0 routes the carved
        /// normal path. INFERRED default (nothing on the executed paths
        /// writes it); the other polarity's arms stay uncarved.
        /// </summary>
        public uint Pstat;

        /// <summary>
        /// The NPC-style latch behind AD,ILC (ASEL 666B, "instruction look-ahead
        /// counter" as an address DESTINATION): captures the same-word
        /// address-arithmetic output. The instruction walker's probe idiom
        /// (012272-012275: DP := fault ILADDR, AD,ILC PASSAA, then MEM,RD1 under
        /// MMOD bit 5) presents THIS address to the IMM so the coming D,ITSB
        /// write lands on the right TSB slot. Milestone 6 upgrade from counted
        /// no-op; the prefetch itself still re-syncs from P at PRF,START/EOP.
        /// </summary>
        public uint IlcLatch;

        /// <summary>
        /// The NPC latch behind the AD,NPC / AD,PC pair (milestone 5): AD,NPC
        /// (ASEL 662B, "DEST IS NEXT PROGRAM COUNTER") captures the same-word
        /// address-arithmetic output; AD,PC (703B, "DEST IS PROGRAM COUNTER")
        /// transfers it into P. Pinned by the context-load P slot (010423 DP :=
        /// ctx.P -&gt; 010460 <c>AD,NPC PASSAA</c> -&gt; 010461 <c>AD,PC</c>): the
        /// started program only fetches from the context P if this two-step
        /// routing lands it in P. INFERRED mechanism, end-state pinned.
        /// </summary>
        public uint NpcLatch;

        /// <summary>
        /// The float bus's B-LEAST latch behind MV,DTOXBL ("MEM DBUS TO FL
        /// BBUS LEAST SG", MVBUS code 1 - milestone 14): a memory read with
        /// the move-bus code parks its data here, and a following DOUBLE
        /// external op with an ORB'ed B side takes B = (ORB most, this
        /// least) - the D operand staging idiom (000051B/000055B/000061B/
        /// 000067B and D DIV3's 001323B). INFERRED home, pinned by the D
        /// DIV3 host-math oracle.
        /// </summary>
        public uint XblLatch;

        // (The milestone-5 IscrfLatch/DscrfLatch write-through latches are GONE:
        // milestone 6 upgraded the scratch files to the real addressed 16-slot
        // model with post-increment - NEC-01 §3.17.8.1 - inside MmsChannel. The
        // start-path handshake 012350-012355 works as a slot SCAN on that model,
        // and the TSB-miss walker REQUIRES addressed slots: slot 0 = the PROCC
        // restore image, slot 5 = the capability copy. INFERRED item 27 retired.)

        /// <summary>
        /// Destination-write counters indexed by the 10-bit DSEL code. Every write
        /// increments its slot, including the external-unit no-ops - this is the
        /// milestone-1 "trace counter" for cache/TSB/prefetch/interface strobes
        /// (e.g. DselWrites[0o1555] = UNLOCK count, DselWrites[0o1445] = DCLCACH).
        /// </summary>
        public readonly long[] DselWrites = new long[1024];

        /// <summary>
        /// Number of external-unit operations seen (EXACT/XRES words).
        /// <para>CORRECTED 2026-09-28 (plan item 3D.7): this used to say the external
        /// float/BCD/shift unit "is a no-op in milestone 1: an XRES word delivers 0". The float unit
        /// has been real since milestone 7 - see ExtArith. What IS still unmodelled is narrower: the
        /// DOUBLE and BCD EXUNIT paths and a handful of EXFUNC codes, and those REFUSE rather than
        /// delivering 0.</para>
        /// </summary>
        public long ExternalUnitOps;

        /// <summary>
        /// Number of external/XD status-register source reads answered with 0
        /// (DSTS1/ISTS1/ICINHLL/DCINHLL/IZPA/DZPA - the "cache clear active" and
        /// "TSB clear active" polls all read as idle).
        /// </summary>
        public long ExternalSourceReads;

        /// <summary>
        /// Number of words carrying a WAIT field (all waits complete instantly in
        /// milestone 1 - there is nothing asynchronous to wait for).
        /// </summary>
        public long WaitOps;

        /// <summary>
        /// Number of words carrying a PRF prefetch command (the prefetch processor is
        /// not modeled in milestone 1).
        /// </summary>
        public long PrefetchOps;

        /// <summary>
        /// Number of ST,SAVA main-status saves seen. REAL since milestone 3a: each
        /// save also writes the micro flags into the S1 data-status bits (Z/C/S/O)
        /// and clears the remaining data-status group. The counter stays for the
        /// milestone-1/2 trace assertions.
        /// </summary>
        public long StatusSaves;

        /// <summary>
        /// Number of IADJ index-counter adjusts seen.
        /// </summary>
        public long IndexAdjusts;

        /// <summary>
        /// Number of address-arithmetic activations seen (AACTL nonzero). The EA1/EA2
        /// latches are not modeled in milestone 1 - the init path computes no
        /// effective addresses that anything consumes.
        /// </summary>
        public long AddressArithmeticOps;

        /// <summary>
        /// Number of MVBUS move-bus operations seen.
        /// <para>CORRECTED 2026-09-28 (plan item 3D.7): "(not modeled)" is stale - the MVBUS field is
        /// decoded and acted on, MV,DTODP among others.</para>
        /// </summary>
        public long MoveBusOps;

        /// <summary>
        /// Number of MEMRQ memory reads executed (milestone 3b - the memory channel
        /// is REAL: reads latch <see cref="MemData"/>).
        /// </summary>
        public long MemoryReads;

        /// <summary>
        /// Number of MEMRQ memory writes executed.
        /// </summary>
        public long MemoryWrites;

        /// <summary>
        /// Number of memory requests SKIPPED because C,MEM tested false (guide §9.4:
        /// a conditional memory reference is only generated when the selected
        /// condition is true).
        /// </summary>
        public long MemoryRequestsSkipped;

        /// <summary>
        /// Number of memory requests carrying ALTMOD ("select APT/PTI according to
        /// first operand" - Appendix A "SELECT BIT 1 IN MEMORY MODUS"). REAL since
        /// milestone 6b: an ALTMOD request consults MMOD bit 1 (instead of the
        /// default bit 0) to choose ALT-mode translation through the alternative
        /// domain (ADOM). No word in CONT-STORE-10611 carries the bit - pinned by
        /// synthetic-word tests (INFERRED item 42).
        /// </summary>
        public long AltModRequests;

        /// <summary>
        /// Number of traps taken: the trap gate redirected the microprogram counter to the
        /// trap entry 000627B (which is <c>JMP 011022</c>, the micro-trap sorter).
        /// </summary>
        public long TrapForces;

        /// <summary>
        /// Number of ORMEM requests redirected to a REGISTER destination (a store
        /// instruction whose general operand is register-mode: `W1 =: W2` - the
        /// manual: "If the destination is a register, the instruction has the same
        /// effect as a load destination register").
        /// </summary>
        public long OrMemRegisterRedirects;
    }
}
