// @MNEMONIC: Scc
// @TYPE: Direct
//
// Direct template for Scc instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// Scc — Set According to Condition.
        /// If condition is true, destination byte = 0xFF; else destination byte = 0x00.
        /// No flags affected.
        ///
        /// Encoding: 0101 cccc 11 mmm rrr
        ///   cccc = condition code (0-15)
        ///   mmm rrr = EA (byte-size only)
        ///
        /// Note: DBcc (mode=001, An register) has higher mask specificity and takes
        /// priority over Scc for mode 001.
        ///
        /// Musashi: scc 8
        /// </summary>
        [Opcode(Mask = 0xF0C0, Match = 0x50C0, Mnemonic = "Scc", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        internal static void OpScc(ref CpuState cpu, ushort opcode)
        {
            int condition = (opcode >> 8) & 0xF;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            bool condTrue = ConditionCodes.Evaluate(ref cpu, condition);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                // Register destination
                if (condTrue)
                {
                    RegisterAccess.WriteD(ref cpu, eaReg, 0xFF, OperationSize.Byte);
                }
                else
                {
                    RegisterAccess.WriteD(ref cpu, eaReg, 0x00, OperationSize.Byte);
                }
#if CYCLE_ACCURATE
                if (condTrue)
                {
                    cpu.Cycles += 6; // True: 6 cycles (4 base + 2 penalty)
                }
                else
                {
                    cpu.Cycles += 4; // False: 4 cycles
                }
#endif
            }
            else
            {
                // Memory destination: add EA cost for destination write
#if CYCLE_ACCURATE
                EACycles.Add(ref cpu, eaMode, eaReg, OperationSize.Byte);
#endif
                byte value = condTrue ? (byte)0xFF : (byte)0x00;
                EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Byte, value);
#if CYCLE_ACCURATE
                cpu.Cycles += 8; // Memory: 8 cycles base
#endif
            }
        }
