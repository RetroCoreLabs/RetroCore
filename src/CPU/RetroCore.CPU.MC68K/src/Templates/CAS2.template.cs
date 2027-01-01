// @MNEMONIC: CAS2
// @TYPE: Direct
//
// Direct template for CAS2 instruction (68020+)

// @SECTION: BODY

        /// <summary>
        /// CAS2 — Compare and Swap Two (68020+).
        /// Dual compare-and-swap for atomic operations on two memory locations.
        ///
        /// Word: 0000 1100 1111 1100  (mask 0xFFFF, match 0x0CFC)
        /// Long: 0000 1110 1111 1100  (mask 0xFFFF, match 0x0EFC)
        ///
        /// Two extension words (fetched as 32-bit value):
        ///   High word (first extension): Rn1 field
        ///     Bits 15:12 = Rn1 (EA register 1 — D/A + register, points to memory)
        ///     Bits 8:6   = Du1 (update register 1)
        ///     Bits 2:0   = Dc1 (compare register 1)
        ///   Low word (second extension): Rn2 field
        ///     Bits 15:12 = Rn2 (EA register 2)
        ///     Bits 8:6   = Du2 (update register 2)
        ///     Bits 2:0   = Dc2 (compare register 2)
        ///
        /// Operation:
        ///   Read dest1 from [Rn1], compare with Dc1
        ///   If equal, read dest2 from [Rn2], compare with Dc2
        ///   If both equal, write Du1 to [Rn1] and Du2 to [Rn2]
        ///   If first not equal, Dc1 ← dest1, Dc2 ← dest2
        ///   If first equal but second not, Dc1 unchanged, Dc2 ← dest2
        ///
        /// Flags set from the last subtraction performed.
        /// </summary>
        [Opcode(Mask = 0xFFFF, Match = 0x0CFC, Mnemonic = "CAS2", Cpu = CpuLevel.M68020, BaseCycles = 12)]
        internal static void OpCAS2_Word(ref CpuState cpu, ushort opcode)
        {
            cpu.CacheUse = Mc68040Caches.Locked;
            // Fetch two extension words as a 32-bit value
            uint ext32 = MemoryAccess.FetchLong(ref cpu);
            int rn1Idx = (int)((ext32 >> 28) & 0xF);
            int du1 = (int)((ext32 >> 22) & 7);
            int dc1 = (int)((ext32 >> 16) & 7);
            int rn2Idx = (int)((ext32 >> 12) & 0xF);
            int du2 = (int)((ext32 >> 6) & 7);
            int dc2 = (int)(ext32 & 7);

            // Get addresses from Rn registers (D/A indexed by 0-15)
            uint ea1 = rn1Idx < 8 ? RegisterAccess.ReadD(ref cpu, rn1Idx) : RegisterAccess.ReadA(ref cpu, rn1Idx - 8);
            uint ea2 = rn2Idx < 8 ? RegisterAccess.ReadD(ref cpu, rn2Idx) : RegisterAccess.ReadA(ref cpu, rn2Idx - 8);

            // Read dest1 and compare with Dc1
            uint dest1 = MemoryAccess.ReadWord(ref cpu, ea1);
            uint compare1 = RegisterAccess.ReadD(ref cpu, dc1) & 0xFFFF;
            uint res1 = (dest1 - compare1) & 0xFFFF;

            cpu.NFlag = FlagHelpers.NFlag16(res1);
            cpu.NotZFlag = (int)res1;
            cpu.CFlag = dest1 < compare1 ? 0x100 : 0;
            cpu.VFlag = (int)(((compare1 ^ dest1) & (res1 ^ dest1)) >> 8);

            if (res1 == 0)
            {
                // First compare equal — check second
                uint dest2 = MemoryAccess.ReadWord(ref cpu, ea2);
                uint compare2 = RegisterAccess.ReadD(ref cpu, dc2) & 0xFFFF;
                uint res2 = (dest2 - compare2) & 0xFFFF;

                cpu.NFlag = FlagHelpers.NFlag16(res2);
                cpu.NotZFlag = (int)res2;
                cpu.CFlag = dest2 < compare2 ? 0x100 : 0;
                cpu.VFlag = (int)(((compare2 ^ dest2) & (res2 ^ dest2)) >> 8);

                if (res2 == 0)
                {
                    // Both equal — write updates
                    MemoryAccess.WriteWord(ref cpu, ea1, (ushort)(RegisterAccess.ReadD(ref cpu, du1) & 0xFFFF));
                    MemoryAccess.WriteWord(ref cpu, ea2, (ushort)(RegisterAccess.ReadD(ref cpu, du2) & 0xFFFF));
                }
                else
                {
                    // Second not equal — load Dc2 with dest2
                    RegisterAccess.WriteD(ref cpu, dc2, dest2, OperationSize.Word);
                }
            }
            else
            {
                // First not equal — load both Dc registers with memory values
                uint dest2 = MemoryAccess.ReadWord(ref cpu, ea2);
                RegisterAccess.WriteD(ref cpu, dc1, dest1, OperationSize.Word);
                RegisterAccess.WriteD(ref cpu, dc2, dest2, OperationSize.Word);
            }

            if (cpu.NotZFlag != 0) cpu.InstructionDetail = 1;       // one of the two was not equal
            cpu.Cycles += 12;
        }

        [Opcode(Mask = 0xFFFF, Match = 0x0EFC, Mnemonic = "CAS2", Cpu = CpuLevel.M68020, BaseCycles = 12)]
        internal static void OpCAS2_Long(ref CpuState cpu, ushort opcode)
        {
            cpu.CacheUse = Mc68040Caches.Locked;
            uint ext32 = MemoryAccess.FetchLong(ref cpu);
            int rn1Idx = (int)((ext32 >> 28) & 0xF);
            int du1 = (int)((ext32 >> 22) & 7);
            int dc1 = (int)((ext32 >> 16) & 7);
            int rn2Idx = (int)((ext32 >> 12) & 0xF);
            int du2 = (int)((ext32 >> 6) & 7);
            int dc2 = (int)(ext32 & 7);

            uint ea1 = rn1Idx < 8 ? RegisterAccess.ReadD(ref cpu, rn1Idx) : RegisterAccess.ReadA(ref cpu, rn1Idx - 8);
            uint ea2 = rn2Idx < 8 ? RegisterAccess.ReadD(ref cpu, rn2Idx) : RegisterAccess.ReadA(ref cpu, rn2Idx - 8);

            uint dest1 = MemoryAccess.ReadLong(ref cpu, ea1);
            uint compare1 = RegisterAccess.ReadD(ref cpu, dc1);
            uint res1 = dest1 - compare1;

            cpu.NFlag = FlagHelpers.NFlag32(res1);
            cpu.NotZFlag = (int)res1;
            cpu.CFlag = dest1 < compare1 ? 0x100 : 0;
            cpu.VFlag = (int)(((compare1 ^ dest1) & (res1 ^ dest1)) >> 24);

            if (res1 == 0)
            {
                uint dest2 = MemoryAccess.ReadLong(ref cpu, ea2);
                uint compare2 = RegisterAccess.ReadD(ref cpu, dc2);
                uint res2 = dest2 - compare2;

                cpu.NFlag = FlagHelpers.NFlag32(res2);
                cpu.NotZFlag = (int)res2;
                cpu.CFlag = dest2 < compare2 ? 0x100 : 0;
                cpu.VFlag = (int)(((compare2 ^ dest2) & (res2 ^ dest2)) >> 24);

                if (res2 == 0)
                {
                    MemoryAccess.WriteLong(ref cpu, ea1, RegisterAccess.ReadD(ref cpu, du1));
                    MemoryAccess.WriteLong(ref cpu, ea2, RegisterAccess.ReadD(ref cpu, du2));
                }
                else
                {
                    RegisterAccess.WriteD(ref cpu, dc2, dest2, OperationSize.Long);
                }
            }
            else
            {
                uint dest2 = MemoryAccess.ReadLong(ref cpu, ea2);
                RegisterAccess.WriteD(ref cpu, dc1, dest1, OperationSize.Long);
                RegisterAccess.WriteD(ref cpu, dc2, dest2, OperationSize.Long);
            }

            if (cpu.NotZFlag != 0) cpu.InstructionDetail = 1;       // one of the two was not equal
            cpu.Cycles += 12;
        }
