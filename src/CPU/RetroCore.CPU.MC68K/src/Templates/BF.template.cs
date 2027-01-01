// @MNEMONIC: BF
// @TYPE: Direct
//
// Direct template for bitfield instructions (68020+):
// BFTST, BFEXTU, BFEXTS, BFCHG, BFCLR, BFSET, BFFFO, BFINS

// @SECTION: BODY

        // ================================================================
        // Bitfield helper: Rotate right 32-bit
        // ================================================================
        private static uint Ror32(uint val, int shift)
        {
            shift &= 31;
            return (val >> shift) | (val << (32 - shift));
        }

        private static uint Rol32(uint val, int shift)
        {
            shift &= 31;
            return (val << shift) | (val >> (32 - shift));
        }

        // ================================================================
        // Bitfield helper: decode offset and width from extension word
        // ================================================================
        private static void DecodeBitfieldParams(ref CpuState cpu, ushort ext, out int offset, out int width)
        {
            offset = (ext >> 6) & 31;
            width = ext & 31;

            // Bit 11: offset from register
            if ((ext & 0x0800) != 0)
                offset = (int)RegisterAccess.ReadD(ref cpu, offset & 7);

            // Bit 5: width from register
            if ((ext & 0x0020) != 0)
                width = (int)(RegisterAccess.ReadD(ref cpu, width & 7) & 31);

            if ((ext & 0x0820) != 0) cpu.InstructionDetail |= Mc68040Clocks.FieldFromRegister;

            // Width 0 means 32
            width = ((width - 1) & 31) + 1;
        }

        // ================================================================
        // Bitfield helper: extract field from register (wrapping)
        // ================================================================
        private static uint ExtractRegField(uint data, int offset, int width)
        {
            offset &= 31;
            uint mask = 0xFFFFFFFF << (32 - width);
            mask = Ror32(mask, offset);
            return data & mask;
        }

        // ================================================================
        // Bitfield helper: create mask positioned at offset
        // ================================================================
        private static uint MakeRegMask(int offset, int width)
        {
            offset &= 31;
            uint mask = 0xFFFFFFFF << (32 - width);
            return Ror32(mask, offset);
        }

        // ================================================================
        // Bitfield helper: set N and Z flags from extracted field
        // ================================================================
        private static void SetBitfieldFlags(ref CpuState cpu, uint data, int offset, int width)
        {
            // N flag: MSB of the field (bit at offset position)
            uint shifted = Rol32(data, offset & 31);
            cpu.NFlag = FlagHelpers.NFlag32(shifted);
            // Z flag: whether field is zero
            uint mask = MakeRegMask(offset, width);
            cpu.NotZFlag = (int)(data & mask);
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
        }

        // ================================================================
        // Bitfield helper: read field from memory (up to 5 bytes)
        // Returns the field value right-aligned.
        // Also returns adjusted ea and offset for writeback.
        // ================================================================
        private static uint ReadMemField(ref CpuState cpu, uint ea, int offset, int width,
            out uint adjustedEa, out int adjustedOffset)
        {
            // Adjust base address by byte offset (offset can be large or negative)
            int byteOffset = offset >> 3;
            adjustedOffset = offset & 7;
            // For negative offsets: C# arithmetic right shift preserves sign
            if (offset < 0)
            {
                byteOffset = (offset - 7) / 8; // Round toward negative infinity
                adjustedOffset = offset - (byteOffset * 8);
            }
            adjustedEa = (uint)((int)ea + byteOffset);
            if ((int)(adjustedEa & 3) * 8 + adjustedOffset + width > 32) cpu.InstructionDetail |= Mc68040Clocks.FieldInTwoLongs;

            // Read 4 bytes at adjusted address
            uint data = MemoryAccess.ReadLong(ref cpu, adjustedEa);

            // Shift field to upper bits
            uint field = data << adjustedOffset;

            // If field spans into 5th byte, read it
            if (adjustedOffset + width > 32)
            {
                cpu.InstructionDetail |= 1;
                byte extra = MemoryAccess.ReadByte(ref cpu, adjustedEa + 4);
                field |= (uint)extra >> (8 - adjustedOffset);
            }

            // Right-align the extracted field
            field >>= (32 - width);
            return field;
        }

        // ================================================================
        // Bitfield helper: write field back to memory
        // ================================================================
        private static void WriteMemField(ref CpuState cpu, uint ea, int offset, int width, uint fieldValue)
        {
            // Adjust base address
            int byteOffset = offset >> 3;
            int adjOffset = offset & 7;
            if (offset < 0)
            {
                byteOffset = (offset - 7) / 8;
                adjOffset = offset - (byteOffset * 8);
            }
            uint adjEa = (uint)((int)ea + byteOffset);
            if ((int)(adjEa & 3) * 8 + adjOffset + width > 32) cpu.InstructionDetail |= Mc68040Clocks.FieldInTwoLongs;

            // Position field value at the correct bit position
            uint mask = 0xFFFFFFFF << (32 - width);
            uint positioned = (fieldValue << (32 - width)) >> adjOffset;
            uint posMask = mask >> adjOffset;

            // Read existing data
            uint data = MemoryAccess.ReadLong(ref cpu, adjEa);
            data = (data & ~posMask) | (positioned & posMask);
            MemoryAccess.WriteLong(ref cpu, adjEa, data);

            // Handle 5th byte if needed
            if (adjOffset + width > 32)
            {
                cpu.InstructionDetail |= 1;
                int extraBits = adjOffset + width - 32;
                byte existing = MemoryAccess.ReadByte(ref cpu, adjEa + 4);
                uint extraMask = (uint)(0xFF << (8 - extraBits)) & 0xFF;
                uint extraVal = (fieldValue << (32 - width)) << (32 - adjOffset);
                // extraVal now has the overflow bits; we need them in the upper bits of the byte
                byte newExtra = (byte)((existing & ~extraMask) |
                    (((fieldValue << (8 - extraBits)) & 0xFF) & extraMask));
                MemoryAccess.WriteByte(ref cpu, adjEa + 4, newExtra);
            }
        }

        // ================================================================
        // BFTST — Test Bitfield
        // Read-only: flags only, no register/memory modification
        // EA: Dn, (An), (d16,An), (d8,An,Xn), (xxx).W, (xxx).L, (d16,PC), (d8,PC,Xn)
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xE8C0, Mnemonic = "BFTST", Cpu = CpuLevel.M68020, BaseCycles = 6,
            SourceEA = ValidEA.DataReg | ValidEA.Control)]
        internal static void OpBFTST(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                SetBitfieldFlags(ref cpu, data, offset, width);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                uint field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                // Set flags from field value (positioned in upper bits for N flag)
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
            }

            cpu.Cycles += 6;
        }

        // ================================================================
        // BFEXTU — Extract Bitfield Unsigned
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xE9C0, Mnemonic = "BFEXTU", Cpu = CpuLevel.M68020, BaseCycles = 8,
            SourceEA = ValidEA.DataReg | ValidEA.Control)]
        internal static void OpBFEXTU(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);
            int dn = (ext >> 12) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint field;
            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                // Rotate field to top, then shift right to zero-extend
                field = Rol32(data, offset & 31) >> (32 - width);
                // Flags from original field position
                SetBitfieldFlags(ref cpu, data, offset, width);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
            }

            RegisterAccess.WriteD(ref cpu, dn, field, OperationSize.Long);

            cpu.Cycles += 8;
        }

        // ================================================================
        // BFEXTS — Extract Bitfield Signed
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xEBC0, Mnemonic = "BFEXTS", Cpu = CpuLevel.M68020, BaseCycles = 8,
            SourceEA = ValidEA.DataReg | ValidEA.Control)]
        internal static void OpBFEXTS(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);
            int dn = (ext >> 12) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint field;
            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                SetBitfieldFlags(ref cpu, data, offset, width);
                // Rotate to upper bits, then arithmetic shift right for sign extension
                uint rotated = Rol32(data, offset & 31);
                field = (uint)((int)rotated >> (32 - width));
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                // Sign-extend: shift left to put sign bit at bit 31, then arithmetic shift right
                field = (uint)((int)(field << (32 - width)) >> (32 - width));
            }

            RegisterAccess.WriteD(ref cpu, dn, field, OperationSize.Long);

            cpu.Cycles += 8;
        }

        // ================================================================
        // BFCHG — Change (Toggle) Bitfield
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xEAC0, Mnemonic = "BFCHG", Cpu = CpuLevel.M68020, BaseCycles = 12,
            SourceEA = ValidEA.DataReg | ValidEA.ControlAlterable)]
        internal static void OpBFCHG(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                uint mask = MakeRegMask(offset, width);
                SetBitfieldFlags(ref cpu, data, offset, width);
                RegisterAccess.WriteD(ref cpu, eaReg, data ^ mask, OperationSize.Long);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                uint field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                // Toggle: XOR with all-ones
                uint toggled = field ^ (0xFFFFFFFF >> (32 - width));
                WriteMemField(ref cpu, ea, offset, width, toggled);
            }

            cpu.Cycles += 12;
        }

        // ================================================================
        // BFCLR — Clear Bitfield
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xECC0, Mnemonic = "BFCLR", Cpu = CpuLevel.M68020, BaseCycles = 12,
            SourceEA = ValidEA.DataReg | ValidEA.ControlAlterable)]
        internal static void OpBFCLR(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                uint mask = MakeRegMask(offset, width);
                SetBitfieldFlags(ref cpu, data, offset, width);
                RegisterAccess.WriteD(ref cpu, eaReg, data & ~mask, OperationSize.Long);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                uint field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                WriteMemField(ref cpu, ea, offset, width, 0);
            }

            cpu.Cycles += 12;
        }

        // ================================================================
        // BFSET — Set Bitfield
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xEEC0, Mnemonic = "BFSET", Cpu = CpuLevel.M68020, BaseCycles = 12,
            SourceEA = ValidEA.DataReg | ValidEA.ControlAlterable)]
        internal static void OpBFSET(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                uint mask = MakeRegMask(offset, width);
                SetBitfieldFlags(ref cpu, data, offset, width);
                RegisterAccess.WriteD(ref cpu, eaReg, data | mask, OperationSize.Long);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                uint field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
                uint allOnes = 0xFFFFFFFF >> (32 - width);
                WriteMemField(ref cpu, ea, offset, width, allOnes);
            }

            cpu.Cycles += 12;
        }

        // ================================================================
        // BFFFO — Find First One in Bitfield
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xEDC0, Mnemonic = "BFFFO", Cpu = CpuLevel.M68020, BaseCycles = 18,
            SourceEA = ValidEA.DataReg | ValidEA.Control)]
        internal static void OpBFFO(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);
            int dn = (ext >> 12) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint field;
            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                SetBitfieldFlags(ref cpu, data, offset, width);
                field = Rol32(data, offset & 31) >> (32 - width);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                field = ReadMemField(ref cpu, ea, offset, width, out _, out _);
                uint shifted = field << (32 - width);
                cpu.NFlag = FlagHelpers.NFlag32(shifted);
                cpu.NotZFlag = (int)field;
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;
            }

            // Find first set bit from MSB
            int result = offset;
            uint bit = 1u << (width - 1);
            for (int i = 0; i < width; i++)
            {
                if ((field & bit) != 0) break;
                result++;
                bit >>= 1;
            }

            RegisterAccess.WriteD(ref cpu, dn, (uint)result, OperationSize.Long);

            cpu.Cycles += 18;
        }

        // ================================================================
        // BFINS — Insert Bitfield
        // ================================================================
        [Opcode(Mask = 0xFFC0, Match = 0xEFC0, Mnemonic = "BFINS", Cpu = CpuLevel.M68020, BaseCycles = 10,
            SourceEA = ValidEA.DataReg | ValidEA.ControlAlterable)]
        internal static void OpBFINS(ref CpuState cpu, ushort opcode)
        {
            ushort ext = MemoryAccess.FetchWord(ref cpu);
            DecodeBitfieldParams(ref cpu, ext, out int offset, out int width);
            int dn = (ext >> 12) & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint insert = RegisterAccess.ReadD(ref cpu, dn);
            // Truncate insert value to width bits and position at upper bits for flag testing
            uint truncated = (insert << (32 - width)) & 0xFFFFFFFF;
            cpu.NFlag = FlagHelpers.NFlag32(truncated);
            cpu.NotZFlag = (int)truncated;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            // Mask insert value to width bits
            uint masked = insert & (0xFFFFFFFF >> (32 - width));

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint data = RegisterAccess.ReadD(ref cpu, eaReg);
                uint regMask = MakeRegMask(offset, width);
                // Position insert value at offset
                uint positioned = Ror32(masked << (32 - width), offset & 31);
                RegisterAccess.WriteD(ref cpu, eaReg, (data & ~regMask) | positioned, OperationSize.Long);
            }
            else
            {
                uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Byte);
                WriteMemField(ref cpu, ea, offset, width, masked);
            }

            cpu.Cycles += 10;
        }
