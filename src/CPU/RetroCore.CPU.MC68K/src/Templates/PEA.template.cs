// @MNEMONIC: PEA
// @TYPE: Direct
//
// Direct template for PEA instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// PEA — Push Effective Address.
        /// Computes the effective address and pushes it onto the stack.
        /// No flags are affected.
        ///
        /// Encoding: 0100 1000 01XX XMMM
        ///   XXX = EA register
        ///   MMM = EA mode (control modes only)
        ///
        /// Musashi: pea 32 . . 0100100001...... (mask 0xFFC0, match 0x4840)
        /// Valid EA: A..DXWLdx. (control addressing modes)
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4840, Mnemonic = "PEA", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.Control)]
        internal static void OpPEA(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Long);

            // Push EA onto stack (pre-decrement A7 by 4, then write)
            uint sp = RegisterAccess.ReadA(ref cpu, 7) - 4;
            RegisterAccess.WriteA(ref cpu, 7, sp);
            MemoryAccess.WriteLong(ref cpu, sp, ea);

#if CYCLE_ACCURATE
            // Cycle count varies by EA mode
            switch (mode)
            {
                case AddressingMode.AddrRegIndirect:
                    cpu.Cycles += 12;
                    break;
                case AddressingMode.Displacement:
                    cpu.Cycles += 16;
                    break;
                case AddressingMode.Index:
                    cpu.Cycles += 20;
                    break;
                case AddressingMode.Extended:
                    {
                        ExtendedMode ext = (ExtendedMode)reg;
                        switch (ext)
                        {
                            case ExtendedMode.AbsoluteShort:
                                cpu.Cycles += 16;
                                break;
                            case ExtendedMode.AbsoluteLong:
                                cpu.Cycles += 20;
                                break;
                            case ExtendedMode.PCDisplacement:
                                cpu.Cycles += 16;
                                break;
                            case ExtendedMode.PCIndex:
                                cpu.Cycles += 20;
                                break;
                            default:
                                cpu.Cycles += 12;
                                break;
                        }
                    }
                    break;
                default:
                    cpu.Cycles += 12;
                    break;
            }
#endif
        }
