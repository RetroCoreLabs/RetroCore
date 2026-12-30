//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The codes of the three operand select fields of the microword: what drives the A bus (ASEL), what drives
    /// the B bus (BSEL) and where the result goes (DSEL). Appendix A of ND-30.013.02 lists them.
    /// </summary>
    internal static class BusSelect
    {
        // ----- ASEL codes (octal in comments; Appendix A A,* rows) -----
        internal const int AselAmBase = 0;           // A,AM#n   = 0..37B
        internal const int AselAlBase = 0x20;        // A,AL#n   = 40B..77B
        internal const int AselData = 0x80;          // A,DATA   = 200B (memory data)
        internal const int AselBmBase = 0x100;       // A,BM#n   = 400B..437B (one-hot bit masks)
        internal const int AselXdIsts1 = 0x192;      // A,XD,ISTS1 = 622B
        internal const int AselXdIcInhLu = 0x198;    // A,XD,ICINHLU = 630B
        internal const int AselXdIcInhLl = 0x199;    // A,XD,ICINHLL = 631B
        internal const int AselXdIzpa = 0x19F;       // A,XD,IZPA = 637B
        internal const int AselXdIwipgu = 0x19B;     // A,XD,IWIPGU = 633B (WIP/PGU broadside - milestone 12;
                                                    // sits between ILADDR 632B and IRADDR 634B, def json rows 410-412)
        internal const int AselXdDwipgu = 0x1AB;     // A,XD,DWIPGU = 653B (between DLADDR 652B and DRADDR 654B)
        internal const int AselXdDsts1 = 0x1A2;      // A,XD,DSTS1 = 642B
        internal const int AselXdDcInhLu = 0x1A8;    // A,XD,DCINHLU = 650B (alias: DMM scratch file)
        internal const int AselXdDcInhLl = 0x1A9;    // A,XD,DCINHLL = 651B (alias: DMSTS - milestone 6)
        internal const int AselXdDzpa = 0x1AF;       // A,XD,DZPA = 657B
        internal const int AselXdIsts0 = 0x193;      // A,XD,ISTS0 = 623B (bit 4 = TSB fault)
        internal const int AselXdIsts2 = 0x191;      // A,XD,ISTS2 = 621B (DETAILS: base 62B, sub 020000B=1)
        internal const int AselXdIlAddr = 0x19A;     // A,XD,ILADDR = 632B (IMM logical address)
        internal const int AselXdIrAddr = 0x19C;     // A,XD,IRADDR = 634B (IMM real address)
        internal const int AselXdDsts0 = 0x1A3;      // A,XD,DSTS0 = 643B
        internal const int AselXdDsts2 = 0x1A1;      // A,XD,DSTS2 = 641B (DETAILS 011177: base 64B, sub 020000B=1)
        internal const int AselXdDrAddr = 0x1AC;     // A,XD,DRADDR = 654B (DMM real address)
        internal const int AselXdMistat = 0x1C7;     // A,XD,MISTAT = 707B (micro status - reads 0)
        internal const int AselBmr = 0x120;          // A,BMR    = 440B (decoded BMR bit - one-hot)
        // A,XD,BMR = 724B - the RAW bit number. Field-extracted from the image, not guessed:
        // word 001776B's ASEL (bits 134-125) is 0x1D4, and the same extraction gives 440B for
        // 000017B's A,BMR and 20B for 001775B's A,AM#20, which match the known constants.
        internal const int AselXdBmr = 0x1D4;
        internal const int AselXdDlAddr = 0x1AA;     // A,XD,DLADDR = 652B (DMM logical address)
        internal const int AselXdLl = 0x1B0;         // A,XD,LL  = 660B (lower limit register)
        internal const int AselXdHl = 0x1B1;         // A,XD,HL  = 661B (higher limit register)
        internal const int AselAdNpc = 0x1B2;        // AD,NPC   = 662B (dest = next program counter)
        internal const int AselAdIlc = 0x1B6;        // AD,ILC   = 666B (dest = instr look-ahead counter)
        internal const int AselAdPc = 0x1C3;         // AD,PC    = 703B (dest = program counter)
        internal const int AselXdMmod = 0x1C4;       // A,XD,MMOD = 704B (memory modus read-back)
        internal const int AselXdTrapInf = 0x1C6;    // A,XD,TRAPINF = 706B (5010 trap information)
        internal const int AselXdIndxcBase = 0x1D8;  // A,XD,INDXC#0-3 = 730B-733B (index counters)
        internal const int AselXdLc = 0x1F2;         // A,XD,LC  = 762B (loop counter read-back)
        internal const int AselXdDisp = 0x1F3;       // A,XD,DISP = 763B ("DISPLACEMENT REG" - milestone 8:
                                                    // the prefetch's inline 4-byte address part; CALL's
                                                    // entry 000317B reads the subroutine address with it)
        internal const int AselXdS1 = 0x1C0;         // A,XD,S1  = 700B
        internal const int AselXdS2 = 0x1C1;         // A,XD,S2  = 701B
        internal const int AselXdTe = 0x1C2;         // A,XD,TE  = 702B
        internal const int AselXdPstat = 0x1D5;      // A,XD,PSTAT = 725B ("PREFETCH STATUS" - milestone 9:
                                                    // the MON writer's privilege test 010506B reads bit 1)
        internal const int AselXdSarg = 0x1D0;       // A,XD,SARG = 720B
        internal const int AselXdLarg = 0x1D1;       // A,XD,LARG = 721B
        internal const int AselXdIdat = 0x1F0;       // A,XD,IDAT = 760B "INSTRUCTION MEMORY DATA" (milestone 18:
                                                    //   the 5018 instruction-channel data read-back - ENTT's
                                                    //   program-memory copy sub 007557B reads the I-side MEMRQ)
        internal const int AselXdConst = 0x1F1;      // A,XD,CONST = 761B "INSTRUCTION CONSTANT" (milestone 18:
                                                    //   read back COMPLEMENTED - 007560B pairs it with ALU,ADIRC;
                                                    //   see INFERRED item 92)
        internal const int AselXdShc = 0x1D3;        // A,XD,SHC = 723B ("SHIFT COUNT REGISTER" read-back,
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
        internal const int AselShcfrLow = 0x40;      // SHCFR combos: raw ASEL 100B-177B
        internal const int AselShcfrHigh = 0x7F;
        internal const int AselXdIodIn = 0x1E0;      // A,XD,IODIN = 740B
        internal const int AselXBase = 0x300;        // A,X#n    = 1400B..1403B
        internal const int AselL = 0x380;            // A,L      = 1600B
        internal const int AselP = 0x381;            // A,P      = 1601B
        internal const int AselB = 0x382;            // A,B      = 1602B
        internal const int AselR = 0x383;            // A,R      = 1603B
        internal const int AselSp = 0x385;           // A,SP     = 1605B

        // ----- BSEL codes (Appendix A B,* rows) -----
        internal const int BselData = 0x40;          // B,DATA   = 100B (memory data on the B bus)
        internal const int BselBmr = 0xA0;           // B,BMR    = 240B (decoded BMR bit - one-hot)
        internal const int BselBmBase = 0x80;        // B,BM#n   = 200B..237B
        internal const int BselAmBase = 0x100;       // B,AM#n   = 400B..437B
        internal const int BselAlBase = 0x120;       // B,AL#n   = 440B..477B
        internal const int BselExtResult = 0x1C0;    // raw 700B = external ARITH result (INFERRED - see ReadB)
        internal const int BselExtResultLeast = 0x1C4;   // raw 704B = ext result LEAST word (milestone 14 - the 001107B D-store collect)
        internal const int BselExtResultLeastRaw = 0x1CC;   // B,XRESL NSEXCONV = 714B, the same word without sign extension
        internal const int BselEa1 = 0xC0;           // B,EA1    = 300B (effective address reg 1 - complemented read, see ReadB)
        internal const int BselEa2 = 0xC1;           // B,EA2    = 301B (effective address reg 2)

        // ----- DSEL codes (Appendix A D,* rows) -----
        internal const int DselXBase = 0x80;         // D,X#n      = 200B..203B
        internal const int DselL = 0x101;            // D,L        = 401B (pointer register L)
        internal const int DselR = 0x102;            // D,R        = 402B (pointer register R)
        internal const int DselB = 0x103;            // D,B        = 403B (pointer register B)
        internal const int DselAmBase = 0x180;       // D,AM#n     = 600B..637B
        internal const int DselAlBase = 0x200;       // D,AL#n     = 1000B..1037B
        internal const int DselAdBase = 0x280;       // D,AD#n     = 1200B..1237B (both halves)
        internal const int DselDataIn = 0x348;       // D,DATAIN   = 1510B (data-in hold register)
        internal const int DselExtBase = 0x300;      // MMS/cache group 1400B..1477B (no-op,
        internal const int DselExtEnd = 0x33F;       //   EXCEPT the carved-out real cells below)
        internal const int DselIscrf = 0x316;        // D,ISCRF    = 1426B (IMM scratch file write)
        internal const int DselDscrf = 0x326;        // D,DSCRF    = 1446B (DMM scratch file write)
        // ----- Milestone 6: the 5012/5013 MM destinations carved out of the
        // ext group (token-table encodings, base 14/15 + third column >> 10) -----
        internal const int DselImcntr = 0x310;       // D,ICINHLU  = 1420B (IMCNTR strobe: bit 4 = TSB clear)
        internal const int DselIcon1 = 0x313;        // D,ICON1    = 1423B (control reg 1 - the status scrub)
        internal const int DselDcon1 = 0x323;        // D,DCON1    = 1443B
        internal const int DselIscfa = 0x317;        // D,ISCFA    = 1427B (also D,IZPA - same code)
        internal const int DselIprocc = 0x318;       // D,IPROCC   = 1430B
        internal const int DselIdomr = 0x319;        // D,IDOMR    = 1431B
        internal const int DselIadom = 0x31A;        // D,IADOM    = 1432B
        internal const int DselIcseg = 0x31B;        // D,ICSEG    = 1433B
        internal const int DselItsb = 0x31D;         // D,ITSB     = 1435B (TSB page write - unlocks)
        internal const int DselIwipgu = 0x31E;       // D,IWIPGU   = 1436B (WIP/PGU broadside write-back -
                                                    // milestone 12; def json row 798 between ITSB and ISTSB)
        internal const int DselIstsb = 0x31F;        // D,ISTSB    = 1437B (sequential-TSB top)
        internal const int DselDmcntr = 0x320;       // D,DCINHLU  = 1440B (DMCNTR strobe)
        internal const int DselDscfa = 0x327;        // D,DSCFA    = 1447B (also D,DZPA)
        internal const int DselDprocc = 0x328;       // D,DPROCC   = 1450B
        internal const int DselDdomr = 0x329;        // D,DDOMR    = 1451B
        internal const int DselDadom = 0x32A;        // D,DADOM    = 1452B
        internal const int DselDcseg = 0x32B;        // D,DCSEG    = 1453B
        internal const int DselDtsb = 0x32D;         // D,DTSB     = 1455B
        internal const int DselDwipgu = 0x32E;       // D,DWIPGU   = 1456B (def json row 814)
        internal const int DselDstsb = 0x32F;        // D,DSTSB    = 1457B
        internal const int DselTsbInd = 0x346;       // D,TSBIND   = 1506B (set/reset TSB indicator)
        internal const int DselLl = 0x330;           // D,LL       = 1460B (lower limit register - real)
        internal const int DselHl = 0x331;           // D,HL       = 1461B (higher limit register - real)
        internal const int DselS1 = 0x340;           // D,S1        = 1500B
        internal const int DselS2 = 0x341;           // D,S2        = 1501B
        internal const int DselTe = 0x342;           // D,TE        = 1502B
        internal const int DselTrapOnOff = 0x343;    // D,TRAPONOFF = 1503B
        internal const int DselMmod = 0x345;         // D,MMOD      = 1505B (memory modus - a REAL
                                                    // latch since milestone 5; bits 0/1/5 are read for
                                                    // ALT and the I-walker probe. The old "(no-op)"
                                                    // label here was stale - see Registers.Mmod.)
        internal const int DselTrapClr = 0x347;      // D,TRAPCLR   = 1507B (trap system clear - REAL:
                                                    // clears S2. The old "(no-op)" label was stale;
                                                    // see the handler for why it clears ALL of S2.)
        internal const int DselSetLim = 0x344;       // D,SETLIM    = 1504B ("SET LIMIT CONDS FOR HL-LL" - no-op)
        internal const int DselIcClr = 0x352;        // D,ICCLR     = 1522B (index counter clear - no-op)
        internal const int DselBmr = 0x354;          // D,BMR       = 1524B (bit mask register - bit NUMBER)
        internal const int DselXst1 = 0x34A;         // D,XST1      = 1512B
        internal const int DselCar = 0x351;          // D,CAR       = 1521B
        internal const int DselShc = 0x350;          // D,SHC       = 1520B (shift count register - milestone 13)
        internal const int DselIodOut = 0x360;       // D,IODOUT    = 1540B
        internal const int DselTag = 0x363;          // D,TAG       = 1543B
        internal const int DselCsCnt = 0x364;        // D,CSCNT     = 1544B (5015 CS control - no-op)
        internal const int DselDp = 0x366;           // D,DP        = 1546B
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
        internal const int DselRaw1514 = 0x34C;      // DSEL 1514B = group 6, module 4, function 12.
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
        internal const int DselUnlock = 0x36D;       // UNLOCK      = 1555B (drop 3022 STATUS bit 5)
        internal const int DselLc = 0x370;           // D,LC        = 1560B
        internal const int DselRaw1513 = 0x34B;      // DSEL 1513B = group 6, module 4, function 11 -
                                                    // the other unnamed slot in the STATUS/TRAP/SLICE
                                                    // module, between XST1 (fn 10) and 1514B (fn 12).
                                                    // Same correction as 1514B: not a prefetch strobe.
                                                    // Counted no-op; module certain, function not.
        internal const int DselConst = 0x372;        // D,CONST     = 1562B (constant register)
        internal const int DselRaw1762 = 0x3F2;      // DSEL 1762B IS NAMED: group 7 = XDMOV, module 7,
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
    }
}
