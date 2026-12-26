// @MNEMONIC: NBCD
// @TYPE: Direct
//
// Direct template for NBCD instruction(s)

// @SECTION: BODY

        /// <summary>
        /// NBCD -- Negate Decimal with Extend.
        /// 0 - Destination (BCD) - X -> Destination.
        /// Z flag is OR'd (multi-precision BCD). N undefined per Motorola
        /// but deterministic on real hardware.
        ///
        /// Encoding: 0100 1000 00 mmm MMM
        ///
        /// Algorithm from Flamewing's 68k-bcd-verifier, hardware-tested against real MC68000.
        /// NBCD is equivalent to SBCD(0, dst) with source=0.
        /// </summary>
        [Opcode(Mask = 0xFFC0, Match = 0x4800, Mnemonic = "NBCD", Cpu = CpuLevel.M68000, BaseCycles = 6, SourceEA = ValidEA.DataAlterable)]
        internal static void OpNBCD(ref CpuState cpu, ushort opcode)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            uint xVal = (uint)FlagHelpers.XFlagAs1(ref cpu);

            uint dst;

            if (eaMode == AddressingMode.DataRegDirect)
            {
                dst = RegisterAccess.ReadD(ref cpu, eaReg) & 0xFF;

                uint result = NbcdCore(ref cpu, dst, xVal);

                RegisterAccess.WriteD(ref cpu, eaReg, result, OperationSize.Byte);
#if CYCLE_ACCURATE
                cpu.Cycles += 6;
#endif
            }
            else
            {
                uint addr;
                dst = EAExecute.ReadEAWithAddress(ref cpu, eaMode, eaReg, OperationSize.Byte, out addr);

                uint result = NbcdCore(ref cpu, dst, xVal);

                EAExecute.WriteToAddr(ref cpu, addr, result, OperationSize.Byte);
#if CYCLE_ACCURATE
                cpu.Cycles += 8;
#endif
            }
        }

        /// <summary>
        /// NBCD core algorithm — Flamewing's hardware-tested implementation.
        /// 0 - dst - X, with BCD correction.
        /// </summary>
        private static uint NbcdCore(ref CpuState cpu, uint xx, uint x)
        {
            // dd = -xx - X (uncorrected binary negation)
            uint dd = (uint)(-(int)xx - (int)x) & 0xFF;

            // bc = (xx | dd) & 0x88 (borrow detection in nibbles)
            uint bc = (xx | dd) & 0x88;

            // corf = correction factor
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
