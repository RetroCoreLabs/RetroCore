// @MNEMONIC: EXG
// @TYPE: Direct
//
// Direct template for EXG instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// EXG — Exchange Registers.
        /// Exchanges the contents of two registers. No flags affected.
        ///
        /// Encoding: 1100 xxx1 OOOO Oyyy
        ///   xxx = register Rx
        ///   yyy = register Ry
        ///   OOOOO = opmode:
        ///     01000 (0x08) = Data-Data exchange
        ///     01001 (0x09) = Address-Address exchange
        ///     10001 (0x11) = Data-Address exchange
        ///
        /// Musashi:
        ///   exg 32 dd . 1100...101000... (mask 0xF1F8, match 0xC140)
        ///   exg 32 aa . 1100...101001... (mask 0xF1F8, match 0xC148)
        ///   exg 32 da . 1100...110001... (mask 0xF1F8, match 0xC188)
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0xC140, Mnemonic = "EXG", Cpu = CpuLevel.M68000, BaseCycles = 6)]
        internal static void OpEXG_DD(ref CpuState cpu, ushort opcode)
        {
            int rx = (opcode >> 9) & 7;
            int ry = opcode & 7;

            uint tmp = RegisterAccess.ReadD(ref cpu, rx);
            RegisterAccess.WriteD(ref cpu, rx, RegisterAccess.ReadD(ref cpu, ry), OperationSize.Long);
            RegisterAccess.WriteD(ref cpu, ry, tmp, OperationSize.Long);

#if CYCLE_ACCURATE
            cpu.Cycles += 6;
#endif
        }

        [Opcode(Mask = 0xF1F8, Match = 0xC148, Mnemonic = "EXG", Cpu = CpuLevel.M68000, BaseCycles = 6)]
        internal static void OpEXG_AA(ref CpuState cpu, ushort opcode)
        {
            int rx = (opcode >> 9) & 7;
            int ry = opcode & 7;

            uint tmp = RegisterAccess.ReadA(ref cpu, rx);
            RegisterAccess.WriteA(ref cpu, rx, RegisterAccess.ReadA(ref cpu, ry));
            RegisterAccess.WriteA(ref cpu, ry, tmp);

#if CYCLE_ACCURATE
            cpu.Cycles += 6;
#endif
        }

        [Opcode(Mask = 0xF1F8, Match = 0xC188, Mnemonic = "EXG", Cpu = CpuLevel.M68000, BaseCycles = 6)]
        internal static void OpEXG_DA(ref CpuState cpu, ushort opcode)
        {
            int rx = (opcode >> 9) & 7; // Data register
            int ry = opcode & 7;         // Address register

            uint tmp = RegisterAccess.ReadD(ref cpu, rx);
            RegisterAccess.WriteD(ref cpu, rx, RegisterAccess.ReadA(ref cpu, ry), OperationSize.Long);
            RegisterAccess.WriteA(ref cpu, ry, tmp);

#if CYCLE_ACCURATE
            cpu.Cycles += 6;
#endif
        }
