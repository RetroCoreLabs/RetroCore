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
    /// Routes the A operand, B operand and destination selects to the register files.
    /// </summary>
    /// <remarks>
    /// Encodings from microcode-5000-def.json (A_OP 8-bit = 3-bit group + 5-bit register;
    /// B_OP 5-bit; DEST 8-bit):
    ///  - A group 0 = BMG bit masks (BMnn = 1 &lt;&lt; nn octal, BM37 = sign bit).
    ///  - A group 1 / B 0-23 / DEST 0-23 = WRF in encoding order (X1..SC14) plus the
    ///    WRF-adjacent specials (DATA, Q, ALU,STS, ...).
    ///  - Group 4 = MIC: control registers 0-7, RF1/RF2/RF1D/RF2D at 12-15 (SRF indirect
    ///    via RFA1/RFA2; the D variants post-decrement the address register), SRF0-17
    ///    direct at 16-31.
    ///  - Group 6 = IAC, group 7 = DAC (incl. the MARG/SARG/LARG argument sources).
    /// Unimplemented selects (MMS, SPEC, IDU, AAP results) throw with the mnemonic so real
    /// microcode surfaces exactly what to build next; SPEC routes to the Access Module
    /// when that seam lands (phase P4).
    /// </remarks>
    public static class OperandRouter
    {
        /// <summary>
        /// Reads the A operand.
        /// </summary>
        /// <param name="regs">
        /// The register file.
        /// </param>
        /// <param name="word">
        /// The decoded microword (supplies A_OP and the MARG/SARG/LARG argument fields).
        /// </param>
        /// <returns>
        /// The 32-bit A operand value.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the select is not implemented yet.
        /// </exception>
        public static uint ReadA(Registers regs, in Microword word)
        {
            int sel = word.AOp;

            // Group 0: BMG bit masks - BMnn (octal) = 1 << nn.
            if (sel < 32)
            {
                return 1u << sel;
            }

            // Group 1: WRF + WRF-adjacent specials.
            if (sel < 64)
            {
                int reg = sel - 32;
                if (reg < Registers.WrfCount)
                {
                    return regs.Wrf[reg];
                }
                switch (reg)
                {
                    case 24: // A,DATA - memory data input register.
                        return regs.Data;
                    case 25: // A,BMLC - bit mask from the loop counter (1 << LC) [D]. Compensates for a
                             // decrement clocked in the PREVIOUS word: per §9.14 the mask A-cycle runs
                             // before that decrement, so the word after an LCDECR sees 1<<LC_pre-decrement.
                             // LcDecrPrevWord is 1 exactly then, and 0 otherwise (bitfield masks, no
                             // LCDECR, are unaffected). See Registers.LcDecrPrevWord. [SQRTF timing 2026-07-30]
                        return 1u << (((int)regs.Lc + regs.LcDecrPrevWord) & 31);
                    case 27: // A,Q
                        return regs.Q;
                    case 28: // A,ALU,STS
                        return regs.AluSts;
                    case 29: // A,ALU,TE
                        return regs.AluTe;
                    case 31: // A,ALU,REG37 (A_OP 63) with OR_ENABLE OFF - the fixed REG37 A-port.
                             // REG37 is the OR-logic operand register (WRF #0o37). When OR_ENABLE is
                             // SET, ExecuteBody diverts A_OP 63 to ResolveOrOperand (ORCON.A picks
                             // ORA,IN/ORA,OP/...) BEFORE calling here, so this select is only ever
                             // reached with OR_ENABLE CLEAR. In that case the port takes its DEFAULT
                             // source: ORA,IN - the register decoded from the current macro opcode (In).
                             //
                             // DERIVED + VERIFIED from the real B30 microcode (raw OR_ENABLE bit 97 = 0
                             // on each word below; the surrounding READ words that carry ORCON=04 have
                             // bit 97 = 1 and go the ResolveOrOperand path, so they never hit here):
                             //   - PSUMW @002653 "ALU,A+B A,ALU,REG37 B,SC7 D,ALU,REG37 ST,ACCA": the
                             //     A-port must deliver Rn (the accumulator In) so In := In + x*y. B=SC7
                             //     already holds x*y from the AAP2,IMUL @002651. Only In closes the sum.
                             //   - CIND multiply @027120 "AAP2,IMUL A,ALU,REG37 B,SC7": In*(range),
                             //     where SC7 = upper-lower+1; the A-port must be the In accumulator.
                             // Both are In = Wrf[bank(InstrDt) + InstrRin] (integer bank 0, float/double
                             // bank 4) - the SAME resolution as ResolveOrOperand's ORA,IN default and
                             // OrRegisterBank in CpuND5000UC. [A,ALU,REG37 OR_ENABLE-off bring-up 2026-07-30]
                        if (regs.InstrRin < 0)
                        {
                            throw new InvalidOperationException(
                                "A,ALU,REG37 (OR_ENABLE off) with no register-in-instruction metadata for the current opcode");
                        }
                        // DOUBLE operand (InstrDt==5): the value is the E:A register pair (E = high 32,
                        // A = low 32) and THIS port - REG37 with OR_ENABLE OFF - is the DEFERRED
                        // LOW-half read: the second word of an OR-pair whose first (OR_ENABLE-on)
                        // word read the HIGH half through ResolveOrOperand. It is the exact READ-side
                        // mirror of the store-side deferred pair (@002522 OR-enabled write -> E high,
                        // @002523 OR,N-deferred OrEnable=0 write -> A low, see ConvertAwareDestBank's
                        // deferredDoubleLow). The single B30 user is DIVD @002521 (paired with the
                        // HIGH read @002520), which feeds SC10 = the DIVIDEND LOW word - the DIV_64
                        // bit-streamer that @024410 doubles so its MSB enters the remainder through
                        // the divide serial input. An earlier model picked the half by the WORD's own
                        // datatype (TYP,DF -> high); that was calibrated against @002516/@002517,
                        // which are OR_ENABLE-ON words that never reach this port, and it fed the
                        // exponent-laden HIGH word into the mantissa stream (under the old broken
                        // loop semantics the stream was unused, so it went unnoticed - the handoff's
                        // "forced LOW, bit-identical, reverted" experiment). 10.0/2.0 needs LOW (=0)
                        // here to divide exactly. [DIVD deferred low read 2026-08-03]
                        if (regs.InstrDt == 5)
                        {
                            // The deferred word reads the LOW half = the E bank, under the repo-wide
                            // An=HIGH/En=LOW order (commit 1eb8d37e6). An unscoped A-bank read here
                            // once fed every deferred double consumer the HIGH half again: the
                            // two-word double STORE ("D1 =:" @0222) wrote the high half twice and
                            // the low half nowhere. [double-store second half 2026-08-08]
                            // HISTORY: until 2026-08-09 the DIVD CS range (1358-1376) was an E=high
                            // ISLAND that needed the A bank here as its "low"; DIVD migrated to the
                            // engine-wide A=high convention (see CpuND5000UC.OrOperandBank), so its
                            // @002521 dividend-low read now takes the same E bank as everyone else.
                            // Keeping the old island exception fed the dividend HIGH word into the
                            // DIV_64 bit-streamer and polluted the quotient's low half (5.0 ->
                            // 5.000000359). [DIVD A=high migration 2026-08-09]
                            return regs.Wrf[12 + regs.InstrRin];  // E = LOW
                        }
                        // Single float (1) -> A bank (4); integer types -> X bank (0).
                        return regs.Wrf[(regs.InstrDt == 1 ? 4 : 0) + regs.InstrRin];
                    case 30: // A,PXBM (A_OP 62) - "A-BUS IS POST-INDEX BIT-MASK" (mnemonics.md:322).
                             // The Bit Mask Generator (ND-05.020.01 §9.13 @8489) emits a single-bit
                             // mask 1<<PABABM, where PABABM is the bit NUMBER addressed inside the
                             // byte the preceding READ ADACT word loaded into a WRF register. The
                             // downstream microword ANDs this mask with that byte to isolate the bit
                             // (e.g. 000204 "ALU,AND A,PXBM B,SC5"). PABABM was latched at that
                             // ADACT (see CpuND5000UC ADACT block + Registers.Pababm doc): 0 for
                             // non-indexed operands, 7-(Xindex&7) for indexed p=1/8. VERIFIED vs the
                             // functional CpuND500 answer key (BitPosition, Fetch.cs:312-315) and the
                             // manual §9.13 - both agree. [A,PXBM bring-up 2026-07-23]
                        return 1u << (int)(regs.Pababm & 31);
                }
                throw NotImplemented("A_OP", sel);
            }

            // Group 4: MIC control registers, SRF indirect and direct.
            if (sel >= 128 && sel < 160)
            {
                int reg = sel - 128;
                switch (reg)
                {
                    case 0: // A,MIC,MISTS - internal microcode status.
                        return regs.MicMists;
                    case 1: // A,MIC,VECT
                        return regs.MicVect;
                    case 2: // A,MIC,RFA1
                        return regs.Rfa1;
                    case 3: // A,MIC,RFA2
                        return regs.Rfa2;
                    case 4: // A,MIC,STS
                        return regs.MicSts;
                    case 5: // A,MIC,TE
                        return regs.MicTe;
                    case 7: // A,MIC,CNT32 - the 32-bit free-running counter.
                        return regs.MicCnt32;
                    case 12: // A,RF1 - SRF cell addressed by RFA1.
                        return regs.Srf[regs.Rfa1 & (Registers.SrfCount - 1)];
                    case 13: // A,RF2
                        return regs.Srf[regs.Rfa2 & (Registers.SrfCount - 1)];
                    case 14: // A,RF1D - read, then post-decrement RFA1 (descending walks).
                    {
                        uint value = regs.Srf[regs.Rfa1 & (Registers.SrfCount - 1)];
                        regs.Rfa1 = (regs.Rfa1 - 1) & (Registers.SrfCount - 1);
                        return value;
                    }
                    case 15: // A,RF2D
                    {
                        uint value = regs.Srf[regs.Rfa2 & (Registers.SrfCount - 1)];
                        regs.Rfa2 = (regs.Rfa2 - 1) & (Registers.SrfCount - 1);
                        return value;
                    }
                }
                if (reg >= 16)
                {
                    // A,SRF0..A,SRF17 (octal) - direct cells 0-15.
                    return regs.Srf[reg - 16];
                }
                throw NotImplemented("A_OP", sel);
            }

            // Group 2: MMS register latches (identity MMS until G4).
            if (sel >= 64 && sel < 96)
            {
                // A,IMM,MEM (88): instruction-memory data. The actual guest read is performed
                // in CpuND5000UC.ExecuteBody (it needs Memory access) and latched into IRL; this
                // returns that latch so the value flows on the A-bus. All other slots are the
                // identity-MMS register latches.
                if (sel == 88)
                {
                    return regs.Irl;
                }
                if (sel == 74) // A,DMM,PHYS - "A-BUS IS THE DMM PHYSICAL ADDRESS": read back the
                               // physical address the data MMS produced for the most recently resolved
                               // data effective address. PHYLADR @004570 ("ALU,A A,DMM,PHYS ... D,SC5")
                               // reads it after the operand-address reads @004565-567 (AA,EA1) drove the
                               // DAC EA latch. With the MMU/MODUS mapping disabled (the bare/flat harness)
                               // the translation is IDENTITY, so the physical address == that resolved
                               // logical EA = the DAC address-output latch (LatchedEa, the same latch
                               // A,SPEC,DACR / A,DAC,XFER return). Faithful to functional CpuND500
                               // Phyladr.cs (TranslateVirtualAddress(EA) == EA, MMU off) and the 72
                               // SYSTEM_phyladr golden vectors. When a real MMS/page-table walk lands this
                               // must consult the translated physical page frame instead of the identity
                               // EA. [PHYLADR identity MMS 2026-07-30]
                {
                    return regs.LatchedEa;
                }
                int reg = sel & 0xF;
                return sel < 80 ? regs.Dmm[reg] : regs.Imm[reg];
            }

            // Group 3: SPEC - the special registers, including the Access Module seam.
            if (sel >= 96 && sel < 128)
            {
                switch (sel - 96)
                {
                    case 0: // A,SPEC,MOD
                        return regs.Mod;
                    case 1: // A,SPEC,AOB - reading resets AOBF and ATRAP (hardware auto-ack).
                        return regs.Access.ReadAob();
                    case 9: // A,SPEC,AFLAG - AOBF at bit 9, AIBF at bit 10 [V].
                        return regs.Access.ReadAflag();
                    case 11: // A,SPEC,IRL - the Instruction-Read-Latch (last A,IMM,MEM word).
                        return regs.Irl;
                    case 12: // A,SPEC,DACR (sel 108) - "A-BUS IS DAC-REGISTER": read back the DAC
                             // address register, i.e. the effective address the most recent ADACT
                             // resolved (LatchedEa - the same DAC address-output latch A,DAC,XFER
                             // returns). Both the load-address family (RLADDR 000766/000767:
                             // "LADDR ADACT" then "A,SPEC,DACR ... D,DAC,LDRES") and the ENTS frame
                             // setup (ENT_PARAM 0o4257: "A,SPEC,DACR B,SC14 D,SC5 ... LADDR ADACT")
                             // read the resolved EA back through DACR - so DACR = the ADACT EA latch
                             // is faithful across both uses. VERIFIED: unblocks the real swapper
                             // past its ENTS at P=0x08000199 (RealSwapper_Start23B_Diagnostic now
                             // reaches 46 macro instructions before the next, unrelated blocker).
                             // Raw-decoded (A_OP is not an ORCON/MARG field, so the .md value is
                             // reliable here). [swapper unblock 2026-07-23]
                        return regs.LatchedEa;
                    case 15: // A,SPEC,LA - the IDU look-ahead address. An explicit LOADLA /
                             // D,SPEC,LA load sticks until the next instruction dispatch
                             // (LaValid); otherwise the look-ahead tracks the LIVE macro fetch
                             // pointer P - during a body that is the NEXT instruction's address,
                             // which the LREGBL worker prologue @011376 (SC13 := A,SPEC,LA)
                             // depends on for the mask-clear "P unchanged" contract. See the
                             // Registers.La doc for the full evidence chain.
                        return regs.LaValid ? regs.La : regs.P;
                }
                throw NotImplemented("A_OP", sel);
            }

            // Group 5: IDU registers (plain registers until the IDU unit lands, P5).
            if (sel >= 160 && sel < 192)
            {
                switch (sel - 160)
                {
                    case 0: // A,IDU,TE
                        return regs.IduTe;
                    case 1: // A,IDU,HL
                        return regs.IduHl;
                    case 2: // A,IDU,LL
                        return regs.IduLl;
                    case 3: // A,IDU,LIMC
                        return regs.IduLimc;
                    case 5: // A,IDU,STS
                        return regs.IduSts;
                }
                throw NotImplemented("A_OP", sel);
            }

            // Group 6: IAC.
            if (sel >= 192 && sel < 224)
            {
                switch (sel - 192)
                {
                    case 3: // A,IAC,ILAR
                        return regs.Ilar;
                    case 4: // A,IAC,S
                        return regs.S;
                    case 5: // A,IAC,Y
                        return regs.Y;
                    case 6: // A,IAC,SP
                        return regs.Sp;
                    case 10: // A,IAC,L
                        return regs.L;
                    case 11: // A,IAC,P
                        // Two-deep port after a data-side MMS fault (Registers.TrapP1): the first
                        // read drains the ahead-of-fault fetch pointer, every later read yields the
                        // trapping instruction's start. Plain P otherwise.
                        if (regs.TrapP1Armed)
                        {
                            regs.TrapP1Reads++;
                            if (regs.TrapP1Reads >= 2)
                            {
                                return regs.TrapP1;
                            }
                        }
                        return regs.P;
                    case 12: // A,IAC,NPC
                        return regs.Npc;
                }
                throw NotImplemented("A_OP", sel);
            }

            // Group 7: DAC + argument fields.
            if (sel >= 224)
            {
                switch (sel - 224)
                {
                    case 3: // A,DAC,DLAR
                        return regs.Dlar;
                    case 4: // A,DAC,EAO
                    case 5: // A,DAC,EA1
                    case 6: // A,DAC,EA2
                    case 7: // A,DAC,EA3
                        return regs.Ea[sel - 228];
                    case 9: // A,MARG - 8-bit mini argument, sign-extended [D].
                        return (uint)(int)(sbyte)word.Marg;
                    case 10: // A,DAC,B
                        return regs.B;
                    case 11: // A,DAC,R
                        return regs.R;
                    case 14: // A,SARG - 16-bit short argument, SIGN-extended to 32 bits.
                        // [M] ND-05.022.1 §11.3: "During execution in the ND-5000 the short argument is
                        // sign extended to 32 bits by A,SARG." [V] 2026-09-08: HCONVW @001546 is the
                        // B30 word the reference (§20) asked for - `C,ALU ALU,A ALUF,FZRO A,SARG
                        // SARG=100000 D,SC4 COND,MSGN`, then @003220 `OR A,SC3 B,SC4 -> REG37`: the
                        // halfword just read (SC3) is widened by OR-ing SC4 over it, so for a negative
                        // halfword SC4 must be 0xFFFF8000, which only a sign-extended SARG gives.
                        // Zero-extended (the [D] choice this replaced) left 0x8001 -> 0x00008001
                        // (IntConvertDispatchDirectionTests). MARG (case 9) was already sign-extended.
                        return (uint)(int)(short)word.Sarg;
                    case 15: // A,LARG - 32-bit long argument.
                        return word.Larg;
                    case 21: // A field 245. The manual's A table has no such name; "A,DAC,XFER" is
                             // the definition file's guess. The B30 listing reads R through it:
                             // STORERG_1 @011632-@011634 collects L, B, R for SREGBL mask bits
                             // 1-3, the context store @011255-@011263 does the same, the labels
                             // DAC_R_SC10 @014164 and DAC_R_SC6 @014675 say "DAC R", and STORER
                             // @000224 (R =: operand) writes it to the operand. ADACTs run between
                             // those reads, so it cannot be the last ADACT address. [V] 2026-09-20:
                             // corpus vector SREGBL_LtoE4 stored the operand's address as R before.
                        return regs.R;
                }
                throw NotImplemented("A_OP", sel);
            }

            // Groups 2 (MMS), 3 (SPEC), 5 (IDU).
            throw NotImplemented("A_OP", sel);
        }

        /// <summary>
        /// Reads the B operand.
        /// </summary>
        /// <param name="regs">
        /// The register file.
        /// </param>
        /// <param name="word">
        /// The decoded microword (supplies B_OP).
        /// </param>
        /// <returns>
        /// The 32-bit B operand value.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the select is not implemented yet (BCD, ORB,IN).
        /// </exception>
        public static uint ReadB(Registers regs, in Microword word)
        {
            int sel = word.BOp;
            if (sel < Registers.WrfCount)
            {
                return regs.Wrf[sel];
            }
            switch (sel)
            {
                case 24: // B,LC
                    return regs.Lc;
                case 25: // B,Q
                    return regs.Q;
                case 26: // B,BCD - "B-BUS IS BCD CORRECTION (1/4 OR 0/8)"
                         // [microcode-5000-def.json B_OP.26, ND-05.022.1:2162]. Not a register: a
                         // value the hardware GENERATES from the per-nibble no-carry mask that the
                         // three preceding words leave in Q, used to strip the 6-per-digit pre-bias
                         // from the nibbles that did not carry. All eight B,BCD words in the control
                         // store have the same shape, "ALU,A-B CRY,ONE A,<reg> B,BCD D,<dest>".
                         //
                         // Derived from BCD_ADD @022300-@022310 on the corpus PADD 123 + 456:
                         //   022301  SC12 = 0x00789666          the 6-per-digit pre-bias
                         //   022302  SC12 = 0x00BDF666          biased sum; 1+4+6=B, 2+5+6=D,
                         //                                      3+6+6=F, so NO nibble carried
                         //   022303  SC12 = 0x005DF666
                         //   022305-7 Q = SRF7 ANDCB (SC12 XOR A XOR B): the nibbles that did
                         //                                      NOT carry, flagged at each
                         //                                      nibble's carry-IN bit
                         //   022310  RF2D = SC12 - BCD
                         // The answer is 579, so this word must subtract 6 from each of those three
                         // digits: 0x005DF666 - 0x00066666 = 0x00579000. With Q = 0x00111110 that
                         // is exactly 6 * (Q >> 4) - the flag for nibble k sits one nibble up, which
                         // is why the shift is by four.
                         //
                         // A first attempt at this formula was measured on 2026-09-21 and looked
                         // WRONG (8 of 320 vectors). That measurement predated the
                         // descriptor-address fetch fixes: the operands never reached the BCD body
                         // at all, so it was testing the wrong thing. With those in place PADD now
                         // matches the functional oracle exactly (r.Diff empty) for 00+00, 05+03
                         // and 12+34. [B,BCD correction 2026-09-22]
                    return 6u * (regs.Q >> 4);
                case 27: // B,IXC
                    return regs.Ixc;
            }
            throw NotImplemented("B_OP", sel);
        }

        /// <summary>
        /// Writes the ALU result to the destination select.
        /// </summary>
        /// <param name="regs">
        /// The register file.
        /// </param>
        /// <param name="word">
        /// The decoded microword (supplies DEST).
        /// </param>
        /// <param name="value">
        /// The 32-bit result (F bus value).
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the destination is not implemented yet (SPEC, MMS, IDU, DAC parts).
        /// </exception>
        public static void WriteDest(Registers regs, in Microword word, uint value)
        {
            int sel = word.Dest;

            if (sel < Registers.WrfCount)
            {
                regs.Wrf[sel] = value;
                return;
            }

            switch (sel)
            {
                case 24: // D,NONE - default no-op destination.
                    return;
                case 25: // D,IXC
                    regs.Ixc = value;
                    return;
                case 26: // D,LC - F-bus load. Deferred: the value enters the LC-load pipeline at its
                         // input stage and is not visible to LC reads until LcLoadLatency Ticks later
                         // (ND-05.020.01 §9.14 line 8555 - "clocked into the register at the END of the
                         // F-cycle"). See Registers.LcLoadPipe / the pipeline advance at the top of
                         // CpuND5000UC.Tick(). LCDECR stays immediate.
                    regs.LcLoadPipe[Registers.LcLoadLatency - 1] = value;
                    regs.LcLoadPipeValid |= 1 << (Registers.LcLoadLatency - 1);
                    return;
                case 32: // D,SPEC,MOD
                    regs.Mod = value;
                    // Expose the ACCPTRAP bit (ASTS bit 11, "set by microprogram in MDR") to the ACCP
                    // model: when set, the microprogram's next AIB word is a COMMAND for the ACCP, not
                    // raw octobus data. Without this the station forwards the command to the octobus
                    // (kicks enabled) and the microcode hangs in ACCP_WAITI.
                    regs.Access.LastModWrite = value;
                    regs.Access.AccpTrap = (value & (1u << AccessModule.AccpTrapModusBit)) != 0;
                    return;
                case 33: // D,SPEC,AIB - sets AIBF automatically (hardware handshake).
                    regs.Access.WriteAib(value);
                    return;
                case 41: // D,SPEC,TRPARM - trap parameter (semantics P6).
                    regs.TrParm = value;
                    return;
                case 42: // D,SPEC,TRPCLR - trap clear strobe (semantics P6).
                    regs.TrpClr = value;
                    return;
                case 35: // D,SPEC,OC,DP - operand cache, data part. For a constant operand this is the
                         // LOW word of a double (ND-05.020.01 line 6344). The constant mismatch routines
                         // CMIS_I_DF and CMIS_F_DF are the only writers in the B30 image.
                    regs.OcaConstLo = value;
                    return;
                case 38: // D,SPEC,AC - address cache. For a constant operand this is the value the
                         // instruction body reads through the operand port (the HIGH word of a double).
                         // CMIS_I_SF, CMIS_I_DF and CMIS_F_DF are the only writers in the B30 image.
                    regs.OcaConst = value;
                    return;
                case 34: // D,SPEC,DCADAT - data cache diagnostic data
                case 36: // D,SPEC,OC,AD
                case 37: // D,SPEC,OC,CO
                case 39: // D,SPEC,IC - instruction cache
                case 40: // D,SPEC,MIB
                case 43: // D,SPEC,CC
                case 45: // D,SPEC,FLA
                case 46: // D,SPEC,CLDCA - clear data cache
                case 47: // D,SPEC,CLICA - clear instruction cache
                case 48: // D,SPEC,CTRACE - trace module control
                    // Cache/trace/diagnostic hardware is not modeled - writes are
                    // architectural no-ops [D] (the trap path pokes these on entry).
                    return;
                case 44: // D,SPEC,LA - "WRITE LA-REGISTER". The look-ahead address latch is a
                         // real modeled register (unlike the cache group above): the RETURN
                         // path primes and folds it. Read back via A,SPEC,LA. See Registers.La.
                    regs.La = value;
                    regs.LaValid = true;   // explicit load sticks until the next dispatch
                    return;
                case 128: // D,MIC,MISTS - boot loads 0xFF into the internal status.
                    regs.MicMists = value;
                    return;
                case 129: // D,MIC,VECT
                    regs.MicVect = value;
                    return;
                case 130: // D,RFA1
                    regs.Rfa1 = value & (Registers.SrfCount - 1);
                    return;
                case 131: // D,RFA2
                    regs.Rfa2 = value & (Registers.SrfCount - 1);
                    return;
                case 132: // D,MIC,STS
                    regs.MicSts = value;
                    return;
                case 133: // D,MIC,TE
                    regs.MicTe = value;
                    return;
                case 135: // D,MIC,CNT32 - boot clears the free-running counter.
                    regs.MicCnt32 = value;
                    return;
                case 136: // D,MIC,RESTU - "CLEAR STACK UNDERFLOW" (microcode-5000-def.json).
                          // Written (value 0) by the RETURN path (RET_4 0o4414 / 0o4416) to
                          // clear the stack-underflow macro-trap condition. The microword CPU
                          // does not model an STU status bit yet (only the ALU micro-status and
                          // the main Z/S/C/... flags), so there is nothing to clear - a faithful
                          // no-op. Add the clear here when STU trapping lands. [swapper RETD 2026-07-22]
                    return;
                case 164: // D,IDU,CSIT - "conditional single instruction trap (1 bit)".
                          //
                          // RESOLVED 2026-07-25 from the hardware manual, not inferred: ND-05.020.01
                          // "ND-5000 Hardware Description", chapter 7 (The Instruction and Data
                          // Address Controller), section 7.3.3 Table 15 "Microprogrammed READ/WRITE
                          // Registers in the IDU" lists
                          //     D,IDU,CSIT  - conditional single instruction trap (1 bit)
                          // It is a ONE-BIT, WRITE-ONLY latch in the IDU (note the asymmetry: the
                          // A-operand column of the same table has no A,IDU,CSIT - the microprogram
                          // can arm it but cannot read it back). It arms the trace trap that section
                          // 7.3.4 lists as macrostatus bit 17, SIT = "Single instruction trace".
                          //
                          // So CSIT has NO data-path effect whatsoever - it cannot change a register,
                          // a memory word, or a flag any golden vector observes. Its only effect is on
                          // trace-trap delivery, and this CPU models no macro-trap machinery at all
                          // (same situation as D,MIC,RESTU above, and as COND,IRALT in Conditions.cs).
                          // Discarding the bit is therefore the FAITHFUL behaviour for this machine,
                          // not a placeholder: there is no trap to arm.
                          //
                          // WHY IT MATTERS: this is not decoration. The swapper's message-trace
                          // recorder ends in `w smove b.54,b.64` at octal 1000110467 (= P=0x08009137),
                          // and CSIT sits inside that SMOVE's microcode loop - so the throw was the
                          // single instruction blocking swapper progress. Landing it moves the
                          // swapper 125 -> 148 macro instructions.
                          //
                          // SWEEP IMPACT, MEASURED PER FILE (Sweep_AllGoldenVectors_Report before and
                          // after): ~4200 vectors that previously THREW here now execute, so the
                          // totals move match 11268 -> 12532 and diverge 2002 -> 4941. Every one of
                          // those 2939 new divergences is a PREVIOUSLY-HIDDEN failure downstream of
                          // CSIT, newly visible because the vector now gets past this point - no file
                          // loses matches. The baseline in JsonVectorSweepTests.cs was moved to suit,
                          // with the per-file evidence recorded there.
                          //
                          // WHEN A TRACE-TRAP MODEL LANDS: make this set the real CSIT latch and have
                          // the instruction-completion path check it against macrostatus bit 17 (SIT).
                    return;
                case 140: // D,RF1 - SRF cell addressed by RFA1.
                    regs.Srf[regs.Rfa1 & (Registers.SrfCount - 1)] = value;
                    return;
                case 141: // D,RF2
                    regs.Srf[regs.Rfa2 & (Registers.SrfCount - 1)] = value;
                    return;
                case 142: // D,RF1D - write, then post-decrement RFA1 (the descending trap
                          // record writes in TRAP_TO_SRF walk this way).
                    regs.Srf[regs.Rfa1 & (Registers.SrfCount - 1)] = value;
                    regs.Rfa1 = (regs.Rfa1 - 1) & (Registers.SrfCount - 1);
                    return;
                case 143: // D,RF2D
                    regs.Srf[regs.Rfa2 & (Registers.SrfCount - 1)] = value;
                    regs.Rfa2 = (regs.Rfa2 - 1) & (Registers.SrfCount - 1);
                    return;
                case 193: // D,IAC,NPC
                    regs.Npc = value;
                    return;
                case 194: // D,IAC,P
                    regs.P = value;
                    regs.TrapP1Armed = false;   // a new P ends the post-fault two-deep port (Registers.TrapP1)
                    return;
                case 196: // D,IAC,L
                    regs.L = value;
                    return;
                // ===== THE IAC RECLOCK STROBES - fixed source, NOT a data-bus write =====
                //
                // These carried "treated as a plain X load [D]" and wrote the microword's own
                // `value`. ND-05.022.1 chapter 8 (and manual/mnemonics.md, which agrees line for
                // line) names a SOURCE REGISTER for each instead:
                //
                //      197 D,IAC,SUML     SUM IS TRANSFERRED TO IAC Y REGISTER
                //      205 D,IAC,CLKNPC   LA -> NPC
                //      206 D,IAC,CLKP     NPC -> P
                //      207 D,IAC,CLKSP    P -> SP
                //
                // WHY THE MANUAL IS BELIEVED OVER THE OLD MODEL, from the microcode and not from
                // the manual alone. ConstantAnswerDestinations_HowManyB30WordsUseThem swept all
                // 16384 B30 words: SUML 0 sites, CLKNPC 0, CLKP 1 (0o4465), CLKSP 2 (0o11535,
                // 0o14407). The decisive one is 0o11535:
                //
                //      011535   ALU,XOR A,BM00 B,X1  D,IAC,CLKSP  T,JMP, T,PUSH ... -> DUMMY_2
                //
                // `XOR BM00,X1` is THIS CODEBASE'S OWN documented no-op filler - the word that
                // exists only to time the one-word condition delay (see the tick-gotchas note in
                // the nd5000-microcode skill and CpuND5000UC's condition-delay comments). A word
                // whose ALU result is timing filler cannot be intending to store that result. So
                // the destination must ignore the bus, which is precisely "strobe with a fixed
                // source". Under the old model 0o11535 wrote filler into SP.
                //
                // 0o4465 agrees: `ALU,XOR A,IAC,L B,SC14 D,IAC,CLKP` in the RET family - XOR of L
                // with SC14 is not a program counter, yet it was being written into P.
                //
                // SUML (197) and CLKNPC (205) have ZERO sites in this image, so there is nothing to
                // calibrate them against and nothing that can execute them; they are implemented
                // to the manual line and will throw no differently than before if a later image
                // uses them. SUML's manual text says "IAC Y REGISTER", which this CPU does not
                // model as a distinct register - so it keeps the L write it always had, now marked
                // [OPEN] rather than silently equated.
                case 197: // D,IAC,SUML - "SUM IS TRANSFERRED TO IAC Y REGISTER". The IAC's Y
                          // register is not modelled separately here and there are ZERO sites in
                          // the B30 image, so there is no evidence to resolve Y against L. Left as
                          // the L write. [OPEN: needs an image that actually uses destination 197.]
                    regs.L = value;
                    return;
                case 205: // D,IAC,CLKNPC - "LA -> NPC". Zero sites in the B30 image.
                    regs.Npc = regs.La;
                    return;
                case 206: // D,IAC,CLKP - "NPC -> P". One site, 0o4465 (RET family).
                    regs.P = regs.Npc;
                    return;
                case 207: // D,IAC,CLKSP - "P -> SP". Two sites, 0o11535 (the LREGBL register-block
                          // loader, beside LOADRB_P/LOAD_NEW_P/LOADRB_L/LOADRB_B) and 0o14407
                          // (inside RETT, just past RETT_NPLBR 0o14404).
                    regs.Sp = regs.P;
                    return;
                case 225: // D,DAC,R
                    regs.R = value;
                    return;
                case 226: // D,DAC,B
                    regs.B = value;
                    return;
                case 227: // D,DAC,SUMB - "SUM IS TRANSFERRED TO DAC B REGISTER" (ND-05.022.1 ch.8).
                          // ZERO sites in the B30 image (ConstantAnswerDestinations_HowManyB30Words
                          // UseThem), so nothing can execute this arm and there is nothing to
                          // calibrate the sum path against. Left as the plain B write.
                          //
                          // Worth recording that the zero is a THIRD independent confirmation of
                          // the RETT/B carve in standoff 145: B's only live write port on this
                          // image is destination 228 (D,DAC,REG04). D,DAC,B (226) and D,DAC,SUMB
                          // (227) both exist in the encoding and neither is used by any word.
                    regs.B = value;
                    return;
                case 228: // D,DAC,REG04 == the architectural base register B (write side).
                          // A,DAC,B (read) and D,DAC,REG04 (write) are the SAME physical DAC register:
                          // proven by CNTXTSAVE/CNTXTLOAD symmetry (save 0o14674 A,DAC,B->SC5->ctx+0x08;
                          // load 0o14755 ctx+0x08->D,DAC,REG04) and LOADB(0o213)/RET(0o4366). B is
                          // written ONLY through dest 228 in the whole B30 image (8 words); D,DAC,B(226)
                          // and D,DAC,SUMB(227) are NEVER used. This was mis-routed to a dead DacReg04
                          // latch that nothing read, so CNTXTLOAD's B load never reached Regs.B and the
                          // swapper saw B=0 (out-of-bounds on its first B-relative operand after ENTS).
                          // [B-maintenance fix 2026-07-23; verified vs raw MICRO-5800-B30.DATA]
                    regs.B = value;
                    regs.DacReg04 = value; // keep the mirror latch for any trace/inspection use
                    return;
                case 229: // D,DAC,REG05 - B loaded from the DAC's ADDRESS result. The ALU value that
                          // arrives here is A,BM00 on all 12 B30 writers (DacReg05SweepTests); the
                          // real commit is in CpuND5000UC's address phase, where this word's ADACT
                          // result exists (B := ea) - see the D,DAC,REG05 note there. [B31 cause 3,
                          // 2026-09-27; was a dead latch "[D]" that nothing read]
                    regs.DacReg05 = value;
                    return;
                case 232: // D,DAC,DPA
                    regs.Dpa = value;
                    return;
                case 252: // D,DAC,LDRES - the DAC "load result" commit path to the R (record base)
                          // register. EVIDENCE: the macro instruction LOADR ("load R", microcode
                          // 000211: "A,ALU,REG37 ... D,DAC,LDRES ST,SAVA G,OOPS READ") writes its
                          // operand here, as do LOADCT_R / LOADRB_R / SC6_DAC_R (the context-load R
                          // restore) and RLADDR (000767, addr(operand) -> R). Nothing ever reads the
                          // latch back (no A,DAC,LDRES in the microcode, no DacLdres reader in C#),
                          // so it is a pure write-to-R commit, not a scratch register. Modelled as R
                          // (still mirrored into DacLdres for tracing). [load-address R-routing 2026-07-23]
                    regs.DacLdres = value;
                    regs.R = value;
                    return;
            }

            if (sel >= 144 && sel < 160)
            {
                // D,SRF0..D,SRF17 (octal) - direct cells 0-15.
                regs.Srf[sel - 144] = value;
                return;
            }

            if (sel >= 80 && sel < 128)
            {
                // MMS destination latches: 80-95 D,DMM,*, 96-111 D,IMM,*, 112-127 D,MM,*
                // (both banks). Identity MMS until G4; NEWCNTXT loads PS/DOM through here.
                int reg = sel & 0xF;
                if (sel < 96)
                {
                    regs.Dmm[reg] = value;
                }
                else if (sel < 112)
                {
                    regs.Imm[reg] = value;
                }
                else
                {
                    regs.Dmm[reg] = value;
                    regs.Imm[reg] = value;
                }
                // CTRP = "trap clear and unlock" (D,DMM,CTRPOCK 91 / D,IMM,CTRP 107 / D,MM,CTRP 123,
                // register 11 = STS): the trap record has been taken, drop the AFLAG fault
                // indication so the next TRAP_SAM does not re-triage a stale MMS fault.
                if (reg == 11)
                {
                    if (sel < 96 || sel >= 112) regs.Access.DataMmsTrapPending = 0;
                    if (sel >= 96) regs.Access.InstructionMmsTrapPending = 0;
                }
                // A write to an MMS ROOT latch (MM,PSTP = 0, MM,PS = 5, MM,DOM = 7) on the
                // instruction bank changes what every later translation must walk through.
                // The CPU re-derives its bases from the latches at the next fetch / data access
                // (see Registers.MmsRootsDirty). D,DMM,* alone never carries a root here: the
                // microcode loads PS/DOM through D,MM,* (both banks) - NEW_PS_1 @015043,
                // NEW_CED @015054, 017733/017734 - and PSTP through D,MM,PSTP @014573/017731.
                if (sel >= 96 && (reg == 0 || reg == 5 || reg == 7))
                {
                    regs.MmsRootsDirty = true;
                }
                return;
            }

            switch (sel)
            {
                case 160: // D,IDU,TE
                    regs.IduTe = value;
                    return;
                case 161: // D,IDU,HL
                    regs.IduHl = value;
                    return;
                case 162: // D,IDU,LL
                    regs.IduLl = value;
                    return;
                case 163: // D,IDU,LIMC
                    regs.IduLimc = value;
                    return;
                case 165: // D,IDU,STS
                    regs.IduSts = value;
                    return;
            }

            throw NotImplemented("DEST", sel);
        }

        /// <summary>
        /// Builds the "not implemented" exception for an unhandled operand select.
        /// </summary>
        /// <param name="field">
        /// Which select field is unhandled - <c>A_OP</c>, <c>B_OP</c> or <c>DEST</c>.
        /// </param>
        /// <param name="value">
        /// The raw select value taken out of the microword.
        /// </param>
        /// <returns>
        /// The exception to throw, naming BOTH the mnemonic and the raw select.
        /// </returns>
        /// <remarks>
        /// THE RAW SELECT IS IN THE MESSAGE ON PURPOSE, and adding it immediately changed the
        /// reading of a live failure. MEASURED 2026-08-31: an <c>F REM</c> (0xFE58) died with
        /// "Operand select D,ALU,REG37 not implemented yet". That text alone suggests the
        /// REG37 destination is missing outright, which cannot be true - 253 microwords use
        /// <c>D,ALU,REG37</c>, and LOADT, LOADD, STORE and STORED among them work today.
        ///
        /// With the number, the message reads <c>[DEST=31 (0o37)]</c>, and 31 IS the ordinary
        /// macro REG37 port. So this is NOT an unimplemented select: select 31 is normally
        /// INTERCEPTED UPSTREAM in <c>CpuND5000UC</c> (the dest-bank routing that knows about
        /// AAP/float delivery), and for F REM it is not intercepted, so it falls through to
        /// this router - which has no case 31 because it is never supposed to see one.
        ///
        /// **The defect is a MISSING INTERCEPT UPSTREAM, not a missing case here** - and
        /// adding a case 31 to this switch would be the wrong fix, silently writing the
        /// wrong bank instead of dying. Without the raw number both readings look identical.
        /// A die message has to identify the thing that died; the number is what does that.
        /// </remarks>
        private static InvalidOperationException NotImplemented(string field, int value)
        {
            string mnemonic = MicroMnemonics.TryLookup(field, value, out string m)
                ? m
                : "(no mnemonic)";
            return new InvalidOperationException(
                $"Operand select {mnemonic} not implemented yet "
                + $"[{field}={value} (0o{System.Convert.ToString(value, 8)})]");
        }
    }
}
