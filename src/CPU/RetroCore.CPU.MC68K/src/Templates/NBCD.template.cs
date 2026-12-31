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
        /// Result, X, C and Z: M68000 Family Programmer's Reference Manual (M68000PM/AD), "NBCD".
        /// N and V are "undefined" there; see <see cref="SbcdCore"/> for what the chip does.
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
        /// Takes a byte of two decimal digits, and the extend bit, from zero.
        /// </summary>
        /// <param name="cpu">The processor state; X, N, Z, V and C are set.</param>
        /// <param name="operand">The byte to negate.</param>
        /// <param name="extend">The extend bit, 0 or 1.</param>
        /// <returns>The ten's complement of the operand; the nine's complement when extend is 1.</returns>
        private static uint NbcdCore(ref CpuState cpu, uint operand, uint extend)
            => SbcdCore(ref cpu, 0, operand, extend);
