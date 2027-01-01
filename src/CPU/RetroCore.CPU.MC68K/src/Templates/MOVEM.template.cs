// @MNEMONIC: MOVEM
// @TYPE: Direct
//
// Direct template for MOVEM instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MOVEM — Move Multiple Registers.
        /// Transfers multiple registers to/from memory. The register list is a 16-bit mask
        /// following the opcode word.
        ///
        /// Encoding: 0100 1d00 1sXX XMMM  (register list follows as extension word)
        ///   d = direction: 0=register-to-memory, 1=memory-to-register
        ///   s = size: 0=word, 1=long
        ///   XXX = EA register
        ///   MMM = EA mode
        ///
        /// Register list bit order (normal): D0 D1 D2 D3 D4 D5 D6 D7 A0 A1 A2 A3 A4 A5 A6 A7
        /// Register list bit order (pre-dec): A7 A6 A5 A4 A3 A2 A1 A0 D7 D6 D5 D4 D3 D2 D1 D0
        ///
        /// Musashi masks:
        ///   Word reg-to-mem pd: 0100100010100... (mask 0xFFF8, match 0x48A0)
        ///   Word reg-to-mem:    0100100010...... (mask 0xFFC0, match 0x4880)
        ///   Long reg-to-mem pd: 0100100011100... (mask 0xFFF8, match 0x48E0)
        ///   Long reg-to-mem:    0100100011...... (mask 0xFFC0, match 0x48C0)
        ///   Word mem-to-reg pi: 0100110010011... (mask 0xFFF8, match 0x4C98)
        ///   Word mem-to-reg:    0100110010...... (mask 0xFFC0, match 0x4C80)
        ///   Long mem-to-reg pi: 0100110011011... (mask 0xFFF8, match 0x4CD8)
        ///   Long mem-to-reg:    0100110011...... (mask 0xFFC0, match 0x4CC0)
        ///
        /// NOTE: The EXT.W (0x4880) and EXT.L (0x48C0) instructions share the same
        /// upper bits but have mask 0xFFF8 (more specific), so they win for
        /// opcodes where bits 5-3 = 000 (DataRegDirect mode).
        /// Similarly SWAP (0x4840/0xFFF8) wins over PEA (0x4840/0xFFC0).
        /// </summary>

        // ===== Register-to-Memory (direction=0) =====

        // Word, pre-decrement (reversed register order)
        [Opcode(Mask = 0xFFF8, Match = 0x48A0, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 8)]
        internal static void OpMOVEM_Word_RegToMem_PD(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            ushort regList = MemoryAccess.FetchWord(ref cpu);
            uint ea = RegisterAccess.ReadA(ref cpu, reg);
            int count = 0;

            // Pre-decrement: reversed register order (bit 0 = A7, bit 15 = D0)
            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    ea -= 2;
                    uint val = ReadRegDA(ref cpu, 15 - i);
                    MemoryAccess.WriteWord(ref cpu, ea, (ushort)(val & 0xFFFF));
                    count++;
                }
            }
            RegisterAccess.WriteA(ref cpu, reg, ea);

            cpu.Cycles += 8 + count * 4;
            cpu.InstructionDetail = RegistersMoved(count, regList & 0xFF);
        }

        // Word, register-to-memory (normal addressing modes)
        [Opcode(Mask = 0xFFC0, Match = 0x4880, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.ControlAlterable)]
        internal static void OpMOVEM_Word_RegToMem(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            ushort regList = MemoryAccess.FetchWord(ref cpu);

            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Word);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    uint val = ReadRegDA(ref cpu, i);
                    MemoryAccess.WriteWord(ref cpu, ea, (ushort)(val & 0xFFFF));
                    ea += 2;
                    count++;
                }
            }

            // EA address calculation overhead: displacement/index/absolute add extra cycles
            int eaOverhead = EACycles.GetCycles(mode, reg, OperationSize.Word) - 4;
            cpu.Cycles += 8 + eaOverhead + count * 4;
            cpu.InstructionDetail = RegistersMoved(count, regList >> 8);
        }

        // Long, pre-decrement (reversed register order)
        [Opcode(Mask = 0xFFF8, Match = 0x48E0, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 8)]
        internal static void OpMOVEM_Long_RegToMem_PD(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            ushort regList = MemoryAccess.FetchWord(ref cpu);
            uint ea = RegisterAccess.ReadA(ref cpu, reg);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    ea -= 4;
                    uint val = ReadRegDA(ref cpu, 15 - i);
                    MemoryAccess.WriteLong(ref cpu, ea, val);
                    count++;
                }
            }
            RegisterAccess.WriteA(ref cpu, reg, ea);

            cpu.Cycles += 8 + count * 8;
            cpu.InstructionDetail = RegistersMoved(count, regList & 0xFF);
        }

        // Long, register-to-memory (normal addressing modes)
        [Opcode(Mask = 0xFFC0, Match = 0x48C0, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.ControlAlterable)]
        internal static void OpMOVEM_Long_RegToMem(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            ushort regList = MemoryAccess.FetchWord(ref cpu);

            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Long);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    uint val = ReadRegDA(ref cpu, i);
                    MemoryAccess.WriteLong(ref cpu, ea, val);
                    ea += 4;
                    count++;
                }
            }

            // EA address calculation overhead (same as word — address calc is size-independent)
            int eaOverhead = EACycles.GetCycles(mode, reg, OperationSize.Word) - 4;
            cpu.Cycles += 8 + eaOverhead + count * 8;
            cpu.InstructionDetail = RegistersMoved(count, regList >> 8);
        }

        // ===== Memory-to-Register (direction=1) =====

        // Word, post-increment
        [Opcode(Mask = 0xFFF8, Match = 0x4C98, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 12)]
        internal static void OpMOVEM_Word_MemToReg_PI(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            ushort regList = MemoryAccess.FetchWord(ref cpu);
            uint ea = RegisterAccess.ReadA(ref cpu, reg);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    uint val = FlagHelpers.SignExtend16(MemoryAccess.ReadWord(ref cpu, ea));
                    MemoryAccess.WorkAfterReadOfMany(ref cpu);
                    WriteRegDA(ref cpu, i, val);
                    ea += 2;
                    count++;
                }
            }
            RegisterAccess.WriteA(ref cpu, reg, ea);

            cpu.Cycles += 12 + count * 4;
            cpu.InstructionDetail = RegistersMoved(count, regList >> 8);
        }

        // Word, memory-to-register (normal addressing modes)
        [Opcode(Mask = 0xFFC0, Match = 0x4C80, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.Control)]
        internal static void OpMOVEM_Word_MemToReg(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            ushort regList = MemoryAccess.FetchWord(ref cpu);

            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Word);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    uint val = FlagHelpers.SignExtend16(MemoryAccess.ReadWord(ref cpu, ea));
                    MemoryAccess.WorkAfterReadOfMany(ref cpu);
                    WriteRegDA(ref cpu, i, val);
                    ea += 2;
                    count++;
                }
            }

            // EA address calculation overhead: displacement/index/absolute add extra cycles
            int eaOverhead = EACycles.GetCycles(mode, reg, OperationSize.Word) - 4;
            cpu.Cycles += 12 + eaOverhead + count * 4;
            cpu.InstructionDetail = RegistersMoved(count, regList >> 8);
        }

        // Long, post-increment
        [Opcode(Mask = 0xFFF8, Match = 0x4CD8, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 12)]
        internal static void OpMOVEM_Long_MemToReg_PI(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            ushort regList = MemoryAccess.FetchWord(ref cpu);
            uint ea = RegisterAccess.ReadA(ref cpu, reg);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    uint val = MemoryAccess.ReadLong(ref cpu, ea);
                    MemoryAccess.WorkAfterReadOfMany(ref cpu);
                    WriteRegDA(ref cpu, i, val);
                    ea += 4;
                    count++;
                }
            }
            RegisterAccess.WriteA(ref cpu, reg, ea);

            cpu.Cycles += 12 + count * 8;
            cpu.InstructionDetail = RegistersMoved(count, regList >> 8);
        }

        // Long, memory-to-register (normal addressing modes)
        [Opcode(Mask = 0xFFC0, Match = 0x4CC0, Mnemonic = "MOVEM", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.Control)]
        internal static void OpMOVEM_Long_MemToReg(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            ushort regList = MemoryAccess.FetchWord(ref cpu);

            uint ea = EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Long);
            int count = 0;

            for (int i = 0; i < 16; i++)
            {
                if ((regList & (1 << i)) != 0)
                {
                    uint val = MemoryAccess.ReadLong(ref cpu, ea);
                    MemoryAccess.WorkAfterReadOfMany(ref cpu);
                    WriteRegDA(ref cpu, i, val);
                    ea += 4;
                    count++;
                }
            }

            // EA address calculation overhead (same as word — address calc is size-independent)
            int eaOverhead = EACycles.GetCycles(mode, reg, OperationSize.Word) - 4;
            cpu.Cycles += 12 + eaOverhead + count * 8;
            cpu.InstructionDetail = RegistersMoved(count, regList >> 8);
        }

        // What the tables of clocks need: the number of registers, and in bits 15-8 how many of them are address registers.
        private static uint RegistersMoved(int count, int addressRegisters)
        {
            return (uint)(count | (System.Numerics.BitOperations.PopCount((uint)addressRegisters) << 8));
        }

        // ===== Helper: read/write register by DA index (0-7=D0-D7, 8-15=A0-A7) =====

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ReadRegDA(ref CpuState cpu, int index)
        {
            if (index < 8)
                return RegisterAccess.ReadD(ref cpu, index);
            return RegisterAccess.ReadA(ref cpu, index - 8);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteRegDA(ref CpuState cpu, int index, uint value)
        {
            if (index < 8)
                RegisterAccess.WriteD(ref cpu, index, value, OperationSize.Long);
            else
                RegisterAccess.WriteA(ref cpu, index - 8, value);
        }
