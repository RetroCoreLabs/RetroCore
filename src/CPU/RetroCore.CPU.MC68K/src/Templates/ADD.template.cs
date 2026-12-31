// @MNEMONIC: ADD
// @TYPE: Direct
//
// Direct template for ADD instruction(s)
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

// @SECTION: BODY

        /// <summary>
        /// ADD — Add Binary.
        /// EA-to-register direction: Dn + source → Dn
        /// Register-to-EA direction: destination + Dn → destination
        ///
        /// Encoding: 1101 rrr Opp mmm MMM
        ///   rrr = data register
        ///   O   = direction (0=ea-to-reg, 1=reg-to-ea)
        ///   pp  = size (00=byte, 01=word, 10=long)
        ///   mmm MMM = EA
        ///
        /// Musashi: add 8/16/32 er/re
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xD000, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Data)]
        [Opcode(Mask = 0xF1C0, Match = 0xD040, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0xD080, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0xD100, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0xD140, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.MemoryAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0xD180, Mnemonic = "ADD", Cpu = CpuLevel.M68000, BaseCycles = 12, SourceEA = ValidEA.MemoryAlterable)]
        internal static void OpADD(ref CpuState cpu, ushort opcode)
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
                // EA-to-register: Dn + <ea> → Dn (opmode 000/001/010)
                src = EAExecute.ReadEA(ref cpu, eaMode, eaReg, size);
                dst = RegisterAccess.ReadD(ref cpu, regNum) & mask;
                res = src + dst;

                FlagHelpers.SetFlagsAdd(ref cpu, src, dst, res, size);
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
                // Register-to-EA: <ea> + Dn → <ea> (opmode 100/101/110)
                src = RegisterAccess.ReadD(ref cpu, regNum) & mask;
                uint value = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                dst = value;
                res = dst + src;

                FlagHelpers.SetFlagsAdd(ref cpu, src, dst, res, size);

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
        /// ADDA — Add Address.
        /// Source + An → An. No flags affected. Word sources are sign-extended.
        ///
        /// Encoding: 1101 rrr O11 mmm MMM (O=0 for word, O=1 for long)
        ///
        /// Musashi: adda 16/32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0xD0C0, Mnemonic = "ADDA", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.All)]
        [Opcode(Mask = 0xF1C0, Match = 0xD1C0, Mnemonic = "ADDA", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.All)]
        internal static void OpADDA(ref CpuState cpu, ushort opcode)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // Bit 8 determines size: 0=word, 1=long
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
            RegisterAccess.WriteA(ref cpu, regNum, dst + src);

            // ADDA does NOT affect flags
            // M68000: ADDA.L register/immediate source = 8 base, memory = 6; ADDA.W always 8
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
        /// ADDI — Add Immediate.
        /// Immediate + destination → destination. All flags affected.
        ///
        /// Encoding: 0000 0110 ss mmm MMM
        ///
        /// Musashi: addi 8/16/32
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x0600, Mnemonic = "ADDI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0640, Mnemonic = "ADDI", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xFFC0, Match = 0x0680, Mnemonic = "ADDI", Cpu = CpuLevel.M68000, BaseCycles = 16, SourceEA = ValidEA.DataAlterable)]
        internal static void OpADDI(ref CpuState cpu, ushort opcode)
        {
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint mask = FlagHelpers.SizeMask(size);

            // Fetch immediate FIRST (before reading EA)
            uint src = MemoryAccess.FetchImmediate(ref cpu, size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint dst = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = src + dst;
                FlagHelpers.SetFlagsAdd(ref cpu, src, dst, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 16 : 8;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = src + dst;
                FlagHelpers.SetFlagsAdd(ref cpu, src, dst, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 20 : 12;
#endif
            }
        }

        /// <summary>
        /// ADDQ — Add Quick.
        /// Quick data (1-8) + destination → destination.
        /// For An destination: operates on full 32 bits, no flags.
        ///
        /// Encoding: 0101 ddd 0 ss mmm MMM (ddd = data, 0 encodes as 8)
        ///
        /// Musashi: addq 8/16/32
        /// </summary>
        [Opcode(Mask = 0xF1C0, Match = 0x5000, Mnemonic = "ADDQ", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.DataAlterable)]
        [Opcode(Mask = 0xF1C0, Match = 0x5040, Mnemonic = "ADDQ", Cpu = CpuLevel.M68000, BaseCycles = 4, SourceEA = ValidEA.Alterable)]
        [Opcode(Mask = 0xF1C0, Match = 0x5080, Mnemonic = "ADDQ", Cpu = CpuLevel.M68000, BaseCycles = 8, SourceEA = ValidEA.Alterable)]
        internal static void OpADDQ(ref CpuState cpu, ushort opcode)
        {
            // Quick data: bits 11-9, 0 encodes as 8
            uint data = (uint)(((opcode >> 9) - 1) & 7) + 1;
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // ADDQ to An: full 32-bit operation, no flags
            // M68000: ADDQ An uses address unit = 8 for byte/word, 6 for long (like ADDA)
            if (eaMode == AddressingMode.AddrRegDirect)
            {
                uint aVal = RegisterAccess.ReadA(ref cpu, eaReg);
                RegisterAccess.WriteA(ref cpu, eaReg, aVal + data);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 6 : 8;
#endif
                return;
            }

            uint mask = FlagHelpers.SizeMask(size);

            if (eaMode == AddressingMode.DataRegDirect)
            {
                uint dst = RegisterAccess.ReadD(ref cpu, eaReg) & mask;
                uint res = data + dst;
                FlagHelpers.SetFlagsAdd(ref cpu, data, dst, res, size);
                RegisterAccess.WriteD(ref cpu, eaReg, res, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 8 : 4;
#endif
            }
            else
            {
                uint dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, size, out uint addr);
                uint res = data + dst;
                FlagHelpers.SetFlagsAdd(ref cpu, data, dst, res, size);
                EAExecute.WriteToAddr(ref cpu, addr, res & mask, size);
#if CYCLE_ACCURATE
                cpu.Cycles += (size == OperationSize.Long) ? 12 : 8;
#endif
            }
        }

        /// <summary>
        /// ADDX — Add Extended.
        /// Destination + Source + X → Destination.
        /// Two forms: register-to-register (Dy,Dx) and memory-to-memory (-(Ay),-(Ax)).
        /// Z flag is OR'd, not set fresh (for multi-precision).
        ///
        /// Encoding: 1101 xxx 1 ss 00 R yyy
        ///   R=0: Dy,Dx (register-to-register)
        ///   R=1: -(Ay),-(Ax) (memory-to-memory)
        ///
        /// Musashi: addx 8/16/32 rr/mm
        /// </summary>
        [Opcode(Mask = 0xF1F0, Match = 0xD100, Mnemonic = "ADDX", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        [Opcode(Mask = 0xF1F0, Match = 0xD140, Mnemonic = "ADDX", Cpu = CpuLevel.M68000, BaseCycles = 4)]
        [Opcode(Mask = 0xF1F0, Match = 0xD180, Mnemonic = "ADDX", Cpu = CpuLevel.M68000, BaseCycles = 8)]
        internal static void OpADDX(ref CpuState cpu, ushort opcode)
        {
            int regX = (opcode >> 9) & 7; // destination
            int regY = opcode & 7;        // source
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            bool isMemory = (opcode & 0x0008) != 0;
            uint mask = FlagHelpers.SizeMask(size);
            int xVal = FlagHelpers.XFlagAs1(ref cpu);

            uint src, dst, res;

            if (!isMemory)
            {
                // Register-to-register: Dy + Dx + X → Dx
                src = RegisterAccess.ReadD(ref cpu, regY) & mask;
                dst = RegisterAccess.ReadD(ref cpu, regX) & mask;
                res = src + dst + (uint)xVal;

                cpu.NFlag = FlagHelpers.NFlag(res, size);
                cpu.VFlag = FlagHelpers.VFlagAdd(src, dst, res, size);
                switch (size)
                {
                    case OperationSize.Byte:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag8(res);
                        break;
                    case OperationSize.Word:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag16(res);
                        break;
                    case OperationSize.Long:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlagAdd32(src, dst, res);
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
                // Memory-to-memory: -(Ay) + -(Ax) + X → -(Ax)
                RegisterAccess.DecA(ref cpu, regY, size);
                uint srcAddr = RegisterAccess.ReadA(ref cpu, regY) & cpu.AddressMask;
                src = MemoryAccess.ReadSized(ref cpu, srcAddr, size);

                RegisterAccess.DecA(ref cpu, regX, size);
                uint dstAddr = RegisterAccess.ReadA(ref cpu, regX) & cpu.AddressMask;
                dst = MemoryAccess.ReadSized(ref cpu, dstAddr, size);

                res = src + dst + (uint)xVal;

                cpu.NFlag = FlagHelpers.NFlag(res, size);
                cpu.VFlag = FlagHelpers.VFlagAdd(src, dst, res, size);
                switch (size)
                {
                    case OperationSize.Byte:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag8(res);
                        break;
                    case OperationSize.Word:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlag16(res);
                        break;
                    case OperationSize.Long:
                        cpu.XFlag = cpu.CFlag = FlagHelpers.CFlagAdd32(src, dst, res);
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
