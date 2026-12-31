// @MNEMONIC: BIT
// @TYPE: Direct
//
// Direct template for BIT instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// BTST — Test a Bit.
        /// Tests the specified bit of the destination and sets Z accordingly.
        /// Z = 1 if tested bit is 0, Z = 0 if tested bit is 1.
        /// No other flags affected. Destination is NOT modified.
        ///
        /// Two forms:
        ///   Dynamic: BTST Dn,EA — bit number from Dn register
        ///   Static:  BTST #n,EA — bit number from immediate extension word
        ///
        /// Data register target: bit modulo 32, long (32-bit) operation.
        /// Memory target: bit modulo 8, byte (8-bit) operation.
        ///
        /// Dynamic encoding: 0000 rrr 100 mmm RRR
        /// Static encoding:  0000 1000 00 mmm RRR + extension word
        ///
        /// Musashi cycle costs (68000):
        ///   Dynamic Dn: 6, Dynamic memory: 4 + EA
        ///   Static Dn: 10, Static memory: 8 + EA
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x0100, Mnemonic = "BTST", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xFFC0, Match = 0x0800, Mnemonic = "BTST", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.Data & ~ValidEA.Immediate)]
        internal static void OpBTST(ref CpuState cpu, ushort opcode)
        {
            bool isDynamic = (opcode & 0x0100) != 0;
            int bitNum;

            if (isDynamic)
            {
                int srcReg = (opcode >> 9) & 7;
                bitNum = (int)RegisterAccess.ReadD(ref cpu, srcReg);
            }
            else
            {
                bitNum = MemoryAccess.FetchWord(ref cpu);
            }

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                // Long (32-bit) register operation
                bitNum &= 31;
                uint regVal = RegisterAccess.ReadD(ref cpu, eaReg);
                cpu.NotZFlag = (int)(regVal & (1u << bitNum));
#if CYCLE_ACCURATE
                cpu.Cycles += isDynamic ? 6 : 10;
#endif
            }
            else
            {
                // Byte (8-bit) memory operation
                bitNum &= 7;
                uint value = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Byte);
                cpu.NotZFlag = (int)(value & (1u << bitNum));
#if CYCLE_ACCURATE
                cpu.Cycles += isDynamic ? 4 : 8;
#endif

                // Immediate destination costs 2 extra cycles (bit test of immediate value)
                if (eaMode == AddressingMode.Extended && eaReg == 4)
                {
#if CYCLE_ACCURATE
                    cpu.Cycles += 2;
#endif
                }
            }
        }

        /// <summary>
        /// BCHG — Test a Bit and Change (Toggle).
        /// Tests the specified bit (sets Z), then toggles (inverts) the bit.
        ///
        /// Dynamic encoding: 0000 rrr 101 mmm RRR
        /// Static encoding:  0000 1000 01 mmm RRR + extension word
        ///
        /// Musashi cycle costs (68000):
        ///   Dynamic Dn: 8, Dynamic memory: 8 + EA
        ///   Static Dn: 12, Static memory: 12 + EA
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x0140, Mnemonic = "BCHG", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0840, Mnemonic = "BCHG", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.DataAlterable)]
        internal static void OpBCHG(ref CpuState cpu, ushort opcode)
        {
            BitReadModifyWrite(ref cpu, opcode, BitOp.Change);
        }

        /// <summary>
        /// BCLR — Test a Bit and Clear.
        /// Tests the specified bit (sets Z), then clears the bit to 0.
        ///
        /// Dynamic encoding: 0000 rrr 110 mmm RRR
        /// Static encoding:  0000 1000 10 mmm RRR + extension word
        ///
        /// Musashi cycle costs (68000):
        ///   Dynamic Dn: 10, Dynamic memory: 8 + EA
        ///   Static Dn: 14, Static memory: 12 + EA
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x0180, Mnemonic = "BCLR", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0880, Mnemonic = "BCLR", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.DataAlterable)]
        internal static void OpBCLR(ref CpuState cpu, ushort opcode)
        {
            BitReadModifyWrite(ref cpu, opcode, BitOp.Clear);
        }

        /// <summary>
        /// BSET — Test a Bit and Set.
        /// Tests the specified bit (sets Z), then sets the bit to 1.
        ///
        /// Dynamic encoding: 0000 rrr 111 mmm RRR
        /// Static encoding:  0000 1000 11 mmm RRR + extension word
        ///
        /// Musashi cycle costs (68000):
        ///   Dynamic Dn: 8, Dynamic memory: 8 + EA
        ///   Static Dn: 12, Static memory: 12 + EA
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x01C0, Mnemonic = "BSET", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x08C0, Mnemonic = "BSET", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.DataAlterable)]
        internal static void OpBSET(ref CpuState cpu, ushort opcode)
        {
            BitReadModifyWrite(ref cpu, opcode, BitOp.Set);
        }

        /// <summary>
        /// Common helper for BCHG/BCLR/BSET (read-modify-write bit operations).
        /// </summary>
        private static void BitReadModifyWrite(ref CpuState cpu, ushort opcode, BitOp operation)
        {
            bool isDynamic = (opcode & 0x0100) != 0;
            int bitNum;

            if (isDynamic)
            {
                int srcReg = (opcode >> 9) & 7;
                bitNum = (int)RegisterAccess.ReadD(ref cpu, srcReg);
            }
            else
            {
                bitNum = MemoryAccess.FetchWord(ref cpu);
            }

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                // Long (32-bit) register operation
                bitNum &= 31;
                uint mask = 1u << bitNum;
                uint regVal = RegisterAccess.ReadD(ref cpu, eaReg);

                // Test the original bit value
                cpu.NotZFlag = (int)(regVal & mask);

                // Modify
                switch (operation)
                {
                    case BitOp.Change: regVal ^= mask; break;
                    case BitOp.Clear:  regVal &= ~mask; break;
                    case BitOp.Set:    regVal |= mask; break;
                }

                RegisterAccess.WriteD(ref cpu, eaReg, regVal, OperationSize.Long);

                // Cycle costs: BCLR Dn is 10/14, BCHG/BSET Dn is 8/12
#if CYCLE_ACCURATE
                if (operation == BitOp.Clear)
                {
                    cpu.Cycles += isDynamic ? 10 : 14;
                }
                else
                {
                    cpu.Cycles += isDynamic ? 8 : 12;
                }
#endif
            }
            else
            {
                // Byte (8-bit) memory operation — read-modify-write
                bitNum &= 7;
                uint mask = 1u << bitNum;

                // Read (adds EA cycles via ReadEAWithAddress)
                uint value = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, OperationSize.Byte, out uint address);

                // Test the original bit value
                cpu.NotZFlag = (int)(value & mask);

                // Modify
                switch (operation)
                {
                    case BitOp.Change: value ^= mask; break;
                    case BitOp.Clear:  value &= ~mask; break;
                    case BitOp.Set:    value |= mask; break;
                }

                // Write back to the same address
                MemoryAccess.WriteByte(ref cpu, address, (byte)value);

#if CYCLE_ACCURATE
                cpu.Cycles += isDynamic ? 8 : 12;
#endif
            }
        }

        private enum BitOp
        {
            Change,
            Clear,
            Set
        }
