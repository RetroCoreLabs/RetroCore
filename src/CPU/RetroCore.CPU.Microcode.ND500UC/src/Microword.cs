//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// One fully decoded classic ND-500 144-bit microword: every partition field
    /// extracted and right-aligned, plus the argument-area overlays.
    /// </summary>
    /// <remarks>
    /// Decoded once per control-store write and cached in <see cref="MicrowordCache"/>,
    /// so the execution loop never touches raw bits (the ND5000 decode-on-load
    /// pattern). Bit positions come from <see cref="MicroFields"/> (the round-trip-
    /// proven ND500Fields partition); numeric field codes from Appendix A of
    /// ND-30.013.02 (ND500-MNEMONIC-VALUES.md). Public readonly fields (not
    /// properties) per the CPU hot-path rules.
    /// </remarks>
    public readonly struct Microword
    {
        /// <summary>
        /// Raw bits 143-80, kept for tracing and round trips.
        /// </summary>
        public readonly ulong RawHi;

        /// <summary>
        /// Raw bits 79-16.
        /// </summary>
        public readonly ulong RawMid;

        /// <summary>
        /// Raw bits 15-0 (control-store part CS0).
        /// </summary>
        public readonly ushort RawArg;

        /// <summary>
        /// PARITY (bit 143): odd parity over the whole word.
        /// </summary>
        public readonly byte Parity;

        /// <summary>
        /// SPAREBIT (bit 142).
        /// </summary>
        public readonly byte SpareBit;

        /// <summary>
        /// ALU_TRUE (bits 141-137): ALU function code (ADIR=37B AND=36B FZRO=34B
        /// A+B=11B A-B-1=6B ... per the Appendix A ALU,* rows).
        /// </summary>
        public readonly byte AluTrue;

        /// <summary>
        /// CARRY (bits 136-135): carry select (CRY,ZRO=0 CRY,ONE=1 CRY,STAT=2
        /// CRY,MISTAT=3).
        /// </summary>
        public readonly byte Carry;

        /// <summary>
        /// ASEL (bits 134-125): A operand select. AM#n=n, AL#n=40B+n, DATA=200B,
        /// BM#n=400B+n, X#n=1400B+n, L/P/B/R/SP=1600B+, XD registers 6xxB-7xxB
        /// (SARG=720B LARG=721B S1=700B S2=701B TE=702B IODIN=740B ...).
        /// </summary>
        public readonly ushort ASelect;

        /// <summary>
        /// BSEL (bits 124-116): B operand select. BM#n=200B+n, AM#n=400B+n,
        /// AL#n=440B+n.
        /// </summary>
        public readonly ushort BSelect;

        /// <summary>
        /// DSEL (bits 115-106): destination select. X#n=200B+n, AM#n=600B+n,
        /// AL#n=1000B+n, AD#n=1200B+n (double: both halves), MMS/cache external
        /// group 1400B-1477B, special group 1500B+ (S1=1500B S2=1501B TE=1502B
        /// TRAPONOFF=1503B XST1=1512B IODOUT=1540B TAG=1543B UNLOCK=1555B LC=1560B).
        /// </summary>
        public readonly ushort DSelect;

        /// <summary>
        /// ORA (bit 105): OR logic enable, A operand (prefetch-driven).
        /// </summary>
        public readonly byte OrA;

        /// <summary>
        /// ORB (bit 104): OR logic enable, B operand.
        /// </summary>
        public readonly byte OrB;

        /// <summary>
        /// ORD (bit 103): OR logic enable, destination.
        /// </summary>
        public readonly byte OrD;

        /// <summary>
        /// ORMEM (bit 102): OR logic enable, memory.
        /// </summary>
        public readonly byte OrMem;

        /// <summary>
        /// ORT (bit 101): OR logic enable, data type.
        /// </summary>
        public readonly byte OrT;

        /// <summary>
        /// TYP (bits 100-99): data type (W=0 F=1 HW=2 BY=3).
        /// </summary>
        public readonly byte Typ;

        /// <summary>
        /// MEMRQ (bit 98): memory request.
        /// </summary>
        public readonly byte MemRq;

        /// <summary>
        /// ALTMOD (bit 97): alternative page table mode.
        /// </summary>
        public readonly byte AltMod;

        /// <summary>
        /// MEMMV (bit 96): memory move.
        /// </summary>
        public readonly byte MemMv;

        /// <summary>
        /// MEMWR (bit 95): memory write.
        /// </summary>
        public readonly byte MemWr;

        /// <summary>
        /// MEMNBY (bits 94-93): memory number of bytes.
        /// </summary>
        public readonly byte MemNby;

        /// <summary>
        /// CSAVE (bit 92): save the tested condition into the saved-condition slots.
        /// </summary>
        public readonly byte CSave;

        /// <summary>
        /// CSEQ (bit 91): conditional sequence enable (C,SEQ).
        /// </summary>
        public readonly byte CSeq;

        /// <summary>
        /// CALU (bit 90): conditional ALU enable (C,ALU).
        /// </summary>
        public readonly byte CAlu;

        /// <summary>
        /// CMEM (bit 89): conditional memory enable (C,MEM).
        /// </summary>
        public readonly byte CMem;

        /// <summary>
        /// COND (bits 88-84): test condition select (MZRO=14B MCRY=15B MSGN=16B
        /// TRAP=21B LCZ=37B ... per the Appendix A COND,* rows).
        /// </summary>
        public readonly byte Cond;

        /// <summary>
        /// SEQ_TRUE (bits 83-76): sequence instruction, true path (full 8-bit
        /// composite: NEXT=357B JMP=307B JMPNS/JSR=301B JMPMAP=207B POPRET=365B
        /// REP=377B ...).
        /// </summary>
        public readonly byte SeqTrue;

        /// <summary>
        /// SET (bit 75): latch COND as the selected test condition.
        /// </summary>
        public readonly byte Set;

        /// <summary>
        /// CSEQD (bit 74): delayed conditional sequence (the C,SEQD composite also
        /// sets CSEQ; selection may then come from THIS word's SET).
        /// </summary>
        public readonly byte CSeqD;

        /// <summary>
        /// SEQ_FALSE (bits 73-66): sequence instruction, false path (same encodings
        /// as SEQ_TRUE; taken when C,SEQ tests false).
        /// </summary>
        public readonly byte SeqFalse;

        /// <summary>
        /// STCTL (bits 65-64): K-flag control (K,ONE=1 K,ZRO=2 K,1IFZ=3).
        /// </summary>
        public readonly byte StCtl;

        /// <summary>
        /// PRF (bits 63-60): prefetch processor command (EOP=1 PCONT=7 CLEAR=11B ...).
        /// </summary>
        public readonly byte Prf;

        /// <summary>
        /// TIM (bits 59-58): cycle timing (SLOW1=2 SLOW2=3). Decoded, never read.
        /// </summary>
        /// <remarks>
        /// <para>Plan item 3D.5, checked 2026-09-28: this field is extracted from every microword and
        /// consulted by nothing. <b>Every microword costs exactly one tick here, whatever its TIM
        /// says</b> - so the engine has no cycle model at all, and SLOW1/SLOW2 are the hardware's own
        /// statement that some words take longer.</para>
        /// <para>That is worth more than a tidiness note, because <b>timing differences between this
        /// engine and the hardware are not hypothetical</b>. The AM#37 frame-push workaround (plan
        /// item 1.1) exists because the microcode's own "call transfer over" writes land AFTER the
        /// callee's first fetch here, opening a window the real machine apparently does not have; the
        /// SP latch (1.2) has a similar flavour. A word-accurate cycle model built on this field is
        /// the honest way to find out whether those windows are artefacts of one-tick-per-word.</para>
        /// <para>Kept decoded rather than removed: the field is real, the extraction is correct, and
        /// throwing it away would make that investigation start from the microword format again.</para>
        /// </remarks>
        public readonly byte Tim;

        /// <summary>
        /// WAIT (bits 57-55): wait-for select (XD=1 IO=2 EXT=3 PMEM=4 IOEPM=5 MEM=6
        /// IOEM=7).
        /// </summary>
        public readonly byte Wait;

        /// <summary>
        /// STSAVA (bit 54): save ALU status to main status.
        /// </summary>
        public readonly byte StSava;

        /// <summary>
        /// LCDECR (bit 53): loop counter decrement.
        /// </summary>
        public readonly byte LcDecr;

        /// <summary>
        /// IADJ (bit 52): index counter adjust.
        /// </summary>
        public readonly byte IAdj;

        /// <summary>
        /// AACTL (bits 51-49): address arithmetic control (AA+AB=6 PASSAA=4 PASSAB=7).
        /// </summary>
        public readonly byte AaCtl;

        /// <summary>
        /// AB (bits 48-45): address arithmetic B operand select.
        /// </summary>
        public readonly byte AbSel;

        /// <summary>
        /// AA (bits 44-43): address arithmetic A operand select.
        /// </summary>
        public readonly byte AaSel;

        /// <summary>
        /// EXACT (bit 42): external unit activate.
        /// </summary>
        public readonly byte ExAct;

        /// <summary>
        /// EXUNIT (bits 41-40): external unit select (overlay: CARRY_FALSE for C,ALU).
        /// </summary>
        public readonly byte ExUnit;

        /// <summary>
        /// MVBUS (bits 39-38): move bus control.
        /// </summary>
        public readonly byte MvBus;

        /// <summary>
        /// XRES (bit 37): external result enable onto the result bus.
        /// </summary>
        public readonly byte XRes;

        /// <summary>
        /// EXFUNC (bits 36-32): external unit function (overlay: ALU_FALSE for C,ALU).
        /// </summary>
        public readonly byte ExFunc;

        /// <summary>
        /// LARG overlay (bits 31-0): 32-bit long argument (A,XD,LARG source).
        /// </summary>
        public readonly uint Larg;

        /// <summary>
        /// CSA_ADDRESS overlay (bits 29-16): absolute microprogram jump target.
        /// </summary>
        public readonly ushort CsaAddress;

        /// <summary>
        /// SHORT_ARGUMENT overlay (bits 15-0): 16-bit short argument (A,XD,SARG source).
        /// </summary>
        public readonly ushort Sarg;

        /// <summary>
        /// EA1INH overlay (bit 30): EA1 clock inhibit.
        /// </summary>
        public readonly byte Ea1Inh;

        /// <summary>
        /// EA2INH overlay (bit 31): EA2 clock inhibit.
        /// </summary>
        public readonly byte Ea2Inh;

        /// <summary>
        /// Decodes a raw 144-bit microword.
        /// </summary>
        /// <param name="hi">
        /// Raw bits 143-80.
        /// </param>
        /// <param name="mid">
        /// Raw bits 79-16.
        /// </param>
        /// <param name="arg">
        /// Raw bits 15-0.
        /// </param>
        public Microword(ulong hi, ulong mid, ushort arg)
        {
            RawHi = hi;
            RawMid = mid;
            RawArg = arg;

            Parity = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Parity);
            SpareBit = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.SpareBit);
            AluTrue = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.AluTrue);
            Carry = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Carry);
            ASelect = (ushort)Bits144.Extract(hi, mid, arg, in MicroFields.ASel);
            BSelect = (ushort)Bits144.Extract(hi, mid, arg, in MicroFields.BSel);
            DSelect = (ushort)Bits144.Extract(hi, mid, arg, in MicroFields.DSel);
            OrA = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.OrA);
            OrB = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.OrB);
            OrD = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.OrD);
            OrMem = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.OrMem);
            OrT = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.OrT);
            Typ = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Typ);
            MemRq = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.MemRq);
            AltMod = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.AltMod);
            MemMv = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.MemMv);
            MemWr = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.MemWr);
            MemNby = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.MemNby);
            CSave = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.CSave);
            CSeq = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.CSeq);
            CAlu = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.CAlu);
            CMem = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.CMem);
            Cond = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Cond);
            SeqTrue = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.SeqTrue);
            Set = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Set);
            CSeqD = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.CSeqD);
            SeqFalse = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.SeqFalse);
            StCtl = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.StCtl);
            Prf = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Prf);
            Tim = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Tim);
            Wait = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Wait);
            StSava = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.StSava);
            LcDecr = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.LcDecr);
            IAdj = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.IAdj);
            AaCtl = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.AaCtl);
            AbSel = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Ab);
            AaSel = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Aa);
            ExAct = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.ExAct);
            ExUnit = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.ExUnit);
            MvBus = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.MvBus);
            XRes = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.XRes);
            ExFunc = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.ExFunc);
            Larg = (uint)Bits144.Extract(hi, mid, arg, in MicroFields.Larg);
            CsaAddress = (ushort)Bits144.Extract(hi, mid, arg, in MicroFields.CsaAddress);
            Sarg = (ushort)Bits144.Extract(hi, mid, arg, in MicroFields.ShortArgument);
            Ea1Inh = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Ea1Inh);
            Ea2Inh = (byte)Bits144.Extract(hi, mid, arg, in MicroFields.Ea2Inh);
        }
    }
}
