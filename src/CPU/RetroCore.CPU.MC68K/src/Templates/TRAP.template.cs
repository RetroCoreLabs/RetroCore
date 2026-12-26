// @MNEMONIC: TRAP
// @TYPE: Direct
//
// Direct template for TRAP, TRAPV, and STOP instructions

// @SECTION: BODY

        /// <summary>
        /// TRAP — Trap.
        /// Initiates exception processing with vector = 32 + (opcode AND 0xF).
        /// Pushes PC and SR, loads new PC from vector table.
        /// Not privileged — can be executed in user mode.
        ///
        /// Encoding: 0100 1110 0100 vvvv (v = vector 0-15)
        /// Opcode range: 0x4E40-0x4E4F
        /// </summary>
        [Opcode(Mask = 0xFFF0, Match = 0x4E40, Mnemonic = "TRAP", Cpu = CpuLevel.M68000, BaseCycles = 34)]
        internal static void OpTRAP(ref CpuState cpu, ushort opcode)
        {
            int vector = opcode & 0xF;
            throw new Cpu68KTrapException(
                (TrapVector)((int)TrapVector.Trap0 + vector), cpu.PC, cpu.PPC);
        }

        /// <summary>
        /// TRAPV — Trap on Overflow.
        /// If V flag is set, initiates exception processing (vector 7).
        /// If V flag is clear, does nothing (NOP).
        ///
        /// Encoding: 0100 1110 0111 0110 = 0x4E76
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E76, Mnemonic = "TRAPV", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpTRAPV(ref CpuState cpu, ushort opcode)
        {
            if ((cpu.VFlag & 0x80) != 0)
            {
                throw new Cpu68KTrapException(
                    TrapVector.TrapVInstruction, cpu.PC, cpu.PPC);
            }
#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        /// <summary>
        /// STOP — Load Status Register and Stop.
        /// Privileged instruction. Reads immediate word, loads into SR,
        /// then halts CPU until next interrupt or RESET.
        ///
        /// Encoding: 0100 1110 0111 0010 = 0x4E72
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E72, Mnemonic = "STOP", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpSTOP(ref CpuState cpu, ushort opcode)
        {
            // Must be in supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            // Read immediate word (new SR value)
            ushort newSR = MemoryAccess.FetchWord(ref cpu);

            // Set SR (this may change supervisor mode, interrupt mask, etc.)
            SRHelpers.SetSR(ref cpu, newSR);

            // Enter stopped state — CPU halts until interrupt
            cpu.StopFlag = 1;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
