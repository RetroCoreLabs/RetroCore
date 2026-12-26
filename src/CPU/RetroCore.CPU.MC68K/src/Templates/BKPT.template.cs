// @MNEMONIC: BKPT
// @TYPE: Direct
//
// Direct template for BKPT instruction (Breakpoint)
// 68010+ only

// @SECTION: BODY

        /// <summary>
        /// BKPT — Breakpoint.
        /// On 68010: always takes illegal instruction exception after breakpoint
        /// acknowledge bus cycle.
        /// On 68020+: breakpoint acknowledge cycle may provide replacement
        /// instruction word if terminated with DSACKx/STERM.
        /// On 68040: always takes illegal instruction exception.
        ///
        /// For emulation purposes, we always take the illegal instruction exception
        /// since we don't emulate the breakpoint acknowledge bus cycle.
        ///
        /// Encoding: 0100 1000 0100 1vvv (v = vector 0-7)
        /// Opcode range: 0x4848-0x484F
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4848, Mnemonic = "BKPT", Cpu = CpuLevel.M68010, BaseCycles = 10)]
        internal static void OpBKPT(ref CpuState cpu, ushort opcode)
        {
            // Always takes illegal instruction exception in emulation
            throw new Cpu68KTrapException(TrapVector.IllegalInstruction, cpu.PC, cpu.PPC);
        }
