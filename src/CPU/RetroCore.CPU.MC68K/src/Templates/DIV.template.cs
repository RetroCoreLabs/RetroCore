// @MNEMONIC: DIV
// @TYPE: Direct
//
// Direct template for DIV instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// DIVU — Unsigned Divide.
        /// Dn (32-bit) ÷ source (16-bit) → Dn (quotient:remainder).
        /// Result: low word = quotient, high word = remainder.
        /// If quotient overflows 16 bits, V is set and Dn unchanged.
        /// Division by zero triggers trap.
        ///
        /// Encoding: 1000 rrr 011 mmm MMM
        ///
        /// Musashi: divu 16
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x80C0, Mnemonic = "DIVU", Cpu = CpuLevel.M68000, BaseCycles = 140, SourceEA = ValidEA.Data)]
        internal static void OpDIVU(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word) & 0xFFFF;

            if (src == 0)
            {
                cpu.PendingTrap = TrapVector.DivideByZero;
                return;
            }

            uint dst = RegisterAccess.ReadD(ref cpu, regNum);
            uint quotient = dst / src;
            uint remainder = dst % src;

            if (quotient < 0x10000)
            {
                // Fits in 16 bits
                cpu.NotZFlag = (int)(quotient & 0xFFFF);
                cpu.NFlag = FlagHelpers.NFlag16(quotient);
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

                RegisterAccess.WriteD(ref cpu, regNum,
                    (quotient & 0xFFFF) | (remainder << 16), OperationSize.Long);
            }
            else
            {
                // Overflow — V set, C cleared, register unchanged.
                // N/Z on 68000/010: undefined per Motorola spec (leave unchanged for hardware compat)
                // N/Z on 68020/030: N from dividend MSB, Z=0
                // N/Z on 68040: unchanged
                cpu.VFlag = FlagHelpers.VFLAG_SET;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                if (cpu.Is020Plus != 0 && cpu.Is040Plus == 0)
                {
                    cpu.NotZFlag = 1; // Z=0
                    cpu.NFlag = FlagHelpers.NFlag32(dst); // N from dividend bit 31
                }
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 140;
#endif
        }

        /// <summary>
        /// DIVS — Signed Divide.
        /// Dn (32-bit signed) ÷ source (16-bit signed) → Dn (quotient:remainder).
        /// Result: low word = quotient, high word = remainder.
        /// If quotient overflows signed 16 bits, V is set and Dn unchanged.
        /// Division by zero triggers trap.
        /// Special case: 0x80000000 / -1 = 0 (Musashi behavior).
        ///
        /// Encoding: 1000 rrr 111 mmm MMM
        ///
        /// Musashi: divs 16
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x81C0, Mnemonic = "DIVS", Cpu = CpuLevel.M68000, BaseCycles = 158, SourceEA = ValidEA.Data)]
        internal static void OpDIVS(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            int src = (short)(ushort)(EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word) & 0xFFFF);

            if (src == 0)
            {
                cpu.PendingTrap = TrapVector.DivideByZero;
                return;
            }

            uint dstRaw = RegisterAccess.ReadD(ref cpu, regNum);

            // Special case: 0x80000000 / -1 = 0x80000000 which overflows signed 16-bit.
            // Per Motorola PRM: this is an overflow — V set, register unchanged.
            if (dstRaw == 0x80000000 && src == -1)
            {
                cpu.VFlag = FlagHelpers.VFLAG_SET;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
#if CYCLE_ACCURATE
                cpu.Cycles += 158;
#endif
                return;
            }

            int dividend = (int)dstRaw;
            int quotient = dividend / src;
            int remainder = dividend % src;

            // Check if quotient fits in signed 16-bit range
            if (quotient == (short)quotient)
            {
                cpu.NotZFlag = quotient & 0xFFFF;
                cpu.NFlag = FlagHelpers.NFlag16((uint)quotient);
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

                RegisterAccess.WriteD(ref cpu, regNum,
                    (uint)(((uint)quotient & 0xFFFF) | ((uint)remainder << 16)), OperationSize.Long);
            }
            else
            {
                // Overflow — V set, C cleared, register unchanged.
                // 68000/010: N/Z undefined (leave unchanged for hardware compat)
                // 68020/030: N from dividend MSB, Z=0
                // 68040: N/Z unchanged
                cpu.VFlag = FlagHelpers.VFLAG_SET;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                if (cpu.Is020Plus != 0 && cpu.Is040Plus == 0)
                {
                    cpu.NotZFlag = 1;
                    cpu.NFlag = FlagHelpers.NFlag32(dstRaw);
                }
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 158;
#endif
        }
