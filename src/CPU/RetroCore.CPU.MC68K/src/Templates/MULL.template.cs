// @MNEMONIC: MULL
// @TYPE: Direct
//
// Direct template for MULL instruction (68020+ long multiply)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MULL — Long Multiply (68020+).
        /// 32-bit source × 32-bit Dd → 32-bit or 64-bit result.
        ///
        /// Primary opcode: 0100 1100 00mm mMMM  (mask 0xFFC0, match 0x4C00)
        ///   mm mMMM = 6-bit EA encoding for source operand
        ///
        /// Extension word:
        ///   Bits 15:12 = Dd (destination register — receives low 32 bits)
        ///   Bit 11     = sign: 0=unsigned (MULU.L), 1=signed (MULS.L)
        ///   Bit 10     = size: 0=32-bit result (Dd only), 1=64-bit result (Dr:Dd)
        ///   Bits 2:0   = Dr (high register for 64-bit result)
        ///
        /// Flags:
        ///   N: set if result is negative (bit 31 for 32-bit, bit 63 for 64-bit)
        ///   Z: set if result is zero
        ///   V: set if 32-bit result overflows (cleared for 64-bit result)
        ///   C: always cleared
        ///   X: unchanged
        ///
        /// Musashi reference: m68k_in.c mull handler
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4C00, Mnemonic = "MULL", Cpu = CpuLevel.M68020, BaseCycles = 43, SourceEA = ValidEA.Data)]
        internal static void OpMULL(ref CpuState cpu, ushort opcode)
        {
            // Fetch extension word first (before EA reads advance PC)
            ushort ext = MemoryAccess.FetchWord(ref cpu);

            // Read source operand (32-bit long from EA)
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);

            // Decode extension word
            int dd = (ext >> 12) & 7;   // Destination register (low 32 bits)
            bool isSigned = (ext & 0x0800) != 0;  // Bit 11: signed
            bool is64bit = (ext & 0x0400) != 0;   // Bit 10: 64-bit result
            int dr = ext & 7;           // High register (64-bit mode)

            uint dst = RegisterAccess.ReadD(ref cpu, dd);

            if (is64bit)
            {
                // 32×32 → 64-bit result
                ulong result;
                if (isSigned)
                {
                    result = (ulong)((long)(int)src * (long)(int)dst);
                }
                else
                {
                    result = (ulong)src * (ulong)dst;
                }

                uint lo = (uint)result;
                uint hi = (uint)(result >> 32);

                RegisterAccess.WriteD(ref cpu, dd, lo, OperationSize.Long);
                RegisterAccess.WriteD(ref cpu, dr, hi, OperationSize.Long);

                // Flags: N from bit 63, Z from full 64-bit result, V always clear
                cpu.NFlag = FlagHelpers.NFlag32(hi);
                cpu.NotZFlag = (int)(lo | hi);
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            }
            else
            {
                // 32×32 → 32-bit result (truncated)
                uint result;
                if (isSigned)
                {
                    long fullResult = (long)(int)src * (long)(int)dst;
                    result = (uint)fullResult;
                    // V set if full 64-bit result doesn't match sign-extension of 32-bit result
                    cpu.VFlag = (fullResult != (int)result) ? 0x80 : 0;
                }
                else
                {
                    ulong fullResult = (ulong)src * (ulong)dst;
                    result = (uint)fullResult;
                    // V set if result exceeds 32 bits (high 32 bits non-zero)
                    cpu.VFlag = ((fullResult >> 32) != 0) ? 0x80 : 0;
                }

                RegisterAccess.WriteD(ref cpu, dd, result, OperationSize.Long);

                cpu.NFlag = FlagHelpers.NFlag32(result);
                cpu.NotZFlag = (int)result;
            }

            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
            // X unchanged

#if CYCLE_ACCURATE
            cpu.Cycles += 43;
#endif
        }
