// @MNEMONIC: EXT
// @TYPE: Direct
//
// Direct template for EXT instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// EXT — Sign Extend.
        /// EXT.W: sign-extends byte (bits 7-0) to word (bits 15-0).
        /// EXT.L: sign-extends word (bits 15-0) to long (bits 31-0).
        /// Flags: N and Z set from result; V and C cleared; X unchanged.
        ///
        /// Encoding:
        ///   EXT.W: 0100 1000 1000 0yyy  (0x4880, mask 0xFFF8)
        ///   EXT.L: 0100 1000 1100 0yyy  (0x48C0, mask 0xFFF8)
        ///
        /// Musashi:
        ///   ext 16 . . 0100100010000... (mask 0xFFF8, match 0x4880)
        ///   ext 32 . . 0100100011000... (mask 0xFFF8, match 0x48C0)
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4880, Mnemonic = "EXT", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpEXT_Word(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            uint value = RegisterAccess.ReadD(ref cpu, reg);

            // Sign-extend byte to word: keep upper 16 bits, replace lower 16 with sign-extended byte
            uint low = value & 0xFF;
            uint extended = (low & 0x80) != 0 ? (low | 0xFF00) : low;
            uint result = (value & 0xFFFF0000) | (extended & 0xFFFF);

            RegisterAccess.WriteD(ref cpu, reg, result, OperationSize.Long);

            cpu.NFlag = FlagHelpers.NFlag16(result);
            cpu.NotZFlag = (int)(result & 0xFFFF);
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        [Opcode(Mask = 0xFFF8, Match = 0x48C0, Mnemonic = "EXT", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpEXT_Long(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            uint value = RegisterAccess.ReadD(ref cpu, reg);

            // Sign-extend word to long
            uint result = FlagHelpers.SignExtend16(value);

            RegisterAccess.WriteD(ref cpu, reg, result, OperationSize.Long);

            cpu.NFlag = FlagHelpers.NFlag32(result);
            cpu.NotZFlag = (int)result;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }

        /// <summary>
        /// EXTB.L — Sign-extend byte to long (68020+ only).
        /// Takes the low byte (bits 7-0) of Dn and sign-extends it to a full 32-bit long.
        /// Flags: N and Z set from 32-bit result; V and C cleared; X unchanged.
        ///
        /// Encoding: 0100 1001 1100 0yyy  (0x49C0, mask 0xFFF8)
        ///
        /// Musashi:
        ///   extb 32 . . 0100100111000... (mask 0xFFF8, match 0x49C0)
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x49C0, Mnemonic = "EXTB", Cpu = CpuLevel.M68020, BaseCycles = 4)]
        internal static void OpEXTB_Long(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            uint value = RegisterAccess.ReadD(ref cpu, reg);

            // Sign-extend byte to long: take bits 7:0, extend sign bit (bit 7) to all 32 bits
            uint result = (uint)(sbyte)(byte)(value & 0xFF);

            RegisterAccess.WriteD(ref cpu, reg, result, OperationSize.Long);

            cpu.NFlag = FlagHelpers.NFlag32(result);
            cpu.NotZFlag = (int)result;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
