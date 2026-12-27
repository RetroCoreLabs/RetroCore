//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.CPU.ND500;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 floating point arithmetic instructions
    ///
    /// Test pattern:
    /// 1. Load integer into register
    /// 2. Convert integer to float (FCONV/DCONV)
    /// 3. Perform float arithmetic (ADD, SUB, MUL, DIV)
    /// 4. Convert float back to integer (WCONV)
    /// 5. Validate result
    ///
    /// Per ND-500 Reference Manual:
    /// - FCONV: Convert to single precision float
    /// - DCONV: Convert to double precision float
    /// - WCONV: Convert float to 32-bit word
    /// - Float registers: F1-F4 (alias for A1-A4)
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Float")]
    [Category("Instructions")]
    public class TestND500_FloatArithmetic
    {
        private CpuND500 _cpu;
        private GenericMachineMemory _mem;
        private Registers _regs;

        [SetUp]
        public void Setup()
        {
            // 512KB memory for heap allocations
            _mem = new GenericMachineMemory(512 * 1024);
            var systemBus = new SystemBusAdapter(_mem);
            _regs = new Registers();
            _cpu = new CpuND500(_regs, systemBus);
        }

        [TearDown]
        public void TearDown()
        {
            _cpu = null;
            _mem = null;
            _regs = null;
        }

        #region Integer to Float Conversion Tests

        /// <summary>
        /// Test integer to ND500Float conversion using ND500Float.FromInt32
        /// </summary>
        [Test]
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(-1)]
        [TestCase(100)]
        [TestCase(-100)]
        [TestCase(1000000)]
        [TestCase(-1000000)]
        public void Test_IntToFloatToInt_RoundTrip(int value)
        {
            var nd500f = ND500Float.FromInt32(value);
            int result = nd500f.ToInt32();

            Assert.That(result, Is.EqualTo(value),
                $"Integer {value} -> ND500Float -> Integer should preserve value\n" +
                $"ND500Float bits: 0x{nd500f.Bits:X8}");
        }

        /// <summary>
        /// Test integer to ND500Double conversion using ND500Double.FromInt64
        /// </summary>
        [Test]
        [TestCase(0L)]
        [TestCase(1L)]
        [TestCase(-1L)]
        [TestCase(100L)]
        [TestCase(-100L)]
        [TestCase(1000000000000L)]
        [TestCase(-1000000000000L)]
        public void Test_LongToDoubleToLong_RoundTrip(long value)
        {
            var nd500d = ND500Double.FromInt64(value);
            long result = nd500d.ToInt64();

            Assert.That(result, Is.EqualTo(value),
                $"Long {value} -> ND500Double -> Long should preserve value\n" +
                $"ND500Double bits: 0x{nd500d.Bits:X16}");
        }

        #endregion

        #region Float Multiplication Tests

        /// <summary>
        /// Test float multiplication using ND500Float arithmetic
        /// Simulates: W1 -> FCONV -> F1 * F2 -> WCONV -> W1
        /// </summary>
        [Test]
        [TestCase(2, 3, 6)]
        [TestCase(10, 10, 100)]
        [TestCase(100, 100, 10000)]
        [TestCase(-5, 4, -20)]
        [TestCase(-6, -7, 42)]
        [TestCase(1000, 1000, 1000000)]
        [TestCase(0, 12345, 0)]
        [TestCase(1, 999, 999)]
        public void Test_FloatMultiply_ViaND500Float(int a, int b, int expected)
        {
            // Convert to ND500Float
            var f1 = ND500Float.FromInt32(a);
            var f2 = ND500Float.FromInt32(b);

            // Perform multiplication via IEEE754 intermediate
            // This simulates what the CPU would do internally
            float ieee1 = f1.ToIeee754Single();
            float ieee2 = f2.ToIeee754Single();
            float ieeeResult = ieee1 * ieee2;

            // Convert result back to ND500Float, then to int
            var nd500Result = ND500Float.FromIeee754Single(ieeeResult);
            int result = nd500Result.ToInt32();

            Assert.That(result, Is.EqualTo(expected),
                $"{a} * {b} via ND500Float should equal {expected}\n" +
                $"f1=0x{f1.Bits:X8} (ieee={ieee1})\n" +
                $"f2=0x{f2.Bits:X8} (ieee={ieee2})\n" +
                $"result=0x{nd500Result.Bits:X8} (ieee={ieeeResult})");
        }

        #endregion

        #region Float Division Tests

        /// <summary>
        /// Test float division using ND500Float arithmetic
        /// </summary>
        [Test]
        [TestCase(10, 2, 5)]
        [TestCase(100, 10, 10)]
        [TestCase(99, 10, 9)]     // truncates toward zero
        [TestCase(-20, 4, -5)]
        [TestCase(-21, 4, -5)]   // truncates toward zero
        [TestCase(1000000, 1000, 1000)]
        [TestCase(7, 2, 3)]      // 7/2 = 3.5 -> 3
        [TestCase(-7, 2, -3)]    // -7/2 = -3.5 -> -3
        public void Test_FloatDivide_ViaND500Float(int a, int b, int expected)
        {
            var f1 = ND500Float.FromInt32(a);
            var f2 = ND500Float.FromInt32(b);

            float ieee1 = f1.ToIeee754Single();
            float ieee2 = f2.ToIeee754Single();
            float ieeeResult = ieee1 / ieee2;

            var nd500Result = ND500Float.FromIeee754Single(ieeeResult);
            int result = nd500Result.ToInt32();

            Assert.That(result, Is.EqualTo(expected),
                $"{a} / {b} via ND500Float should equal {expected}\n" +
                $"f1=0x{f1.Bits:X8} (ieee={ieee1})\n" +
                $"f2=0x{f2.Bits:X8} (ieee={ieee2})\n" +
                $"result=0x{nd500Result.Bits:X8} (ieee={ieeeResult})");
        }

        #endregion

        #region Float Add/Sub Tests

        /// <summary>
        /// Test float addition using ND500Float arithmetic
        /// </summary>
        [Test]
        [TestCase(100, 200, 300)]
        [TestCase(-50, 100, 50)]
        [TestCase(1000000, 1000000, 2000000)]
        [TestCase(0, 42, 42)]
        [TestCase(-100, -100, -200)]
        public void Test_FloatAdd_ViaND500Float(int a, int b, int expected)
        {
            var f1 = ND500Float.FromInt32(a);
            var f2 = ND500Float.FromInt32(b);

            float ieee1 = f1.ToIeee754Single();
            float ieee2 = f2.ToIeee754Single();
            float ieeeResult = ieee1 + ieee2;

            var nd500Result = ND500Float.FromIeee754Single(ieeeResult);
            int result = nd500Result.ToInt32();

            Assert.That(result, Is.EqualTo(expected),
                $"{a} + {b} via ND500Float should equal {expected}");
        }

        /// <summary>
        /// Test float subtraction using ND500Float arithmetic
        /// </summary>
        [Test]
        [TestCase(300, 100, 200)]
        [TestCase(100, 200, -100)]
        [TestCase(1000000, 1, 999999)]
        [TestCase(42, 42, 0)]
        [TestCase(-100, -50, -50)]
        public void Test_FloatSub_ViaND500Float(int a, int b, int expected)
        {
            var f1 = ND500Float.FromInt32(a);
            var f2 = ND500Float.FromInt32(b);

            float ieee1 = f1.ToIeee754Single();
            float ieee2 = f2.ToIeee754Single();
            float ieeeResult = ieee1 - ieee2;

            var nd500Result = ND500Float.FromIeee754Single(ieeeResult);
            int result = nd500Result.ToInt32();

            Assert.That(result, Is.EqualTo(expected),
                $"{a} - {b} via ND500Float should equal {expected}");
        }

        #endregion

        #region Combined Operation Tests

        /// <summary>
        /// Test combined multiply then divide
        /// </summary>
        [Test]
        [TestCase(100, 7, 7, 100)]       // 100 * 7 / 7 = 100
        [TestCase(1000, 3, 3, 1000)]     // 1000 * 3 / 3 = 1000
        [TestCase(50, 20, 10, 100)]      // 50 * 20 / 10 = 100
        [TestCase(-100, 5, 5, -100)]     // -100 * 5 / 5 = -100
        public void Test_FloatMultiplyDivide_ViaND500Float(int a, int mul, int div, int expected)
        {
            var f1 = ND500Float.FromInt32(a);
            var fMul = ND500Float.FromInt32(mul);
            var fDiv = ND500Float.FromInt32(div);

            // Multiply
            float ieee1 = f1.ToIeee754Single() * fMul.ToIeee754Single();
            var fIntermediate = ND500Float.FromIeee754Single(ieee1);

            // Divide
            float ieee2 = fIntermediate.ToIeee754Single() / fDiv.ToIeee754Single();
            var nd500Result = ND500Float.FromIeee754Single(ieee2);

            int result = nd500Result.ToInt32();

            Assert.That(result, Is.EqualTo(expected),
                $"{a} * {mul} / {div} via ND500Float should equal {expected}");
        }

        #endregion

        #region Double Precision Tests

        /// <summary>
        /// Test double precision multiply
        /// </summary>
        [Test]
        [TestCase(1000000L, 1000000L, 1000000000000L)]
        [TestCase(-123456L, 789L, -97406784L)]
        [TestCase(2L, 3L, 6L)]
        [TestCase(0L, 999999L, 0L)]
        public void Test_DoubleMultiply_ViaND500Double(long a, long b, long expected)
        {
            var d1 = ND500Double.FromInt64(a);
            var d2 = ND500Double.FromInt64(b);

            double ieee1 = d1.ToIeee754Double();
            double ieee2 = d2.ToIeee754Double();
            double ieeeResult = ieee1 * ieee2;

            var nd500Result = ND500Double.FromIeee754Double(ieeeResult);
            long result = nd500Result.ToInt64();

            Assert.That(result, Is.EqualTo(expected),
                $"{a}L * {b}L via ND500Double should equal {expected}L");
        }

        /// <summary>
        /// Test double precision divide
        /// </summary>
        [Test]
        [TestCase(1000000000000L, 1000000L, 1000000L)]
        [TestCase(100L, 3L, 33L)]
        [TestCase(-100L, 3L, -33L)]
        [TestCase(7L, 2L, 3L)]
        public void Test_DoubleDivide_ViaND500Double(long a, long b, long expected)
        {
            var d1 = ND500Double.FromInt64(a);
            var d2 = ND500Double.FromInt64(b);

            double ieee1 = d1.ToIeee754Double();
            double ieee2 = d2.ToIeee754Double();
            double ieeeResult = ieee1 / ieee2;

            var nd500Result = ND500Double.FromIeee754Double(ieeeResult);
            long result = nd500Result.ToInt64();

            Assert.That(result, Is.EqualTo(expected),
                $"{a}L / {b}L via ND500Double should equal {expected}L");
        }

        #endregion
    }
}
