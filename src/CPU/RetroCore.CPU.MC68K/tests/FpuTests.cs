// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Comprehensive tests for FPU (68881/68882/68040) instruction support.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class FpuTests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x000000, 0x00010000);
            _bus.WriteLong(0x000004, 0x00001000);
            _bus.WriteLong(0x000010, 0x00002000); // Illegal
            _bus.WriteLong(0x00002C, 0x00002100); // Line-F

            _cpu = new MC68KCpu(_bus, CpuLevel.M68040); // Integrated FPU
            _cpu.Reset();
        }

        // FSIN, FCOS, FSINCOS, FINT and FMOD are not in the unit inside the 68040 (M68040 User's Manual, table 9-10):
        // their results are tested on a 68030 with a 68882, which runs them.
        private void Use68882()
        {
            _cpu = new MC68KCpu(_bus, CpuLevel.M68030);
            _cpu.Reset();
            new MC68881(FpuType.MC68882).AttachTo(_cpu);
        }

        private int Execute(ushort opcode, ushort ext)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext);
            return _cpu.ExecuteOneSafe();
        }

        private int Execute(ushort opcode, ushort ext, ushort ext2)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext);
            _bus.WriteWord(pc + 4, ext2);
            return _cpu.ExecuteOneSafe();
        }

        /// <summary>
        /// Build FPU extension word for register-to-register operations.
        /// type=000 in bits 15:13, src in bits 12:10, dst in bits 9:7, opcode in bits 6:0
        /// </summary>
        private static ushort FpuRR(int src, int dst, int op)
        {
            return (ushort)((0 << 13) | ((src & 7) << 10) | ((dst & 7) << 7) | (op & 0x7F));
        }

        /// <summary>
        /// Build FPU extension word for EA-to-register operations.
        /// type=010 in bits 15:13, format in bits 12:10, dst in bits 9:7, opcode in bits 6:0
        /// </summary>
        private static ushort FpuER(int format, int dst, int op)
        {
            return (ushort)((2 << 13) | ((format & 7) << 10) | ((dst & 7) << 7) | (op & 0x7F));
        }

        // ================================================================
        // FMOVE — register to register
        // ================================================================

        [Test]
        public void FMOVE_RegToReg()
        {
            _cpu.State.Fpu.FP0 = 3.14;
            // FMOVE FP0,FP1: opcode=0xF200 (Dn EA not used), ext = RR(src=0,dst=1,op=0x00)
            Execute(0xF200, FpuRR(0, 1, 0x00));

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(3.14).Within(1e-10));
        }

        [Test]
        public void FMOVE_Long_EaToReg()
        {
            // FMOVE.L #100,FP0 — load long integer 100 into FP0
            // EA = immediate (mode 111, reg 100), format = 0 (long)
            // Opcode: 0xF200 | 0x3C = 0xF23C (EA = immediate)
            // Extension: type=010, format=000(long), dst=0, op=0x00
            _bus.WriteLong(_cpu.State.PC + 4, 100); // Immediate long value
            Execute(0xF23C, FpuER(0, 0, 0x00));

            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(100.0));
        }

        [Test]
        public void FMOVE_Single_EaToReg()
        {
            // FMOVE.S #2.5,FP0 — load single-precision float
            float val = 2.5f;
            uint bits = BitConverter.ToUInt32(BitConverter.GetBytes(val), 0);
            _bus.WriteLong(_cpu.State.PC + 4, bits);
            Execute(0xF23C, FpuER(1, 0, 0x00)); // format=1 (single)

            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(2.5).Within(1e-6));
        }

        // ================================================================
        // Arithmetic: FADD, FSUB, FMUL, FDIV
        // ================================================================

        [Test]
        public void FADD_RegToReg()
        {
            _cpu.State.Fpu.FP0 = 1.5;
            _cpu.State.Fpu.FP1 = 2.5;
            Execute(0xF200, FpuRR(0, 1, 0x22)); // FADD FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(4.0).Within(1e-10));
        }

        [Test]
        public void FSUB_RegToReg()
        {
            _cpu.State.Fpu.FP0 = 1.5;
            _cpu.State.Fpu.FP1 = 4.0;
            Execute(0xF200, FpuRR(0, 1, 0x28)); // FSUB FP0,FP1 → FP1 = FP1 - FP0

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(2.5).Within(1e-10));
        }

        [Test]
        public void FMUL_RegToReg()
        {
            _cpu.State.Fpu.FP0 = 3.0;
            _cpu.State.Fpu.FP1 = 4.0;
            Execute(0xF200, FpuRR(0, 1, 0x23)); // FMUL FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(12.0).Within(1e-10));
        }

        [Test]
        public void FDIV_RegToReg()
        {
            _cpu.State.Fpu.FP0 = 4.0;
            _cpu.State.Fpu.FP1 = 12.0;
            Execute(0xF200, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1 → FP1 = FP1 / FP0

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10));
        }

        // ================================================================
        // Transcendental: FSQRT, FSIN, FCOS, FTAN, FABS, FNEG
        // ================================================================

        [Test]
        public void FSQRT()
        {
            _cpu.State.Fpu.FP0 = 9.0;
            Execute(0xF200, FpuRR(0, 0, 0x04)); // FSQRT FP0,FP0

            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(3.0).Within(1e-10));
        }

        [Test]
        public void FSIN()
        {
            Use68882();
            _cpu.State.Fpu.FP0 = Math.PI / 2.0;
            Execute(0xF200, FpuRR(0, 1, 0x0E)); // FSIN FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10));
        }

        [Test]
        public void FCOS()
        {
            Use68882();
            _cpu.State.Fpu.FP0 = 0.0;
            Execute(0xF200, FpuRR(0, 1, 0x1D)); // FCOS FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10));
        }

        [Test]
        public void FABS()
        {
            _cpu.State.Fpu.FP0 = -5.5;
            Execute(0xF200, FpuRR(0, 1, 0x18)); // FABS FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(5.5));
        }

        [Test]
        public void FNEG()
        {
            _cpu.State.Fpu.FP0 = 7.0;
            Execute(0xF200, FpuRR(0, 1, 0x1A)); // FNEG FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(-7.0));
        }

        [Test]
        public void FSINCOS()
        {
            Use68882();
            _cpu.State.Fpu.FP0 = Math.PI / 4.0; // 45 degrees
            // FSINCOS FP0,FP2:FP1 → FP1=sin, FP2=cos (cosReg = opcode & 7 = 2)
            Execute(0xF200, FpuRR(0, 1, 0x32)); // op=0x32 → sincos, cos→FP2

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(Math.Sin(Math.PI / 4.0)).Within(1e-10), "sin(pi/4)");
            Assert.That(_cpu.State.Fpu.FP2, Is.EqualTo(Math.Cos(Math.PI / 4.0)).Within(1e-10), "cos(pi/4)");
        }

        // ================================================================
        // FCMP, FTST — condition codes
        // ================================================================

        [Test]
        public void FCMP_SetsZero()
        {
            _cpu.State.Fpu.FP0 = 5.0;
            _cpu.State.Fpu.FP1 = 5.0;
            Execute(0xF200, FpuRR(0, 1, 0x38)); // FCMP FP0,FP1

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPCC_Z, Is.Not.EqualTo(0u), "Z should be set");
        }

        [Test]
        public void FCMP_SetsNegative()
        {
            _cpu.State.Fpu.FP0 = 10.0;
            _cpu.State.Fpu.FP1 = 5.0;
            Execute(0xF200, FpuRR(0, 1, 0x38)); // FCMP FP0,FP1 → FP1 - FP0 = -5

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPCC_N, Is.Not.EqualTo(0u), "N should be set");
        }

        [Test]
        public void FTST_Zero()
        {
            _cpu.State.Fpu.FP0 = 0.0;
            Execute(0xF200, FpuRR(0, 0, 0x3A)); // FTST FP0

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPCC_Z, Is.Not.EqualTo(0u), "Z set for zero");
        }

        [Test]
        public void FTST_NaN()
        {
            _cpu.State.Fpu.FP0 = double.NaN;
            Execute(0xF200, FpuRR(0, 0, 0x3A));

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPCC_NAN, Is.Not.EqualTo(0u), "NaN set");
        }

        // ================================================================
        // FMOVECR — ROM constants
        // ================================================================

        [Test]
        public void FMOVECR_Pi()
        {
            // FMOVECR is only available on 68881/68882 (not 68040 integrated FPU).
            // Use a 68030+68882 for these tests.
            MockSystemBus bus882 = new MockSystemBus();
            bus882.WriteLong(0x000000, 0x00010000);
            bus882.WriteLong(0x000004, 0x00001000);
            bus882.WriteLong(0x00002C, 0x00002100);
            MC68KCpu cpu882 = new MC68KCpu(bus882, CpuLevel.M68030);
            cpu882.Reset();
            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu882);

            uint pc = cpu882.State.PC;
            bus882.WriteWord(pc, 0xF200);
            bus882.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x00)); // Pi → FP0
            cpu882.ExecuteOneSafe();

            Assert.That(cpu882.State.Fpu.FP0, Is.EqualTo(Math.PI).Within(1e-14));
        }

        [Test]
        public void FMOVECR_E()
        {
            MockSystemBus bus882 = new MockSystemBus();
            bus882.WriteLong(0x000000, 0x00010000);
            bus882.WriteLong(0x000004, 0x00001000);
            bus882.WriteLong(0x00002C, 0x00002100);
            MC68KCpu cpu882 = new MC68KCpu(bus882, CpuLevel.M68030);
            cpu882.Reset();
            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu882);

            uint pc = cpu882.State.PC;
            bus882.WriteWord(pc, 0xF200);
            bus882.WriteWord(pc + 2, (ushort)(0x5C00 | (1 << 7) | 0x0C)); // e → FP1
            cpu882.ExecuteOneSafe();

            Assert.That(cpu882.State.Fpu.FP1, Is.EqualTo(Math.E).Within(1e-14));
        }

        [Test]
        public void FMOVECR_Zero()
        {
            MockSystemBus bus882 = new MockSystemBus();
            bus882.WriteLong(0x000000, 0x00010000);
            bus882.WriteLong(0x000004, 0x00001000);
            bus882.WriteLong(0x00002C, 0x00002100);
            MC68KCpu cpu882 = new MC68KCpu(bus882, CpuLevel.M68030);
            cpu882.Reset();
            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu882);

            cpu882.State.Fpu.FP0 = 999.0;
            uint pc = cpu882.State.PC;
            bus882.WriteWord(pc, 0xF200);
            bus882.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x0F)); // 0.0 → FP0
            cpu882.ExecuteOneSafe();

            Assert.That(cpu882.State.Fpu.FP0, Is.EqualTo(0.0));
        }

        // ================================================================
        // FMOVE to/from control registers
        // ================================================================

        [Test]
        public void FMOVE_ToFPCR()
        {
            _cpu.State.D0 = 0x00000030; // Round toward -inf, extended precision
            // FMOVE.L D0,FPCR: opcode=0xF200, EA=D0 (mode 000 reg 000)
            // type=100 (EA to control), regList=100 (FPCR)
            Execute(0xF200, (ushort)((4 << 13) | (4 << 10)));

            Assert.That(_cpu.State.Fpu.FPCR, Is.EqualTo(0x00000030u));
        }

        [Test]
        public void FMOVE_FromFPSR()
        {
            _cpu.State.Fpu.FPSR = 0x08000000; // N flag set
            // FMOVE.L FPSR,D0: type=101 (control to EA), regList=010 (FPSR), EA=D0
            Execute(0xF200, (ushort)((5 << 13) | (2 << 10)));

            Assert.That(_cpu.State.D0, Is.EqualTo(0x08000000u));
        }

        // ================================================================
        // FPU disabled → Line-F exception
        // ================================================================

        [Test]
        public void FPU_DisabledTriggersLineF()
        {
            MockSystemBus bus030 = new MockSystemBus();
            bus030.WriteLong(0x000000, 0x00010000);
            bus030.WriteLong(0x000004, 0x00001000);
            bus030.WriteLong(0x00002C, 0x00002100); // Line-F

            // 68030 without FPU enabled
            MC68KCpu cpu030 = new MC68KCpu(bus030, CpuLevel.M68030);
            cpu030.Reset();
            // FpuEnabled = 0 by default for 68030

            uint pc = cpu030.State.PC;
            bus030.WriteWord(pc, 0xF200);
            bus030.WriteWord(pc + 2, FpuRR(0, 0, 0x00));
            cpu030.ExecuteOneSafe();

            Assert.That(cpu030.State.PC, Is.EqualTo(0x2100u),
                "FPU instruction with FPU disabled should trigger Line-F");
        }

        [Test]
        public void FPU_EnabledOn68030_Works()
        {
            MockSystemBus bus030 = new MockSystemBus();
            bus030.WriteLong(0x000000, 0x00010000);
            bus030.WriteLong(0x000004, 0x00001000);
            bus030.WriteLong(0x00002C, 0x00002100);

            MC68KCpu cpu030 = new MC68KCpu(bus030, CpuLevel.M68030);
            cpu030.Reset();
            cpu030.State.Fpu.FpuEnabled = 1; // Enable FPU (simulates 68882 attached)
            cpu030.State.Fpu.FP0 = 2.0;
            cpu030.State.Fpu.FP1 = 3.0;

            uint pc = cpu030.State.PC;
            bus030.WriteWord(pc, 0xF200);
            bus030.WriteWord(pc + 2, FpuRR(0, 1, 0x22)); // FADD FP0,FP1

            cpu030.ExecuteOneSafe();

            Assert.That(cpu030.State.Fpu.FP1, Is.EqualTo(5.0).Within(1e-10));
        }

        // ================================================================
        // All FP registers independently accessible
        // ================================================================

        [Test]
        public void AllFpRegisters()
        {
            for (int i = 0; i < 8; i++)
            {
                _cpu.State.Fpu.WriteFP(i, (double)(i + 1) * 1.1);
            }

            for (int i = 0; i < 8; i++)
            {
                double expected = (i + 1) * 1.1;
                Assert.That(_cpu.State.Fpu.ReadFP(i), Is.EqualTo(expected).Within(1e-10),
                    $"FP{i} should be {expected}");
            }
        }

        // ================================================================
        // Extended precision (80-bit) conversion
        // ================================================================

        [Test]
        public void ExtendedToDouble_One()
        {
            // 80-bit representation of 1.0:
            // signExp = 0x3FFF (sign=0, exponent=16383=bias)
            // mantissa = 0x8000000000000000 (explicit integer bit set, fraction=0)
            double result = FpuState.ExtendedToDouble(0x3FFF, 0x80000000, 0x00000000);
            Assert.That(result, Is.EqualTo(1.0));
        }

        [Test]
        public void ExtendedToDouble_MinusOne()
        {
            double result = FpuState.ExtendedToDouble(0xBFFF, 0x80000000, 0x00000000);
            Assert.That(result, Is.EqualTo(-1.0));
        }

        [Test]
        public void ExtendedToDouble_Zero()
        {
            double result = FpuState.ExtendedToDouble(0x0000, 0x00000000, 0x00000000);
            Assert.That(result, Is.EqualTo(0.0));
        }

        [Test]
        public void ExtendedToDouble_Infinity()
        {
            double result = FpuState.ExtendedToDouble(0x7FFF, 0x80000000, 0x00000000);
            Assert.That(double.IsPositiveInfinity(result));
        }

        [Test]
        public void ExtendedToDouble_NaN()
        {
            double result = FpuState.ExtendedToDouble(0x7FFF, 0xFFFFFFFF, 0xFFFFFFFF);
            Assert.That(double.IsNaN(result));
        }

        [Test]
        public void DoubleToExtended_One_RoundTrip()
        {
            FpuState.DoubleToExtended(1.0, out ushort se, out uint mh, out uint ml);
            double result = FpuState.ExtendedToDouble(se, mh, ml);
            Assert.That(result, Is.EqualTo(1.0));
        }

        [Test]
        public void DoubleToExtended_Pi_RoundTrip()
        {
            FpuState.DoubleToExtended(Math.PI, out ushort se, out uint mh, out uint ml);
            double result = FpuState.ExtendedToDouble(se, mh, ml);
            Assert.That(result, Is.EqualTo(Math.PI).Within(1e-14));
        }

        [Test]
        public void DoubleToExtended_NegativeZero_RoundTrip()
        {
            FpuState.DoubleToExtended(-0.0, out ushort se, out uint mh, out uint ml);
            Assert.That((se & 0x8000), Is.Not.EqualTo(0), "Sign bit should be set for -0.0");
            double result = FpuState.ExtendedToDouble(se, mh, ml);
            Assert.That(result, Is.EqualTo(0.0));
            Assert.That(double.IsNegative(result), "Should preserve negative zero");
        }

        // ================================================================
        // Special values: division by zero, infinity, NaN
        // ================================================================

        [Test]
        public void FDIV_ByZero_ProducesInfinity()
        {
            _cpu.State.Fpu.FP0 = 0.0;
            _cpu.State.Fpu.FP1 = 1.0;
            Execute(0xF200, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1 → FP1 = FP1/FP0 = 1/0

            Assert.That(double.IsInfinity(_cpu.State.Fpu.FP1), "1.0 / 0.0 should produce infinity");
        }

        [Test]
        public void FSQRT_Negative_ProducesNaN()
        {
            _cpu.State.Fpu.FP0 = -1.0;
            Execute(0xF200, FpuRR(0, 1, 0x04)); // FSQRT FP0,FP1

            Assert.That(double.IsNaN(_cpu.State.Fpu.FP1), "sqrt(-1) should produce NaN");
        }

        [Test]
        public void NaN_Propagation()
        {
            _cpu.State.Fpu.FP0 = double.NaN;
            _cpu.State.Fpu.FP1 = 1.0;
            Execute(0xF200, FpuRR(0, 1, 0x22)); // FADD FP0,FP1

            Assert.That(double.IsNaN(_cpu.State.Fpu.FP1), "NaN + 1.0 should produce NaN");
        }

        // ================================================================
        // FINT rounding modes
        // ================================================================

        [Test]
        public void FINT_RoundToNearest()
        {
            Use68882();
            _cpu.State.Fpu.FPCR = 0x00; // Round to nearest
            _cpu.State.Fpu.FP0 = 1.5;
            Execute(0xF200, FpuRR(0, 1, 0x01)); // FINT FP0,FP1

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(2.0), "1.5 rounds to 2.0 (nearest even)");
        }

        [Test]
        public void FINT_RoundToZero()
        {
            Use68882();
            _cpu.State.Fpu.FPCR = 0x10; // Round toward zero
            _cpu.State.Fpu.FP0 = 1.9;
            Execute(0xF200, FpuRR(0, 1, 0x01));

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(1.0), "1.9 truncates to 1.0");
        }

        [Test]
        public void FINT_RoundToMinusInf()
        {
            Use68882();
            _cpu.State.Fpu.FPCR = 0x20; // Round toward -inf
            _cpu.State.Fpu.FP0 = -1.1;
            Execute(0xF200, FpuRR(0, 1, 0x01));

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(-2.0), "-1.1 floors to -2.0");
        }

        [Test]
        public void FINT_RoundToPlusInf()
        {
            Use68882();
            _cpu.State.Fpu.FPCR = 0x30; // Round toward +inf
            _cpu.State.Fpu.FP0 = 1.1;
            Execute(0xF200, FpuRR(0, 1, 0x01));

            Assert.That(_cpu.State.Fpu.FP1, Is.EqualTo(2.0), "1.1 ceils to 2.0");
        }

        // ================================================================
        // FPIAR updated on FPU instructions
        // ================================================================

        [Test]
        public void FPIAR_UpdatedOnInstruction()
        {
            _cpu.State.Fpu.FP0 = 1.0;
            uint instrAddr = _cpu.State.PC;
            Execute(0xF200, FpuRR(0, 0, 0x00)); // FMOVE FP0,FP0

            Assert.That(_cpu.State.Fpu.FPIAR, Is.EqualTo(instrAddr),
                "FPIAR should be set to instruction address");
        }

        // ================================================================
        // FScc — set byte from FPU condition
        // ================================================================

        [Test]
        public void FScc_FSEQ_True()
        {
            _cpu.State.Fpu.FPSR = FpuState.FPCC_Z; // Z set → EQ true
            _cpu.State.D0 = 0;
            // FScc D0: opcode=0xF240 (mode=000, reg=000), ext condition=0x01 (EQ)
            Execute(0xF240, 0x0001);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0xFFu), "FSEQ should set byte to 0xFF when true");
        }

        // ================================================================
        // FPSR exception bits
        // ================================================================

        [Test]
        public void FPSR_DivByZero_SetsDZ()
        {
            _cpu.State.Fpu.FP0 = 0.0;
            _cpu.State.Fpu.FP1 = 1.0;
            Execute(0xF200, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1 → 1/0

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPSR_DZ, Is.Not.EqualTo(0u),
                "DZ exception status bit should be set");
            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPSR_ADZ, Is.Not.EqualTo(0u),
                "DZ accrued bit should be set");
        }

        [Test]
        public void FPSR_InvalidOp_SetsOPERR()
        {
            _cpu.State.Fpu.FP0 = 0.0;
            _cpu.State.Fpu.FP1 = 0.0;
            Execute(0xF200, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1 → 0/0 = NaN

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPSR_OPERR, Is.Not.EqualTo(0u),
                "OPERR should be set for 0/0");
            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPSR_AIOP, Is.Not.EqualTo(0u),
                "IOP accrued bit should be set");
        }

        [Test]
        public void FPSR_EnabledDZ_RaisesException()
        {
            // Enable DZ exception in FPCR
            _cpu.State.Fpu.FPCR = FpuState.FPCR_DZ;
            _cpu.State.Fpu.FP0 = 0.0;
            _cpu.State.Fpu.FP1 = 1.0;

            // FPU DZ exception uses vector 50 (FpuDivideByZero), address = 50*4 = 0xC8.
            // Also install OVFL (vector 53, addr 0xD4) since 1/0 triggers both OVFL and DZ.
            _bus.WriteLong(0x0000C8, 0x00006000); // FPU DZ handler
            _bus.WriteLong(0x0000D4, 0x00006000); // FPU OVFL handler
            // FPU Operand Error (vector 52, addr 0xD0) as fallback
            _bus.WriteLong(0x0000D0, 0x00006000);

            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1 → 1/0
            _cpu.ExecuteOneSafe();

            // Verify DZ status bit is set in FPSR
            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPSR_DZ, Is.Not.EqualTo(0u),
                "DZ status bit should be set after 1/0");

            Assert.That(_cpu.State.PC, Is.EqualTo(0x6000u),
                "Enabled DZ exception should vector to FPU exception handler");
        }

        [Test]
        public void FPSR_FMOD_SetsQuotientByte()
        {
            Use68882();
            _cpu.State.Fpu.FP0 = 3.0;  // divisor
            _cpu.State.Fpu.FP1 = 10.0; // dividend
            Execute(0xF200, FpuRR(0, 1, 0x21)); // FMOD FP0,FP1 → 10 % 3 = 1, quotient=3

            uint quotientByte = (_cpu.State.Fpu.FPSR >> 16) & 0xFF;
            Assert.That(quotientByte & 0x7F, Is.EqualTo(3u), "Quotient magnitude should be 3");
            Assert.That(quotientByte & 0x80, Is.EqualTo(0u), "Quotient sign should be positive");
        }

        [Test]
        public void FPSR_BSUN_OnSignalingConditionWithNaN()
        {
            // Set NaN in FPSR condition codes
            _cpu.State.Fpu.FPSR = FpuState.FPCC_NAN;
            // Evaluate a signaling condition (0x12 = GT, signaling variant)
            // FScc with condition 0x12 should set BSUN
            _cpu.State.D0 = 0;
            Execute(0xF240, 0x0012); // FScc D0, condition=0x12 (GT signaling)

            Assert.That(_cpu.State.Fpu.FPSR & FpuState.FPSR_BSUN, Is.Not.EqualTo(0u),
                "BSUN should be set for signaling condition with NaN");
        }

        // ================================================================
        // FScc
        // ================================================================

        [Test]
        public void FScc_FSEQ_False()
        {
            _cpu.State.Fpu.FPSR = 0; // Z clear → EQ false
            _cpu.State.D0 = 0xFF;
            Execute(0xF240, 0x0001);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x00u), "FSEQ should set byte to 0x00 when false");
        }
    }
}

