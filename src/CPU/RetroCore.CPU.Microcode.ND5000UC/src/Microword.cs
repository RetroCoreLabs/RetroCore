//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// One fully decoded ND-5000 128-bit microword: every field extracted and right-aligned.
    /// </summary>
    /// <remarks>
    /// Decoded once per control-store write and cached in <see cref="MicrowordCache"/>, so the
    /// execution loop never touches raw bits. Field semantics: MICROCODE-FIELDS.md /
    /// ND-05.022.1; bit positions come from the generated <see cref="MicroFields"/> tables
    /// (single source of truth with the ND110Compile assembler).
    /// Public readonly fields (not properties) per the CPU hot-path rules.
    /// </remarks>
    public readonly struct Microword
    {
        /// <summary>
        /// Raw bits 127-64, kept for tracing and control-store dump round trips.
        /// </summary>
        public readonly ulong RawHi;

        /// <summary>
        /// Raw bits 63-0.
        /// </summary>
        public readonly ulong RawLo;

        /// <summary>
        /// ALU_TRUE operation (bits 127-124): ALU function on the true path.
        /// </summary>
        public readonly byte AluTrueOp;

        /// <summary>
        /// ALU_TRUE carry select (bits 123-122): 0, CRY,ONE, CRY,C, CRY,MC.
        /// </summary>
        public readonly byte AluTrueCarry;

        /// <summary>
        /// ALU_FALSE operation (bits 121-118): ALU function on the false path.
        /// </summary>
        public readonly byte AluFalseOp;

        /// <summary>
        /// ALU_FALSE carry select (bits 117-116).
        /// </summary>
        public readonly byte AluFalseCarry;

        /// <summary>
        /// EXUC (bit 115): execute unconditionally (the pipeline-break "sneak" cycle).
        /// </summary>
        public readonly byte Exuc;

        /// <summary>
        /// COND_ALU (bit 114): enable the conditional (dual-path) ALU operation.
        /// </summary>
        public readonly byte CondAlu;

        /// <summary>
        /// Q_REG (bits 113-111): Q register shift/rotate/load operation.
        /// </summary>
        public readonly byte QReg;

        /// <summary>
        /// AAP_CTRL (bits 110-103): Additional Arithmetic Processor control
        /// (3-bit type + 5-bit operation).
        /// </summary>
        public readonly byte AapCtrl;

        /// <summary>
        /// TIMING (bits 102-101): cycle time select (NORM/SLOW1/SLOW2/SLOW3).
        /// </summary>
        public readonly byte Timing;

        /// <summary>
        /// DATATYPE (bits 100-98): operand data type (W/F/HW/BY/BI/DF/DD/DR).
        /// </summary>
        public readonly byte DataType;

        /// <summary>
        /// OR_ENABLE (bit 97): gates the <see cref="Orcon"/> field.
        /// </summary>
        public readonly byte OrEnable;

        /// <summary>
        /// A_OP (bits 96-89): A operand select (3-bit group + 5-bit register).
        /// </summary>
        public readonly byte AOp;

        /// <summary>
        /// B_OP (bits 88-84): B operand select (WRF + LC/Q/BCD/IXC/ORB).
        /// </summary>
        public readonly byte BOp;

        /// <summary>
        /// DEST (bits 83-76): destination select (3-bit group + 5-bit register;
        /// 24 = D,NOOP default).
        /// </summary>
        public readonly byte Dest;

        /// <summary>
        /// STATUS (bits 75-72): status/K-flag operation.
        /// </summary>
        public readonly byte Status;

        /// <summary>
        /// IXC_INCR (bit 71): index counter increment (IXADJ).
        /// </summary>
        public readonly byte IxcIncr;

        /// <summary>
        /// LC_DECR (bit 70): loop counter decrement (LCDECR).
        /// </summary>
        public readonly byte LcDecr;

        /// <summary>
        /// COND_SEQ (bit 69): enable conditional sequencing (true/false path select).
        /// </summary>
        public readonly byte CondSeq;

        /// <summary>
        /// SEQ_TRUE jump type (bits 68-67): JMP/JMPREL/RETURN/NEXT on the true path.
        /// </summary>
        public readonly byte SeqTrueType;

        /// <summary>
        /// SEQ_TRUE stack operation (bits 66-65): HOLD/POP/LOAD/PUSH on the true path.
        /// </summary>
        public readonly byte SeqTrueStack;

        /// <summary>
        /// SEQ_FALSE jump type (bits 64-63): jump type on the false path.
        /// </summary>
        public readonly byte SeqFalseType;

        /// <summary>
        /// SEQ_FALSE stack operation (bits 62-61).
        /// </summary>
        public readonly byte SeqFalseStack;

        /// <summary>
        /// INVSEQ (bit 60): invert the test condition (keeps JMP on the common path).
        /// </summary>
        public readonly byte InvSeq;

        /// <summary>
        /// CSAVE (bit 59): save the test condition to the stack.
        /// </summary>
        public readonly byte CSave;

        /// <summary>
        /// TESTOBJ (bits 58-53): test condition select (COND,*).
        /// </summary>
        public readonly byte TestObj;

        /// <summary>
        /// ABR (bits 52-51): alternative branch address calculation.
        /// </summary>
        public readonly byte Abr;

        /// <summary>
        /// TBC (bits 50-48): target branch cache control (7 = TBC,NOOP default).
        /// </summary>
        public readonly byte Tbc;

        /// <summary>
        /// GET (bits 47-44): instruction/operand fetch control (G,OOPS / G,OPS / G,DIRn ...).
        /// </summary>
        public readonly byte Get;

        /// <summary>
        /// STOP (bit 43): stop the microprogram.
        /// </summary>
        public readonly byte Stop;

        /// <summary>
        /// AAPSYNC (bit 42): wait for AAP ready.
        /// </summary>
        public readonly byte AapSync;

        /// <summary>
        /// The recombined 4-bit memory operation code: <c>(MEM_BIT3 &lt;&lt; 3) | MEM_BITS20</c>
        /// (split across microword bit 41 and bits 34-32).
        /// </summary>
        public readonly byte MemOp;

        /// <summary>
        /// AD_ARTI (bit 40): address arithmetic control (OCA versus MICRO controlled).
        /// </summary>
        public readonly byte AdArti;

        /// <summary>
        /// EA_SAVE (bits 39-38): effective address save (EA1/EA2/EA3SAVE).
        /// </summary>
        public readonly byte EaSave;

        /// <summary>
        /// MEMOT (bit 37): memory request if data operand (C,MEMOT).
        /// </summary>
        public readonly byte Memot;

        /// <summary>
        /// Reserved bit 36 (kept so raw round trips stay lossless).
        /// </summary>
        public readonly byte Reserved36;

        /// <summary>
        /// ADACT (bit 35): address arithmetic activate. The EA computed on this word is
        /// consumed by the memory operation of the NEXT word (the one-word pipeline latch).
        /// </summary>
        public readonly byte Adact;

        /// <summary>
        /// ABS_ADDR (bits 31-16): sequencer jump target address.
        /// </summary>
        public readonly ushort AbsAddr;

        /// <summary>
        /// AA (bits 15-13): address arithmetic A operand select (0/MARG/DISP/DATA/EA0-EA3).
        /// </summary>
        public readonly byte Aa;

        /// <summary>
        /// AB (bits 12-9): address arithmetic B operand select.
        /// </summary>
        public readonly byte Ab;

        /// <summary>
        /// SCAL (bits 8-6): index scaling (IX*1..IX*16, IX/8).
        /// </summary>
        public readonly byte Scal;

        /// <summary>
        /// ORCON (bits 5-0): OR control; only meaningful when <see cref="OrEnable"/> is set.
        /// </summary>
        public readonly byte Orcon;

        /// <summary>
        /// LARG overlay (bits 31-0): 32-bit long argument / constant.
        /// </summary>
        public readonly uint Larg;

        /// <summary>
        /// SARG overlay (bits 15-0): 16-bit short argument.
        /// </summary>
        public readonly ushort Sarg;

        /// <summary>
        /// MARG overlay (bits 7-0): 8-bit mini argument (sign-extended by address arithmetic;
        /// on AB=MARG words the AB/SCAL/ORCON bits ARE the MARG bits - fields overlap).
        /// </summary>
        public readonly byte Marg;

        /// <summary>
        /// Decodes a raw 128-bit microword.
        /// </summary>
        /// <param name="hi">
        /// Bits 127-64 of the word.
        /// </param>
        /// <param name="lo">
        /// Bits 63-0 of the word.
        /// </param>
        public Microword(ulong hi, ulong lo)
        {
            RawHi = hi;
            RawLo = lo;

            AluTrueOp = (byte)Bits128.Extract(hi, lo, in MicroFields.AluTrueAlu);
            AluTrueCarry = (byte)Bits128.Extract(hi, lo, in MicroFields.AluTrueCarry);
            AluFalseOp = (byte)Bits128.Extract(hi, lo, in MicroFields.AluFalseAlu);
            AluFalseCarry = (byte)Bits128.Extract(hi, lo, in MicroFields.AluFalseCarry);
            Exuc = (byte)Bits128.Extract(hi, lo, in MicroFields.Exuc);
            CondAlu = (byte)Bits128.Extract(hi, lo, in MicroFields.CondAlu);
            QReg = (byte)Bits128.Extract(hi, lo, in MicroFields.QReg);
            AapCtrl = (byte)Bits128.Extract(hi, lo, in MicroFields.AapCtrl);
            Timing = (byte)Bits128.Extract(hi, lo, in MicroFields.Timing);
            DataType = (byte)Bits128.Extract(hi, lo, in MicroFields.Datatype);
            OrEnable = (byte)Bits128.Extract(hi, lo, in MicroFields.OrEnable);
            AOp = (byte)Bits128.Extract(hi, lo, in MicroFields.AOp);
            BOp = (byte)Bits128.Extract(hi, lo, in MicroFields.BOp);
            Dest = (byte)Bits128.Extract(hi, lo, in MicroFields.Dest);
            Status = (byte)Bits128.Extract(hi, lo, in MicroFields.Status);
            IxcIncr = (byte)Bits128.Extract(hi, lo, in MicroFields.IxcIncr);
            LcDecr = (byte)Bits128.Extract(hi, lo, in MicroFields.LcDecr);
            CondSeq = (byte)Bits128.Extract(hi, lo, in MicroFields.CondSeq);
            SeqTrueType = (byte)Bits128.Extract(hi, lo, in MicroFields.SeqTrueType);
            SeqTrueStack = (byte)Bits128.Extract(hi, lo, in MicroFields.SeqTrueStack);
            SeqFalseType = (byte)Bits128.Extract(hi, lo, in MicroFields.SeqFalseType);
            SeqFalseStack = (byte)Bits128.Extract(hi, lo, in MicroFields.SeqFalseStack);
            InvSeq = (byte)Bits128.Extract(hi, lo, in MicroFields.Invseq);
            CSave = (byte)Bits128.Extract(hi, lo, in MicroFields.Csave);
            TestObj = (byte)Bits128.Extract(hi, lo, in MicroFields.Testobj);
            Abr = (byte)Bits128.Extract(hi, lo, in MicroFields.Abr);
            Tbc = (byte)Bits128.Extract(hi, lo, in MicroFields.Tbc);
            Get = (byte)Bits128.Extract(hi, lo, in MicroFields.Get);
            Stop = (byte)Bits128.Extract(hi, lo, in MicroFields.Stop);
            AapSync = (byte)Bits128.Extract(hi, lo, in MicroFields.Aapsync);
            MemOp = (byte)((Bits128.Extract(hi, lo, in MicroFields.MemBit3) << 3)
                | Bits128.Extract(hi, lo, in MicroFields.MemBits20));
            AdArti = (byte)Bits128.Extract(hi, lo, in MicroFields.AdArti);
            EaSave = (byte)Bits128.Extract(hi, lo, in MicroFields.EaSave);
            Memot = (byte)Bits128.Extract(hi, lo, in MicroFields.Memot);
            Reserved36 = (byte)Bits128.Extract(hi, lo, in MicroFields.Reserved36);
            Adact = (byte)Bits128.Extract(hi, lo, in MicroFields.Adact);
            AbsAddr = (ushort)Bits128.Extract(hi, lo, in MicroFields.AbsAddr);
            Aa = (byte)Bits128.Extract(hi, lo, in MicroFields.Aa);
            Ab = (byte)Bits128.Extract(hi, lo, in MicroFields.Ab);
            Scal = (byte)Bits128.Extract(hi, lo, in MicroFields.Scal);
            Orcon = (byte)Bits128.Extract(hi, lo, in MicroFields.Orcon);
            Larg = (uint)Bits128.Extract(hi, lo, in MicroFields.Larg);
            Sarg = (ushort)Bits128.Extract(hi, lo, in MicroFields.Sarg);
            Marg = (byte)Bits128.Extract(hi, lo, in MicroFields.Marg);
        }
    }
}
