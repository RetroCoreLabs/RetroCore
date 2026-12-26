// @MNEMONIC: M68060
// @TYPE: Direct
//
// 68060-specific instructions and exception handlers for removed instructions

// @SECTION: BODY

        // ================================================================
        // 68060 Unimplemented Instruction Handlers
        // ================================================================

        /// <summary>
        /// Handler for integer instructions removed in the 68060 (MOVEP, CAS2, CHK2/CMP2).
        /// Generates Unimplemented Integer exception (vector 61).
        /// The OS exception handler must emulate these instructions in software.
        /// </summary>
        internal static void Op060UnimplInteger(ref CpuState cpu, ushort opcode)
        {
            cpu.PC = cpu.PPC;
            throw new Cpu68KTrapException(TrapVector.UnimplementedInteger, cpu.PC, cpu.PPC);
        }

        /// <summary>
        /// Handler for FPU instructions removed in the 68060 (transcendentals, FMOVECR, packed decimal).
        /// Generates Unimplemented FPU exception (vector 55).
        /// The OS exception handler (e.g., fpsp060) must emulate these in software.
        /// </summary>
        internal static void Op060UnimplFpu(ref CpuState cpu, ushort opcode)
        {
            cpu.PC = cpu.PPC;
            throw new Cpu68KTrapException(TrapVector.FpuUnimplemented, cpu.PC, cpu.PPC);
        }

        // ================================================================
        // 68060 New Instructions
        // ================================================================

        /// <summary>
        /// HALT — Halt CPU Execution (68060 only, privileged).
        /// Stops the processor; can only resume via external reset or interrupt.
        /// Encoding: 0x4AC8 (fixed opcode, no operands)
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4AC8, Mnemonic = "HALT", Cpu = CpuLevel.M68060, BaseCycles = 4)]
        internal static void OpHALT(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            cpu.HaltedFlag = 1;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        /// <summary>
        /// PULSE — Pulse external signal (68060 only).
        /// Hardware debug feature; no-op in emulation.
        /// Encoding: 0x4ACC (fixed opcode, no operands)
        /// Not privileged.
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4ACC, Mnemonic = "PULSE", Cpu = CpuLevel.M68060, BaseCycles = 1)]
        internal static void OpPULSE(ref CpuState cpu, ushort opcode)
        {
            // No-op: PULSE asserts an external pin for hardware debuggers.
#if CYCLE_ACCURATE
            cpu.Cycles += 1;
#endif
        }

        /// <summary>
        /// LPSTOP — Low-Power Stop (68060 only, privileged).
        /// Loads SR from immediate word, then enters low-power stopped state.
        /// Encoding: 0xF800 followed by 0x01C0 followed by immediate SR value.
        /// Like STOP but also asserts LPSTOP signal for hardware power management.
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0xF800, Mnemonic = "LPSTOP", Cpu = CpuLevel.M68060, BaseCycles = 4)]
        internal static void OpLPSTOP(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            // Read and verify the second word (must be 0x01C0)
            ushort secondWord = MemoryAccess.FetchWord(ref cpu);
            if (secondWord != 0x01C0)
            {
                cpu.PC = cpu.PPC;
                throw new Cpu68KTrapException(TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
            }

            // Read the immediate SR value
            ushort newSR = MemoryAccess.FetchWord(ref cpu);
            SRHelpers.SetSR(ref cpu, newSR);

            // Enter stopped state (same as STOP)
            cpu.StopFlag = 1;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        /// <summary>
        /// PLPAR — Physical Lookup for Physical Address (Read) (68060 only, privileged).
        /// Translates the logical address in (An) to a physical address via the MMU page tables.
        /// The physical address replaces the contents of An.
        /// Without MMU emulation, this is an identity operation (address unchanged).
        /// Encoding: 0xF5C8 | reg (mask 0xFFF8, match 0xF5C8)
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0xF5C8, Mnemonic = "PLPAR", Cpu = CpuLevel.M68060, BaseCycles = 4)]
        internal static void OpPLPAR(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            // int aReg = opcode & 7;
            // Without full MMU: identity mapping (An unchanged)
            // With MMU: would perform page table walk and replace An with physical address

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        /// <summary>
        /// PLPAW — Physical Lookup for Physical Address (Write) (68060 only, privileged).
        /// Same as PLPAR but uses write permissions for the lookup.
        /// Encoding: 0xF588 | reg (mask 0xFFF8, match 0xF588)
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0xF588, Mnemonic = "PLPAW", Cpu = CpuLevel.M68060, BaseCycles = 4)]
        internal static void OpPLPAW(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            // int aReg = opcode & 7;
            // Without full MMU: identity mapping (An unchanged)

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
