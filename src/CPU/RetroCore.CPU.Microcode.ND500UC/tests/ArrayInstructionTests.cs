//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The array instructions, against the FORTRAN listing of each function in ND-805013-3 (ND-05.013), "ND-500 Single Precision Array
    /// Processing Functions". R holds the number of the function, and the operand is the block of parameters: the addresses of the vectors, and
    /// the increments, the counts and most scalars themselves. The library on the floppy of this microprogram, ND-500-APF-LIB-E, has the exact
    /// form of each block, and the tables that some functions find in the stack frame behind it.
    /// </summary>
    [TestFixture]
    [Parallelizable(ParallelScope.Children)]
    public sealed class ArrayInstructionTests
    {
        private const uint Local = 0x2000;
        private const uint Block = Local + 0x14;            // the operand is B.24B, the arguments of the caller, as in the library
        private const uint VA = 0x6000;
        private const uint VB = 0x6400;
        private const uint VC = 0x6800;
        private const uint Untouched = 0x5A5A5A5A;

        private static uint F(double value) => Float500.FromDouble(value, out _, out _);

        private static uint[] F(params double[] values)
        {
            uint[] words = new uint[values.Length];
            for (int i = 0; i < words.Length; i++)
            {
                words[i] = F(values[i]);
            }

            return words;
        }

        // 'U' in a list of results is a word that is not written.
        private static uint[] Words(params object[] values)
        {
            uint[] words = new uint[values.Length];
            for (int i = 0; i < words.Length; i++)
            {
                words[i] = values[i] is char ? Untouched : values[i] is int number ? (uint)number : F((double)values[i]);
            }

            return words;
        }

        private static uint[] Run(ushort opcode, uint function, uint[] block, uint[] a, uint[] b, int resultWords, uint results = VC, uint[]? c = null,
            Action<CpuND500UC>? inspect = null)
        {
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[block.Length + a.Length + b.Length + resultWords + 1];
            int cell = 0;
            for (int i = 0; i < resultWords + 1; i++)
            {
                memory[cell++] = new OracleRunner.MemCell(VC + (uint)(4 * i), 4, c != null && i < c.Length ? c[i] : Untouched);
            }

            for (int i = 0; i < block.Length; i++)
            {
                memory[cell++] = new OracleRunner.MemCell(Block + (uint)(4 * i), 4, block[i]);
            }

            for (int i = 0; i < a.Length; i++)
            {
                memory[cell++] = new OracleRunner.MemCell(VA + (uint)(4 * i), 4, a[i]);
            }

            for (int i = 0; i < b.Length; i++)
            {
                memory[cell++] = new OracleRunner.MemCell(VB + (uint)(4 * i), 4, b[i]);
            }

            OracleRunner.MemCell[] check = new OracleRunner.MemCell[resultWords + 1];
            for (int i = 0; i < check.Length; i++)
            {
                check[i] = new OracleRunner.MemCell(results + (uint)(4 * i), 4, 0);
            }

            OracleState after = OracleRunner.RunMicroOnly([(byte)(opcode >> 8), (byte)opcode, 0x45], new OracleState { B = Local, R = function }, memory, check,
                out uint[] values, budgetOverride: 200000, microInspect: inspect);
            Assert.That(after.P, Is.EqualTo(OracleRunner.Program + 3));
            if (results == VC)
            {
                Assert.That(values[resultWords], Is.EqualTo(Untouched), "the word after the results");
            }

            return values[..resultWords];
        }

        private static void Check(uint function, uint[] block, uint[] a, uint[] b, uint[] expected)
        {
            Assert.That(Run(0xFF4F, function, block, a, b, expected.Length), Is.EqualTo(expected));
        }

        /// <summary>
        /// VADD, VSUB, VMUL and VDIV with a different increment for each vector.
        /// </summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="first">The first result.</param>
        /// <param name="second">The second result.</param>
        /// <param name="third">The third result.</param>
        [TestCase(1u, 7.0, 12.5, -4.0, Description = "VADD")]
        [TestCase(2u, 5.0, 7.5, -12.0, Description = "VSUB, VB - VA")]
        [TestCase(3u, 6.0, 25.0, -32.0, Description = "VMUL")]
        [TestCase(4u, 6.0, 4.0, -2.0, Description = "VDIV, VB / VA")]
        public void TwoVectors(uint function, double first, double second, double third)
        {
            uint[] a = F(1, 99, 2.5, 99, 4);
            uint[] b = F(6, 99, 99, 10, 99, 99, -8);
            Check(function, [VA, 2, VB, 3, VC, 1, 3], a, b, F(first, second, third));
        }

        /// <summary>The result goes in steps of its own, and the words between are left alone.</summary>
        [Test]
        public void TheResultHasItsOwnIncrement()
        {
            Check(1, [VA, 1, VB, 1, VC, 3, 2], F(1, 2), F(10, 20), Words(11.0, 'U', 'U', 22.0));
        }

        /// <summary>VMAX, VMIN, VMAXMG and VMINMG take the larger or the smaller of two elements, by value or by size.</summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="first">The first result.</param>
        /// <param name="second">The second result.</param>
        [TestCase(5u, 3.0, -1.0, Description = "VMAX")]
        [TestCase(6u, -7.0, -2.0, Description = "VMIN")]
        [TestCase(7u, 7.0, 2.0, Description = "VMAXMG")]
        [TestCase(8u, 3.0, 1.0, Description = "VMINMG")]
        public void LargerAndSmaller(uint function, double first, double second)
        {
            Check(function, [VA, 1, VB, 1, VC, 1, 2], F(3, -2), F(-7, -1), F(first, second));
        }

        /// <summary>The functions from one vector to another.</summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="first">The first result.</param>
        /// <param name="second">The second result.</param>
        /// <param name="third">The third result.</param>
        [TestCase(0x22u, 16.0, 6.25, 0.0625, Description = "VSQ, 42B")]
        [TestCase(0x09u, 16.0, -6.25, 0.0625, Description = "VSSQ, 11B")]
        [TestCase(0x0Au, 4.0, 2.5, 0.25, Description = "VABS, 12B")]
        [TestCase(0x0Eu, 4.0, -2.5, 0.25, Description = "VMOV, 16B")]
        [TestCase(0x34u, -4.0, 2.5, -0.25, Description = "VNEG, 64B")]
        public void OneVector(uint function, double first, double second, double third)
        {
            Check(function, [VA, 1, VC, 2, 3], F(4, -2.5, 0.25), [], Words(first, 'U', second, 'U', third));
        }

        /// <summary>VSQRT, 13B. Its first word shifts the exponent with the count 377B, where the ordinary square root has 177777B: both are -1.</summary>
        [Test]
        public void SquareRoot()
        {
            Check(0x0B, [VA, 1, VC, 1, 3], F(4, 6.25, 0.0625), [], F(2, 2.5, 0.25));
        }

        /// <summary>VSWAP, 63B: both vectors are written.</summary>
        [Test]
        public void Swap()
        {
            uint[] block = [VA, 1, VC, 1, 2];
            Assert.That(Run(0xFF4F, 0x33, block, F(1, 2), [], 2, VC, F(3, 4)), Is.EqualTo(F(1, 2)));
            Assert.That(Run(0xFF4F, 0x33, block, F(1, 2), [], 2, VA, F(3, 4)), Is.EqualTo(F(3, 4)));
        }

        /// <summary>
        /// NDFPCV, 17B: to the floating point of an IBM machine, 4 bits to a step of the exponent and the exponent biased by 64. The exponent chooses
        /// a word of a table (JMPREL), and CAR is read to give the length of the shift.
        /// </summary>
        [Test]
        public void ToIbm()
        {
            // 1.0 is 41100000 hexadecimal, -118.625 is C276A000: the example every book on it has.
            Check(0x0F, [VA, 1, VC, 1, 4], F(1, -118.625, 0, 0.5), [], [0x41100000, 0xC276A000, 0, 0x40800000]);
        }

        /// <summary>IBM#FPCV, 20B: the other way.</summary>
        [Test]
        public void FromIbm()
        {
            Check(0x10, [VA, 1, VC, 1, 6], [0x41100000, 0xC276A000, 0, 0x40800000, 0x41200000, 0x41400000], [], F(1, -118.625, 0, 0.5, 2, 4));
        }

        /// <summary>The functions from a vector to one number.</summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="expected">The result.</param>
        [TestCase(0x11u, 2.5, Description = "SVE, 21B")]
        [TestCase(0x35u, 7.5, Description = "SVEMG, 65B")]
        [TestCase(0x36u, 23.25, Description = "SVESQ, 66B")]
        [TestCase(0x12u, 10.75, Description = "SVS, 22B")]
        [TestCase(0x13u, 2.5, Description = "VAVGABS, 23B")]
        public void Sums(uint function, double expected)
        {
            Check(function, [VA, 2, VC, 3], F(4, 99, -2.5, 99, 1), [], [F(expected)]);
        }

        /// <summary>
        /// The largest and the smallest element, and its place. The place is a floating number in a REAL array, and counts elements of the
        /// array, not steps: the third step with increment 2 is 5.
        /// </summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="value">The element.</param>
        /// <param name="place">Its place.</param>
        [TestCase(0x14u, 5.0, 5.0, Description = "MAXV, 24B")]
        [TestCase(0x15u, -7.0, 3.0, Description = "MINV, 25B")]
        [TestCase(0x16u, 7.0, 3.0, Description = "MAXMGV, 26B")]
        [TestCase(0x17u, 1.0, 7.0, Description = "MINMGV, 27B")]
        public void Extremes(uint function, double value, double place)
        {
            Check(function, [VA, 2, VC, 4], F(4, 99, -7, 99, 5, 99, 1), [], F(value, place));
        }

        /// <summary>MAXMIN, 30B, and MXMNMG, 31B: both at once.</summary>
        [Test]
        public void BothExtremes()
        {
            Check(0x18, [VA, 1, VC, 4], F(4, -7, 5, 1), [], F(5, -7, 3, 2));
            Check(0x19, [VA, 1, VC, 4], F(4, -7, 5, 1), [], F(7, 1, 2, 4));
        }

        /// <summary>A vector and a scalar. The block has the address of the scalar: 013110B reads it.</summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="first">The first result.</param>
        /// <param name="second">The second result.</param>
        [TestCase(0x1Au, 7.0, 1.0, Description = "VSADD, 32B")]
        [TestCase(0x1Bu, 12.0, -6.0, Description = "VSMUL, 33B")]
        [TestCase(0x1Cu, 0.75, -1.5, Description = "VDIVS, 34B: the scalar divided by the element")]
        public void Scalar(uint function, double first, double second)
        {
            Check(function, [VA, 1, VB, VC, 1, 2], F(4, -2), [F(3)], F(first, second));
        }

        /// <summary>DOTPR, 35B.</summary>
        [Test]
        public void DotProduct()
        {
            Check(0x1D, [VA, 1, VB, 2, VC, 3], F(1, 2, 3), F(4, 99, 5, 99, 6), [F(32)]);
        }

        /// <summary>VCLR, 36B.</summary>
        [Test]
        public void Clear()
        {
            Check(0x1E, [VC, 2, 3], [], [], Words(0, 'U', 0, 'U', 0));
        }

        /// <summary>CONV, 37B and 67B: each result is the sum of the products from one place further on in VA.</summary>
        [Test]
        public void Convolution()
        {
            // 1*10+2*100=210, 2*10+3*100=320, 3*10+4*100=430
            Check(0x1F, [VA, 1, VB, 1, VC, 1, 3, 2], F(1, 2, 3, 4), F(10, 100), F(210, 320, 430));
        }

        /// <summary>CVMUL, 40B: (1+2i)(3+4i) = -5+10i, and with the conjugate of the first (1-2i)(3+4i) = 11-2i.</summary>
        /// <param name="conjugate">1 or -1.</param>
        /// <param name="real">The real part.</param>
        /// <param name="imaginary">The imaginary part.</param>
        [TestCase(1, -5.0, 10.0)]
        [TestCase(-1, 11.0, -2.0)]
        public void ComplexMultiply(int conjugate, double real, double imaginary)
        {
            Check(0x20, [VA, 2, VB, 2, VC, 2, 2, (uint)conjugate], F(1, 2, 2, 4), F(3, 4, 3, 4), F(real, imaginary, 2 * real, 2 * imaginary));
        }

        /// <summary>VTAPER, 41B: up to 1 or down to 0.</summary>
        [Test]
        public void Taper()
        {
            Check(0x21, [VA, VC, 4, 1], F(8, 8, 8, 8), [], F(2, 4, 6, 8));
            Check(0x21, [VA, VC, 4, 0], F(8, 8, 8, 8), [], F(6, 4, 2, 0));
        }

        /// <summary>VSMADD, 53B: a vector times a scalar, plus a vector. Here the block has the scalar itself.</summary>
        [Test]
        public void MultiplyAndAdd()
        {
            Check(0x2B, [VA, 1, F(3), VB, 2, VC, 1, 2], F(4, -2), F(1, 99, 2), F(13, -4));
        }

        /// <summary>PREDICT, 46B: 1, zeros up to N, and then VA times -1.</summary>
        [Test]
        public void Predict()
        {
            Check(0x26, [VA, VC, 3, 2], F(4, -2), [], F(1, 0, 0, -4, 2));
        }

        /// <summary>VFLNZ, 51B: the places of the first and the last element that is not zero, as floating numbers.</summary>
        [Test]
        public void FirstAndLastNotZero()
        {
            Check(0x29, [VA, VC, VC + 4, 5], F(0, 3, 0, 4, 0), [], F(2, 4));
        }

        /// <summary>VXPND, 52B: from (1, 10) and (4, 40) to a value for each of the arguments 1 to 4.</summary>
        [Test]
        public void Expand()
        {
            uint[] result = Run(0xFF4F, 0x2A, [VA, VC, 4, VC + 0x40], F(1, 10, 4, 40), [], 4);
            Assert.That(result, Is.EqualTo(F(10, 20, 30, 40)));
        }

        /// <summary>VMNO, 44B: on a straight line between two samples.</summary>
        [Test]
        public void LinearInterpolation()
        {
            Check(0x24, [VA, VB, VC, 3, 2], F(10, 20, 40), F(1.5, 2.25), F(15, 25));
        }

        /// <summary>VSIN, 14B, and VCOS, 15B: at 0, a sixth, a third and a half of pi, right to the last bit but one.</summary>
        /// <param name="function">The number of the function.</param>
        /// <param name="cosine">Whether it is the cosine.</param>
        [TestCase(0x0Cu, false)]
        [TestCase(0x0Du, true)]
        public void SineAndCosine(uint function, bool cosine)
        {
            uint[] result = Run(0xFF4F, function, [VA, 1, VC, 1, 4], F(0, Math.PI / 6, Math.PI / 3, -Math.PI / 2), [], 4);
            for (int i = 0; i < result.Length; i++)
            {
                double angle = i == 3 ? -Math.PI / 2 : i * Math.PI / 6;
                Assert.That(Float500.ToDouble(result[i]), Is.EqualTo(cosine ? Math.Cos(angle) : Math.Sin(angle)).Within(2.4e-7), "angle " + i);
            }
        }

        /// <summary>VGEN, 43B: a ramp. The block has the two scalars themselves.</summary>
        [Test]
        public void Ramp()
        {
            Check(0x23, [F(10), F(0.5), VC, 2, 3], [], [], Words(10.0, 'U', 10.5, 'U', 11.0));
        }

        /// <summary>
        /// VNVMOS, 45B: on a straight line near the ends, and in the middle with the eight factors of a filter. With only the fifth sample
        /// different from 0 the value half way to the sixth is the fourth factor of the fourth filter. The seven filters lie behind the block, with
        /// eight words of nothing after each.
        /// </summary>
        [Test]
        public void FilterInterpolation()
        {
            uint[] block = new uint[5 + 7 * 16];
            block[0] = VA;
            block[1] = VB;
            block[2] = VC;
            block[3] = 10;
            F(-0.00346141, 0.03929961, -0.14670730, 0.61239052, 0.61239052, -0.14670724, 0.03929964, -0.00346142).CopyTo(block, 5 + 3 * 16);
            block[4] = 3;
            Check(0x25, block, F(1, 4, 9, 16, 25, 36, 49, 64, 81, 100), F(1.5, 5, 9.5), F(2.5, 25, 81));
            block[4] = 2;
            Check(0x25, block, F(0, 0, 0, 0, 1, 0, 0, 0, 0, 0), F(5.5, 9), F(0.61239052, 0));
        }

        /// <summary>APMOVE, 60B: whole numbers of 32 or 16 bits to floating and back, and a plain move.</summary>
        /// <param name="format">The format.</param>
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void ConvertAndMove(int format)
        {
            uint[] whole = [5, 0xFFFFFFFD];
            uint[] halves = [0x0005FFFD];
            uint[] from = format switch { 0 or 2 or 5 => whole, 1 => halves, _ => F(5, -3) };
            uint[] to = format switch { 0 or 1 => F(5, -3), 4 => halves, _ => whole };
            Check(0x30, [VA, VC, (uint)format, 2], from, [], to);
        }

        /// <summary>XBTMUX, 177507B with 1: bit n of every word of a swath makes line n of the picture, the first dot to the left. The masks lie behind the block.</summary>
        [Test]
        public void SwathToScan()
        {
            uint[] block = new uint[3 + 32];
            block[0] = VA;
            block[1] = VC;
            block[2] = 32;
            for (int i = 0; i < 32; i++)
            {
                block[3 + i] = 0x80000000u >> i;
            }

            uint[] swath = new uint[32];
            swath[0] = 0x80000001;
            swath[31] = 0x40000000;
            uint[] lines = new uint[32];
            lines[0] = 0x80000000;
            lines[1] = 0x00000001;
            lines[31] = 0x80000000;
            Assert.That(Run(0xFF47, 1, block, swath, [], 32), Is.EqualTo(lines));
        }

        /// <summary>IMGBLD, 177507B with 2: a run of bits in each word, and what is left over for the next one. The runs of 0 to 32 bits lie behind the block.</summary>
        [Test]
        public void ImageBuild()
        {
            uint[] block = new uint[4 + 33];
            block[0] = VA;
            block[1] = VB;
            block[2] = 4;
            block[3] = VC;
            for (int i = 1; i < 33; i++)
            {
                block[4 + i] = uint.MaxValue << (32 - i);
            }

            uint[] places = [4, 28, 40, 3];
            uint[] counts = [8, 8, 5, 0];
            uint[] picture = [0x80000000, 0, 0, 7];
            Assert.That(Run(0xFF47, 2, block, places, counts, 4, VC, picture), Is.EqualTo(new uint[] { 0x8FF00000, 0x0000000F, 0, 7 }));
            Assert.That(Run(0xFF47, 2, block, places, counts, 4, VA, picture), Is.EqualTo(new uint[] { 0, 0, 8, 3 }));
            Assert.That(Run(0xFF47, 2, block, places, counts, 4, VB, picture), Is.EqualTo(new uint[] { 0, 4, 5, 0 }));
        }

        /// <summary>
        /// The microprogram has a table with a word for each number up to 70B. A larger one is an illegal instruction: the word does not run to its end.
        /// </summary>
        /// <param name="opcode">The instruction.</param>
        /// <param name="function">The number of the function.</param>
        [TestCase((ushort)0xFF4F, 0x40u)]
        [TestCase((ushort)0xFF4F, 0u)]
        [TestCase((ushort)0xFF4F, 0x38u, Description = "70B has a word in the table, 012730B, which is the illegal instruction")]
        [TestCase((ushort)0xFF47, 3u, Description = "177507B has words in its table for 3 and 4 too, 012632B and 012633B, which are the illegal instruction")]
        [TestCase((ushort)0xFF47, 4u)]
        [TestCase((ushort)0xFF47, 5u)]
        [TestCase((ushort)0xFF4D, 1u, Description = "177515B, the double precision functions, are not in this microprogram")]
        public void NotAFunction(ushort opcode, uint function)
        {
            int illegal = 0;
            try
            {
                OracleRunner.RunMicroOnly([(byte)(opcode >> 8), (byte)opcode, 0x45], new OracleState { B = Local, R = function }, null, null, out _,
                    budgetOverride: 100, microPerTick: cpu => illegal += cpu.State.Mpc == Convert.ToInt32("453", 8) ? 1 : 0);
            }
            catch (InvalidOperationException)
            {
                // The instruction ends in the trap routine, not at the next one.
            }

            Assert.That(illegal, Is.GreaterThan(0));
        }

        /// <summary>
        /// VADD, VSUB, VMUL and VDIV when one element overflows, underflows or is divided by zero: the function stores what the remarks say, sets
        /// the bit in status register 1 and goes on with the next element.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Read in the microprogram; the manual says nothing about it. An overflow gives the largest number with the sign of the result and bit 14
        /// (012773B, 013004B, 013016B, 013033B, 012741B). VMUL and VDIV also look for an underflow, which gives zero with the sign and bit 13 (013017B, 013034B); VADD
        /// and VSUB do not look for it.
        /// </para>
        /// <para>
        /// VDIV looks at the divisor first (013025B, 013026B). A number divided by zero gives the largest number with the sign of the number, and zero
        /// divided by zero gives zero; both set bit 12 (013035B to 013037B). Zero divided by a number is stored as zero without the division (013040B).
        /// </para>
        /// </remarks>
        /// <param name="function">
        /// The number of the function.
        /// </param>
        /// <param name="a">
        /// The middle element of VA.
        /// </param>
        /// <param name="b">
        /// The middle element of VB.
        /// </param>
        /// <param name="expected">
        /// The middle element of the result.
        /// </param>
        /// <param name="status">
        /// The bit of status register 1.
        /// </param>
        [TestCase(1u, 0x7FC00000u, 0x7FC00000u, 0x7FFFFFFFu, 1u << 14, Description = "VADD, overflow")]
        [TestCase(1u, 0xFFC00000u, 0xFFC00000u, 0xFFFFFFFFu, 1u << 14, Description = "VADD, overflow of a negative sum")]
        [TestCase(2u, 0xFFC00000u, 0x7FC00000u, 0x7FFFFFFFu, 1u << 14, Description = "VSUB, overflow")]
        [TestCase(2u, 0x7FC00000u, 0xFFC00000u, 0xFFFFFFFFu, 1u << 14, Description = "VSUB, overflow of a negative difference")]
        [TestCase(3u, 0x7EC00000u, 0x7EC00000u, 0x7FFFFFFFu, 1u << 14, Description = "VMUL, overflow")]
        [TestCase(3u, 0xFEC00000u, 0x7EC00000u, 0xFFFFFFFFu, 1u << 14, Description = "VMUL, overflow of a negative product")]
        [TestCase(3u, 0x01C00000u, 0x01C00000u, 0u, 1u << 13, Description = "VMUL, underflow")]
        [TestCase(3u, 0x81C00000u, 0x01C00000u, 0x80000000u, 1u << 13, Description = "VMUL, underflow of a negative product")]
        [TestCase(4u, 0xFEC00000u, 0x01C00000u, 0x80000000u, 1u << 13, Description = "VDIV, underflow of a negative quotient")]
        [TestCase(4u, 0x01C00000u, 0x7EC00000u, 0x7FFFFFFFu, 1u << 14, Description = "VDIV, overflow")]
        [TestCase(4u, 0x81C00000u, 0x7EC00000u, 0xFFFFFFFFu, 1u << 14, Description = "VDIV, overflow of a negative quotient")]
        [TestCase(4u, 0x7EC00000u, 0x01C00000u, 0u, 1u << 13, Description = "VDIV, underflow")]
        [TestCase(4u, 0u, 0x40A00000u, 0x7FFFFFFFu, 1u << 12, Description = "VDIV, 3 divided by zero")]
        [TestCase(4u, 0u, 0xC0A00000u, 0xFFFFFFFFu, 1u << 12, Description = "VDIV, -3 divided by zero")]
        [TestCase(4u, 0u, 0u, 0u, 1u << 12, Description = "VDIV, zero divided by zero")]
        [TestCase(4u, 0x40A00000u, 0u, 0u, 0u, Description = "VDIV, zero divided by 3")]
        public void ElementOutOfRange(uint function, uint a, uint b, uint expected, uint status)
        {
            const uint Errors = (1u << 12) | (1u << 13) | (1u << 14);
            uint before = F(function switch { 1 => 10, 2 => 6, 3 => 16, _ => 4 });
            uint after = F(function switch { 1 => 20, 2 => 12, 3 => 64, _ => 4 });
            uint seen = 0;
            uint[] result = Run(0xFF4F, function, [VA, 1, VB, 1, VC, 1, 3], [F(2), a, F(4)], [F(8), b, F(16)], 3, inspect: cpu => seen = cpu.Regs.S1 & Errors);
            Assert.That((result[0].ToString("X8"), result[1].ToString("X8"), result[2].ToString("X8"), seen.ToString("X")),
                Is.EqualTo((before.ToString("X8"), expected.ToString("X8"), after.ToString("X8"), status.ToString("X"))));
        }

        /// <summary>
        /// VSMUL, VSQ and VSSQ when one product is out of range: the word that stores the element takes what the arithmetic unit gives, the bit in status
        /// register 1 is set and the next element follows.
        /// </summary>
        /// <remarks>
        /// 013142B and 014105B store and ask for MFUFO, 012736B asks for MFU: 012740B sets bit 13, 012741B sets bit 14. An underflow gives zero with the
        /// sign of the product (ND-05.009.4, 7.2.5 and the description of the trap), an overflow all ones with the sign (the table on 5014 sheet 5).
        /// </remarks>
        /// <param name="function">
        /// The number of the function.
        /// </param>
        /// <param name="element">
        /// The middle element.
        /// </param>
        /// <param name="scalar">
        /// The scalar of VSMUL.
        /// </param>
        /// <param name="expected">
        /// The middle element of the result.
        /// </param>
        /// <param name="status">
        /// The bit of status register 1.
        /// </param>
        [TestCase(0x1Bu, 0x7EC00000u, 0x7EC00000u, 0x7FFFFFFFu, 1u << 14, Description = "VSMUL, overflow")]
        [TestCase(0x1Bu, 0xFEC00000u, 0x7EC00000u, 0xFFFFFFFFu, 1u << 14, Description = "VSMUL, overflow of a negative product")]
        [TestCase(0x1Bu, 0x01C00000u, 0x01C00000u, 0u, 1u << 13, Description = "VSMUL, underflow")]
        [TestCase(0x1Bu, 0x81C00000u, 0x01C00000u, 0x80000000u, 1u << 13, Description = "VSMUL, underflow of a negative product")]
        [TestCase(0x22u, 0x7EC00000u, 0u, 0x7FFFFFFFu, 1u << 14, Description = "VSQ, overflow")]
        [TestCase(0x22u, 0x81C00000u, 0u, 0u, 1u << 13, Description = "VSQ, underflow")]
        [TestCase(0x09u, 0xFEC00000u, 0u, 0xFFFFFFFFu, 1u << 14, Description = "VSSQ, overflow")]
        [TestCase(0x09u, 0x81C00000u, 0u, 0x80000000u, 1u << 13, Description = "VSSQ, underflow")]
        public void ProductOutOfRange_IsStoredAsTheUnitGivesIt(uint function, uint element, uint scalar, uint expected, uint status)
        {
            const uint Errors = (1u << 12) | (1u << 13) | (1u << 14);
            uint seen = 0;
            uint[] block = function == 0x1B ? [VA, 1, VB, VC, 1, 3] : [VA, 1, VC, 1, 3];
            uint around = function == 0x1B ? F(Float500.ToDouble(scalar) * 3) : F(9);
            uint[] result = Run(0xFF4F, function, block, [F(3), element, F(3)], [scalar], 3, inspect: cpu => seen = cpu.Regs.S1 & Errors);
            Assert.That((result[0].ToString("X8"), result[1].ToString("X8"), result[2].ToString("X8"), seen.ToString("X")),
                Is.EqualTo((around.ToString("X8"), expected.ToString("X8"), around.ToString("X8"), status.ToString("X"))));
        }

        /// <summary>
        /// VAVGABS when the sum is too large: it stays at the largest number, which is then divided by the count, and bit 14 of status register 1 is set (014447B,
        /// 014450B, 012741B).
        /// </summary>
        [Test]
        public void SumOutOfRange_IsTheLargestNumber()
        {
            const uint Errors = (1u << 12) | (1u << 13) | (1u << 14);
            uint seen = 0;
            uint[] result = Run(0xFF4F, 0x13, [VA, 1, VC, 3], [0x7FC00000, 0xFFC00000, F(1)], [], 1, inspect: cpu => seen = cpu.Regs.S1 & Errors);
            Assert.That((result[0].ToString("X8"), seen), Is.EqualTo((F(Float500.ToDouble(0x7FFFFFFF) / 3).ToString("X8"), 1u << 14)));
        }

        /// <summary>
        /// VDIVS, the scalar divided by each element, when one quotient is out of range or the element is zero.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram (013170B to 013203B). An overflow gives the largest number with the sign of the quotient and bit 14 of status
        /// register 1, an underflow gives zero and bit 13. A division by zero sets bit 12 and stores zero, also when the scalar is not zero: the word
        /// that chooses between zero and the largest number (013176B) looks at the element, which is zero here, where VDIV looks at the number that is
        /// divided (013035B).
        /// </remarks>
        /// <param name="scalar">
        /// The scalar.
        /// </param>
        /// <param name="element">
        /// The middle element.
        /// </param>
        /// <param name="expected">
        /// The middle element of the result.
        /// </param>
        /// <param name="status">
        /// The bit of status register 1.
        /// </param>
        [TestCase(0x7EC00000u, 0x01C00000u, 0x7FFFFFFFu, 1u << 14, Description = "overflow")]
        [TestCase(0xFEC00000u, 0x01C00000u, 0xFFFFFFFFu, 1u << 14, Description = "overflow of a negative quotient")]
        [TestCase(0x01C00000u, 0x7EC00000u, 0u, 1u << 13, Description = "underflow")]
        [TestCase(0x81C00000u, 0x7EC00000u, 0x80000000u, 1u << 13, Description = "underflow of a negative quotient")]
        [TestCase(0x40A00000u, 0u, 0u, 1u << 12, Description = "3 divided by zero")]
        [TestCase(0xC0A00000u, 0u, 0u, 1u << 12, Description = "-3 divided by zero")]
        [TestCase(0u, 0u, 0u, 1u << 12, Description = "zero divided by zero")]
        public void ScalarDividedByAnElementOutOfRange(uint scalar, uint element, uint expected, uint status)
        {
            const uint Errors = (1u << 12) | (1u << 13) | (1u << 14);
            uint seen = 0;
            uint[] result = Run(0xFF4F, 0x1C, [VA, 1, VB, VC, 1, 3], [0x40C00000, element, 0x40C00000], [scalar], 3, inspect: cpu => seen = cpu.Regs.S1 & Errors);
            Assert.That((result[1].ToString("X8"), seen.ToString("X")), Is.EqualTo((expected.ToString("X8"), status.ToString("X"))));
            Assert.That(result[0], Is.EqualTo(result[2]), "the elements before and after");
            Assert.That(result[0], Is.Not.EqualTo(Untouched), "the element before is written");
        }

        /// <summary>
        /// VSQRT of an element that is zero or negative: both give zero, and the negative one sets bit 11 of status register 1, invalid operation.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram (014004B, 014005B, 014023B to 014032B); the manual says nothing about it.
        /// </remarks>
        /// <param name="element">
        /// The second element.
        /// </param>
        /// <param name="invalid">
        /// Whether bit 11 is set.
        /// </param>
        [TestCase(0.0, false)]
        [TestCase(-4.0, true)]
        public void SquareRootOfZeroOrLess(double element, bool invalid)
        {
            uint seen = 0;
            uint[] result = Run(0xFF4F, 0x0B, [VA, 1, VC, 1, 3], F(4, element, 9), [], 3, inspect: cpu => seen = cpu.Regs.S1 & (1u << 11));
            Assert.That(result, Is.EqualTo(F(2, 0, 3)));
            Assert.That(seen != 0, Is.EqualTo(invalid));
        }

        /// <summary>
        /// VSQRT that ends with an element of zero: the function ends there too, by another word than after a root (014032B).
        /// </summary>
        [Test]
        public void SquareRootOfZero_Last()
        {
            Assert.That(Run(0xFF4F, 0x0B, [VA, 1, VC, 1, 3], F(4, 9, 0), [], 3), Is.EqualTo(F(2, 3, 0)));
        }

        /// <summary>
        /// VSIN and VCOS of an angle that is too large: the result is zero and bit 16 of status register 1 is set, illegal operand value.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram: the angle, plus a quarter turn for the cosine, is compared with the constant in 014313B, about 65537.6
        /// (014320B, 014321B, 014354B, 014355B). The manual says nothing about it.
        /// </remarks>
        /// <param name="function">
        /// The number of the function.
        /// </param>
        /// <param name="angle">
        /// The second element.
        /// </param>
        /// <param name="tooLarge">
        /// Whether the angle is refused.
        /// </param>
        [TestCase(0x0Cu, 65000.0, false)]
        [TestCase(0x0Cu, 66000.0, true)]
        [TestCase(0x0Cu, -66000.0, true)]
        [TestCase(0x0Du, 65000.0, false)]
        [TestCase(0x0Du, 66000.0, true)]
        [TestCase(0x0Du, -66000.0, true)]
        public void SineAndCosineOfATooLargeAngle(uint function, double angle, bool tooLarge)
        {
            uint seen = 0;
            uint[] result = Run(0xFF4F, function, [VA, 1, VC, 1, 3], F(0, angle, 0), [], 3, inspect: cpu => seen = cpu.Regs.S1 & (1u << 16));
            Assert.That(result[0], Is.EqualTo(result[2]).And.Not.EqualTo(Untouched), "the elements before and after, both of the angle 0");
            Assert.That((result[1] == 0, seen != 0), Is.EqualTo((tooLarge, tooLarge)));
        }

        /// <summary>
        /// To IBM numbers, function 17B: four powers of two in a row, one for each place the binary exponent can have inside a hexadecimal digit.
        /// </summary>
        [Test]
        public void ToIbm_EveryPlaceInADigit()
        {
            Check(0x0F, [VA, 1, VC, 1, 4], F(1, 2, 4, 8), [], [0x41100000, 0x41200000, 0x41400000, 0x41800000]);
        }

        /// <summary>
        /// To IBM numbers at the upper end: an IBM number goes to 16 to the power 63, which is 2 to the power 252, and this machine's numbers go further.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram: the exponent is made in the top byte together with the sign, and the word that sees that it is too large looks
        /// for an overflow of that sum as a number with a sign (013667B). A positive number that is too large gives the largest IBM number (013664B,
        /// 013665B). For a negative one the sum goes round to zero without such an overflow, and the result is a small positive number.
        /// </remarks>
        /// <param name="number">
        /// The number, in this machine's format.
        /// </param>
        /// <param name="expected">
        /// The IBM number.
        /// </param>
        [TestCase(0x7F000000u, 0x7F800000u, Description = "2 to the power 251, the largest power that fits")]
        [TestCase(0xFF000000u, 0xFF800000u, Description = "the same, negative")]
        [TestCase(0x7F400000u, 0x7FFFFFFFu, Description = "2 to the power 252")]
        [TestCase(0x7FC00000u, 0x7FFFFFFFu, Description = "2 to the power 254")]
        [TestCase(0xFF400000u, 0x00100000u, Description = "minus 2 to the power 252")]
        public void ToIbm_AtTheUpperEnd(uint number, uint expected)
        {
            uint[] result = Run(0xFF4F, 0x0F, [VA, 1, VC, 1, 3], [F(1), number, F(1)], [], 3);
            Assert.That((result[0].ToString("X8"), result[1].ToString("X8"), result[2].ToString("X8")), Is.EqualTo(("41100000", expected.ToString("X8"), "41100000")));
        }

        /// <summary>
        /// From IBM numbers, function 20B, with every first digit of the fraction: the microprogram has a word for each (013732B to 013750B).
        /// </summary>
        [Test]
        public void FromIbm_EveryFirstDigit()
        {
            uint[] ibm = new uint[15];
            double[] values = new double[15];
            for (uint digit = 1; digit < 16; digit++)
            {
                ibm[digit - 1] = 0x41000000 | (digit << 20);
                values[digit - 1] = digit;
            }

            Check(0x10, [VA, 1, VC, 1, 15], ibm, [], F(values));
        }

        /// <summary>
        /// From an IBM number whose first digit is zero and which is not zero itself: the result is the largest number, with the sign (013731B).
        /// </summary>
        [Test]
        public void FromIbm_FirstDigitZero()
        {
            Check(0x10, [VA, 1, VC, 1, 3], [0x41000000, 0xC1012345, 0x41100000], [], [0x7FFFFFFF, 0xFFFFFFFF, F(1)]);
        }

        /// <summary>
        /// Linear interpolation, function 44B, in the special cases of the listing in the manual (ND-05.013.03, section 4.44).
        /// </summary>
        /// <remarks>
        /// The table is 10, 20, 40, 80 with a count of 3. The cases:
        ///  - places that are zero or negative at the start give zero.
        ///  - a place above the count plus one gives zero.
        ///  - a place smaller than the one before it sets every result so far to zero, once.
        ///  - a place between zero and one gives zero.
        ///  - a place of exactly the count plus one is not refused and takes the element after the table.
        /// </remarks>
        /// <param name="places">
        /// The places to interpolate at, separated by spaces.
        /// </param>
        /// <param name="expected">
        /// The results, separated by spaces.
        /// </param>
        [TestCase("0 -1 1.5 2.25", "0 0 15 25")]
        [TestCase("1.5 5 2.25", "15 0 25")]
        [TestCase("1.5 2.25 1.25 2.5", "0 0 12.5 30")]
        [TestCase("0.5 1.5", "0 15")]
        [TestCase("3.5 4 4.01", "60 80 0")]
        public void LinearInterpolation_SpecialCases(string places, string expected)
        {
            double[] b = Numbers(places);
            Check(0x24, [VA, VB, VC, 3, (uint)b.Length], F(10, 20, 40, 80, 160), F(b), F(Numbers(expected)));
        }

        /// <summary>
        /// Linear interpolation when the first places are equal: the microprogram sets the result of the second of each equal pair to zero and
        /// leaves the first result as it was.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram: 014737B adds one to the index before 014742B writes the zero with it. The listing in the manual
        /// (ND-05.013.03, section 4.44, the loop to label 30) sets the first of each pair to zero, so there the first result becomes zero too.
        /// Here the third result is set to zero and then worked out, because the run of equal places ends there.
        /// </remarks>
        [Test]
        public void LinearInterpolation_EqualPlacesAtTheStart()
        {
            Check(0x24, [VA, VB, VC, 3, 4], F(10, 20, 40, 80), F(1.5, 1.5, 1.5, 2.25), Words('U', 0.0, 15.0, 25.0));
        }

        /// <summary>
        /// Convolution, function 37B, with a filter of no elements: every result is zero (014627B, 014645B).
        /// </summary>
        [Test]
        public void Convolution_EmptyFilter()
        {
            Check(0x1F, [VA, 1, VB, 1, VC, 1, 3, 0], F(1, 2, 3, 4), F(10, 100), F(0, 0, 0));
        }

        /// <summary>
        /// Numbers written in one string, for test cases.
        /// </summary>
        /// <param name="text">
        /// The numbers, separated by spaces.
        /// </param>
        /// <returns>
        /// The numbers.
        /// </returns>
        private static double[] Numbers(string text)
        {
            string[] parts = text.Split(' ');
            double[] values = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                values[i] = double.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
            }

            return values;
        }

        /// <summary>
        /// Sinc interpolation, function 45B, at every eighth between two samples: each eighth has its own row of the filter and its own
        /// microword (015112B to 015120B); a place on a sample copies the sample, and a place in the last sixteenth copies the next one.
        /// </summary>
        /// <remarks>
        /// The samples are zero except for the fifth, which is one, so each result is the fourth number of the row used. The rows are the
        /// ones in the listing in the manual (ND-05.013.03, section 4.45).
        /// </remarks>
        [Test]
        public void FilterInterpolation_EveryEighth()
        {
            Check(0x25, FilterBlock(10, 9), F(0, 0, 0, 0, 1, 0, 0, 0, 0, 0), F(5, 5.125, 5.25, 5.375, 5.5, 5.625, 5.75, 5.875, 5.97),
                F(1, 0.97214937, 0.89166689, 0.76733017, 0.61239052, 0.44274879, 0.27481735, 0.12341386, 0));
        }

        /// <summary>
        /// Sinc interpolation: where the place is rounded to the nearest eighth. The samples are the squares of 1 to 10.
        /// </summary>
        /// <remarks>
        /// The listing takes half plus the fraction in eighths and drops what is after the point. 5.94, 6.03 and 6.04 all give the sixth
        /// sample, 36.
        /// </remarks>
        [Test]
        public void FilterInterpolation_RoundsToTheNearestEighth()
        {
            Check(0x25, FilterBlock(10, 5), F(1, 4, 9, 16, 25, 36, 49, 64, 81, 100), F(5, 5.94, 6, 6.03, 6.04), F(25, 36, 36, 36, 36));
        }

        /// <summary>
        /// Sinc interpolation in the special cases of the listing in the manual: the samples are the squares of 1 to 12 with a count of 10.
        /// </summary>
        /// <remarks>
        /// The cases:
        ///  - a place above the count plus one gives zero.
        ///  - a place between zero and one gives zero.
        ///  - a place with fewer than four samples after it is interpolated on a straight line.
        ///  - a place of exactly the count plus one is not refused.
        /// </remarks>
        /// <param name="places">
        /// The places, separated by spaces.
        /// </param>
        /// <param name="expected">
        /// The results, separated by spaces.
        /// </param>
        [TestCase("10.5 12 11", "110.5 0 121")]
        [TestCase("0.5 10.5 11 11.01", "0 110.5 121 0")]
        public void FilterInterpolation_SpecialCases(string places, string expected)
        {
            double[] b = Numbers(places);
            Check(0x25, FilterBlock(10, b.Length), F(1, 4, 9, 16, 25, 36, 49, 64, 81, 100, 121, 144), F(b), F(Numbers(expected)));
        }

        /// <summary>
        /// Sinc interpolation: places that are zero or negative at the start give zero, and a place smaller than the one before it sets
        /// every result so far to zero.
        /// </summary>
        /// <param name="places">
        /// The places, separated by spaces.
        /// </param>
        /// <param name="zeros">
        /// How many results at the start are zero.
        /// </param>
        [TestCase("0 -1 5.5 6.5", 2)]
        [TestCase("5.5 6.5 4.5 6.5", 2)]
        public void FilterInterpolation_ZerosAtTheStart(string places, int zeros)
        {
            double[] b = Numbers(places);
            uint[] result = Run(0xFF4F, 0x25, FilterBlock(10, b.Length), F(1, 4, 9, 16, 25, 36, 49, 64, 81, 100, 121, 144), F(b), b.Length);
            for (int i = 0; i < result.Length; i++)
            {
                if (i < zeros)
                {
                    Assert.That(result[i], Is.Zero, "result " + i);
                }
                else
                {
                    Assert.That(Float500.ToDouble(result[i]), Is.EqualTo(b[i] * b[i]).Within(0.2), "result " + i);
                }
            }
        }

        /// <summary>
        /// Sinc interpolation when the first places are equal: the microprogram sets the first result to zero and leaves the second as it was.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram: 015050B writes the zero with index register 2, which stays at one through the loop 015045B to 015052B.
        /// The listing in the manual (ND-05.013.03, section 4.45, the loop to label 30) sets the first of each equal pair to zero, so there
        /// the second result becomes zero too.
        /// </remarks>
        [Test]
        public void FilterInterpolation_EqualPlacesAtTheStart()
        {
            uint[] result = Run(0xFF4F, 0x25, FilterBlock(10, 4), F(1, 4, 9, 16, 25, 36, 49, 64, 81, 100, 121, 144), F(5.5, 5.5, 5.5, 6.5), 4);
            Assert.That((result[0], result[1]), Is.EqualTo((0u, Untouched)));
            Assert.That(Float500.ToDouble(result[2]), Is.EqualTo(30.25).Within(0.2));
            Assert.That(Float500.ToDouble(result[3]), Is.EqualTo(42.25).Within(0.2));
        }

        /// <summary>
        /// The argument block of the sinc interpolation with the seven rows of the filter from the listing in the manual.
        /// </summary>
        /// <param name="samples">
        /// The count of samples.
        /// </param>
        /// <param name="places">
        /// The count of places.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        private static uint[] FilterBlock(uint samples, int places)
        {
            uint[] block = new uint[5 + 7 * 16];
            block[0] = VA;
            block[1] = VB;
            block[2] = VC;
            block[3] = samples;
            block[4] = (uint)places;
            F(-0.00442400, 0.02585229, -0.08848375, 0.97214937, 0.12341321, -0.03566697, 0.00774525, -0.00007569).CopyTo(block, 5);
            F(-0.00583580, 0.0402596, -0.14005053, 0.89166689, 0.27481657, -0.07685405, 0.01818759, -0.00057665).CopyTo(block, 5 + 16);
            F(-0.00514438, 0.04393956, -0.15734833, 0.76733017, 0.44274765, -0.11675274, 0.02960985, -0.00174663).CopyTo(block, 5 + 2 * 16);
            F(-0.00346141, 0.03929961, -0.14670730, 0.61239052, 0.61239052, -0.14670724, 0.03929964, -0.00346142).CopyTo(block, 5 + 3 * 16);
            F(-0.001746630, 0.02960985, -0.11675292, 0.44274879, 0.76732922, -0.15734845, 0.04393965, -0.00514441).CopyTo(block, 5 + 4 * 16);
            F(-0.00057664, 0.01818759, -0.07685423, 0.27481735, 0.89166594, -0.14005071, 0.04025969, -0.00583582).CopyTo(block, 5 + 5 * 16);
            F(-0.00007568, 0.00774526, -0.03566715, 0.12341386, 0.97214890, -0.08848411, 0.02585241, -0.00442402).CopyTo(block, 5 + 6 * 16);
            return block;
        }

        /// <summary>
        /// First and last element that is not zero, function 51B, at the ends: a vector of only zeros gives the count as the first and one as
        /// the last, as the listing in the manual has it (ND-05.013.03, section 4.47; 015201B and 015202B).
        /// </summary>
        /// <param name="elements">
        /// The five elements, separated by spaces.
        /// </param>
        /// <param name="first">
        /// The first index.
        /// </param>
        /// <param name="last">
        /// The last index.
        /// </param>
        [TestCase("0 0 0 0 0", 5, 1)]
        [TestCase("0 0 0 0 7", 5, 5)]
        [TestCase("7 0 0 0 0", 1, 1)]
        public void FirstAndLastNotZero_AtTheEnds(string elements, double first, double last)
        {
            Check(0x29, [VA, VC, VC + 4, 5], F(Numbers(elements)), [], F(first, last));
        }

        /// <summary>
        /// Expand, function 52B, with two arguments that are equal: the slope is a division by zero. Bit 12 of status register 1 is set, and
        /// the one result of that piece is the function value itself, because the slope is multiplied by a distance of zero.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram (015244B, 015245B, 015247B, 015250B); the manual's listing (section 4.46) has the division and says
        /// nothing about a divisor of zero.
        /// </remarks>
        /// <param name="pairs">
        /// The pairs of argument and function value, separated by spaces.
        /// </param>
        /// <param name="expected">
        /// The four results, separated by spaces.
        /// </param>
        /// <param name="divisionByZero">
        /// Whether bit 12 is set.
        /// </param>
        [TestCase("1 10 1 40 4 70", "10 50 60 70", true)]
        [TestCase("1 10 1 10 4 40", "10 20 30 40", true)]
        [TestCase("1 10 2 20 4 40", "10 20 30 40", false)]
        public void Expand_EqualArguments(string pairs, string expected, bool divisionByZero)
        {
            uint seen = 0;
            uint[] result = Run(0xFF4F, 0x2A, [VA, VC, 6, VC + 0x40], F(Numbers(pairs)), [], 5, inspect: cpu => seen = cpu.Regs.S1 & (1u << 12));
            Assert.That(result, Is.EqualTo(Words(Numbers(expected)[0], Numbers(expected)[1], Numbers(expected)[2], Numbers(expected)[3], 'U')));
            Assert.That(seen != 0, Is.EqualTo(divisionByZero));
        }

        /// <summary>
        /// The setup of the transforms, function 54B: a count that is zero, not a power of two or above 2 to the power 20 is refused.
        /// The K flag is set, index register 0 and the angle in A0 are zero, and nothing is written.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram (015524B, 015531B to 015534B, 015560B to 015562B). The count is the word at 244B of the block and the
        /// direction the word at 250B. A count that is accepted gives the number of doublings in index register 0, the halves of the count
        /// in the table, and K off.
        /// </remarks>
        /// <param name="count">
        /// The count of elements.
        /// </param>
        /// <param name="doublings">
        /// The number of doublings, or -1 when the count is refused.
        /// </param>
        [TestCase(0u, -1)]
        [TestCase(3u, -1)]
        [TestCase(6u, -1)]
        [TestCase(1u << 21, -1)]
        [TestCase(2u, 1)]
        [TestCase(8u, 3)]
        [TestCase(1u << 20, 20)]
        public void TransformSetup_Count(uint count, int doublings)
        {
            uint[] block = new uint[43];
            block[0] = VC;
            block[41] = count;
            block[42] = 1;
            uint k = 0, x0 = 0xFFFFFFFF, angle = 0xFFFFFFFF;
            uint[] result = Run(0xFF4F, 0x2C, block, [], [], 20, inspect: cpu =>
            {
                k = cpu.Regs.S1 & (1u << 8);
                x0 = cpu.Regs.X[0];
                angle = cpu.Regs.Am[0];
            });
            if (doublings < 0)
            {
                Assert.That((k != 0, x0, angle, result[0]), Is.EqualTo((true, 0u, 0u, Untouched)));
                return;
            }

            Assert.That((k != 0, x0), Is.EqualTo((false, (uint)doublings)));
            Assert.That(Float500.ToDouble(angle), Is.EqualTo(2 * Math.PI / count).Within(2 * Math.PI / count * 1e-6), "the angle of one step");
            for (int i = 0; i < 20; i++)
            {
                Assert.That(result[i], Is.EqualTo(i < doublings ? count >> (i + 1) : Untouched), "table word " + i);
            }
        }

        /// <summary>
        /// Function 62B, the last pass of the transform of real numbers, with K off: the microprogram works out the cosine and the sine of
        /// index times the step itself (016144B to 016151B) and does not read them from a table.
        /// </summary>
        /// <remarks>
        /// Read in the microprogram (016132B to 016227B). With a the pair at X#0, b the pair at X#1 and s the scale in AM#1, it forms
        /// p = (a.re + b.re) s, q = (a.im - b.im) s, r = (a.im + b.im) s and t = (b.re - a.re) s, and stores
        /// (p + c r - d t, q + c t + d r) in the place of a and (p - c r + d t, c t + d r - q) in the place of b, where c and d are the cosine
        /// and the sine of X#0 times AM#3, both with the other sign when AM#2 is not negative (016152B to 016155B). X#0 then goes up and
        /// X#1 down, until X#0 has reached X#2.
        /// </remarks>
        /// <param name="direction">
        /// What AM#2 holds.
        /// </param>
        [TestCase(-1.0)]
        [TestCase(1.0)]
        public void RealTransformLastPass_WorksOutItsSines(double direction)
        {
            const double Step = 0.3;
            const double Scale = 0.5;
            double[] d = [1, 2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47];
            OracleRunner.MemCell[] memory = new OracleRunner.MemCell[17];
            OracleRunner.MemCell[] check = new OracleRunner.MemCell[16];
            memory[16] = new OracleRunner.MemCell(Block, 4, VA);
            for (int i = 0; i < 16; i++)
            {
                memory[i] = new OracleRunner.MemCell(VA + (uint)(4 * i), 4, Float500.FromDouble(d[i], out _, out _));
                check[i] = new OracleRunner.MemCell(VA + (uint)(4 * i), 4, 0);
            }

            OracleState seed = new OracleState { B = Local, R = 0x32, K = 0 };
            seed.X[0] = 1;
            seed.X[1] = 7;
            seed.X[2] = 4;
            seed.A[1] = Float500.FromDouble(Scale, out _, out _);
            seed.A[2] = Float500.FromDouble(direction, out _, out _);
            seed.A[3] = Float500.FromDouble(Step, out _, out _);
            int worked = 0;
            OracleState after = OracleRunner.RunMicroOnly([0xFF, 0x4F, 0x45], seed, memory, check, out uint[] values, budgetOverride: 200000,
                microInspect: cpu => worked = cpu.ExecCount[0x1C64] + cpu.ExecCount[0x1C69]);
            Assert.That(worked, Is.EqualTo(6), "016144B and 016151B, once for each pair");
            Assert.That(after.X[0], Is.EqualTo(4u));
            Assert.That(after.X[1], Is.EqualTo(4u));

            double[] expected = (double[])d.Clone();
            for (int low = 1, high = 7; low < 4; low++, high--)
            {
                double sign = direction < 0 ? 1 : -1;
                double c = sign * Math.Cos(low * Step);
                double s = sign * Math.Sin(low * Step);
                double p = (d[2 * low] + d[2 * high]) * Scale;
                double q = (d[2 * low + 1] - d[2 * high + 1]) * Scale;
                double r = (d[2 * low + 1] + d[2 * high + 1]) * Scale;
                double t = (d[2 * high] - d[2 * low]) * Scale;
                expected[2 * low] = p + c * r - s * t;
                expected[2 * low + 1] = q + c * t + s * r;
                expected[2 * high] = p - c * r + s * t;
                expected[2 * high + 1] = c * t + s * r - q;
            }

            for (int i = 0; i < 16; i++)
            {
                Assert.That(Float500.ToDouble(values[i]), Is.EqualTo(expected[i]).Within(2e-5), $"word {i}");
            }
        }
    }
}
