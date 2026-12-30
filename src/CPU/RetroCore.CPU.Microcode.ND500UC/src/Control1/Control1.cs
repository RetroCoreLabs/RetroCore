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
    /// Control 1: what drives the two operand buses and where the result goes, from the select fields of the microword
    /// or from the operand of the running instruction (the OR bits).
    /// </summary>
    internal sealed class Control1
    {
        private readonly CpuND500UC _cpu;
        private readonly Registers _regs;
        private readonly Prefetch500 _prefetch;
        private readonly ExternalArithmetic _arithmetic;

        /// <summary>
        /// The MM channel that took the most recent D,ITSB/D,DTSB write - the
        /// target of a following D,TSBIND strobe (the data walker's 012154 ->
        /// 012155 idiom; INFERRED item 34).
        /// </summary>
        internal MmsChannel? LastTsbWrite;

        internal Control1(CpuND500UC cpu)
        {
            _cpu = cpu;
            _regs = cpu.Regs;
            _prefetch = cpu.Prefetch;
            _arithmetic = cpu.Arithmetic;
        }

        /// <summary>
        /// The A bus: the select in the microword, or the register the instruction names.
        /// </summary>
        internal uint SelectA(ref readonly Microword w, int address)
        {
            return w.OrA != 0 ? _prefetch.ReadRegisterA(address) : ReadA(in w, address);
        }

        /// <summary>
        /// The B bus: the select in the microword, or the operand of the instruction, made as wide as the word asks for.
        /// </summary>
        internal uint SelectB(ref readonly Microword w, ref int typ, int address)
        {
            // The inhibit bits ride along for the DoubleXbl EA advance
            // (milestone 19, item 97) - every other delivery mode ignores them.
            uint b = w.OrB != 0
                ? _prefetch.ReadOperandB(address, w.Ea1Inh != 0, w.Ea2Inh != 0, w.Prf == Control2.PrfPcont)
                : w.AluTrue == Alu.FnFZro && w.CAlu == 0 && w.ExAct == 0
                ? 0                                     // forced zero: nothing looks at the B bus (000563B)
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
            typ = w.OrT != 0 ? _prefetch.OrTypSelected(address) : w.Typ;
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
            return b;
        }

        /// <summary>
        /// The destination: the select in the microword, or the register the instruction names.
        /// </summary>
        internal void Store(ref readonly Microword w, uint result, int typ, bool exUnknown, int address)
        {
            // ----- Destination write (ORD dominates: the prefetch delivers the
            // macro instruction's register destination) -----
            if (w.OrD != 0 && _prefetch.Board.Active && _prefetch.Board.ResultIsDouble)
            {
                // A result straight from the float unit is 64 bits wide and fills both halves of the register. One
                // that comes through the ALU (B,XRESM, B,XRESL and the plain moves) is 32: one half in each word.
                if (_arithmetic.PairDelivery && w.XRes != 0 && !exUnknown
                    && w.BSelect != BselExtResult && w.BSelect != BselExtResultLeast && w.BSelect != BselExtResultLeastRaw)
                {
                    _prefetch.Board.WriteDPair(result, _regs.Fpu.ResultLeast);
                }
                else
                {
                    _prefetch.Board.WriteD(result);
                }
            }
            else if (w.OrD != 0)
            {
                if (w.XRes != 0 && !exUnknown && typ == 1 && w.BSelect == BselExtResultLeast)
                {
                    // 2026-09-02, the type-conversion grid's ->D cells: the pair
                    // arrives in TWO collect words, 002772B (BSEL=700, most) then
                    // 002773B (BSEL=704, least), both `ORD TYP,F ... DOUBLE XRES`.
                    // An F-typed ORD that read the external LEAST register writes
                    // the dest's AL half - without this route the second word
                    // overwrote AM#n with the least word.
                    _prefetch.WriteRegisterDLeast(result, address);
                }
                else if (_arithmetic.PairDelivery && w.XRes != 0 && !exUnknown
                    && (_prefetch.DoubleXblShape || typ == 1))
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
                    _prefetch.WriteRegisterDPair(result, _regs.Fpu.ResultLeast, address);
                }
                else if (_prefetch.SwapShape && w.OrMem != 0 && w.MemWr != 0 && w.AaCtl != 0)
                {
                    // SWAP (002016B/002017B): both write words carry ORD as well as
                    // the ORMEM store, and each names ITS operand by EA latch. The
                    // register half is delivered by ExecuteSwapWrite under that
                    // rule; a plain ORD here would write the DESTINATION register
                    // with whichever value the word carries - measured 2026-09-06:
                    // 002017B's ORD put operand 2's OLD value back into R1 after
                    // 002016B had just given R1 the memory value. Skip it.
                }
                else if (_prefetch.SwapShape && (address == 0x404 || address == 0x40B))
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
                    _prefetch.ExecuteSwapWrite(result, typ, address, 0);
                }
                else
                {
                    _prefetch.WriteRegisterD(result, address, typ);
                }
            }
            else if (w.DSelect != 0)
            {
                WriteD(w.DSelect, result, address);
            }
        }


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
                return _regs.Am[sel];
            }
            if (sel < 0x40)
            {
                return _regs.Al[sel - AselAlBase];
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
                return _regs.X[sel - AselXBase];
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
                    return _regs.Shc;        // A,XD,SHC 723B (milestone 13; unused by the image)
                case AselXdS1:
                    return _regs.S1;
                case AselXdS2:
                    return _regs.S2;
                case AselXdTe:
                    return _regs.Te;
                case AselXdIodIn:
                    return _regs.IodIn;
                case AselL:
                    return _regs.L;
                case AselP:
                    return _regs.P;
                case AselB:
                    return _regs.B;
                case AselR:
                    return _regs.R;
                case AselSp:
                    return _regs.Sp;

                // ----- Milestone 5: the 3START / trap-stop path sources -----
                case AselBmr:
                    // "DECODED BMR BIT": the one-hot expansion of the loaded bit
                    // number (low 5 bits select - see Registers.Bmr).
                    return 1u << (int)(_regs.Bmr & 31);
                case AselXdBmr:
                    // The RAW bit NUMBER, not the one-hot - the counterpart of
                    // D,BMR (1524B), which also takes the number. BI SWAP saves and
                    // restores BMR across the presentation of its second operand
                    // with exactly this pair: 001776B `ALU,ADIR A,XD,BMR D,AM#30`
                    // stashes operand 1's bit number, 002011B `B,AM#30 D,BMR` puts
                    // it back before the write-back at 002014B. Reading the one-hot
                    // here would restore a MASK into a register that holds a NUMBER.
                    return _regs.Bmr;
                case AselXdLl:
                    return _regs.Ll;
                case AselXdHl:
                    return _regs.Hl;
                case AselXdMmod:
                    return _regs.Mmod;
                case AselXdTrapInf:
                    return _regs.TrapInf;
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
                    _cpu.NoteFabricatedRead(CpuND500UC.FabPstat, address);
                    return _regs.Pstat;
                case AselXdDlAddr:
                    // DLADDR (652B): the DMM fault logical address - REAL since
                    // milestone 6 (the sorter saves it at 011027, the walker
                    // reloads it at 012074/012110).
                    return _regs.Dmm.LAddr;
                case AselXdIlAddr:
                    return _regs.Imm.LAddr;      // ILADDR (632B) - the IMM twin (011216/012212/012250)
                case AselXdIrAddr:
                    return _regs.Imm.RAddr;      // IRADDR (634B): last real (halfword) address
                case AselXdDrAddr:
                    return _regs.Dmm.RAddr;      // DRADDR (654B)
                case AselXdLc:
                    return _regs.Lc;
                case AselXdDisp:
                    // A,XD,DISP ("DISPLACEMENT REG", milestone 8): the prefetch's
                    // inline 4-byte address part - CALL's subroutine address
                    // (entry 000317B `A,XD,DISP D,AM#31`).
                    return _prefetch.ReadInlineAddress(address);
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
                    _cpu.NoteFabricatedRead(CpuND500UC.FabAdNpc, address);
                    return 0;
                case AselAdPc:
                    _cpu.NoteFabricatedRead(CpuND500UC.FabAdPc, address);
                    return 0;
                case AselAdIlc:
                    _cpu.NoteFabricatedRead(CpuND500UC.FabAdIlc, address);
                    return 0;
                case AselXdIndxcBase + 0:
                case AselXdIndxcBase + 1:
                case AselXdIndxcBase + 2:
                case AselXdIndxcBase + 3:
                    // Index counters INDXC#0-3: the trap rollback at 012057-012066 does
                    // X#n -= INDXC#n.
                    _regs.ExternalSourceReads++;
                    return _regs.IndexCount[sel - AselXdIndxcBase];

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
                    _regs.ExternalSourceReads++;
                    return _regs.Imm.Sts1;
                case AselXdDsts1:
                    _regs.ExternalSourceReads++;
                    return _regs.Dmm.Sts1;
                case AselXdIsts2:
                    _regs.ExternalSourceReads++;
                    return _regs.Imm.Sts2;
                case AselXdDsts2:
                    _regs.ExternalSourceReads++;
                    return _regs.Dmm.Sts2;
                case AselXdIzpa:
                    _regs.ExternalSourceReads++;
                    _cpu.NoteFabricatedRead(CpuND500UC.FabIzpa, address);
                    return 0;
                case AselXdDzpa:
                    _regs.ExternalSourceReads++;
                    _cpu.NoteFabricatedRead(CpuND500UC.FabDzpa, address);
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
                    _regs.ExternalSourceReads++;
                    _cpu.NoteFabricatedRead(CpuND500UC.FabMistat, address);
                    if (_mistatBit15Experiment)
                    {
                        MmsChannel ch = _regs.Dmm;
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
                    _regs.ExternalSourceReads++;
                    return (_regs.Mmod & 0x20) != 0
                        ? _regs.Imm.Sts | _regs.Imm.PuwpStatusBits
                        : _regs.Imm.Sts;
                case AselXdDcInhLl:
                    // 651B = DMSTS (sorter 011127/011130, walker head 012073).
                    _regs.ExternalSourceReads++;
                    return (_regs.Mmod & 0x20) != 0
                        ? _regs.Dmm.Sts | _regs.Dmm.PuwpStatusBits
                        : _regs.Dmm.Sts;
                case AselXdIwipgu:
                    // 633B / 653B: the WIP/PGU broadside buffers (milestone 12)
                    // - loaded by the MCNTR bit-9 strobe; the H-form RPGU/RWIP
                    // collect 010623 ORs both, ZPGU/ZWIP read them for the
                    // clear-bit RMW (010626/010641).
                    _regs.ExternalSourceReads++;
                    return _regs.Imm.WipguBuffer;
                case AselXdDwipgu:
                    _regs.ExternalSourceReads++;
                    return _regs.Dmm.WipguBuffer;
                case AselXdIsts0:
                    // ISTS0 (623B) bit 4 = TSB fault (NEC-01 §3.17.4.1) - the
                    // sorter's first instruction-MM test (011133).
                    _regs.ExternalSourceReads++;
                    return _regs.Imm.Sts0;
                case AselXdDsts0:
                    _regs.ExternalSourceReads++;
                    return _regs.Dmm.Sts0;       // DSTS0 (643B) - the data twin (011126)

                case AselXdIcInhLu:
                case AselXdDcInhLu:
                    // 630B/650B are the Appendix A ALIAS rows "ICINHLU / ISCRF"
                    // and "DCINHLU / DSCRF" - the SCRATCH FILE read port.
                    // Milestone 6: the REAL addressed 16-slot file with
                    // post-increment (NEC-01 §3.17.8.1) - the walker requires
                    // addressed slots (slot 0 = PROCC image, slot 5 = the
                    // capability), and the start handshake 012350-012355 works
                    // as a slot scan on this model.
                    _regs.ExternalSourceReads++;
                    return sel == AselXdIcInhLu ? _regs.Imm.ScratchRead() : _regs.Dmm.ScratchRead();

                case AselData:
                    // Memory DATA-in register (REAL since milestone 3b): the value
                    // the last MEMRQ read latched, consumed after W,PMEM (instant
                    // here - the request executes synchronously at its own word).
                    return _regs.MemData;

                case AselXdIdat:
                    // A,XD,IDAT 760B "INSTRUCTION MEMORY DATA" (milestone 18): the
                    // 5018 instruction-channel data read-back. ENTT's program-memory
                    // copy sub (007555B-007560B) presents the word-aligned cursor
                    // via AD,ILC under MMOD bit 5 and issues a plain MEMRQ (007557B)
                    // - the I-side read; the data is the same MemData latch here
                    // (the request executes synchronously at its own word).
                    return _regs.MemData;
                case AselXdConst:
                    // A,XD,CONST 761B "INSTRUCTION CONSTANT" (milestone 18): the
                    // 5018 constant-port read-back, COMPLEMENTED - 007560B collects
                    // the fetched program word with `ALU,ADIRC A,XD,CONST` and only
                    // an inverted port delivers the TRUE program bytes into the
                    // ENTT frame's arg41-50 "copy of program memory" (ND-05.009.4
                    // Table 5). Same inversion family as the B,EA1/EA2 read ports
                    // (item 51). INFERRED item 92, pinned by the ENTT frame test.
                    return ~_regs.MemData;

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
                return _regs.MemData;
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
                    && _prefetch.Ea1HoldsDeliveredMemOperand())
                {
                    // EA1 already holds the SOURCE (op0, ORB'd at 000664B). Save
                    // that source into AL#32 (return old EA1) while consuming the
                    // DESTINATION into EA2 only, so EA1 stays the loop read pointer
                    // and PART 1's DATOP hook still fires at the 003277B gate.
                    uint sourceEa = _regs.Ea1;
                    if (_prefetch.ConsumeDestEa2Only())
                        return ~sourceEa;
                }
                if (_prefetch.ConsumeEa1Read(out uint operandEa))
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
                return ~(sel == BselEa1 ? _regs.Ea1 : _regs.Ea2);
            }
            if (sel == BselBmr)
            {
                // B,BMR 240B "DECODED BMR BIT" - the dynamic one-hot mask (the
                // trap sorter clears the serviced S2 bit with it, 011367).
                return 1u << (int)(_regs.Bmr & 31);
            }
            if (sel >= 0x140 && sel <= 0x14F)
            {
                // B,X#0-3 (500B-503B: BMUX 5, index in bits 117-116) with the
                // optional sign-extension modifiers in bits 119-118 (BYTW =
                // 2, HWTW = 3 - def json B_OPERAND group). Milestone 10: the
                // SMOVE body's remaining-count arithmetic reads the index
                // registers on the B bus (003405B/003406B `B,X#0/X#1`).
                uint v = _regs.X[sel & 3];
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
                return _regs.Fpu.Result;
            }
            if (sel == BselExtResultLeast || sel == BselExtResultLeastRaw)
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
                if (!_regs.Fpu.ResultLeastValid)
                {
                    throw new NotImplementedException(
                        $"BSEL 704B read the external result LEAST word at CS {Convert.ToString(address, 8)}B, "
                        + "but the last external delivery produced a ONE-WORD result (EX,CTI DOUBLE or "
                        + "EX 20B DTOFR) and has no least half. The old code answered a copy of the most "
                        + "word. Carve what the hardware puts on the least half for that function before "
                        + "making this return anything.");
                }
                return _regs.Fpu.ResultLeast;
            }
            if (sel >= BselAmBase && sel < BselAmBase + 32)
            {
                return _regs.Am[sel - BselAmBase];
            }
            if (sel >= BselAlBase && sel < BselAlBase + 32)
            {
                return _regs.Al[sel - BselAlBase];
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
            _regs.DselWrites[sel]++;

            if (sel >= DselAmBase && sel < DselAmBase + 32)
            {
                _regs.Am[sel - DselAmBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Am[{sel - DselAmBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AM#)");
                // ── WHO WROTE THE CALL-TRANSFER INTERLOCK. AM#37 (DSEL 0637B)
                // has exactly EIGHT writers in CONT-STORE-10611 and which of
                // them ran last decides the 002356B/002357B gate outright -
                // 002346B (zero, a CALL is in flight) passes, 011370B / 011624B
                // / 002450B / 002453B / 010542B / 011734B (-1 or +1) take the
                // 002353B ISE arm, and 002414B restores whatever AL#37 held.
                // See the AM#37 instrument block above Tick.
                // One compare on a path that already does a DselWrites[] bump. ──
                if (sel == CpuND500UC.DselAm37)
                {
                    _cpu.Am37LastWriterCs = address;
                    _cpu.Am37LastWriterValue = value;
                    _cpu.Am37LastWriterTick = _cpu.TickCount;
                    _cpu.Am37LastWriterP = _regs.P;
                }
                return;
            }
            if (sel >= DselAlBase && sel < DselAlBase + 32)
            {
                _regs.Al[sel - DselAlBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Al[{sel - DselAlBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AL#)");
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
                _regs.Am[sel - DselAdBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Am[{sel - DselAdBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AD#)");
                _regs.Al[sel - DselAdBase] = _arithmetic.PairDelivery ? _regs.Fpu.ResultLeast
                    : _arithmetic.LeastFromXbl ? _regs.XblLatch : value;
                return;
            }
            if (sel >= DselXBase && sel < DselXBase + 4)
            {
                _regs.X[sel - DselXBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"X[{sel - DselXBase}]:={value:X8} at {Convert.ToString(address, 8)}B (DSEL D,R#)");
                return;
            }
            // Milestone 5/6: cells carved OUT of the external no-op group below -
            // the limit registers and (since milestone 6) the whole 5012/5013 MM
            // register set are REAL. See MmsChannel and the TICK-MODEL
            // milestone-6 section for the pinned semantics.
            switch (sel)
            {
                case DselLl:        // D,LL 1460B (context load slot 21, 010447)
                    _regs.Ll = value;
                    return;
                case DselHl:        // D,HL 1461B (007604 HL := LL; 012550 from ctx 124B)
                    _regs.Hl = value;
                    return;
                case DselIscrf:     // D,ISCRF 1426B - IMM scratch write (slot at ISCFA, post-inc)
                    _regs.Imm.ScratchWrite(value);
                    return;
                case DselDscrf:     // D,DSCRF 1446B - DMM scratch write
                    _regs.Dmm.ScratchWrite(value);
                    return;
                case DselIscfa:     // D,ISCFA 1427B - scratch file address (4-bit)
                    _regs.Imm.Scfa = value & 15;
                    return;
                case DselDscfa:     // D,DSCFA 1447B
                    _regs.Dmm.Scfa = value & 15;
                    return;
                case DselIprocc:    // D,IPROCC 1430B (start path 011515; walkers restore from scratch)
                    _regs.Imm.Procc = value & 0xFF;
                    return;
                case DselDprocc:    // D,DPROCC 1450B (007606 := 0 turns the walk physical)
                    _regs.Dmm.Procc = value & 0xFF;
                    return;
                case DselIdomr:     // D,IDOMR 1431B - main domain register
                    _regs.Imm.Domr = value & 0xFF;
                    return;
                case DselDdomr:     // D,DDOMR 1451B (walker restore 012160: := AM#15)
                    _regs.Dmm.Domr = value & 0xFF;
                    return;
                case DselIadom:     // D,IADOM 1432B - alternative domain (ALT unmodeled)
                    _regs.Imm.Adom = value & 0xFF;
                    return;
                case DselDadom:     // D,DADOM 1452B
                    _regs.Dmm.Adom = value & 0xFF;
                    return;
                case DselIcseg:     // D,ICSEG 1433B - current segment + protect (TSB seg-0 tag source)
                    _regs.Imm.Cseg = value & 0xFF;
                    return;
                case DselDcseg:     // D,DCSEG 1453B (walker 012137 before the TSB write)
                    _regs.Dmm.Cseg = value & 0xFF;
                    return;
                case DselItsb:      // D,ITSB 1435B - TSB page write at the presented slot; UNLOCKS
                    _regs.Imm.TsbWrite(value);
                    LastTsbWrite = _regs.Imm;
                    return;
                case DselIwipgu:    // D,IWIPGU 1436B - broadside write-back (milestone 12:
                                    // ZPGU/ZWIP clear-bit 010643, CPGU/CWIP zero fill 010656)
                    _regs.Imm.WipguWrite(value);
                    return;
                case DselDwipgu:    // D,DWIPGU 1456B (010642 / 010655)
                    _regs.Dmm.WipguWrite(value);
                    return;
                case DselDtsb:      // D,DTSB 1455B (walker 012154/012170)
                    _regs.Dmm.TsbWrite(value);
                    LastTsbWrite = _regs.Dmm;
                    return;
                // D,ISTSB / D,DSTSB: the SEQUENTIAL-TSB top pointer (NEC-01
                // §3.17.8.14 - "0 means that the sequential buffer is empty,
                // 0377 means that it is full ... must be set and updated by
                // software (micro program)"). REAL since milestone B3: it bounds
                // the sequential search. The walker clears it on the hashed
                // write path (012157B) and stores the incremented scratch-slot-6
                // counter on the sequential path (012175B).
                case DselIstsb:     // D,ISTSB 1437B
                    _regs.Imm.Stsb = value & 0xFF;
                    return;
                case DselDstsb:     // D,DSTSB 1457B (walker 012157B := 0, 012175B := counter)
                    _regs.Dmm.Stsb = value & 0xFF;
                    return;
                case DselImcntr:    // D,ICINHLU 1420B = IMCNTR: bit 4 clears the TSB + unlocks
                    _regs.Imm.McntrWrite(value);
                    return;
                case DselDmcntr:    // D,DCINHLU 1440B = DMCNTR (init 20B strobes; walker reset 012200)
                    _regs.Dmm.McntrWrite(value);
                    return;
                case DselTsbInd:    // D,TSBIND 1506B - set/reset the presented entry's indicator
                    (LastTsbWrite ?? _regs.Dmm).TsbIndicator(value);
                    return;
                case DselIcon1:     // D,ICON1 1423B - channel status scrub (unlock; milestone 9)
                    _regs.Imm.Con1Write(value);
                    return;
                case DselDcon1:     // D,DCON1 1443B
                    _regs.Dmm.Con1Write(value);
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
                    _regs.L = value;
                    return;
                case DselR:         // D,R 402B (context load slot 4, 010426)
                    _regs.R = value;
                    return;
                case DselB:         // D,B 403B (context load slot 3, 010425)
                    _regs.B = value;
                    return;
                case DselBmr:
                    // D,BMR 1524B: loads the bit NUMBER the A,BMR/B,BMR decoder
                    // expands (the trap sorter loads the stop code 40B+bit and
                    // clears that S2 bit at 011367).
                    _regs.Bmr = value;
                    return;
                case DselS1:
                    _regs.S1 = value;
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
                    if ((value & ~_regs.S2 & 0x6u) != 0 && _cpu._trapTrail.Count < 32)
                    {
                        _cpu._trapTrail.Add(
                            $"S2 := 0x{value:X} (was 0x{_regs.S2:X}) at CS {Convert.ToString(_cpu.State.Mpc, 8)}B "
                            + $"P=0x{_prefetch.InstructionStart:X8} opcode={Convert.ToString(_prefetch.Opcode, 8)}B"
                            + $" path=[{_cpu.CsTail(40)}]");
                    }
                    _regs.S2 = value;
                    return;
                case DselTe:
                    _regs.Te = value;
                    return;
                case DselTrapOnOff:
                    _regs.TrapOnOff = value;
                    return;
                case DselXst1:
                    // XST1 = "S1, bits 17-19, 21-24, 30-31" (Appendix A). Milestone 1
                    // keeps it as a plain latch; the sub-bit merge into S1 is wired
                    // when a consumer appears.
                    _regs.Xst1 = value;
                    return;
                case DselCar:
                    _regs.Car = value;
                    return;
                case DselDp:
                    // D,DP pushes the two-deep DP stack (guide ch.12: "destination
                    // DP ... will cause DP1 -> DP2 with new contents in DP1").
                    _regs.Dp2 = _regs.Dp;
                    _regs.Dp = value;
                    return;
                case DselLc:
                    _regs.Lc = value;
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
                    _regs.Shc = (uint)(((int)value << 26) >> 26);
                    return;

                case DselTag:
                    // 5015 TAG-OUT code latch; the 3022 dataway is wired at
                    // integration time.
                    _regs.Tag = value;
                    return;
                case DselIodOut:
                    _regs.IodOut = value;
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
                    _regs.S2 = 0;
                    return;

                case DselMmod:
                    // Memory modus - a REAL latch since milestone 5 (the trap
                    // prelude read-modify-writes it: 011343/011345 via
                    // A,XD,MMOD); the MODE has no behavioral model.
                    _regs.Mmod = value;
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
                    _regs.StageMemData(value);
                    return;

                case DselConst:
                    // 000557B and 000562B put the least half of a converted constant here, 000563B and
                    // 000564B a zero.
                    _regs.Constant = value;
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
                    _cpu._setLimWrites++;
                    if (_cpu._setLimFirstCs < 0)
                    {
                        _cpu._setLimFirstCs = address;
                    }
                    return;
                case DselIcClr:     // index counter clear
                    Array.Clear(_regs.IndexCount);
                    return;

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
                    _cpu._unlockWrites++;
                    if (_cpu._unlockFirstCs < 0)
                    {
                        _cpu._unlockFirstCs = address;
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
