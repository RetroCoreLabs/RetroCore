// @MNEMONIC: PACK
// @TYPE: Direct
//
// Direct template for PACK and UNPK instructions (68020+)

// @SECTION: BODY

        /// <summary>
        /// PACK — Pack BCD, register-to-register (68020+).
        /// Dy (source word) + adjustment → packed byte in Dx.
        /// Packs two unpacked BCD digits into one packed byte.
        ///
        /// Encoding: 1000 xxx 10100 0yyy  (mask 0xF1F8, match 0x8140)
        ///   xxx = Dx (destination), yyy = Dy (source)
        /// Extension word: 16-bit signed adjustment added before packing.
        ///
        /// No condition codes affected.
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0x8140, Mnemonic = "PACK", Cpu = CpuLevel.M68020, BaseCycles = 6)]
        internal static void OpPACK_Reg(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int dx = (opcode >> 9) & 7;
            ushort adj = MemoryAccess.FetchWord(ref cpu);

            uint src = (RegisterAccess.ReadD(ref cpu, dy) & 0xFFFF) + adj;
            uint packed = ((src >> 4) & 0x00F0) | (src & 0x000F);

            // Write packed byte to low byte of Dx, preserving upper 24 bits
            uint dxVal = RegisterAccess.ReadD(ref cpu, dx);
            RegisterAccess.WriteD(ref cpu, dx, (dxVal & 0xFFFFFF00) | (packed & 0xFF), OperationSize.Long);

#if CYCLE_ACCURATE
            cpu.Cycles += 6;
#endif
        }

        /// <summary>
        /// PACK — Pack BCD, memory-to-memory (predecrement) (68020+).
        /// Reads 2 bytes from -(Ay), adds adjustment, writes 1 packed byte to -(Ax).
        ///
        /// Encoding: 1000 xxx 10100 1yyy  (mask 0xF1F8, match 0x8148)
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0x8148, Mnemonic = "PACK", Cpu = CpuLevel.M68020, BaseCycles = 13)]
        internal static void OpPACK_Mem(ref CpuState cpu, ushort opcode)
        {
            int ay = opcode & 7;
            int ax = (opcode >> 9) & 7;
            ushort adj = MemoryAccess.FetchWord(ref cpu);

            // Read word from -(Ay): decrement by 2, then read word at new address
            RegisterAccess.DecA(ref cpu, ay, OperationSize.Word);
            uint ayAddr = RegisterAccess.ReadA(ref cpu, ay);
            ushort srcWord = MemoryAccess.ReadWord(ref cpu, ayAddr);

            uint src = (uint)(srcWord + adj);
            byte packed = (byte)(((src >> 4) & 0xF0) | (src & 0x0F));

            // Write 1 byte to -(Ax)
            RegisterAccess.DecA(ref cpu, ax, OperationSize.Byte);
            MemoryAccess.WriteByte(ref cpu, RegisterAccess.ReadA(ref cpu, ax), packed);

#if CYCLE_ACCURATE
            cpu.Cycles += 13;
#endif
        }

        /// <summary>
        /// UNPK — Unpack BCD, register-to-register (68020+).
        /// Dy (source byte) → unpacked word + adjustment → Dx (low word).
        /// Separates one packed BCD byte into two unpacked digits.
        ///
        /// Encoding: 1000 xxx 11000 0yyy  (mask 0xF1F8, match 0x8180)
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0x8180, Mnemonic = "UNPK", Cpu = CpuLevel.M68020, BaseCycles = 8)]
        internal static void OpUNPK_Reg(ref CpuState cpu, ushort opcode)
        {
            int dy = opcode & 7;
            int dx = (opcode >> 9) & 7;
            ushort adj = MemoryAccess.FetchWord(ref cpu);

            uint src = RegisterAccess.ReadD(ref cpu, dy) & 0xFF;
            uint unpacked = (((src << 4) & 0x0F00) | (src & 0x000F)) + adj;

            // Write unpacked word to low word of Dx, preserving upper 16 bits
            uint dxVal = RegisterAccess.ReadD(ref cpu, dx);
            RegisterAccess.WriteD(ref cpu, dx, (dxVal & 0xFFFF0000) | (unpacked & 0xFFFF), OperationSize.Long);

#if CYCLE_ACCURATE
            cpu.Cycles += 8;
#endif
        }

        /// <summary>
        /// UNPK — Unpack BCD, memory-to-memory (predecrement) (68020+).
        /// Reads 1 byte from -(Ay), unpacks + adjustment, writes 2 bytes to -(Ax).
        ///
        /// Encoding: 1000 xxx 11000 1yyy  (mask 0xF1F8, match 0x8188)
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0x8188, Mnemonic = "UNPK", Cpu = CpuLevel.M68020, BaseCycles = 13)]
        internal static void OpUNPK_Mem(ref CpuState cpu, ushort opcode)
        {
            int ay = opcode & 7;
            int ax = (opcode >> 9) & 7;
            ushort adj = MemoryAccess.FetchWord(ref cpu);

            // Read 1 byte from -(Ay)
            RegisterAccess.DecA(ref cpu, ay, OperationSize.Byte);
            byte src = MemoryAccess.ReadByte(ref cpu, RegisterAccess.ReadA(ref cpu, ay));

            uint unpacked = (((uint)(src << 4) & 0x0F00) | ((uint)src & 0x000F)) + adj;

            // Write word to -(Ax): decrement by 2, then write word at new address
            RegisterAccess.DecA(ref cpu, ax, OperationSize.Word);
            uint axAddr = RegisterAccess.ReadA(ref cpu, ax);
            MemoryAccess.WriteWord(ref cpu, axAddr, (ushort)(unpacked & 0xFFFF));

#if CYCLE_ACCURATE
            cpu.Cycles += 13;
#endif
        }
