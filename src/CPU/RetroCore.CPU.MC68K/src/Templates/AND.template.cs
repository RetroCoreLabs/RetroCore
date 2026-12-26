// @MNEMONIC: AND
// @TYPE: Direct
//
// Direct template for AND instruction(s)

// @SECTION: BODY

        /// <summary>
        /// AND — Logical AND.
        /// EA-to-register direction: Dn AND source -> Dn
        /// Register-to-EA direction: destination AND Dn -> destination
        /// Flags: N=*, Z=*, V=0, C=0, X unchanged.
        ///
        /// Encoding: 1100 rrr Opp mmm MMM
        ///   rrr = data register
        ///   O   = direction (0=ea-to-reg, 1=reg-to-ea)
        ///   pp  = size (00=byte, 01=word, 10=long)
        ///   mmm MMM = EA
        ///
        /// EA-to-Dn: source = Data (no An); Dn-to-EA: dest = MemoryAlterable.
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xC000, Mnemonic = "AND", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xF1C0, Match = 0xC040, Mnemonic = "AND", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xF1C0, Match = 0xC080, Mnemonic = "AND", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xF1C0, Match = 0xC100, Mnemonic = "AND", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0xC140, Mnemonic = "AND", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0xC180, Mnemonic = "AND", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpAND(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            int opmode = (opcode >> 6) & 7;
            OperationSize size = (OperationSize)(opmode & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            if ((opmode & 4) == 0)
            {
                // EA-to-register: Dn AND <ea> -> Dn
                uint src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);
                uint dst = RegisterAccess.ReadD(ref cpu, regNum) & mask;
                uint res = src & dst;

                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                RegisterAccess.WriteD(ref cpu, regNum, res, size);
                // M68000: Long register/immediate source takes 8 base cycles, memory takes 6
#if CYCLE_ACCURATE
                if (size == OperationSize.Long)
                {
                    bool isRegOrImm = eaMode <= AddressingMode.AddrRegDirect ||
                                      (eaMode == AddressingMode.Extended && eaReg == (int)ExtendedMode.Immediate);
                    cpu.Cycles += isRegOrImm ? 8 : 6;
                }
                else
                {
                    cpu.Cycles += 4;
                }
#endif
            }
            else
            {
                // Register-to-EA: <ea> AND Dn -> <ea>
                uint src = RegisterAccess.ReadD(ref cpu, regNum) & mask;
                uint value = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = value & src;

                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }

        /// <summary>
        /// ANDI — AND Immediate.
        /// Immediate AND destination -> destination.
        /// Flags: N=*, Z=*, V=0, C=0, X unchanged.
        ///
        /// Encoding: 0000 0010 ss mmm MMM
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0200, Mnemonic = "ANDI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0240, Mnemonic = "ANDI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0280, Mnemonic = "ANDI", Cpu = CpuLevel.M68000, BaseCycles = 16, SourceEA = ValidEA.DataAlterable)]
        internal static void OpANDI(ref CpuState cpu, ushort opcode)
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
                uint res = src & dst;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 14 : 8;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = src & dst;
                FlagHelpers.SetFlagsLogic(ref cpu, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 20 : 12;
#endif
            }
        }

        /// <summary>
        /// ANDI to CCR — AND Immediate to Condition Codes.
        /// CCR AND #imm -> CCR. Not privileged.
        ///
        /// Encoding: 0000 0010 0011 1100 = 0x023C
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x023C, Mnemonic = "ANDI_CCR", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpANDI_CCR(ref CpuState cpu, ushort opcode)
        {
            uint imm = MemoryAccess.FetchImmediate(ref cpu, OperationSize.Byte);
            byte ccr = SRHelpers.GetCCR(ref cpu);
            SRHelpers.SetCCR(ref cpu, (byte)(ccr & imm));
#if CYCLE_ACCURATE
            cpu.Cycles += 20;
#endif
        }

        /// <summary>
        /// ANDI to SR — AND Immediate to Status Register.
        /// SR AND #imm -> SR. Privileged.
        ///
        /// Encoding: 0000 0010 0111 1100 = 0x027C
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x027C, Mnemonic = "ANDI_SR", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpANDI_SR(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                throw new Cpu68KTrapException(TrapVector.PrivilegeViolation, cpu.PC, cpu.PPC);
            }

            uint imm = MemoryAccess.FetchImmediate(ref cpu, OperationSize.Word);
            ushort sr = SRHelpers.GetSR(ref cpu);
            SRHelpers.SetSR(ref cpu, (ushort)(sr & imm));
#if CYCLE_ACCURATE
            cpu.Cycles += 20;
#endif
        }
