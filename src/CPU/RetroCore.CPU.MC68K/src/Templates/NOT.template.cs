// @MNEMONIC: NOT
// @TYPE: Direct
//
// Direct template for NOT instruction(s)

// @SECTION: BODY

        /// <summary>
        /// NOT — Logical Complement (One's Complement).
        /// ~destination -> destination.
        /// Flags: N=*, Z=*, V=0, C=0, X unchanged.
        ///
        /// Encoding: 0100 0110 ss mmm MMM
        ///   ss = size (00=byte, 01=word, 10=long)
        ///
        /// DataAlterable destination modes.
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4600, Mnemonic = "NOT", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4640, Mnemonic = "NOT", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4680, Mnemonic = "NOT", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpNOT(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint src = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = ~src & mask;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 6 : 4;
#endif
            }
            else
            {
                uint src = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = ~src & mask;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }
