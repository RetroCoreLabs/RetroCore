//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND500UC.PrefetchBoard;
using static RetroCore.CPU.Microcode.ND500UC.BusSelect;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// Control of the external arithmetic unit: picks the function a microword asks for, brings it the operands
    /// (one word or a 64-bit pair) and remembers what kind of result is waiting to be collected. The arithmetic itself is
    /// in <see cref="ExtArith"/>.
    /// </summary>
    internal sealed class ExternalArithmetic
    {
        private readonly Registers _regs;
        private readonly PrefetchControl _prefetch;

        internal ExternalArithmetic(Registers registers, PrefetchControl prefetch)
        {
            _regs = registers;
            _prefetch = prefetch;
        }

        // EXUNIT 2.
        private const int DecimalUnitCode = 2;

        /// <summary>
        /// Set while the CURRENT word's XRES delivers a DOUBLE (64-bit) pair
        /// (milestone 12: EX,CTF DOUBLE / EX,APIMUL DOUBLE on the integer-
        /// divide path 001212B/001217B/001421B): a same-word D,AD#n then
        /// writes AM#n := MOST word (the result bus) and AL#n := the unit's
        /// LEAST word - the float bus's most/least delivery. Plain (non-pair)
        /// AD writes keep the milestone-1 both-halves semantics.
        /// </summary>
        internal bool PairDelivery;

        /// <summary>
        /// Set while the current word gives the result of a SINGLE floating function. The adder puts all 64 bits on the
        /// floating bus (RESEN, 5014 sheet 5), so D,AD#n gets the least half of the unit and not what was there before. The
        /// only such word is 002261B, D LOOPD. It gets what the round adder left (<see cref="FloatRounder"/>).
        /// After the SINGLE divide it gets zero, INFERRED.
        /// </summary>
        internal bool SingleFloat;

        /// <summary>
        /// Whether the LAST executed external function delivered a 64-bit PAIR
        /// (A1, 2026-09-02). The transcendental routines compute on one word
        /// (<c>A,AM#11 B,AM#35 TYP,F EX,MUL DOUBLE</c>, no XRES) and collect on
        /// the next (<c>D,AD#11 NEXT W,EXT XRES</c>, no EXACT). The per-word
        /// <see cref="PairDelivery"/> is false on that collect word, so
        /// AD#11 took the MOST word twice and every intermediate lost its
        /// least half - measured as D EXP/ALOG results with single-precision
        /// accuracy and a least word of exactly 0. A collect word inherits the
        /// pair-ness of the function it collects.
        /// </summary>
        private bool _lastResultIsPair;

        /// <summary>
        /// The arithmetic part of one microword. EXACT starts a function in the unit; a word with XRES and no EXACT
        /// collects what the last function produced, and takes over whether that was a 64-bit pair.
        /// </summary>
        /// <param name="w">The microword.</param>
        /// <param name="a">The A bus.</param>
        /// <param name="b">The B bus.</param>
        /// <param name="typ">The data type of the word (0 W, 1 F, 2 H, 3 BY).</param>
        /// <param name="address">The control store address, for messages.</param>
        /// <returns>
        /// <c>false</c> when the function gives no result: one that is not modelled, or a word that only brings something to the decimal unit.
        /// </returns>
        internal bool Step(ref readonly Microword w, uint a, uint b, int typ, int address)
        {
            bool known = true;
            PairDelivery = false;
            SingleFloat = false;
            // On a C,ALU word the function bits are the second ALU function, never an external function.
            if (w.ExAct != 0 && w.CAlu == 0)
            {
                _regs.ExternalUnitOps++;
                if (w.ExUnit == DecimalUnitCode)
                {
                    known = _regs.Decimal.Execute(w.ExFunc, b, out uint word);
                    _regs.Fpu.Result = word;
                    _regs.Fpu.ResultLeastValid = false;
                }
                else
                {
                    known = ExecuteExternalOp(in w, a, b, typ, address);
                }

                _lastResultIsPair = known && PairDelivery;

                // Without XRES the result stays in the unit and the destination gets the ALU, in both halves of a pair: 005522B clears AD#36 while its
                // DOUBLE EX,SUM runs, and a logarithm of 1 ends with that zero.
                PairDelivery &= w.XRes != 0;
                _regs.Fpu.ResultMissing = !known;
            }
            else if (w.XRes != 0 && w.CAlu == 0)
            {
                // A collect word (XRES, no EXACT) delivers what the last
                // function produced - a pair if that was a DOUBLE op. See the
                // _lastResultIsPair remarks (A1, 2026-09-02).
                PairDelivery = _lastResultIsPair;
                known = !_regs.Fpu.ResultMissing;
            }
            return known;
        }

        /// <summary>Clears the three latches. The registers of the unit itself are not touched.</summary>
        internal void Reset()
        {
            PairDelivery = false;
            SingleFloat = false;
            _lastResultIsPair = false;
            _regs.Decimal.Reset();
        }

        /// <summary>
        /// Issues one EXACT operation into the external ARITH unit (milestone
        /// 7). Returns false when the operation is not modeled (DOUBLE/BCD
        /// EXUNIT, or an unimplemented EXFUNC code) - the caller's XRES guard
        /// then protects macro destinations from a silent wrong 0.
        /// </summary>
        /// <remarks>
        /// The EXFUNC inventory and the issue/collect model are documented on
        /// <see cref="ExtArith"/>. Notable type dispatch: EX,MUL (30B) is float
        /// under TYP,F and 32-bit integer otherwise (the W* issue word 000057B
        /// is ORT-typed, the F* entry 000060B carries TYP,F). The shifts
        /// keep their milestone-5 semantics verbatim (delegated to
        /// <see cref="ExecuteExternal"/>), now routed through the unit's
        /// result register so a later collect word can read them too.
        /// </remarks>
        private bool ExecuteExternalOp(ref readonly Microword w, uint a, uint b, int typ, int address)
        {
            // EXUNIT 1 = DOUBLE float, 2 = BCD (Appendix A rows 546/336). The
            // per-function guards below refuse the ops whose DOUBLE form needs
            // the unmodeled 64-bit float-bus plumbing (MV,DTOXBL/DTOXBM
            // most/least latches, the 'A,A#n/'B,A#n double register selects)
            // or the BCD board - milestone 7 ships the SINGLE family; D is
            // deferred honestly (survey §1.6: for D even the functional CPU is
            // not a valid oracle - host-math only). The shifts accept
            // ANY EXUNIT: the milestone-5 semantics never looked at it.
            ExtArith fpu = _regs.Fpu;
            switch (w.ExFunc)
            {
                case 0x00:                                  // EX,CTF 0B - signed integer to floating
                    if (w.ExUnit > 1)
                    {
                        return false;                       // BCD convert unmodeled
                    }
                    fpu.Ctf(b, typ);
                    PairDelivery = w.ExUnit == 1;
                    return true;
                case 0x01:                                  // EX,UCTF 1B - unsigned word to floating; all three uses are DOUBLE
                    if (w.ExUnit > 1)
                    {
                        return false;
                    }
                    fpu.Uctf(b);
                    PairDelivery = w.ExUnit == 1;
                    return true;
                case 0x08:                                  // EX,SHA 10B (milestone 15 - the SHA triple 175B-177B)
                case 0x0A:                                  // EX,SHL 12B
                case 0x0B:                                  // EX,SHR 13B
                {
                    int count = ShiftCount(in w);
                    fpu.Result = ExecuteExternal(w.ExFunc, b, count, typ, address);
                    return true;
                }
                case 0x04:                                  // EX,CTIR 4B - floating to integer, rounded
                case 0x05:                                  // EX,CTI 5B - floating to integer, the fraction cut off
                case 0x06:                                  // EX,INTR 6B - integer part as a floating number, rounded
                case 0x07:                                  // EX,INT 7B - the same, cut off
                {
                    if (w.ExUnit > 1)
                    {
                        return false;
                    }

                    uint most = b;
                    uint least = 0;                         // a SINGLE function does not take the least significant half
                    if (w.ExUnit == 1 && !TryReadDoublePair(in w, b, out most, out least))
                    {
                        return false;
                    }

                    bool round = (w.ExFunc & 1) == 0;       // IROUND, 5009 sheet 3
                    if (w.ExFunc >= 6)
                    {
                        fpu.IntegerPart(most, least, round, w.ExUnit == 0);
                        PairDelivery = w.ExUnit == 1;
                        return true;
                    }

                    fpu.Cti(most, least, round, typ);
                    return true;
                }
                case 0x10:                                  // 20B, without a name - the 64-bit number A to a 32-bit number, rounded
                {
                    if (w.ExUnit != 1 || !TryReadDoublePairA(in w, out uint most, out uint least))
                    {
                        return false;
                    }

                    fpu.ToSingle(most, least);
                    return true;
                }
                case 0x11:                                  // EX,SUM 21B - the F+ entry 000050B
                    if (w.ExUnit == 1)
                    {
                        // SUM DOUBLE (milestone 14 - D ADD3's 001161B): pair
                        // arithmetic, result pair for the 001106B/001107B
                        // collect. See ExtArith.ArithDouble.
                        //
                        // Two A-side delivery shapes, exactly as EX,DIFF below:
                        //  - the 3-op staging words carry an EXPLICIT A select
                        //    (A,AM#20) -> TryReadDoublePairA.
                        //  - the 2-operand `Dn +` entry (000052B, opcode
                        //    0x5C-0x5F, e.g. CPU-STAT's `d4 + $1.0` at
                        //    0800411B) ORAs the destination register PAIR as
                        //    the A side -> PrefetchConnection.ReadAPair, the same
                        //    64-bit register-pair delivery D COMP (EX,DIFF ORA)
                        //    already uses. B is the operand pair: MOST = the
                        //    delivered word, LEAST = the XBL latch the fetch
                        //    word 000051B parked (MV,DTOXBL). (B1 2026-09-04:
                        //    this ORA arm was gated off, so `d4 +` fell through
                        //    to a silent-0 result and CPU-STAT hung in the D
                        //    normalize loop at 052B/0x08004125 - it now
                        //    computes like its DIFF/MUL twins.)
                        uint sam, sal;
                        if (w.OrA != 0)
                        {
                            _prefetch.RequireOperands(address);
                            _prefetch.Board.ReadAPair(out sam, out sal);
                        }
                        else if (!TryReadDoublePairA(in w, out sam, out sal))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint sbm, out uint sbl))
                        {
                            return false;
                        }
                        fpu.ArithDouble(0, sam, sal, sbm, sbl);
                        // Milestone 19: the result is a PAIR - a same-word
                        // XRES into D,AD#n / ORD splits it (D LOOPI's 002244B
                        // `D,AD#20 XRES`; the D3-op compute words 001161B/
                        // 001173B/001205B carry no XRES - flag unused there).
                        PairDelivery = true;
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;                       // BCD arithmetic unmodeled
                    }
                    fpu.Sum(a, b);
                    return true;
                case 0x12:                                  // EX,ASUM 22B
                    if (w.ExUnit == 1)
                    {
                        // ASUM DOUBLE (milestone 19 - D MULAD's delivery word
                        // 002137B `ORB ORD EX,ASUM DOUBLE XRES`, printed
                        // "F,ORCA"; the overflow arm 002142B shares it):
                        // result pair := SA + the ORB'ed operand pair.
                        if (!TryReadDoublePair(in w, b, out uint abm, out uint abl))
                        {
                            return false;
                        }
                        fpu.ASumDouble(abm, abl);
                        PairDelivery = true;
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.ASum(b);
                    return true;
                case 0x13:                                  // EX,ASUMA 23B
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.ASumA(b);
                    return true;
                case 0x14:                                  // EX,DIFF 24B - F- 000054B, F COMP 000024B
                    if (w.ExUnit == 1)
                    {
                        // DIFF DOUBLE (milestone 14 - D SUB3's 001173B). The
                        // ORA'd form is Dn COMP's status word 001125B `ORA ORB
                        // ... EX,DIFF DOUBLE XRES ST,SAVA` (2026-09-02: the
                        // real CPU-STAT's `d4 comp r1` right after its `d1
                        // int`): the A side is the Rn PAIR, delivered the way
                        // the MULA DOUBLE arm below already does it.
                        uint dam, dal;
                        if (w.OrA != 0)
                        {
                            _prefetch.RequireOperands(address);
                            _prefetch.Board.ReadAPair(out dam, out dal);
                        }
                        else if (!TryReadDoublePairA(in w, out dam, out dal))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint dbm, out uint dbl))
                        {
                            return false;
                        }
                        fpu.ArithDouble(1, dam, dal, dbm, dbl);
                        PairDelivery = true;       // pair result (milestone 19 - see the SUM arm)
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.Diff(a, b);
                    return true;
                case 0x15:                                  // EX,COMPARE 25B
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.Compare(a, b);
                    return true;
                case 0x16:                                  // EX,ARMULA 26B - F/ first step (000066B)
                    if (w.ExUnit == 1)
                    {
                        // DOUBLE divide start (001220B `A,AM#20 B,AM#21 ...
                        // F,XNOR`): the operands are the 64-bit register
                        // PAIRS (the DOUBLE bus's 'A,A#n select) - milestone
                        // 12, the integer-divide pipeline.
                        // 2026-09-04: the ORA arm this branch was missing. The
                        // `Dn /` dividend word 000070B is
                        // `A,AM#0 D,AM#20 ORA ORB TYP,F ... DOUBLE EX,ARMULA`,
                        // and ORA means the A side is the pair the OPCODE names,
                        // not the raw A select. TryReadDoublePairA reads
                        // w.ASelect raw, which is AM#0, so the dividend was
                        // always pair 1: right by accident for `D1 /`, and 0.0
                        // for D2/D3/D4, which then produced a zero quotient with
                        // Z set. Measured on 24 golden shapes.
                        //
                        // The four neighbouring DOUBLE arms (EX,SUM, EX,DIFF,
                        // EX,MUL, EX,MULA) all already carry this route; this
                        // was the only one that did not, and `Dn /` is the only
                        // instruction that reaches it with ORA set. The single
                        // lane was never affected - the ordinary A read already
                        // honours w.OrA, which is why `Fn /` was always right.
                        uint am, al;
                        if (w.OrA != 0)
                        {
                            _prefetch.RequireOperands(address);
                            _prefetch.Board.ReadAPair(out am, out al);
                        }
                        else if (!TryReadDoublePairA(in w, out am, out al))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint bm2, out uint bl2))
                        {
                            return false;
                        }
                        fpu.ArMulA(am, al, bm2, bl2);
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.ArMulA(a, 0, b, 0);
                    return true;
                case 0x17:                                  // EX,TORMULA 27B
                    if (w.ExUnit == 1)
                    {
                        if (!TryReadDoublePairA(in w, out uint tam, out uint tal))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint tbm, out _))
                        {
                            return false;
                        }
                        fpu.TorMulADouble(tam, tal, tbm);
                        PairDelivery = true;
                        return true;
                    }
                    // The SINGLE form (EXUNIT 0) is NOT MODELLED, and it is refused here
                    // rather than answered. It used to call fpu.TorMulA, which returned 1.0
                    // for every non-zero operand - Appendix A's "A * 1/A TO SA" gloss read
                    // as a one-operand identity. That gloss is contradicted by the twelve
                    // real uses of fn 27B in this store, every one of which is DOUBLE with
                    // two distinct registers and a result the caller's Newton iteration
                    // fixes as a / g. No single-form caller has ever been observed, so
                    // returning false costs nothing and buys the standard "not modeled yet"
                    // with the CS address instead of a silent 1.0.
                    return false;
                case 0x18:                                  // EX,MUL 30B - typed (F* 000060B / W* 000057B)
                    if (w.ExUnit == 1)
                    {
                        // MUL DOUBLE (milestone 14 - D MUL3's 001205B). Same
                        // two A-side shapes as the SUM/DIFF arms: an explicit
                        // A select (3-op staging) or the 2-operand `Dn *`
                        // entry's ORA'd destination register pair
                        // (PrefetchConnection.ReadAPair) - see the SUM arm's
                        // B1 note.
                        uint mam, mal;
                        if (w.OrA != 0)
                        {
                            _prefetch.RequireOperands(address);
                            _prefetch.Board.ReadAPair(out mam, out mal);
                        }
                        else if (!TryReadDoublePairA(in w, out mam, out mal))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint mbm, out uint mbl))
                        {
                            return false;
                        }
                        fpu.ArithDouble(2, mam, mal, mbm, mbl);
                        PairDelivery = true;       // pair result (milestone 19 - see the SUM arm)
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    if (typ == 1)
                    {
                        fpu.MulFloat(a, b);
                    }
                    else
                    {
                        fpu.MulInt(a, b, true, typ, ShiftCount(in w));      // width-typed (milestone 14 - the MULAD MFO arm)
                    }
                    return true;
                case 0x19:                                  // EX,UMUL 31B
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.MulInt(a, b, false, 0, ShiftCount(in w));
                    return true;
                case 0x1A:                                  // EX,MULA 32B
                    if (w.ExUnit == 1)
                    {
                        // MULA DOUBLE (milestone 19 - D MULAD's product word
                        // 002135B `ORA ORB EX,MULA DOUBLE`, printed "F,BDIR"):
                        // SA := the Rn PAIR (the 64-bit ORA delivery) * the
                        // op1 pair (ORB most + the XBL least latch). The
                        // range flags feed the same word's SET COND,MFUFO.
                        uint pam, pal;
                        if (w.OrA != 0)
                        {
                            _prefetch.RequireOperands(address);
                            _prefetch.Board.ReadAPair(out pam, out pal);
                        }
                        else if (!TryReadDoublePairA(in w, out pam, out pal))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint pbm, out uint pbl))
                        {
                            return false;
                        }
                        fpu.MulADouble(pam, pal, pbm, pbl);
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.MulAFloat(a, b);
                    return true;
                case 0x1B:                                  // EX,BRMULP 33B - F/ second step (001261B)
                    if (w.ExUnit > 1)
                    {
                        return false;                       // BCD
                    }
                    fpu.BrMulP();
                    return true;
                case 0x1D:                                  // EX,PPIMULP 35B
                    if (w.ExUnit > 1)
                    {
                        return false;                       // BCD
                    }
                    fpu.PpiMulP();
                    return true;
                case 0x1E:                                  // EX,APIMULA 36B
                    if (w.ExUnit > 1)
                    {
                        return false;                       // BCD
                    }
                    fpu.ApiMulA();
                    return true;
                case 0x1F:                                  // EX,APIMUL 37B - F/ delivery (001262B)
                    if (w.ExUnit > 1)
                    {
                        return false;                       // BCD
                    }
                    fpu.ApiMul(w.ExUnit == 0);
                    PairDelivery = w.ExUnit == 1;
                    return true;
                default:
                    // EX,DTOFR 17B, EX,APMULA 34B (only the decimal unit has a word with it) and the codes without a name: no microword uses them.
                    return false;
            }
        }

        /// <summary>
        /// Reads the 64-bit DOUBLE register pair a B-side AM select addresses
        /// (milestone 12: under EXUNIT=DOUBLE the B,AM#n select is the float
        /// bus's 64-bit 'B,A#n - MOST = AM#n, LEAST = AL#n). Returns false for
        /// non-AM selects (surfaces as an unimplemented external op).
        /// </summary>
        private bool TryReadDoublePair(ref readonly Microword w, uint mostFallback, out uint most, out uint least)
        {
            if (w.OrB != 0)
            {
                // Milestone 14: an ORB'ed B side under a DOUBLE external op is
                // the D-operand staging idiom - MOST = the delivered operand
                // word, LEAST = the MV,DTOXBL latch the previous word's memory
                // read parked (D DIV3's 001323B/001324B pair; the 2-operand D
                // entries 000051B..000067B share the shape). See Registers.XblLatch.
                most = mostFallback;
                least = _prefetch.Board.Active && _prefetch.Board.OperandIsDouble
                    ? _prefetch.Board.ReadBLeast()
                    : _regs.XblLatch;
                return true;
            }
            int sel = w.BSelect;
            if (sel >= BselAmBase && sel < BselAmBase + 32)
            {
                most = _regs.Am[sel - BselAmBase];
                least = _regs.Al[sel - BselAmBase];
                return true;
            }
            most = mostFallback;
            least = 0;
            return false;
        }

        /// <summary>The A-side twin of <see cref="TryReadDoublePair"/> (A,AM#n
        /// selects are codes 0-37B).</summary>
        private bool TryReadDoublePairA(ref readonly Microword w, out uint most, out uint least)
        {
            int sel = w.ASelect;
            if (sel < AselAlBase)
            {
                most = _regs.Am[sel];
                least = _regs.Al[sel];
                return true;
            }
            most = 0;
            least = 0;
            return false;
        }

        /// <summary>
        /// The shift count of a shift or an integer multiplication: the shift count register, when bit 131 of the microword comes with a register on the
        /// A bus (SHCFR, as in the GETBF and PUTBF words 001521B, 001531B and 001534B), and otherwise the short argument.
        /// Eight bits go to the shifter (XSC0-7, multiplexers 29G and 27G, 5106 sheet 1), so 377B is as good a -1 as 177777B: 014005B, in the
        /// square root of a vector, has the first and 001721B, in the ordinary one, the second.
        /// </summary>
        /// <param name="w">
        /// The microword.
        /// </param>
        /// <returns>
        /// The count. A positive one goes to the left, a negative one to the right.
        /// </returns>
        private int ShiftCount(in Microword w)
        {
            return (sbyte)(w.ASelect >= AselShcfrLow && w.ASelect <= AselShcfrHigh ? _regs.Shc : w.Sarg);
        }

        /// <summary>
        /// Executes a REAL external-unit function (milestone 5): the ARITH shifts.
        /// </summary>
        /// <remarks>
        /// <para><b>EX,SHL (12B) "SHIFT LOGICAL"</b>: shifts the B operand by the
        /// SIGNED short argument - positive left, negative right (the ND shift
        /// convention). Pinned by the context addressing: 011474/011477/011527
        /// shift the process number left by 10B (=8) to form the 256-byte context
        /// block address, 011510/011514 use -20B/-10B to unpack a context word.
        /// The result is masked to the word's data-type width like an ALU result
        /// (011550 shifts TYP,HW).</para>
        /// <para><b>EX,SHR (13B) "SHIFT ROTATIONAL"</b>: rotate by the signed
        /// count within the data-type width - positive LEFT, negative right
        /// (the manual's shift-direction rule; pinned by the 324-vector SHR
        /// golden sweep in milestone 15. The init cache-config user at 010313
        /// rotates 0xCFCF by 8 within TYP,HW, a fixed point either way).</para>
        /// </remarks>
        private static uint ExecuteExternal(int fn, uint b, int count, int typ, int address)
        {
            uint mask = typ switch
            {
                2 => 0x0000FFFFu,   // TYP,HW
                3 => 0x000000FFu,   // TYP,BY
                _ => 0xFFFFFFFFu,   // TYP,W / TYP,F
            };
            uint value = b & mask;

            switch (fn)
            {
                case 0x0A:          // EX,SHL - logical shift, signed count
                {
                    // The signed-count convention is the ND-500 manual's own, ND-05.012.01:
                    // "Shift count > 0: Shift left. Shift count < 0: Shift right (not for
                    // rotational shift)." Cited here because it applies to SHL and SHA
                    // directly - see the EX,SHR arm for why the parenthetical matters there.
                    if (count >= 32 || count <= -32)
                    {
                        return 0;
                    }
                    uint shifted = count >= 0 ? value << count : value >> -count;
                    return shifted & mask;
                }

                case 0x08:          // EX,SHA - arithmetic shift, signed count (milestone 15)
                {
                    // Same signed-count convention as EX,SHL (negative =
                    // right) but the right shift COPIES THE SIGN of the
                    // typed operand (001447B `SHCFR B,AM#20 EX,CTF
                    // EXFUNC=10` - the SHA triple 175B-177B; the swapper's
                    // heap sizing 1000006064 `w sha r1,$76` = W >> 2
                    // arithmetic). The 001453B/001455B range check clamps
                    // SHC before the EX word for |count| > width, so in-range
                    // semantics are all the microcode ever presents here.
                    int width = typ switch { 2 => 16, 3 => 8, _ => 32 };
                    long signedValue = (long)(int)(value << (32 - width)) >> (32 - width);
                    if (count >= 0)
                    {
                        return count >= 32 ? 0u : (uint)(signedValue << count) & mask;
                    }
                    int n = -count;
                    if (n > 63)
                    {
                        n = 63;     // sign fill either way beyond the width
                    }
                    return (uint)(signedValue >> n) & mask;
                }

                case 0x0B:          // EX,SHR - ROTATE within the typed width
                {
                    // ── AUTHORITY CORRECTED 2026-09-28. This used to rest on
                    // "the functional Shr.cs, whose comment cites the ND-5000 SHR_PSC microcode" -
                    // two hops away, through the wrong CPU generation. The ND-500's OWN manual
                    // states the rule directly, ND-05.012.01 (Micro Program Guide):
                    //
                    //     "Shift count > 0: Shift left. Shift count < 0: Shift right
                    //      (not for rotational shift)."
                    //
                    // Note the parenthetical, which is the interesting half: the sign rule is
                    // EXCLUDED for a rotational shift, and EX,SHR is a rotate. That is not an
                    // omission in the manual - for a rotate there is no direction to fix, because
                    // rotating left by n and right by (width - n) are the SAME operation. Both
                    // directions are reachable either way, which is exactly why the count is
                    // normalised modulo the width below.
                    //
                    // So the engine's behaviour was right and only its justification was wrong.
                    // The ND-5000 citation is now corroboration rather than the source, and the
                    // corpus agrees: milestone 15 took the SHR sweep 308/16 -> 324/0.
                    //
                    // The SHR triple's own SHC prep 001457B ANDs the count with width-1 first, so
                    // a negative macro count arrives here already wrapped.
                    int width = typ switch { 2 => 16, 3 => 8, _ => 32 };
                    int n = ((count % width) + width) % width;
                    if (n == 0)
                    {
                        return value;
                    }
                    return ((value << n) | (value >> (width - n))) & mask;
                }

                default:
                    throw NotBuilt.Code("External shift function ", fn, " at CS ", address, " does not exist");
            }
        }
    }
}
