//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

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
    public sealed class CpuND500UC
    {
        // ----- ASEL codes (octal in comments; Appendix A A,* rows) -----
        private const int AselAmBase = 0;           // A,AM#n   = 0..37B
        private const int AselAlBase = 0x20;        // A,AL#n   = 40B..77B
        private const int AselData = 0x80;          // A,DATA   = 200B (memory data)
        private const int AselBmBase = 0x100;       // A,BM#n   = 400B..437B (one-hot bit masks)
        private const int AselXdIsts1 = 0x192;      // A,XD,ISTS1 = 622B
        private const int AselXdIcInhLu = 0x198;    // A,XD,ICINHLU = 630B
        private const int AselXdIcInhLl = 0x199;    // A,XD,ICINHLL = 631B
        private const int AselXdIzpa = 0x19F;       // A,XD,IZPA = 637B
        private const int AselXdIwipgu = 0x19B;     // A,XD,IWIPGU = 633B (WIP/PGU broadside - milestone 12;
                                                    // sits between ILADDR 632B and IRADDR 634B, def json rows 410-412)
        private const int AselXdDwipgu = 0x1AB;     // A,XD,DWIPGU = 653B (between DLADDR 652B and DRADDR 654B)
        private const int AselXdDsts1 = 0x1A2;      // A,XD,DSTS1 = 642B
        private const int AselXdDcInhLu = 0x1A8;    // A,XD,DCINHLU = 650B (alias: DMM scratch file)
        private const int AselXdDcInhLl = 0x1A9;    // A,XD,DCINHLL = 651B (alias: DMSTS - milestone 6)
        private const int AselXdDzpa = 0x1AF;       // A,XD,DZPA = 657B
        private const int AselXdIsts0 = 0x193;      // A,XD,ISTS0 = 623B (bit 4 = TSB fault)
        private const int AselXdIsts2 = 0x191;      // A,XD,ISTS2 = 621B (DETAILS: base 62B, sub 020000B=1)
        private const int AselXdIlAddr = 0x19A;     // A,XD,ILADDR = 632B (IMM logical address)
        private const int AselXdIrAddr = 0x19C;     // A,XD,IRADDR = 634B (IMM real address)
        private const int AselXdDsts0 = 0x1A3;      // A,XD,DSTS0 = 643B
        private const int AselXdDsts2 = 0x1A1;      // A,XD,DSTS2 = 641B (DETAILS 011177: base 64B, sub 020000B=1)
        private const int AselXdDrAddr = 0x1AC;     // A,XD,DRADDR = 654B (DMM real address)
        private const int AselXdMistat = 0x1C7;     // A,XD,MISTAT = 707B (micro status - reads 0)
        private const int AselBmr = 0x120;          // A,BMR    = 440B (decoded BMR bit - one-hot)
        // A,XD,BMR = 724B - the RAW bit number. Field-extracted from the image, not guessed:
        // word 001776B's ASEL (bits 134-125) is 0x1D4, and the same extraction gives 440B for
        // 000017B's A,BMR and 20B for 001775B's A,AM#20, which match the known constants.
        private const int AselXdBmr = 0x1D4;
        private const int AselXdDlAddr = 0x1AA;     // A,XD,DLADDR = 652B (DMM logical address)
        private const int AselXdLl = 0x1B0;         // A,XD,LL  = 660B (lower limit register)
        private const int AselXdHl = 0x1B1;         // A,XD,HL  = 661B (higher limit register)
        private const int AselAdNpc = 0x1B2;        // AD,NPC   = 662B (dest = next program counter)
        private const int AselAdIlc = 0x1B6;        // AD,ILC   = 666B (dest = instr look-ahead counter)
        private const int AselAdPc = 0x1C3;         // AD,PC    = 703B (dest = program counter)
        private const int CtxLoadAdPcWord = 0x1131; // 010461B `AD,PC` - the context-load P write (after 010460 AD,NPC)
        private const int AselXdMmod = 0x1C4;       // A,XD,MMOD = 704B (memory modus read-back)
        private const int AselXdTrapInf = 0x1C6;    // A,XD,TRAPINF = 706B (5010 trap information)
        private const int AselXdIndxcBase = 0x1D8;  // A,XD,INDXC#0-3 = 730B-733B (index counters)
        private const int AselXdLc = 0x1F2;         // A,XD,LC  = 762B (loop counter read-back)
        private const int AselXdDisp = 0x1F3;       // A,XD,DISP = 763B ("DISPLACEMENT REG" - milestone 8:
                                                    // the prefetch's inline 4-byte address part; CALL's
                                                    // entry 000317B reads the subroutine address with it)
        private const int AselXdS1 = 0x1C0;         // A,XD,S1  = 700B
        private const int AselXdS2 = 0x1C1;         // A,XD,S2  = 701B
        private const int AselXdTe = 0x1C2;         // A,XD,TE  = 702B
        private const int AselXdPstat = 0x1D5;      // A,XD,PSTAT = 725B ("PREFETCH STATUS" - milestone 9:
                                                    // the MON writer's privilege test 010506B reads bit 1)
        private const int AselXdSarg = 0x1D0;       // A,XD,SARG = 720B
        private const int AselXdLarg = 0x1D1;       // A,XD,LARG = 721B
        private const int AselXdIdat = 0x1F0;       // A,XD,IDAT = 760B "INSTRUCTION MEMORY DATA" (milestone 18:
                                                    //   the 5018 instruction-channel data read-back - ENTT's
                                                    //   program-memory copy sub 007557B reads the I-side MEMRQ)
        private const int AselXdConst = 0x1F1;      // A,XD,CONST = 761B "INSTRUCTION CONSTANT" (milestone 18:
                                                    //   read back COMPLEMENTED - 007560B pairs it with ALU,ADIRC;
                                                    //   see INFERRED item 92)
        private const int AselXdShc = 0x1D3;        // A,XD,SHC = 723B ("SHIFT COUNT REGISTER" read-back,
                                                    // Appendix A row 171; no word in CONT-STORE-10611 uses it)

        // ----- SHCFR (bit 131 = ASEL bit 6, Appendix A row 699 "SHIFT COUNT
        // FROM SH COUNT RG" - milestone 13). Within the REGISTER-FILE mux
        // group (ASEL codes 0-77B: AM#n/AL#n) bit 6 is unused by any select,
        // and the appendix assigns it the SHCFR modifier: the external ARITH
        // shift takes its count from the SHC register instead of the short
        // argument. The GETBF/PUTBF bodies carry it both bare (001531B
        // `SHCFR B,AM#32 ... EXFUNC=12` = raw ASEL 100B) and OR'ed onto a
        // register select (001521B ASEL=122B = SHCFR + A,AM#22, 001532B
        // ASEL=120B = SHCFR + A,AM#20, 001535B ASEL=134B = SHCFR + A,AM#34).
        // In the XD group (600B+) bit 6 is part of the sub-select (SARG=720B
        // etc.) and never a modifier - the strip below is gated to the
        // register-file group only. -----
        private const int AselShcfrLow = 0x40;      // SHCFR combos: raw ASEL 100B-177B
        private const int AselShcfrHigh = 0x7F;
        private const int AselXdIodIn = 0x1E0;      // A,XD,IODIN = 740B
        private const int AselXBase = 0x300;        // A,X#n    = 1400B..1403B
        private const int AselL = 0x380;            // A,L      = 1600B
        private const int AselP = 0x381;            // A,P      = 1601B
        private const int AselB = 0x382;            // A,B      = 1602B
        private const int AselR = 0x383;            // A,R      = 1603B
        private const int AselSp = 0x385;           // A,SP     = 1605B

        // ----- BSEL codes (Appendix A B,* rows) -----
        private const int BselData = 0x40;          // B,DATA   = 100B (memory data on the B bus)
        private const int BselBmr = 0xA0;           // B,BMR    = 240B (decoded BMR bit - one-hot)
        private const int BselBmBase = 0x80;        // B,BM#n   = 200B..237B
        private const int BselAmBase = 0x100;       // B,AM#n   = 400B..437B
        private const int BselAlBase = 0x120;       // B,AL#n   = 440B..477B
        private const int BselExtResult = 0x1C0;    // raw 700B = external ARITH result (INFERRED - see ReadB)
        private const int BselExtResultLeast = 0x1C4;   // raw 704B = ext result LEAST word (milestone 14 - the 001107B D-store collect)
        private const int BselEa1 = 0xC0;           // B,EA1    = 300B (effective address reg 1 - complemented read, see ReadB)
        private const int BselEa2 = 0xC1;           // B,EA2    = 301B (effective address reg 2)

        // ----- DSEL codes (Appendix A D,* rows) -----
        private const int DselXBase = 0x80;         // D,X#n      = 200B..203B
        private const int DselL = 0x101;            // D,L        = 401B (pointer register L)
        private const int DselR = 0x102;            // D,R        = 402B (pointer register R)
        private const int DselB = 0x103;            // D,B        = 403B (pointer register B)
        private const int DselAmBase = 0x180;       // D,AM#n     = 600B..637B
        private const int DselAlBase = 0x200;       // D,AL#n     = 1000B..1037B
        private const int DselAdBase = 0x280;       // D,AD#n     = 1200B..1237B (both halves)
        private const int DselDataIn = 0x348;       // D,DATAIN   = 1510B (data-in hold register)
        private const int DselExtBase = 0x300;      // MMS/cache group 1400B..1477B (no-op,
        private const int DselExtEnd = 0x33F;       //   EXCEPT the carved-out real cells below)
        private const int DselIscrf = 0x316;        // D,ISCRF    = 1426B (IMM scratch file write)
        private const int DselDscrf = 0x326;        // D,DSCRF    = 1446B (DMM scratch file write)
        // ----- Milestone 6: the 5012/5013 MM destinations carved out of the
        // ext group (token-table encodings, base 14/15 + third column >> 10) -----
        private const int DselImcntr = 0x310;       // D,ICINHLU  = 1420B (IMCNTR strobe: bit 4 = TSB clear)
        private const int DselIcon1 = 0x313;        // D,ICON1    = 1423B (control reg 1 - the status scrub)
        private const int DselDcon1 = 0x323;        // D,DCON1    = 1443B
        private const int DselIscfa = 0x317;        // D,ISCFA    = 1427B (also D,IZPA - same code)
        private const int DselIprocc = 0x318;       // D,IPROCC   = 1430B
        private const int DselIdomr = 0x319;        // D,IDOMR    = 1431B
        private const int DselIadom = 0x31A;        // D,IADOM    = 1432B
        private const int DselIcseg = 0x31B;        // D,ICSEG    = 1433B
        private const int DselItsb = 0x31D;         // D,ITSB     = 1435B (TSB page write - unlocks)
        private const int DselIwipgu = 0x31E;       // D,IWIPGU   = 1436B (WIP/PGU broadside write-back -
                                                    // milestone 12; def json row 798 between ITSB and ISTSB)
        private const int DselIstsb = 0x31F;        // D,ISTSB    = 1437B (sequential-TSB top)
        private const int DselDmcntr = 0x320;       // D,DCINHLU  = 1440B (DMCNTR strobe)
        private const int DselDscfa = 0x327;        // D,DSCFA    = 1447B (also D,DZPA)
        private const int DselDprocc = 0x328;       // D,DPROCC   = 1450B
        private const int DselDdomr = 0x329;        // D,DDOMR    = 1451B
        private const int DselDadom = 0x32A;        // D,DADOM    = 1452B
        private const int DselDcseg = 0x32B;        // D,DCSEG    = 1453B
        private const int DselDtsb = 0x32D;         // D,DTSB     = 1455B
        private const int DselDwipgu = 0x32E;       // D,DWIPGU   = 1456B (def json row 814)
        private const int DselDstsb = 0x32F;        // D,DSTSB    = 1457B
        private const int DselTsbInd = 0x346;       // D,TSBIND   = 1506B (set/reset TSB indicator)
        private const int DselLl = 0x330;           // D,LL       = 1460B (lower limit register - real)
        private const int DselHl = 0x331;           // D,HL       = 1461B (higher limit register - real)
        private const int DselS1 = 0x340;           // D,S1        = 1500B
        private const int DselS2 = 0x341;           // D,S2        = 1501B
        private const int DselTe = 0x342;           // D,TE        = 1502B
        private const int DselTrapOnOff = 0x343;    // D,TRAPONOFF = 1503B
        private const int DselMmod = 0x345;         // D,MMOD      = 1505B (memory modus - a REAL
                                                    // latch since milestone 5; bits 0/1/5 are read for
                                                    // ALT and the I-walker probe. The old "(no-op)"
                                                    // label here was stale - see Registers.Mmod.)
        private const int DselTrapClr = 0x347;      // D,TRAPCLR   = 1507B (trap system clear - REAL:
                                                    // clears S2. The old "(no-op)" label was stale;
                                                    // see the handler for why it clears ALL of S2.)
        private const int DselSetLim = 0x344;       // D,SETLIM    = 1504B ("SET LIMIT CONDS FOR HL-LL" - no-op)
        private const int DselIcClr = 0x352;        // D,ICCLR     = 1522B (index counter clear - no-op)
        private const int DselBmr = 0x354;          // D,BMR       = 1524B (bit mask register - bit NUMBER)
        private const int DselXst1 = 0x34A;         // D,XST1      = 1512B
        private const int DselCar = 0x351;          // D,CAR       = 1521B
        private const int DselShc = 0x350;          // D,SHC       = 1520B (shift count register - milestone 13)
        private const int DselIodOut = 0x360;       // D,IODOUT    = 1540B
        private const int DselTag = 0x363;          // D,TAG       = 1543B
        private const int DselCsCnt = 0x364;        // D,CSCNT     = 1544B (5015 CS control - no-op)
        private const int DselDp = 0x366;           // D,DP        = 1546B
        // ----- DSEL IS STRUCTURED, NOT A FLAT TABLE (carved 2026-09-28, plan item 6.1) -----
        // NEC-01 p.45, the primary manual, splits the 10-bit field:
        //   bits 115-113 = 6 -> "XD1 = XD ALU TRANSFER"    (XD operand through the integer ALU,
        //                                                   ALU output written to the destination)
        //   bits 115-113 = 7 -> "XD2 = XD NO ALU TRANSFER" (XD operand routed STRAIGHT to the
        //                                                   destination, bypassing the ALU;
        //                                                   mnemonic XDMOV)
        //   bits 112-110 = XD group (the destination MODULE)
        //   bits 109-106 = function number within that module
        // So a "raw" code is not an unknown destination - it is a KNOWN module/function that
        // Appendix A's flat mnemonic list happens not to spell out. Decode it, do not guess from
        // which other fields the word carries. All three codes below were called "no Appendix A
        // mnemonic exists" and inferred from company: two of the three inferences were wrong.
        private const int DselRaw1514 = 0x34C;      // DSEL 1514B = group 6, module 4, function 12.
                                                    // Module 4 is the STATUS/TRAP/SLICE module -
                                                    // its functions 0-10 are S1, S2, TE, TRAPONOFF,
                                                    // SETLIM, MMOD, TSBIND, TRAPCLR, DATAIN,
                                                    // DATAIN2, XST1, and Appendix A simply stops at
                                                    // 10. This is the slot after XST1, NOT a
                                                    // prefetch strobe: the prefetch/control-store
                                                    // destinations (IODOUT, CSWA, CSBRK, TAG,
                                                    // CSCNT, DP) are module 6. The old "INFERRED
                                                    // prefetch-start strobe" read came from the
                                                    // word also carrying PRF,START - company, not
                                                    // evidence. Still counted no-op: the module is
                                                    // certain, the function is not.
        private const int DselUnlock = 0x36D;       // UNLOCK      = 1555B (drop 3022 STATUS bit 5)
        private const int DselLc = 0x370;           // D,LC        = 1560B
        private const int DselRaw1513 = 0x34B;      // DSEL 1513B = group 6, module 4, function 11 -
                                                    // the other unnamed slot in the STATUS/TRAP/SLICE
                                                    // module, between XST1 (fn 10) and 1514B (fn 12).
                                                    // Same correction as 1514B: not a prefetch strobe.
                                                    // Counted no-op; module certain, function not.
        private const int DselRaw1762 = 0x3F2;      // DSEL 1762B IS NAMED: group 7 = XDMOV, module 7,
                                                    // function 2 -> D,CONST, the CONSTANT REGISTER,
                                                    // written bypassing the ALU. Clearing bit 113 gives
                                                    // the group-6 form 1562B, which Appendix A does
                                                    // spell as D,CONST - the table lists no group-7
                                                    // code at all because every one of them is derived.
                                                    // This repo's own labelled listing already decoded
                                                    // the word correctly:
                                                    //   007557: ALU,A-1 A,XD,IDAT XDMOV D,CONST MEM,RD4 ...
                                                    //   007560: ALU,ADIRC A,XD,CONST D,AM#20 POPRET
                                                    // i.e. CONST := IDAT, then AM#20 := complement(CONST).
                                                    // STILL COUNTED NO-OP, and that is now a known
                                                    // defect rather than an unknown - see the case body.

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
        public IMicroMemory? Memory;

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
        /// The MM channel that took the most recent D,ITSB/D,DTSB write - the
        /// target of a following D,TSBIND strobe (the data walker's 012154 ->
        /// 012155 idiom; INFERRED item 34).
        /// </summary>
        private MmsChannel? _lastTsbWrite;

        /// <summary>Capacity of the walker branch ring (see the hook before the
        /// sequencer). Sized to hold several complete walks.</summary>
        private const int WalkTrailSize = 64;

        /// <summary>The walker branch ring; null disables the hook entirely so it
        /// costs one null test per microword when it is not wanted.</summary>
        private readonly string[]? _walkTrail =
            Environment.GetEnvironmentVariable("ND500UC_WALKTRAIL") != null ? new string[WalkTrailSize] : null;

        /// <summary>Unwrapped write cursor for <see cref="WalkTrail"/>.</summary>
        private long _walkTrailNext;

        // ── MACRO-INSTRUCTION TRACE (ND500UC_ITRACE_*) ────────────────────────────────────────
        //
        // WHY THIS EXISTS (2026-09-26, plan item T2.2a). The FUNCTIONAL lane has
        // ND500_ITRACE_WINDOW + ND500_ITRACE_FRAMEWORDS and this lane had nothing equivalent, so
        // lane comparison at instruction level only ever worked in one direction. That gap blocked
        // the NC-A06 chain hunt twice: an address watch CANNOT follow a frame slot, because the
        // slot lives on the stack and its physical address is reused by every frame reaching the
        // same depth (measured: a watch on it caught 19 writes from all over the program and none
        // from the routine under study).
        //
        // WHERE IT SAMPLES, AND WHY THAT EXACT POINT. At `jmpmapFamily && w.Prf == PrfEop` - the
        // condition this file ALREADY uses, a few lines below, to mean "instruction boundary"
        // ("the completed instruction has advanced P"). So the registers on a row are the state
        // AFTER the instruction that just completed. That matches the functional lane's rows,
        // which is the point: its row #11 shows P=0x080251BA with W1=0x000000F0 and row #12 shows
        // P=0x080251BD with W1=0x10003A10, the value the 0x251BA load produced. Sampling one
        // boundary either side would shift every row by one instruction and make a lane diff
        // meaningless while still looking plausible.
        //
        // ── TWO LIMITATIONS, BOTH MEASURED 2026-09-27. READ THESE BEFORE TRUSTING A ROW. ──
        //
        // (1) **P IS THE HARDWARE P, NOT ALWAYS THE NEXT INSTRUCTION'S ADDRESS.** On this machine P
        // is not moved by operand consumption - only `AD,PC` moves it - so at a boundary P can
        // TRAIL the next instruction's start by the operand bytes not yet consumed. Measured
        // against a verified disassembly:
        //     instruction at 0x08000616 (3 bytes)  -> row P=0x08000619   exact
        //     instruction at 0x08000619 (3 bytes)  -> row P=0x0800061B   trails by 1
        //     instruction at 0x08000624 (6 bytes)  -> row P=0x08000627   trails by 3
        // The lag equals the un-consumed operand size. Rows are still ordered and their register
        // values are still right; but do NOT read a row's P as an instruction address, and do not
        // conclude a boundary exists where a row says one does. Where instructions are short and
        // carry no trailing operand (the 0x080251BA/BD pair) P comes out exact.
        //
        // (2) **A P WINDOW CANNOT TELL PROCESSES APART.** Logical addresses repeat across
        // processes: NC's code and the SWAPPER's both live at 0x0800xxxx in their own segments, so
        // a window there catches both. Measured: a window on 0x08000610-0x08000640 returned 5082
        // rows and EVERY ONE had B in segment 1 (0x08024774, 0x080243D0, 0x080243F0) - the other
        // process - while NC's own frame (B=0x144) never appeared. A window that looks like it is
        // watching one routine can be watching a different program entirely. **Use B, or L, to
        // tell them apart**, which is why L is on every row: at a routine's entry L is the return
        // address, so it names the actual CALLER instead of leaving it to a static guess.

        /// <summary>Ring capacity for the macro-instruction trace.</summary>
        private const int ITraceSize = 4096;

        /// <summary>
        /// The macro-instruction trace ring; null disables the hook, so it costs one null test per
        /// microword when unarmed.
        /// </summary>
        private readonly string[]? _iTrace =
            Environment.GetEnvironmentVariable("ND500UC_ITRACE_WINDOW") != null ? new string[ITraceSize] : null;

        /// <summary>Unwrapped write cursor for <see cref="ITrace"/>.</summary>
        private long _iTraceNext;

        /// <summary>Low bound of the P window, inclusive.</summary>
        private readonly uint _iTraceLow = ParseITraceBound(0);

        /// <summary>High bound of the P window, inclusive.</summary>
        private readonly uint _iTraceHigh = ParseITraceBound(1);

        /// <summary>
        /// Byte offsets from B whose words are captured on each row, or null for none.
        /// </summary>
        private readonly uint[]? _iTraceFrameWords = ParseITraceFrameWords();

        /// <summary>
        /// Parses one end of <c>ND500UC_ITRACE_WINDOW</c>, given as <c>lo-hi</c> in hex.
        /// </summary>
        /// <param name="which">
        /// 0 for the low bound, 1 for the high bound.
        /// </param>
        /// <returns>
        /// The bound, or 0 for the low end and <c>uint.MaxValue</c> for the high end when the value
        /// is missing or unparsable - an unusable window traces everything rather than nothing,
        /// because a silently empty trace reads as "the code never ran".
        /// </returns>
        private static uint ParseITraceBound(int which)
        {
            string? raw = Environment.GetEnvironmentVariable("ND500UC_ITRACE_WINDOW");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                int dash = raw.IndexOf('-');
                if (dash > 0)
                {
                    string part = (which == 0 ? raw.Substring(0, dash) : raw.Substring(dash + 1)).Trim();
                    if (part.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        part = part.Substring(2);
                    }
                    if (uint.TryParse(part, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out uint v))
                    {
                        return v;
                    }
                }
            }
            return which == 0 ? 0u : uint.MaxValue;
        }

        /// <summary>
        /// Parses <c>ND500UC_ITRACE_FRAMEWORDS</c>, a comma-separated list of hex byte offsets from
        /// B, matching the functional lane's knob of the same name.
        /// </summary>
        /// <returns>
        /// The offsets, or null when none are given.
        /// </returns>
        private static uint[]? ParseITraceFrameWords()
        {
            string? raw = Environment.GetEnvironmentVariable("ND500UC_ITRACE_FRAMEWORDS");
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }
            string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var list = new System.Collections.Generic.List<uint>(parts.Length);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    p = p.Substring(2);
                }
                if (uint.TryParse(p, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint v))
                {
                    list.Add(v);
                }
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        /// <summary>
        /// Trigger PC for <c>ND500UC_ITRACE_ARM</c>, or 0 when recording starts immediately.
        /// </summary>
        private readonly uint _iTraceArmPc = ParseArmSpec(0);

        /// <summary>
        /// Hit count at which the trigger arms recording.
        /// </summary>
        private readonly long _iTraceArmCount = ParseArmSpec(1);

        /// <summary>Times the trigger PC has been seen so far.</summary>
        private long _iTraceArmSeen;

        /// <summary>
        /// True when the ring should hold the EARLIEST rows and stop, rather than the latest.
        /// </summary>
        private readonly bool _iTraceKeepFirst =
            Environment.GetEnvironmentVariable("ND500UC_ITRACE_KEEPFIRST") == "1";

        /// <summary>True once the trigger has fired (or when there is no trigger).</summary>
        private bool _iTraceArmed;

        /// <summary>
        /// Parses <c>ND500UC_ITRACE_ARM</c>, given as <c>hexPc:decimalCount</c>.
        /// </summary>
        /// <param name="which">
        /// 0 for the PC, 1 for the count.
        /// </param>
        /// <returns>
        /// The PC (0 when unset) or the count (0 when unset).
        /// </returns>
        /// <remarks>
        /// WHY THIS EXISTS (2026-09-27). The NC-A06 divergence is at the 58th allocation of 848: the
        /// two lanes agree exactly up to there and fork immediately after. A last-N ring cannot hold
        /// it, because millions of instructions follow; a keep-first ring cannot either, because it
        /// fills with startup long before. Arming on the 57th hit of the allocator's entry puts the
        /// ring exactly where the decision is. An UNPARSABLE value records from the start rather than
        /// never, so a typo cannot masquerade as "the trigger never fired".
        /// </remarks>
        private static uint ParseArmSpec(int which)
        {
            string? raw = Environment.GetEnvironmentVariable("ND500UC_ITRACE_ARM");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                int colon = raw.IndexOf(':');
                if (colon > 0)
                {
                    string pcPart = raw.Substring(0, colon).Trim();
                    if (pcPart.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        pcPart = pcPart.Substring(2);
                    }
                    if (uint.TryParse(pcPart, System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out uint pc)
                        && uint.TryParse(raw.Substring(colon + 1).Trim(), out uint n))
                    {
                        return which == 0 ? pc : n;
                    }
                }
            }
            return 0;
        }

        /// <summary>
        /// Records one row of the macro-instruction trace, if P is inside the window.
        /// </summary>
        /// <remarks>
        /// Field names and order deliberately mirror the functional lane's rows (P, B, R, W1..W4,
        /// then the frame words) so the two can be diffed line for line rather than by eye. A frame
        /// word that cannot be translated prints dashes, never a zero, because zero is a real value
        /// in the structures this was built to inspect.
        /// </remarks>
        private void RecordITrace()
        {
            uint p = Regs.P;

            // ── THE ARM TRIGGER (ND500UC_ITRACE_ARM=hexPc:count). Counted BEFORE the window test, so
            // the trigger PC does not have to be inside the window being recorded - the point is to
            // arm on one address and then watch a DIFFERENT range.
            if (_iTraceArmPc != 0 && !_iTraceArmed)
            {
                if (p == _iTraceArmPc)
                {
                    _iTraceArmSeen++;
                    if (_iTraceArmSeen >= _iTraceArmCount)
                    {
                        _iTraceArmed = true;
                    }
                }
                if (!_iTraceArmed)
                {
                    return;
                }
            }

            // KEEP-FIRST (ND500UC_ITRACE_KEEPFIRST=1): stop once the ring is full, so it holds the
            // EARLIEST rows after arming instead of the latest. With ND500UC_ITRACE_ARM this is the
            // combination that reaches a divergence: armed at the last agreeing event, the interesting
            // instructions are the NEXT few hundred, and a last-N ring throws exactly those away -
            // measured, 23935 rows recorded and the first 19839 discarded.
            if (_iTraceKeepFirst && _iTraceNext >= ITraceSize)
            {
                return;
            }

            if (p < _iTraceLow || p > _iTraceHigh)
            {
                return;
            }

            var sb = new System.Text.StringBuilder(160);
            sb.Append("P=0x").Append(p.ToString("X8"))
              .Append(" L=0x").Append(Regs.L.ToString("X8"))
              .Append(" B=0x").Append(Regs.B.ToString("X8"))
              .Append(" R=0x").Append(Regs.R.ToString("X8"));
            for (int i = 0; i < 4; i++)
            {
                sb.Append(" W").Append(i + 1).Append("=0x").Append(Regs.X[i].ToString("X8"));
            }

            // D1 and D2 as {high,low} pairs. ADDED 2026-09-27 because a two-word DESCRIPTOR travels
            // in a double register here - NC-A06 stores its chain head with `d1 =: b.0x48`, so the
            // value that eventually faults passes through D1 and was invisible on a W-only row.
            // Printed as AM#n/AL#n (high/low) rather than as a float, since the program is moving
            // eight bytes of pointer-and-length, not arithmetic.
            sb.Append(" D1=").Append(Regs.Am[0].ToString("X8")).Append(':').Append(Regs.Al[0].ToString("X8"));
            sb.Append(" D2=").Append(Regs.Am[1].ToString("X8")).Append(':').Append(Regs.Al[1].ToString("X8"));

            if (_iTraceFrameWords != null && Memory != null)
            {
                for (int i = 0; i < _iTraceFrameWords.Length; i++)
                {
                    uint la = Regs.B + _iTraceFrameWords[i];
                    sb.Append(" b.0x").Append(_iTraceFrameWords[i].ToString("X")).Append('=');
                    MmsResult mr = Regs.Dmm.TranslateForInspection(la, false, out uint phys);
                    if (mr != MmsResult.Hit && mr != MmsResult.Bypass)
                    {
                        sb.Append("----").Append(mr.ToString());
                        continue;
                    }
                    try
                    {
                        sb.Append("0x").Append(Memory.Read(phys, 4).ToString("X8"));
                    }
                    catch (Exception)
                    {
                        sb.Append("--------");
                    }
                }
            }

            _iTrace![(int)(_iTraceNext % ITraceSize)] = sb.ToString();
            _iTraceNext++;
        }

        /// <summary>
        /// The macro-instruction trace, oldest first. Empty unless
        /// <c>ND500UC_ITRACE_WINDOW</c> is set.
        /// </summary>
        /// <remarks>
        /// The total recorded count is <see cref="ITraceCount"/>; when it exceeds the ring size the
        /// earliest rows are gone, and the caller is expected to say so rather than presenting a
        /// wrapped ring as a complete trace.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<string> ITrace
        {
            get
            {
                var list = new System.Collections.Generic.List<string>(ITraceSize);
                if (_iTrace == null)
                {
                    return list;
                }
                long start = _iTraceNext > ITraceSize ? _iTraceNext - ITraceSize : 0;
                for (long n = start; n < _iTraceNext; n++)
                {
                    string? row = _iTrace[(int)(n % ITraceSize)];
                    if (row != null)
                    {
                        list.Add(row);
                    }
                }
                return list;
            }
        }

        /// <summary>
        /// Total rows recorded, which keeps counting past the ring size.
        /// </summary>
        public long ITraceCount => _iTraceNext;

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
        /// The walker's branch decisions, oldest first: for each decision word,
        /// both ALU operands, the resolved condition, both candidate successors
        /// and the selected one. Empty unless ND500UC_WALKTRAIL is set.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<string> WalkTrail
        {
            get
            {
                var list = new System.Collections.Generic.List<string>(WalkTrailSize);
                if (_walkTrail == null)
                {
                    return list;
                }
                long count = _walkTrailNext < WalkTrailSize ? _walkTrailNext : WalkTrailSize;
                for (long i = _walkTrailNext - count; i < _walkTrailNext; i++)
                {
                    string? s = _walkTrail[(int)(i % WalkTrailSize)];
                    if (s != null)
                    {
                        list.Add(s);
                    }
                }
                return list;
            }
        }

        /// <summary>
        /// Set while the CURRENT word's XRES delivers a DOUBLE (64-bit) pair
        /// (milestone 12: EX,CTF DOUBLE / EX,APIMUL DOUBLE on the integer-
        /// divide path 001212B/001217B/001421B): a same-word D,AD#n then
        /// writes AM#n := MOST word (the result bus) and AL#n := the unit's
        /// LEAST word - the float bus's most/least delivery. Plain (non-pair)
        /// AD writes keep the milestone-1 both-halves semantics.
        /// </summary>
        private bool _xresPairDelivery;

        /// <summary>
        /// Set while the current word delivers a SINGLE (non-pair) XRES
        /// result under the D-twin XBL shape (milestone 19, INFERRED item
        /// 98): an AD#n destination then takes the XBL latch as its LEAST
        /// half instead of the result-bus value - D LOOPD's decrement
        /// 002261B (`EX,SUM XRES D,AD#20`, NO DOUBLE) rewrites only the
        /// index's MOST word while the least half (parked on the XBL latch
        /// by the entry read / the register delivery) passes through
        /// unchanged. Gated on the prefetch shape so every previously
        /// executed single-XRES AD write keeps the both-halves semantics.
        /// </summary>
        private bool _xresXblLeastToAd;

        /// <summary>
        /// Whether the LAST executed external function delivered a 64-bit PAIR
        /// (A1, 2026-09-02). The transcendental routines compute on one word
        /// (<c>A,AM#11 B,AM#35 TYP,F EX,MUL DOUBLE</c>, no XRES) and collect on
        /// the next (<c>D,AD#11 NEXT W,EXT XRES</c>, no EXACT). The per-word
        /// <see cref="_xresPairDelivery"/> is false on that collect word, so
        /// AD#11 took the MOST word twice and every intermediate lost its
        /// least half - measured as D EXP/ALOG results with single-precision
        /// accuracy and a least word of exactly 0. A collect word inherits the
        /// pair-ness of the function it collects.
        /// </summary>
        private bool _lastExResultIsPair;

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
            // TSBIND that belongs to the previous run, and the _xres/_lastExResultIsPair
            // trio decide whether a collect word delivers a PAIR - carrying them across a
            // reset makes the first external result of the new run depend on the last one
            // of the old.
            _lastTsbWrite = null;
            _xresPairDelivery = false;
            _xresXblLeastToAd = false;
            _lastExResultIsPair = false;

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

        // ── The CS RING: the last 512 microword addresses executed
        // (diagnostic, 2026-08-19). The fault trail says WHERE a fault
        // happened; when two faults sit at the same microword for the same
        // macro instruction, only the path BETWEEN them says which one issued
        // the second - the trap force, the walker, a restart, or the word
        // itself re-running. Same tool the OracleRunner has had all along,
        // which is how a mis-dispatch is normally spotted in one glance.
        private readonly ushort[] _csRing = new ushort[512];
        private readonly uint[] _csRingP = new uint[512];
        private int _csRingCount;

        /// <summary>The last executed microword addresses, oldest first (at
        /// most 512). Diagnostic only - nothing in the engine reads it.</summary>
        public ushort[] CsRing()
        {
            int n = _csRingCount < _csRing.Length ? _csRingCount : _csRing.Length;
            ushort[] outp = new ushort[n];
            int start = _csRingCount - n;
            for (int i = 0; i < n; i++)
            {
                outp[i] = _csRing[(start + i) % _csRing.Length];
            }
            return outp;
        }

        // ══ THE AM#37 CALL-TRANSFER INTERLOCK INSTRUMENT (2026-08-24) ══════════
        //
        // WHAT AM#37 IS. Carved by scanning ALL 8192 RAW words of
        // CONT-STORE-10611 for DSEL (bits 115-106) == 0637B = D,AM#37; the
        // immediates come from the raw CS0/SARG part too, so none of this rests
        // on the rendered .md listing. EXACTLY EIGHT words write it:
        //
        //   002346B  ALU,FZRO  D,AM#37                       AM#37 :=  0
        //            the CALL transfer word, one after 002345B `A,P D,L
        //            SET COND,ENTER PRF,START`. The only word that writes an
        //            UNCONDITIONAL zero (002414B below can produce one, but only
        //            if the value it copies happens to be zero).
        //   002414B  ALU,BDIR AD,PC B,AL#37 D,AM#37
        //            JMPMAP PRF,EOP                          AM#37 := AL#37
        //            the 002412B-002414B return: PC and the interlock are both
        //            RESTORED from AL#37, so its value is data, not a constant.
        //   002450B  ALU,FONE  D,AM#37  JMPMAP PRF,EOP       AM#37 := -1
        //   002453B  SARG=177777 D,AM#37                     AM#37 := -1
        //            the ENTER/ENTS completion words - the call transfer is over.
        //   010542B  SARG=177777 D,AM#37                     AM#37 := -1
        //   011370B  SARG=177777 D,AM#37 SET COND,TRAP
        //            JSR 011340 PRF,CLEAR                    AM#37 := -1
        //            the page-fault walk tail's NO-CALL-IN-FLIGHT arm (reached
        //            from 010200B/010202B/010301B/012336B/012340B).
        //   011734B  SARG=177777 D,AM#37                     AM#37 := -1
        //   011624B  SARG=000001 D,AM#37 MEM,RD4             AM#37 := +1
        //            the THA trap-vector handler read (011622B-011626B) - the
        //            "a trap handler is now being entered" mark that 011617B
        //            (`A-1 A,AM#37 COND,MZRO`) reads as the double-trap test.
        //
        // Readers agree on the tri-state 0 / +1 / -1: 002356B and 002474B and
        // 012416B/012425B test ==0, 011617B/012357B/000330B test ==1, 012312B
        // tests the SIGN. The walk tail spells the meaning out:
        //   012335B  A,AM#37 ... (latch AM#37 == 0)
        //   012336B  C,SEQ T,NEXT F,JMP 011370B
        //            AM#37 == 0 -> 012337B `A,AM#36 D,DP` = resume the CALL at
        //                          its saved anchor
        //            AM#37 != 0 -> 011370B, P kept as it stands
        // So AM#37 == 0 means EXACTLY "a CALL transfer is in flight and AM#36
        // holds its restart anchor". Nothing else ever writes the zero.
        //
        // WHY THE GATE EXISTS. The instruction-MMU capability walk ends at
        // 012251B-012253B: `AM#34 := capability halfword`, and if bit 15
        // (indirect - a monitor call / another domain) is set it jumps to
        // 002354B. There 002356B `A,AM#37 SET COND,MZRO` + 002357B
        // `C,SEQ T,NEXT F,JMP 002353B` demand AM#37 == 0, i.e. the indirect
        // capability is only legal as the target of a CALL; anything else falls
        // into 002353B `S2 |= BM#3` = instruction sequence error. The ISE traps,
        // the THA-VEC lookup runs, and a zero handler prints TRAP HANDLER
        // MISSING. So the ISE arm is the microcode CORRECTLY refusing an entry
        // into segment 31 that did not come through a CALL - it is a detector,
        // not a defect, and zeroing AM#37 to make it pass would only hide
        // whatever put P into segment 31 outside a CALL.
        //
        // MEASURED over a whole cpu-stat boot: 88 gate visits whose last AM#37
        // writer was 002346B PASSED; the 2 whose last writer was 011370B /
        // 011624B took the ISE arm, and that is the whole TRAP HANDLER MISSING
        // failure. What is NOT yet pinned is which upstream path put P into
        // segment 31 on those 2 - the candidates are the MM-failure rollback
        // below (which can still fall back on a cross-process
        // Prefetch.InstructionStart) and 011626B's PRF,START at the trap
        // handler. This instrument records, at every gate visit, the microword
        // that last wrote AM#37 plus P and the tick, so ONE boot names it
        // instead of another round of inference.

        /// <summary>Control-store address of 002356B - the monitor-call
        /// capability gate (<c>A,AM#37 SET COND,MZRO</c>).</summary>
        public const int MonCapGateCs = 0x4EE;

        /// <summary>Control-store address of 002353B - the instruction-sequence
        /// error arm (<c>S2 |= BM#3</c>) the gate falls into.</summary>
        public const int IseArmCs = 0x4EB;

        /// <summary>DSEL code for <c>D,AM#37</c> (0637B) - the interlock register.</summary>
        private const int DselAm37 = DselAmBase + 31;

        /// <summary>
        /// Sentinel for <see cref="Am37LastWriterCs"/> meaning the ENGINE wrote AM#37, not a
        /// microword.
        /// </summary>
        /// <remarks>
        /// The D6 P-resume workaround writes <c>Regs.Am[31]</c> directly at a frame-push boundary,
        /// outside any microword. Until 2026-09-28 it bypassed this instrument completely, so
        /// <see cref="Am37LastWriterCs"/> went on naming the last MICROWORD and the gate diagnostic
        /// attributed the value to a microword when this C# line had actually written it - the
        /// instrument built to identify the last writer was being lied to by the one writer it could
        /// not see. Negative so it can never collide with a control-store address, and distinct from
        /// the -1 that means "nothing has written it".
        /// </remarks>
        public const int Am37EngineWriterCs = -2;

        /// <summary>Control-store address of the microword that most recently
        /// wrote AM#37, <see cref="Am37EngineWriterCs"/> when the engine wrote it
        /// outside any microword, or -1 when none has. This is the single fact the
        /// two failing gate visits needed and did not have.</summary>
        public int Am37LastWriterCs = -1;

        /// <summary>The value that writer put into AM#37.</summary>
        public uint Am37LastWriterValue;

        /// <summary>The tick at which AM#37 was last written.</summary>
        public long Am37LastWriterTick;

        /// <summary>P at the moment AM#37 was last written.</summary>
        public uint Am37LastWriterP;

        /// <summary>One recorded visit to 002356B / 002353B.</summary>
        public struct Am37GateVisit
        {
            /// <summary>The visited control-store address (002356B or 002353B).</summary>
            public ushort Cs;

            /// <summary>The microword that last wrote AM#37 before this visit, or -1.</summary>
            public int WriterCs;

            /// <summary>AM#37 as the gate sees it.</summary>
            public uint Am37;

            /// <summary>AM#34 - the capability halfword 012251B fetched.</summary>
            public uint Cap;

            /// <summary>P at the visit.</summary>
            public uint P;

            /// <summary>The engine tick.</summary>
            public long Tick;
        }

        // A RING, not a first-N cap: a boot reaches the gate ~90 times and the
        // interesting ones are the LAST few, exactly the lesson the 2026-08-23
        // handoff records ("a first-N cap is not a ring").
        private readonly Am37GateVisit[] _am37Gates = new Am37GateVisit[64];
        private int _am37GateCount;

        /// <summary>
        /// How many times the engine's D6 P-resume workaround has written AM#37 outside a microword.
        /// </summary>
        /// <remarks>
        /// Zero means the island never fired in this run, which is worth knowing before anyone
        /// reasons about what AM#37 held. See the write site for why it is not simply deleted.
        /// </remarks>
        public int Am37EngineWriteCount => _am37EngineWrites;

        private int _am37EngineWrites;

        /// <summary>
        /// How many times <c>D,SETLIM</c> executed while limit checking is not modelled.
        /// </summary>
        /// <remarks>
        /// Non-zero means the microcode asked for LL/HL limit conditions to be set and the engine
        /// did nothing, so a bounds check downstream branched on whatever the conditions already
        /// held. Zero means the mechanism is never reached on the paths exercised, which is what
        /// makes turning this into a loud refusal safe. Plan item 1.3.
        /// </remarks>
        public int SetLimWriteCount => _setLimWrites;

        /// <summary>
        /// How many times the SP (saved-P) latch fired at the context-load <c>AD,PC</c> word.
        /// </summary>
        /// <remarks>
        /// Plan item 1.2. The latch is keyed on a control-store ADDRESS, so zero firings in a run
        /// that performed a context switch means the address match has stopped matching - the
        /// silent half of the failure. See also <see cref="CtxLoadWordWasPatched"/>.
        /// </remarks>
        public int SpLatchLoadCount => _spLatchLoads;

        /// <summary>
        /// Whether the word at the context-load <c>AD,PC</c> address differs from the image loaded
        /// at construction.
        /// </summary>
        /// <remarks>
        /// True means a control-store patch has changed the word the SP latch is keyed on, so the
        /// address match is a claim about a word nobody reasoned about. Evaluated the first time the
        /// latch fires; false before that and when no patch has happened.
        /// </remarks>
        public bool CtxLoadWordWasPatched => _ctxLoadWordPatched;

        private int _spLatchLoads;

        private readonly ulong _ctxLoadWordHiAtLoad;

        private readonly ulong _ctxLoadWordMidAtLoad;

        private readonly ushort _ctxLoadWordArgAtLoad;

        private bool _ctxLoadWordChecked;

        private bool _ctxLoadWordPatched;

        /// <summary>Control-store address of the first <c>D,SETLIM</c>, or -1.</summary>
        public int SetLimFirstCs => _setLimFirstCs;

        private int _setLimWrites;

        private int _setLimFirstCs = -1;

        /// <summary>
        /// How many times <c>UNLOCK</c> executed while the 3022 interface lock is not modelled.
        /// </summary>
        /// <remarks>
        /// Plan item 3D.2. Non-zero means the microcode asked to drop 5ILOCK and nothing happened,
        /// which is why the production card clears the lock on TAG 5 instead and why the two 3022
        /// models disagree. Two microwords carry it, <c>007775</c> and <c>011404</c>.
        /// </remarks>
        public int UnlockWriteCount => _unlockWrites;

        /// <summary>Control-store address of the first <c>UNLOCK</c>, or -1.</summary>
        public int UnlockFirstCs => _unlockFirstCs;

        private int _unlockWrites;

        private int _unlockFirstCs = -1;

        /// <summary>Number of times 002356B / 002353B have been reached.</summary>
        public int Am37GateVisitCount => _am37GateCount;

        /// <summary>Gate visits recorded so far, oldest first (at most 64).</summary>
        public Am37GateVisit[] Am37Gates()
        {
            int n = _am37GateCount < _am37Gates.Length ? _am37GateCount : _am37Gates.Length;
            Am37GateVisit[] outp = new Am37GateVisit[n];
            int start = _am37GateCount - n;
            for (int i = 0; i < n; i++)
            {
                outp[i] = _am37Gates[(start + i) % _am37Gates.Length];
            }
            return outp;
        }

        /// <summary>
        /// Names an AM#37 writer for a report.
        /// </summary>
        /// <remarks>
        /// An engine write must never render as an octal control-store address, because that is
        /// exactly the confusion this instrument exists to prevent.
        /// </remarks>
        /// <param name="writerCs">
        /// A control-store address, <see cref="Am37EngineWriterCs"/>, or -1 for none.
        /// </param>
        /// <returns>
        /// A human-readable description of the writer.
        /// </returns>
        private static string DescribeAm37Writer(int writerCs)
        {
            if (writerCs == Am37EngineWriterCs)
            {
                return "THE ENGINE (C# frame-push workaround, NOT a microword - plan item 1.1)";
            }
            if (writerCs < 0)
            {
                return "none";
            }
            return "CS " + Convert.ToString(writerCs, 8) + "B";
        }

        /// <summary>The most recent gate visit formatted for a report, or a
        /// "never reached" line. Built only when something asks.</summary>
        public string Am37GateReport()
        {
            if (_am37GateCount == 0)
            {
                return "AM#37 gate (002356B/002353B): never reached";
            }
            Am37GateVisit v = _am37Gates[(_am37GateCount - 1) % _am37Gates.Length];
            return $"AM#37 gate at CS {Convert.ToString(v.Cs, 8)}B: AM#37=0x{v.Am37:X8} "
                + $"written by {DescribeAm37Writer(v.WriterCs)} "
                + $"cap(AM#34)=0x{v.Cap:X8} P=0x{v.P:X8} t={v.Tick} "
                + $"({(v.Am37 == 0 ? "PASS arm" : "ISE arm")}), {_am37GateCount} visits total";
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
            bool exUnknown = false;
            _xresPairDelivery = false;
            _xresXblLeastToAd = false;
            if (w.ExAct != 0 && w.CAlu == 0)
            {
                Regs.ExternalUnitOps++;
                exUnknown = !ExecuteExternalOp(in w, a, b, typ);
                _lastExResultIsPair = !exUnknown && _xresPairDelivery;
            }
            else if (w.XRes != 0 && w.CAlu == 0)
            {
                // A collect word (XRES, no EXACT) delivers what the last
                // function produced - a pair if that was a DOUBLE op. See the
                // _lastExResultIsPair remarks (A1, 2026-09-02).
                _xresPairDelivery = _lastExResultIsPair;
            }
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
                    _xresXblLeastToAd = !_xresPairDelivery && w.ExAct != 0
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
                else if (_xresPairDelivery && w.XRes != 0 && !exUnknown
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
                ExecuteMemoryRequest(in w, result, typ, condDelayed, aaActive, aaOut, address);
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
        /// Issues one EXACT operation into the external ARITH unit (milestone
        /// 7). Returns false when the operation is not modeled (DOUBLE/BCD
        /// EXUNIT, or an unimplemented EXFUNC code) - the caller's XRES guard
        /// then protects macro destinations from a silent wrong 0.
        /// </summary>
        /// <remarks>
        /// The EXFUNC inventory and the issue/collect model are documented on
        /// <see cref="ExtArith"/>. Notable type dispatch: EX,MUL (30B) is float
        /// under TYP,F and 32-bit integer otherwise (the W* issue word 000057B
        /// is ORT-typed, the F* entry 000060B carries TYP,F). The shifts and
        /// EX,UCTF keep their milestone-5 semantics verbatim (delegated to
        /// <see cref="ExecuteExternal"/>), now routed through the unit's
        /// result register so a later collect word can read them too.
        /// </remarks>
        private bool ExecuteExternalOp(ref readonly Microword w, uint a, uint b, int typ)
        {
            // EXUNIT 1 = DOUBLE float, 2 = BCD (Appendix A rows 546/336). The
            // per-function guards below refuse the ops whose DOUBLE form needs
            // the unmodeled 64-bit float-bus plumbing (MV,DTOXBL/DTOXBM
            // most/least latches, the 'A,A#n/'B,A#n double register selects)
            // or the BCD board - milestone 7 ships the SINGLE family; D is
            // deferred honestly (survey §1.6: for D even the functional CPU is
            // not a valid oracle - host-math only). The shifts and UCTF accept
            // ANY EXUNIT: the milestone-5 semantics never looked at it, and
            // the trap sorter's TRAPN extraction word 011262B is literally
            // `EX,UCTF DOUBLE` - UCTF delivers the MS word of the DOUBLE float,
            // which is what ExecuteExternal computes.
            ExtArith fpu = Regs.Fpu;
            switch (w.ExFunc)
            {
                case 0x00:                                  // EX,CTF 0B - signed convert to float
                    if (w.ExUnit == 1)
                    {
                        // DOUBLE convert (milestone 12): the integer-divide
                        // path's operand staging (001212B dividend, 001217B
                        // ORB divisor) - delivers an ND double PAIR.
                        fpu.CtfDouble(b, typ);
                        _xresPairDelivery = true;
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;                       // BCD convert unmodeled
                    }
                    fpu.Ctf(b, typ);
                    return true;
                case 0x01:                                  // EX,UCTF 1B
                    if (w.ExUnit == 1)
                    {
                        // UCTF DOUBLE (milestone 13): unsigned integer -> ND
                        // double PAIR - the UDIV staging 001403B/001404B
                        // (`B,AM#30/31 D,AD#20/21 ... XRES EXFUNC=1`). The
                        // trap sorter's 011262B (also EX,UCTF DOUBLE) only
                        // consumes the MOST word through D,AM#20 - the pair
                        // flag is ignored by non-AD destinations, and the
                        // MOST word is bit-identical to the old single-form
                        // delivery (see UctfDouble's remark).
                        fpu.UctfDouble(b);
                        _xresPairDelivery = true;
                        return true;
                    }
                    fpu.Result = ExecuteExternal(w.ExFunc, b, (short)w.Sarg, typ, State.Mpc);
                    return true;
                case 0x08:                                  // EX,SHA 10B (milestone 15 - the SHA triple 175B-177B)
                case 0x0A:                                  // EX,SHL 12B
                case 0x0B:                                  // EX,SHR 13B
                {
                    // SHCFR (milestone 13): the shift count comes from the
                    // SHC register instead of the short argument when bit 131
                    // rides the register-file ASEL group (the GETBF/PUTBF
                    // shift words 001521B/001531B/001534B). Signed count -
                    // the ND convention (negative = right for EX,SHL).
                    int count = w.ASelect >= AselShcfrLow && w.ASelect <= AselShcfrHigh
                        ? (int)Regs.Shc
                        : (short)w.Sarg;
                    fpu.Result = ExecuteExternal(w.ExFunc, b, count, typ, State.Mpc);
                    return true;
                }
                case 0x06:                                  // EX,INTR 6B - integer part, rounded, in float format
                    if (w.ExUnit == 1)
                    {
                        // A1 (2026-09-02): the D ALOG2 routine's 006243B
                        // `B,AM#33 D,AD#32 ... EX 6B DOUBLE XRES` - found by
                        // running entry 001065B; the default arm below was
                        // handing this word a silent 0 (micro destination),
                        // which is how the D form completed with garbage.
                        if (!TryReadDoublePair(in w, b, out uint im, out uint il))
                        {
                            return false;
                        }
                        fpu.IntrDouble(im, il);
                        _xresPairDelivery = true;
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;                       // BCD INTR unmodeled
                    }
                    fpu.Intr(b);                            // Fn INTR, entry 000253B (one word)
                    return true;
                case 0x07:                                  // EX,INT 7B - integer part, truncated, in float format
                    if (w.ExUnit == 1)
                    {
                        // Dn INT: 000251B fetches the least word (MV,DTOXBL),
                        // 000252B `ORB ORD ... EX,CTF DOUBLE XRES EXFUNC=7`.
                        // The real CPU-STAT runs `d1 int r4` (FE 64 D3) right
                        // after its ALOG2 - the next wall after A1 (2026-09-02).
                        if (!TryReadDoublePair(in w, b, out uint tm, out uint tl))
                        {
                            return false;
                        }
                        fpu.IntDouble(tm, tl);
                        _xresPairDelivery = true;
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;                       // BCD INT unmodeled
                    }
                    fpu.Int(b);                             // Fn INT, entry 000250B (one word)
                    return true;
                case 0x10:                                  // EX 20B (unnamed) - A pair -> single float; see FloatUnit.DtofDouble
                    if (w.ExUnit == 1)
                    {
                        // A1 (2026-09-02): the F ALOG2 delivery 005500B
                        // `A,AM#30 B,AM#5 ORD TYP,F ... EX 20B DOUBLE XRES` -
                        // the DTOFR operand shape (A operand, B = 0.0). The
                        // result is ONE 32-bit word for the ORD register, not
                        // a pair.
                        if (!TryReadDoublePairA(in w, out uint dm, out uint dl))
                        {
                            return false;
                        }
                        fpu.DtofDouble(dm, dl);
                        return true;
                    }
                    return false;
                case 0x05:                                  // EX,CTI 5B - convert to integer truncated
                    if (w.ExUnit == 1)
                    {
                        // DOUBLE convert-back (001224B `B,AM#20 ORT EXFUNC=5`):
                        // consumes the 64-bit REGISTER PAIR the microcode just
                        // rounded (001422B/001423B) - milestone 12.
                        if (!TryReadDoublePair(in w, b, out uint bm, out uint bl))
                        {
                            return false;
                        }
                        fpu.CtiDouble(bm, bl);
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.Cti(b);
                    return true;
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
                        //    the A side -> Prefetch.ReadRegisterAPair, the same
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
                            Prefetch.ReadRegisterAPair(State.Mpc, out sam, out sal);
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
                        _xresPairDelivery = true;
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
                        _xresPairDelivery = true;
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
                            Prefetch.ReadRegisterAPair(State.Mpc, out dam, out dal);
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
                        _xresPairDelivery = true;       // pair result (milestone 19 - see the SUM arm)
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
                            Prefetch.ReadRegisterAPair(State.Mpc, out am, out al);
                        }
                        else if (!TryReadDoublePairA(in w, out am, out al))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint bm2, out uint bl2))
                        {
                            return false;
                        }
                        fpu.ArMulADouble(am, al, bm2, bl2);
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.ArMulA(a, b);
                    return true;
                case 0x17:                                  // EX,TORMULA 27B
                    if (w.ExUnit == 1)
                    {
                        // TORMULA DOUBLE = the quotient A / B (2026-09-04).
                        // Every one of the twelve float uses in this store is
                        // the DOUBLE form, so this arm used to return false and
                        // the function never ran at all - see
                        // FloatUnit.TorMulADouble for the derivation from
                        // 001724B and its callee 001760B/001761B.
                        if (!TryReadDoublePairA(in w, out uint tam, out uint tal))
                        {
                            return false;
                        }
                        if (!TryReadDoublePair(in w, b, out uint tbm, out uint tbl))
                        {
                            return false;
                        }
                        fpu.TorMulADouble(tam, tal, tbm, tbl);
                        _xresPairDelivery = true;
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
                        // (Prefetch.ReadRegisterAPair) - see the SUM arm's
                        // B1 note.
                        uint mam, mal;
                        if (w.OrA != 0)
                        {
                            Prefetch.ReadRegisterAPair(State.Mpc, out mam, out mal);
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
                        _xresPairDelivery = true;       // pair result (milestone 19 - see the SUM arm)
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
                    else if (w.Sarg == 0x20)
                    {
                        // The MUL4-W wide mode (001345B `EX,MUL 40B` - SARG
                        // 40B = 32 selects the 64-bit product; milestone 17,
                        // see ExtArith.MulIntWide).
                        fpu.MulIntWide(a, b, true);
                    }
                    else if (fpu.WideLowPending)
                    {
                        // The wide low-half read (001346B - the second EX,MUL
                        // word of the pair; its ORB consume stepped the
                        // operand cursor to the DESTINATION operand, so a/b
                        // here are NOT multiplicands).
                        fpu.MulIntWideLow();
                    }
                    else
                    {
                        fpu.MulInt(a, b, true, typ);    // width-typed (milestone 14 - the MULAD MFO arm)
                    }
                    return true;
                case 0x19:                                  // EX,UMUL 31B
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    if (w.Sarg == 0x20)
                    {
                        // UMUL's wide pair (001376B `EX,UMUL 40B` + the low
                        // read 001377B - the unsigned twin of MUL4-W's
                        // collect; milestone 17).
                        fpu.MulIntWide(a, b, false);
                    }
                    else if (fpu.WideLowPending)
                    {
                        fpu.MulIntWideLow();
                    }
                    else
                    {
                        fpu.MulInt(a, b, false);
                    }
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
                            Prefetch.ReadRegisterAPair(State.Mpc, out pam, out pal);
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
                        return false;                       // BCD only; DOUBLE shares the SA/SP fold (milestone 12)
                    }
                    fpu.BrMulP();
                    return true;
                case 0x1C:                                  // EX,APMULA 34B
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.ApMulA();
                    return true;
                case 0x1D:                                  // EX,PPIMULP 35B
                    if (w.ExUnit > 1)
                    {
                        return false;                       // DOUBLE shares the SA/SP fold (milestone 12)
                    }
                    fpu.PpiMulP();
                    return true;
                case 0x1E:                                  // EX,APIMULA 36B
                    if (w.ExUnit > 1)
                    {
                        return false;                       // DOUBLE shares the SA/SP fold (milestone 12)
                    }
                    fpu.ApiMulA();
                    return true;
                case 0x1F:                                  // EX,APIMUL 37B - F/ delivery (001262B)
                    if (w.ExUnit == 1)
                    {
                        // DOUBLE delivery (sub 001421B): the quotient PAIR
                        // into D,AD#20 - milestone 12.
                        fpu.ApiMulDouble();
                        _xresPairDelivery = true;
                        return true;
                    }
                    if (w.ExUnit != 0)
                    {
                        return false;
                    }
                    fpu.ApiMul();
                    return true;
                default:
                    // EX,CTIR 4B / EX,SHA 10B / EX,DTOFR 17B: no mapped
                    // instruction reaches them yet - unimplemented rather than
                    // guessed. (EX,INTR 6B, EX,INT 7B and the unnamed 20B moved
                    // above on 2026-09-02: the EXP/ALOG family and CPU-STAT's
                    // `d1 int r4` reach them.)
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
                least = Regs.XblLatch;
                return true;
            }
            int sel = w.BSelect;
            if (sel >= BselAmBase && sel < BselAmBase + 32)
            {
                most = Regs.Am[sel - BselAmBase];
                least = Regs.Al[sel - BselAmBase];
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
                most = Regs.Am[sel];
                least = Regs.Al[sel];
                return true;
            }
            most = 0;
            least = 0;
            return false;
        }

        /// <summary>
        /// Executes a REAL external-unit function (milestone 5): the ARITH shifts
        /// and the unsigned-to-float conversion the 3START/trap paths consume.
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
        /// <para><b>EX,UCTF (1B) "UNSIGNED CNVRT TO FLOATING"</b>: delivers the
        /// MOST word of the ND-500 float: sign bit 31 = 0, exponent bits 30-22
        /// excess-400B, hidden-leading-bit mantissa in [0.5,1) below - the format
        /// PINNED by the init constants (+1.0 = LARG 040100B,0 = 0x40400000 at
        /// 000636, -1.0 = 0xC0400000 at 000633). The sorter converts the pending
        /// S2 trap word and extracts the exponent (011263 shift -26B, 011264
        /// minus 400B minus 1) - TRAPN = the highest set bit's number, which is
        /// what makes S2 bit 1 answer stop code 41B.</para>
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
                    // ── AUTHORITY CORRECTED 2026-09-28 (plan item 5.4). This used to rest on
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

                default:            // 0x01 EX,UCTF - MS word of the double float
                {
                    if (value == 0)
                    {
                        return 0;   // float 0.0 = all-zero (the AD#5 init constant)
                    }
                    int msb = 31;
                    while (((value >> msb) & 1) == 0)
                    {
                        msb--;
                    }
                    int exponent = msb + 1;                     // v = m * 2^exp, m in [0.5,1)
                    uint field = 0x100u + (uint)exponent;       // excess-400B, bits 30-22
                    uint rest = value & ~(1u << msb);           // hidden leading 0.5 stripped
                    uint mantissa = msb >= 22
                        ? rest >> (msb - 22)
                        : rest << (22 - msb);
                    return (field << 22) | (mantissa & 0x3FFFFFu);
                }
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
        /// Executes a MEMRQ memory request (milestone 3b).
        /// </summary>
        /// <remarks>
        /// <para><b>Address translation is REAL since milestone 6</b> (the DMM
        /// channel; the milestone-3b physical simplification is gone). ALTMOD
        /// ("select APT/PTI according to first operand" / Appendix A "SELECT BIT
        /// 1 IN MEMORY MODUS") selects the ALT-mode source: MMOD bit 1 for
        /// ALTMOD words, MMOD bit 0 for plain requests (milestone 6b, INFERRED
        /// item 42; counted in <see cref="Registers.AltModRequests"/>).</para>
        /// <para><b>ORMEM form</b> (MEM,RD / MEM,WR - "OR'ed type"): address, width
        /// and register-redirects come from the decoded instruction's operand via
        /// <see cref="Prefetch500.ExecuteOrMemRequest(bool, uint, int, int, out uint)"/>; the width is the OR'ed
        /// data type's element size.</para>
        /// <para><b>Plain form</b> (MEM,RD1-4 / MEM,WR1-4): the address is the
        /// address-arithmetic output when the same word activates it ("the address
        /// arithmetic activate will cause address latch to be sent to the memory
        /// system", guide ch.12), else the EA1 latch; the width is MEMNBY + 1
        /// bytes.</para>
        /// <para><b>C,MEM</b> (guide §9.4): the request only fires when the selected
        /// condition (evaluated against the previous word's result) is true.</para>
        /// <para><b>MEMMV</b> (memory move, the MEM,MVn composites): the move buffer
        /// is not modeled - throws.</para>
        /// </remarks>
        private void ExecuteMemoryRequest(ref readonly Microword w, uint result, int typ,
            bool condCurrent, bool aaActive, uint aaOut, int address)
        {
            if (w.CMem != 0 && !condCurrent)
            {
                Regs.MemoryRequestsSkipped++;
                return;
            }
            if (w.MemMv != 0)
            {
                throw new NotImplementedException(
                    $"MEMMV (memory move, {w.MemNby + 1} words) at CS {Convert.ToString(address, 8)}B: the move buffer is not modeled yet");
            }

            // On the new fetch unit a result goes to a register or to memory, never to both. The
            // memory case needs nothing special: the address is in EA1 like any other.
            bool board = Prefetch.Board.Active;
            if (board && w.MemWr != 0 && w.OrD != 0 && Prefetch.Board.ResultGoesToRegister)
            {
                Regs.OrMemRegisterRedirects++;
                return;
            }

            // ── ALT-mode selection (milestone 6b). ALTMOD = "SELECT BIT 1 IN
            // MEMORY MODUS" (Appendix A row) / "select APT/PTI according to
            // first operand" (guide ch.16 symbol list): an ALTMOD request
            // consults MMOD bit 1 ("alternative address area selected by
            // AIMMOD"), a plain request the default MMOD bit 0 ("alternative
            // address area (default)") - NEC-01 §3.17.5. An ALT request
            // translates under the ALTERNATIVE domain (ADOM) and a fault
            // records PAMT = 0, steering the real walker onto its ALT arm
            // (012100 -> 012102-012104).
            //
            // THE SELECTION RULE IS DOCUMENTED BY NAME, not inferred (corrected
            // 2026-09-28, plan item 6.3). Both manuals carry a §3.17.5 "Memory
            // modus register (MMOD)" table; five of the six rows are identical
            // and only bit 1 differs in spelling - NEC-01 reads "selected by
            // AIMMOD", ND-30.013.02 reads "selected by ALTMOD". Same section
            // number, same table, so "AIMMOD" is an OCR slip for ALTMOD (L read
            // as I) and the mapping ALTMOD -> MMOD bit 1 is stated outright.
            // Bit 0 is likewise named "(default)" for the plain request. Note
            // this is ND-30.013.02's REGISTER-DESCRIPTION section, not the
            // appendix that item 6.5 found unreliable - and here it is the one
            // with the correct spelling, so "known-suspect" belongs to that
            // appendix, not to the whole document.
            //
            // What remains true is narrower and is a COVERAGE gap, not an
            // inference: no word in CONT-STORE-10611 carries ALTMOD and no
            // executed path sets MMOD bits 0-1, so nothing exercises either arm
            // and the synthetic-word tests are the only thing holding it. ──
            bool alt;
            if (w.AltMod != 0)
            {
                Regs.AltModRequests++;
                alt = (Regs.Mmod & 2) != 0;                 // MMOD bit 1 (AIMMOD)
            }
            else
            {
                alt = (Regs.Mmod & 1) != 0;                 // MMOD bit 0 (default area)
            }

            // ── P5 (SWAP): a STORE that also carries its own PASSAA address.
            // Both operands are destinations, so the destination-operand rule
            // the ordinary paths use cannot pick between them - the word does,
            // through the EA latch it passes (002016B AA,EA2 = operand 2's
            // address, 002017B AA,EA1 = operand 1's). See
            // Prefetch500.ExecuteSwapWrite.
            //
            // 2026-09-21: this no longer requires ORMEM. BI SWAP has its own
            // body (000240B -> 001775B-002014B) whose two writes are PLAIN
            // `MEM,WR1` words - 002006B `PASSAA AA,EA2` and 002014B
            // `PASSAA AA,EA1` - where the W/BY/H/F body's 002016B/002017B use
            // the `MEM,WR` ORMEM composite. With the ORMEM requirement they
            // fell through to the destination-operand redirects below, which
            // resolve "the" destination and so wrote operand 1's byte into
            // operand 2's address (measured). The EA-latch rule is the same for
            // both bodies, so the gate is on the SHAPE, not on ORMEM.
            //
            // Note this deliberately keeps ExecuteSwapWrite's REFUSAL for
            // operand kinds it cannot place - D SWAP's register-pair
            // destination at 002025B still raises its honest
            // NotImplementedException rather than silently writing the wrong
            // thing, which is what a broader fix here destroyed. ──
            if (w.MemWr != 0 && aaActive && Prefetch.HasInstruction && Prefetch.SwapShape)
            {
                Prefetch.ExecuteSwapWrite(result, typ, address, aaOut);
                return;
            }

            if (w.OrMem != 0 && !board)
            {
                // OR'ed type/address: the prefetch's operand drives the request.
                // 2026-09-02: with the DOUBLE delivery shape, so a register
                // redirect writes the pair, or the least half alone for the
                // BSEL=704 collect word (the convert grid's ->D cells). An
                // unmodeled function never reaches here: the XRES guard above
                // throws on a macro destination first.
                bool pairAlso = _xresPairDelivery && w.XRes != 0 && typ == 1 && w.BSelect != BselExtResultLeast;
                bool leastOnly = w.XRes != 0 && typ == 1 && w.BSelect == BselExtResultLeast;
                if (Prefetch.ExecuteOrMemRequest(w.MemWr != 0, result, typ, address, out uint data,
                        pairAlso, Regs.Fpu.ResultLeast, leastOnly))
                {
                    Regs.MemData = data;
                }
                return;
            }

            if (Memory == null)
            {
                throw new NotImplementedException(
                    $"MEMRQ at CS {Convert.ToString(address, 8)}B: no IMicroMemory attached");
            }

            // ── Milestone 10: the conversion continuations (WCONV 002702B/
            // 002711B `ORD MEM,RD1 MEMWR=1 MEMNBY=3 ... PASSAA AA,EA2`) write
            // their result through a PLAIN request addressed off EA2 - the
            // prefetch's own latch for the DESTINATION operand. For a
            // REGISTER-mode destination the memory side must not fire (the
            // ORD already delivered; same suppression rule as the ORMEM
            // register redirect - INFERRED, guide ch.10 "if the destination
            // is a register ... same effect as a load"). Route the request
            // through the operand model: register dest = redirect, memory
            // dest = write at its EA. Gated on the OperandDest shape so no
            // previously executed AA,EA2 word (ENTF's 002432B frame write)
            // changes behavior. ──
            if (w.AaSel == 3 && aaActive && w.MemWr != 0
                && Prefetch.HasInstruction && Prefetch.OperandDest)
            {
                // 2026-09-02: the DOUBLE delivery shape rides along here too -
                // this is the site the convert grid's two ->D collect words
                // (002772B/002773B, `AA,EA2 ... MEM,RD1 MEMWR=1`) reach, and
                // without the least-half flag the BSEL=704 word's redirect
                // overwrote AM#n with the least word (measured: A2 := 0).
                if (Prefetch.ExecuteOrMemRequest(true, result, typ, address, out _,
                        _xresPairDelivery && w.XRes != 0 && typ == 1 && w.BSelect != BselExtResultLeast,
                        Regs.Fpu.ResultLeast,
                        w.XRes != 0 && typ == 1 && w.BSelect == BselExtResultLeast))
                {
                    // (write path never latches data)
                }
                return;
            }

            // ── Milestone 14: the EA1-based twin of the gate above - the
            // float/double collect words write the DESTINATION operand through
            // a plain request addressed off EA1 (F: 001110B/001275B/001276B
            // `PASSAA AA,EA1`; D: 001106B most + 001107B least at `AA+AB
            // AB,DPARG AA,EA1 4` = dest+4; the PUTBI/SETBI/CLEBI RMW writes
            // 001474B/001502B/001510B share the shape - for them the redirect
            // resolves to the same address EA1 already held, the DestFirst
            // field operand). Register destinations are ORD's business - the
            // redirect skips them (unlike the EA2 gate's integer register
            // write, which would clobber X#n on the float paths). See
            // Prefetch500.ExecuteDestOperandWrite. ──
            if (aaActive && w.MemWr != 0 && Prefetch.HasInstruction && Prefetch.OperandDest
                && w.AaSel == 1 && (w.AaCtl == 4 || (w.AaCtl == 6 && w.AbSel == 0x8)))
            {
                uint destOffset = w.AaCtl == 4 ? 0u : (uint)(int)(short)w.Sarg;
                Prefetch.ExecuteDestOperandWrite(result, typ, address, destOffset);
                return;
            }

            uint memAddress = aaActive ? aaOut : Regs.Ea1;
            int width = board && w.OrMem != 0 ? Prefetch500.ElementSize(typ) : w.MemNby + 1;

            // ----- MMOD bit 5 (milestone 6): "instruction memory reference from
            // micro code" (NEC-01 §3.17.5). A plain MEMRQ under this bit does NOT
            // access data memory - it PRESENTS the AD,ILC-latched address to the
            // IMM so the coming D,ITSB write lands on the right TSB slot (the
            // instruction walker's probe, 012271-012275; the bit is cleared right
            // after by the 7766 sub). -----
            if ((Regs.Mmod & 0x20) != 0)
            {
                // Milestone 18 upgrade: the I-side request is a REAL READ, not
                // only a presentation. ENTT's program-memory copy (the 007555B
                // sub: AD,ILC presentation + `MEM,RD1` at 007557B, collected
                // through A,XD,IDAT / A,XD,CONST) must deliver the program
                // word into the data-in latch. The walker-probe semantics are
                // PRESERVED because a LOCKED channel's ChannelRead only
                // re-presents (no access, no new S2 edge, returns false -
                // items 33/37) and MemData is latched ONLY on a completed
                // read - the probe idioms 012145B/012271B-012275B stay
                // byte-identical. I-side WRITES (the 007563B D,IDAT patch
                // twin - no executed path) stay presentation-only.
                if (w.MemWr == 0)
                {
                    if (ChannelRead(Regs.Imm, Regs.IlcLatch, width, out uint idata, false))
                    {
                        Regs.MemData = idata;
                        Regs.MemoryReads++;
                        return;
                    }
                }
                else
                {
                    Regs.Imm.Translate(Regs.IlcLatch, false, false, out _);
                }
                Regs.MemoryRequestsSkipped++;
                return;
            }

            // ----- Data-channel translation (milestone 6). Paging off = the
            // milestone-3b physical path, byte-identical. A TSB miss latches the
            // fault, raises S2 bit 9 and completes WITHOUT any memory access -
            // the armed trap system forces the sorter, and the REAL microcode
            // walks the tables (with paging off, 007606) and retries. -----
            // ── A macro-destination STORE whose operand is a REGISTER issues NO
            // memory cycle (2026-08-22). The store bodies pair `ORD` with
            // `MEM,RD1 MEMWR=1` as the hardware's "deliver to the macro
            // destination, whichever kind it is" idiom - the OR-logic routes the
            // value to the register file OR to memory, never both. Prefetch500's
            // WriteRegisterD now performs the register half; this suppresses the
            // memory half, which would otherwise write to an EA that was never
            // latched (EA1/EA2 only latch for MEMORY operands) and so corrupt
            // whatever the previous instruction left in EA2.
            //
            // Found via cpu-stat's `ote1=: r4` / `ote2=: r4` at 0x080047A9 and
            // 0x080047B5 - the Pascal runtime saving its Own Trap Enable around
            // writeln. The first silently corrupted memory; the second faulted
            // ("ADDRESS OUTSIDE DATA SEGMENT") only because its stale EA2 landed
            // on an unmapped page.
            if (w.MemWr != 0 && w.OrD != 0 && Prefetch.HasInstruction
                && Prefetch.StoreShape && Prefetch.OperandIsRegister)
            {
                // Deliver to the REGISTER instead. ExecuteOrMemRequest already
                // owns this routing (including the TYP,F case that targets AM#m
                // rather than X), so it is reused rather than duplicated; for a
                // register destination it writes the register and returns false
                // without touching memory. Same DOUBLE shape as the ORMEM site.
                Prefetch.ExecuteOrMemRequest(true, result, typ, address, out _,
                    _xresPairDelivery && w.XRes != 0 && typ == 1 && w.BSelect != BselExtResultLeast,
                    Regs.Fpu.ResultLeast,
                    w.XRes != 0 && typ == 1 && w.BSelect == BselExtResultLeast);
                return;
            }

            if (w.MemWr != 0)
            {
                // ── MV,DINTOD (MVBUS code 3, "DATA IN TO DATA OUT" - milestone
                // 11): the write DATA is the memory DATA-IN latch (the value the
                // PREVIOUS read fetched), not the ALU result. This is the string
                // engines' copy idiom - the SMOVE W loop reads the source element
                // at 005067B (DP2 + 4*X#0) and writes it at 005070B `IX1 MEM,RD1
                // MEMWR=1 ... W,MEM AA+AB AB,4IX MV,DINTOD` (DP1 + 4*X#1); the
                // word carries NO ALU spec, so without the DIN->DOUT route the
                // engine wrote the default-ALU garbage (fn 0 = A-1) - the
                // milestone-10 "wrong source data" diverges. Same idiom at
                // 003601B/003617B/005016B-005073B (all string-block words). ──
                uint writeData = w.MvBus == 3 ? Regs.MemData : result;
                if (ChannelWrite(Regs.Dmm, memAddress, width, writeData, alt))
                {
                    Regs.MemoryWrites++;
                }
            }
            else
            {
                if (ChannelRead(Regs.Dmm, memAddress, width, out uint data, alt))
                {
                    Regs.MemData = data;
                    Regs.MemoryReads++;
                    if (w.MvBus == 1)
                    {
                        // MV,DTOXBL (milestone 14): the read data ALSO parks in
                        // the float bus's B-least latch - the D second-half
                        // staging idiom (000067B/001323B). See Registers.XblLatch.
                        Regs.XblLatch = data;
                    }
                }
            }
        }

        /// <summary>
        /// Raises the S2 memory-failure bit for a channel fault: bit 8
        /// (instruction failure) / bit 9 (data failure) - NEC-01 §3.17.3. The
        /// armed trap system (TRAPONOFF + the forcing mask) then forces the
        /// micro-trap sorter at the next tick.
        /// </summary>
        private void RaiseMmFault(MmsChannel channel)
        {
            Regs.S2 |= channel.IsInstructionSide ? 1u << 8 : 1u << 9;
            // ── FAULT TRAIL (diagnostic, always on - a few dozen strings at
            // most). SINTRAN prints its own decode of the trap record, but that
            // record is written BY THIS ENGINE, so it can only ever repeat what
            // the engine already believed. The trail records what the engine
            // was DOING when it faulted: the microword, the macro instruction,
            // and the logical address the channel refused - which is what tells
            // a genuine SINTRAN capability check apart from the engine reading
            // somewhere it should not. ──
            // A RING, not a prefix: the fault that STOPS the machine is the
            // last one, and a boot produces hundreds of ordinary demand-paging
            // faults before it (the swapper's own TSB walk maps every page it
            // touches). Keeping the first 64 hid exactly the one worth seeing.
            if (_faultTrail.Count >= 64)
            {
                _faultTrail.RemoveAt(0);
            }
            {
                _faultTrail.Add(
                    $"{(channel.IsInstructionSide ? "IMM" : "DMM")} LADDR=0x{channel.LAddr:X8} "
                    + $"CSEG=0x{channel.Cseg:X} DOMR=0x{channel.Domr:X} ADOM=0x{channel.Adom:X} "
                    + $"PROCC=0x{channel.Procc:X} STS=0x{channel.Sts:X} "
                    + $"CS={Convert.ToString(State.Mpc, 8)}B P=0x{Prefetch.InstructionStart:X8} "
                    + $"opcode={Convert.ToString(Prefetch.Opcode, 8)}B B=0x{Regs.B:X8}"
                    + $" path=[{CsTail(24)}]");
            }
        }

        // ── FABRICATED A-BUS SOURCES: per-source attribution (plan item 0.2, 2026-09-28) ──
        // These A,XD,* sources do not read a modelled register. Some answer a constant 0
        // (INDXC#0-3, IZPA/DZPA, the AD,* routes), one is a latch that is read but never
        // written (PSTAT), and one is SYNTHESISED with a value the manuals do not document
        // (MISTAT bit 15, whose own comment says "EXPERIMENT, NOT A PINNED FACT").
        //
        // Regs.ExternalSourceReads already counted some of them, but it is ONE number shared
        // across real and fabricated sources, so it cannot answer "did anything consult a
        // value we invented, and where". PSTAT was not counted at all, and neither were the
        // AD,* routes whose comment asserts "no word on the carved paths consumes their ALU
        // result" - an assumption that deserves an instrument rather than a sentence.
        //
        // Counting is not gating. A consultation is not automatically wrong; it is the thing
        // you must be able to SEE before deciding.
        private const int FabPstat = 0;
        private const int FabIndxc0 = 1;
        private const int FabIndxc1 = 2;
        private const int FabIndxc2 = 3;
        private const int FabIndxc3 = 4;
        private const int FabIzpa = 5;
        private const int FabDzpa = 6;
        private const int FabMistat = 7;
        private const int FabAdNpc = 8;
        private const int FabAdPc = 9;
        private const int FabAdIlc = 10;
        private const int FabCount = 11;

        /// <summary>Names of the fabricated A-bus sources, indexed by the <c>Fab*</c> constants.</summary>
        private static readonly string[] FabNames =
        {
            "PSTAT", "INDXC#0", "INDXC#1", "INDXC#2", "INDXC#3",
            "IZPA", "DZPA", "MISTAT", "AD,NPC", "AD,PC", "AD,ILC",
        };

        private readonly int[] _fabReadCount = new int[FabCount];
        private readonly ushort[] _fabFirstCs = new ushort[FabCount];
        private readonly ushort[] _fabLastCs = new ushort[FabCount];

        /// <summary>
        /// Records that a microword consulted a fabricated A-bus source.
        /// </summary>
        /// <param name="which">
        /// One of the <c>Fab*</c> constants naming the source.
        /// </param>
        /// <param name="csAddress">
        /// The control-store address of the consulting microword.
        /// </param>
        private void NoteFabricatedRead(int which, int csAddress)
        {
            if (_fabReadCount[which] == 0)
            {
                _fabFirstCs[which] = (ushort)csAddress;
            }
            _fabReadCount[which]++;
            _fabLastCs[which] = (ushort)csAddress;
        }

        /// <summary>
        /// One line per fabricated A-bus source that was actually consulted in this run.
        /// </summary>
        /// <remarks>
        /// Empty means nothing read an invented value, which is the answer worth having. Each
        /// line gives the count and the first and last consulting control-store address, so a
        /// single stray consultation can be told apart from a hot path.
        /// </remarks>
        public System.Collections.Generic.IReadOnlyList<string> FabricatedReadReport
        {
            get
            {
                var lines = new System.Collections.Generic.List<string>();
                for (int i = 0; i < FabCount; i++)
                {
                    if (_fabReadCount[i] == 0)
                    {
                        continue;
                    }
                    lines.Add(
                        $"{FabNames[i]} count={_fabReadCount[i]} "
                        + $"firstCS={Convert.ToString(_fabFirstCs[i], 8)}B "
                        + $"lastCS={Convert.ToString(_fabLastCs[i], 8)}B");
                }
                return lines;
            }
        }

        /// <summary>The last <paramref name="count"/> executed microword
        /// addresses as an octal string, oldest first - the path INTO a
        /// fault.</summary>
        private string CsTail(int count)
        {
            ushort[] ring = CsRing();
            int from = ring.Length > count ? ring.Length - count : 0;
            var sb = new System.Text.StringBuilder();
            for (int i = from; i < ring.Length; i++)
            {
                if (sb.Length != 0)
                {
                    sb.Append(' ');
                }
                sb.Append(Convert.ToString(ring[i], 8));
            }
            return sb.ToString();
        }

        /// <summary>The last executed microwords paired with the P register as
        /// it stood at each - diagnostic only. Answers "which word moved P".</summary>
        public string CsPTail(int count)
        {
            int n = _csRingCount < _csRing.Length ? _csRingCount : _csRing.Length;
            int start = _csRingCount - n;
            int from = n > count ? n - count : 0;
            var sb = new System.Text.StringBuilder();
            for (int i = from; i < n; i++)
            {
                int slot = (start + i) % _csRing.Length;
                sb.Append(Convert.ToString(_csRing[slot], 8)).Append('/')
                  .Append(_csRingP[slot].ToString("X8")).Append(' ');
            }
            return sb.ToString();
        }

        private readonly System.Collections.Generic.List<string> _faultTrail = new System.Collections.Generic.List<string>();

        /// <summary>The recorded MM faults (see RaiseMmFault) - diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> FaultTrail => _faultTrail;

        private readonly System.Collections.Generic.List<string> _trapTrail = new System.Collections.Generic.List<string>();

        private readonly System.Collections.Generic.List<string> _pTrail = new System.Collections.Generic.List<string>();

        private uint _lastSampledP;
        private readonly System.Collections.Generic.List<string> _pChanges = new System.Collections.Generic.List<string>();

        /// <summary>Every change of the P register with the microword in flight
        /// when it was observed - diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PChanges => _pChanges;

        private readonly System.Collections.Generic.List<string> _ctxPTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every context save/load of the P slot (010330B/010363B save,
        /// 010337B/010423B load) and every visit to the two restart selectors
        /// that feed it (011074B `A,SP`, 011076B the AM#37 chooser) -
        /// diagnostic only. Answers "which save wrote the P that a later START
        /// handed back", which the fault path alone cannot say.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CtxPTrail => _ctxPTrail;

        // ── CAPABILITY-ADDRESS TRAIL (diagnostic only, 2026-08-21) ────────────────────
        // Answers the ONE equality the cpu-stat PROTECT VIOLATION now hangs on.
        //
        // SINTRAN's ND-500 System Monitor writes a segment capability with SETCA
        // (030 S3SM5, 0o63273) and reads it back with GETCA (0o63353). Both compute the
        // same address:            target = B[54] * 256 + 2 * segment
        // and post it as a MICFU 30B/31B block copy, target in message words 0o7/0o10.
        //
        // The microcode's 31B body does NOT write that address raw. 011455B derives a walk
        // root from it (`EXFUNC=12 EX,SHL` literal 177770 = -8, so AM#32 := AM#23 >> 8) and
        // 011461B calls 012026B, the SAME two-level walk the capability lookup uses, then
        // 011464B forms the final target as walk-result + (address AND 0o377). So:
        //
        //   MICFU 31B WRITE resolves to   walk(B[54]) + 2*segment
        //   capability READ resolves to   walk(DOMR)  + 2*segment      (012101B, 012106B)
        //
        // The offsets are identical by construction, so the two touch the same cell IF AND
        // ONLY IF B[54] == DOMR. DOMR is measured as 0. B[54] is NOT measured - there is no
        // `STA ,B 54` anywhere in the 48-page segment, so its writer is behind an index
        // alias and hunting it statically is open-ended.
        //
        // This trail sidesteps that entirely: AM#23 >> 8 IS B[54], read straight out of the
        // message by the microcode. Watching it here needs no ND-100 disassembly at all.
        //
        // WHY ON THIS SIDE. The first attempt watched the ND-100 at 063334B and was VOID:
        // DiagPcWatch matches the 16-bit PC only, and 030 S3SM5 is a SWAPPABLE segment
        // running in the shadow ND-100 program's context while resident SINTRAN code on
        // levels 1 and 14 occupies the same 16-bit addresses. Microword addresses cannot
        // alias, so this trail has no such failure mode.
        //
        // The four words, and what is in the registers BEFORE each one runs:
        //   011454B (0x132C) `AM#23 := AM#20`      AM#20 = the 32-bit target from the message
        //   011456B (0x132E) `AM#22 := AM#20`      AM#32 = target >> 8  = B[54]
        //   011465B (0x1335) `DP := AM#31 - 1`     AM#31 = the resolved WRITE address,
        //                                          AM#35 = the walk result it was built from
        //
        // 012106B (0x1446, the READ side) WAS watched here and has been REMOVED. Two
        // reasons, both measured 2026-08-21:
        //   1. IT ALREADY ANSWERED. Across a whole boot it reported exactly ONE distinct
        //      walk result, `AM#35 = 0x0006F000`, with `DDOMR = 0x00`. The capability READ
        //      address is therefore `0x6F000 + 2*segment`. Nothing is gained by logging it
        //      again. (Note this corrects the older shorthand that the walk "reads at
        //      ND-500 physical 0" - physical 0 is the walk's INPUT; 0x6F000 is its RESULT.)
        //   2. IT IS FAR TOO HOT. 012106B fired 400 times and consumed the entire cap
        //      before the 31B words ran even once, and with the eager file write below that
        //      meant 400 open/close cycles inside the CPU loop. That run - and the one
        //      before it - ended in "ND-500(0) timeout" instead of the reference PROTECT
        //      VIOLATION. THE INSTRUMENTATION IS THE PRIME SUSPECT for that divergence.
        //
        // So only the three 31B words are watched, and a boot hits them a couple of times.
        // Written EAGERLY to a file when ND500UC_CAPTRAIL_FILE is set, because the boot
        // fixture routes every diagnostic through TestContext.Out, which NUnit buffers until
        // the test completes - a host crash during the 4-minute boot destroyed a whole
        // run's evidence once already. At two hits per boot the open/close cost is nothing;
        // at 400 it was fatal. If this list is ever widened to a hot word again, buffer the
        // writes instead of appending per hit.
        private static readonly string? _capTrailFile =
            Environment.GetEnvironmentVariable("ND500UC_CAPTRAIL_FILE");

        private readonly System.Collections.Generic.List<string> _capTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every visit to the MICFU 31B address-forming words and to the
        /// capability read at 012106B - the pair that decides whether SINTRAN's
        /// capability write and the ND-500's capability read address the same
        /// cell. Diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CapTrail => _capTrail;

        private readonly System.Collections.Generic.List<string> _callRestartTrail = new System.Collections.Generic.List<string>();

        /// <summary>Every visit to the TSB walk's CALL-restart decision
        /// (012334B-012337B, 011370B) and to the CALL's own AM#37 := 0 word
        /// (002346B), with the registers that decide which arm is taken -
        /// diagnostic only. Answers "did the mid-instruction anchor restore
        /// ever happen, or did AM#37 arrive non-zero", which the 24-word fault
        /// path cannot distinguish because it only shows the LAST walk.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CallRestartTrail => _callRestartTrail;

        /// <summary>Every dispatch of the ILLEGAL entry 000453B, with the
        /// registers that decide a CALL restart and the prefetch's re-parse
        /// state. Rare (twice a boot), so nothing is dropped.</summary>
        private readonly System.Collections.Generic.List<string> _illegalTrail = new System.Collections.Generic.List<string>();

        /// <summary>
        /// Set at the FIRST illegal-entry dispatch: stop appending to the windowed
        /// diagnostic trails so they stay pinned on the failure instead of rolling
        /// past it while the program's trap handler runs on to its LEAVE.
        /// </summary>
        private bool _trailsFrozen;

        /// <summary>See <see cref="_illegalTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> IllegalTrail => _illegalTrail;

        /// <summary>
        /// Every visit to 012252B, the microcode's SEGMENT-31 MON gate: the address the
        /// I-walk formed for the capability, the capability value it read, and whether
        /// bit 15 (the indirect / monitor-call bit) is set. Answers "why does segment 31
        /// not have bit 15" with the two numbers that decide it, instead of inference.
        /// Capped at 64 - see the filtering note at the recording site.
        /// </summary>
        private readonly System.Collections.Generic.List<string> _capGateTrail = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_capGateTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> CapGateTrail => _capGateTrail;

        // ── THE LOAD LOG (2026-08-23) ────────────────────────────────────────
        // A COMPLETE, UNCAPPED transcript of what the engine does across a chosen
        // window - built to answer "what exactly happens when ND-500-MON loads a
        // program into a segment", so the sequence can be REPLAYED on the
        // functional (macro) CPU.
        //
        // Design constraints, each one learned the hard way in this project:
        //  * FILE-BACKED, not TestContext.Out. NUnit buffers test output until the
        //    test completes, and a host crash during a 4-minute boot destroyed a
        //    whole run's evidence once already (see the capability-trail note).
        //  * NO CAP. Every microword and every memory access inside the window is
        //    written. The window itself is the scope - armed and disarmed by the
        //    harness around the command of interest - not a truncation.
        //  * Buffered with periodic flush, NOT AppendAllText per line: the window
        //    is hundreds of thousands of ticks and per-line file opens would take
        //    longer than the boot.
        //  * Diagnostics must never break the run - every file operation is
        //    swallowed.
        private System.IO.StreamWriter? _loadLog;
        private int _loadLogLines;

        // Paths this process has already opened a load log on. Used by StartLoadLog to detect the
        // "two writers, one path" silent-clobber bug: two arming sites (the LOADLOG_EARLY arm and
        // the PLACE-DOMAIN arm) default to the SAME ND500UC_LOADLOG path, and the second open with
        // append:false truncated the first capture with no trace. A whole session's earlier
        // evidence came back byte-identical to the late one because of this. See memory
        // one-log-path-two-writers. We keep the set static (per process) because the two arming
        // sites can live on different CPU instances across a re-arm.
        private static readonly System.Collections.Generic.HashSet<string> _loadLogPathsOpened
            = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private static readonly object _loadLogPathsLock = new object();

        /// <summary>
        /// The path the previous capture was moved aside to when a StartLoadLog call collided with
        /// a path already used this process, or null if the last StartLoadLog did not collide.
        /// Exposed so a test (and a curious operator) can find the preserved earlier capture.
        /// </summary>
        public string? LastLoadLogPreservedPath { get; private set; }

        /// <summary>True while the load log is armed (see the field remarks).</summary>
        public bool LoadLogActive => _loadLog != null;

        /// <summary>Number of lines written to the load log so far.</summary>
        public int LoadLogLines => _loadLogLines;

        /// <summary>
        /// Arm the uncapped load log, writing to <paramref name="path"/>. Call around the
        /// window of interest (e.g. the ND-500-MON place-domain command). Re-arming closes
        /// the previous file first.
        /// </summary>
        public void StartLoadLog(string path)
        {
            StopLoadLog();
            LastLoadLogPreservedPath = null;
            try
            {
                // Kill the two-writers-one-path silent clobber: if THIS PROCESS already opened a
                // load log on this same path and a file is sitting there, do NOT truncate it -
                // rename it aside to the first free "<name>.NN<ext>" so the earlier capture
                // survives. The REQUESTED path is still the one we open fresh, so the harness that
                // reads back ND500UC_LOADLOG after the run still finds the LATEST capture there.
                bool collided;
                lock (_loadLogPathsLock)
                {
                    collided = _loadLogPathsOpened.Contains(path);
                    _loadLogPathsOpened.Add(path);
                }
                if (collided && System.IO.File.Exists(path))
                {
                    LastLoadLogPreservedPath = PreserveExistingLoadLog(path);
                }

                _loadLog = new System.IO.StreamWriter(path, append: false) { AutoFlush = false };
                _loadLogLines = 0;
                if (LastLoadLogPreservedPath != null)
                {
                    // First line names where the earlier capture went, so it is never a mystery.
                    _loadLog.WriteLine($"# NOTE: an earlier load log on this path was preserved as {LastLoadLogPreservedPath}");
                }
                _loadLog.WriteLine($"# ND-500 microword LOAD LOG - uncapped. tick={TickCount} Mpc={Convert.ToString(State.Mpc, 8)}B");
                _loadLog.WriteLine("# W = microword: CS, P, DP, and the registers the capability walk uses");
                _loadLog.WriteLine("# R/Wr = memory access: channel, logical, physical, width, value");
            }
            catch
            {
                _loadLog = null;
            }
        }

        /// <summary>
        /// Move an existing load-log file aside to the first free "&lt;name&gt;.NN&lt;ext&gt;" so a
        /// re-arm on the same path does not truncate it. Returns the path it was moved to, or null
        /// if it could not be moved (in which case the caller still opens the requested path - a
        /// diagnostic must never break the run). The counter starts at 2 because the file at the
        /// bare path is conceptually capture #1.
        /// </summary>
        private static string? PreserveExistingLoadLog(string path)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(path) ?? ".";
                string stem = System.IO.Path.GetFileNameWithoutExtension(path);
                string ext = System.IO.Path.GetExtension(path); // includes the dot, or "" if none
                // Find the first free suffix so repeated collisions do not overwrite each other.
                for (int n = 2; n < 10000; n++)
                {
                    string candidate = System.IO.Path.Combine(dir, $"{stem}.{n}{ext}");
                    if (!System.IO.File.Exists(candidate))
                    {
                        System.IO.File.Move(path, candidate);
                        return candidate;
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Disarm the load log and flush it to disk.</summary>
        /// <summary>
        /// Writes the machine's STATE - not its behaviour - into the load log:
        /// the whole loaded control store, the registers, and the memory
        /// regions the MMU walk uses.
        /// <para>WHY THIS EXISTS (2026-08-23, Ronny): the log recorded every
        /// microword and every memory access but no STATE, so answering
        /// "what is in control-store word 007771B?" or "what does the PST hold?"
        /// meant another four-minute boot. Five boots were spent that way in one
        /// session. State belongs in the log ONCE so every later question is a
        /// lookup in a file, not a re-run.</para>
        /// <para>Uncapped and file-backed for the same reason the rest of this
        /// log is: NUnit buffers TestContext.Out until the test ends, and a
        /// crash mid-boot has destroyed a whole run's evidence before.</para>
        /// </summary>
        public void DumpMachineState(string label)
        {
            if (_loadLog == null)
            {
                return;
            }

            LoadLogWrite($"##### STATE DUMP [{label}] tick={TickCount} #####");

            // ── Registers. AM#<octal> is Am[<octal read as decimal>], so the
            // octal name is printed alongside to keep the log readable against
            // the microcode listing. ──
            for (int i = 0; i < Regs.Am.Length; i++)
            {
                LoadLogWrite($"REG AM#{Convert.ToString(i, 8)} = {Regs.Am[i]:X8}   "
                    + $"AL#{Convert.ToString(i, 8)} = {Regs.Al[i]:X8}");
            }
            LoadLogWrite($"REG P={Regs.P:X8} DP={Regs.Dp:X8} S1={Regs.S1:X8} S2={Regs.S2:X8} "
                + $"THA(AL#7)={Regs.Al[7]:X8} TrapOnOff={Regs.TrapOnOff}");

            // The AM#37 island (plan item 1.1): how often the engine wrote a machine
            // register outside any microword in this run. Zero is the good answer, and
            // either way it belongs beside the registers rather than in someone's head.
            LoadLogWrite(
                $"FAB AM#37 engine writes (C# frame-push workaround): {Am37EngineWriteCount}"
                + (Am37EngineWriteCount == 0 ? "   (island did not fire)" : "   <-- ISLAND FIRED"));

            // D,SETLIM asks for LL/HL limit conditions and the engine sets none, so bounds
            // protection is absent rather than approximate. Plan item 1.3.
            // Three writers share the MemData latch (plan item 1.5). This is the only way the
            // sharing can change behaviour: a value overwritten before anything read it.
            // The SP latch is keyed on a control-store address (plan item 1.2). Both failure
            // directions are reported: a patched word, and zero firings after a context switch.
            LoadLogWrite(
                $"FAB SP latch loads at the context-load AD,PC word: {SpLatchLoadCount}"
                + (CtxLoadWordWasPatched
                    ? "   <-- THAT WORD HAS BEEN PATCHED; the address match is no longer about the word we reasoned about"
                    : "   (word unchanged since load)"));

            LoadLogWrite(
                $"FAB MemData values lost to the shared latch: {Regs.MemDataLostWrites}"
                + (Regs.MemDataLostWrites == 0
                    ? "   (nothing lost - the aliasing is harmless on this path)"
                    : "   <-- the shared latch IS losing values"));

            LoadLogWrite(
                $"FAB D,SETLIM executions (limit checking NOT modelled): {SetLimWriteCount}"
                + (SetLimWriteCount == 0
                    ? "   (never reached)"
                    : $"   <-- first at CS {Convert.ToString(SetLimFirstCs, 8)}B; LL/HL are never compared"));

            // ── Which invented values this run actually consulted (plan item 0.2). A
            // dump that lists registers but not this cannot answer "is any of the state
            // above downstream of something we made up". "none" is the good answer. ──
            System.Collections.Generic.IReadOnlyList<string> fab = FabricatedReadReport;
            if (fab.Count == 0)
            {
                LoadLogWrite("FAB ----- no fabricated A-bus source was consulted in this run -----");
            }
            else
            {
                LoadLogWrite($"FAB ----- {fab.Count} fabricated A-bus source(s) consulted -----");
                for (int i = 0; i < fab.Count; i++)
                {
                    LoadLogWrite($"FAB {fab[i]}");
                }
            }

            // ── The whole loaded control store, with the LARG literal decoded.
            // LARG is the field SINTRAN patches with machine-configuration
            // constants before micro-start (the PST base is the open question
            // this dump was added for), so it gets its own column rather than
            // being buried in the raw 144 bits. ──
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                ulong hi = Cs.Hi[a];
                ulong mid = Cs.Mid[a];
                ushort arg = Cs.Arg[a];
                if (hi == 0 && mid == 0 && arg == 0)
                {
                    continue;                       // unwritten word - skip the noise
                }
                Microword w = new Microword(hi, mid, arg);
                LoadLogWrite($"CS {Convert.ToString(a, 8).PadLeft(6, '0')} "
                    + $"hi={hi:X16} mid={mid:X16} arg={arg:X4} "
                    + $"larg={w.Larg:X8} ({Convert.ToString(w.Larg, 8)}B)");
            }

            // ── Memory regions the MMU walk and the mailbox use. Physical, so
            // they read the same whether paging is on or off. Every region is
            // dumped whole; a region that is all zeros still gets its header so
            // "absent" and "not dumped" cannot be confused. ──
            DumpStateRegion("PST (physical segment table, halfword entries)", 0x00035000, 0x100);
            DumpStateRegion("context blocks (X5CPU+1)*400B", 0x00025000, 0x400);
            DumpStateRegion("capability table A", 0x0006F000, 0x100);
            DumpStateRegion("capability table B", 0x000B6000, 0x100);
            DumpStateRegion("mailbox window", 0x00000C00, 0x600);

            LoadLogWrite($"##### END STATE DUMP [{label}] #####");
        }

        /// <summary>Dumps one physical memory region into the load log, 8 words
        /// per line. Used only by <see cref="DumpMachineState"/>.</summary>
        private void DumpStateRegion(string name, uint physBase, int byteCount)
        {
            LoadLogWrite($"MEM ----- {name} @ phys 0x{physBase:X8} ({byteCount} bytes) -----");
            for (int off = 0; off < byteCount; off += 32)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder(128);
                sb.Append($"MEM 0x{physBase + (uint)off:X8}:");
                // An unreadable cell prints as dashes, never as 00000000 - zero is a
                // real value here, so a swallowed fault used to read as data. The
                // reason is named once per line, after the eight cells.
                string? lineReason = null;
                for (int k = 0; k < 32; k += 4)
                {
                    sb.Append(' ');
                    if (TryReadPhysicalForStateDump(physBase + (uint)(off + k), out uint v, out string? why))
                    {
                        sb.Append(v.ToString("X8"));
                    }
                    else
                    {
                        sb.Append("--------");
                        lineReason ??= why;
                    }
                }
                if (lineReason != null)
                {
                    sb.Append("   ---- ").Append(lineReason);
                }
                LoadLogWrite(sb.ToString());
            }
        }

        /// <summary>
        /// Physical 32-bit read for the state dump.
        /// </summary>
        /// <remarks>
        /// Never faults and never disturbs the MMS - it goes straight at the memory the way the
        /// microcode's own paging-off table reads do.
        /// <para><b>Why this reports failure instead of returning zero</b></para>
        /// It used to answer <c>0</c> both for "no memory attached" and for "the read threw", so a
        /// dump could not tell an unreadable cell from a cell that really holds zero - and zero is a
        /// real value on this machine. That is the opposite of the rule this same file applies when it
        /// prints <c>----</c> followed by a reason rather than a number. Plan item 0.3.
        /// </remarks>
        /// <param name="physicalAddress">
        /// Physical byte address to read.
        /// </param>
        /// <param name="value">
        /// The 32-bit value read, or <c>0</c> when the read did not succeed.
        /// </param>
        /// <param name="reason">
        /// Why the read did not succeed, or <c>null</c> when it did.
        /// </param>
        /// <returns>
        /// True when <paramref name="value"/> holds a value actually read from memory.
        /// </returns>
        private bool TryReadPhysicalForStateDump(uint physicalAddress, out uint value, out string? reason)
        {
            if (Memory == null)
            {
                value = 0u;
                reason = "no memory";
                return false;
            }
            try
            {
                value = Memory.Read(physicalAddress, 4);
                reason = null;
                return true;
            }
            catch (Exception ex)
            {
                value = 0u;
                reason = ex.GetType().Name;
                return false;
            }
        }

        /// <summary>
        /// T4.4 - write ONE state dump to its OWN file, with no behaviour log.
        ///
        /// <para><see cref="DumpMachineState"/> returns immediately unless a load log is open,
        /// so until now the only way to read the machine's state was to arm the full behaviour
        /// capture - which runs to hundreds of megabytes. That is a steep price for "what is in
        /// control-store word 007771B?", and it is why state questions kept costing a fresh boot
        /// instead of a grep.</para>
        ///
        /// <para>This points the same writer at a file of its own, so the dump logic is REUSED
        /// rather than copied - a second implementation would drift from the first, and the one
        /// that drifts is always the one nobody runs.</para>
        ///
        /// <para>Safe on every path: an existing load log is preserved and restored, and any
        /// failure is swallowed, because a diagnostic must never break a run.</para>
        /// </summary>
        public void DumpMachineStateToFile(string path, string label)
        {
            System.IO.StreamWriter? saved = _loadLog;
            System.IO.StreamWriter? own = null;
            try
            {
                own = new System.IO.StreamWriter(path, false);
                _loadLog = own;
                DumpMachineState(label);
                own.Flush();
            }
            catch
            {
                // diagnostics must never break the run
            }
            finally
            {
                _loadLog = saved;                 // restore BEFORE disposing, so a throw in
                own?.Dispose();                   // Dispose cannot leave the log pointing at it
            }
        }

        /// <summary>
        /// Closes the load log, writing a final <see cref="DumpMachineState"/>
        /// first so the file ends with the machine's state as well as its
        /// behaviour. Safe to call when no log is open.
        /// </summary>
        public void StopLoadLog()
        {
            if (_loadLog == null)
            {
                return;
            }
            try
            {
                DumpMachineState("final");
                _loadLog.WriteLine($"# END tick={TickCount} lines={_loadLogLines}");
                _loadLog.Flush();
                _loadLog.Dispose();
            }
            catch
            {
                // diagnostics must never break the run
            }
            _loadLog = null;
        }

        /// <summary>
        /// One memory access into the load log: which channel (I or D), the logical
        /// address, the physical address it translated to, width, and the VALUE. The
        /// value is the point - a capability write into segment 31's slot is only
        /// recognisable if the number written is recorded beside the address.
        /// </summary>
        private void LoadLogMem(string kind, MmsChannel channel, uint la, uint phys, int width, uint value, string note)
        {
            if (_loadLog == null)
            {
                return;
            }
            string side = ReferenceEquals(channel, Regs.Imm) ? "I" : "D";
            LoadLogWrite(
                $"{kind} {side} la={la:X8} ph={phys:X8} w={width} val={value:X8}"
                + (note.Length != 0 ? $" [{note}]" : "")
                + $" CS={Convert.ToString(State.Mpc, 8)} t={TickCount}");
        }

        /// <summary>
        /// Write an arbitrary event into the load log (no-op when it is not armed).
        /// Used by the 3022 adapter to record the ND-100 -&gt; ND-500 MAILBOX traffic -
        /// the activates, the MICFU messages and the TAG-OUT dataway - in the SAME
        /// ordered stream as the microwords. Domain loading, process start and
        /// scheduling all arrive as messages, so a transcript that shows only what
        /// the engine executed cannot be replayed on the functional CPU: it also has
        /// to show what the engine was ASKED to do, interleaved.
        /// </summary>
        public void LoadLogEvent(string line)
        {
            if (_loadLog == null)
            {
                return;
            }
            LoadLogWrite($"EV {line} t={TickCount}");
        }

        private void LoadLogWrite(string line)
        {
            if (_loadLog == null)
            {
                return;
            }
            try
            {
                _loadLog.WriteLine(line);
                _loadLogLines++;
                // Periodic flush: keeps the tail recoverable after a crash without
                // paying an open/close per line.
                if ((_loadLogLines & 0x3FFF) == 0)
                {
                    _loadLog.Flush();
                }
            }
            catch
            {
                // diagnostics must never break the run
            }
        }

        /// <summary>
        /// DIAGNOSTIC: read <paramref name="count"/> raw PROGRAM bytes at a LOGICAL
        /// address through the instruction MMU channel, formatted as hex, or a reason
        /// string when the address cannot be translated or read (2026-08-23).
        ///
        /// WHY IT EXISTS. An illegal-instruction stop names an address, and the only
        /// way to tell "the engine lacks this opcode" from "control branched into
        /// data" is to LOOK AT THE BYTES THERE. Reading them after the run is useless
        /// because the failing process's mapping is gone by then, so this is called
        /// from inside the engine at the moment of the stop, while PROCC and the page
        /// tables still belong to the process that died.
        ///
        /// It uses <see cref="MmsChannel.TranslateForInspection"/>, a read-only
        /// lookup that bumps no counter and latches no fault - a diagnostic must not
        /// perturb the state it is reporting on. An earlier version called the live
        /// Translate, which incremented TsbMisses and latched a fault on every
        /// unmapped byte, so a dump that reached past the resident pages corrupted
        /// the MMU miss statistics. An unresident or paging-off byte yields a reason
        /// string rather than invented data.
        /// </summary>
        public string DumpProgramBytes(uint logicalAddress, int count)
        {
            if (Memory == null)
            {
                return "(no memory attached)";
            }
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < count; i++)
            {
                uint la = logicalAddress + (uint)i;
                // Inspection-only: the ordinary Translate would bump TsbMisses and
                // latch a fault on any unmapped byte, so a dump that reached past
                // the resident pages (e.g. the "@pre-24" window below the program)
                // silently corrupted the MMU miss statistics the tests measure.
                MmsResult r = Regs.Imm.TranslateForInspection(la, false, out uint phys);
                // Bypass = paging off (physical == logical), Hit = a real translation.
                // Fault and Presented mean no address was produced - say so rather
                // than reading whatever the out parameter happened to hold.
                if (r != MmsResult.Hit && r != MmsResult.Bypass)
                {
                    sb.Append('<').Append(r).Append('>');
                    break;
                }
                // The physical address can still be outside the backing store -
                // paging-off (Bypass) hands back the logical address unchanged, and
                // an illegal-instruction dump window (e.g. "@pre-24") can point below
                // 0 or past the memory. IMicroMemory exposes no size, so read
                // defensively: a diagnostic must never throw and take the run down
                // with it - report the edge and stop, like the fault case above.
                uint b;
                try
                {
                    b = Memory.Read(phys, 1);
                }
                catch (System.IndexOutOfRangeException)
                {
                    sb.Append("<oob>");
                    break;
                }
                sb.Append(b.ToString("X2"));
                sb.Append(' ');
            }
            return sb.ToString();
        }

        /// <summary>Every CALL return-address write (002345B) taken with P still
        /// on the re-parse anchor - i.e. the count operand was never consumed and
        /// L is one byte short. Rare by construction.</summary>
        private readonly System.Collections.Generic.List<string> _retAddrTrail = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_retAddrTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> RetAddrTrail => _retAddrTrail;

        /// <summary>Every microword that WRITES P with the live re-parse anchor -
        /// the failure precondition, whatever path produces it.</summary>
        private readonly System.Collections.Generic.List<string> _pAnchorTrail = new System.Collections.Generic.List<string>();

        /// <summary>See <see cref="_pAnchorTrail"/>.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PAnchorTrail => _pAnchorTrail;

        /// <summary>Every AD,PC transfer of the NPC latch into P, with the
        /// microword that did it - diagnostic only. The context load and the
        /// CALL path both drive P this way, so a process starting at the wrong
        /// address shows up here.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PTrail => _pTrail;

        /// <summary>The recorded MICROCODE-raised traps (S2 forcing bits 1/2)
        /// with the microword path into each - diagnostic only.</summary>
        public System.Collections.Generic.IReadOnlyList<string> TrapTrail => _trapTrail;

        /// <summary>
        /// A translated channel READ (milestone 6). Handles 2KB-page-crossing
        /// accesses by translating each page separately. Returns false when the
        /// access faulted (fault latched, S2 raised, memory untouched, value 0)
        /// or was a locked-channel presentation.
        /// </summary>
        internal bool ChannelRead(MmsChannel channel, uint la, int width, out uint value, bool alt = false)
        {
            value = 0;
            if (Memory == null)
            {
                throw new NotImplementedException(
                    $"memory access at CS {Convert.ToString(State.Mpc, 8)}B: no IMicroMemory attached");
            }
            if (!channel.PagingOn && !channel.Locked)
            {
                value = Memory.Read(la, width);
                // Milestone 12: every REAL memory access marks the PUWP
                // tables (PGU on use; ChannelWrite adds WIP) - "the bit is
                // automatically set by hardware" (ND-05.009.4 §16.16/16.20).
                channel.MarkAccess(la, false);
                LoadLogMem("R ", channel, la, la, width, value, "paging-off");
                return true;
            }
            if ((la & 0x7FF) + (uint)width <= 0x800)
            {
                switch (channel.Translate(la, false, alt, out uint phys))
                {
                    case MmsResult.Fault:
                        LoadLogMem("R ", channel, la, 0, width, 0, "FAULT");
                        RaiseMmFault(channel);
                        return false;
                    case MmsResult.Presented:
                        LoadLogMem("R ", channel, la, 0, width, 0, "presented(locked)");
                        return false;               // locked probe: no access, data discarded
                    default:
                        value = Memory.Read(phys, width);
                        channel.MarkAccess(phys, false);    // milestone 12: PGU
                        LoadLogMem("R ", channel, la, phys, width, value, "");
                        return true;
                }
            }
            // Page-crossing: translate byte by byte (each page separately).
            for (int i = 0; i < width; i++)
            {
                switch (channel.Translate(la + (uint)i, false, alt, out uint phys))
                {
                    case MmsResult.Fault:
                        RaiseMmFault(channel);
                        value = 0;
                        return false;
                    case MmsResult.Presented:
                        value = 0;
                        return false;
                    default:
                        value = (value << 8) | Memory.Read(phys, 1);
                        channel.MarkAccess(phys, false);    // milestone 12: PGU per page
                        break;
                }
            }
            return true;
        }

        /// <summary>
        /// A translated channel WRITE (milestone 6) - the write twin of
        /// <see cref="ChannelRead"/>. Returns false on fault/presentation
        /// (memory untouched).
        /// </summary>
        /// <summary>Diagnostic data watch: lowest logical address to log writes
        /// for. Defaults ABOVE <see cref="WatchHigh"/> so the watch is off.</summary>
        public uint WatchLow = 0xFFFFFFFF;

        /// <summary>Diagnostic data watch: highest logical address to log.</summary>
        public uint WatchHigh;

        private readonly System.Collections.Generic.List<string> _watchLog = new System.Collections.Generic.List<string>();
        private const int WatchLogMax = 256;
        private int _watchHits;

        /// <summary>The recorded data-watch hits (see <see cref="WatchLow"/>). Capped at
        /// <see cref="WatchLogMax"/> rows; use <see cref="WatchHits"/> for the TOTAL.</summary>
        public System.Collections.Generic.IReadOnlyList<string> WatchLog => _watchLog;

        /// <summary>TOTAL number of writes that hit the watched range, counted even after the row
        /// cap is reached - the denominator. Mirrors the ND-100 lane's DiagMemWatchHits: a first-N
        /// row cap with no total silently drops later hits and reads as "that is all of them", which
        /// is exactly how the write that matters gets missed on a busy region. See memory
        /// record-all-not-the-last / diagnostic-rings-not-first-N-caps.</summary>
        public int WatchHits => _watchHits;

        // ── PHYSICAL WRITE WATCH (2026-09-22) ───────────────────────────────────────────────
        // The watch above triggers on the LOGICAL address, which is the right question when you
        // know the segment and offset. It is the WRONG question when what you have is a physical
        // byte - "who writes byte 0o24 of this descriptor" - because the writer may reach it
        // through any logical address, or with paging off and no logical address at all.
        // The functional lane has had RETROCORE_ND500_PHYSWATCH_ADDRS for that since 2026-09-12;
        // the microword lane had nothing, which is why the SINTRAN byte 0o24 question was parked
        // rather than answered. This is the missing half.
        //
        // ChannelWrite stores through THREE separate paths - paging-off (where `la` already IS
        // the physical address), translated, and the page-crossing byte loop - so the watch is a
        // helper called from all three rather than one test at the top. A watch wired into only
        // the common path prints a convincing silence for exactly the writes that are unusual,
        // which are the ones worth watching (see memory instruments-with-no-caller).

        /// <summary>Physical byte addresses to watch, from ND500UC_PHYSWATCH. Empty = off.</summary>
        public static readonly System.Collections.Generic.List<uint> PhysWatchAddrs = ParsePhysWatch();

        /// <summary>Bytes either side of each watched address that still count as a hit
        /// (ND500UC_PHYSWATCH_SPAN, decimal; default 0 = the exact byte).</summary>
        public static uint PhysWatchSpan = ParsePhysWatchSpan();

        private readonly System.Collections.Generic.List<string> _physWatchLog = new System.Collections.Generic.List<string>();
        private const int PhysWatchLogMax = 512;
        private int _physWatchHits;

        /// <summary>The recorded physical-write hits. Capped at <see cref="PhysWatchLogMax"/>
        /// rows; <see cref="PhysWatchHits"/> is the TOTAL.</summary>
        public System.Collections.Generic.IReadOnlyList<string> PhysWatchLog => _physWatchLog;

        /// <summary>TOTAL physical writes that hit a watched address, counted past the row cap.</summary>
        public int PhysWatchHits => _physWatchHits;

        /// <summary>ND500UC_PHYSWATCH: comma/space/semicolon-separated HEX physical byte
        /// addresses. Hex with no prefix needed, "0x" accepted.</summary>
        private static System.Collections.Generic.List<uint> ParsePhysWatch()
        {
            var list = new System.Collections.Generic.List<uint>();
            string? e = Environment.GetEnvironmentVariable("ND500UC_PHYSWATCH");
            if (string.IsNullOrWhiteSpace(e))
            {
                return list;
            }
            string[] toks = e.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < toks.Length; i++)
            {
                string t = toks[i].Trim();
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    t = t.Substring(2);
                }
                if (uint.TryParse(t, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out uint a))
                {
                    list.Add(a);
                }
            }
            return list;
        }

        private static uint ParsePhysWatchSpan()
        {
            string? e = Environment.GetEnvironmentVariable("ND500UC_PHYSWATCH_SPAN");
            return !string.IsNullOrWhiteSpace(e) && uint.TryParse(e, out uint s) ? s : 0u;
        }

        /// <summary>
        /// Record a physical write if it lands on a watched address. <paramref name="how"/> names
        /// which of ChannelWrite's three store paths it came through, because "the address was
        /// never translated" and "it translated here" are different answers to the same question.
        /// </summary>
        private void NotePhysWrite(uint phys, int width, uint value, string how, uint la)
        {
            var list = PhysWatchAddrs;
            if (list.Count == 0)
            {
                return;
            }
            bool hit = false;
            for (int i = 0; i < list.Count && !hit; i++)
            {
                uint w = list[i];
                uint lo = w >= PhysWatchSpan ? w - PhysWatchSpan : 0;
                // A write of `width` bytes at `phys` COVERS phys..phys+width-1, so a watched byte
                // inside a wider store is a hit. Testing only the start address misses exactly the
                // case where a byte is written as part of a word, which is how most of them are.
                hit = phys + (uint)width - 1 >= lo && phys <= w + PhysWatchSpan;
            }
            if (!hit)
            {
                return;
            }
            _physWatchHits++;

            // A RING, NOT A FIRST-N CAP (changed 2026-09-22, first run it was used on).
            // The first run of this watch armed it over a swapper page and came back with 957
            // hits but 513 rows that were ALL one zero-fill loop at CS 10050B - the fill happens
            // early, fills the cap, and every later write is counted and thrown away. The writes
            // worth seeing are almost always the LATE ones, because the early ones are somebody
            // clearing the region. Keeping the last N instead costs nothing and is the
            // difference between a diagnostic and a log of the boot. See memory
            // diagnostic-rings-not-first-N-caps.
            if (_physWatchLog.Count == PhysWatchLogMax)
            {
                _physWatchLog.RemoveAt(0);
            }
            // THE LOGICAL ADDRESS IS ON THE ROW, not just the physical one (added 2026-09-22 on
            // this watch's second run). Without it a physical hit cannot be tied back to the
            // structure it belongs to, and the first run nearly produced a wrong answer because
            // of exactly that: a stride-100 table was found at phys 0x5A000 and taken for the
            // swapper descriptors at logical 0x08038000, on an address inference. It was only
            // refuted by noticing that the LOGICAL watch covering that same range recorded zero
            // hits in the same run. One extra field on the row answers it outright.
            _physWatchLog.Add(
                $"PHYS=0x{phys:X8} LA=0x{la:X8} w={width} val=0x{value:X8} [{how}] "
                + $"instr=0x{Prefetch.InstructionStart:X8} P=0x{Regs.P:X8} "
                + $"opcode={Convert.ToString(Prefetch.Opcode, 8)}B "
                + $"CS={Convert.ToString(State.Mpc, 8)}B");
        }

        internal bool ChannelWrite(MmsChannel channel, uint la, int width, uint value, bool alt = false)
        {
            if (Memory == null)
            {
                throw new NotImplementedException(
                    $"memory access at CS {Convert.ToString(State.Mpc, 8)}B: no IMicroMemory attached");
            }
            // ── DATA WATCH (diagnostic, off unless armed). A return to a
            // garbage address is a broken frame cell, and the only question
            // that matters is WHICH INSTRUCTION WROTE IT - the trail says where
            // the machine went, not who moved the ground under it. Records the
            // macro instruction address, the microword address and the value
            // for every write that touches the watched range. Never on in
            // normal operation: WatchLow stays above WatchHigh until armed. ──
            if (la >= WatchLow && la <= WatchHigh)
            {
                // Count EVERY hit (the denominator) before the row cap, so a busy region does not
                // read as "256 writes, done" when it was really thousands.
                _watchHits++;
                if (_watchLog.Count < WatchLogMax)
                {
                    // NOTE the two different addresses: INSTR is the macro
                    // instruction being executed (Prefetch.InstructionStart) and P
                    // is the live P register. They are NOT the same thing, and
                    // labelling the first one "P" made a context-save write look
                    // like it came from a different address than it did.
                    _watchLog.Add($"LA=0x{la:X8} w={width} val=0x{value:X8} "
                        + $"instr=0x{Prefetch.InstructionStart:X8} P=0x{Regs.P:X8} "
                        + $"opcode={Convert.ToString(Prefetch.Opcode, 8)}B "
                        + $"CS={Convert.ToString(State.Mpc, 8)}B");
                    // The last stored row names how many more were dropped, so the cap is never a
                    // silent edge (see memory a-window-edge-is-not-the-runs-end).
                    if (_watchLog.Count == WatchLogMax)
                    {
                        _watchLog.Add($"# WATCH ROW CAP {WatchLogMax} REACHED - see WatchHits for the total; rows past here are counted but not stored");
                    }
                }
            }
            if (!channel.PagingOn && !channel.Locked)
            {
                // Paging off: the logical address IS the physical one.
                NotePhysWrite(la, width, value, "paging-off", la);
                Memory.Write(la, width, value);
                channel.MarkAccess(la, true);       // milestone 12: PGU + WIP
                LoadLogMem("Wr", channel, la, la, width, value, "paging-off");
                return true;
            }
            if ((la & 0x7FF) + (uint)width <= 0x800)
            {
                switch (channel.Translate(la, true, alt, out uint phys))
                {
                    case MmsResult.Fault:
                        LoadLogMem("Wr", channel, la, 0, width, value, "FAULT");
                        RaiseMmFault(channel);
                        return false;
                    case MmsResult.Presented:
                        LoadLogMem("Wr", channel, la, 0, width, value, "presented(locked)");
                        return false;
                    default:
                        NotePhysWrite(phys, width, value, "translated", la);
                        Memory.Write(phys, width, value);
                        channel.MarkAccess(phys, true);     // milestone 12: PGU + WIP
                        LoadLogMem("Wr", channel, la, phys, width, value, "");
                        return true;
                }
            }
            // Page-crossing write: all pages must translate BEFORE any byte is
            // stored (a half-done store would corrupt the retry).
            Span<uint> phys2 = stackalloc uint[4];
            for (int i = 0; i < width; i++)
            {
                switch (channel.Translate(la + (uint)i, true, alt, out phys2[i]))
                {
                    case MmsResult.Fault:
                        RaiseMmFault(channel);
                        return false;
                    case MmsResult.Presented:
                        return false;
                }
            }
            for (int i = 0; i < width; i++)
            {
                uint b = (uint)(value >> ((width - 1 - i) * 8)) & 0xFF;
                NotePhysWrite(phys2[i], 1, b, "page-crossing", la + (uint)i);
                Memory.Write(phys2[i], 1, b);
                channel.MarkAccess(phys2[i], true);         // milestone 12: PGU + WIP per page
            }
            return true;
        }

        /// <summary>
        /// A decode-time effective-address PROBE (milestone 6): the real 5018
        /// prefetches operands ahead, so an unmapped operand faults at DECODE -
        /// before the entry microword executes (the armed trap force preempts
        /// the dispatched entry). No data moves; a miss latches the fault and
        /// raises S2.
        /// </summary>
        internal void ProbeData(uint la, bool isWrite, bool operandAlt)
        {
            // Operand presentations follow the DEFAULT alternative-area
            // selection, MMOD bit 0 (milestone 6b; NEC-01 §3.17.5), OR'ed with
            // the operand's OWN ALT prefix (0310B, ND-05.009.4 §8.14 - real
            // since milestone B3; see Prefetch500.DecodedOperand.Alt).
            if (Regs.Dmm.Translate(la, isWrite, DataAltDefault || operandAlt, out _) == MmsResult.Fault)
            {
                RaiseMmFault(Regs.Dmm);
            }
        }

        /// <summary>
        /// An ADDRESS-ONLY operand presentation (2026-08-18): the LADDR family
        /// (carved entries 000442B-000450B) reads the operand's effective
        /// address back through <c>A,XD,DLADDR</c> and never touches the
        /// operand, so the address is only LATCHED - not translated, and it can
        /// never page-fault. See <see cref="MmsChannel.Present"/> for the full
        /// citation trail and the real-SINTRAN measurement that pinned it.
        /// </summary>
        internal void PresentDataAddress(uint la)
        {
            Regs.Dmm.Present(la);
        }

        /// <summary>The default alternative-address-area selection for operand
        /// presentations and OR'ed-type requests: MMOD bit 0 ("Alternative
        /// address area (default)", NEC-01 §3.17.5). Zero on every executed
        /// real path - INFERRED item 42.</summary>
        internal bool DataAltDefault => (Regs.Mmod & 1) != 0;

        /// <summary>
        /// An instruction-stream read for the prefetch (milestone 6): translated
        /// through the IMM. Returns false when the fetch faulted (decode must
        /// abort structurally; the trap force dispatches the walker).
        /// </summary>
        internal bool InstrRead(uint la, int width, out uint value)
        {
            return ChannelRead(Regs.Imm, la, width, out value);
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
                // the pair - AM := most, AL := least (see _xresPairDelivery).
                // Milestone 19 (item 98): a SINGLE XRES delivery under the
                // D-twin XBL shape takes the XBL latch as the LEAST half -
                // D LOOPD's 002261B keeps the index's least word through the
                // non-DOUBLE decrement (see _xresXblLeastToAd).
                Regs.Am[sel - DselAdBase] = value; Prefetch500.RegisterWriteTrace?.Invoke($"Am[{sel - DselAdBase}]:={value:X8} at {Convert.ToString(address, 8)}B (D,AD#)");
                Regs.Al[sel - DselAdBase] = _xresPairDelivery ? Regs.Fpu.ResultLeast
                    : _xresXblLeastToAd ? Regs.XblLatch : value;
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
