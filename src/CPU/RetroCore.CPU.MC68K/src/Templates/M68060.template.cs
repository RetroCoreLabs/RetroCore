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
            cpu.PendingTrap = TrapVector.UnimplementedInteger;
        }

        /// <summary>
        /// Writes the processor configuration register of the 68060.
        /// </summary>
        /// <remarks>
        /// EDEBUG, DFP and ESS can be written; the identification and the revision number cannot (M68060 User's
        /// Manual, section 3.2.2.5). DFP switches the floating point unit off.
        /// </remarks>
        internal static void WriteConfiguration060(ref CpuState cpu, uint value)
        {
            cpu.PCR = Mc68040Mmu.Identity060 | (value & 0x83);
            cpu.Fpu.FpuEnabled = (value & ConfigurationFloatingPointOff) == 0 ? 1 : 0;
        }

        /// <summary>
        /// Bit DFP of the processor configuration register.
        /// </summary>
        internal const uint ConfigurationFloatingPointOff = 2;

        /// <summary>
        /// Handler for PTEST, which the 68060 does not have: the line F trap.
        /// </summary>
        /// <remarks>
        /// M68060 User's Manual, section 8.2.4, names PTEST as its example of this exception (vector 11, frame of
        /// format 0, the address of the instruction). Section 11.1.2.2.4 of the same manual says "illegal instruction".
        /// Which of the two the chip does was not measured.
        /// </remarks>
        internal static void Op060NoPtest(ref CpuState cpu, ushort opcode)
        {
            cpu.PC = cpu.PPC;
            cpu.PendingTrap = TrapVector.LineF;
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
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            cpu.HaltedFlag = 1;

            cpu.Cycles += 4;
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
            cpu.Cycles += 1;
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
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            // Read and verify the second word (must be 0x01C0)
            ushort secondWord = MemoryAccess.FetchWord(ref cpu);
            if (secondWord != 0x01C0)
            {
                cpu.PC = cpu.PPC;
                cpu.PendingTrap = TrapVector.IllegalInstruction;
                return;
            }

            // Read the immediate SR value
            ushort newSR = MemoryAccess.FetchWord(ref cpu);
            SRHelpers.SetSR(ref cpu, newSR);

            // Enter stopped state (same as STOP)
            cpu.StopFlag = 1;

            cpu.Cycles += 4;
        }

        /// <summary>
        /// PLPAR — Physical Lookup for Physical Address (Read) (68060 only, privileged).
        /// Translates the logical address in (An) to a physical address via the MMU page tables.
        /// The physical address replaces the contents of An.
        /// Encoding: 0xF5C8 | reg (mask 0xFFF8, match 0xF5C8)
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0xF5C8, Mnemonic = "PLPAR", Cpu = CpuLevel.M68060, BaseCycles = 4)]
        internal static void OpPLPAR(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            uint address = RegisterAccess.ReadA(ref cpu, opcode & 7);
            RegisterAccess.WriteA(ref cpu, opcode & 7, Mc68040Mmu.LoadPhysicalAddress(ref cpu, address, isRead: true));
            cpu.Cycles += 4;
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
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            uint address = RegisterAccess.ReadA(ref cpu, opcode & 7);
            RegisterAccess.WriteA(ref cpu, opcode & 7, Mc68040Mmu.LoadPhysicalAddress(ref cpu, address, isRead: false));
            cpu.Cycles += 4;
        }
