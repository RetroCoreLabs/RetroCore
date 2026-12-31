// @MNEMONIC: TST
// @TYPE: Direct
//
// Direct template for TST instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// TST — Test an Operand.
        /// Compares operand against zero: sets N and Z, clears V and C. X unchanged.
        /// Read-only — does not modify the operand.
        ///
        /// Encoding: 0100 1010 ss mmm MMM
        ///   ss = size (00=byte, 01=word, 10=long)
        ///
        /// 68000: DataAlterable only (no An, no PC-relative, no immediate)
        /// 68020+: An allowed for word/long, plus PC-relative and immediate
        ///
        /// Musashi: tst 8/16/32
        /// </summary>
        // 68000: DataAlterable only (no An, no PC-relative, no immediate)
        [Opcode(Mask = 0xFFC0, Match = 0x4A00, Mnemonic = "TST", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4A40, Mnemonic = "TST", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4A80, Mnemonic = "TST", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        // 68020+: Extended EA modes — byte gets Data (no An for byte), word/long get All (including An)
        [Opcode(Mask = 0xFFC0, Match = 0x4A00, Mnemonic = "TST", Cpu = CpuLevel.M68020, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xFFC0, Match = 0x4A40, Mnemonic = "TST", Cpu = CpuLevel.M68020, BaseCycles = 4, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xFFC0, Match = 0x4A80, Mnemonic = "TST", Cpu = CpuLevel.M68020, BaseCycles = 4, SourceEA = ValidEA.All)]
        internal static void OpTST(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // Read operand (adds EA cycle cost via ReadEA)
            uint value = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);

            // Set flags: N, Z from result; V=0, C=0; X unchanged
            FlagHelpers.SetFlagsLogic(ref cpu, value, size);

            // Base cycles (EA cost already added by ReadEA)
#if CYCLE_ACCURATE
            cpu.Cycles += 4;
#endif
        }
