// @MNEMONIC: CLR
// @TYPE: Direct
//
// Direct template for CLR instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// CLR — Clear Operand.
        /// Sets the destination to zero.
        /// Flags: N cleared, Z set, V cleared, C cleared. X unchanged.
        ///
        /// Encoding: 0100 0010 ssXX XMMM
        ///   ss  = size (00=byte, 01=word, 10=long)
        ///   XXX = EA register
        ///   MMM = EA mode
        ///
        /// Musashi masks:
        ///   Byte d: 0100 0010 0000 0xxx  (0x4200, mask 0xFFF8)
        ///   Byte m: 0100 0010 00xx xxxx  (0x4200, mask 0xFFC0)
        ///   Word d: 0100 0010 0100 0xxx  (0x4240, mask 0xFFF8)
        ///   Word m: 0100 0010 01xx xxxx  (0x4240, mask 0xFFC0)
        ///   Long d: 0100 0010 1000 0xxx  (0x4280, mask 0xFFF8)
        ///   Long m: 0100 0010 10xx xxxx  (0x4280, mask 0xFFC0)
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4200, Mnemonic = "CLR", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        internal static void OpCLR_Byte(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            EAExecute.WriteEA(ref cpu, mode, reg, OperationSize.Byte, 0);

            cpu.NFlag = FlagHelpers.NFLAG_CLEAR;
            cpu.NotZFlag = FlagHelpers.ZFLAG_SET;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            if (mode == AddressingMode.DataRegDirect)
            {
#if CYCLE_ACCURATE
                cpu.Cycles += 4;
#endif
            }
            else
            {
                // M68000 CLR does read-before-write; WriteEA doesn't add EA cycles
#if CYCLE_ACCURATE
                EACycles.Add(ref cpu, mode, reg, OperationSize.Byte);
                cpu.Cycles += 8;
#endif
            }
        }

        [Opcode(Mask = 0xFFC0, Match = 0x4240, Mnemonic = "CLR", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        internal static void OpCLR_Word(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            EAExecute.WriteEA(ref cpu, mode, reg, OperationSize.Word, 0);

            cpu.NFlag = FlagHelpers.NFLAG_CLEAR;
            cpu.NotZFlag = FlagHelpers.ZFLAG_SET;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            if (mode == AddressingMode.DataRegDirect)
            {
#if CYCLE_ACCURATE
                cpu.Cycles += 4;
#endif
            }
            else
            {
#if CYCLE_ACCURATE
                EACycles.Add(ref cpu, mode, reg, OperationSize.Word);
                cpu.Cycles += 8;
#endif
            }
        }

        [Opcode(Mask = 0xFFC0, Match = 0x4280, Mnemonic = "CLR", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpCLR_Long(ref CpuState cpu, ushort opcode)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            EAExecute.WriteEA(ref cpu, mode, reg, OperationSize.Long, 0);

            cpu.NFlag = FlagHelpers.NFLAG_CLEAR;
            cpu.NotZFlag = FlagHelpers.ZFLAG_SET;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            if (mode == AddressingMode.DataRegDirect)
            {
#if CYCLE_ACCURATE
                cpu.Cycles += 6;
#endif
            }
            else
            {
#if CYCLE_ACCURATE
                EACycles.Add(ref cpu, mode, reg, OperationSize.Long);
                cpu.Cycles += 12;
#endif
            }
        }
