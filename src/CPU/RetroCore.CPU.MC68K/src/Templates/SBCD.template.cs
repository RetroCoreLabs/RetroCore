// @MNEMONIC: SBCD
// @TYPE: Direct
//
// Direct template for SBCD instruction(s)

// @SECTION: BODY

        /// <summary>
        /// SBCD -- Subtract Decimal with Extend.
        /// Destination (BCD) - Source (BCD) - X -> Destination.
        /// Register mode: Dx - Dy - X -> Dx
        /// Memory mode: -(Ax) - -(Ay) - X -> -(Ax)
        /// Z flag is OR'd (multi-precision BCD). N, V undefined per Motorola
        /// but deterministic on real hardware.
        ///
        /// Encoding: 1000 xxx 10000 R yyy
        ///   R=0: register, R=1: memory (pre-decrement)
        ///
        /// Algorithm from Flamewing's 68k-bcd-verifier, hardware-tested against real MC68000.
        /// </summary>
        [Opcode(Mask = 0xF1F8, Match = 0x8100, Mnemonic = "SBCD", Cpu = CpuLevel.M68000, BaseCycles = 6)]
        [Opcode(Mask = 0xF1F8, Match = 0x8108, Mnemonic = "SBCD", Cpu = CpuLevel.M68000, BaseCycles = 18)]
        internal static void OpSBCD(ref CpuState cpu, ushort opcode)
        {
            int regX = (opcode >> 9) & 7;
            int regY = opcode & 7;
            bool isMemory = (opcode & 0x0008) != 0;
            uint xVal = (uint)FlagHelpers.XFlagAs1(ref cpu);

            uint src, dst;

            if (!isMemory)
            {
                // Register mode: Dx - Dy - X
                src = RegisterAccess.ReadD(ref cpu, regY) & 0xFF;
                dst = RegisterAccess.ReadD(ref cpu, regX) & 0xFF;

                uint result = SbcdCore(ref cpu, dst, src, xVal);

                RegisterAccess.WriteD(ref cpu, regX, result, OperationSize.Byte);
#if CYCLE_ACCURATE
                cpu.Cycles += 6;
#endif
            }
            else
            {
                // Memory mode: -(Ax) - -(Ay) - X
                RegisterAccess.DecA(ref cpu, regY, OperationSize.Byte);
                uint srcAddr = RegisterAccess.ReadA(ref cpu, regY) & cpu.AddressMask;
                src = MemoryAccess.ReadSized(ref cpu, srcAddr, OperationSize.Byte);

                RegisterAccess.DecA(ref cpu, regX, OperationSize.Byte);
                uint dstAddr = RegisterAccess.ReadA(ref cpu, regX) & cpu.AddressMask;
                dst = MemoryAccess.ReadSized(ref cpu, dstAddr, OperationSize.Byte);

                uint result = SbcdCore(ref cpu, dst, src, xVal);

                MemoryAccess.WriteSized(ref cpu, dstAddr, result, OperationSize.Byte);
#if CYCLE_ACCURATE
                cpu.Cycles += 18;
#endif
            }
        }

        /// <summary>
        /// SBCD core algorithm — Flamewing's hardware-tested implementation.
        /// dst - src - X, with BCD correction.
        /// </summary>
        private static uint SbcdCore(ref CpuState cpu, uint xx, uint yy, uint x)
        {
            // dd = xx - yy - X (uncorrected binary subtraction)
            uint dd = (uint)((int)xx - (int)yy - (int)x) & 0xFF;

            // bc = borrow detection in nibbles
            // Formula: ((~xx & yy) | (dd & ~xx) | (dd & yy)) & 0x88
            uint bc = (uint)(((~xx & yy) | (dd & ~xx) | (dd & yy)) & 0x88);

            // corf = correction factor: bc - (bc >> 2)
            // bit 7 → 0x60 correction, bit 3 → 0x06 correction
            uint corf = bc - (bc >> 2);

            // rr = final BCD-corrected result
            uint rr = (dd - corf) & 0xFF;

            // Carry/Extend: C = X = (bc | (~dd & rr)) >> 7
            cpu.XFlag = cpu.CFlag = ((bc | (~dd & rr)) & 0x80) != 0 ? 0x100 : 0;

            // V = (dd & ~rr) >> 7 — MSB transition 1→0.
            // 68020+ silicon always produces V=0 for BCD operations (different microcode).
            // Verified against Moira (MoiraALU_cpp.h bcd(), C68020 core) and WinUAE
            // (gencpu.cpp xBCD_KEEPS_V_FLAG, cpu_level 2-3 emits SET_VFLG(0)).
            cpu.VFlag = cpu.Is020Plus != 0 ? 0 : (int)((dd & ~rr) & 0x80);

            // N flag: from result
            cpu.NFlag = (int)(rr & 0x80);

            // Z flag: OR'd (multi-precision)
            cpu.NotZFlag |= (int)rr;

            return rr;
        }
