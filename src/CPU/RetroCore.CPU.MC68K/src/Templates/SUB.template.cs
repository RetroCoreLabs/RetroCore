// @MNEMONIC: SUB
// @TYPE: Direct
//
// Direct template for SUB instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// SUB — Subtract Binary.
        /// EA-to-register: Dn - source → Dn
        /// Register-to-EA: destination - Dn → destination
        ///
        /// Encoding: 1001 rrr Opp mmm MMM
        ///
        /// Musashi: sub 8/16/32 er/re
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x9000, Mnemonic = "SUB", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xF1C0, Match = 0x9040, Mnemonic = "SUB", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0x9080, Mnemonic = "SUB", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0x9100, Mnemonic = "SUB", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0x9140, Mnemonic = "SUB", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0x9180, Mnemonic = "SUB", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpSUB(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            int opmode = (opcode >> 6) & 7;
            OperationSize size = (OperationSize)(opmode & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            uint src, dst, res;
            uint mask = FlagHelpers.SizeMask(size);

            if ((opmode & 4) == 0)
            {
                // EA-to-register: Dn - <ea> → Dn (opmode 000/001/010)
                src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);
                dst = RegisterAccess.ReadD(ref cpu, regNum) & mask;
                res = dst - src;

                FlagHelpers.SetFlagsSub(ref cpu, src, dst, res, size);
                RegisterAccess.WriteD(ref cpu, regNum, res, size);

                // M68000: Long register/immediate source takes 8 base cycles, memory takes 6
#if CYCLE_ACCURATE
                if (size == OperationSize.Long)
                {
                    bool isRegOrImm = eaMode <= AddressingMode.AddrRegDirect ||
                                      (eaMode == AddressingMode.Extended && eaReg == (int)ExtendedMode.Immediate);
                    cpu.Cycles += isRegOrImm ? 8 : 6;
                }
                else
                {
                    cpu.Cycles += 4;
                }
#endif
            }
            else
            {
                // Register-to-EA: <ea> - Dn → <ea> (opmode 100/101/110)
                src = RegisterAccess.ReadD(ref cpu, regNum) & mask;
                uint value = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                dst = value;
                res = dst - src;

                FlagHelpers.SetFlagsSub(ref cpu, src, dst, res, size);

                if (eaMode == AddressingMode.DataRegDirect)
                {
                    RegisterAccess.WriteD(ref cpu, eaReg, res, size);
                }
                else
                {
                    EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
                }

#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }

        /// <summary>
        /// SUBA — Subtract Address.
        /// An - source → An. No flags affected. Word sources are sign-extended.
        ///
        /// Encoding: 1001 rrr O11 mmm MMM (O=0 for word, O=1 for long)
        ///
        /// Musashi: suba 16/32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x90C0, Mnemonic = "SUBA", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0x91C0, Mnemonic = "SUBA", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        internal static void OpSUBA(ref CpuState cpu, ushort opcode)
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
            RegisterAccess.WriteA(ref cpu, regNum, dst - src);

            // SUBA does NOT affect flags
            // M68000: SUBA.L register/immediate = 8 base, memory = 6; SUBA.W always 8
#if CYCLE_ACCURATE
            if (isLong)
            {
                bool isRegOrImm = eaMode <= AddressingMode.AddrRegDirect ||
                                  (eaMode == AddressingMode.Extended && eaReg == (int)ExtendedMode.Immediate);
                cpu.Cycles += isRegOrImm ? 8 : 6;
            }
            else
            {
                cpu.Cycles += 8;
            }
#endif
        }

        /// <summary>
        /// SUBI — Subtract Immediate.
        /// Destination - immediate → destination. All flags affected.
        ///
        /// Encoding: 0000 0100 ss mmm MMM
        ///
        /// Musashi: subi 8/16/32
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0400, Mnemonic = "SUBI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0440, Mnemonic = "SUBI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0480, Mnemonic = "SUBI", Cpu = CpuLevel.M68000, BaseCycles = 16, SourceEA = ValidEA.DataAlterable)]
        internal static void OpSUBI(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            uint src = MemoryAccess.FetchImmediate(ref cpu, size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint dst = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = dst - src;
                FlagHelpers.SetFlagsSub(ref cpu, src, dst, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 16 : 8;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = dst - src;
                FlagHelpers.SetFlagsSub(ref cpu, src, dst, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 20 : 12;
#endif
            }
        }

        /// <summary>
        /// SUBQ — Subtract Quick.
        /// Destination - quick data (1-8) → destination.
        /// For An: full 32-bit, no flags.
        ///
        /// Encoding: 0101 ddd 1 ss mmm MMM
        ///
        /// Musashi: subq 8/16/32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x5100, Mnemonic = "SUBQ", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0x5140, Mnemonic = "SUBQ", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Alterable)]
        [Opcode(Mask = 0xF1C0, Match = 0x5180, Mnemonic = "SUBQ", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.Alterable)]
        internal static void OpSUBQ(ref CpuState cpu, ushort opcode)
        {
            uint data = (uint)(((opcode >> 9) - 1) & 7) + 1;
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // SUBQ from An: full 32-bit operation, no flags
            // M68000: SUBQ An = 8 for byte/word, 6 for long (like SUBA)
            if (eaMode == AddressingMode.AddrRegDirect)
            {
                uint aVal = RegisterAccess.ReadA(ref cpu, eaReg);
                RegisterAccess.WriteA(ref cpu, eaReg, aVal - data);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 6 : 8;
#endif
                return;
            }

            uint mask = FlagHelpers.SizeMask(size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint dst = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = dst - data;
                FlagHelpers.SetFlagsSub(ref cpu, data, dst, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 8 : 4;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = dst - data;
                FlagHelpers.SetFlagsSub(ref cpu, data, dst, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }

        /// <summary>
        /// SUBX — Subtract Extended.
        /// Destination - Source - X → Destination.
        /// Z flag is OR'd for multi-precision.
        ///
        /// Encoding: 1001 xxx 1 ss 00 R yyy
        ///   R=0: Dy,Dx  R=1: -(Ay),-(Ax)
        ///
        /// Musashi: subx 8/16/32 rr/mm
        /// </summary>
        [Opcode(Mask = 0xF1F0, Match = 0x9100, Mnemonic = "SUBX", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        [Opcode(Mask = 0xF1F0, Match = 0x9140, Mnemonic = "SUBX", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        [Opcode(Mask = 0xF1F0, Match = 0x9180, Mnemonic = "SUBX", Cpu = CpuLevel.M68000, BaseCycles = 8)]
        internal static void OpSUBX(ref CpuState cpu, ushort opcode)
        {
            int regX = (opcode >> 9) & 7;
            int regY = opcode & 7;
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            bool isMemory = (opcode & 0x0008) != 0;
            uint mask = FlagHelpers.SizeMask(size);
            int xVal = FlagHelpers.XFlagAs1(ref cpu);

            uint src, dst, res;

            if (!isMemory)
            {
                src = RegisterAccess.ReadD(ref cpu, regY) & mask;
                dst = RegisterAccess.ReadD(ref cpu, regX) & mask;
                res = dst - src - (uint)xVal;

                cpu.NFlag = FlagHelpers.NFlag(res, size);
                cpu.VFlag = FlagHelpers.VFlagSub(src, dst, res, size);
                switch (size)
                {
                    case OperationSize.Byte:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag8(res);
                        break;
                    case OperationSize.Word:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag16(res);
                        break;
                    case OperationSize.Long:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlagSub32(src, dst, res);
                        break;
                }

                uint masked = res & mask;
                cpu.NotZFlag |= (int)masked;
                RegisterAccess.WriteD(ref cpu, regX, masked, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 8 : 4;
#endif
            }
            else
            {
                RegisterAccess.DecA(ref cpu, regY, size);
                uint srcAddr = RegisterAccess.ReadA(ref cpu, regY) & cpu.AddressMask;
                src = MemoryAccess.ReadSized(ref cpu, srcAddr, size);

                RegisterAccess.DecA(ref cpu, regX, size);
                uint dstAddr = RegisterAccess.ReadA(ref cpu, regX) & cpu.AddressMask;
                dst = MemoryAccess.ReadSized(ref cpu, dstAddr, size);

                res = dst - src - (uint)xVal;

                cpu.NFlag = FlagHelpers.NFlag(res, size);
                cpu.VFlag = FlagHelpers.VFlagSub(src, dst, res, size);
                switch (size)
                {
                    case OperationSize.Byte:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag8(res);
                        break;
                    case OperationSize.Word:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag16(res);
                        break;
                    case OperationSize.Long:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlagSub32(src, dst, res);
                        break;
                }

                uint masked = res & mask;
                cpu.NotZFlag |= (int)masked;
                MemoryAccess.WriteSized(ref cpu, dstAddr, masked, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 30 : 18;
#endif
            }
        }
