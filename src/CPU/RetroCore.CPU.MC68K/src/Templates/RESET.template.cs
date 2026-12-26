// @MNEMONIC: RESET
// @TYPE: Direct
//
// Direct template for RESET instruction(s)

// @SECTION: BODY

        /// <summary>
        /// RESET — Reset External Devices.
        /// If supervisor mode, asserts RESET line on the bus.
        /// If user mode, privilege violation trap.
        /// No flags affected.
        ///
        /// Encoding: 0100 1110 0111 0000 = 0x4E70
        ///
        /// Musashi: reset
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E70, Mnemonic = "RESET", Cpu = CpuLevel.M68000, BaseCycles = 132)]
        internal static void OpRESET(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            // Signal RESET on the bus — set flag for external adapter to handle.
            // The adapter checks ResetPending after ExecuteOneSafe() and fires its
            // OnReset event (e.g., Sun2 disables interrupts, Mac resets VIA).
            cpu.ResetPending = 1;
#if CYCLE_ACCURATE
            cpu.Cycles += 132;
#endif
        }
