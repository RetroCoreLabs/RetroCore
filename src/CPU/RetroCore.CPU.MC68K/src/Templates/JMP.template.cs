// @MNEMONIC: JMP
// @TYPE: Direct
//
// Direct template for JMP instruction(s)

// @SECTION: BODY

        /// <summary>
        /// JMP — Jump.
        /// Sets PC to the effective address. Control addressing modes only.
        /// No flags affected.
        ///
        /// Encoding: 0100 1110 11 mmmrrr
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4EC0, Mnemonic = "JMP", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Control)]
        internal static void OpJMP(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            uint ea = EADecoder.CalcEA(ref cpu, mode, reg, OperationSize.Long);
            cpu.PC = ea;

            // Cycle counts depend on addressing mode
#if CYCLE_ACCURATE
            switch (mode)
            {
                case AddressingMode.AddrRegIndirect: cpu.Cycles += 8; break;   // (An)
                case AddressingMode.Displacement: cpu.Cycles += 10; break;     // (d16,An)
                case AddressingMode.Index: cpu.Cycles += 14; break;            // (d8,An,Xn)
                case AddressingMode.Extended:
                    switch (EADecoder.GetExtendedMode(reg))
                    {
                        case ExtendedMode.AbsoluteShort: cpu.Cycles += 10; break;
                        case ExtendedMode.AbsoluteLong: cpu.Cycles += 12; break;
                        case ExtendedMode.PCDisplacement: cpu.Cycles += 10; break;
                        case ExtendedMode.PCIndex: cpu.Cycles += 14; break;
                    }
                    break;
                default: cpu.Cycles += 4; break;
            }
#endif
        }

        /// <summary>
        /// JSR — Jump to Subroutine.
        /// Computes EA, pushes return address to stack, then sets PC to EA.
        /// Control addressing modes only. No flags affected.
        ///
        /// Encoding: 0100 1110 10 mmmrrr
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4E80, Mnemonic = "JSR", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.Control)]
        internal static void OpJSR(ref CpuState cpu, ushort opcode)
        {
            cpu.FlowChangeFlag = 1;
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            // Compute EA first — important: must happen before push
            // (in case EA uses A7)
            uint ea = EADecoder.CalcEA(ref cpu, mode, reg, OperationSize.Long);

            // Capture call-site information for the call-stack tracker. The
            // 68K stores no JSR opcode byte distance to back-solve from, so
            // PPC (set by ExecuteOne before fetch) is the canonical caller-PC.
            uint callerPc = cpu.PPC;
            uint returnPc = cpu.PC;

            // Push return address (current PC, which points past the full instruction)
            PushLong(ref cpu, cpu.PC);

            // Jump to effective address
            cpu.PC = ea;

            // Call-stack hook — null-check when no debugger / tracker attached.
            cpu.Owner?.CallStack?.OnCall(callerPc, ea, returnPc);

            // Cycle counts depend on addressing mode
#if CYCLE_ACCURATE
            switch (mode)
            {
                case AddressingMode.AddrRegIndirect: cpu.Cycles += 16; break;
                case AddressingMode.Displacement: cpu.Cycles += 18; break;
                case AddressingMode.Index: cpu.Cycles += 22; break;
                case AddressingMode.Extended:
                    switch (EADecoder.GetExtendedMode(reg))
                    {
                        case ExtendedMode.AbsoluteShort: cpu.Cycles += 18; break;
                        case ExtendedMode.AbsoluteLong: cpu.Cycles += 20; break;
                        case ExtendedMode.PCDisplacement: cpu.Cycles += 18; break;
                        case ExtendedMode.PCIndex: cpu.Cycles += 22; break;
                    }
                    break;
                default: cpu.Cycles += 12; break;
            }
#endif
        }
