// @MNEMONIC: CAS
// @TYPE: Direct
//
// Direct template for CAS instruction (68020+)

// @SECTION: BODY

        /// <summary>
        /// CAS — Compare and Swap (68020+).
        /// Compares Dc with destination EA. If equal, writes Du to EA.
        /// If not equal, loads EA value into Dc.
        ///
        /// Byte: 0000 1010 11mm mMMM  (mask 0xFFC0, match 0x0AC0)
        /// Word: 0000 1100 11mm mMMM  (mask 0xFFC0, match 0x0CC0)
        /// Long: 0000 1110 11mm mMMM  (mask 0xFFC0, match 0x0EC0)
        ///
        /// Extension word: bits 2:0 = Dc (compare), bits 8:6 = Du (update)
        ///
        /// Flags set from (dest - Dc) subtraction.
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0AC0, Mnemonic = "CAS", Cpu = CpuLevel.M68020, BaseCycles = 12,
            SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpCAS_Byte(ref CpuState cpu, ushort opcode)
        {
            cpu.CacheUse = Mc68040Caches.Locked;
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            int dc = ext & 7;
            int du = (ext >> 6) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);

            uint dest = MemoryAccess.ReadByte(ref cpu, ea);
            uint compare = RegisterAccess.ReadD(ref cpu, dc) & 0xFF;
            uint res = (dest - compare) & 0xFF;

            // Flags from (dest - compare) byte subtraction
            cpu.NFlag = FlagHelpers.NFlag8(res);
            cpu.NotZFlag = (int)res;
            cpu.CFlag = dest < compare ? 0x100 : 0;
            cpu.VFlag = (int)(((compare ^ dest) & (res ^ dest)) & 0x80);

            if (res == 0)
            {
                // Equal: write Du to memory
                uint update = RegisterAccess.ReadD(ref cpu, du) & 0xFF;
                MemoryAccess.WriteByte(ref cpu, ea, (byte)update);
            }
            else
            {
                // Not equal: load dest into Dc
                cpu.InstructionDetail = 1;
                RegisterAccess.WriteD(ref cpu, dc, dest, OperationSize.Byte);
            }

            cpu.Cycles += 12;
        }

        [Opcode(Mask = 0xFFC0, Match = 0x0CC0, Mnemonic = "CAS", Cpu = CpuLevel.M68020, BaseCycles = 12,
            SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpCAS_Word(ref CpuState cpu, ushort opcode)
        {
            cpu.CacheUse = Mc68040Caches.Locked;
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            int dc = ext & 7;
            int du = (ext >> 6) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Word);

            uint dest = MemoryAccess.ReadWord(ref cpu, ea);
            uint compare = RegisterAccess.ReadD(ref cpu, dc) & 0xFFFF;
            uint res = (dest - compare) & 0xFFFF;

            cpu.NFlag = FlagHelpers.NFlag16(res);
            cpu.NotZFlag = (int)res;
            cpu.CFlag = dest < compare ? 0x100 : 0;
            cpu.VFlag = (int)(((compare ^ dest) & (res ^ dest)) >> 8);

            if (res == 0)
            {
                uint update = RegisterAccess.ReadD(ref cpu, du) & 0xFFFF;
                MemoryAccess.WriteWord(ref cpu, ea, (ushort)update);
            }
            else
            {
                // Not equal: load dest into Dc
                cpu.InstructionDetail = 1;
                RegisterAccess.WriteD(ref cpu, dc, dest, OperationSize.Word);
            }

            cpu.Cycles += 12;
        }

        [Opcode(Mask = 0xFFC0, Match = 0x0EC0, Mnemonic = "CAS", Cpu = CpuLevel.M68020, BaseCycles = 12,
            SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpCAS_Long(ref CpuState cpu, ushort opcode)
        {
            cpu.CacheUse = Mc68040Caches.Locked;
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            int dc = ext & 7;
            int du = (ext >> 6) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);

            uint dest = MemoryAccess.ReadLong(ref cpu, ea);
            uint compare = RegisterAccess.ReadD(ref cpu, dc);
            uint res = dest - compare;

            cpu.NFlag = FlagHelpers.NFlag32(res);
            cpu.NotZFlag = (int)res;
            // For long: V = ((src^dst) & (res^dst)) >> 24, C = borrow
            cpu.VFlag = (int)(((compare ^ dest) & (res ^ dest)) >> 24);
            cpu.CFlag = dest < compare ? 0x100 : 0;

            if (res == 0)
            {
                uint update = RegisterAccess.ReadD(ref cpu, du);
                MemoryAccess.WriteLong(ref cpu, ea, update);
            }
            else
            {
                // Not equal: load dest into Dc
                cpu.InstructionDetail = 1;
                RegisterAccess.WriteD(ref cpu, dc, dest, OperationSize.Long);
            }

            cpu.Cycles += 12;
        }
