//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// Tests for ND-500 Register Changes
    /// Verifies registers change correctly during operations and instruction execution
    /// </summary>
    [TestFixture]
    [Category("ND500")]
    [Category("Registers")]
    [Category("RegisterChanges")]
    public class TestND500_RegisterChanges
    {
        private CpuND500 cpu;
        private SystemBusAdapter systemBus;
        private GenericMachineMemory mem;
        private Registers regs;

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(64 * 1024);
            systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND500(new Registers(), systemBus);
            regs = cpu.regs;
        }

        [TearDown]
        public void TearDown()
        {
            cpu = null;
            systemBus = null;
            mem = null;
            regs = null;
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER MODIFICATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterChange_IntegerIncrement()
        {
            // Test incrementing integer registers
            regs.I1 = 100;
            regs.I1++;
            Assert.That(regs.I1, Is.EqualTo(101), "I1 should increment");

            regs.I2 = 0xFFFFFFFF;
            regs.I2++;
            Assert.That(regs.I2, Is.EqualTo(0), "I2 should wrap to zero");
        }

        [Test]
        public void Test_RegisterChange_IntegerDecrement()
        {
            // Test decrementing integer registers
            regs.I1 = 100;
            regs.I1--;
            Assert.That(regs.I1, Is.EqualTo(99), "I1 should decrement");

            regs.I2 = 0;
            regs.I2--;
            Assert.That(regs.I2, Is.EqualTo(0xFFFFFFFF), "I2 should wrap to max");
        }

        [Test]
        public void Test_RegisterChange_IntegerAddition()
        {
            // Test adding to integer registers
            regs.I1 = 1000;
            regs.I1 += 500;
            Assert.That(regs.I1, Is.EqualTo(1500), "I1 addition");

            // Test overflow
            regs.I2 = 0xFFFFFFFE;
            regs.I2 += 5;
            Assert.That(regs.I2, Is.EqualTo(3), "I2 addition with overflow");
        }

        [Test]
        public void Test_RegisterChange_IntegerSubtraction()
        {
            // Test subtracting from integer registers
            regs.I1 = 1000;
            regs.I1 -= 300;
            Assert.That(regs.I1, Is.EqualTo(700), "I1 subtraction");

            // Test underflow
            regs.I2 = 5;
            regs.I2 -= 10;
            Assert.That(regs.I2, Is.EqualTo(0xFFFFFFFB), "I2 subtraction with underflow");
        }

        [Test]
        public void Test_RegisterChange_BitwiseOperations()
        {
            // Test bitwise AND
            regs.I1 = 0xFF00FF00;
            regs.I1 &= 0xF0F0F0F0;
            Assert.That(regs.I1, Is.EqualTo(0xF000F000), "I1 bitwise AND");

            // Test bitwise OR
            regs.I2 = 0x0F0F0F0F;
            regs.I2 |= 0xF0F0F0F0;
            Assert.That(regs.I2, Is.EqualTo(0xFFFFFFFF), "I2 bitwise OR");

            // Test bitwise XOR
            regs.I3 = 0xAAAAAAAA;
            regs.I3 ^= 0x55555555;
            Assert.That(regs.I3, Is.EqualTo(0xFFFFFFFF), "I3 bitwise XOR");
        }

        [Test]
        public void Test_RegisterChange_BitShifts()
        {
            // Test left shift
            regs.I1 = 0x00000001;
            regs.I1 <<= 8;
            Assert.That(regs.I1, Is.EqualTo(0x00000100), "I1 left shift");

            // Test right shift
            regs.I2 = 0x80000000;
            regs.I2 >>= 8;
            Assert.That(regs.I2, Is.EqualTo(0x00800000), "I2 right shift");

            // Test shift overflow
            regs.I3 = 0x80000000;
            regs.I3 <<= 1;
            Assert.That(regs.I3, Is.EqualTo(0), "I3 shift overflow");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER TRANSFER TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterTransfer_IntegerToInteger()
        {
            // Test I1 -> I2 transfer
            regs.I1 = 0x12345678;
            regs.I2 = regs.I1;
            Assert.That(regs.I2, Is.EqualTo(0x12345678), "I1 copied to I2");
            Assert.That(regs.I1, Is.EqualTo(0x12345678), "I1 unchanged");
        }

        [Test]
        public void Test_RegisterTransfer_FloatToFloat()
        {
            // Test A1 -> A2 transfer
            regs.A1 = 0x3F800000;  // 1.0f
            regs.A2 = regs.A1;
            Assert.That(regs.A2, Is.EqualTo(0x3F800000), "A1 copied to A2");
            Assert.That(regs.A1, Is.EqualTo(0x3F800000), "A1 unchanged");
        }

        [Test]
        public void Test_RegisterTransfer_AddressingRegisters()
        {
            // Test L -> B transfer (typical stack frame setup)
            regs.L = 0x10000;
            regs.B = regs.L;
            Assert.That(regs.B, Is.EqualTo(0x10000), "L copied to B");

            // Test B -> R transfer
            regs.B = 0x20000;
            regs.R = regs.B;
            Assert.That(regs.R, Is.EqualTo(0x20000), "B copied to R");
        }

        [Test]
        public void Test_RegisterTransfer_PCToLinkRegister()
        {
            // Simulate call instruction: save PC to L
            regs.PC = 0x1000;
            regs.L = regs.PC;
            Assert.That(regs.L, Is.EqualTo(0x1000), "PC saved to L");

            // Simulate return: restore PC from L
            regs.PC = regs.L;
            Assert.That(regs.PC, Is.EqualTo(0x1000), "PC restored from L");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER SWAP TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterSwap_IntegerRegisters()
        {
            // Swap I1 and I2
            regs.I1 = 0x1111;
            regs.I2 = 0x2222;

            uint temp = regs.I1;
            regs.I1 = regs.I2;
            regs.I2 = temp;

            Assert.That(regs.I1, Is.EqualTo(0x2222), "I1 has I2's value");
            Assert.That(regs.I2, Is.EqualTo(0x1111), "I2 has I1's value");
        }

        [Test]
        public void Test_RegisterSwap_FloatAccumulators()
        {
            // Swap A1 and A2
            regs.A1 = 0xAAAA;
            regs.A2 = 0xBBBB;

            uint temp = regs.A1;
            regs.A1 = regs.A2;
            regs.A2 = temp;

            Assert.That(regs.A1, Is.EqualTo(0xBBBB), "A1 has A2's value");
            Assert.That(regs.A2, Is.EqualTo(0xAAAA), "A2 has A1's value");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER STATE PRESERVATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterPreservation_UnmodifiedRegisters()
        {
            // Set all registers to known values
            regs.I1 = 0x1111;
            regs.I2 = 0x2222;
            regs.A1 = 0xAAAA;
            regs.A2 = 0xBBBB;
            regs.L = 0x1000;
            regs.B = 0x2000;

            // Modify only I1
            regs.I1 = 0x9999;

            // Verify others unchanged
            Assert.That(regs.I2, Is.EqualTo(0x2222), "I2 unchanged");
            Assert.That(regs.A1, Is.EqualTo(0xAAAA), "A1 unchanged");
            Assert.That(regs.A2, Is.EqualTo(0xBBBB), "A2 unchanged");
            Assert.That(regs.L, Is.EqualTo(0x1000), "L unchanged");
            Assert.That(regs.B, Is.EqualTo(0x2000), "B unchanged");
        }

        [Test]
        public void Test_RegisterPreservation_StatusFlagsIndependent()
        {
            // Set integer registers and status flags
            regs.I1 = 0x1234;
            regs.ST.Z = true;
            regs.ST.C = true;

            // Modify I1
            regs.I1 = 0x5678;

            // Status flags should remain unchanged (unless explicitly modified)
            Assert.That(regs.ST.Z, Is.True, "Z flag preserved");
            Assert.That(regs.ST.C, Is.True, "C flag preserved");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER BOUNDARY CONDITION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterBoundary_MinValue()
        {
            // Test minimum value (0)
            regs.I1 = 0;
            regs.I1--;
            Assert.That(regs.I1, Is.EqualTo(0xFFFFFFFF), "Decrement from zero wraps to max");
        }

        [Test]
        public void Test_RegisterBoundary_MaxValue()
        {
            // Test maximum value (0xFFFFFFFF)
            regs.I1 = 0xFFFFFFFF;
            regs.I1++;
            Assert.That(regs.I1, Is.EqualTo(0), "Increment from max wraps to zero");
        }

        [Test]
        public void Test_RegisterBoundary_HalfValue()
        {
            // Test mid-point value (0x80000000 - sign bit)
            regs.I1 = 0x7FFFFFFF;  // Max positive signed
            regs.I1++;
            Assert.That(regs.I1, Is.EqualTo(0x80000000), "Crossing sign boundary");
        }

        [Test]
        public void Test_RegisterBoundary_DoublePrecision()
        {
            // Test 64-bit boundary
            ulong max64 = 0xFFFFFFFFFFFFFFFFul;
            regs.SetDoublePrecision(1, max64);

            ulong result = regs.GetDoublePrecision(1);
            Assert.That(result, Is.EqualTo(max64), "64-bit max value");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER SIDE-EFFECT TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterSideEffect_PCAlias()
        {
            // P is alias for PC - changing one affects the other
            regs.PC = 0x1000;
            Assert.That(regs.P, Is.EqualTo(0x1000), "P reflects PC");

            regs.P = 0x2000;
            Assert.That(regs.PC, Is.EqualTo(0x2000), "PC reflects P");
        }

        [Test]
        public void Test_RegisterSideEffect_DoublePrecisionComponents()
        {
            // Setting double precision affects A and E separately
            regs.SetDoublePrecision(1, 0x123456789ABCDEF0ul);

            // Dn = An:En with An the HIGH half and En the LOW half.
            Assert.That(regs.A1, Is.EqualTo(0x12345678), "A1 has the HIGH 32 bits");
            Assert.That(regs.E1, Is.EqualTo(0x9ABCDEF0), "E1 has the LOW 32 bits");

            // Changing A1 or E1 affects double precision
            regs.A1 = 0xFFFFFFFF;
            ulong result = regs.GetDoublePrecision(1);
            Assert.That(result, Is.EqualTo(0xFFFFFFFF9ABCDEF0ul), "D1 reflects A1 change");
        }

        [Test]
        public void Test_RegisterSideEffect_StatusRegisterBits()
        {
            // Setting individual flags and calling ReadBits() returns correct bit pattern
            regs.ST.Z = true;  // Bit 5
            ulong bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 5), Is.Not.EqualTo(0), "Z flag sets bit 5");

            regs.ST.C = true;  // Bit 6
            bits = regs.ST.ReadBits();
            Assert.That(bits & (1ul << 6), Is.Not.EqualTo(0), "C flag sets bit 6");

            // Verify WriteBits() updates ST1/ST2
            regs.ST.WriteBits(0xFFFFFFFF);
            Assert.That(regs.ST.ST1, Is.EqualTo(0xFFFFFFFF), "WriteBits updates ST1");
            Assert.That(regs.ST.Z, Is.True, "Z flag set from WriteBits");
            Assert.That(regs.ST.C, Is.True, "C flag set from WriteBits");
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER PATTERN TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterPattern_AllZeros()
        {
            // Test all registers can be set to zero
            regs.I1 = 0;
            regs.I2 = 0;
            regs.A1 = 0;
            regs.A2 = 0;
            regs.L = 0;
            regs.B = 0;

            Assert.That(regs.I1, Is.EqualTo(0), "I1 zero");
            Assert.That(regs.I2, Is.EqualTo(0), "I2 zero");
            Assert.That(regs.A1, Is.EqualTo(0), "A1 zero");
            Assert.That(regs.A2, Is.EqualTo(0), "A2 zero");
            Assert.That(regs.L, Is.EqualTo(0), "L zero");
            Assert.That(regs.B, Is.EqualTo(0), "B zero");
        }

        [Test]
        public void Test_RegisterPattern_AllOnes()
        {
            // Test all registers can be set to all ones
            uint pattern = 0xFFFFFFFF;
            regs.I1 = pattern;
            regs.I2 = pattern;
            regs.A1 = pattern;
            regs.A2 = pattern;
            regs.L = pattern;
            regs.B = pattern;

            Assert.That(regs.I1, Is.EqualTo(pattern), "I1 all ones");
            Assert.That(regs.I2, Is.EqualTo(pattern), "I2 all ones");
            Assert.That(regs.A1, Is.EqualTo(pattern), "A1 all ones");
            Assert.That(regs.A2, Is.EqualTo(pattern), "A2 all ones");
            Assert.That(regs.L, Is.EqualTo(pattern), "L all ones");
            Assert.That(regs.B, Is.EqualTo(pattern), "B all ones");
        }

        [Test]
        public void Test_RegisterPattern_AlternatingBits()
        {
            // Test alternating bit patterns (0xAAAAAAAA and 0x55555555)
            regs.I1 = 0xAAAAAAAA;
            regs.I2 = 0x55555555;

            Assert.That(regs.I1, Is.EqualTo(0xAAAAAAAA), "I1 alternating pattern 1");
            Assert.That(regs.I2, Is.EqualTo(0x55555555), "I2 alternating pattern 2");

            // XOR should give all ones
            uint xor = regs.I1 ^ regs.I2;
            Assert.That(xor, Is.EqualTo(0xFFFFFFFF), "XOR of alternating patterns");
        }

        [Test]
        public void Test_RegisterPattern_WalkingBit()
        {
            // Test walking 1-bit pattern through all positions
            for (int bit = 0; bit < 32; bit++)
            {
                uint pattern = 1u << bit;
                regs.I1 = pattern;
                Assert.That(regs.I1, Is.EqualTo(pattern), $"Walking bit position {bit}");
            }
        }

        // ═══════════════════════════════════════════════════════
        // REGISTER SEQUENCE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_RegisterSequence_CountUp()
        {
            // Test incrementing sequence
            regs.I1 = 0;
            for (int i = 0; i < 1000; i++)
            {
                regs.I1++;
            }
            Assert.That(regs.I1, Is.EqualTo(1000), "I1 count up sequence");
        }

        [Test]
        public void Test_RegisterSequence_CountDown()
        {
            // Test decrementing sequence
            regs.I1 = 1000;
            for (int i = 0; i < 1000; i++)
            {
                regs.I1--;
            }
            Assert.That(regs.I1, Is.EqualTo(0), "I1 count down sequence");
        }

        [Test]
        public void Test_RegisterSequence_PowerOfTwo()
        {
            // Test powers of 2 sequence
            regs.I1 = 1;
            uint[] expected = { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024 };

            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(regs.I1, Is.EqualTo(expected[i]), $"Power of 2: 2^{i}");
                regs.I1 <<= 1;
            }
        }
    }
}
