// @MNEMONIC: RTD
// @TYPE: Direct
//
// Direct template for RTD instruction (Return and Deallocate)
// 68010+ only

// @SECTION: BODY

        /// <summary>
        /// RTD — Return and Deallocate.
        /// Pops return address from stack, then adds sign-extended 16-bit
        /// displacement to the stack pointer.
        /// No condition codes affected.
        ///
        /// Operation: (SP) → PC; SP + 4 + d16 → SP
        ///
        /// Encoding: 0100 1110 0111 0100 = 0x4E74
        /// Followed by 16-bit displacement word.
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x4E74, Mnemonic = "RTD", Cpu = CpuLevel.M68010, BaseCycles = 16)]
        internal static void OpRTD(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            // Read displacement before popping (it follows the opcode)
            short displacement = (short)MemoryAccess.FetchWord(ref cpu);

            // Pop return address
            cpu.PC = PopLong(ref cpu);
            cpu.Owner?.CallStack?.OnReturn(cpu.PC);

            // Add sign-extended displacement to SP
            uint sp = RegisterAccess.ReadA(ref cpu, 7);
            sp = (uint)((int)sp + displacement);
            RegisterAccess.WriteA(ref cpu, 7, sp);

#if CYCLE_ACCURATE
            cpu.Cycles += 16;
#endif
        }
