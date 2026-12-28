// @MNEMONIC: CHK2
// @TYPE: Direct
//
// Direct template for CHK2/CMP2 instruction (68020+)

// @SECTION: BODY

        /// <summary>
        /// CHK2/CMP2 — Check/Compare Register Against Bounds (68020+).
        /// Reads lower and upper bounds from EA, compares register value.
        /// CMP2: Sets C if out of bounds, Z if equal to either bound.
        /// CHK2: Same flags, plus generates CHK exception (vector 6) if out of bounds.
        ///
        /// Byte: 0000 0000 11mm mMMM  (mask 0xFFC0, match 0x00C0)
        /// Word: 0000 0010 11mm mMMM  (mask 0xFFC0, match 0x02C0)
        /// Long: 0000 0100 11mm mMMM  (mask 0xFFC0, match 0x04C0)
        ///
        /// Extension word:
        ///   Bits 15:12 = register (0-7=D0-D7, 8-15=A0-A7)
        ///   Bit 11     = 1=CHK2 (trap on out-of-bounds), 0=CMP2 (flags only)
        ///
        /// EA: Control addressing modes (not Dn, An, post-inc, pre-dec, immediate)
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x00C0, Mnemonic = "CHK2", Cpu = CpuLevel.M68020, BaseCycles = 18,
            SourceEA = ValidEA.Control)]
        internal static void OpCHK2_Byte(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = ext;
            int regIdx = (ext >> 12) & 0xF;
            bool isChk2 = (ext & 0x0800) != 0;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);

            // Read bounds: lower at EA, upper at EA+1
            uint lower = MemoryAccess.ReadByte(ref cpu, ea);
            uint upper = MemoryAccess.ReadByte(ref cpu, ea + 1);

            // Get compare value from register (byte-sized)
            uint compare;
            if (regIdx < 8)
                compare = RegisterAccess.ReadD(ref cpu, regIdx) & 0xFF;
            else
                compare = RegisterAccess.ReadA(ref cpu, regIdx - 8) & 0xFF;

            // Z: set if value equals either bound
            bool equalsLower = (compare == lower);
            bool equalsUpper = (compare == upper);
            cpu.NotZFlag = (equalsLower || equalsUpper) ? 0 : 1;

            // C: set if out of bounds (unsigned comparison).
            // Per Motorola PRM: if lower <= upper, in-bounds = [lower, upper].
            // If lower > upper, range wraps: in-bounds = [lower, MAX] ∪ [0, upper].
            bool outOfBounds;
            if (lower <= upper)
                outOfBounds = (compare < lower || compare > upper);
            else
                outOfBounds = (compare < lower && compare > upper);
            cpu.CFlag = outOfBounds ? 0x100 : 0;

            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;

            if (isChk2 && outOfBounds)
            {
                cpu.PendingTrap = TrapVector.ChkInstruction;
                return;
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 18;
#endif
        }

        [Opcode(Mask = 0xFFC0, Match = 0x02C0, Mnemonic = "CHK2", Cpu = CpuLevel.M68020, BaseCycles = 18,
            SourceEA = ValidEA.Control)]
        internal static void OpCHK2_Word(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = ext;
            int regIdx = (ext >> 12) & 0xF;
            bool isChk2 = (ext & 0x0800) != 0;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Word);

            uint lower = MemoryAccess.ReadWord(ref cpu, ea);
            uint upper = MemoryAccess.ReadWord(ref cpu, ea + 2);

            uint compare;
            if (regIdx < 8)
                compare = RegisterAccess.ReadD(ref cpu, regIdx) & 0xFFFF;
            else
                compare = RegisterAccess.ReadA(ref cpu, regIdx - 8) & 0xFFFF;

            bool equalsLower = (compare == lower);
            bool equalsUpper = (compare == upper);
            cpu.NotZFlag = (equalsLower || equalsUpper) ? 0 : 1;

            bool outOfBounds;
            if (lower <= upper)
                outOfBounds = (compare < lower || compare > upper);
            else
                outOfBounds = (compare < lower && compare > upper);
            cpu.CFlag = outOfBounds ? 0x100 : 0;

            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;

            if (isChk2 && outOfBounds)
            {
                cpu.PendingTrap = TrapVector.ChkInstruction;
                return;
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 18;
#endif
        }

        [Opcode(Mask = 0xFFC0, Match = 0x04C0, Mnemonic = "CHK2", Cpu = CpuLevel.M68020, BaseCycles = 18,
            SourceEA = ValidEA.Control)]
        internal static void OpCHK2_Long(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            cpu.InstructionDetail = ext;
            int regIdx = (ext >> 12) & 0xF;
            bool isChk2 = (ext & 0x0800) != 0;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);

            uint lower = MemoryAccess.ReadLong(ref cpu, ea);
            uint upper = MemoryAccess.ReadLong(ref cpu, ea + 4);

            uint compare;
            if (regIdx < 8)
                compare = RegisterAccess.ReadD(ref cpu, regIdx);
            else
                compare = RegisterAccess.ReadA(ref cpu, regIdx - 8);

            bool equalsLower = (compare == lower);
            bool equalsUpper = (compare == upper);
            cpu.NotZFlag = (equalsLower || equalsUpper) ? 0 : 1;

            bool outOfBounds;
            if (lower <= upper)
                outOfBounds = (compare < lower || compare > upper);
            else
                outOfBounds = (compare < lower && compare > upper);
            cpu.CFlag = outOfBounds ? 0x100 : 0;

            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;

            if (isChk2 && outOfBounds)
            {
                cpu.PendingTrap = TrapVector.ChkInstruction;
                return;
            }

#if CYCLE_ACCURATE
            cpu.Cycles += 18;
#endif
        }
