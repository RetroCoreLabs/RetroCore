// @MNEMONIC: DIVL
// @TYPE: Direct
//
// Direct template for DIVL instruction (68020+ long division)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// DIVL — Long Division (68020+).
        /// 32-bit or 64-bit dividend ÷ 32-bit divisor → 32-bit quotient + 32-bit remainder.
        ///
        /// Primary opcode: 0100 1100 01mm mMMM  (mask 0xFFC0, match 0x4C40)
        ///   mm mMMM = 6-bit EA encoding for divisor source
        ///
        /// Extension word:
        ///   Bits 15:12 = Dq (quotient register, also low 32 bits of 64-bit dividend)
        ///   Bit 11     = sign: 0=unsigned (DIVU.L), 1=signed (DIVS.L)
        ///   Bit 10     = size: 0=32÷32, 1=64÷32 (Dr:Dq ÷ src)
        ///   Bits 2:0   = Dr (remainder register, also high 32 bits of 64-bit dividend)
        ///
        /// When BIT_A=0 (32÷32) and Dr==Dq: quotient only, remainder discarded.
        /// When BIT_A=0 (32÷32) and Dr!=Dq: quotient in Dq, remainder in Dr.
        /// When BIT_A=1 (64÷32): dividend is Dr:Dq, quotient in Dq, remainder in Dr.
        ///
        /// Division by zero triggers DivideByZero exception (vector 5).
        /// Overflow (quotient doesn't fit in 32 bits): V set, registers unchanged.
        ///
        /// Flags:
        ///   N: set if quotient is negative (bit 31)
        ///   Z: set if quotient is zero
        ///   V: set on overflow (cleared on success)
        ///   C: always cleared
        ///   X: unchanged
        ///
        /// Musashi reference: m68k_in.c divl handler
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4C40, Mnemonic = "DIVL", Cpu = CpuLevel.M68020, BaseCycles = 84, SourceEA = ValidEA.Data)]
        internal static void OpDIVL(ref CpuState cpu, ushort opcode)
        {
            // Fetch extension word first
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = ext;

            // Read divisor from EA (32-bit long)
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint divisor = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);

            // Division by zero → exception
            if (divisor == 0)
            {
                cpu.PendingTrap = TrapVector.DivideByZero;
                return;
            }

            // Decode extension word
            int dq = (ext >> 12) & 7;   // Quotient register (also low dividend for 64÷32)
            bool isSigned = (ext & 0x0800) != 0;  // Bit 11
            bool is64bit = (ext & 0x0400) != 0;   // Bit 10
            int dr = ext & 7;           // Remainder register (also high dividend for 64÷32)

            if (is64bit)
            {
                // 64÷32 → quotient in Dq, remainder in Dr
                // Dividend: Dr(high):Dq(low)
                uint dqVal = RegisterAccess.ReadD(ref cpu, dq);
                uint drVal = RegisterAccess.ReadD(ref cpu, dr);

                if (isSigned)
                {
                    long dividend = ((long)(int)drVal << 32) | (long)(uint)dqVal;
                    int sDivisor = (int)divisor;

                    // Guard against LONG_MIN / -1 (would overflow long)
                    long quotient;
                    long remainder;
                    if (dividend == long.MinValue && sDivisor == -1)
                    {
                        // Overflow: result doesn't fit in 32 bits
                        cpu.VFlag = 0x80;
                        cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                        return;
                    }
                    else
                    {
                        quotient = dividend / sDivisor;
                        remainder = dividend % sDivisor;
                    }

                    // Overflow: signed quotient must fit in 32 bits
                    if (quotient != (int)quotient)
                    {
                        cpu.VFlag = 0x80;
                        cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                        return; // Registers unchanged
                    }

                    RegisterAccess.WriteD(ref cpu, dq, (uint)(int)quotient, OperationSize.Long);
                    RegisterAccess.WriteD(ref cpu, dr, (uint)(int)remainder, OperationSize.Long);

                    cpu.NFlag = FlagHelpers.NFlag32((uint)(int)quotient);
                    cpu.NotZFlag = (int)(uint)quotient;
                }
                else
                {
                    ulong dividend = ((ulong)drVal << 32) | (ulong)dqVal;

                    ulong quotient = dividend / (ulong)divisor;
                    ulong remainder = dividend % (ulong)divisor;

                    // Overflow: unsigned quotient must fit in 32 bits
                    if (quotient > 0xFFFFFFFF)
                    {
                        cpu.VFlag = 0x80;
                        cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                        return; // Registers unchanged
                    }

                    RegisterAccess.WriteD(ref cpu, dq, (uint)quotient, OperationSize.Long);
                    RegisterAccess.WriteD(ref cpu, dr, (uint)remainder, OperationSize.Long);

                    cpu.NFlag = FlagHelpers.NFlag32((uint)quotient);
                    cpu.NotZFlag = (int)(uint)quotient;
                }
            }
            else
            {
                // 32÷32 → quotient in Dq, remainder in Dr (if Dr != Dq)
                uint dividend = RegisterAccess.ReadD(ref cpu, dq);

                if (isSigned)
                {
                    int sDividend = (int)dividend;
                    int sDivisor = (int)divisor;

                    // Guard against INT_MIN / -1: result is +0x80000000 which exceeds
                    // 32-bit signed max (0x7FFFFFFF). Per Motorola DIVSL spec: overflow,
                    // operands unchanged, V=1.
                    if (sDividend == int.MinValue && sDivisor == -1)
                    {
                        cpu.VFlag = 0x80;
                        cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
#if CYCLE_ACCURATE
                        cpu.Cycles += 84;
#endif
                        return;
                    }

                    int quotient;
                    int remainder;
                    {
                        quotient = sDividend / sDivisor;
                        remainder = sDividend % sDivisor;
                    }

                    RegisterAccess.WriteD(ref cpu, dq, (uint)quotient, OperationSize.Long);
                    if (dr != dq)
                    {
                        RegisterAccess.WriteD(ref cpu, dr, (uint)remainder, OperationSize.Long);
                    }

                    cpu.NFlag = FlagHelpers.NFlag32((uint)quotient);
                    cpu.NotZFlag = quotient;
                }
                else
                {
                    uint quotient = dividend / divisor;
                    uint remainder = dividend % divisor;

                    RegisterAccess.WriteD(ref cpu, dq, quotient, OperationSize.Long);
                    if (dr != dq)
                    {
                        RegisterAccess.WriteD(ref cpu, dr, remainder, OperationSize.Long);
                    }

                    cpu.NFlag = FlagHelpers.NFlag32(quotient);
                    cpu.NotZFlag = (int)quotient;
                }
            }

            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
            // X unchanged

#if CYCLE_ACCURATE
            cpu.Cycles += 84;
#endif
        }
