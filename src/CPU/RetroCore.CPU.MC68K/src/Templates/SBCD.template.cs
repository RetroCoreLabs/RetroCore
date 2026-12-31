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
        /// Result, X, C and Z: M68000 Family Programmer's Reference Manual (M68000PM/AD), "SBCD".
        /// N and V are "undefined" there; see <see cref="SbcdCore"/> for what the chip does.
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
        /// Takes one byte of two decimal digits, and the extend bit, from another, digit by digit.
        /// </summary>
        /// <remarks>
        /// <para>The chip subtracts in binary. A digit that had to borrow got 16 where a decimal digit
        /// is worth 10, so 6 is taken off it afterwards. Whether a digit borrowed is seen in the binary
        /// subtraction, before any correction.</para>
        /// <para>Digits above 9 go through the same steps. With them, the 6 taken off the low digit can
        /// borrow from a high digit that had not borrowed: that sets carry and extend too, but the high
        /// digit is not corrected for it. The manual does not cover this; it was read off the recorded
        /// single-instruction tests of a 68000 (SBCD and NBCD files).</para>
        /// <para>N and V are "undefined" in the manual. On the chip N is bit 7 of the result, and V is
        /// set when the correction turns bit 7 from 1 to 0. From the 68020 on V is always 0.</para>
        /// </remarks>
        /// <param name="cpu">The processor state; X, N, Z, V and C are set.</param>
        /// <param name="minuend">The byte to subtract from.</param>
        /// <param name="subtrahend">The byte to subtract.</param>
        /// <param name="extend">The extend bit, 0 or 1.</param>
        /// <returns>The difference, two decimal digits.</returns>
        private static uint SbcdCore(ref CpuState cpu, uint minuend, uint subtrahend, uint extend)
        {
            // The low digit: a borrow makes it negative.
            int low = (int)(minuend & 0x0F) - (int)(subtrahend & 0x0F) - (int)extend;
            int lowCorrection = low < 0 ? 0x06 : 0;

            // The high digit, with the low one below it: negative when the high digit borrowed.
            int binary = (int)(minuend & 0xF0) - (int)(subtrahend & 0xF0) + low;
            int highCorrection = binary < 0 ? 0x60 : 0;

            int corrected = binary - lowCorrection - highCorrection;
            uint result = (uint)corrected & 0xFF;

            cpu.CFlag = corrected < 0 ? 0x100 : 0;
            cpu.XFlag = cpu.CFlag;
            cpu.NFlag = FlagHelpers.NFlag8(result);
            cpu.VFlag = cpu.Is020Plus != 0 ? 0 : binary & ~corrected & 0x80;

            // Z is only ever cleared, so it is right for a number of many bytes at the end.
            cpu.NotZFlag |= (int)result;
            return result;
        }
