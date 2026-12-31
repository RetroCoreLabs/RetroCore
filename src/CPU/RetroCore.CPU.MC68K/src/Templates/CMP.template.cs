// @MNEMONIC: CMP
// @TYPE: Direct
//
// Direct template for CMP instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// CMP — Compare.
        /// Dn - source → cc (result discarded, flags set).
        /// X flag NOT affected.
        ///
        /// Encoding: 1011 rrr 0ss mmm MMM (ss=00 byte, 01 word, 10 long)
        ///
        /// Musashi: cmp 8/16/32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xB000, Mnemonic = "CMP", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xF1C0, Match = 0xB040, Mnemonic = "CMP", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0xB080, Mnemonic = "CMP", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        internal static void OpCMP(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            uint src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);
            uint dst = RegisterAccess.ReadD(ref cpu, regNum) & mask;
            uint res = dst - src;

            FlagHelpers.SetFlagsCmp(ref cpu, src, dst, res, size);

#if CYCLE_ACCURATE
            cpu.Cycles += (size == OperationSize.Long) ? 6 : 4;
#endif
        }

        /// <summary>
        /// CMPA — Compare Address.
        /// An - source → cc. X not affected. Word sources sign-extended.
        /// Always operates as long (32-bit) comparison.
        ///
        /// Encoding: 1011 rrr O11 mmm MMM (O=0 word, O=1 long)
        ///
        /// Musashi: cmpa 16/32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xB0C0, Mnemonic = "CMPA", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0xB1C0, Mnemonic = "CMPA", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        internal static void OpCMPA(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            bool isLong = (opcode & 0x0100) != 0;

            uint src;
            if (isLong)
            {
                src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);
            }
            else
            {
                src = FlagHelpers.SignExtend16(EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word));
            }

            uint dst = RegisterAccess.ReadA(ref cpu, regNum);
            uint res = dst - src;

            // CMPA always compares as 32-bit
            FlagHelpers.SetFlagsCmp(ref cpu, src, dst, res, OperationSize.Long);

#if CYCLE_ACCURATE
            cpu.Cycles += 6;
#endif
        }

        /// <summary>
        /// CMPI — Compare Immediate.
        /// Destination - immediate → cc. X not affected.
        ///
        /// Encoding: 0000 1100 ss mmm MMM
        ///
        /// Musashi: cmpi 8/16/32
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0C00, Mnemonic = "CMPI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0C40, Mnemonic = "CMPI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0C80, Mnemonic = "CMPI", Cpu = CpuLevel.M68000, BaseCycles = 14, SourceEA = ValidEA.DataAlterable)]
        // 68020+: CMPI additionally supports PC-relative modes (d16,PC) and (d8,PC,Xn)
        [Opcode(Mask = 0xFFC0, Match = 0x0C00, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
        [Opcode(Mask = 0xFFC0, Match = 0x0C40, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 8, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
        [Opcode(Mask = 0xFFC0, Match = 0x0C80, Mnemonic = "CMPI", Cpu = CpuLevel.M68020, BaseCycles = 14, SourceEA = ValidEA.DataAlterable | ValidEA.PCDisp | ValidEA.PCIndex)]
        internal static void OpCMPI(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint src = MemoryAccess.FetchImmediate(ref cpu, size);
            uint dst = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);
            uint res = dst - src;

            FlagHelpers.SetFlagsCmp(ref cpu, src, dst, res, size);

            // CMPI.L: Dn=14, memory=12 (memory base is 2 less for long)
#if CYCLE_ACCURATE
            if (size == OperationSize.Long)
                cpu.Cycles += (eaMode == AddressingMode.DataRegDirect) ? 14 : 12;
            else
                cpu.Cycles += 8;
#endif
        }

        /// <summary>
        /// CMPM — Compare Memory.
        /// (Ay)+ - (Ax)+ → cc. Post-increment both. X not affected.
        ///
        /// Encoding: 1011 xxx 1 ss 001 yyy
        ///
        /// Musashi: cmpm 8/16/32
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0xB108, Mnemonic = "CMPM", Cpu = CpuLevel.M68000, BaseCycles = 12)]
        [Opcode(Mask = 0xF1F8, Match = 0xB148, Mnemonic = "CMPM", Cpu = CpuLevel.M68000, BaseCycles = 12)]
        [Opcode(Mask = 0xF1F8, Match = 0xB188, Mnemonic = "CMPM", Cpu = CpuLevel.M68000, BaseCycles = 20)]
        internal static void OpCMPM(ref CpuState cpu, ushort opcode)
        {
            int regX = (opcode >> 9) & 7; // destination (Ax)
            int regY = opcode & 7;        // source (Ay)
            OperationSize size = (OperationSize)((opcode >> 6) & 3);

            // Read source (Ay)+
            uint srcAddr = RegisterAccess.ReadA(ref cpu, regY) & cpu.AddressMask;
            uint src = MemoryAccess.ReadSized(ref cpu, srcAddr, size);
            RegisterAccess.IncA(ref cpu, regY, size);

            // Read destination (Ax)+
            uint dstAddr = RegisterAccess.ReadA(ref cpu, regX) & cpu.AddressMask;
            uint dst = MemoryAccess.ReadSized(ref cpu, dstAddr, size);
            RegisterAccess.IncA(ref cpu, regX, size);

            uint res = dst - src;
            FlagHelpers.SetFlagsCmp(ref cpu, src, dst, res, size);

#if CYCLE_ACCURATE
            cpu.Cycles += (size == OperationSize.Long) ? 20 : 12;
#endif
        }
