// @MNEMONIC: LEA
// @TYPE: Direct
//
// Direct template for LEA instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// LEA — Load Effective Address.
        /// Loads the effective address into an address register.
        /// No flags are affected.
        ///
        /// Encoding: 0100 rrr1 11XX XMMM
        ///   rrr = destination address register
        ///   XXX = EA register
        ///   MMM = EA mode (control modes only)
        ///
        /// Musashi: lea 32 . . 0100...111...... (mask 0xF1C0, match 0x41C0)
        /// Valid EA: A..DXWLdx. (control addressing modes: indirect, displacement, index, abs, PC)
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x41C0, Mnemonic = "LEA", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Control)]
        internal static void OpLEA(ref CpuState cpu, ushort opcode)
        {
            int dstReg = (opcode >> 9) & 7;
            AddressingMode mode = EADecoder.GetMode(opcode);
            int srcReg = EADecoder.GetRegister(opcode);

            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, srcReg, OperationSize.Long);
            RegisterAccess.WriteA(ref cpu, dstReg, ea);

#if CYCLE_ACCURATE
            // Cycle count varies by EA mode
            switch (mode)
            {
                case AddressingMode.AddrRegIndirect:
                    cpu.Cycles += 4;
                    break;
                case AddressingMode.Displacement:
                    cpu.Cycles += 8;
                    break;
                case AddressingMode.Index:
                    cpu.Cycles += 12;
                    break;
                case AddressingMode.Extended:
                    {
                        ExtendedMode ext = (ExtendedMode)srcReg;
                        switch (ext)
                        {
                            case ExtendedMode.AbsoluteShort:
                                cpu.Cycles += 8;
                                break;
                            case ExtendedMode.AbsoluteLong:
                                cpu.Cycles += 12;
                                break;
                            case ExtendedMode.PCDisplacement:
                                cpu.Cycles += 8;
                                break;
                            case ExtendedMode.PCIndex:
                                cpu.Cycles += 12;
                                break;
                            default:
                                cpu.Cycles += 4;
                                break;
                        }
                    }
                    break;
                default:
                    cpu.Cycles += 4;
                    break;
            }
#endif
        }
