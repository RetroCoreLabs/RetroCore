// @MNEMONIC: FPU
// @TYPE: Direct
//
// Direct template for 68881/68882/68040 FPU instructions
// Main opcode block: 0xF200 (mask 0xFFC0)
// All operations decoded from extension word

// @SECTION: BODY

        /// <summary>
        /// FPU General Instructions (68020+68881, 68030+68882, 68040 integrated).
        /// Main opcode: 1111 0010 00mm mMMM (coprocessor ID=001, type=00)
        ///
        /// Extension word determines operation type and specific function.
        /// Handles: FMOVE, FADD, FSUB, FMUL, FDIV, FCMP, FTST, FSQRT,
        ///          FABS, FNEG, FINT, FINTRZ, FMOD, FREM, FSCALE,
        ///          FSIN, FCOS, FTAN, FSINCOS, FATAN, FASIN, FACOS,
        ///          FSINH, FCOSH, FTANH, FATANH, FETOX, FETOXM1,
        ///          FTENTOX, FTWOTOX, FLOGN, FLOGNP1, FLOG10, FLOG2,
        ///          FGETEXP, FGETMAN, FSGLDIV, FSGLMUL, FMOVECR,
        ///          FMOVE to/from FP control registers, FMOVEM
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0xF200, Mnemonic = "FPU", Cpu = CpuLevel.M68020, BaseCycles = 4,
            SourceEA = ValidEA.All)]
        internal static void OpFPU(ref CpuState cpu, ushort opcode)
        {
            if (cpu.Fpu.FpuEnabled == 0)
            {
                cpu.PendingTrap = TrapVector.LineF;
                return;
            }

            // Update FPIAR with instruction address
            cpu.Fpu.FPIAR = cpu.PPC;
            cpu.Fpu.HasState = 1;

            ushort ext = MemoryAccess.FetchWord(ref cpu);
            int type = (ext >> 13) & 7;

            switch (type)
            {
                case 0: // Register to register operation
                    FpuRegToReg(ref cpu, opcode, ext);
                    break;
                case 2: // EA/register to FP register (general arithmetic)
                    FpuEaToReg(ref cpu, opcode, ext);
                    break;
                case 3: // FP register to EA (FMOVE out)
                    FpuRegToEa(ref cpu, opcode, ext);
                    break;
                case 4: // EA to FPU control register(s)
                    FpuMoveToControl(ref cpu, opcode, ext);
                    break;
                case 5: // FPU control register(s) to EA
                    FpuMoveFromControl(ref cpu, opcode, ext);
                    break;
                // FMOVEM of the data registers: bit 13 of the extension word is the direction,
                // 0 = effective address to registers, 1 = registers to effective address
                // (68030/68881 reference, FMOVEM data registers, page 489). So 110 (type 6) LOADS
                // and 111 (type 7) STORES. Before 2026-11-02 these two were swapped: the Macintosh
                // IIci ROM's SANE push F227 E001 (type 7, FP7 to -(A7)) ran as a load that moved
                // A7 by 4 instead of 12, the routine returned through a stack 8 bytes off, and
                // System 7's Installer bombed with "bad F-Line instruction".
                case 6: // FMOVEM memory to register list
                    FpuMovemFromMem(ref cpu, opcode, ext);
                    break;
                case 7: // FMOVEM register list to memory
                    FpuMovemToMem(ref cpu, opcode, ext);
                    break;
                default:
                    cpu.PendingTrap = TrapVector.LineF;
                    return;
            }
        }

        /// <summary>
        /// FScc / FDBcc / FTRAPcc — FPU conditional instructions.
        /// Opcode: 1111 0010 01mm mMMM (mask 0xFFC0, match 0xF240)
        /// FDBcc: mode=001, reg=rrr → 0xF248-0xF24F
        /// FScc: other modes → set byte to 0xFF/0x00
        /// FTRAPcc: mode=111, reg=010/011/100 → trap forms
        /// </summary>
        // FScc uses DataAlterable, but FDBcc uses AddrRegDirect and FTRAPcc uses Extended modes.
        // We must NOT restrict SourceEA here because the handler decodes EA mode internally
        // to dispatch between FScc/FDBcc/FTRAPcc.
        [Opcode(Mask = 0xFFC0, Match = 0xF240, Mnemonic = "FPU", Cpu = CpuLevel.M68020, BaseCycles = 4)]
        internal static void OpFSccDBccTRAPcc(ref CpuState cpu, ushort opcode)
        {
            if (cpu.Fpu.FpuEnabled == 0)
            {
                cpu.PendingTrap = TrapVector.LineF;
                return;
            }

            // A conditional is work of a 68881 and 68882. The FPU inside a 68040 does not count it.
            if (cpu.Is040Plus == 0) cpu.Fpu.HasState = 1;

            ushort ext = MemoryAccess.FetchWord(ref cpu);
            int condition = ext & 0x3F;
            bool condResult = EvaluateFpuCondition(ref cpu, condition);

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            if (eaMode == AddressingMode.AddrRegDirect)
            {
                // FDBcc: decrement and branch
                if (!condResult)
                {
                    uint dn = RegisterAccess.ReadD(ref cpu, eaReg);
                    int counter = (short)(ushort)(dn & 0xFFFF);
                    counter--;
                    RegisterAccess.WriteD(ref cpu, eaReg, (dn & 0xFFFF0000) | (uint)(ushort)counter, OperationSize.Long);

                    if (counter != -1)
                    {
                        short disp = (short)MemoryAccess.FetchWord(ref cpu);
                        cpu.PC = (uint)((int)cpu.PC - 2 + disp);
                        return;
                    }
                }
                // Condition true or counter expired: skip displacement
                cpu.PC += 2;
            }
            else if (eaMode == AddressingMode.Extended)
            {
                // FTRAPcc variants
                int subReg = EADecoder.GetRegister(opcode);
                if (subReg == 2) // Word operand
                    MemoryAccess.FetchWord(ref cpu);
                else if (subReg == 3) // Long operand
                    MemoryAccess.FetchLong(ref cpu);
                // subReg == 4: no operand

                if (condResult)
                {
                    cpu.PendingTrap = TrapVector.TrapVInstruction;
                    return;
                }
            }
            else
            {
                // FScc: set byte at EA
                byte result = condResult ? (byte)0xFF : (byte)0x00;
                EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Byte, result);
            }
        }

        /// <summary>
        /// FPU Conditional Branch: FBcc (16-bit and 32-bit displacement).
        /// Opcode: 1111 0010 1ccc cccc (16-bit) / 1111 0010 11cc cccc (32-bit)
        /// </summary>
        [Opcode(Mask = 0xFF80, Match = 0xF280, Mnemonic = "FPU", Cpu = CpuLevel.M68020, BaseCycles = 8)]
        internal static void OpFBcc(ref CpuState cpu, ushort opcode)
        {
            if (cpu.Fpu.FpuEnabled == 0)
            {
                cpu.PendingTrap = TrapVector.LineF;
                return;
            }

            // A conditional is work of a 68881 and 68882. The FPU inside a 68040 does not count it.
            if (cpu.Is040Plus == 0) cpu.Fpu.HasState = 1;

            int condition = opcode & 0x3F;
            bool is32bit = (opcode & 0x40) != 0;

            int disp;
            if (is32bit)
            {
                disp = (int)MemoryAccess.FetchLong(ref cpu);
            }
            else
            {
                disp = (short)MemoryAccess.FetchWord(ref cpu);
            }

            if (EvaluateFpuCondition(ref cpu, condition))
            {
                cpu.FlowChangeFlag = 1;
                cpu.PC = (uint)((int)cpu.PC - (is32bit ? 4 : 2) + disp);
            }
        }

        /// <summary>
        /// FSAVE — Save FPU internal state (privileged).
        /// Opcode: 1111 0011 00mm mMMM (mask 0xFFC0, match 0xF300)
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0xF300, Mnemonic = "FPU", Cpu = CpuLevel.M68020, BaseCycles = 4,
            SourceEA = ValidEA.ControlAlterable | ValidEA.PreDec)]
        internal static void OpFSAVE(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            if (cpu.Fpu.FpuEnabled == 0)
            {
                cpu.PendingTrap = TrapVector.LineF;
                return;
            }

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // With nothing to save: a null frame, the format word alone with version 0.
            // Otherwise an IDLE frame in the format of the chip.
            // Frame header: [version(8) | size(8) | 0x0000(16)]
            // 68881: version=0x1F, size=0x18, total=28 bytes
            // 68882: version=0x40, size=0x38, total=60 bytes
            // 68040: version=0x41, size=0x00, total=4 bytes
            byte version = cpu.Fpu.FsaveVersionByte;
            byte frameSize = cpu.Fpu.FsaveIdleFrameSize;

            if (version == 0)
            {
                // No FPU type set — use defaults based on CPU level
                if (cpu.Is040Plus != 0)
                { version = 0x41; frameSize = 0x00; }
                else
                { version = 0x1F; frameSize = 0x18; }
            }

            if (cpu.Fpu.HasState == 0)
            {
                version = 0;
                frameSize = 0;
            }

            // A 68060 always writes three long words, with the format in bits 15 to 8 of the first: $00 for a null
            // frame, $60 for an idle one (M68060 User's Manual, figures 6-10 and 6-11).
            if (cpu.Is060 != 0) frameSize = FrameBytesAfterHeader060;
            uint header = cpu.Is060 != 0 ? (uint)version << 8 : ((uint)version << 24) | ((uint)frameSize << 16);
            int stateWords = frameSize / 4;          // state longwords following the 4-byte header
            int totalFrame = 4 + frameSize;          // header + state = whole frame size in bytes

            // FSAVE lays the frame out with the HEADER at the LOWEST address and the state
            // longwords ABOVE it. For the -(An) predecrement form, An must move down by the
            // WHOLE frame size (NOT the generic operand size), so the frame lands ENTIRELY
            // BELOW the original An and any return address already on the stack at/above the
            // original An is left intact. (Using the generic EA predecrement here moved An by
            // only 4 and then wrote the state UPWARD over the caller's stack — corrupting the
            // return address. Matches the reference m68kfpu perform_fsave predecrement, which
            // puts the header at addr-total and writes the frame downward from the original An.)
            uint baseAddr;
            if (eaMode == AddressingMode.PreDecrement)
            {
                uint an = RegisterAccess.ReadA(ref cpu, eaReg);
                baseAddr = an - (uint)totalFrame;
                RegisterAccess.WriteA(ref cpu, eaReg, baseAddr);
            }
            else
            {
                // Control-alterable ((An), (d16,An), abs.W/L, ...): frame written forward from EA.
                baseAddr = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);
            }

            MemoryAccess.WriteLong(ref cpu, baseAddr, header);

            // The state above the header. Its last long word holds the flags of the bus interface; this value says
            // that no exception and no operation is pending. The rest is internal to the chip and written as 0.
            const uint NothingPending = 0x5C0E_FFFF;
            for (int i = 1; i <= stateWords; i++)
            {
                MemoryAccess.WriteLong(ref cpu, baseAddr + (uint)(i * 4), i == stateWords && cpu.Is060 == 0 ? NothingPending : 0);
            }
        }

        /// <summary>
        /// FRESTORE — Restore FPU internal state (privileged).
        /// Opcode: 1111 0011 01mm mMMM (mask 0xFFC0, match 0xF340)
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0xF340, Mnemonic = "FPU", Cpu = CpuLevel.M68020, BaseCycles = 4,
            SourceEA = ValidEA.Control | ValidEA.PostInc)]
        internal static void OpFRESTORE(ref CpuState cpu, ushort opcode)
        {
            if (cpu.SupervisorFlag == 0)
            {
                cpu.PendingTrap = TrapVector.PrivilegeViolation;
                return;
            }

            if (cpu.Fpu.FpuEnabled == 0)
            {
                cpu.PendingTrap = TrapVector.LineF;
                return;
            }

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint ea = EAExecute.GetEffectiveAddress(ref cpu, eaMode, eaReg, OperationSize.Long);

            // Read frame header
            uint header = MemoryAccess.ReadLong(ref cpu, ea);
            if (cpu.Is060 != 0)
            {
                Restore060(ref cpu, header);
                if (eaMode == AddressingMode.PostIncrement) RegisterAccess.WriteA(ref cpu, eaReg, ea + 4 + FrameBytesAfterHeader060);
            }
            else if ((header >> 24) == 0)
            {
                // Version 0 is a null frame of 4 bytes, whatever the size byte says: the state after a reset.
                MC68881.ResetFpu(ref cpu);
                // For postincrement: advance by 4 bytes
                if (eaMode == AddressingMode.PostIncrement)
                    RegisterAccess.WriteA(ref cpu, eaReg, ea + 4);
            }
            else
            {
                // Non-NULL frame: version in byte 0, size in byte 1
                // Skip the frame data (size bytes after the 4-byte header)
                cpu.Fpu.HasState = 1;
                int frameSize = (int)((header >> 16) & 0xFF);
                // For postincrement: advance by header (4) + frameSize
                if (eaMode == AddressingMode.PostIncrement)
                    RegisterAccess.WriteA(ref cpu, eaReg, ea + 4 + (uint)frameSize);
            }
        }

        // ================================================================
        // FPU internal helpers
        // ================================================================

        private const byte FrameBytesAfterHeader060 = 8;

        // The format is in bits 15 to 8: null, idle or exception. Any other is a format error.
        private static void Restore060(ref CpuState cpu, uint header)
        {
            uint format = (header >> 8) & 0xFF;
            if (format == 0) MC68881.ResetFpu(ref cpu);
            else if (format == 0x60 || format == 0xE0) cpu.Fpu.HasState = 1;
            else cpu.PendingTrap = TrapVector.FormatError;
        }

        private static double ReadFpuSource(ref CpuState cpu, ushort opcode, int srcFormat, int srcReg)
        {
            if (srcFormat == 7)
            {
                return cpu.Fpu.ReadFP(srcReg);
            }

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            switch (srcFormat)
            {
                case 0: // Long integer
                    return (double)(int)EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);
                case 1: // Single precision float
                    {
                        uint bits = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);
                        byte[] buf = BitConverter.GetBytes(bits);
                        return BitConverter.ToSingle(buf, 0);
                    }
                case 2: // Extended precision (80-bit in 96-bit container)
                    {
                        uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 12, postIncrementAfter: true);
                        ushort signExp = MemoryAccess.ReadWord(ref cpu, ea);
                        // Skip 2 padding bytes (ea+2, ea+3)
                        uint mantHi = MemoryAccess.ReadLong(ref cpu, ea + 4);
                        uint mantLo = MemoryAccess.ReadLong(ref cpu, ea + 8);
                        return FpuState.ExtendedToDouble(signExp, mantHi, mantLo);
                    }
                case 4: // Word integer
                    return (double)(short)(ushort)EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Word);
                case 5: // Double precision float
                    {
                        uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 8, postIncrementAfter: true);
                        uint hi = MemoryAccess.ReadLong(ref cpu, ea);
                        uint lo = MemoryAccess.ReadLong(ref cpu, ea + 4);
                        ulong bits64 = ((ulong)hi << 32) | lo;
                        return BitConverter.Int64BitsToDouble((long)bits64);
                    }
                case 6: // Byte integer
                    return (double)(sbyte)(byte)(EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Byte) & 0xFF);
                case 3: // Packed decimal (12 bytes)
                    {
                        uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 12, postIncrementAfter: true);
                        uint dw1 = MemoryAccess.ReadLong(ref cpu, ea);
                        uint dw2 = MemoryAccess.ReadLong(ref cpu, ea + 4);
                        uint dw3 = MemoryAccess.ReadLong(ref cpu, ea + 8);
                        return PackedDecimal.Read(dw1, dw2, dw3);
                    }
                default:
                    return 0.0;
            }
        }

        private static void FpuRegToReg(ref CpuState cpu, ushort opcode, ushort ext)
        {
            int srcReg = (ext >> 10) & 7;
            int dstReg = (ext >> 7) & 7;
            int fpOpcode = ext & 0x7F;

            // Check for FMOVECR (constant ROM) — removed on 68040+ (not just 68060)
            // Per Motorola 68040 User's Manual: FMOVECR generates F-line exception on 68040.
            // The OS FPU emulator handles it in software.
            if ((ext & 0xFC00) == 0x5C00)
            {
                if (cpu.Is040Plus != 0)
                {
                    cpu.PC = cpu.PPC;
                    cpu.PendingTrap = TrapVector.FpuUnimplemented;
                    return;
                }
                int offset = ext & 0x7F;
                double constant = FpuState.GetRomConstant(offset);
                cpu.Fpu.WriteFP(dstReg, constant);
                cpu.Fpu.SetConditionCodes(constant);
                return;
            }

            double src = cpu.Fpu.ReadFP(srcReg);
            ExecuteFpuOp(ref cpu, fpOpcode, src, dstReg);
        }

        private static void FpuEaToReg(ref CpuState cpu, ushort opcode, ushort ext)
        {
            // Check for FMOVECR (constant ROM) — removed on 68040+
            if ((ext & 0xFC00) == 0x5C00)
            {
                if (cpu.Is040Plus != 0)
                {
                    cpu.PC = cpu.PPC;
                    cpu.PendingTrap = TrapVector.FpuUnimplemented;
                    return;
                }
                int dstReg = (ext >> 7) & 7;
                int offset = ext & 0x7F;
                double constant = FpuState.GetRomConstant(offset);
                cpu.Fpu.WriteFP(dstReg, constant);
                cpu.Fpu.SetConditionCodes(constant);
                return;
            }

            int srcFormat = (ext >> 10) & 7;
            int dstReg2 = (ext >> 7) & 7;
            int fpOpcode = ext & 0x7F;

            double src = ReadFpuSource(ref cpu, opcode, srcFormat, 0);
            ExecuteFpuOp(ref cpu, fpOpcode, src, dstReg2);
        }

        // Lookup table for 68060 removed FPU opcodes (true = removed).
        // 128 entries for opcodes 0x00-0x7F. Only transcendentals and complex
        // operations are removed; basic arithmetic (ADD, SUB, MUL, DIV, etc.) remains.
        private static readonly bool[] s_060RemovedFpuOps = Init060RemovedFpuOps();
        private static bool[] Init060RemovedFpuOps()
        {
            var t = new bool[128];
            // All removed opcodes on 68060:
            t[0x01] = true; // FINT
            t[0x02] = true; // FSINH
            t[0x06] = true; // FLOGNP1
            t[0x08] = true; // FETOXM1
            t[0x09] = true; // FTANH
            t[0x0A] = true; // FATAN
            t[0x0C] = true; // FASIN
            t[0x0D] = true; // FATANH
            t[0x0E] = true; // FSIN
            t[0x0F] = true; // FTAN
            t[0x10] = true; // FETOX
            t[0x11] = true; // FTWOTOX
            t[0x12] = true; // FTENTOX
            t[0x14] = true; // FLOGN
            t[0x15] = true; // FLOG10
            t[0x16] = true; // FLOG2
            t[0x19] = true; // FCOSH
            t[0x1C] = true; // FACOS
            t[0x1D] = true; // FCOS
            t[0x1E] = true; // FGETEXP
            t[0x1F] = true; // FGETMAN
            t[0x21] = true; // FMOD
            t[0x25] = true; // FREM
            t[0x26] = true; // FSCALE
            t[0x30] = true; // FSINCOS variants
            t[0x31] = true;
            t[0x32] = true;
            t[0x33] = true;
            t[0x34] = true;
            t[0x35] = true;
            t[0x36] = true;
            t[0x37] = true;
            return t;
        }

        private static void ExecuteFpuOp(ref CpuState cpu, int fpOpcode, double src, int dstReg)
        {
            // 68060: removed FPU transcendentals generate Unimplemented FPU exception (vector 55)
            if (cpu.Is060 != 0 && (uint)fpOpcode < 128 && s_060RemovedFpuOps[fpOpcode])
            {
                cpu.PC = cpu.PPC;
                cpu.PendingTrap = TrapVector.FpuUnimplemented;
                return;
            }

            double dst = cpu.Fpu.ReadFP(dstReg);
            double result;

            switch (fpOpcode)
            {
                case 0x00: result = src; break;                          // FMOVE
                case 0x01:                                                // FINT (uses current rounding mode)
                    result = RoundAsControlled(ref cpu, src);
                    break;
                case 0x02: result = Math.Sinh(src); break;               // FSINH
                case 0x03: result = Math.Truncate(src); break;           // FINTRZ
                case 0x04: result = Math.Sqrt(src); break;               // FSQRT
                case 0x06: result = Math.Log(src + 1.0); break;          // FLOGNP1
                case 0x08: result = Math.Exp(src) - 1.0; break;          // FETOXM1
                case 0x09: result = Math.Tanh(src); break;               // FTANH
                case 0x0A: result = Math.Atan(src); break;               // FATAN
                case 0x0C: result = Math.Asin(src); break;               // FASIN
                case 0x0D: result = Math.Atanh(src); break;              // FATANH
                case 0x0E: result = Math.Sin(src); break;                // FSIN
                case 0x0F: result = Math.Tan(src); break;                // FTAN
                case 0x10: result = Math.Exp(src); break;                // FETOX
                case 0x11: result = Math.Pow(2.0, src); break;           // FTWOTOX
                case 0x12: result = Math.Pow(10.0, src); break;          // FTENTOX
                case 0x14: result = Math.Log(src); break;                // FLOGN
                case 0x15: result = Math.Log10(src); break;              // FLOG10
                case 0x16: result = Math.Log2(src); break;               // FLOG2
                case 0x18: result = Math.Abs(src); break;                // FABS
                case 0x19: result = Math.Cosh(src); break;               // FCOSH
                case 0x1A: result = -src; break;                          // FNEG
                case 0x1C: result = Math.Acos(src); break;               // FACOS
                case 0x1D: result = Math.Cos(src); break;                // FCOS
                case 0x1E:                                                // FGETEXP
                    result = src == 0.0 ? src : double.IsInfinity(src) ? double.NaN : double.IsNaN(src) ? src : Math.ILogB(src);
                    break;
                case 0x1F:                                                // FGETMAN
                    result = src == 0.0 ? src : double.IsInfinity(src) ? double.NaN : double.IsNaN(src) ? src : Math.ScaleB(src, -Math.ILogB(src));
                    break;
                case 0x20: result = dst / src; break;                    // FDIV
                case 0x21:                                                // FMOD
                    if (src == 0.0) { result = double.NaN; }
                    else
                    {
                        result = dst % src;
                        SetQuotient(ref cpu, dst, src, result);
                    }
                    break;
                case 0x22: result = dst + src; break;                    // FADD
                case 0x23: result = dst * src; break;                    // FMUL
                case 0x24: result = (float)(dst / src); break;           // FSGLDIV
                case 0x25:                                                // FREM (IEEE remainder)
                    if (src == 0.0) { result = double.NaN; }
                    else
                    {
                        result = Math.IEEERemainder(dst, src);
                        SetQuotient(ref cpu, dst, src, result);
                    }
                    break;
                case 0x26:                                                // FSCALE
                    result = Math.ScaleB(dst, (int)Math.Truncate(src));    // too large a factor is held to the largest int
                    break;
                case 0x27: result = (float)(dst * src); break;           // FSGLMUL
                case 0x28: result = dst - src; break;                    // FSUB

                case 0x38: // FCMP — set condition codes, don't store result
                    result = dst - src;
                    cpu.Fpu.SetConditionCodes(result);
                    return; // Don't write to register
                case 0x3A: // FTST — set condition codes from source
                    cpu.Fpu.SetConditionCodes(src);
                    return;

                // 68040 single/double precision variants
                case 0x40: result = (float)src; break;                    // FSMOVE (round to single)
                case 0x41: result = (float)Math.Sqrt(src); break;        // FSSQRT
                case 0x44: result = (double)src; break;                  // FDMOVE (round to double)
                case 0x45: result = Math.Sqrt(src); break;               // FDSQRT
                case 0x58: result = (float)Math.Abs(src); break;         // FSABS
                case 0x5A: result = (float)(-src); break;                // FSNEG
                case 0x5C: result = Math.Abs(src); break;                // FDABS
                case 0x5E: result = -src; break;                          // FDNEG
                case 0x60: result = (float)(dst / src); break;           // FSDIV
                case 0x62: result = (float)(dst + src); break;           // FSADD
                case 0x63: result = (float)(dst * src); break;           // FSMUL
                case 0x64: result = dst / src; break;                    // FDDIV
                case 0x66: result = dst + src; break;                    // FDADD
                case 0x67: result = dst * src; break;                    // FDMUL
                case 0x68: result = (float)(dst - src); break;           // FSSUB
                case 0x6C: result = dst - src; break;                    // FDSUB

                default:
                    // FSINCOS: opcodes 0x30-0x37
                    if (fpOpcode >= 0x30 && fpOpcode <= 0x37)
                    {
                        int cosReg = fpOpcode & 7;
                        cpu.Fpu.WriteFP(cosReg, Math.Cos(src));
                        result = Math.Sin(src);
                        break;
                    }
                    result = 0.0; // Unknown opcode
                    break;
            }

            // Clear exception status for this operation, then detect new exceptions
            cpu.Fpu.FPSR &= ~0x0000FF00u; // Clear exception status byte

            // Detect and set FPSR exception bits
            bool raiseException = false;
            if (double.IsNaN(result))
            {
                // OPERR: invalid operation (0/0, inf-inf, sqrt(-x), etc.)
                raiseException = cpu.Fpu.SetException(FpuState.FPSR_OPERR);
            }
            else if (double.IsInfinity(result) && !double.IsInfinity(src) && !double.IsInfinity(dst))
            {
                // OVFL: overflow (finite operands produced infinity)
                raiseException = cpu.Fpu.SetException(FpuState.FPSR_OVFL);
            }

            // DZ: detected separately in FDIV path (result is infinity from finite/zero)
            if (fpOpcode == 0x20 && src == 0.0 && !double.IsNaN(dst) && dst != 0.0)
            {
                raiseException = cpu.Fpu.SetException(FpuState.FPSR_DZ);
            }

            // UNFL: underflow (non-zero result became subnormal)
            if (result != 0.0 && !double.IsNaN(result) && !double.IsInfinity(result)
                && Math.Abs(result) < 2.2250738585072014e-308) // smallest normal double
            {
                raiseException |= cpu.Fpu.SetException(FpuState.FPSR_UNFL);
            }

            // Apply FPCR rounding precision (bits 7:6) per Motorola 68881 spec.
            // 00=extended (80-bit, keep as-is), 01=single (32-bit), 10=double (keep as-is).
            // Skip for 68040 precision variants (0x40-0x6C) which already round explicitly.
            if (fpOpcode < 0x40 && !double.IsNaN(result) && !double.IsInfinity(result))
            {
                int precisionMode = (int)((cpu.Fpu.FPCR >> 6) & 3);
                if (precisionMode == 1) // Single precision
                    result = (double)(float)result;
            }

            cpu.Fpu.WriteFP(dstReg, result);
            cpu.Fpu.SetConditionCodes(result);

            // If an enabled exception occurred, raise appropriate FPU exception
            if (raiseException)
            {
                // Determine the correct FPU exception vector based on what was detected
                uint fpsr = cpu.Fpu.FPSR;
                TrapVector vec = TrapVector.FpuOperandError; // default
                if ((fpsr & FpuState.FPSR_BSUN) != 0) vec = TrapVector.FpuBSUN;
                else if ((fpsr & FpuState.FPSR_SNAN) != 0) vec = TrapVector.FpuSignalingNaN;
                else if ((fpsr & FpuState.FPSR_OPERR) != 0) vec = TrapVector.FpuOperandError;
                else if ((fpsr & FpuState.FPSR_OVFL) != 0) vec = TrapVector.FpuOverflow;
                else if ((fpsr & FpuState.FPSR_UNFL) != 0) vec = TrapVector.FpuUnderflow;
                else if ((fpsr & FpuState.FPSR_DZ) != 0) vec = TrapVector.FpuDivideByZero;
                else if ((fpsr & FpuState.FPSR_INEX2) != 0) vec = TrapVector.FpuInexact;

                cpu.PendingTrap = vec;
                return;
            }
        }

        // The rounding mode is in bits 5 and 4 of FPCR.
        private static double RoundAsControlled(ref CpuState cpu, double value)
        {
            switch ((cpu.Fpu.FPCR >> 4) & 3)
            {
                case 1: return Math.Truncate(value);
                case 2: return Math.Floor(value);
                case 3: return Math.Ceiling(value);
                default: return Math.Round(value, MidpointRounding.ToEven);
            }
        }

        // FMOVE to B, W or L. A number that does not fit becomes the largest of its sign, NaN the top bits of its
        // mantissa, both with OPERR (MC68881/MC68882 User's Manual, "Operand Error").
        private static uint ToWholeNumber(ref CpuState cpu, double value, int bits)
        {
            cpu.Fpu.FPSR &= ~0x0000FF00u;   // the exceptions of the instruction before
            double limit = 1L << (bits - 1);
            double rounded = RoundAsControlled(ref cpu, value);
            uint number;
            if (rounded >= -limit && rounded < limit) return (uint)(int)rounded & (uint)((1UL << bits) - 1);

            if (double.IsNaN(value))
            {
                FpuState.DoubleToExtended(value, out _, out number, out _);
                number >>= 32 - bits;
            }
            else number = value > 0 ? (uint)limit - 1 : (uint)limit;
            if (cpu.Fpu.SetException(FpuState.FPSR_OPERR)) cpu.PendingTrap = TrapVector.FpuOperandError;
            return number;
        }

        private static void FpuRegToEa(ref CpuState cpu, ushort opcode, ushort ext)
        {
            int srcReg = (ext >> 7) & 7;
            int dstFormat = (ext >> 10) & 7;
            double value = cpu.Fpu.ReadFP(srcReg);

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            switch (dstFormat)
            {
                case 0: // Long integer
                    EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Long, ToWholeNumber(ref cpu, value, 32));
                    break;
                case 1: // Single precision
                    {
                        float fval = (float)value;
                        uint bits = BitConverter.ToUInt32(BitConverter.GetBytes(fval), 0);
                        EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Long, bits);
                        break;
                    }
                case 4: // Word integer
                    EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Word, ToWholeNumber(ref cpu, value, 16));
                    break;
                case 5: // Double precision
                    {
                        uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 8, postIncrementAfter: true);
                        long bits64 = BitConverter.DoubleToInt64Bits(value);
                        MemoryAccess.WriteLong(ref cpu, ea, (uint)(bits64 >> 32));
                        MemoryAccess.WriteLong(ref cpu, ea + 4, (uint)bits64);
                        break;
                    }
                case 6: // Byte integer
                    EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Byte, ToWholeNumber(ref cpu, value, 8));
                    break;
                case 2: // Extended precision (80-bit in 96-bit container)
                    {
                        uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 12, postIncrementAfter: true);
                        FpuState.DoubleToExtended(value, out ushort signExp, out uint mantHi, out uint mantLo);
                        MemoryAccess.WriteWord(ref cpu, ea, signExp);
                        MemoryAccess.WriteWord(ref cpu, ea + 2, 0); // Padding
                        MemoryAccess.WriteLong(ref cpu, ea + 4, mantHi);
                        MemoryAccess.WriteLong(ref cpu, ea + 8, mantLo);
                        break;
                    }
                case 3: // Packed decimal (12 bytes), the number of digits in the instruction
                case 7: // The same, the number of digits in a data register
                    {
                        uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 12, postIncrementAfter: true);
                        int kFactor = dstFormat == 3 ? ext : (int)RegisterAccess.ReadD(ref cpu, (ext >> 4) & 7);
                        kFactor = (kFactor << 25) >> 25;   // 7 bits with a sign
                        cpu.Fpu.FPSR &= ~0x0000FF00u;      // the exceptions of the instruction before
                        if (kFactor > PackedDecimal.MaxDigits && cpu.Fpu.SetException(FpuState.FPSR_OPERR))
                            cpu.PendingTrap = TrapVector.FpuOperandError;
                        PackedDecimal.Write(value, kFactor, out uint dw1, out uint dw2, out uint dw3);
                        MemoryAccess.WriteLong(ref cpu, ea, dw1);
                        MemoryAccess.WriteLong(ref cpu, ea + 4, dw2);
                        MemoryAccess.WriteLong(ref cpu, ea + 8, dw3);
                        break;
                    }
                default:
                    break;
            }
        }

        private static void FpuMoveToControl(ref CpuState cpu, ushort opcode, ushort ext)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            int regList = (ext >> 10) & 7;

            // Single register: read from EA directly
            // Multiple registers: read consecutive longwords from memory
            if (regList == 4 || regList == 2 || regList == 1)
            {
                // Single register
                uint value = EAExecute.ReadEA(ref cpu, eaMode, eaReg, OperationSize.Long);
                if (regList == 4) cpu.Fpu.FPCR = value;
                else if (regList == 2) cpu.Fpu.FPSR = value;
                else cpu.Fpu.FPIAR = value;
            }
            else
            {
                // Multiple registers: read consecutive longwords, FPCR first; -(An)/(An)+ step by
                // the whole list (4 bytes a register).
                uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 4 * CountBits(regList), postIncrementAfter: true);
                if ((regList & 4) != 0) { cpu.Fpu.FPCR = MemoryAccess.ReadLong(ref cpu, ea); ea += 4; }
                if ((regList & 2) != 0) { cpu.Fpu.FPSR = MemoryAccess.ReadLong(ref cpu, ea); ea += 4; }
                if ((regList & 1) != 0) { cpu.Fpu.FPIAR = MemoryAccess.ReadLong(ref cpu, ea); }
            }
        }

        private static void FpuMoveFromControl(ref CpuState cpu, ushort opcode, ushort ext)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            int regList = (ext >> 10) & 7;

            // Single register: write to EA directly
            if (regList == 4 || regList == 2 || regList == 1)
            {
                uint value = 0;
                if (regList == 4) value = cpu.Fpu.FPCR;
                else if (regList == 2) value = cpu.Fpu.FPSR;
                else value = cpu.Fpu.FPIAR;
                EAExecute.WriteEA(ref cpu, eaMode, eaReg, OperationSize.Long, value);
            }
            else
            {
                // Multiple registers: write consecutive longwords, FPCR first; -(An)/(An)+ step by
                // the whole list (4 bytes a register).
                uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 4 * CountBits(regList), postIncrementAfter: true);
                if ((regList & 4) != 0) { MemoryAccess.WriteLong(ref cpu, ea, cpu.Fpu.FPCR); ea += 4; }
                if ((regList & 2) != 0) { MemoryAccess.WriteLong(ref cpu, ea, cpu.Fpu.FPSR); ea += 4; }
                if ((regList & 1) != 0) { MemoryAccess.WriteLong(ref cpu, ea, cpu.Fpu.FPIAR); }
            }
        }

        /// <summary>
        /// The address of a memory operand of <paramref name="bytes"/> bytes, with the address
        /// register stepped by that size for -(An) and (An)+. The generic effective-address helper
        /// knows byte, word and long only, so a 12-byte extended or packed operand and an 8-byte
        /// double went through it as 4 bytes and left the register 8 or 4 bytes short.
        /// </summary>
        private static uint FpuOperandAddress(ref CpuState cpu, AddressingMode mode, int reg, int bytes, bool postIncrementAfter)
        {
            if (mode == AddressingMode.PreDecrement)
            {
                uint addr = RegisterAccess.ReadA(ref cpu, reg) - (uint)bytes;
                RegisterAccess.WriteA(ref cpu, reg, addr);
                return addr;
            }
            if (mode == AddressingMode.PostIncrement)
            {
                uint addr = RegisterAccess.ReadA(ref cpu, reg);
                RegisterAccess.WriteA(ref cpu, reg, addr + (uint)bytes);
                return addr;
            }
            if (mode == AddressingMode.Extended && reg == (int)ExtendedMode.Immediate)
            {
                // The constant stands behind the instruction.
                uint addr = cpu.PC;
                cpu.PC += (uint)bytes;
                return addr;
            }
            return EAExecute.GetEffectiveAddress(ref cpu, mode, reg, OperationSize.Long);
        }

        private static int CountBits(int mask)
        {
            int n = 0;
            for (int i = 0; i < 8; i++) if ((mask & (1 << i)) != 0) n++;
            return n;
        }

        // The quotient byte of FPSR (MC68881 User's Manual, section 2.3.2): bit 7 the sign of the division, the others the
        // low bits of the quotient. The remainder is exact, so what is left divides without one.
        private static void SetQuotient(ref CpuState cpu, double number, double divisor, double remainder)
        {
            long quotient = (long)Math.Abs(Math.Round((number - remainder) / divisor));
            uint sign = double.IsNegative(number) != double.IsNegative(divisor) ? 0x80u : 0;
            cpu.Fpu.FPSR = (cpu.Fpu.FPSR & 0xFF00FFFF) | ((sign | (uint)(quotient & 0x7F)) << 16);
        }

        private static void WriteExtendedToMem(ref CpuState cpu, uint ea, double value)
        {
            FpuState.DoubleToExtended(value, out ushort signExp, out uint mantHi, out uint mantLo);
            MemoryAccess.WriteWord(ref cpu, ea, signExp);
            MemoryAccess.WriteWord(ref cpu, ea + 2, 0); // Padding
            MemoryAccess.WriteLong(ref cpu, ea + 4, mantHi);
            MemoryAccess.WriteLong(ref cpu, ea + 8, mantLo);
        }

        private static double ReadExtendedFromMem(ref CpuState cpu, uint ea)
        {
            ushort signExp = MemoryAccess.ReadWord(ref cpu, ea);
            uint mantHi = MemoryAccess.ReadLong(ref cpu, ea + 4);
            uint mantLo = MemoryAccess.ReadLong(ref cpu, ea + 8);
            return FpuState.ExtendedToDouble(signExp, mantHi, mantLo);
        }

        private static void FpuMovemToMem(ref CpuState cpu, ushort opcode, ushort ext)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            int regMask = ext & 0xFF;
            bool dynamic = (ext & 0x0800) != 0;
            bool isPreDec = (eaMode == AddressingMode.PreDecrement);

            if (dynamic)
                regMask = (int)(RegisterAccess.ReadD(ref cpu, (ext >> 4) & 7) & 0xFF);

            // The register list (MC68881 User's Manual, page 4-76): predecrement has FP7 in bit 7 and FP0 in bit 0, every
            // other form FP0 in bit 7 and FP7 in bit 0. In memory FP0 has the lowest address in both.
            if (isPreDec)
            {
                uint addr = RegisterAccess.ReadA(ref cpu, eaReg);
                for (int i = 7; i >= 0; i--)
                {
                    if ((regMask & (1 << i)) != 0)
                    {
                        addr -= 12;
                        WriteExtendedToMem(ref cpu, addr, cpu.Fpu.ReadFP(i));
                    }
                }
                RegisterAccess.WriteA(ref cpu, eaReg, addr);
            }
            else
            {
                uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 12 * CountBits(regMask), postIncrementAfter: false);
                for (int i = 0; i < 8; i++)
                {
                    if ((regMask & (0x80 >> i)) != 0)
                    {
                        WriteExtendedToMem(ref cpu, ea, cpu.Fpu.ReadFP(i));
                        ea += 12;
                    }
                }
                // Update address register for postincrement
                if (eaMode == AddressingMode.PostIncrement)
                {
                    RegisterAccess.WriteA(ref cpu, eaReg, ea);
                }
            }
        }

        private static void FpuMovemFromMem(ref CpuState cpu, ushort opcode, ushort ext)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            int regMask = ext & 0xFF;
            bool dynamic = (ext & 0x0800) != 0;

            if (dynamic)
                regMask = (int)(RegisterAccess.ReadD(ref cpu, (ext >> 4) & 7) & 0xFF);

            // Memory to registers is never predecrement: FP0 is bit 7 and comes from the lowest address.
            uint ea = FpuOperandAddress(ref cpu, eaMode, eaReg, 12 * CountBits(regMask), postIncrementAfter: false);
            for (int i = 0; i < 8; i++)
            {
                if ((regMask & (0x80 >> i)) != 0)
                {
                    cpu.Fpu.WriteFP(i, ReadExtendedFromMem(ref cpu, ea));
                    ea += 12;
                }
            }

            // Update address register for postincrement
            if (eaMode == AddressingMode.PostIncrement)
            {
                RegisterAccess.WriteA(ref cpu, eaReg, ea);
            }
        }

        /// <summary>
        /// Evaluate an FPU condition code (0-31) against current FPSR.
        /// </summary>
        private static bool EvaluateFpuCondition(ref CpuState cpu, int condition)
        {
            bool n = (cpu.Fpu.FPSR & FpuState.FPCC_N) != 0;
            bool z = (cpu.Fpu.FPSR & FpuState.FPCC_Z) != 0;
            bool nan = (cpu.Fpu.FPSR & FpuState.FPCC_NAN) != 0;

            // Conditions 0x10-0x1F are "signaling" variants — set BSUN when NaN is present
            if ((condition & 0x10) != 0 && nan)
            {
                cpu.Fpu.SetException(FpuState.FPSR_BSUN);
            }

            switch (condition & 0x0F)
            {
                case 0x00: return false;                    // F/SF
                case 0x01: return z;                         // EQ/SEQ
                case 0x02: return !(nan || z || n);          // OGT/GT
                case 0x03: return z || !(nan || n);          // OGE/GE
                case 0x04: return n && !(nan || z);          // OLT/LT
                case 0x05: return z || (n && !nan);          // OLE/LE
                case 0x06: return !(nan || z);               // OGL/GL
                case 0x07: return !nan;                      // OR/GLE
                case 0x08: return nan;                       // UN/NGLE
                case 0x09: return nan || z;                  // UEQ/NGL
                case 0x0A: return nan || !(n || z);          // UGT/NLE
                case 0x0B: return nan || z || !n;            // UGE/NLT
                case 0x0C: return nan || (n && !z);          // ULT/NGE
                case 0x0D: return nan || z || n;             // ULE/NGT
                case 0x0E: return !z;                        // NE/SNE
                case 0x0F: return true;                      // T/ST
                default: return false;
            }
        }
