// @MNEMONIC: EOR
// @TYPE: Direct
//
// Direct template for EOR instruction(s)

// @SECTION: BODY

        /// <summary>
        /// EOR — Exclusive OR.
        /// Dn EOR destination -> destination.
        /// Unlike AND/OR, EOR only has register-to-EA direction (Dn is always source).
        /// Flags: N=*, Z=*, V=0, C=0, X unchanged.
        ///
        /// Encoding: 1011 rrr 1pp mmm MMM
        ///   rrr = source data register
        ///   pp  = size (00=byte, 01=word, 10=long)
        ///   mmm MMM = destination EA
        ///
        /// Destination: DataAlterable (Dn + memory alterable)
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xB100, Mnemonic = "EOR", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0xB140, Mnemonic = "EOR", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0xB180, Mnemonic = "EOR", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        internal static void OpEOR(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            uint src = RegisterAccess.ReadD(ref cpu, regNum) & mask;

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint dst = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = src ^ dst;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 8 : 4;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = src ^ dst;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }

        /// <summary>
        /// EORI — Exclusive OR Immediate.
        /// Immediate EOR destination -> destination.
        /// Flags: N=*, Z=*, V=0, C=0, X unchanged.
        ///
        /// Encoding: 0000 1010 ss mmm MMM
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0A00, Mnemonic = "EORI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0A40, Mnemonic = "EORI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0A80, Mnemonic = "EORI", Cpu = CpuLevel.M68000, BaseCycles = 16, SourceEA = ValidEA.DataAlterable)]
        internal static void OpEORI(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            // Fetch immediate FIRST
            uint src = MemoryAccess.FetchImmediate(ref cpu, size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint dst = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = src ^ dst;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 16 : 8;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = src ^ dst;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 20 : 12;
#endif
            }
        }

        /// <summary>
        /// EORI to CCR — Exclusive OR Immediate to Condition Codes.
        /// CCR EOR #imm -> CCR. Not privileged.
        ///
        /// Encoding: 0000 1010 0011 1100 = 0x0A3C
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x0A3C, Mnemonic = "EORI_CCR", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpEORI_CCR(ref CpuState cpu, ushort opcode)
        {
            uint imm = MemoryAccess.FetchImmediate(ref cpu, OperationSize.Byte);
            byte ccr = SRHelpers.GetCCR(ref cpu);
            SRHelpers.SetCCR(ref cpu, (byte)(ccr ^ imm));
#if CYCLE_ACCURATE
            cpu.Cycles += 20;
#endif
        }

        /// <summary>
        /// EORI to SR — Exclusive OR Immediate to Status Register.
        /// SR EOR #imm -> SR. Privileged.
        ///
        /// Encoding: 0000 1010 0111 1100 = 0x0A7C
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x0A7C, Mnemonic = "EORI_SR", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpEORI_SR(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            uint imm = MemoryAccess.FetchImmediate(ref cpu, OperationSize.Word);
            ushort sr = SRHelpers.GetSR(ref cpu);
            SRHelpers.SetSR(ref cpu, (ushort)(sr ^ imm));
#if CYCLE_ACCURATE
            cpu.Cycles += 20;
#endif
        }
