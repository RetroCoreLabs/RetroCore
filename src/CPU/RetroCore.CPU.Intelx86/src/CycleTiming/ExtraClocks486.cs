//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// The clocks an instruction takes on the 486 on top of the count in Intel's table, because of how it
    /// is coded and of the instruction before it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sources: EPD, Intel's "Embedded Intel486 Processor Family Developer's Manual" (273021-001, 1997),
    /// section 12.3.1 "Instruction Clock Count Assumptions", pages 12-15 and 12-16, the same list as in the
    /// i486 data sheet of October 1992, page 148; and PRM, the "i486 Processor Programmer's Reference Manual"
    /// (1990), Appendix G "Code Optimization", pages G-5 to G-9.
    /// </para>
    /// <para>
    /// EPD says of the index register and of the displacement with an immediate that a clock "may" be added;
    /// it is always added here. Not in Intel's text, and read from it: that writing AL or AX counts as writing
    /// the base register EAX, that each further prefix needs one more clock of the instruction before to
    /// overlap with, and that a reset, an interrupt or a fault leaves nothing to wait for. Not charged: the clock for a
    /// 16-bit register used as a 32-bit one right after it was written (PRM G.9).
    /// </para>
    /// </remarks>
    internal static class ExtraClocks486
    {
        /// <summary>
        /// Clocks of an operand that is split between two 4-byte words: "Add three core clocks to each
        /// misaligned access" (EPD assumption 2).
        /// </summary>
        internal const int MisalignedAccess = 3;

        /// <summary>
        /// Adds the clocks of the address and the prefixes to <see cref="CpuState8086.Cycles"/>, which holds
        /// all other clocks of the instruction, and keeps what the next instruction's clocks depend on.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="uses">The table of <see cref="BuildUses"/>.</param>
        /// <param name="opcode">First opcode byte.</param>
        /// <param name="prefixes">Number of prefix bytes before it.</param>
        internal static void Add(ref CpuState8086 s, OperandUse[] uses, byte opcode, int prefixes)
        {
            if (s.FaultRaisedThisInstruction)
            {
                StartAfresh(ref s);
                return;
            }

            int index = opcode;
            if (opcode == 0x0F)
            {
                // "all prefix opcodes, including 0Fh, segment override, operand size/addressing, bus-lock,
                // repeat, etc. require an additional clock to decode" (PRM G.9)
                index = 256 + s.CurrentOpcode;
                prefixes++;
            }
            OperandUse use = uses[(index << 3) | s.ModRmReg];

            // "This clock can be overlapped with the execution of the previous instruction if it takes more
            // than one clock to execute" (PRM G.9)
            int decode = prefixes > s.SpareClocks ? prefixes - s.SpareClocks : 0;
            // "Having a prefix opcode and using the result register of the previous instruction as a base will
            // only cost a one clock penalty" (PRM G.10)
            if (decode == 0 && s.WrittenRegisters != 0 && (BaseRegisters(ref s, use) & s.WrittenRegisters) != 0)
            {
                decode = 1;
            }
            s.Cycles += decode;

            // "Having an index register and an immediate field with a memory offset field will only cost a
            // one clock penalty" (PRM G.10)
            if (s.MemoryOperand
                && ((s.AddressForm & AddressForm.Index) != 0
                    || ((s.AddressForm & AddressForm.Displacement) != 0 && (use & OperandUse.Immediate) != 0)))
            {
                s.Cycles++;
            }

            s.WrittenRegisters = (byte)Written(ref s, use);
            s.SpareClocks = (byte)Math.Min(s.Cycles - 1, byte.MaxValue);
        }

        /// <summary>
        /// After a reset, an interrupt or a fault: no register was just written, and the decoder had time for the
        /// prefixes of the handler's first instruction.
        /// </summary>
        /// <param name="s">CPU state.</param>
        internal static void StartAfresh(ref CpuState8086 s)
        {
            s.WrittenRegisters = 0;
            s.SpareClocks = byte.MaxValue;
        }

        /// <summary>
        /// Adds the clocks of a multiplication above the lowest count in Intel's table, which are those of
        /// a multiplier of up to three bits.
        /// </summary>
        /// <remarks>
        /// "Clocks = 10 + max(log2(|m|),n)" (EPD Table 12-18 note 3, the counts being 13/18, 13/26 and
        /// 13/42), the logarithm rounded up: "max(ceiling(log2 |m|), 3)" (PRM, IMUL).
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <param name="multiplier">|m|, the multiplier without its sign.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void AddMultiplier(ref CpuState8086 s, uint multiplier)
        {
            if (s.Level >= (byte)CpuLevel.Intel80486 && multiplier > 8)
            {
                s.Cycles += 32 - System.Numerics.BitOperations.LeadingZeroCount(multiplier - 1) - 3;
            }
        }

        /// <summary>
        /// The operand use of every opcode, indexed by opcode (256 is added to the second byte of a two-byte
        /// opcode) times 8 plus the reg field of the ModR/M byte.
        /// </summary>
        /// <remarks>
        /// From the opcode map and the instruction pages of the i486 PRM. ECX, which a repeat prefix counts
        /// down, is not listed as written.
        /// </remarks>
        /// <returns>The table.</returns>
        internal static OperandUse[] BuildUses()
        {
            OperandUse[] t = new OperandUse[512 * 8];
            const OperandUse Rm = OperandUse.WritesRm;
            const OperandUse Reg = OperandUse.WritesReg;
            const OperandUse Low3 = OperandUse.WritesLow3;
            const OperandUse Bytes = OperandUse.Bytes;
            const OperandUse Imm = OperandUse.Immediate;
            const OperandUse Stack = OperandUse.Stack;

            // ADD, OR, ADC, SBB, AND, SUB, XOR; CMP (38-3D) writes nothing
            for (int op = 0x00; op < 0x38; op += 8)
            {
                Set(t, op, op, Rm | Bytes);
                Set(t, op + 1, op + 1, Rm);
                Set(t, op + 2, op + 2, Reg | Bytes);
                Set(t, op + 3, op + 3, Reg);
                Set(t, op + 4, op + 5, OperandUse.Eax | Imm);
            }
            Set(t, 0x3C, 0x3D, Imm);
            Set(t, 0x06, 0x07, Stack);
            Set(t, 0x0E, 0x0E, Stack);
            Set(t, 0x16, 0x17, Stack);
            Set(t, 0x1E, 0x1F, Stack);
            Set(t, 0x27, 0x27, OperandUse.Eax);                         // DAA
            Set(t, 0x2F, 0x2F, OperandUse.Eax);                         // DAS
            Set(t, 0x37, 0x37, OperandUse.Eax);                         // AAA
            Set(t, 0x3F, 0x3F, OperandUse.Eax);                         // AAS
            Set(t, 0x40, 0x4F, Low3);                                   // INC, DEC
            Set(t, 0x50, 0x57, Stack);                                  // PUSH
            Set(t, 0x58, 0x5F, Stack | Low3);                           // POP
            Set(t, 0x60, 0x60, Stack);                                  // PUSHA
            Set(t, 0x61, 0x61, Stack | (OperandUse.Registers & ~OperandUse.Esp)); // POPA
            Set(t, 0x63, 0x63, Rm);                                     // ARPL
            Set(t, 0x68, 0x68, Stack | Imm);
            Set(t, 0x69, 0x69, Reg | Imm);                              // IMUL
            Set(t, 0x6A, 0x6A, Stack | Imm);
            Set(t, 0x6B, 0x6B, Reg | Imm);
            Set(t, 0x6C, 0x6D, OperandUse.Edi);                         // INS
            Set(t, 0x6E, 0x6F, OperandUse.Esi);                         // OUTS
            Set(t, 0x80, 0x83, Rm | Imm);
            SetReg(t, 0x80, 0x83, 7, Imm);                              // CMP
            AddTo(t, 0x80, Bytes);
            AddTo(t, 0x82, Bytes);
            Set(t, 0x86, 0x86, Rm | Reg | Bytes);                       // XCHG
            Set(t, 0x87, 0x87, Rm | Reg);
            Set(t, 0x88, 0x88, Rm | Bytes);                             // MOV
            Set(t, 0x89, 0x89, Rm);
            Set(t, 0x8A, 0x8A, Reg | Bytes);
            Set(t, 0x8B, 0x8B, Reg);
            Set(t, 0x8C, 0x8C, Rm);                                     // MOV from a segment register
            Set(t, 0x8D, 0x8D, Reg);                                    // LEA
            Set(t, 0x8F, 0x8F, Stack | Rm);                             // POP
            Set(t, 0x91, 0x97, OperandUse.Eax | Low3);                  // XCHG
            Set(t, 0x98, 0x98, OperandUse.Eax);                         // CBW
            Set(t, 0x99, 0x99, OperandUse.Edx);                         // CWD
            Set(t, 0x9A, 0x9A, Stack);                                  // CALL far
            Set(t, 0x9C, 0x9D, Stack);                                  // PUSHF, POPF
            Set(t, 0x9F, 0x9F, OperandUse.Eax);                         // LAHF
            Set(t, 0xA0, 0xA1, OperandUse.Eax);
            Set(t, 0xA4, 0xA7, OperandUse.Esi | OperandUse.Edi);        // MOVS, CMPS
            Set(t, 0xA8, 0xA9, Imm);                                    // TEST
            Set(t, 0xAA, 0xAB, OperandUse.Edi);                         // STOS
            Set(t, 0xAC, 0xAD, OperandUse.Eax | OperandUse.Esi);        // LODS
            Set(t, 0xAE, 0xAF, OperandUse.Edi);                         // SCAS
            Set(t, 0xB0, 0xB7, Low3 | Bytes | Imm);
            Set(t, 0xB8, 0xBF, Low3 | Imm);
            Set(t, 0xC0, 0xC0, Rm | Bytes | Imm);                       // shifts
            Set(t, 0xC1, 0xC1, Rm | Imm);
            Set(t, 0xC2, 0xC3, Stack);                                  // RET
            Set(t, 0xC4, 0xC5, Reg);                                    // LES, LDS
            Set(t, 0xC6, 0xC6, Rm | Bytes | Imm);
            Set(t, 0xC7, 0xC7, Rm | Imm);
            Set(t, 0xC8, 0xC8, Stack | OperandUse.Ebp | Imm);           // ENTER
            Set(t, 0xC9, 0xC9, OperandUse.Esp | OperandUse.Ebp);        // LEAVE, whose base is EBP
            Set(t, 0xCA, 0xCB, Stack);
            Set(t, 0xCF, 0xCF, Stack);                                  // IRET
            Set(t, 0xD0, 0xD0, Rm | Bytes);
            Set(t, 0xD1, 0xD1, Rm);
            Set(t, 0xD2, 0xD2, Rm | Bytes);
            Set(t, 0xD3, 0xD3, Rm);
            Set(t, 0xD4, 0xD7, OperandUse.Eax);                         // AAM, AAD, SALC, XLAT
            SetReg(t, 0xDF, 0xDF, 4, Rm);                               // FNSTSW AX (DF E0)
            Set(t, 0xE0, 0xE2, OperandUse.Ecx);                         // LOOP
            Set(t, 0xE4, 0xE5, OperandUse.Eax | Imm);                   // IN
            Set(t, 0xE6, 0xE7, Imm);
            Set(t, 0xE8, 0xE8, Stack);                                  // CALL
            Set(t, 0xEC, 0xED, OperandUse.Eax);
            SetReg(t, 0xF6, 0xF7, 0, Imm);                              // TEST
            SetReg(t, 0xF6, 0xF7, 1, Imm);
            SetReg(t, 0xF6, 0xF6, 2, Rm | Bytes);                       // NOT
            SetReg(t, 0xF6, 0xF6, 3, Rm | Bytes);                       // NEG
            SetReg(t, 0xF7, 0xF7, 2, Rm);
            SetReg(t, 0xF7, 0xF7, 3, Rm);
            for (int reg = 4; reg < 8; reg++)
            {
                SetReg(t, 0xF6, 0xF6, reg, OperandUse.Eax);             // MUL, IMUL, DIV, IDIV
                SetReg(t, 0xF7, 0xF7, reg, OperandUse.Eax | OperandUse.Edx);
            }
            SetReg(t, 0xFE, 0xFE, 0, Rm | Bytes);                       // INC
            SetReg(t, 0xFE, 0xFE, 1, Rm | Bytes);                       // DEC
            SetReg(t, 0xFF, 0xFF, 0, Rm);
            SetReg(t, 0xFF, 0xFF, 1, Rm);
            SetReg(t, 0xFF, 0xFF, 2, Stack);                            // CALL
            SetReg(t, 0xFF, 0xFF, 3, Stack);
            SetReg(t, 0xFF, 0xFF, 6, Stack);                            // PUSH

            const int Two = 256;
            SetReg(t, Two + 0x00, Two + 0x00, 0, Rm);                   // SLDT
            SetReg(t, Two + 0x00, Two + 0x00, 1, Rm);                   // STR
            SetReg(t, Two + 0x01, Two + 0x01, 4, Rm);                   // SMSW
            Set(t, Two + 0x02, Two + 0x03, Reg);                        // LAR, LSL
            Set(t, Two + 0x20, Two + 0x21, Rm);                         // MOV from CRn, DRn
            Set(t, Two + 0x24, Two + 0x24, Rm);                         // MOV from TRn
            Set(t, Two + 0x90, Two + 0x9F, Rm | Bytes);                 // SETcc
            Set(t, Two + 0xA0, Two + 0xA1, Stack);
            Set(t, Two + 0xA2, Two + 0xA2, OperandUse.Eax | OperandUse.Ecx | OperandUse.Edx | OperandUse.Ebx); // CPUID
            Set(t, Two + 0xA4, Two + 0xA4, Rm | Imm);                   // SHLD
            Set(t, Two + 0xA5, Two + 0xA5, Rm);
            Set(t, Two + 0xA8, Two + 0xA9, Stack);
            Set(t, Two + 0xAB, Two + 0xAB, Rm);                         // BTS
            Set(t, Two + 0xAC, Two + 0xAC, Rm | Imm);                   // SHRD
            Set(t, Two + 0xAD, Two + 0xAD, Rm);
            Set(t, Two + 0xAF, Two + 0xAF, Reg);                        // IMUL
            Set(t, Two + 0xB0, Two + 0xB0, OperandUse.Eax | Rm | Bytes); // CMPXCHG
            Set(t, Two + 0xB1, Two + 0xB1, OperandUse.Eax | Rm);
            Set(t, Two + 0xB2, Two + 0xB2, Reg);                        // LSS
            Set(t, Two + 0xB3, Two + 0xB3, Rm);                         // BTR
            Set(t, Two + 0xB4, Two + 0xB7, Reg);                        // LFS, LGS, MOVZX
            Set(t, Two + 0xBA, Two + 0xBA, Rm | Imm);
            SetReg(t, Two + 0xBA, Two + 0xBA, 4, Imm);                  // BT
            Set(t, Two + 0xBB, Two + 0xBB, Rm);                         // BTC
            Set(t, Two + 0xBC, Two + 0xBF, Reg);                        // BSF, BSR, MOVSX
            Set(t, Two + 0xC0, Two + 0xC0, Rm | Reg | Bytes);           // XADD
            Set(t, Two + 0xC1, Two + 0xC1, Rm | Reg);
            Set(t, Two + 0xC8, Two + 0xCF, Low3);                       // BSWAP

            // The reg field and the opcode are known here, so their registers are put in as if they were
            // named; only the r/m field is left for Written.
            for (int i = 0; i < t.Length; i++)
            {
                if ((t[i] & Reg) != 0) t[i] |= (OperandUse)Bit(i & 7, t[i]);
                if ((t[i] & Low3) != 0) t[i] |= (OperandUse)Bit(i >> 3, t[i]);
            }
            return t;
        }

        // The registers the instruction makes its address from as a base, one bit each.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int BaseRegisters(ref CpuState8086 s, OperandUse use)
        {
            int registers = (use & OperandUse.Stack) != 0 ? (int)OperandUse.Esp : 0;
            if (s.MemoryOperand && (s.AddressForm & AddressForm.Base) != 0)
            {
                registers |= 1 << (int)(s.AddressForm & AddressForm.Register);
            }
            return registers;
        }

        // The registers the instruction wrote, one bit each. PUSH and POP do not count as writing ESP:
        // "Back-to-back PUSH and POP instructions are not affected by this rule" (EPD assumption 4).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Written(ref CpuState8086 s, OperandUse use)
        {
            int registers = (int)(use & OperandUse.Registers);
            if ((use & OperandUse.WritesRm) != 0 && !s.MemoryOperand) registers |= Bit((int)s.AddressForm, use);
            return registers;
        }

        // The bit of a register: the byte registers 4 to 7 are the high halves of 0 to 3.
        private static int Bit(int number, OperandUse use) => 1 << (number & ((use & OperandUse.Bytes) != 0 ? 3 : 7));

        private static void Set(OperandUse[] t, int first, int last, OperandUse use)
        {
            for (int reg = 0; reg < 8; reg++) SetReg(t, first, last, reg, use);
        }

        private static void SetReg(OperandUse[] t, int first, int last, int reg, OperandUse use)
        {
            for (int op = first; op <= last; op++) t[(op << 3) | reg] = use;
        }

        private static void AddTo(OperandUse[] t, int op, OperandUse use)
        {
            for (int reg = 0; reg < 8; reg++) t[(op << 3) | reg] |= use;
        }
    }
}
