// @MNEMONIC: ABCD
// @TYPE: Direct
//
// Direct template for ABCD instruction(s)

// @SECTION: BODY

        /// <summary>
        /// ABCD -- Add Decimal with Extend.
        /// Source (BCD) + Destination (BCD) + X -> Destination.
        /// Register mode: Dy + Dx + X then result stored in Dx.
        /// Memory mode: -(Ay) + -(Ax) + X then result stored in -(Ax).
        /// Z flag is OR'd (multi-precision BCD). N, V undefined per Motorola
        /// but deterministic on real hardware.
        ///
        /// Encoding: 1100 xxx 10000 R yyy
        ///   R=0: register, R=1: memory (pre-decrement)
        ///
        /// Algorithm from Flamewing's 68k-bcd-verifier, hardware-tested against real MC68000.
        /// Verified against all 8,065 test cases from flamewing's test suite.
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0xC100, Mnemonic = "ABCD", Cpu = CpuLevel.M68000, BaseCycles = 6)]
        [Opcode(Mask = 0xF1F8, Match = 0xC108, Mnemonic = "ABCD", Cpu = CpuLevel.M68000, BaseCycles = 18)]
        internal static void OpABCD(ref CpuState cpu, ushort opcode)
        {
            int regX = (opcode >> 9) & 7;
            int regY = opcode & 7;
            bool isMemory = (opcode & 0x0008) != 0;
            uint xVal = (uint)FlagHelpers.XFlagAs1(ref cpu);

            uint src, dst;

            if (!isMemory)
            {
                // Register mode: Dy + Dx + X
                src = RegisterAccess.ReadD(ref cpu, regY) & 0xFF;
                dst = RegisterAccess.ReadD(ref cpu, regX) & 0xFF;

                uint result = AbcdCore(ref cpu, src, dst, xVal);

                RegisterAccess.WriteD(ref cpu, regX, result, OperationSize.Byte);
#if CYCLE_ACCURATE
                cpu.Cycles += 6;
#endif
            }
            else
            {
                // Memory mode: -(Ay) + -(Ax) + X
                RegisterAccess.DecA(ref cpu, regY, OperationSize.Byte);
                uint srcAddr = RegisterAccess.ReadA(ref cpu, regY) & cpu.AddressMask;
                src = MemoryAccess.ReadSized(ref cpu, srcAddr, OperationSize.Byte);

                RegisterAccess.DecA(ref cpu, regX, OperationSize.Byte);
                uint dstAddr = RegisterAccess.ReadA(ref cpu, regX) & cpu.AddressMask;
                dst = MemoryAccess.ReadSized(ref cpu, dstAddr, OperationSize.Byte);

                uint result = AbcdCore(ref cpu, src, dst, xVal);

                MemoryAccess.WriteSized(ref cpu, dstAddr, result, OperationSize.Byte);
#if CYCLE_ACCURATE
                cpu.Cycles += 18;
#endif
            }
        }

        /// <summary>
        /// ABCD core algorithm — Flamewing's hardware-tested implementation.
        /// Sets X, C, V, N flags. Z flag is OR'd (multi-precision).
        /// Returns the BCD-corrected byte result.
        /// </summary>
        private static uint AbcdCore(ref CpuState cpu, uint src, uint dst, uint xVal)
        {
            // Uncorrected binary sum for V flag computation
            uint ss = src + dst + xVal;

            // Low nibble addition with BCD correction
            uint lo = (src & 0x0F) + (dst & 0x0F) + xVal;
            if (lo > 9)
                lo += 6;

            // High nibble addition including carry from low nibble
            uint hi = (src & 0xF0) + (dst & 0xF0) + (lo & 0xF0);

            // Carry/Extend: set if high nibble sum > 0x90
            cpu.XFlag = cpu.CFlag = (int)(((hi > 0x90) ? 1u : 0u) << 8);
            if ((cpu.CFlag & 0x100) != 0)
                hi += 0x60;

            // Combine corrected nibbles
            uint result = (hi & 0xF0) | (lo & 0x0F);

            // V flag: Flamewing's formula — bit 7 transition 0→1 during BCD correction.
            // 68020+ silicon always produces V=0 for BCD operations (different microcode).
            // Verified against Moira (MoiraALU_cpp.h bcd(), C68020 core) and WinUAE
            // (gencpu.cpp xBCD_KEEPS_V_FLAG, cpu_level 2-3 emits SET_VFLG(0)).
            cpu.VFlag = cpu.Is020Plus != 0 ? 0 : (int)((~ss & result) & 0x80);

            // N flag: from result
            cpu.NFlag = FlagHelpers.NFlag8(result);

            result &= 0xFF;

            // Z flag: OR'd (multi-precision — cleared if result is nonzero, unchanged otherwise)
            cpu.NotZFlag |= (int)result;

            return result;
        }
