//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Double float register packing: Dn = An:En, where An is the HIGH half and En the LOW half.
    ///
    /// Primary evidence (1988):
    ///  1. The dbx opcode table baseline/ucb/dbx/ops.nd500 gives "neg f" and "neg d" the SAME
    ///     octal opcode 0224 (0x94). One instruction can serve both widths only if a single and a
    ///     double keep their sign bit in the SAME physical register, i.e. in An.
    ///  2. An ND-500 single (sign | 9-bit exponent | 22-bit mantissa) is bit-for-bit the top 32
    ///     bits of an ND-500 double (sign | 9-bit exponent | 54-bit mantissa). Confirmed against
    ///     the 1988 libc: genlib/atof.o stores 10.0 as 0x4110000000000000 while the assembler
    ///     emits ".float 10.0" as 0x41100000.
    ///
    /// The emulator used to pack Dn the other way round (An = low, En = high). NEG on a double
    /// therefore flipped a bit in the mantissa's LOW word instead of the sign bit, which is why
    /// the 1988 libc's iszero_d() never took the absolute value of its argument and printf("%f")
    /// printed a 170-digit run of 1000...000 for any double.
    ///
    /// ND-500 double format, Reference Manual 2.5.3.6:
    ///   value = (-1)^S * 2^(E-256) * 0.1F
    ///   bit 63 = S, bits 62-54 = E (biased 256), bits 53-0 = F; E == 0 means exactly zero.
    ///
    /// NOTE on which instructions exercise the packing. Because "neg f" and "neg d" share opcode
    /// 0x94, this emulator's decoder resolves "D1 NEG" to the SINGLE-precision path, which works
    /// on An alone. So NEG on its own does NOT go through the Dn read/write accessors - the D-typed
    /// LOAD ("d1 := addr") and STORE ("d1 =: addr") do. The tests below use those to pin the
    /// packing, and combine load + NEG + store for the end-to-end story.
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    [Category("DoubleRegister")]
    public class TestND500_DoubleRegisterHalves : ND500InstructionTestBase
    {
        // 1988 ground truth, from the libc/assembler pair quoted above.
        private const ulong D_10_0 = 0x4110000000000000ul;   // 10.0 as an ND-500 double
        private const uint F_10_0 = 0x41100000u;             // 10.0 as an ND-500 single
        private const ulong D_1_0 = 0x4040000000000000ul;    // 1.0 as an ND-500 double
        private const uint F_1_0 = 0x40400000u;              // 1.0 as an ND-500 single

        // -8.5: sign 1, exponent 260 (so 2^4), F = 0001000...  Its LOW 32 bits are ZERO, which is
        // exactly the case the old An=low packing silently no-oped on.
        private const ulong D_MINUS_8_5 = 0xC104000000000000ul;
        private const ulong D_PLUS_8_5 = 0x4104000000000000ul;

        // Scratch addresses for the D-typed memory operands.
        private const uint SRC = 0x2000;
        private const uint DST = 0x2100;

        /// <summary>
        /// Assemble one statement and execute it at TEST_CODE_ADDRESS.
        /// </summary>
        private void Run(string statement)
        {
            var asm = ND500Assembler.AssembleSingleStatement(statement);
            Assert.That(asm.Success, Is.True,
                asm.Errors.Count > 0 ? asm.Errors[0].Message : $"failed to assemble '{statement}'");
            WriteInstruction(TEST_CODE_ADDRESS, asm.Bytes);
            regs.PC = TEST_CODE_ADDRESS;
            ExecuteInstruction();
        }

        /// <summary>
        /// Store a 64-bit double in memory, MSB first - the ND-500 is big-endian.
        /// </summary>
        private void PokeDouble(uint address, ulong value)
        {
            for (int i = 0; i < 8; i++)
                mem.WriteMemory(address + (uint)i, (byte)((value >> (56 - 8 * i)) & 0xFF));
        }

        /// <summary>
        /// Read a 64-bit double back from memory, MSB first.
        /// </summary>
        private ulong PeekDouble(uint address)
        {
            ulong v = 0;
            for (uint i = 0; i < 8; i++)
                v = (v << 8) | mem.ReadMemory(address + i);
            return v;
        }

        /// <summary>
        /// Recombine D1 from its two physical halves: An = HIGH, En = LOW.
        /// </summary>
        private ulong GetD1() => ((ulong)regs.A1 << 32) | regs.E1;

        // ===================================================================
        // VALIDATION - correct behaviour, independent of the old bug
        // ===================================================================

        /// <summary>
        /// An ND-500 single is bit-for-bit the top 32 bits of the corresponding ND-500 double.
        /// This is the format fact that forces An to be the HIGH half: a "neg" opcode shared by
        /// both widths can only work on the register that holds the sign bit for both.
        /// </summary>
        [Test]
        public void Test_Single_Is_TopHalf_Of_Double()
        {
            Assert.That((uint)(D_10_0 >> 32), Is.EqualTo(F_10_0),
                "1988 ground truth: atof.o stores 10.0 as 0x4110000000000000, .float 10.0 is 0x41100000");
            Assert.That((uint)(D_1_0 >> 32), Is.EqualTo(F_1_0),
                "1.0 as a double is 0x4040000000000000; as a single 0x40400000");

            // And the two encodings decode to the same value through the emulator's codecs.
            Assert.That(new ND500Double(D_10_0).NativeToDouble(),
                Is.EqualTo(new ND500Float(F_10_0).NativeToDouble()).Within(1e-12),
                "the single and the double encoding of 10.0 must decode to the same value");
            Assert.That(new ND500Double(D_1_0).NativeToDouble(),
                Is.EqualTo(new ND500Float(F_1_0).NativeToDouble()).Within(1e-12),
                "the single and the double encoding of 1.0 must decode to the same value");
        }

        /// <summary>
        /// A D-typed store must write the register pair back out as An:En, so a load followed by a
        /// store round-trips the exact 64-bit pattern through memory.
        /// </summary>
        [Test]
        public void Test_DoubleRegister_RoundTripsThroughMemory()
        {
            const ulong PATTERN = 0x0123456789ABCDEFul;

            PokeDouble(SRC, PATTERN);
            Run($"d1 := 0x{SRC:X}");
            Run($"d1 =: 0x{DST:X}");

            Assert.That(PeekDouble(DST), Is.EqualTo(PATTERN),
                "a D-typed load followed by a D-typed store must round-trip the 64-bit pattern");
        }

        /// <summary>
        /// NEG flips the sign bit, which lives in bit 31 of An, and must leave En alone. (Opcode
        /// 0x94 is shared by "neg f" and "neg d" in the 1988 dbx table, which is exactly why the
        /// sign bit has to be in An for both widths.)
        /// </summary>
        [Test]
        public void Test_Neg_FlipsSignBit_In_An_And_LeavesEnAlone()
        {
            // 10.0 in An with a distinctive low half in En.
            regs.A1 = F_10_0;
            regs.E1 = 0x12345678u;

            Run("D1 NEG");

            Assert.That(regs.A1, Is.EqualTo(0xC1100000u),
                "NEG must flip bit 31 of A1 - the sign bit of the value");
            Assert.That(regs.E1, Is.EqualTo(0x12345678u),
                "NEG must not touch E1 - the low half holds mantissa bits only");
        }

        /// <summary>
        /// Negating twice returns the original value.
        /// </summary>
        [Test]
        public void Test_Neg_Twice_ReturnsOriginal(
            [Values(0x41100000u, 0xC1040000u, 0x41040000u)] uint highHalf)
        {
            regs.A1 = highHalf;
            regs.E1 = 0u;

            Run("D1 NEG");
            Assert.That(regs.A1, Is.EqualTo(highHalf ^ 0x80000000u),
                "one negate must flip exactly the sign bit");

            Run("D1 NEG");
            Assert.That(regs.A1, Is.EqualTo(highHalf), "two negates must return the original value");
        }

        // ===================================================================
        // REGRESSION - fails against the pre-fix An=low / En=high packing
        // ===================================================================

        /// <summary>
        /// REGRESSION: a D-typed load must put the HIGH half of the 64-bit value in An and the LOW
        /// half in En.
        ///
        /// Pre-fix behaviour: WriteDoubleRegister stored the value the other way round, so A1 came
        /// out as 0x89ABCDEF and E1 as 0x01234567 and both assertions below fail.
        /// </summary>
        [Test]
        public void Test_Regression_LoadDouble_An_Holds_HighHalf_En_Holds_LowHalf()
        {
            const ulong PATTERN = 0x0123456789ABCDEFul;

            PokeDouble(SRC, PATTERN);
            Run($"d1 := 0x{SRC:X}");

            Assert.That(regs.A1, Is.EqualTo(0x01234567u), "A1 must hold the HIGH half of D1");
            Assert.That(regs.E1, Is.EqualTo(0x89ABCDEFu), "E1 must hold the LOW half of D1");
            Assert.That(GetD1(), Is.EqualTo(PATTERN), "D1 = A1:E1");
        }

        /// <summary>
        /// REGRESSION: a negative double whose LOW 32 bits are zero must keep its sign bit in An.
        ///
        /// -8.5 is 0xC104000000000000 in the ND-500 double format (sign 1, exponent 260 so 2^4,
        /// F = 0001000..., low 32 bits all zero). Loading it must put 0xC1040000 in A1.
        ///
        /// Pre-fix behaviour: A1 came out as 0x00000000 and E1 as 0xC1040000 - the sign bit ended
        /// up in the extension register, where a sign-bit operation never looks.
        /// </summary>
        [Test]
        public void Test_Regression_LoadDouble_WithZeroLowHalf_SignBitLandsInAn()
        {
            PokeDouble(SRC, D_MINUS_8_5);
            Run($"d1 := 0x{SRC:X}");

            Assert.That(regs.A1, Is.EqualTo(0xC1040000u),
                "the sign and exponent of -8.5 belong in A1, not in E1");
            Assert.That(regs.E1, Is.EqualTo(0x00000000u),
                "the low half of -8.5 is zero");
            Assert.That(GetD1(), Is.EqualTo(D_MINUS_8_5), "D1 = A1:E1 = 0xC104000000000000");
        }

        /// <summary>
        /// REGRESSION, end to end - this is the printf("%f") story.
        ///
        /// Load -8.5 (0xC104000000000000, low 32 bits zero) from memory into D1, negate it, store
        /// it back. The result must be +8.5 = 0x4104000000000000: the sign bit CLEARED.
        ///
        /// Pre-fix behaviour: the load put the sign half in E1 and zero in A1, NEG (which works on
        /// An) therefore operated on zero and did nothing, and the store wrote 0xC104000000000000
        /// straight back out - negation was a silent no-op on the visible value.
        ///
        /// That is what made the 1988 libc's iszero_d() skip the absolute value of its argument, so
        /// "test_value &lt;= TOLERANCE * reference_value" compared -8.5 against 1e-15 and answered
        /// yes; cvt() then walked all nine entries of pow_table[] and returned decpt=167 with the
        /// mantissa "1000000000", and printf("%f") printed a 170-digit run of 1000...000 for ANY
        /// double.
        /// </summary>
        [Test]
        public void Test_Regression_LoadNegStore_MinusEightPointFive_MustClearSignBit()
        {
            PokeDouble(SRC, D_MINUS_8_5);

            Run($"d1 := 0x{SRC:X}");
            Run("D1 NEG");
            Run($"d1 =: 0x{DST:X}");

            Assert.That(PeekDouble(DST), Is.EqualTo(D_PLUS_8_5),
                "NEG of 0xC104000000000000 (-8.5) must store 0x4104000000000000 (+8.5)");
        }

        /// <summary>
        /// REGRESSION, second value with a zero low half: 0xC100004000000000
        /// (-8.0001220703125). Same shape - the old packing hid the sign bit from NEG.
        /// </summary>
        [Test]
        public void Test_Regression_LoadNegStore_SecondValueWithZeroLowHalf()
        {
            PokeDouble(SRC, 0xC100004000000000ul);

            Run($"d1 := 0x{SRC:X}");
            Run("D1 NEG");
            Run($"d1 =: 0x{DST:X}");

            Assert.That(PeekDouble(DST), Is.EqualTo(0x4100004000000000ul),
                "NEG of 0xC100004000000000 must store 0x4100004000000000 (sign bit cleared)");
        }
    }
}
