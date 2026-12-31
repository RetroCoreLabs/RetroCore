// @MNEMONIC: DBcc
// @TYPE: Direct
//
// Direct template for DBcc instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// DBcc — Test Condition, Decrement, and Branch.
        /// If condition is true: no decrement, skip displacement, fall through.
        /// If condition is false: decrement Dn.W; if Dn.W != -1, branch; else fall through.
        /// No flags affected. Only lower 16 bits of Dn are modified.
        ///
        /// Encoding: 0101 cccc 11001 rrr  + 16-bit signed displacement
        ///   cccc = condition code (0-15)
        ///   rrr  = data register
        ///
        /// Musashi: dbcc 16, dbf 16, dbt 16
        ///
        /// Cycle costs (68000):
        ///   Condition true (fall through):              12 cycles
        ///   Condition false, counter not expired (branch): 10 cycles
        ///   Condition false, counter expired (fall through): 14 cycles
        /// </summary>
        [Opcode(Mask = 0xF0F8, Match = 0x50C8, Mnemonic = "DBcc", Cpu = CpuLevel.M68000, BaseCycles = 12)]
        internal static void OpDBcc(ref CpuState cpu, ushort opcode)
        {
            int condition = (opcode >> 8) & 0xF;
            int regNum = opcode & 7;

            if (ConditionCodes.Evaluate(ref cpu, condition))
            {
                // Condition TRUE: skip displacement word, no decrement
                cpu.PC += 2;
#if CYCLE_ACCURATE
                cpu.Cycles += 12;
#endif
                return;
            }

            // Condition FALSE: decrement Dn.W and test
            uint regVal = RegisterAccess.ReadD(ref cpu, regNum);
            uint lo16 = (regVal - 1) & 0xFFFF;
            // Preserve upper 16 bits, replace lower 16 bits
            RegisterAccess.WriteD(ref cpu, regNum, (regVal & 0xFFFF0000) | lo16, OperationSize.Long);

            if (lo16 != 0xFFFF)
            {
                // Counter not expired: branch (flow change for T0 trace)
                cpu.FlowChangeFlag = 1;
                MemoryAccess.WorkWithoutBus(ref cpu, 2);
                short disp16 = (short)MemoryAccess.FetchWord(ref cpu);
                // Displacement is relative to the extension word address (PC - 2)
                cpu.PC = (uint)((int)cpu.PC - 2 + disp16);
#if CYCLE_ACCURATE
                cpu.Cycles += 10;
#endif
            }
            else
            {
                // Counter expired: skip displacement, fall through
                cpu.InstructionDetail = 1;
                cpu.PC += 2;
#if CYCLE_ACCURATE
                cpu.Cycles += 14;
#endif
            }
        }
