// @MNEMONIC: TRAPcc
// @TYPE: Direct
//
// Direct template for TRAPcc instruction (68020+)

// @SECTION: BODY

        /// <summary>
        /// TRAPcc — Trap on Condition (68020+).
        /// If condition is true, generate TRAPV exception (vector 7).
        /// If condition is false, skip operand (if any) and continue.
        ///
        /// Three operand forms:
        ///   No operand:  0101cccc11111100 (2 bytes)
        ///   Word operand: 0101cccc11111010 (4 bytes, word is skipped/ignored)
        ///   Long operand: 0101cccc11111011 (6 bytes, long is skipped/ignored)
        ///
        /// Condition code in bits 11:8 (same as Bcc/Scc/DBcc).
        /// </summary>
        [Opcode(Mask = 0xF0FF, Match = 0x50FC, Mnemonic = "TRAPcc", Cpu = CpuLevel.M68020, BaseCycles = 4)]
        internal static void OpTRAPcc_None(ref CpuState cpu, ushort opcode)
        {
            int condition = (opcode >> 8) & 0xF;
            if (ConditionCodes.Evaluate(ref cpu, condition))
            {
                throw new Cpu68KTrapException(TrapVector.TrapVInstruction, cpu.PC, cpu.PPC);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        [Opcode(Mask = 0xF0FF, Match = 0x50FA, Mnemonic = "TRAPcc", Cpu = CpuLevel.M68020, BaseCycles = 6)]
        internal static void OpTRAPcc_Word(ref CpuState cpu, ushort opcode)
        {
            // Fetch (and discard) the word operand BEFORE checking condition
            // so PC points past the operand for correct stack frame
            MemoryAccess.FetchWord(ref cpu);

            int condition = (opcode >> 8) & 0xF;
            if (ConditionCodes.Evaluate(ref cpu, condition))
            {
                throw new Cpu68KTrapException(TrapVector.TrapVInstruction, cpu.PC, cpu.PPC);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 6;
#endif
        }

        [Opcode(Mask = 0xF0FF, Match = 0x50FB, Mnemonic = "TRAPcc", Cpu = CpuLevel.M68020, BaseCycles = 8)]
        internal static void OpTRAPcc_Long(ref CpuState cpu, ushort opcode)
        {
            // Fetch (and discard) the long operand BEFORE checking condition
            MemoryAccess.FetchLong(ref cpu);

            int condition = (opcode >> 8) & 0xF;
            if (ConditionCodes.Evaluate(ref cpu, condition))
            {
                throw new Cpu68KTrapException(TrapVector.TrapVInstruction, cpu.PC, cpu.PPC);
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 8;
#endif
        }
