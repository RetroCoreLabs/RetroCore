// @MNEMONIC: NOP
// @TYPE: Direct
//
// Direct template for NOP instruction(s)

// @SECTION: BODY

        /// <summary>
        /// NOP — No Operation.
        /// Does nothing. Used for timing, alignment, or placeholder.
        /// Opcode: 0100 1110 0111 0001 = 0x4E71
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E71, Mnemonic = "NOP", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpNOP(ref CpuState cpu, ushort opcode)
        {
#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
