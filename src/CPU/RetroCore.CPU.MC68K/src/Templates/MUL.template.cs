// @MNEMONIC: MUL
// @TYPE: Direct
//
// Direct template for MUL instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MULU — Unsigned Multiply.
        /// Source (16-bit) × Dn (16-bit) → Dn (32-bit result).
        /// Flags: N and Z from 32-bit result; V and C always cleared; X unchanged.
        ///
        /// Encoding: 1100 rrr 011 mmm MMM
        ///
        /// Musashi: mulu 16
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xC0C0, Mnemonic = "MULU", Cpu = CpuLevel.M68000, BaseCycles = 54, SourceEA = ValidEA.Data)]
        internal static void OpMULU(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word) & 0xFFFF;
            uint dst = RegisterAccess.ReadD(ref cpu, regNum) & 0xFFFF;
            uint res = src * dst;

            RegisterAccess.WriteD(ref cpu, regNum, res, OperationSize.Long);

            cpu.NotZFlag = (int)res;
            cpu.NFlag = FlagHelpers.NFlag32(res);
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            // Dynamic cycle calculation: base 38 + 2 per set bit in source
            // Simplified to base cycles for now
#if CYCLE_ACCURATE
            cpu.Cycles += 54;
#endif
        }

        /// <summary>
        /// MULS — Signed Multiply.
        /// Source (16-bit signed) × Dn (16-bit signed) → Dn (32-bit signed result).
        /// Flags: N and Z from 32-bit result; V and C always cleared; X unchanged.
        ///
        /// Encoding: 1100 rrr 111 mmm MMM
        ///
        /// Musashi: muls 16
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xC1C0, Mnemonic = "MULS", Cpu = CpuLevel.M68000, BaseCycles = 54, SourceEA = ValidEA.Data)]
        internal static void OpMULS(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // Sign-extend both operands to 32-bit signed, then multiply
            int src = (short)(ushort)(EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word) & 0xFFFF);
            int dst = (short)(ushort)(RegisterAccess.ReadD(ref cpu, regNum) & 0xFFFF);
            uint res = (uint)(src * dst);

            RegisterAccess.WriteD(ref cpu, regNum, res, OperationSize.Long);

            cpu.NotZFlag = (int)res;
            cpu.NFlag = FlagHelpers.NFlag32(res);
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

#if CYCLE_ACCURATE
            cpu.Cycles += 54;
#endif
        }
