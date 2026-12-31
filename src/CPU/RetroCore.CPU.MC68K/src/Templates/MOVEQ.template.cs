// @MNEMONIC: MOVEQ
// @TYPE: Direct
//
// Direct template for MOVEQ instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// MOVEQ — Move Quick.
        /// Sign-extends 8-bit immediate data (from opcode bits 7-0) to 32 bits
        /// and stores in data register (opcode bits 11-9).
        /// Flags: N and Z set from result; V and C cleared; X unchanged.
        /// Opcode: 0111 rrr0 dddddddd (r=register, d=data)
        /// Musashi: moveq 32 . . 0111...0........
        /// </summary>
        [Opcode(Mask = 0xF100, Match = 0x7000, Mnemonic = "MOVEQ", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        internal static void OpMOVEQ(ref CpuState cpu, ushort opcode)
        {
            // Extract register (bits 11-9) and immediate data (bits 7-0)
            int reg = (opcode >> 9) & 7;
            uint data = FlagHelpers.SignExtend8((uint)(opcode & 0xFF));

            // Write to data register (full 32-bit replacement)
            RegisterAccess.WriteD(ref cpu, reg, data, OperationSize.Long);

            // Set flags: N, Z from result; V, C cleared
            cpu.NFlag = FlagHelpers.NFlag32(data);
            cpu.NotZFlag = (int)data;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
