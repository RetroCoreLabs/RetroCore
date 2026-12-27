//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// The ND-5000 register files and status flags visible to the microprogram.
    /// </summary>
    /// <remarks>
    /// <para><b>WRF</b></para>
    /// The Working Register File holds the 24 registers addressable as both A operand
    /// (group ALU, registers 0-23) and B operand (same order, values 0-23):
    /// X1-X4, A1-A4, SC1-SC4, E1-E4, SC5-SC7, SC10, SC11-SC14 — indexed by
    /// <see cref="Wrf"/> in exactly that encoding order (microcode-5000-def.json).
    /// <para><b>SRF</b></para>
    /// The Scratch Register File is 4K x 32 bits (ND-05.020.01 chapter 9), addressed
    /// directly as SRF0-SRF17 (octal, cells 0-15) or indirectly via <see cref="Rfa1"/> /
    /// <see cref="Rfa2"/> with the RF1D/RF2D post-decrement variants. The mailbox
    /// communication block lives at SRF addresses 0o2000-0o2025.
    /// <para><b>Status</b></para>
    /// Micro-status flags (MZRO/MSGN/MCRY/MOVFL) update on every ALU operation and feed
    /// the COND,M* test conditions; main-status equivalents are latched by the ST,SAV*
    /// status operations. Flag storage follows the branch-free convention: nonzero = set.
    /// All fields are public per the CPU hot-path rules.
    /// </remarks>
    public sealed class Registers
    {
        /// <summary>
        /// WRF register count (X1..SC14 in encoding order).
        /// </summary>
        public const int WrfCount = 24;

        /// <summary>
        /// SRF cell count (4K x 32-bit).
        /// </summary>
        public const int SrfCount = 4096;

        /// <summary>
        /// The Working Register File in A/B-operand encoding order:
        /// 0-3 X1-X4, 4-7 A1-A4, 8-11 SC1-SC4, 12-15 E1-E4, 16-19 SC5-SC7+SC10,
        /// 20-23 SC11-SC14.
        /// </summary>
        public readonly uint[] Wrf = new uint[WrfCount];

        /// <summary>
        /// The Scratch Register File (4096 x 32-bit).
        /// </summary>
        public readonly uint[] Srf = new uint[SrfCount];

        /// <summary>
        /// The Q register (shift/multiply/divide support).
        /// </summary>
        public uint Q;

        /// <summary>
        /// The DATA register (memory data input, WRF group value 24 as A operand).
        /// </summary>
        public uint Data;

        /// <summary>
        /// The Instruction-Read-Latch (IRL): the word last read from instruction memory by
        /// A,IMM,MEM, read back on the A-bus via A,SPEC,IRL (mnemonics.md:359 "A-BUS IS
        /// INSTR.-READ-LATCH"). The IMEMRD copy path latches here at 015423 and drains it to
        /// the destination at 015425.
        /// </summary>
        public uint Irl;

        /// <summary>
        /// The Memory-Input-Buffer (MIB): the data latch for instruction-memory writes. Loading
        /// it via D,SPEC,MIB commits the write to instruction memory at IMM,LA (the IMEMWR store
        /// path, 015514). Held for symmetry with <see cref="Irl"/>.
        /// </summary>
        public uint Mib;

        /// <summary>
        /// The loop counter (LC), decremented by LC_DECR; COND,LCZ tests zero.
        /// </summary>
        public uint Lc;

        /// <summary>
        /// F-bus LC-load deferral (ND-05.020.01 §9.14, line 8555): "when LC is loaded from the
        /// F-bus, the value is clocked into the register at the END of the F-cycle, due to the
        /// delay on the F-bus. A decremented value, on the other hand, is clocked in at the
        /// BEGINNING of an F-cycle." So an explicit D,LC load becomes visible to A/B-level LC reads
        /// (B,LC / A,BMLC / COND,LCZ) strictly LATER than a decrement. This flat microword model
        /// runs one word per Tick with no I/M/A/F overlap, so it would otherwise commit a D,LC
        /// immediately; that breaks getbf, whose GET_BIT_F mask word (@003437 A,BMLC) and range
        /// check (@003356 B,LC) must both still read the PRE-load LC (bitNo+fieldSize from @000477),
        /// while the very next word (@003441) reads the newly-loaded shift count (bitNo).
        ///
        /// <para>We model the F-bus as a shift-register PIPELINE of depth <see cref="LcLoadLatency"/>:
        /// a D,LC inserts its value at the input stage; each Tick advances the pipeline and the value
        /// falling out the end commits into <see cref="Lc"/>. A pipeline (not a single latch) is
        /// required because getbf keeps TWO loads in flight at once - @000477 (bitNo+fieldSize) and
        /// @003355 (bitNo) are only two words apart, closer than the 3-word latency, so a single slot
        /// would lose the first. LCDECR stays immediate (writes <see cref="Lc"/> directly); a pending
        /// F-bus load committing later overwrites any intervening decrement, matching the hardware
        /// (end-of-F load wins over a begin-of-F decrement, §9.14).</para>
        /// </summary>
        public readonly uint[] LcLoadPipe = new uint[LcLoadLatency];

        /// <summary>Per-stage valid bits for <see cref="LcLoadPipe"/> (bit i set = stage i holds a pending load). 0 = pipeline empty (hot-path fast exit).</summary>
        public int LcLoadPipeValid;

        /// <summary>
        /// A,BMLC bit-mask "pre-decrement" compensation (ND-05.020.01 §9.14, line 8555). The bit-mask
        /// generator presents 1&lt;&lt;LC, but the A-cycle that reads it runs BEFORE the PREVIOUS word's
        /// LCDECR is clocked ("a decremented value is clocked in at the BEGINNING of a later F-cycle").
        /// So in the word immediately after an LCDECR the mask still reflects the PRE-decrement bit. The
        /// LC counter itself stays immediate (B,LC / COND,LCZ and the divide + shift loops are
        /// unchanged); only the mask read compensates, and ONLY when the previous word decremented -
        /// which is why loads (getbf/getbi/clebi/putbf, no LCDECR near their A,BMLC) are unaffected. An
        /// earlier attempt that delayed the mask for EVERY word regressed ~197 bitfield vectors; this
        /// narrow "add back a just-clocked decrement" form fixes sqrt without touching bitfield.
        ///
        /// <para>Needed by the native-float non-restoring SQUARE ROOT: its RESTORE step (SQRTF_11
        /// @020414 / SQRTF_21 @020417 + the SQRTD_* twins) does <c>SC5 += A,BMLC</c> in the word right
        /// after the SC2-shift word carrying LCDECR (@020412/@020415), and the restore belongs to the
        /// CURRENT iteration's bit = 1&lt;&lt;LC_pre-decrement. Without the compensation the mask used
        /// 1&lt;&lt;(LC-1) and the root came out short by one bit (sqrt(4.0) returned 0xC0700000 instead of
        /// 0x40800000). <see cref="LcDecrPrevWord"/> is 1 during a word when the immediately-preceding
        /// word carried LCDECR; A,BMLC then reads 1&lt;&lt;(LC + LcDecrPrevWord). [SQRTF bit-mask timing fix
        /// 2026-07-30]</para>
        /// </summary>
        public int LcDecrPrevWord;

        /// <summary>
        /// Control-store address of the microword currently executing, mirrored from
        /// <c>CpuState.Mpc</c> at the top of each Tick. Exists so the <see cref="OperandRouter"/>
        /// (which only sees this register file) can scope conventions by CS range. Its original
        /// user was the DIVD E=high ISLAND (CS 1358-1376), removed 2026-08-09 when DIVD migrated
        /// to the engine-wide An=HIGH/En=LOW order (see CpuND5000UC.OrOperandBank) - kept because
        /// CS-scoped routing decisions in the router remain the established island technique.
        /// [double-store second half 2026-08-08; DIVD A=high migration 2026-08-09]
        /// </summary>
        public int CurrentCs;

        /// <summary>
        /// Floating OVERFLOW trap-condition latch (ST bit 14, FO) - set when an AAP float/double
        /// op's result exceeds the ND exponent range (the result itself saturates to max, per the
        /// manual's FO description). Sticky per macro instruction: set at AAP compute, cleared at
        /// instruction dispatch, so a MULAD whose multiply overflows still reports FO after the
        /// add. The corpus trap contract (expectedTrap=FloatException) asserts this bit.
        /// [FO/FU trap bits 2026-08-08]
        /// </summary>
        public int Fo;

        /// <summary>
        /// Floating UNDERFLOW trap-condition latch (ST bit 13, FU) - the result flushed to zero.
        /// Same lifetime as <see cref="Fo"/>.
        /// </summary>
        public int Fu;

        /// <summary>Set by LCDECR in the current word; rotated into <see cref="LcDecrPrevWord"/> at the next Tick start. See <see cref="LcDecrPrevWord"/>.</summary>
        public int LcDecrThisWord;

        /// <summary>
        /// F-bus LC-load visibility latency in microwords. Calibrated from getbf's GET_BIT_F loop:
        /// the D,LC at @003355 must stay invisible through @003356 (range check, B,LC) and @003437
        /// (mask, A,BMLC) but be visible at @003441 (shift-count, COND,LCZ) - i.e. the 3rd word after
        /// the load. The manuals fix the MECHANISM (§9.14 end-of-F-cycle load) but not the exact word
        /// count; 3 is the value the microcode requires for correct extraction.
        /// </summary>
        public const int LcLoadLatency = 3;

        /// <summary>
        /// PABABM - the "A-level bit-address bit-mask pipelined" latch (ND-05.020.01 §9.13 "Bit
        /// Mask Generator", @8489). It is the 5-bit bit NUMBER that the Bit Mask Generator turns
        /// into the single-bit A-operand mask <c>A,PXBM</c> (A_OP 62) = <c>1 &lt;&lt; PABABM</c>.
        /// <para>
        /// It is used to address ONE bit inside a byte read into the LSByte of a WRF register:
        /// the READ ADACT word loads the byte, and the very next microword ANDs it with A,PXBM to
        /// isolate the bit (e.g. LOADBI 000203 then 000204 <c>ALU,AND A,PXBM B,SC5</c>; likewise
        /// STORE_BI/MOVE_BI/COMP_BI/TEST_BI/AND_BI/OR_BI/XOR_BI/SET1_BI/SWAPBI/RDUSBI).
        /// </para>
        /// <para>
        /// Manual §9.13 rule (VERIFIED against the functional CpuND500 answer key, which generated
        /// the golden vectors - <c>CpuND500.Fetch.cs:312-315</c> + <c>InstructionHelpers.cs:531</c>
        /// read <c>(byte &gt;&gt; BitPosition) &amp; 1</c>): BABM is ZERO except when the operand's
        /// address mode is INDEXED with scaling factor p = 1/8. In that indexed case
        /// BABM = the INVERTED three least-significant bits of the selected X-register,
        /// <c>(~XSEN(0-2)) &amp; 7 == 7 - (Xindex &amp; 7)</c> (big-endian: bits count from the MSB).
        /// The two sources agree exactly (CpuND500 sets BitPosition only when IsPostIndexed, else 0).
        /// </para>
        /// Loaded only at ADACT (§9.13; the "not a return from a descriptor hardware branch"
        /// qualifier is [OPEN] - descriptor hardware branches are not modelled).
        /// </summary>
        public uint Pababm;

        /// <summary>
        /// The index counter (IXC), incremented by IXC_INCR.
        /// </summary>
        public uint Ixc;

        /// <summary>
        /// SRF indirect address register 1 (selects the cell read/written via RF1/RF1D).
        /// </summary>
        public uint Rfa1;
        /// <summary>
        /// Pipelined snapshot of <see cref="Rfa1"/> as COND,RF1OCT sees it. A,RF1D/D,RF1D
        /// post-decrement the RF address, and the octet test reads the value from BEFORE the
        /// previous word's auto-decrement - the same one-word delay the X registers already use
        /// for address generation. See the CpuND5000UC update site.
        /// </summary>
        public uint Rfa1Cond;
        /// <summary>The same pipelined snapshot of <see cref="Rfa2"/>, for COND,RF2OCT.</summary>
        public uint Rfa2Cond;


        /// <summary>
        /// SRF indirect address register 2 (RF2/RF2D).
        /// </summary>
        public uint Rfa2;

        /// <summary>
        /// Set for the microword currently being evaluated when it is the loop-back word of a
        /// loop whose break runs a COMPLETE extra iteration through the two EXCYC sneak cycles -
        /// the shape where EXCYC1 is the loop body and EXCYC2 is this word itself.
        /// </summary>
        /// <remarks>
        /// ND-05.022.1 line 1108: EXCYC1 and EXCYC2 are the two instructions already in the
        /// pipeline when the condition becomes valid, and line 1120 rule 2 runs both at all
        /// pipeline levels when the conditional word and EXCYC1 both set EXUC. So the loop's own
        /// exit test was sampled a full iteration before the machine stops iterating. This flat
        /// one-word-per-Tick model samples it with CURRENT values, so a loop of this shape has to
        /// stop counting one pass earlier and let the two sneak cycles run the last one - see the
        /// COND,LCZ / COND,AQSLZ cases in Conditions.
        /// <para>Measured 2026-09-21: without it every D divide came out exactly twice the correct
        /// value (26 quotient bits in DIV_64 pass 1 where the answer needs 25), and the integer
        /// divide doubled too (DivWord_SignMatrix expected 6, got 13). With it, 24 of 24 random D
        /// divides are bit-exact against the correctly rounded quotient.</para>
        /// </remarks>
        public bool LoopBreakRunsFullExtraPass;

        /// <summary>
        /// The MIC vector register (JMPREL vectored dispatch, e.g. the MICFU table).
        /// </summary>
        public uint MicVect;

        /// <summary>
        /// The MIC trap enable register.
        /// </summary>
        public uint MicTe;

        /// <summary>
        /// The MIC status register.
        /// </summary>
        public uint MicSts;

        /// <summary>
        /// The MIC 32-bit free-running counter (A,MIC,CNT32 / D,MIC,CNT32). The boot
        /// sequence (INIT_ND5000, CS 014520) clears it; modeled as a plain register.
        /// </summary>
        public uint MicCnt32;

        /// <summary>
        /// The MIC internal status register MISTS (A,MIC,MISTS / D,MIC,MISTS). Boot's
        /// INIT_CLRSTS (CS 014614) loads it with 0xFF; modeled as a plain register.
        /// </summary>
        public uint MicMists;

        /// <summary>
        /// The ALU status register (A,ALU,STS). This is the ONE status register of the
        /// real ND-5000: the macro-visible data-status flags are bits of THIS word, not
        /// separate booleans. <see cref="Zro"/> (bit 5), <see cref="Cry"/> (bit 6),
        /// <see cref="Sgn"/> (bit 7), <see cref="K"/> (bit 8) and <see cref="Ovfl"/>
        /// (bit 9) are views onto it, so ST,SAVA/SAVM/SAVC write through to AluSts and a
        /// later A,ALU,STS reads back what they saved. Bits outside those five (for
        /// example DZ, bit 12) are carried unchanged.
        /// </summary>
        public uint AluSts;

        /// <summary>
        /// The ALU trap enable register.
        /// </summary>
        public uint AluTe;

        /// <summary>
        /// The K flag (status field ops K,ONE / K,ZRO / K,1IFZ; tested by COND,K).
        /// Nonzero = set.
        /// </summary>
        public int K
        {
            get => (int)((AluSts >> 8) & 1);
            set { if (value != 0) { AluSts |= 1u << 8; } else { AluSts &= ~(1u << 8); } }
        }

        /// <summary>
        /// Micro-status zero flag from the last ALU operation (COND,MZRO). Nonzero = result was zero.
        /// </summary>
        public int MZro;

        /// <summary>
        /// Micro-status sign flag from the last ALU operation (COND,MSGN). Nonzero = negative.
        /// </summary>
        public int MSgn;

        /// <summary>
        /// RAW bit-31 sign of the last ALU output BEFORE datatype width-masking - the FBUS(31)
        /// signal. <see cref="MSgn"/> samples the DATATYPE sign bit (bit 7 for TYP,BY, bit 15
        /// for TYP,HW), which the status saves and the signed-compare composites need; the
        /// explicit COND,MSGN test reads THIS raw bit instead. Proof case: BYCONV's sign-mask
        /// select @01535 tests COND,MSGN one word after the TYP,BY byte extract @01534 - with
        /// the byte-masked sign (0xAB bit 7 = 1) it ORs the 0xFFFFFF00 sign mask into a byte
        /// whose 32-bit value is positive, storing 0xFFFFFFAB where the canonical functional
        /// register write (InstructionHelpers.WriteRegisterValue: BY register writes zero-fill)
        /// and the conformance corpus give 0x000000AB. For 32-bit types the two flags are
        /// identical. [byconv width sign 2026-08-08]
        /// </summary>
        public int MSgnRaw;

        /// <summary>
        /// Micro-status carry flag from the last ALU operation (COND,MCRY). Nonzero = carry out.
        /// </summary>
        public int MCry;

        /// <summary>
        /// Micro-status overflow flag from the last ALU operation (COND,MOVFL). Nonzero = overflow.
        /// Always the FULL 32-bit signed overflow (bit 31), regardless of DATATYPE width - the
        /// internal microcode loops that read COND,MOVFL at sub-word width depend on this 32-bit
        /// value; do NOT narrow it (doing so breaks byte/half loop-termination and hangs). The
        /// width-correct overflow for the macro-visible "true comparison" lives in
        /// <see cref="MOvflWidth"/> instead.
        /// </summary>
        public int MOvfl;

        /// <summary>
        /// Width-correct signed-overflow flag from the last ALU op: the overflow taken at the
        /// DATATYPE sign bit (byte = bit 7, half = bit 15, word/float = bit 31), NOT always bit 31
        /// like <see cref="MOvfl"/>. This is the value the ND-500 "true comparison" needs: for a
        /// BY/H COMP at the sign boundary (0x80 / 0x8000) the corrected sign S = MSgn XOR overflow
        /// must use the sub-word overflow to agree with the functional CpuND500's DetectSubOverflow.
        /// Consumed ONLY by ST,SAVC (the compare-specific status save) so the sub-word compare fix
        /// cannot disturb the 32-bit <see cref="MOvfl"/> that internal microloops read.
        /// </summary>
        public int MOvflWidth;

        /// <summary>
        /// Width-correct CARRY-out from the last ALU op: the carry out of the DATATYPE top bit
        /// (byte = out of bit 7, half = out of bit 15, word/float = the 32-bit carry), NOT always the
        /// 32-bit carry like <see cref="MCry"/>. The macro-visible C for sub-word ADD/SUB needs this:
        /// e.g. BY 0x05 + 0xFE overflows the BYTE (C=1) but not 32 bits (MCry=0). Consumed by ST,SAVA
        /// so internal microloops that read the 32-bit <see cref="MCry"/> are unaffected.
        /// </summary>
        public int MCryWidth;

        /// <summary>
        /// Divide-step sign latch: the sign (MSB) of the ADDER output BEFORE the left shift, set
        /// by the doubling ALU ops <c>ALU,A-B,*2</c> / <c>ALU,A+B,*2</c> (cases 11/15).
        /// </summary>
        /// <remarks>
        /// The non-restoring divide loop (DIVINTLO @024144-024145) decides subtract-vs-add for the
        /// NEXT step from the SIGN of the current partial remainder. But those ALU ops force
        /// FBUS(00)=0 with a left shift, so the normal <see cref="MSgn"/> (taken from the shifted
        /// result, i.e. bit 30 of the adder output) is NOT the remainder's true sign - it is off by
        /// one bit. The real hardware's divide condition reads the adder MSB before the shifter;
        /// this latch reproduces that. <c>COND,AQSLZ</c> reads it. Grade [D from divide-loop
        /// structure + Alu shift semantics] - validated by executing the real DIV routine, not by
        /// a hardware trace of the flag itself.
        /// </remarks>
        public int DivStepSign;

        /// <summary>
        /// The M31 latch: "MSB of F latched into a 1-bit register" (ND-05.020.01:8381), holding
        /// the F-bus adder MSB from the PREVIOUS microword. It is the serial input to the divide
        /// shift and one of the three inputs to the DIVR quotient-bit gate.
        /// </summary>
        /// <remarks>
        /// In the two-word divide loop (@024144 shifts the dividend in SC10, @024145 shifts the
        /// remainder in SC1 and the quotient in Q), M31 carries the dividend bit shifted out by
        /// @024144 across into @024145, where it is injected into the remainder's FBUS(00) (the
        /// 64-bit divide shift link) and combined into DIVR. Because it is the PREVIOUS word's
        /// value, it is read at the start of a word and refreshed from <see cref="DivStepSign"/>
        /// at the end. Grade [V from ND-05.020.01 Table 33 + :8381].
        /// </remarks>
        public int DivM31;

        /// <summary>
        /// Main-status Z flag (COND,ZRO), latched from micro-status by ST,SAV* operations.
        /// </summary>
        public int Zro
        {
            get => (int)((AluSts >> 5) & 1);
            set { if (value != 0) { AluSts |= 1u << 5; } else { AluSts &= ~(1u << 5); } }
        }

        /// <summary>
        /// Main-status sign flag (COND,SGN).
        /// </summary>
        public int Sgn
        {
            get => (int)((AluSts >> 7) & 1);
            set { if (value != 0) { AluSts |= 1u << 7; } else { AluSts &= ~(1u << 7); } }
        }

        /// <summary>
        /// Main-status carry flag (COND,CRY; CRY,C carry-in source).
        /// </summary>
        public int Cry
        {
            get => (int)((AluSts >> 6) & 1);
            set { if (value != 0) { AluSts |= 1u << 6; } else { AluSts &= ~(1u << 6); } }
        }

        /// <summary>
        /// Main-status overflow flag (COND,OVFL).
        /// </summary>
        public int Ovfl
        {
            get => (int)((AluSts >> 9) & 1);
            set { if (value != 0) { AluSts |= 1u << 9; } else { AluSts &= ~(1u << 9); } }
        }

        /// <summary>
        /// Saved condition 1 (written by CSAVE, tested by COND,SAVC1). Nonzero = true.
        /// </summary>
        public int SavedCond1;

        /// <summary>
        /// Saved condition 2 (the previous CSAVE value, tested by COND,SAVC2).
        /// </summary>
        public int SavedCond2;

        /// <summary>
        /// OCA operand kind: 0 = none decoded, 1 = register, 2 = constant, 3 = memory.
        /// </summary>
        public int OcaKind;

        /// <summary>
        /// Kind of the operand MOST RECENTLY decoded, using the same encoding as
        /// <see cref="OcaKind"/>. Unlike <see cref="OcaKind"/> this is NOT cleared when the
        /// operand stream advances, so the operand-kind conditions (COND,DATOP, COND,CONOP and
        /// TESTOBJ 38) can still see it one word later - the documented one-word condition
        /// delay. [swapper bmove hang 2026-07-26]
        /// </summary>
        public int LastOperandKind;

        /// <summary>
        /// <see cref="LastOperandKind"/> as it stood at the START of the current microword -
        /// i.e. BEFORE this word's own OCA memory phase could decode the NEXT operand. This is
        /// the value the operand-kind conditions read, which is what makes them obey the
        /// one-word condition delay. [swapper bmove hang 2026-07-26]
        /// </summary>
        public int CondOperandKind;

        /// <summary>
        /// OCA register number (0-3 for R1-R4) when <see cref="OcaKind"/> is register.
        /// </summary>
        public int OcaReg;

        /// <summary>
        /// OCA constant value when <see cref="OcaKind"/> is constant. For a DOUBLE constant
        /// (specifier 0xCC, 8 data bytes) this is the HIGH word and <see cref="OcaConstLo"/> the
        /// low one - so every consumer that only ever needed 32 bits keeps reading this field.
        /// This field and <see cref="OcaConstLo"/> are the hardware's AC (address cache) and OC.DP
        /// (operand cache, data part) latches for a constant operand: ND-05.020.01 line 6344 sends
        /// the high 4 bytes of a constant "to DAC and AC" and the low 4 bytes "placed in the operand
        /// cache (OC)". The only microwords of the B30 image that WRITE AC or OC.DP are the constant
        /// mismatch routines CMIS_I_SF, CMIS_I_DF and CMIS_F_DF (D,SPEC,AC / D,SPEC,OC,DP), so those
        /// destinations write these two fields.
        /// </summary>
        public uint OcaConst;

        /// <summary>
        /// The LOW word of a DOUBLE constant operand (specifier 0xCC, ND-500 Reference Manual
        /// "constant :D" = 0CCH); 0 for every narrower constant, whose value is entirely in
        /// <see cref="OcaConst"/>. [B31, 2026-09-27]
        /// </summary>
        public uint OcaConstLo;

        /// <summary>
        /// The FORM of the constant operand the IDU last decoded: 0 = not a constant specifier (or a
        /// bare direct operand), 1 = :S (6-bit short), 2 = :B, 3 = :H, 4 = :W / :F (the same address
        /// code 0CFH, ND-05.009.4 8.12), 5 = :D. The IDU compares this with the instruction's data
        /// type to decide whether the constant needs converting (Table 13) and raises the constant
        /// mismatch branch ECMB if it does (ND-05.020.01 sections 7.3.2 and 8.8).
        /// </summary>
        public int OcaConstForm;

        /// <summary>
        /// OCA effective address when <see cref="OcaKind"/> is memory.
        /// </summary>
        public uint OcaEa;

        /// <summary>
        /// FIRST operand's OCA kind - the ORD,OP1 write-back target of multi-operand instructions.
        /// </summary>
        /// <remarks>
        /// This is the first operand of the CURRENT MACRO INSTRUCTION, latched when the operand
        /// pipeline advances past operand index 0, and NOT "the operand before the last G,OPS
        /// advance". MICROCODE-FIELDS.md (ORCON.D, bits 1-0) is explicit about the distinction:
        ///   01  ORD,OP   - OR destination in current from operand specifier
        ///   10  ORD,OP1  - OR destination (in next) from FIRST operand specifier
        /// The two coincide only for two-operand instructions, which is why the previous
        /// "previous operand" model worked until PUTBF. PUTBFW (0o525) issues G,OPS for operand 1
        /// and again at 0o526 for operand 2, so a last-advanced model leaves the bit-offset
        /// CONSTANT in place of the memory destination and the write-back at 0o3544 fails.
        /// </remarks>
        public int Op1Kind;

        /// <summary>
        /// First operand's register number (valid when <see cref="Op1Kind"/> is 1).
        /// </summary>
        public int Op1Reg;

        /// <summary>
        /// First operand's effective address (valid when <see cref="Op1Kind"/> is 3).
        /// </summary>
        public uint Op1Ea;

        /// <summary>
        /// Register-in-instruction number of the current macro instruction (IMAP RIN),
        /// or -1; consumed by ORA,IN / ORD,IN.
        /// </summary>
        public int InstrRin = -1;

        /// <summary>
        /// Data type of the current macro instruction (IMAP OPTYP, DATATYPE encoding),
        /// or -1; consumed by TYP,OR (DATATYPE value 7).
        /// </summary>
        public int InstrDt = -1;

        /// <summary>
        /// Opcode of the macro instruction currently in the instruction register, or -1 before
        /// the first fetch. Two-byte opcodes are held as the full 16-bit value.
        /// </summary>
        /// <remarks>
        /// <para><b>What reads it</b></para>
        /// The four "MACROINSTR. IS x" test conditions - <c>COND,CALL</c> (60), <c>COND,ENTM</c>
        /// (61), <c>COND,ENTT</c> (62) and <c>COND,JUMPG</c> (63). ND-05.020.01 section 2432 says
        /// how the hardware answers them: "G,TOOPS is used to test if the target instruction is
        /// ENTT, ENTM, etc., and it only needs IMAP information" - i.e. the condition is a decode
        /// of the instruction register, not a latch some earlier microword had to set.
        ///
        /// <para><b>Why it is a separate field and not derived from InstrRin/InstrDt</b></para>
        /// Those two carry the IMAP entry's RIN and OPTYP, which are shared by whole instruction
        /// families and cannot name one instruction. The opcode can, and it is already in hand at
        /// the point <c>FetchAndDispatch</c> publishes the other two.
        /// </remarks>
        public int InstrOpcode = -1;

        /// <summary>
        /// Zero-based index of the operand the NEXT <c>EnsureOcaDecoded</c> will decode
        /// (0 = first operand). Reset to 0 at each instruction dispatch and on GET=CLEAR;
        /// incremented by every G,OPS operand advance. Used to consult
        /// <see cref="DirectMask"/> / <see cref="DirectSizes"/> so the decoder knows when
        /// the current operand is a bare inline literal (no address-code byte). [swapper
        /// bring-up 2026-07-22: INIT/ENT/branch operand-length desync fix.]
        /// </summary>
        public int OcaIndex;

        /// <summary>
        /// Per-operand "direct/inline operand" bitmask for the current macro instruction
        /// (bit i set => operand i is a bare inline literal with NO address-code byte, read
        /// as <see cref="DirectSizes"/>[i] big-endian bytes straight from the instruction
        /// stream). Mirrors the functional CpuND500's DirectOperandMask. 0 for the common
        /// case (every operand carries an address-code specifier). This is the metadata that
        /// keeps P synchronised across INIT (opcode 0o334), the ENT-family, the branch/GO
        /// family, LOOP and the context-load ops - whose first (or Nth) operand is a raw
        /// address/offset/count literal, not a specifier-coded operand.
        /// </summary>
        public int DirectMask;

        /// <summary>
        /// Packed inline-operand byte lengths for the current macro instruction: operand i's
        /// length is <c>(DirectSizes >> (8 * i)) &amp; 0xFF</c> (bytes; only meaningful when
        /// bit i of <see cref="DirectMask"/> is set). Four operands fit in the 32 bits.
        /// </summary>
        public uint DirectSizes;

        /// <summary>
        /// Nonzero when the most recently executed microword performed an
        /// instruction-boundary fetch (G,OOPS family) - tested by COND,GOOPS in the trap
        /// machinery to decide how to unwind P [D].
        /// </summary>
        public int GoopsFlag;

        /// <summary>
        /// Count of AAP operations executed as no-ops. Now that the AAP float/double
        /// arithmetic primitives are modeled (see <see cref="Aap"/>), this counts only the
        /// AAP ops NOT yet implemented (the conversion/pack/transcendental helpers) - a
        /// nonzero count still marks a run that touched an unmodeled AAP corner.
        /// </summary>
        public long AapOpsIgnored;

        /// <summary>
        /// The AAP result latch: the 64-bit output the FPU primitive computed, held from the
        /// issuing <c>AAP2,&lt;func&gt;</c> word until an <c>AAPSYNC</c> word reads it onto the
        /// F-bus. For single precision only the low 32 bits are used; for double the high half
        /// is read out first (RES2D 002404 / the ADDD 002206-207 pair), then the low half.
        /// </summary>
        public ulong AapResult;

        /// <summary>
        /// True while <see cref="AapResult"/> holds a result an AAPSYNC word has not yet
        /// consumed. Guards the AAPSYNC F-bus override so a sync with no pending primitive
        /// (there are AAPSYNC words that only wait on integer multiply) leaves the ALU result
        /// untouched.
        /// </summary>
        public bool AapResultPending;

        /// <summary>
        /// Nonzero when the pending AAP result is double precision (64-bit, read out in two
        /// halves). Zero for single precision (one 32-bit readout).
        /// </summary>
        public int AapResultIsDouble;

        /// <summary>
        /// Double-precision readout phase: 0 = next AAPSYNC delivers the HIGH 32 bits, 1 = the
        /// LOW 32 bits (and clears the pending flag). Single precision ignores this.
        /// </summary>
        public int AapReadPhase;

        /// <summary>Latched AAP result zero flag (feeds ST,SAVF).</summary>
        public int AapZ;

        /// <summary>Latched AAP result sign flag (result MSB; feeds ST,SAVF).</summary>
        public int AapS;

        /// <summary>Latched AAP result overflow flag (floating overflow; feeds ST,SAVF O).</summary>
        public int AapO;

        // -----------------------------------------------------------------------------------------
        //  Internal double-precision (TYP,DF) AAP operand-half latches.
        //  The MACRO double ops (ADDD/SUBD/MULD, raw TYP,DR) source their 64-bit operands from the
        //  InstrRin/OCA register pair in one word (net-effect model). The INTERNAL double ops used by
        //  the transcendentals (raw TYP,DF, real A/B selects - e.g. XREDU_F5 @026120 "AAP2,MUL TYP,DF
        //  A,RF1D B,SC5") instead feed the 64-bit A and B operands across TWO consecutive words: the
        //  AAP2,<op> word carries the HIGH 32 bits of A and B, the immediately following TYP,DF word
        //  (no AAP op) carries the LOW 32 bits. We latch the high halves + the op here on the first
        //  word and compute once the low halves arrive. [Trace of cos(0.5): 026120 hi (pi_hi:SC5) +
        //  026121 lo (pi_lo:SC14) -> product pi*0.1592 ~ 0.5, the reduced argument.]
        // -----------------------------------------------------------------------------------------

        /// <summary>High 32 bits of the internal double AAP A operand, latched on the AAP2 issue word.</summary>
        public uint AapDfAHi;

        /// <summary>High 32 bits of the internal double AAP B operand, latched on the AAP2 issue word.</summary>
        public uint AapDfBHi;

        /// <summary>The internal double AAP operation (aapOp 2=MUL / 8=ADD / 16=SUBBA), latched for the low word.</summary>
        public int AapDfOp;

        /// <summary>True between the internal double AAP issue word (high halves) and the following low-half word.</summary>
        public bool AapDfFeedPending;

        /// <summary>
        /// IAC program counter P.
        /// </summary>
        public uint P;

        /// <summary>
        /// IAC link register L.
        /// </summary>
        public uint L;

        /// <summary>
        /// Pending-call return address, set by a macro CALL (TBC,SUBR transfer) and consumed by the
        /// following ENTER instruction's frame-build (the ENTS/RET architectural stand-in). Non-zero
        /// means "a CALL preceded"; an ENTER with this == 0 is an instruction-sequence error (ENTS
        /// must follow CALL/CALLG) and builds no frame. Mirrors CpuND500.PendingCallReturnAddress.
        /// </summary>
        public uint PendingCallReturn;

        /// <summary>
        /// Pending-call argument count, set by a macro CALL that carries arguments (argcount != 0 in
        /// its second operand) and consumed by the following ENTER's frame-build, which writes it to
        /// the frame's N field ([B+16]) and copies that many argument effective addresses. Mirrors
        /// CpuND500.PendingCallArgCount. [CALL argument-passing bring-up 2026-07-24]
        /// </summary>
        public uint PendingCallArgCount;

        /// <summary>
        /// Pending-call argument effective addresses, captured by a macro CALL from its argument
        /// operand specifiers (the ND-500 passes the ADDRESS of each argument, not its value) and
        /// copied by the following ENTER into the new frame at [B+20 + i*4]. Sized 256 to match the
        /// architectural N-field width (a byte) and the functional CpuND500.PendingCallArgAddresses.
        /// Allocated once (no per-call allocation on the hot path). [CALL argument-passing 2026-07-24]
        /// </summary>
        public uint[] PendingCallArgAddresses = new uint[256];

        /// <summary>
        /// IAC next program counter NPC.
        /// </summary>
        public uint Npc;

        /// <summary>
        /// The trapping instruction's P ("P1") behind the <c>A,IAC,P</c> port after a DATA-side MMS
        /// fault (page fault / protect violation raised in the middle of an instruction). The B30
        /// image has no <c>IAC,P1</c> selector; every trap path reads <c>A,IAC,P</c> TWICE and keeps
        /// the second value (004004/5 MON stop, 012644/5, 012666/7 TRAP_ISE, 013004/5 TRAP_IDC1,
        /// 013564/5 TRAP_GEN4, 014002/3 TRAP_ENA - ND5000-ND100 reference section 4.5 [V]), and
        /// the context save that follows reads it once more. Modelled [D] as a two-deep port: while
        /// <see cref="TrapP1Armed"/>, the first read returns the ahead-of-fault fetch pointer
        /// <see cref="P"/> and every later read returns <see cref="TrapP1"/> = the start of the
        /// instruction that faulted, so the trap record, the stop message (msg HW 0o12/0o14) and the
        /// saved context all name the instruction to RESTART. Without it the process resumed at the
        /// instruction AFTER the fault: CPU-STAT's stack fill (`w bmove` at 0x0800467F) and a store
        /// at 0x0800453B were skipped on the microword round while the macro re-executed them
        /// (ND5000UC run696, rung 16, 2026-09-09). Cleared at the next instruction dispatch and by
        /// a <c>D,IAC,P</c> write (CNTXTLOAD1, JUMPG_2).
        /// </summary>
        public uint TrapP1;

        /// <summary>See <see cref="TrapP1"/>.</summary>
        public bool TrapP1Armed;

        /// <summary>Reads of <c>A,IAC,P</c> since <see cref="TrapP1Armed"/> was set (the first one drains).</summary>
        public int TrapP1Reads;

        /// <summary>
        /// IAC stack pointer SP.
        /// </summary>
        public uint Sp;

        /// <summary>
        /// IAC Y register.
        /// </summary>
        public uint Y;

        /// <summary>
        /// IAC S register.
        /// </summary>
        public uint S;

        /// <summary>
        /// IAC instruction look-ahead register ILAR.
        /// </summary>
        public uint Ilar;

        /// <summary>
        /// DAC base register B.
        /// </summary>
        public uint B;

        /// <summary>
        /// DAC record register R.
        /// </summary>
        public uint R;

        /// <summary>
        /// DAC effective address registers EA0-EA3 (index = EA number).
        /// </summary>
        public readonly uint[] Ea = new uint[4];

        /// <summary>
        /// DAC data look-ahead register DLAR.
        /// </summary>
        public uint Dlar;

        /// <summary>
        /// DAC displacement/page address register DPA.
        /// </summary>
        public uint Dpa;

        /// <summary>
        /// DAC displacement register DISP (loaded via AA,DISP address arithmetic).
        /// </summary>
        public uint Disp;

        /// <summary>
        /// The DAC address-output latch: the EA computed by the most recent ADACT,
        /// consumed by the next memory operation and readable as A,DAC,XFER [D].
        /// </summary>
        public uint LatchedEa;

        /// <summary>
        /// The IDU look-ahead address latch ("LA-LATCH", A_OP value 111 A,SPEC,LA /
        /// DEST value 44 D,SPEC,LA). In real hardware this is the address the instruction
        /// look-ahead is prefetching from; the microcode primes it with LOADLA and reads it
        /// back (e.g. the RETURN supervisor/domain path RET_SU @ 0o4420 does
        /// <c>ALU,XOR A,SPEC,LA B,SC14 D,SC5</c> to fold the caller address into its domain
        /// bookkeeping). The flattened model has no real prefetch queue, so this is modeled
        /// as a plain latch: LOADLA loads it from the macro fetch pointer <see cref="P"/>,
        /// D,SPEC,LA writes it, A,SPEC,LA reads it. [swapper RETK path 2026-07-22 - the exact
        /// value semantics for cross-domain RET are an approximation to validate against the
        /// oracle; it resolves the throw and holds the LOADLA-primed address.]
        ///
        /// TRACKING vs LATCHED (2026-08-08, the LREGBL fix): on real hardware the prefetcher
        /// maintains LA continuously - during an instruction's body LA is the address of the
        /// NEXT instruction (the look-ahead has already consumed the current one). The
        /// register-block worker RELIES on this: on the LREGBL path with the P mask bit CLEAR,
        /// the fall-through @011421 still runs LOAD_NEW_P @011534 (P := SC13), which is
        /// harmless ONLY because the prologue @011376 preloaded SC13 := A,SPEC,LA = the
        /// continuation P. (This also settles the call-skip question: the false path IS plain
        /// +1; a +2 "skip the continuation word" sequencer change was measured at +28 match /
        /// +4 diverge and is WRONG - the continuation is meant to execute.) So A,SPEC,LA
        /// returns the LIVE fetch pointer P unless an explicit LOADLA / D,SPEC,LA load is in
        /// effect (<see cref="LaValid"/>); the explicit value sticks until the next
        /// instruction dispatch, where the look-ahead resumes tracking the stream.
        /// </summary>
        public uint La;

        /// <summary>
        /// True while an EXPLICIT LA load (GET=15 LOADLA or DEST 44 D,SPEC,LA) is in effect:
        /// A,SPEC,LA then returns <see cref="La"/>. Cleared at every instruction dispatch so
        /// the look-ahead falls back to tracking the live fetch pointer <see cref="P"/>
        /// (see the LA doc above - the LREGBL continuation-P contract depends on this).
        /// </summary>
        public bool LaValid;

        /// <summary>
        /// Set by <see cref="OperandRouter.WriteDest"/> whenever the microcode writes one of the
        /// MMS ROOT latches on the instruction bank - MM,PSTP (<see cref="Imm"/>[0]), MM,PS
        /// (<see cref="Imm"/>[5]) or MM,DOM (<see cref="Imm"/>[7]) - and cleared when the CPU
        /// re-derives its translation bases from them. The hardware MMS reads the latches live on
        /// every translation; the C# engine keeps a derived snapshot (PST base, the resolved
        /// process-segment page, the domain) for speed, so a CNTXTLOAD for ANOTHER process
        /// (NEW_PS_1 @015043 writes MM,PS, NEW_CED @015054 writes MM,DOM) must invalidate that
        /// snapshot or the new process fetches through the previous process's capability tables.
        /// Found 2026-09-08 (ND5000UC run660): after `run`'s 3START for process 1 the microword
        /// CPU kept translating with the swapper's bases.
        /// </summary>
        public bool MmsRootsDirty;

        /// <summary>
        /// DAC internal register 04 (D,DAC,REG04) - loaded by NEWCNTXT; plain latch [D].
        /// </summary>
        public uint DacReg04;

        /// <summary>
        /// DAC internal register 05 (D,DAC,REG05) - plain latch [D].
        /// </summary>
        public uint DacReg05;

        /// <summary>
        /// DAC load-result register (D,DAC,LDRES) - plain latch [D].
        /// </summary>
        public uint DacLdres;

        /// <summary>
        /// The MOD (modus) register (A,SPEC,MOD / D,SPEC,MOD) - CPU model/mode bits read
        /// by CPU_READ and the ACCP modus logic.
        /// </summary>
        public uint Mod;

        /// <summary>
        /// IDU status register (A,IDU,STS / D,IDU,STS). The trap number lives in its low
        /// byte (TRAP_SAM reads it); plain register until the IDU unit lands (P5).
        /// </summary>
        public uint IduSts;

        /// <summary>
        /// IDU trap enable register (A,IDU,TE / D,IDU,TE).
        /// </summary>
        public uint IduTe;

        /// <summary>
        /// IDU low limit register (A,IDU,LL / D,IDU,LL).
        /// </summary>
        public uint IduLl;

        /// <summary>
        /// IDU high limit register (A,IDU,HL / D,IDU,HL).
        /// </summary>
        public uint IduHl;

        /// <summary>
        /// IDU LIMC register (A,IDU,LIMC / D,IDU,LIMC).
        /// </summary>
        public uint IduLimc;

        /// <summary>
        /// DMM (data memory management) register latches, indexed by the low 4 bits of the
        /// operand select (PSTP/PUWP/LA/WR/CAP/PS/PHS/DOM/MEM/PHYS/STS/ADOM...). Plain
        /// latches while the MMS is an identity map; real translation semantics land with
        /// the MMS (G4).
        /// </summary>
        public readonly uint[] Dmm = new uint[16];

        /// <summary>
        /// IMM (instruction memory management) register latches (same layout as
        /// <see cref="Dmm"/>).
        /// </summary>
        public readonly uint[] Imm = new uint[16];

        /// <summary>
        /// The Access Module seam (AIB/AOB/AFLAG) between the microprogram and the ACCP.
        /// </summary>
        public readonly AccessModule Access = new AccessModule();

        /// <summary>
        /// The trap parameter register (D,SPEC,TRPARM) - written by the trap machinery and
        /// the IDLE loop; full trap semantics land in phase P6.
        /// </summary>
        public uint TrParm;

        /// <summary>
        /// Last value written to D,SPEC,TRPCLR (trap clear strobe) - stored for
        /// observability until the trap system (P6) gives it real semantics.
        /// </summary>
        public uint TrpClr;
    }
}
