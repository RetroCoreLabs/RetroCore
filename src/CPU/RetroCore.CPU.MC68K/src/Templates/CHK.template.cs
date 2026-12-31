// @MNEMONIC: CHK
// @TYPE: Direct
//
// Direct template for CHK instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// CHK — Check Register Against Bounds.
        /// If Dn is less than 0 or Dn is greater than bound, trap CHK exception.
        /// Flags: N set if Dn negative; Z, V, C set per undocumented behavior (Musashi).
        ///
        /// Encoding: 0100 rrr 110 mmm MMM (word, 68000)
        ///   rrr = data register to check
        ///   mmm MMM = EA of upper bound
        ///
        /// Musashi: chk 16
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x4180, Mnemonic = "CHK", Cpu = CpuLevel.M68000, BaseCycles = 10, SourceEA = ValidEA.Data)]
        internal static void OpCHK_Word(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            int src = (short)(ushort)(RegisterAccess.ReadD(ref cpu, regNum) & 0xFFFF);
            int bound = (short)(ushort)(EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word) & 0xFFFF);

            // Undocumented flag behavior (Musashi)
            cpu.NotZFlag = FlagHelpers.ZFlag16((uint)src);
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            if (src >= 0 && src <= bound)
            {
#if CYCLE_ACCURATE
                cpu.Cycles += 10;
#endif
                return;
            }

            cpu.NFlag = (src < 0) ? 0x80 : 0;
            cpu.PendingTrap = TrapVector.ChkInstruction;
        }

        /// <summary>
        /// CHK.L — Check Register Against Long Bounds (68020+).
        /// If Dn (long) less than 0 or greater than long bound, trap CHK exception.
        ///
        /// Encoding: 0100 rrr 100 mmm MMM (long, 68020+)
        ///   rrr = data register to check
        ///   mmm MMM = EA of upper bound
        ///
        /// Musashi: chk 32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x4100, Mnemonic = "CHK", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.Data)]
        internal static void OpCHK_Long(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            int src = (int)RegisterAccess.ReadD(ref cpu, regNum);
            int bound = (int)EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);

            cpu.NotZFlag = (int)(uint)src;
            cpu.VFlag = FlagHelpers.VFLAG_CLEAR;
            cpu.CFlag = FlagHelpers.CFLAG_CLEAR;

            if (src >= 0 && src <= bound)
            {
#if CYCLE_ACCURATE
                cpu.Cycles += 8;
#endif
                return;
            }

            cpu.NFlag = (src < 0) ? 0x80 : 0;
#if CYCLE_ACCURATE
            cpu.Cycles += 8;
#endif
            cpu.PendingTrap = TrapVector.ChkInstruction;
        }
