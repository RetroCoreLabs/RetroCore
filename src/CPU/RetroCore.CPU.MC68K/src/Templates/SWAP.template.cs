// @MNEMONIC: SWAP
// @TYPE: Direct
//
// Direct template for SWAP instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// SWAP — Swap Register Halves.
        /// Exchanges the upper and lower 16-bit words of a data register.
        /// Flags: N and Z set from 32-bit result; V and C cleared; X unchanged.
        ///
        /// Encoding: 0100 1000 0100 0yyy
        ///   yyy = data register
        ///
        /// Musashi: swap 32 . . 0100100001000... (mask 0xFFF8, match 0x4840)
        /// NOTE: This conflicts with PEA mask 0xFFC0/0x4840, but SWAP has a more specific
        /// mask (0xFFF8 > 0xFFC0 in specificity) so the generator gives it priority.
        /// </summary>
        [Opcode(Mask = 0xFFF8, Match = 0x4840, Mnemonic = "SWAP", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpSWAP(ref CpuState cpu, ushort opcode)
        {
            int reg = opcode & 7;
            uint value = RegisterAccess.ReadD(ref cpu, reg);

            // Swap upper and lower 16-bit halves
            uint result = (value >> 16) | (value << 16);
            RegisterAccess.WriteD(ref cpu, reg, result, OperationSize.Long);

            cpu.NFlag = FlagHelpers.NFlag32(result);
            cpu.NotZFlag = (int)result;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
