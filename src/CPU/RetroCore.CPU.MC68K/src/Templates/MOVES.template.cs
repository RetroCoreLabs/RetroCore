// @MNEMONIC: MOVES
// @TYPE: Direct
//
// Direct template for MOVES instruction (Move Address Space)
// 68010+ only — privileged instruction

// @SECTION: BODY

        /// <summary>
        /// MOVES — Move Address Space.
        /// Moves data between a general register (Dn/An) and memory using
        /// an alternate function code (SFC for reads, DFC for writes).
        /// Privileged — supervisor mode only.
        /// No condition codes affected.
        ///
        /// The FunctionCodeOverride field in CpuState is set before the memory access
        /// so MemoryAccess methods use the SFC/DFC value instead of auto-computed FC.
        /// The bus sees cpu.FunctionCode as the FC2:FC0 value on the address bus:
        ///   1 = User Data Space
        ///   2 = User Program Space
        ///   3 = Reserved/IO Data Space (Sun-2 uses this for CPU-layer device access)
        ///   5 = Supervisor Data Space
        ///   6 = Supervisor Program Space
        ///   7 = CPU Space (interrupt acknowledge, breakpoint acknowledge)
        ///
        /// After the access completes, FunctionCodeOverride is reset to 0.
        ///
        /// Extension word format:
        ///   Bit 15    = A/D (0=Dn, 1=An)
        ///   Bits 14:12 = register number
        ///   Bit 11    = direction (0=ea→Rn, 1=Rn→ea)
        ///   Bits 10:0  = reserved (should be 0)
        ///
        /// Opcode format:
        ///   Bits 7:6 = size (00=byte, 01=word, 10=long)
        ///   Bits 5:0 = EA mode/register
        ///
        /// Encoding: 0000 1110 ssMMM RRR (mask 0xFFC0 per size)
        ///   0x0E00 = byte, 0x0E40 = word, 0x0E80 = long
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0E00, Mnemonic = "MOVES", Cpu = CpuLevel.M68010, BaseCycles = 4, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0E40, Mnemonic = "MOVES", Cpu = CpuLevel.M68010, BaseCycles = 4, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0E80, Mnemonic = "MOVES", Cpu = CpuLevel.M68010, BaseCycles = 4, SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpMOVES(ref CpuState cpu, ushort opcode)
        {
            // Must be in supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            // Read extension word
            ushort extWord = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = extWord;
            bool isAddrReg = (extWord & 0x8000) != 0;
            int regNum = (extWord >> 12) & 7;
            bool toEA = (extWord & 0x0800) != 0;

            // Decode size from opcode bits 7:6
            int sizeField = (opcode >> 6) & 3;
            OperationSize size;
            switch (sizeField)
            {
                case 0: size = OperationSize.Byte; break;
                case 1: size = OperationSize.Word; break;
                case 2: size = OperationSize.Long; break;
                default: size = OperationSize.Word; break;
            }

            AddressingMode mode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // CRITICAL: Calculate EA address FIRST while FunctionCodeOverride is 0.
            // EADecoder.CalcEA may call MemoryAccess.FetchWord for extension words
            // (displacement, index, absolute address). FetchWord checks FunctionCodeOverride
            // and would use DFC/SFC instead of program space FC if it were already set.
            // This would read extension words from the wrong address space (e.g., FC=3
            // reads MMU registers instead of the instruction stream in ROM).
            uint addr = EADecoder.CalcEA(ref cpu, mode, eaReg, size);

            if (toEA)
            {
                // Rn → <ea>: read register, then write to memory with DFC override
                uint value;
                if (isAddrReg)
                {
                    value = RegisterAccess.ReadA(ref cpu, regNum);
                }
                else
                {
                    value = RegisterAccess.ReadD(ref cpu, regNum);
                }

                cpu.FunctionCodeOverride = MovesFunctionCode(ref cpu, cpu.DFC);
                cpu.HasFunctionCodeOverride = 1;
                MemoryAccess.WriteSized(ref cpu, addr, value, size);
                cpu.HasFunctionCodeOverride = 0;
            }
            else
            {
                // <ea> → Rn: read from memory with SFC override, then store to register
                cpu.FunctionCodeOverride = MovesFunctionCode(ref cpu, cpu.SFC);
                cpu.HasFunctionCodeOverride = 1;
                uint value = MemoryAccess.ReadSized(ref cpu, addr, size);
                cpu.HasFunctionCodeOverride = 0;

                if (isAddrReg)
                {
                    // Address register: sign-extend to 32 bits
                    switch (size)
                    {
                        case OperationSize.Byte:
                            value = (uint)(int)(sbyte)(byte)value;
                            break;
                        case OperationSize.Word:
                            value = (uint)(int)(short)(ushort)value;
                            break;
                    }
                    RegisterAccess.WriteA(ref cpu, regNum, value);
                }
                else
                {
                    RegisterAccess.WriteD(ref cpu, regNum, value, size);
                }
            }

            cpu.Cycles += 4;
            EACycles.Add(ref cpu, mode, eaReg, size);
        }

        // A 68040 and a 68060 have one address space for program and data: MOVES to program space is an access to data
        // (M68040 User's Manual, table 3-2).
        private static int MovesFunctionCode(ref CpuState cpu, uint functionCode)
            => (int)(cpu.Is040Plus != 0 && (functionCode & 3) == 2 ? functionCode - 1 : functionCode);
