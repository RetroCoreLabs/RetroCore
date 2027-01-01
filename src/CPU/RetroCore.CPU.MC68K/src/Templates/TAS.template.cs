// @MNEMONIC: TAS
// @TYPE: Direct
//
// Direct template for TAS instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// TAS — Test and Set an Operand.
        /// Test byte operand, then set bit 7.
        /// Flags: N = bit 7 of value, Z = value, V = 0, C = 0, X unchanged.
        ///
        /// Encoding: 0100 1010 11 mmm MMM
        ///
        /// Note: Memory TAS uses an indivisible read-modify-write bus cycle.
        ///
        /// Musashi: tas 8
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4AC0, Mnemonic = "TAS", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        internal static void OpTAS(ref CpuState cpu, ushort opcode)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint value = RegisterAccess.ReadD(ref cpu, eaReg) & 0xFF;

                cpu.NotZFlag = (int)value;
                cpu.NFlag = FlagHelpers.NFlag8(value);
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

                // Set bit 7
                RegisterAccess.WriteD(ref cpu, eaReg,
                    (RegisterAccess.ReadD(ref cpu, eaReg) | 0x80), OperationSize.Byte);

                cpu.Cycles += 4;
            }
            else
            {
                cpu.CacheUse = Mc68040Caches.Locked;
                uint value = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, OperationSize.Byte, out uint addr);

                cpu.NotZFlag = (int)(value & 0xFF);
                cpu.NFlag = FlagHelpers.NFlag8(value);
                cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
                cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

                // Indivisible read-modify-write: set bit 7 and write back
                EAExecute.WriteToAddr(ref cpu, addr, (value | 0x80) & 0xFF, OperationSize.Byte);

                cpu.Cycles += 14;
            }
        }
