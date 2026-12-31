// @MNEMONIC: NEG
// @TYPE: Direct
//
// Direct template for NEG instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// NEG — Negate.
        /// 0 - destination → destination. All flags affected.
        /// V = src AND res (shifted by size).
        ///
        /// Encoding: 0100 0100 ss mmm MMM
        ///
        /// Musashi: neg 8/16/32
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4400, Mnemonic = "NEG", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4440, Mnemonic = "NEG", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4480, Mnemonic = "NEG", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpNEG(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint src = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = 0 - src;

                FlagHelpers.SetFlagsNeg(ref cpu, src, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 6 : 4;
#endif
            }
            else
            {
                uint src = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = 0 - src;

                FlagHelpers.SetFlagsNeg(ref cpu, src, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }

        /// <summary>
        /// NEGX — Negate with Extend.
        /// 0 - destination - X → destination.
        /// Z flag is OR'd for multi-precision.
        /// V = src AND res (shifted by size).
        ///
        /// Encoding: 0100 0000 ss mmm MMM
        ///
        /// Musashi: negx 8/16/32
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4000, Mnemonic = "NEGX", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4040, Mnemonic = "NEGX", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x4080, Mnemonic = "NEGX", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpNEGX(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);
            int xVal = FlagHelpers.XFlagAs1(ref cpu);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint src = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = 0 - src - (uint)xVal;

                cpu.NFlag = FlagHelpers.NFlag(res, size);
                switch (size)
                {
                    case OperationSize.Byte:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag8(res);
                        cpu.VFlag = (int)(src & res);
                        break;
                    case OperationSize.Word:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag16(res);
                        cpu.VFlag = (int)((src & res) >> 8);
                        break;
                    case OperationSize.Long:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlagSub32(src, 0, res);
                        cpu.VFlag = (int)((src & res) >> 24);
                        break;
                }

                uint masked = res & mask;
                cpu.NotZFlag |= (int)masked;
                RegisterAccess.WriteD(ref cpu, eaReg, masked, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 6 : 4;
#endif
            }
            else
            {
                uint src = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = 0 - src - (uint)xVal;

                cpu.NFlag = FlagHelpers.NFlag(res, size);
                switch (size)
                {
                    case OperationSize.Byte:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag8(res);
                        cpu.VFlag = (int)(src & res);
                        break;
                    case OperationSize.Word:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag16(res);
                        cpu.VFlag = (int)((src & res) >> 8);
                        break;
                    case OperationSize.Long:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlagSub32(src, 0, res);
                        cpu.VFlag = (int)((src & res) >> 24);
                        break;
                }

                uint masked = res & mask;
                cpu.NotZFlag |= (int)masked;
                MemoryAccess.WriteSized(ref cpu, addr, masked, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }
