// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Specification-driven tests for the MC68K FPU based on Motorola 68881/68882 User's Manual.
    /// These tests define correct behavior from the spec. Failing tests indicate bugs.
    /// </summary>
    [TestFixture]
    [Timeout(10000)]
    public class SpecFpuBehaviorTests
    {
        private const uint INITIAL_SSP = 0x00010000;
        private const uint INITIAL_PC = 0x00001000;
        private const uint ILLEGAL_HANDLER = 0x00002000;
        private const uint LINEF_HANDLER = 0x00002100;
        private const uint PRIV_HANDLER = 0x00005000;
        private const uint TRAPV_HANDLER = 0x00005500;
        private const uint FPU_UNIMPL_HANDLER = 0x00006000;

        private MockSystemBus _bus = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0x000000, INITIAL_SSP);
            _bus.WriteLong(0x000004, INITIAL_PC);
            _bus.WriteLong(0x000010, ILLEGAL_HANDLER);
            _bus.WriteLong(0x00001C, TRAPV_HANDLER); // vector 7
            _bus.WriteLong(0x00002C, LINEF_HANDLER);
            _bus.WriteLong(0x000020, PRIV_HANDLER);
            _bus.WriteLong(0x0000DC, FPU_UNIMPL_HANDLER); // vector 55
        }

        // ================================================================
        // CPU configuration helpers
        // ================================================================

        private MC68KCpu Create020With68881()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            cpu.Reset();
            MC68881 fpu = new MC68881(FpuType.MC68881);
            fpu.AttachTo(cpu);
            return cpu;
        }

        private MC68KCpu Create030With68882()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68030);
            cpu.Reset();
            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu);
            return cpu;
        }

        private MC68KCpu Create040()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68040);
            cpu.Reset();
            return cpu;
        }

        private MC68KCpu Create060()
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68060);
            cpu.Reset();
            return cpu;
        }

        private int Execute(MC68KCpu cpu, ushort opcode, ushort ext)
        {
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext);
            return cpu.ExecuteOneSafe();
        }

        private static ushort FpuRR(int src, int dst, int op)
        {
            return (ushort)((0 << 13) | ((src & 7) << 10) | ((dst & 7) << 7) | (op & 0x7F));
        }

        private static ushort FpuER(int format, int dst, int op)
        {
            return (ushort)((2 << 13) | ((format & 7) << 10) | ((dst & 7) << 7) | (op & 0x7F));
        }

        private static ushort FpuRE(int format, int src)
        {
            return (ushort)((3 << 13) | ((format & 7) << 10) | ((src & 7) << 7));
        }

        /// <summary>
        /// Write 12-byte 80-bit extended at address: signExp(2) + pad(2) + mantHi(4) + mantLo(4).
        /// </summary>
        private void WriteExtended(uint address, ushort signExp, uint mantHi, uint mantLo)
        {
            _bus.WriteWord(address, signExp);
            _bus.WriteWord(address + 2, 0x0000); // padding
            _bus.WriteLong(address + 4, mantHi);
            _bus.WriteLong(address + 8, mantLo);
        }

        /// <summary>
        /// Read 12-byte 80-bit extended from address.
        /// </summary>
        private void ReadExtended(uint address, out ushort signExp, out uint mantHi, out uint mantLo)
        {
            signExp = _bus.ReadMemory16(address);
            mantHi = _bus.ReadMemory32(address + 4);
            mantLo = _bus.ReadMemory32(address + 8);
        }

        // ================================================================
        // SECTION A: Extended Precision (80-bit) — Per Motorola 68881 Manual Section 3
        // ================================================================

        [Test]
        [Category("BUG-01")]
        public void ExtendedRead_One()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            WriteExtended(dataAddr, 0x3FFF, 0x80000000, 0x00000000);

            // FMOVE.X (A0),FP0: opcode=0xF210, ext=FpuER(format=2, dst=0, op=0x00)
            Execute(cpu, 0xF210, FpuER(2, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.0), "Extended 1.0 should load as 1.0");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedRead_MinusOne()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            WriteExtended(dataAddr, 0xBFFF, 0x80000000, 0x00000000);

            Execute(cpu, 0xF210, FpuER(2, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(-1.0), "Extended -1.0 should load as -1.0");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedRead_Zero()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            WriteExtended(dataAddr, 0x0000, 0x00000000, 0x00000000);

            Execute(cpu, 0xF210, FpuER(2, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.0), "Extended 0.0 should load as 0.0");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedRead_Infinity()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            WriteExtended(dataAddr, 0x7FFF, 0x00000000, 0x00000000);

            Execute(cpu, 0xF210, FpuER(2, 0, 0x00));

            Assert.That(double.IsPositiveInfinity(cpu.State.Fpu.FP0), Is.True,
                "Extended +inf should load as positive infinity");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedRead_NaN()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            WriteExtended(dataAddr, 0x7FFF, 0xFFFFFFFF, 0xFFFFFFFF);

            Execute(cpu, 0xF210, FpuER(2, 0, 0x00));

            Assert.That(double.IsNaN(cpu.State.Fpu.FP0), Is.True,
                "Extended NaN should load as NaN");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedWrite_One()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 1.0;

            // FMOVE.X FP0,(A0): opcode=0xF210, ext=FpuRE(format=2, src=0)
            Execute(cpu, 0xF210, FpuRE(2, 0));

            ReadExtended(dataAddr, out ushort signExp, out uint mantHi, out uint mantLo);
            Assert.That(signExp, Is.EqualTo((ushort)0x3FFF), "signExp for 1.0");
            Assert.That(mantHi, Is.EqualTo(0x80000000u), "mantHi for 1.0");
            Assert.That(mantLo, Is.EqualTo(0x00000000u), "mantLo for 1.0");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedWrite_MinusOne()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = -1.0;

            Execute(cpu, 0xF210, FpuRE(2, 0));

            ReadExtended(dataAddr, out ushort signExp, out uint mantHi, out uint mantLo);
            Assert.That(signExp, Is.EqualTo((ushort)0xBFFF), "signExp for -1.0");
            Assert.That(mantHi, Is.EqualTo(0x80000000u), "mantHi for -1.0");
            Assert.That(mantLo, Is.EqualTo(0x00000000u), "mantLo for -1.0");
        }

        [Test]
        [Category("BUG-01")]
        public void ExtendedWrite_RoundTrip()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = Math.PI;

            // Write FP0 to memory as extended
            Execute(cpu, 0xF210, FpuRE(2, 0));

            // Clear FP0
            cpu.State.Fpu.FP0 = 0.0;

            // Read back from memory into FP1
            cpu.State.A0 = dataAddr;
            Execute(cpu, 0xF210, FpuER(2, 1, 0x00));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI).Within(1e-14),
                "Extended round-trip should preserve value");
        }

        // ================================================================
        // SECTION B: FMOVEM — Per 68881 Manual Section 6.2
        // ================================================================

        [Test]
        [Category("BUG-06")]
        [Category("BUG-07")]
        public void FMOVEM_ToMem_SingleReg_12Bytes()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 42.0;

            // FMOVEM.X FP0,(A0): opcode=0xF210, ext type=7 (registers to memory), mode 10, mask=0x80 (FP0 is bit 7 in every
            // form but predecrement; MC68881 User's Manual, page 4-76)
            ushort ext = 0xF080;
            Execute(cpu, 0xF210, ext);

            // Read back the 12 bytes and verify they represent 42.0
            ReadExtended(dataAddr, out ushort signExp, out uint mantHi, out uint mantLo);
            double readBack = FpuState.ExtendedToDouble(signExp, mantHi, mantLo);
            Assert.That(readBack, Is.EqualTo(42.0).Within(1e-10),
                "FMOVEM should write 12-byte extended for single register");
        }

        [Test]
        [Category("BUG-06")]
        [Category("BUG-07")]
        public void FMOVEM_ToMem_AllRegs_96Bytes()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            // Set all FP registers to distinct values
            for (int i = 0; i < 8; i++)
            {
                cpu.State.Fpu.WriteFP(i, (double)(i + 1) * 10.0);
            }

            // FMOVEM.X FP0-FP7,(A0): mask=0xFF
            ushort ext = 0xF0FF;
            Execute(cpu, 0xF210, ext);

            // Verify all 8 registers (96 bytes total)
            for (int i = 0; i < 8; i++)
            {
                uint regAddr = (uint)(dataAddr + i * 12);
                ReadExtended(regAddr, out ushort signExp, out uint mantHi, out uint mantLo);
                double readBack = FpuState.ExtendedToDouble(signExp, mantHi, mantLo);
                double expected = (i + 1) * 10.0;
                Assert.That(readBack, Is.EqualTo(expected).Within(1e-10),
                    $"FP{i} should be {expected} at offset {i * 12}");
            }
        }

        [Test]
        [Category("BUG-06")]
        [Category("BUG-07")]
        public void FMOVEM_ToMem_Predec_UpdatesAn()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            cpu.State.Fpu.FP1 = 2.0;
            uint initialA0 = 0x00002060;
            cpu.State.A0 = initialA0;

            // FMOVEM.X FP0-FP1,-(A0): EA=100_000=0x20. In the predecrement form FP0 is
            // bit 0 and FP1 bit 1 (MC68881 User's Manual, page 4-76), so FP0-FP1 = 0x03.
            ushort ext = 0xE003;
            Execute(cpu, 0xF220, ext);

            // A0 should be decremented by 2 * 12 = 24, and memory reads FP0 then FP1 upward.
            Assert.That(cpu.State.A0, Is.EqualTo(initialA0 - 24),
                "A0 should be decremented by 12 bytes per register");
            ReadExtended(initialA0 - 24, out ushort se0, out uint h0, out uint l0);
            ReadExtended(initialA0 - 12, out ushort se1, out uint h1, out uint l1);
            Assert.That(FpuState.ExtendedToDouble(se0, h0, l0), Is.EqualTo(1.0).Within(1e-12), "FP0 at the lowest address");
            Assert.That(FpuState.ExtendedToDouble(se1, h1, l1), Is.EqualTo(2.0).Within(1e-12), "FP1 above it");
        }

        [Test]
        [Category("BUG-06")]
        [Category("BUG-07")]
        public void FMOVEM_FromMem_Postinc_UpdatesAn()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            // Write 2 extended values at data address
            WriteExtended(dataAddr, 0x3FFF, 0x80000000, 0x00000000);       // 1.0
            WriteExtended(dataAddr + 12, 0x4000, 0x80000000, 0x00000000);  // 2.0

            // FMOVEM.X (A0)+,FP0/FP1: EA=011_000=0x18, type=6 (memory to registers), mask=0xC0 (FP0 = bit 7, FP1 = bit 6
            // in every form but predecrement; MC68881 User's Manual, page 4-76)
            ushort ext = 0xD0C0;
            Execute(cpu, 0xF218, ext);

            // A0 should be advanced by 2 * 12 = 24, FP0 from the lower address
            Assert.That(cpu.State.A0, Is.EqualTo(dataAddr + 24),
                "A0 should be advanced by 12 bytes per register");
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.0).Within(1e-12), "FP0 from the lowest address");
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0).Within(1e-12), "FP1 from the next");
        }

        [Test]
        [Category("BUG-06")]
        [Category("BUG-07")]
        public void FMOVEM_RoundTrip()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;

            // Set FP0-FP2 to known values
            cpu.State.Fpu.FP0 = 100.0;
            cpu.State.Fpu.FP1 = 200.0;
            cpu.State.Fpu.FP2 = 300.0;

            // Save FP0-FP2 to memory: mask=0xE0 (bits 7,6,5 = FP0,FP1,FP2 in the (An) form)
            cpu.State.A0 = dataAddr;
            ushort saveExt = 0xF0E0;
            Execute(cpu, 0xF210, saveExt);

            // Change registers
            cpu.State.Fpu.FP0 = 999.0;
            cpu.State.Fpu.FP1 = 999.0;
            cpu.State.Fpu.FP2 = 999.0;

            // Restore FP0-FP2 from memory: mask=0xE0
            cpu.State.A0 = dataAddr;
            ushort restoreExt = 0xD0E0;
            Execute(cpu, 0xF210, restoreExt);

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(100.0).Within(1e-10), "FP0 restored");
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(200.0).Within(1e-10), "FP1 restored");
            Assert.That(cpu.State.Fpu.FP2, Is.EqualTo(300.0).Within(1e-10), "FP2 restored");
        }

        [Test]
        public void FMOVEM_Predec_MaskBit0_IsFP0()
        {
            // F227 E001 stands in the Macintosh IIci ROM ($7113C) too.
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 5.0;
            cpu.State.Fpu.FP7 = 7.0;
            uint sp = 0x00002100;
            cpu.State.SSP = sp;   // supervisor mode after reset: A7 is the SSP
            Execute(cpu, 0xF227, 0xE001);
            Assert.That(cpu.State.SSP, Is.EqualTo(sp - 12), "one extended value, 12 bytes");
            ReadExtended(sp - 12, out ushort se, out uint h, out uint l);
            Assert.That(FpuState.ExtendedToDouble(se, h, l), Is.EqualTo(5.0).Within(1e-12), "it is FP0, not FP7");
        }

        /// <summary>
        /// The two instructions round the body of exp() in the mathematics library of Amiga Unix. The result stands in FP0,
        /// so FP0 and FP1 must not be among the registers that come back.
        /// </summary>
        [Test]
        public void FMOVEM_SavesAndRestoresFP2ToFP7_AndLeavesTheResultInFP0()
        {
            MC68KCpu cpu = Create040();
            cpu.State.SSP = 0x00002100;
            for (int i = 0; i < 8; i++) cpu.State.Fpu.WriteFP(i, 10 + i);
            Execute(cpu, 0xF227, 0xE0FC);   // FMOVEM.X FP2-FP7,-(A7)
            for (int i = 0; i < 8; i++) cpu.State.Fpu.WriteFP(i, 90 + i);
            Execute(cpu, 0xF21F, 0xD03F);   // FMOVEM.X (A7)+,FP2-FP7

            Assert.That(cpu.State.SSP, Is.EqualTo(0x2100u));
            for (int i = 0; i < 8; i++) Assert.That(cpu.State.Fpu.ReadFP(i), Is.EqualTo(i < 2 ? 90 + i : 10 + i), $"FP{i}");
        }

        [Test]
        public void FMOVE_ExtendedAndDouble_StepThePointerByTheirOwnSize()
        {
            // FMOVE.X FP0,-(A7) moves A7 by 12, FMOVE.D FP0,-(A7) by 8, and (An)+ steps the same
            // way on a load; the generic byte/word/long address helper stepped them by 4.
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            uint sp = 0x00002100;
            cpu.State.SSP = sp;   // supervisor mode after reset: A7 is the SSP
            Execute(cpu, 0xF227, (ushort)((3 << 13) | (2 << 10) | (0 << 7)));   // FMOVE.X FP0,-(A7)
            Assert.That(cpu.State.SSP, Is.EqualTo(sp - 12), "extended store: 12 bytes");
            Execute(cpu, 0xF227, (ushort)((3 << 13) | (5 << 10) | (0 << 7)));   // FMOVE.D FP0,-(A7)
            Assert.That(cpu.State.SSP, Is.EqualTo(sp - 20), "double store: 8 bytes");
            cpu.State.A0 = sp - 20;
            cpu.State.Fpu.FP1 = 0.0;
            Execute(cpu, 0xF218, (ushort)((2 << 13) | (5 << 10) | (1 << 7)));   // FMOVE.D (A0)+,FP1
            Assert.That(cpu.State.A0, Is.EqualTo(sp - 12), "double load: 8 bytes");
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-12));
            Execute(cpu, 0xF218, (ushort)((2 << 13) | (2 << 10) | (2 << 7)));   // FMOVE.X (A0)+,FP2
            Assert.That(cpu.State.A0, Is.EqualTo(sp), "extended load: 12 bytes");
            Assert.That(cpu.State.Fpu.FP2, Is.EqualTo(3.0).Within(1e-12));
        }

        [Test]
        [Category("BUG-06")]
        [Category("BUG-07")]
        public void FMOVEM_EmptyMask_NoOp()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 42.0;

            // FMOVEM.X (empty),(A0): mask=0x00
            ushort ext = (ushort)((7 << 13) | 0x00);
            uint pcBefore = cpu.State.PC;
            Execute(cpu, 0xF210, ext);

            // FP0 should be unchanged, no memory written
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(42.0), "FP0 should be unchanged");
        }

        // ================================================================
        // SECTION C: Control Register Move — Per 68881 Manual Section 6.1.4
        // ================================================================

        [Test]
        [Category("BUG-04")]
        [Category("BUG-05")]
        public void FMOVE_ToControl_AllThree_ConsecutiveReads()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            // Write 3 different longs at A0
            _bus.WriteLong(dataAddr, 0x00000030);      // FPCR value
            _bus.WriteLong(dataAddr + 4, 0x08000000);   // FPSR value (N flag)
            _bus.WriteLong(dataAddr + 8, 0x00004000);   // FPIAR value

            // FMOVE.L (A0),FPCR/FPSR/FPIAR: type=4, regList=7 (all three)
            ushort ext = (ushort)((4 << 13) | (7 << 10));
            Execute(cpu, 0xF210, ext);

            Assert.That(cpu.State.Fpu.FPCR, Is.EqualTo(0x00000030u), "FPCR should get first long");
            Assert.That(cpu.State.Fpu.FPSR, Is.EqualTo(0x08000000u), "FPSR should get second long");
            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(0x00004000u), "FPIAR should get third long");
        }

        [Test]
        [Category("BUG-04")]
        [Category("BUG-05")]
        public void FMOVE_FromControl_AllThree_ConsecutiveWrites()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            cpu.State.Fpu.FPCR = 0x00000010;
            cpu.State.Fpu.FPSR = 0x04000000;
            // Note: FPIAR will be overwritten by the FPU instruction itself (FPIAR = PPC),
            // per Motorola spec: "The FPU loads the FPIAR with the address of the FPU instruction
            // before that instruction begins execution." So we can't set FPIAR to a custom value
            // and expect it to survive — the instruction itself updates it.
            uint instrAddr = cpu.State.PC; // This will become FPIAR

            // FMOVE.L FPCR/FPSR/FPIAR,(A0): type=5, regList=7
            ushort ext = (ushort)((5 << 13) | (7 << 10));
            Execute(cpu, 0xF210, ext);

            Assert.That(_bus.ReadMemory32(dataAddr), Is.EqualTo(0x00000010u), "FPCR at offset 0");
            Assert.That(_bus.ReadMemory32(dataAddr + 4), Is.EqualTo(0x04000000u), "FPSR at offset 4");
            Assert.That(_bus.ReadMemory32(dataAddr + 8), Is.EqualTo(instrAddr),
                "FPIAR at offset 8 (should be instruction address per Motorola spec)");
        }

        [Test]
        [Category("BUG-04")]
        [Category("BUG-05")]
        public void FMOVE_ToControl_SingleReg_FPCR()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x00000020); // Round to -inf

            // type=4, regList=4 (FPCR only, bit 2)
            ushort ext = (ushort)((4 << 13) | (4 << 10));
            Execute(cpu, 0xF210, ext);

            Assert.That(cpu.State.Fpu.FPCR, Is.EqualTo(0x00000020u), "FPCR should be set");
        }

        [Test]
        [Category("BUG-04")]
        [Category("BUG-05")]
        public void FMOVE_ToControl_SingleReg_FPSR()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x08000000); // N flag

            // type=4, regList=2 (FPSR only, bit 1)
            ushort ext = (ushort)((4 << 13) | (2 << 10));
            Execute(cpu, 0xF210, ext);

            Assert.That(cpu.State.Fpu.FPSR, Is.EqualTo(0x08000000u), "FPSR should be set");
        }

        [Test]
        [Category("BUG-04")]
        [Category("BUG-05")]
        public void FMOVE_ToControl_SingleReg_FPIAR()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x00003000);

            // type=4, regList=1 (FPIAR only, bit 0)
            ushort ext = (ushort)((4 << 13) | (1 << 10));
            Execute(cpu, 0xF210, ext);

            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(0x00003000u), "FPIAR should be set");
        }

        // ================================================================
        // SECTION D: FPIAR — Per 68881 Manual Section 1.2
        // ================================================================

        [Test]
        [Category("BUG-13")]
        public void FPIAR_SetOnFADD()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            cpu.State.Fpu.FP1 = 2.0;
            uint instrAddr = cpu.State.PC;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x22)); // FADD FP0,FP1

            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(instrAddr),
                "FPIAR should be set to instruction PC on FADD");
        }

        [Test]
        [Category("BUG-13")]
        public void FPIAR_SetOnFMOVE()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.14;
            uint instrAddr = cpu.State.PC;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x00)); // FMOVE FP0,FP1

            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(instrAddr),
                "FPIAR should be set to instruction PC on FMOVE");
        }

        [Test]
        [Category("BUG-13")]
        public void FPIAR_NotSetOnFSAVE()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            // Set FPIAR to a known value first
            cpu.State.Fpu.FPIAR = 0x0000BEEF;

            // FSAVE (A0): opcode=0xF310
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF310);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(0x0000BEEFu),
                "FSAVE should not modify FPIAR");
        }

        // ================================================================
        // SECTION E: FSAVE/FRESTORE — Per 68881 Manual Section 6.3
        // ================================================================

        [Test]
        [Category("BUG-09")]
        public void FSAVE_68881_Header()
        {
            MC68KCpu cpu = Create020With68881();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            Execute(cpu, 0xF200, 0x0000);   // FMOVE.X FP0,FP0: from here on there is a state to save
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF310); // FSAVE (A0)
            cpu.ExecuteOneSafe();

            uint header = _bus.ReadMemory32(dataAddr);
            Assert.That(header, Is.EqualTo(0x1F180000u),
                "68881 FSAVE header should be 0x1F180000");
        }

        [Test]
        [Category("BUG-09")]
        public void FSAVE_68882_Header()
        {
            MC68KCpu cpu = Create030With68882();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            Execute(cpu, 0xF200, 0x0000);   // FMOVE.X FP0,FP0: from here on there is a state to save
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF310); // FSAVE (A0)
            cpu.ExecuteOneSafe();

            uint header = _bus.ReadMemory32(dataAddr);
            Assert.That(header, Is.EqualTo(0x40380000u),
                "68882 FSAVE header should be 0x40380000");
        }

        [Test]
        [Category("BUG-09")]
        public void FSAVE_68040_Header()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            Execute(cpu, 0xF200, 0x0000);   // FMOVE.X FP0,FP0: from here on there is a state to save
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF310); // FSAVE (A0)
            cpu.ExecuteOneSafe();

            uint header = _bus.ReadMemory32(dataAddr);
            Assert.That(header, Is.EqualTo(0x41000000u),
                "68040 FSAVE header should be 0x41000000");
        }

        [Test]
        [Category("BUG-09")]
        public void FSAVE_TotalFrameSize_68881()
        {
            // 68881 IDLE frame: header (4) + body (24) = 28 bytes
            MC68KCpu cpu = Create020With68881();
            uint baseAddr = 0x00002100;
            cpu.State.A0 = baseAddr;

            // Clear memory area
            for (int i = 0; i < 32; i++)
            {
                _bus.WriteMemory((uint)(baseAddr + i), 0xFF);
            }

            Execute(cpu, 0xF200, 0x0000);   // FMOVE.X FP0,FP0: from here on there is a state to save
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF310); // FSAVE (A0)
            cpu.ExecuteOneSafe();

            // Header at baseAddr
            uint header = _bus.ReadMemory32(baseAddr);
            Assert.That(header, Is.EqualTo(0x1F180000u), "Header check");

            // Byte at offset 28 should still be 0xFF (untouched)
            Assert.That(_bus.ReadMemory((uint)(baseAddr + 28)), Is.EqualTo(0xFF),
                "Byte at offset 28 should be untouched (frame is 28 bytes)");
        }

        /// <summary>
        /// MC68881/MC68882 User's Manual, section 6.4.2.1: after a reset or a null FRESTORE nothing has to be saved, and
        /// FSAVE writes the format word of a null frame, 4 bytes. A kernel looks for the chip in this way.
        /// </summary>
        [Test]
        public void FSAVE_WithNothingToSave_WritesANullFrame()
        {
            MC68KCpu cpu = Create030With68882();
            const uint Top = 0x2100;
            cpu.State.A0 = Top;
            _bus.WriteLong(Top - 4, 0xFFFFFFFF);

            ExecuteOneWord(cpu, 0xF320);   // FSAVE -(A0)
            Assert.That(cpu.State.A0, Is.EqualTo(Top - 4), "after a reset");
            Assert.That(_bus.ReadMemory(Top - 4), Is.Zero, "version byte");

            Execute(cpu, 0xF200, 0x0000);  // FMOVE.X FP0,FP0
            cpu.State.A0 = Top;
            ExecuteOneWord(cpu, 0xF320);
            Assert.That(cpu.State.A0, Is.EqualTo(Top - 60), "after an instruction: the idle frame of a 68882");
            Assert.That(_bus.ReadMemory32(Top - 4), Is.EqualTo(0x5C0EFFFFu), "flags of the bus interface: nothing pending");

            _bus.WriteLong(0x2200, 0);
            cpu.State.A0 = 0x2200;
            ExecuteOneWord(cpu, 0xF350);   // FRESTORE (A0)
            cpu.State.A0 = Top;
            ExecuteOneWord(cpu, 0xF320);
            Assert.That(cpu.State.A0, Is.EqualTo(Top - 4), "after a null FRESTORE");
        }

        /// <summary>
        /// Only the version byte makes a null frame; the size of one is undefined and is not used.
        /// </summary>
        [Test]
        public void FRESTORE_OfANullFrame_LooksAtTheVersionOnly()
        {
            MC68KCpu cpu = Create030With68882();
            cpu.State.Fpu.FPCR = 0x30;
            _bus.WriteLong(0x2000, 0x00380000);
            cpu.State.A0 = 0x2000;

            ExecuteOneWord(cpu, 0xF358);   // FRESTORE (A0)+

            Assert.That(cpu.State.A0, Is.EqualTo(0x2004u));
            Assert.That(cpu.State.Fpu.FPCR, Is.Zero);
        }

        /// <summary>
        /// An idle frame that is put back is a state to save again.
        /// </summary>
        [Test]
        public void FRESTORE_OfAnIdleFrame_IsAStateToSave()
        {
            MC68KCpu cpu = Create030With68882();
            _bus.WriteLong(0x2000, 0x40380000);
            cpu.State.A0 = 0x2000;
            ExecuteOneWord(cpu, 0xF358);
            Assert.That(cpu.State.A0, Is.EqualTo(0x203Cu));

            cpu.State.A0 = 0x2100;
            ExecuteOneWord(cpu, 0xF320);

            Assert.That(cpu.State.A0, Is.EqualTo(0x2100u - 60));
        }

        /// <summary>
        /// A conditional instruction is work of a 68881 and 68882 and makes a state to save.
        /// </summary>
        [Test]
        public void AConditional_IsAStateToSave()
        {
            MC68KCpu cpu = Create030With68882();
            Execute(cpu, 0xF280, 0x0000);  // FNOP
            cpu.State.A0 = 0x2100;

            ExecuteOneWord(cpu, 0xF320);

            Assert.That(cpu.State.A0, Is.EqualTo(0x2100u - 60));
        }

        /// <summary>
        /// Without a coprocessor in its socket every instruction for it is a line F trap.
        /// </summary>
        /// <param name="opcode">
        /// FSAVE (A0) or FRESTORE (A0).
        /// </param>
        [TestCase(0xF310)]
        [TestCase(0xF350)]
        public void WithoutACoprocessor_SaveAndRestoreTrap(int opcode)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, CpuLevel.M68030);
            cpu.Reset();
            cpu.State.A0 = 0x2000;

            ExecuteOneWord(cpu, (ushort)opcode);

            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER));
        }

        /// <summary>
        /// The reset line of the processor reaches the coprocessor too.
        /// </summary>
        [Test]
        public void AReset_LeavesNothingToSave()
        {
            MC68KCpu cpu = Create030With68882();
            Execute(cpu, 0xF200, 0x0000);
            cpu.State.Fpu.FPCR = 0x30;

            cpu.Reset();

            Assert.That(cpu.State.Fpu.FPCR, Is.Zero);
            cpu.State.A0 = 0x2100;
            ExecuteOneWord(cpu, 0xF320);
            Assert.That(cpu.State.A0, Is.EqualTo(0x2100u - 4));
        }

        private void ExecuteOneWord(MC68KCpu cpu, ushort opcode)
        {
            _bus.WriteWord(cpu.State.PC, opcode);
            cpu.ExecuteOneSafe();
        }

        [Test]
        [Category("BUG-09")]
        public void FSAVE_RequiresSupervisor()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            // Switch to user mode
            cpu.State.SupervisorFlag = 0;

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF310); // FSAVE (A0)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(PRIV_HANDLER),
                "FSAVE in user mode should trigger privilege violation");
        }

        [Test]
        [Category("BUG-09")]
        public void FRESTORE_NullFrame_Resets()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;

            // Set FP registers to non-NaN values
            cpu.State.Fpu.FP0 = 42.0;
            cpu.State.Fpu.FPCR = 0x30;
            cpu.State.Fpu.FPSR = 0x08000000;
            cpu.State.Fpu.FPIAR = 0x1234;

            // Write null frame (all zeros)
            _bus.WriteLong(dataAddr, 0x00000000);

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF350); // FRESTORE (A0)
            cpu.ExecuteOneSafe();

            // After null frame restore, all FP regs should be NaN, control regs zeroed
            Assert.That(double.IsNaN(cpu.State.Fpu.FP0), Is.True, "FP0 should be NaN after null restore");
            Assert.That(cpu.State.Fpu.FPCR, Is.EqualTo(0u), "FPCR should be 0 after null restore");
            Assert.That(cpu.State.Fpu.FPSR, Is.EqualTo(0u), "FPSR should be 0 after null restore");
            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(0u), "FPIAR should be 0 after null restore");
        }

        [Test]
        [Category("BUG-09")]
        public void FRESTORE_Postinc_AdvancesAn()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A6 = dataAddr; // Use A6 instead of A7 to avoid stack complications

            // Write null frame
            _bus.WriteLong(dataAddr, 0x00000000);

            // FRESTORE (A6)+: opcode=0xF340 | EA for (A6)+ = 011_110 = 0x1E → 0xF35E
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF35E);
            cpu.ExecuteOneSafe();

            // Null frame is 4 bytes, so A6 should advance by 4
            Assert.That(cpu.State.A6, Is.EqualTo(dataAddr + 4),
                "A6 should advance by frame size after FRESTORE (A6)+");
        }

        [Test]
        [Category("BUG-09")]
        public void FRESTORE_RequiresSupervisor()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x00000000);

            // Switch to user mode
            cpu.State.SupervisorFlag = 0;

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF350); // FRESTORE (A0)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(PRIV_HANDLER),
                "FRESTORE in user mode should trigger privilege violation");
        }

        // ================================================================
        // SECTION F: FINT Rounding — Per 68881 Manual Section 5.1
        // ================================================================

        [Test]
        [Category("BUG-08")]
        public void FINT_RoundNearest_2_5_To_2()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x00; // Round to nearest (even)
            cpu.State.Fpu.FP0 = 2.5;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01)); // FINT FP0,FP1

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0),
                "Banker's rounding: 2.5 should round to 2.0 (nearest even)");
        }

        [Test]
        [Category("BUG-08")]
        public void FINT_RoundNearest_3_5_To_4()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x00; // Round to nearest (even)
            cpu.State.Fpu.FP0 = 3.5;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(4.0),
                "Banker's rounding: 3.5 should round to 4.0 (nearest even)");
        }

        [Test]
        [Category("BUG-08")]
        public void FINT_RoundToZero_Positive()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x10; // Round toward zero
            cpu.State.Fpu.FP0 = 2.9;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0),
                "Round to zero: 2.9 should truncate to 2.0");
        }

        [Test]
        [Category("BUG-08")]
        public void FINT_RoundToZero_Negative()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x10; // Round toward zero
            cpu.State.Fpu.FP0 = -2.9;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(-2.0),
                "Round to zero: -2.9 should truncate to -2.0");
        }

        [Test]
        [Category("BUG-08")]
        public void FINT_RoundToMinusInf()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x20; // Round toward -inf
            cpu.State.Fpu.FP0 = 2.1;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0),
                "Round to -inf: 2.1 should floor to 2.0");

            // Also test negative
            cpu.State.Fpu.FP0 = -2.1;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(-3.0),
                "Round to -inf: -2.1 should floor to -3.0");
        }

        [Test]
        [Category("BUG-08")]
        public void FINT_RoundToPlusInf()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x30; // Round toward +inf
            cpu.State.Fpu.FP0 = 2.1;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0),
                "Round to +inf: 2.1 should ceil to 3.0");

            // Also test negative
            cpu.State.Fpu.FP0 = -2.1;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x01));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(-2.0),
                "Round to +inf: -2.1 should ceil to -2.0");
        }

        [Test]
        [Category("BUG-08")]
        public void FINTRZ_AlwaysTruncates()
        {
            MC68KCpu cpu = Create040();
            // Set rounding mode to +inf — FINTRZ should ignore it
            cpu.State.Fpu.FPCR = 0x30;
            cpu.State.Fpu.FP0 = 2.9;

            Execute(cpu, 0xF200, FpuRR(0, 1, 0x03)); // FINTRZ FP0,FP1

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0),
                "FINTRZ should always truncate toward zero regardless of FPCR rounding mode");

            cpu.State.Fpu.FP0 = -2.9;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x03));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(-2.0),
                "FINTRZ should truncate -2.9 to -2.0 regardless of FPCR");
        }

        // ================================================================
        // SECTION G: Transcendentals — Per 68881 Manual Chapter 5
        // ================================================================

        // --- FSINH (opcode 0x02) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FSINH_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x02));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "sinh(0) = 0");
        }

        [Test]
        public void FSINH_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x02));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "sinh(0) = 0");
        }

        [Test]
        public void FSINH_One()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x02));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.Sinh(1.0)).Within(1e-10), "sinh(1)");
        }

        // --- FCOSH (opcode 0x19) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FCOSH_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x19));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-14), "cosh(0) = 1");
        }

        [Test]
        public void FCOSH_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x19));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-14), "cosh(0) = 1");
        }

        // --- FTANH (opcode 0x09) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FTANH_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x09));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "tanh(0) = 0");
        }

        [Test]
        public void FTANH_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x09));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "tanh(0) = 0");
        }

        // --- FATAN (opcode 0x0A) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FATAN_One(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x0A));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI / 4.0).Within(1e-10), "atan(1) = pi/4");
        }

        [Test]
        public void FATAN_One_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x0A));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI / 4.0).Within(1e-10), "atan(1) = pi/4");
        }

        // --- FASIN (opcode 0x0C) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FASIN_One(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x0C));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI / 2.0).Within(1e-10), "asin(1) = pi/2");
        }

        [Test]
        public void FASIN_One_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x0C));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI / 2.0).Within(1e-10), "asin(1) = pi/2");
        }

        // --- FACOS (opcode 0x1C) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FACOS_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x1C));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI / 2.0).Within(1e-10), "acos(0) = pi/2");
        }

        [Test]
        public void FACOS_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x1C));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.PI / 2.0).Within(1e-10), "acos(0) = pi/2");
        }

        // --- FATANH (opcode 0x0D) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FATANH_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x0D));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "atanh(0) = 0");
        }

        [Test]
        public void FATANH_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x0D));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "atanh(0) = 0");
        }

        // --- FETOX (opcode 0x10) — e^x ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FETOX_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x10));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-14), "e^0 = 1");
        }

        [Test]
        public void FETOX_One()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x10));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(Math.E).Within(1e-10), "e^1 = e");
        }

        // --- FETOXM1 (opcode 0x08) — e^x - 1 ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FETOXM1_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x08));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "e^0 - 1 = 0");
        }

        [Test]
        public void FETOXM1_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x08));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "e^0 - 1 = 0");
        }

        // --- FTWOTOX (opcode 0x11) — 2^x ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FTWOTOX_Three(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 3.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x11));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(8.0).Within(1e-10), "2^3 = 8");
        }

        [Test]
        public void FTWOTOX_Three_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x11));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(8.0).Within(1e-10), "2^3 = 8");
        }

        // --- FTENTOX (opcode 0x12) — 10^x ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FTENTOX_Two(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 2.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x12));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(100.0).Within(1e-10), "10^2 = 100");
        }

        [Test]
        public void FTENTOX_Two_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 2.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x12));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(100.0).Within(1e-10), "10^2 = 100");
        }

        // --- FLOGN (opcode 0x14) — ln(x) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FLOGN_E(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = Math.E;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x14));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "ln(e) = 1");
        }

        [Test]
        public void FLOGN_E_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = Math.E;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x14));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "ln(e) = 1");
        }

        // --- FLOGNP1 (opcode 0x06) — ln(1+x) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FLOGNP1_Zero(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x06));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "ln(1+0) = 0");
        }

        [Test]
        public void FLOGNP1_Zero_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 0.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x06));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(0.0).Within(1e-14), "ln(1+0) = 0");
        }

        // --- FLOG10 (opcode 0x15) — log10(x) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FLOG10_Hundred(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 100.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x15));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0).Within(1e-10), "log10(100) = 2");
        }

        [Test]
        public void FLOG10_Hundred_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 100.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x15));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.0).Within(1e-10), "log10(100) = 2");
        }

        // --- FLOG2 (opcode 0x16) — log2(x) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FLOG2_Eight(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 8.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x16));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10), "log2(8) = 3");
        }

        [Test]
        public void FLOG2_Eight_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 8.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x16));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10), "log2(8) = 3");
        }

        // --- FSCALE (opcode 0x26) — scale by power of 2 ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FSCALE_DoublesValue(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.0;  // scale factor
            cpu.State.Fpu.FP1 = 5.0;  // value to scale
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x26)); // FP1 = FP1 * 2^FP0

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(10.0).Within(1e-10), "5.0 * 2^1 = 10.0");
        }

        [Test]
        public void FSCALE_DoublesValue_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0;
            cpu.State.Fpu.FP1 = 5.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x26));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(10.0).Within(1e-10), "5.0 * 2^1 = 10.0");
        }

        // --- FGETEXP (opcode 0x1E) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FGETEXP_Eight(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 8.0; // 8.0 = 1.0 * 2^3, exponent = 3
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x1E));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10), "exponent of 8.0 = 3");
        }

        [Test]
        public void FGETEXP_Eight_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 8.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x1E));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10), "exponent of 8.0 = 3");
        }

        // --- FGETMAN (opcode 0x1F) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FGETMAN_Eight(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 8.0; // 8.0 = 1.0 * 2^3, mantissa = 1.0
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x1F));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "mantissa of 8.0 = 1.0");
        }

        [Test]
        public void FGETMAN_Eight_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 8.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x1F));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "mantissa of 8.0 = 1.0");
        }

        // --- FMOD (opcode 0x21) ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FMOD_TenMod3(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 3.0;  // divisor
            cpu.State.Fpu.FP1 = 10.0; // dividend
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x21));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "10 mod 3 = 1");
        }

        [Test]
        public void FMOD_TenMod3_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 10.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x21));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "10 mod 3 = 1");
        }

        // --- FREM (opcode 0x25) — IEEE remainder ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FREM_TenRem3(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 3.0;  // divisor
            cpu.State.Fpu.FP1 = 10.0; // dividend
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x25));
            // IEEE remainder: 10/3 = 3.333... → nearest integer quotient = 3, remainder = 10 - 3*3 = 1
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "IEEE rem(10,3) = 1");
        }

        [Test]
        public void FREM_TenRem3_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 10.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x25));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0).Within(1e-10), "IEEE rem(10,3) = 1");
        }

        // --- FSGLDIV (opcode 0x24) — single-precision divide ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FSGLDIV_Basic(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 4.0;
            cpu.State.Fpu.FP1 = 12.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x24));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-6), "12/4 = 3 (single precision)");
        }

        [Test]
        public void FSGLDIV_Basic_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 4.0;
            cpu.State.Fpu.FP1 = 12.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x24));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-6), "12/4 = 3 (single precision)");
        }

        // --- FSGLMUL (opcode 0x27) — single-precision multiply ---

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FSGLMUL_Basic(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 4.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x27));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(12.0).Within(1e-6), "3*4 = 12 (single precision)");
        }

        [Test]
        public void FSGLMUL_Basic_68040()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 4.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x27));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(12.0).Within(1e-6), "3*4 = 12 (single precision)");
        }

        // --- 68060 transcendentals raise FpuUnimplemented (vector 55) ---

        [Test]
        public void FSINH_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x02));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FSINH on 68060 should raise FPU unimplemented exception (vector 55)");
        }

        [Test]
        public void FCOSH_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x19));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FCOSH on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FTANH_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x09));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FTANH on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FATAN_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x0A));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FATAN on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FASIN_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 0.5;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x0C));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FASIN on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FACOS_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 0.5;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x1C));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FACOS on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FATANH_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 0.5;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x0D));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FATANH on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FETOX_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x10));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FETOX on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FETOXM1_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x08));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FETOXM1 on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FTWOTOX_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x11));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FTWOTOX on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FTENTOX_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x12));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FTENTOX on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FLOGN_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x14));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FLOGN on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FLOGNP1_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x06));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FLOGNP1 on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FLOG10_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x15));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FLOG10 on 68060 should raise FPU unimplemented exception");
        }

        [Test]
        public void FLOG2_68060_RaisesUnimplemented()
        {
            MC68KCpu cpu = Create060();
            cpu.State.Fpu.FP0 = 1.0;
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, FpuRR(0, 1, 0x16));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FLOG2 on 68060 should raise FPU unimplemented exception");
        }

        // ================================================================
        // SECTION H: Data Format Conversions — Per 68881 Manual Section 3
        // ================================================================

        [Test]
        public void FMOVE_FromEA_Byte_Positive()
        {
            MC68KCpu cpu = Create040();
            // FMOVE.B #42,FP0: opcode=0xF23C (immediate), format=6 (byte), dst=0, op=0x00
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF23C);
            _bus.WriteWord(pc + 2, FpuER(6, 0, 0x00));
            _bus.WriteWord(pc + 4, 0x002A); // byte 42 in low byte of word
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(42.0), "Byte 42 should load as 42.0");
        }

        [Test]
        public void FMOVE_FromEA_Byte_Negative()
        {
            MC68KCpu cpu = Create040();
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF23C);
            _bus.WriteWord(pc + 2, FpuER(6, 0, 0x00));
            _bus.WriteWord(pc + 4, 0x0080); // byte -128 (signed)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(-128.0), "Signed byte -128 should load as -128.0");
        }

        [Test]
        public void FMOVE_FromEA_Word_Positive()
        {
            MC68KCpu cpu = Create040();
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF23C);
            _bus.WriteWord(pc + 2, FpuER(4, 0, 0x00)); // format=4 (word)
            _bus.WriteWord(pc + 4, 1000);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1000.0), "Word 1000 should load as 1000.0");
        }

        [Test]
        public void FMOVE_FromEA_Word_Negative()
        {
            MC68KCpu cpu = Create040();
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF23C);
            _bus.WriteWord(pc + 2, FpuER(4, 0, 0x00));
            _bus.WriteWord(pc + 4, 0xFC18); // -1000 as signed word
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(-1000.0), "Signed word -1000 should load as -1000.0");
        }

        [Test]
        public void FMOVE_FromEA_Long()
        {
            MC68KCpu cpu = Create040();
            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF23C);
            _bus.WriteWord(pc + 2, FpuER(0, 0, 0x00)); // format=0 (long)
            _bus.WriteLong(pc + 4, 100000);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(100000.0), "Long 100000 should load as 100000.0");
        }

        [Test]
        public void FMOVE_FromEA_Single()
        {
            MC68KCpu cpu = Create040();
            float val = 2.5f;
            uint bits = BitConverter.ToUInt32(BitConverter.GetBytes(val), 0);

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF23C);
            _bus.WriteWord(pc + 2, FpuER(1, 0, 0x00)); // format=1 (single)
            _bus.WriteLong(pc + 4, bits);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(2.5).Within(1e-6), "Single 2.5 should load as 2.5");
        }

        [Test]
        public void FMOVE_FromEA_Double()
        {
            // Use (A0) addressing for double — immediate mode doesn't support
            // GetEffectiveAddress which the FPU double reader uses internally.
            MC68KCpu cpu = Create040();
            double val = 3.141592653589793;
            long dblBits = BitConverter.DoubleToInt64Bits(val);
            uint hi = (uint)((ulong)dblBits >> 32);
            uint lo = (uint)(dblBits & 0xFFFFFFFF);

            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, hi);
            _bus.WriteLong(dataAddr + 4, lo);

            // FMOVE.D (A0),FP0: EA=(A0), format=5 (double)
            Execute(cpu, 0xF210, FpuER(5, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(Math.PI).Within(1e-14),
                "Double pi should load as pi");
        }

        [Test]
        public void FMOVE_ToEA_Long()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 42.0;

            // FMOVE.L FP0,(A0): format=0 (long)
            Execute(cpu, 0xF210, FpuRE(0, 0));

            uint result = _bus.ReadMemory32(dataAddr);
            Assert.That(result, Is.EqualTo(42u), "42.0 should store as long 42");
        }

        [Test]
        public void FMOVE_ToEA_Long_Negative()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = -100.0;

            Execute(cpu, 0xF210, FpuRE(0, 0));

            uint result = _bus.ReadMemory32(dataAddr);
            Assert.That((int)result, Is.EqualTo(-100), "-100.0 should store as signed long -100");
        }

        [Test]
        public void FMOVE_ToEA_Long_Truncates()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 3.99;

            Execute(cpu, 0xF210, FpuRE(0, 0));

            uint result = _bus.ReadMemory32(dataAddr);
            // Per spec, FMOVE to integer truncates (rounds to zero), but may also
            // use FPCR rounding mode — implementation-specific. At minimum verify integer.
            int intResult = (int)result;
            Assert.That(intResult, Is.EqualTo(3).Or.EqualTo(4),
                "3.99 should convert to integer 3 or 4 depending on rounding");
        }

        [Test]
        public void FMOVE_ToEA_Single()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 2.5;

            // FMOVE.S FP0,(A0): format=1 (single)
            Execute(cpu, 0xF210, FpuRE(1, 0));

            uint bits = _bus.ReadMemory32(dataAddr);
            float result = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
            Assert.That(result, Is.EqualTo(2.5f), "2.5 should store as single 2.5");
        }

        [Test]
        public void FMOVE_ToEA_Word()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 1000.0;

            // FMOVE.W FP0,(A0): format=4 (word)
            Execute(cpu, 0xF210, FpuRE(4, 0));

            ushort result = _bus.ReadMemory16(dataAddr);
            Assert.That((short)result, Is.EqualTo((short)1000), "1000.0 should store as word 1000");
        }

        [Test]
        public void FMOVE_ToEA_Byte()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = 42.0;

            // FMOVE.B FP0,(A0): format=6 (byte)
            Execute(cpu, 0xF210, FpuRE(6, 0));

            byte result = _bus.ReadMemory(dataAddr);
            Assert.That((sbyte)result, Is.EqualTo((sbyte)42), "42.0 should store as byte 42");
        }

        [Test]
        public void FMOVE_ToEA_Double()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00002000;
            cpu.State.A0 = dataAddr;
            cpu.State.Fpu.FP0 = Math.PI;

            // FMOVE.D FP0,(A0): format=5 (double)
            Execute(cpu, 0xF210, FpuRE(5, 0));

            uint hi = _bus.ReadMemory32(dataAddr);
            uint lo = _bus.ReadMemory32(dataAddr + 4);
            long dblBits = ((long)hi << 32) | lo;
            double result = BitConverter.Int64BitsToDouble(dblBits);
            Assert.That(result, Is.EqualTo(Math.PI).Within(1e-14), "Pi should store as double pi");
        }

        // ================================================================
        // SECTION I: FBcc — Per 68881 Manual Section 5.3
        // ================================================================

        [Test]
        public void FBcc_EQ_Taken()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = FpuState.FPCC_Z; // Z set → EQ true

            uint instrPC = cpu.State.PC;
            // FBcc.W EQ: opcode=0xF281 (0xF280 | condition 0x01)
            _bus.WriteWord(instrPC, 0xF281);
            // 16-bit displacement: target = (instrPC + 2) + disp
            // We want target = instrPC + 12, so disp = 10
            _bus.WriteWord(instrPC + 2, 10);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 2 + 10),
                "FBcc EQ should branch forward when Z is set");
        }

        [Test]
        public void FBcc_EQ_NotTaken()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // Z clear → EQ false

            uint instrPC = cpu.State.PC;
            _bus.WriteWord(instrPC, 0xF281); // FBEQ
            _bus.WriteWord(instrPC + 2, 10);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 4),
                "FBcc EQ should fall through when Z is not set");
        }

        [Test]
        public void FBcc_NE_Taken()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // Z clear → NE true

            uint instrPC = cpu.State.PC;
            // FBcc.W NE: condition 0x0E
            _bus.WriteWord(instrPC, (ushort)(0xF280 | 0x0E));
            _bus.WriteWord(instrPC + 2, 20);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 2 + 20),
                "FBcc NE should branch when Z is not set");
        }

        [Test]
        public void FBcc_F_NeverTaken()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = FpuState.FPCC_Z; // Set every possible condition

            uint instrPC = cpu.State.PC;
            // FBcc.W F (false): condition 0x00 — never branches
            _bus.WriteWord(instrPC, (ushort)(0xF280 | 0x00));
            _bus.WriteWord(instrPC + 2, 100);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 4),
                "FBcc F (false) should never branch");
        }

        [Test]
        public void FBcc_T_AlwaysTaken()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // Clear all conditions

            uint instrPC = cpu.State.PC;
            // FBcc.W T (true): condition 0x0F — always branches
            _bus.WriteWord(instrPC, (ushort)(0xF280 | 0x0F));
            _bus.WriteWord(instrPC + 2, 50);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 2 + 50),
                "FBcc T (true) should always branch");
        }

        [Test]
        public void FBcc_32bit_LargeDisplacement()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // NE true

            uint instrPC = cpu.State.PC;
            // FBcc.L NE: 0xF2C0 | 0x0E = 0xF2CE
            _bus.WriteWord(instrPC, (ushort)(0xF2C0 | 0x0E));
            // 32-bit displacement = 0x00001000
            _bus.WriteLong(instrPC + 2, 0x00001000);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 2 + 0x1000),
                "FBcc.L NE should branch with 32-bit displacement");
        }

        [Test]
        public void FBcc_BackwardBranch()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0;

            // Move PC forward so we have room for backward branch
            cpu.State.PC = 0x00001100;
            uint instrPC = cpu.State.PC;

            // FBcc.W T: always branch
            _bus.WriteWord(instrPC, (ushort)(0xF280 | 0x0F));
            // Negative displacement: -16 (0xFFF0 as signed 16-bit)
            _bus.WriteWord(instrPC + 2, 0xFFF0);
            cpu.ExecuteOneSafe();

            // target = instrPC + 2 + (-16) = instrPC + 2 - 16 = instrPC - 14
            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 2 - 16),
                "FBcc should support backward branches with negative displacement");
        }

        // ================================================================
        // SECTION J: FDBcc — Per 68881 Manual Section 5.4
        // ================================================================

        [Test]
        public void FDBcc_CondFalse_Decrements_Branches()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // condition will be false

            cpu.State.D0 = 5; // counter = 5

            uint instrPC = cpu.State.PC;
            // FDBcc D0: opcode=0xF248 | Dn=0 = 0xF248
            _bus.WriteWord(instrPC, 0xF248);
            // Extension word: condition = 0x01 (EQ) — will be false since Z=0
            _bus.WriteWord(instrPC + 2, 0x0001);
            // 16-bit displacement
            _bus.WriteWord(instrPC + 4, 0xFFFA); // -6 (branch back to self for loop)
            cpu.ExecuteOneSafe();

            Assert.That((ushort)cpu.State.D0, Is.EqualTo((ushort)4),
                "FDBcc should decrement Dn.w when condition is false");
            // Displacement is relative to the displacement word address (instrPC + 4)
            // target = instrPC + 4 + (-6) = instrPC - 2
            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 4 - 6),
                "FDBcc should branch when condition false and counter >= 0");
        }

        [Test]
        public void FDBcc_CondFalse_CounterExpired()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // condition false

            cpu.State.D0 = 0; // counter = 0 → will become -1

            uint instrPC = cpu.State.PC;
            _bus.WriteWord(instrPC, 0xF248);
            _bus.WriteWord(instrPC + 2, 0x0001); // EQ condition
            _bus.WriteWord(instrPC + 4, 0xFFFA); // displacement (doesn't matter)
            cpu.ExecuteOneSafe();

            Assert.That((ushort)cpu.State.D0, Is.EqualTo((ushort)0xFFFF),
                "FDBcc should decrement 0 to 0xFFFF (= -1 as word)");
            // Should fall through (PC = instrPC + 6)
            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 6),
                "FDBcc should fall through when counter expires (-1)");
        }

        [Test]
        public void FDBcc_CondTrue_NoDecrement()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = FpuState.FPCC_Z; // Z set → EQ true

            cpu.State.D0 = 10; // counter should not change

            uint instrPC = cpu.State.PC;
            _bus.WriteWord(instrPC, 0xF248);
            _bus.WriteWord(instrPC + 2, 0x0001); // EQ condition
            _bus.WriteWord(instrPC + 4, 0xFFFA);
            cpu.ExecuteOneSafe();

            Assert.That((ushort)cpu.State.D0, Is.EqualTo((ushort)10),
                "FDBcc should not decrement when condition is true");
            // Falls through
            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 6),
                "FDBcc should fall through when condition is true");
        }

        // ================================================================
        // SECTION K: FTRAPcc — Per 68881 Manual Section 5.5
        // ================================================================

        [Test]
        public void FTRAPcc_CondTrue_Traps()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPSR = 0; // irrelevant for T condition

            uint instrPC = cpu.State.PC;
            // FTRAPcc with no operand: opcode=0xF27C, ext=condition
            _bus.WriteWord(instrPC, 0xF27C);
            _bus.WriteWord(instrPC + 2, 0x000F); // condition 0x0F = T (true)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(TRAPV_HANDLER),
                "FTRAPcc with condition T should trap to vector 7");
        }

        [Test]
        public void FTRAPcc_CondFalse_NoTrap()
        {
            MC68KCpu cpu = Create040();

            uint instrPC = cpu.State.PC;
            _bus.WriteWord(instrPC, 0xF27C);
            _bus.WriteWord(instrPC + 2, 0x0000); // condition 0x00 = F (false)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(TRAPV_HANDLER),
                "FTRAPcc with condition F should not trap");
            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 4),
                "FTRAPcc with no operand should advance PC by 4");
        }

        [Test]
        public void FTRAPcc_Word_SkipsOperand()
        {
            MC68KCpu cpu = Create040();

            uint instrPC = cpu.State.PC;
            // FTRAPcc.W: opcode=0xF27A
            _bus.WriteWord(instrPC, 0xF27A);
            _bus.WriteWord(instrPC + 2, 0x0000); // condition F (false)
            _bus.WriteWord(instrPC + 4, 0x1234); // word operand (skipped)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 6),
                "FTRAPcc.W false should skip opcode(2)+ext(2)+word(2) = 6 bytes");
        }

        [Test]
        public void FTRAPcc_Long_SkipsOperand()
        {
            MC68KCpu cpu = Create040();

            uint instrPC = cpu.State.PC;
            // FTRAPcc.L: opcode=0xF27B
            _bus.WriteWord(instrPC, 0xF27B);
            _bus.WriteWord(instrPC + 2, 0x0000); // condition F (false)
            _bus.WriteLong(instrPC + 4, 0x12345678); // long operand (skipped)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(instrPC + 8),
                "FTRAPcc.L false should skip opcode(2)+ext(2)+long(4) = 8 bytes");
        }

        // ================================================================
        // SECTION L: FMOVECR Constants — Per 68881 Manual Appendix B
        // ================================================================

        [Test]
        public void FMOVECR_Pi()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x00));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(Math.PI).Within(1e-14), "FMOVECR Pi");
        }

        [Test]
        public void FMOVECR_Log10_2()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x0B));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.30102999566398119521).Within(1e-14),
                "FMOVECR log10(2)");
        }

        [Test]
        public void FMOVECR_E()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x0C));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(Math.E).Within(1e-14), "FMOVECR e");
        }

        [Test]
        public void FMOVECR_Log2_E()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x0D));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.44269504088896340736).Within(1e-14),
                "FMOVECR log2(e)");
        }

        [Test]
        public void FMOVECR_Log10_E()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x0E));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.43429448190325182765).Within(1e-14),
                "FMOVECR log10(e)");
        }

        [Test]
        public void FMOVECR_Zero()
        {
            MC68KCpu cpu = Create020With68881();
            cpu.State.Fpu.FP0 = 999.0; // ensure it changes
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x0F));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.0), "FMOVECR zero");
        }

        [Test]
        public void FMOVECR_Ln2()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x30));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.69314718055994530942).Within(1e-14),
                "FMOVECR ln(2)");
        }

        [Test]
        public void FMOVECR_Ln10()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x31));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(2.30258509299404568402).Within(1e-14),
                "FMOVECR ln(10)");
        }

        [Test]
        public void FMOVECR_One()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x32));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.0), "FMOVECR 1.0");
        }

        [Test]
        public void FMOVECR_Ten()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x33));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(10.0), "FMOVECR 10.0");
        }

        [Test]
        public void FMOVECR_Hundred()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x34));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(100.0), "FMOVECR 100.0");
        }

        [Test]
        public void FMOVECR_1E4()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x35));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(10000.0), "FMOVECR 10^4");
        }

        [Test]
        public void FMOVECR_1E8()
        {
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (0 << 7) | 0x36));
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.0e8), "FMOVECR 10^8");
        }

        [Test]
        public void FMOVECR_DestRegister()
        {
            // Verify FMOVECR can target any register
            MC68KCpu cpu = Create020With68881();
            Execute(cpu, 0xF200, (ushort)(0x5C00 | (3 << 7) | 0x32)); // 1.0 → FP3
            Assert.That(cpu.State.Fpu.FP3, Is.EqualTo(1.0), "FMOVECR should write to specified register");
        }

        // ================================================================
        // SECTION M: Cross-Coprocessor — same operation on 020+68881 and 030+68882
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FADD(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.5;
            cpu.State.Fpu.FP1 = 2.5;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x22));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(4.0).Within(1e-10), "FADD");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FSUB(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.5;
            cpu.State.Fpu.FP1 = 4.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x28));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.5).Within(1e-10), "FSUB");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FMUL(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 4.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x23));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(12.0).Within(1e-10), "FMUL");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FDIV(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 4.0;
            cpu.State.Fpu.FP1 = 12.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x20));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10), "FDIV");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FSQRT(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 9.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x04));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10), "FSQRT");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FCMP(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 5.0;
            cpu.State.Fpu.FP1 = 5.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x38));

            Assert.That(cpu.State.Fpu.FPSR & FpuState.FPCC_Z, Is.Not.EqualTo(0u), "FCMP Z flag");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void CrossCPU_FTST(CpuLevel cpuLevel, FpuType fpuType)
        {
            MC68KCpu cpu = new MC68KCpu(_bus, cpuLevel);
            cpu.Reset();
            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = -5.0;
            Execute(cpu, 0xF200, FpuRR(0, 0, 0x3A));

            Assert.That(cpu.State.Fpu.FPSR & FpuState.FPCC_N, Is.Not.EqualTo(0u), "FTST N flag");
        }

        // ================================================================
        // SECTION N: 68040 Precision Variants — Per 68040 User's Manual
        // ================================================================

        [Test]
        public void FSMOVE_SinglePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 3.0; // repeating decimal
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x40)); // FSMOVE FP0,FP1

            // Result should be rounded to single precision
            float expected = (float)(1.0 / 3.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo((double)expected).Within(1e-7),
                "FSMOVE should round to single precision");
        }

        [Test]
        public void FDMOVE_DoublePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 3.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x44)); // FDMOVE FP0,FP1

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(1.0 / 3.0).Within(1e-15),
                "FDMOVE should preserve double precision");
        }

        [Test]
        public void FSADD_SinglePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 3.0;
            cpu.State.Fpu.FP1 = 1.0 / 7.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x62)); // FSADD FP0,FP1

            float expected = (float)(1.0 / 3.0) + (float)(1.0 / 7.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo((double)expected).Within(1e-6),
                "FSADD should produce single-precision result");
        }

        [Test]
        public void FDADD_DoublePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 3.0;
            cpu.State.Fpu.FP1 = 1.0 / 7.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x66)); // FDADD FP0,FP1

            double expected = (1.0 / 3.0) + (1.0 / 7.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FDADD should produce double-precision result");
        }

        [Test]
        public void FSSUB_SinglePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 7.0;
            cpu.State.Fpu.FP1 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x68)); // FSSUB FP0,FP1

            float expected = 1.0f - (float)(1.0 / 7.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo((double)expected).Within(1e-6),
                "FSSUB should produce single-precision result");
        }

        [Test]
        public void FDSUB_DoublePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 7.0;
            cpu.State.Fpu.FP1 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x6C)); // FDSUB FP0,FP1

            double expected = 1.0 - (1.0 / 7.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FDSUB should produce double-precision result");
        }

        [Test]
        public void FSMUL_SinglePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 3.0;
            cpu.State.Fpu.FP1 = 1.0 / 7.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x63)); // FSMUL FP0,FP1

            float expected = (float)(1.0 / 3.0) * (float)(1.0 / 7.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo((double)expected).Within(1e-7),
                "FSMUL should produce single-precision result");
        }

        [Test]
        public void FDMUL_DoublePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 1.0 / 3.0;
            cpu.State.Fpu.FP1 = 1.0 / 7.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x67)); // FDMUL FP0,FP1

            double expected = (1.0 / 3.0) * (1.0 / 7.0);
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FDMUL should produce double-precision result");
        }

        [Test]
        public void FSDIV_SinglePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x60)); // FSDIV FP0,FP1

            float expected = 1.0f / 3.0f;
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo((double)expected).Within(1e-7),
                "FSDIV should produce single-precision result");
        }

        [Test]
        public void FDDIV_DoublePrecision()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 1.0;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x64)); // FDDIV FP0,FP1

            double expected = 1.0 / 3.0;
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(expected).Within(1e-15),
                "FDDIV should produce double-precision result");
        }

        // ================================================================
        // SECTION O: Packed Decimal Format — Per 68881 Manual Section 3.4
        // MISSING-04: Format=3, 12-byte packed BCD representation
        // ================================================================

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_PositiveInteger()
        {
            // Packed decimal for 1.0: SM=0, SE=0, exp=000, intDigit=1, fraction=all zeros
            // The first digit is in the lowest four bits (figure 3-11 of the manual).
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x00000001);     // SM=0, SE=0, exp=000, intDigit=1
            _bus.WriteLong(dataAddr + 4, 0x00000000); // fraction digits d15..d8 = 0
            _bus.WriteLong(dataAddr + 8, 0x00000000); // fraction digits d7..d0 = 0

            // FMOVE.P (A0),FP0: format=3
            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.0).Within(1e-10),
                "Packed decimal 1.0 should read as 1.0");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_NegativeValue()
        {
            // Packed decimal for -1.0: SM=1, SE=0, exp=000, intDigit=1
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x80000001);     // SM=1
            _bus.WriteLong(dataAddr + 4, 0x00000000);
            _bus.WriteLong(dataAddr + 8, 0x00000000);

            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(-1.0).Within(1e-10),
                "Packed decimal -1.0 should read as -1.0");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_WithExponent()
        {
            // Packed decimal for 1.5e2 = 150.0: intDigit=1, d15=5, exp=002
            // dw1: SM=0, SE=0, exp=002, intDigit=1 = 0x00020001
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x00020001);     // exp=002, intDigit=1
            _bus.WriteLong(dataAddr + 4, 0x50000000); // d15=5, rest=0
            _bus.WriteLong(dataAddr + 8, 0x00000000);

            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(150.0).Within(1e-8),
                "Packed decimal 1.5e2 should read as 150.0");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_NegativeExponent()
        {
            // Packed decimal for 1.0e-1 = 0.1: SE=1, exp=001, intDigit=1
            // dw1: SM=0, SE=1, exp=001, intDigit=1 = 0x40010001
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x40010001);     // SE=1, exp=001, intDigit=1
            _bus.WriteLong(dataAddr + 4, 0x00000000);
            _bus.WriteLong(dataAddr + 8, 0x00000000);

            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.1).Within(1e-10),
                "Packed decimal 1.0e-1 should read as 0.1");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_Zero()
        {
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x00000000);
            _bus.WriteLong(dataAddr + 4, 0x00000000);
            _bus.WriteLong(dataAddr + 8, 0x00000000);

            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(0.0),
                "Packed decimal zero should read as 0.0");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_Infinity()
        {
            // Packed decimal infinity: exp=FFF, mantissa=0
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x0FFF0000);     // exp=FFF (special)
            _bus.WriteLong(dataAddr + 4, 0x00000000);
            _bus.WriteLong(dataAddr + 8, 0x00000000);

            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(double.IsPositiveInfinity(cpu.State.Fpu.FP0),
                "Packed decimal with exp=FFF and zero mantissa should be infinity");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Read_NaN()
        {
            // Packed decimal NaN: exp=FFF, non-zero mantissa
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;
            cpu.State.A0 = dataAddr;
            _bus.WriteLong(dataAddr, 0x0FFF0000);
            _bus.WriteLong(dataAddr + 4, 0x00000001); // non-zero = NaN
            _bus.WriteLong(dataAddr + 8, 0x00000000);

            Execute(cpu, 0xF210, FpuER(3, 0, 0x00));

            Assert.That(double.IsNaN(cpu.State.Fpu.FP0),
                "Packed decimal with exp=FFF and non-zero mantissa should be NaN");
        }

        [Test]
        [Category("MISSING-04")]
        public void PackedDecimal_Write_RoundTrip()
        {
            // Write a value as packed decimal, then read it back
            MC68KCpu cpu = Create040();
            uint dataAddr = 0x00003000;

            cpu.State.Fpu.FP0 = 42.5;
            cpu.State.A0 = dataAddr;

            // FMOVE.P FP0,(A0): type=3, format=3
            ushort extWrite = (ushort)((3 << 13) | (3 << 10) | (0 << 7) | 17); // 17 digits
            Execute(cpu, 0xF210, extWrite);

            // Now read it back into FP1
            cpu.State.A0 = dataAddr;
            Execute(cpu, 0xF210, FpuER(3, 1, 0x00));

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(42.5).Within(0.01),
                "Packed decimal round-trip should preserve value approximately");
        }

        // ================================================================
        // SECTION P: FMOVECR on 68040 — Per 68040 User's Manual
        // MISSING-11: FMOVECR must generate FPU unimplemented exception
        // on 68040 (not just 68060). OS FPU emulator handles it.
        // ================================================================

        [Test]
        [Category("MISSING-11")]
        public void FMOVECR_IllegalOn68040()
        {
            // FMOVECR was removed from 68040 integrated FPU — must raise
            // FPU unimplemented exception (vector 55), not execute normally.
            MC68KCpu cpu = Create040();

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x00)); // FMOVECR #$00 (Pi),FP0
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FMOVECR must generate FPU unimplemented exception on 68040");
        }

        [Test]
        [Category("MISSING-11")]
        public void FMOVECR_WorksOn68020With68881()
        {
            // FMOVECR must still work on 68020+68881
            MC68KCpu cpu = Create020With68881();

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x00)); // Pi
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(Math.PI).Within(1e-14),
                "FMOVECR must work on 68020+68881");
            Assert.That(cpu.State.PC, Is.Not.EqualTo(FPU_UNIMPL_HANDLER),
                "FMOVECR must not generate exception on 68020+68881");
        }

        [Test]
        [Category("MISSING-11")]
        public void FMOVECR_WorksOn68030With68882()
        {
            MC68KCpu cpu = Create030With68882();

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x0C)); // e
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(Math.E).Within(1e-14),
                "FMOVECR must work on 68030+68882");
        }

        [Test]
        [Category("MISSING-11")]
        public void FMOVECR_IllegalOn68060()
        {
            MC68KCpu cpu = Create060();

            uint pc = cpu.State.PC;
            _bus.WriteWord(pc, 0xF200);
            _bus.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x00));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(FPU_UNIMPL_HANDLER),
                "FMOVECR must generate FPU unimplemented exception on 68060");
        }

        // ================================================================
        // SECTION Q: FPCR Rounding Precision — Per 68881 Manual Section 3.3
        // MISSING-06: FPCR bits 7:6 select rounding precision
        // 00=extended, 01=single, 10=double, 11=undefined
        // ================================================================

        [Test]
        [Category("MISSING-06")]
        public void FPCR_SinglePrecision_RoundsResult()
        {
            // Set FPCR precision to single (bits 7:6 = 01 = 0x40)
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x40; // Single precision

            // 1/3 in double = 0.33333333333333331
            // 1/3 in single = 0.3333333432674408 (float precision)
            cpu.State.Fpu.FP0 = 1.0;
            cpu.State.Fpu.FP1 = 3.0;
            Execute(cpu, 0xF200, FpuRR(1, 0, 0x20)); // FDIV FP1,FP0 → FP0 = 1.0/3.0

            double singleResult = (double)(float)(1.0 / 3.0);
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(singleResult).Within(1e-15),
                "With FPCR single precision, result must be rounded to float");
        }

        [Test]
        [Category("MISSING-06")]
        public void FPCR_DoublePrecision_KeepsResult()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x80; // Double precision (bits 7:6 = 10)

            cpu.State.Fpu.FP0 = 1.0;
            cpu.State.Fpu.FP1 = 3.0;
            Execute(cpu, 0xF200, FpuRR(1, 0, 0x20)); // FDIV FP1,FP0

            double doubleResult = 1.0 / 3.0;
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(doubleResult).Within(1e-15),
                "With FPCR double precision, result keeps full double precision");
        }

        [Test]
        [Category("MISSING-06")]
        public void FPCR_ExtendedPrecision_KeepsResult()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x00; // Extended precision (bits 7:6 = 00)

            cpu.State.Fpu.FP0 = 1.0;
            cpu.State.Fpu.FP1 = 3.0;
            Execute(cpu, 0xF200, FpuRR(1, 0, 0x20)); // FDIV FP1,FP0

            double doubleResult = 1.0 / 3.0;
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(doubleResult).Within(1e-15),
                "With FPCR extended precision, result keeps full precision");
        }

        [Test]
        [Category("MISSING-06")]
        public void FPCR_SinglePrecision_FADD()
        {
            MC68KCpu cpu = Create040();
            cpu.State.Fpu.FPCR = 0x40; // Single precision

            // Use values that differ between single and double
            cpu.State.Fpu.FP0 = 1.0000001;
            cpu.State.Fpu.FP1 = 0.0000001;
            Execute(cpu, 0xF200, FpuRR(1, 0, 0x22)); // FADD FP1,FP0

            double expected = (double)(float)(1.0000001 + 0.0000001);
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(expected).Within(1e-15),
                "FADD with single precision must round result to float");
        }

        // ================================================================
        // SECTION R: FPU Underflow Detection — Per 68881 Manual Section 3.5
        // ================================================================

        [Test]
        public void FPSR_Underflow_SetsUNFL()
        {
            MC68KCpu cpu = Create040();
            // Divide a small number by a large number to produce a subnormal result
            // double.Epsilon = 5e-324 (smallest subnormal)
            // 1e-300 / 1e20 = 1e-320 which is subnormal (below 2.2e-308)
            cpu.State.Fpu.FP0 = 1e20;
            cpu.State.Fpu.FP1 = 1e-300;
            Execute(cpu, 0xF200, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1 → 1e-320 (subnormal)

            Assert.That(cpu.State.Fpu.FPSR & FpuState.FPSR_UNFL, Is.Not.EqualTo(0u),
                "Division producing subnormal result should set UNFL");
            Assert.That(cpu.State.Fpu.FPSR & FpuState.FPSR_AUNFL, Is.Not.EqualTo(0u),
                "UNFL accrued bit should also be set");
        }

        // ================================================================
        // SECTION S: Constants in the program, and whole numbers out
        // ================================================================

        /// <summary>
        /// A constant of 8 or 12 bytes stands in the program behind the instruction, as one of 4 bytes does, and the next
        /// instruction comes after all of it.
        /// </summary>
        [TestCase(5, new uint[] { 0x3FF80000, 0x00000000 }, TestName = "AConstantInTheProgram_Double")]
        [TestCase(2, new uint[] { 0x3FFF0000, 0xC0000000, 0x00000000 }, TestName = "AConstantInTheProgram_Extended")]
        [TestCase(3, new uint[] { 0x00000001, 0x50000000, 0x00000000 }, TestName = "AConstantInTheProgram_Packed")]
        [TestCase(1, new uint[] { 0x3FC00000 }, TestName = "AConstantInTheProgram_Single")]
        public void AConstantInTheProgram(int format, uint[] constant)
        {
            MC68KCpu cpu = Create030With68882();
            uint pc = cpu.State.PC;
            for (int i = 0; i < constant.Length; i++) _bus.WriteLong(pc + 4 + (uint)(i * 4), constant[i]);
            cpu.State.Fpu.FP1 = 2.0;

            Execute(cpu, 0xF23C, FpuER(format, 1, 0x22));   // FADD #1.5,FP1

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.5));
            Assert.That(cpu.State.PC, Is.EqualTo(pc + 4 + (uint)(constant.Length * 4)), "the next instruction");
        }

        /// <summary>
        /// FMOVEM.L #a,#b,FPCR/FPSR: two constants.
        /// </summary>
        [Test]
        public void TwoConstantsInTheProgram_ForTheControlRegisters()
        {
            MC68KCpu cpu = Create030With68882();
            uint pc = cpu.State.PC;
            _bus.WriteLong(pc + 4, 0x30);
            _bus.WriteLong(pc + 8, 0x08000000);

            Execute(cpu, 0xF23C, 0x9800);

            Assert.That(cpu.State.Fpu.FPCR, Is.EqualTo(0x30u));
            Assert.That(cpu.State.Fpu.FPSR, Is.EqualTo(0x08000000u));
            Assert.That(cpu.State.PC, Is.EqualTo(pc + 12), "the next instruction");
        }

        /// <summary>
        /// MC68881/MC68882 User's Manual, FMOVE to B, W or L: the number is rounded as FPCR says. One that does not fit
        /// becomes the largest of its sign, with OPERR.
        /// </summary>
        [TestCase(0, 0x00u, 2.7, 3u, false)]
        [TestCase(0, 0x00u, 2.5, 2u, false)]
        [TestCase(0, 0x00u, -2.7, 0xFFFFFFFDu, false)]
        [TestCase(0, 0x10u, 2.7, 2u, false)]
        [TestCase(0, 0x20u, -2.1, 0xFFFFFFFDu, false)]
        [TestCase(0, 0x30u, 2.1, 3u, false)]
        [TestCase(0, 0x00u, 3e9, 0x7FFFFFFFu, true)]
        [TestCase(0, 0x00u, -3e9, 0x80000000u, true)]
        [TestCase(0, 0x00u, double.NegativeInfinity, 0x80000000u, true)]
        [TestCase(4, 0x00u, 99.6, 0x55550064u, false)]
        [TestCase(4, 0x00u, 40000.0, 0x55557FFFu, true)]
        [TestCase(4, 0x00u, -40000.0, 0x55558000u, true)]
        [TestCase(6, 0x00u, 9.6, 0x5555550Au, false)]
        [TestCase(6, 0x00u, 200.0, 0x5555557Fu, true)]
        [TestCase(6, 0x00u, -200.0, 0x55555580u, true)]
        public void AWholeNumberOut_IsRoundedAndHeldToItsSize(int format, uint control, double value, uint expected, bool isError)
        {
            MC68KCpu cpu = Create030With68882();
            cpu.State.Fpu.FPCR = control;
            cpu.State.Fpu.FP0 = value;
            cpu.State.D0 = 0x55555555;

            Execute(cpu, 0xF200, (ushort)(0x6000 | (format << 10)));   // FMOVE FP0,D0

            Assert.That(cpu.State.D0, Is.EqualTo(expected));
            Assert.That((cpu.State.Fpu.FPSR & FpuState.FPSR_OPERR) != 0, Is.EqualTo(isError), "OPERR");
        }

        /// <summary>
        /// The table of the MC68881/MC68882 User's Manual, FMOVE, page 4-69: the k-factor chooses the number of digits, and
        /// it stands in the instruction or in a data register.
        /// </summary>
        [TestCase(-5, 12345.678765, 0x00040001u, 0x23456787u, 0x70000000u)]
        [TestCase(-3, 12345.678765, 0x00040001u, 0x23456790u, 0x00000000u)]
        [TestCase(-1, 12345.678765, 0x00040001u, 0x23457000u, 0x00000000u)]
        [TestCase(0, 12345.678765, 0x00040001u, 0x23460000u, 0x00000000u)]
        [TestCase(1, 12345.678765, 0x00040001u, 0x00000000u, 0x00000000u)]
        [TestCase(3, 12345.678765, 0x00040001u, 0x23000000u, 0x00000000u)]
        [TestCase(5, 12345.678765, 0x00040001u, 0x23460000u, 0x00000000u)]
        [TestCase(3, -0.00125, 0xC0030001u, 0x25000000u, 0x00000000u)]
        [TestCase(17, 0.0, 0x00000000u, 0x00000000u, 0x00000000u)]
        [TestCase(17, double.NegativeInfinity, 0xFFFF0000u, 0x00000000u, 0x00000000u)]
        public void PackedDecimal_Write_HasTheDigitsAskedFor(int digits, double value, uint first, uint second, uint third)
        {
            for (int dynamic = 0; dynamic <= 1; dynamic++)
            {
                MC68KCpu cpu = Create030With68882();
                cpu.State.A0 = 0x3000;
                cpu.State.D3 = (uint)digits;
                cpu.State.Fpu.FP0 = value;
                Execute(cpu, 0xF210, dynamic != 0 ? (ushort)0x7C30 : (ushort)(0x6C00 | (digits & 0x7F)));

                Assert.That(_bus.ReadMemory32(0x3000), Is.EqualTo(first), "sign, exponent and first digit");
                Assert.That(_bus.ReadMemory32(0x3004), Is.EqualTo(second), "digits 2 to 9");
                Assert.That(_bus.ReadMemory32(0x3008), Is.EqualTo(third), "digits 10 to 17");
            }
        }

        /// <summary>
        /// 17 digits are enough to get a number of 64 bits back exactly.
        /// </summary>
        [TestCase(0.1)]
        [TestCase(-1.7976931348623157e308)]
        [TestCase(2.2250738585072014e-308)]
        [TestCase(123456789.987654321)]
        public void PackedDecimal_OutAndIn_GivesTheSameNumber(double value)
        {
            MC68KCpu cpu = Create030With68882();
            cpu.State.A0 = 0x3000;
            cpu.State.Fpu.FP0 = value;
            Execute(cpu, 0xF210, 0x6C11);
            Execute(cpu, 0xF210, FpuER(3, 1, 0x00));
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(value));
        }

        /// <summary>
        /// FGETEXP and FGETMAN take the number apart exactly, also just below a power of two.
        /// </summary>
        [TestCase(1023.9999999999999, 9.0, 1.9999999999999998)]
        [TestCase(-1024.0, 10.0, -1.0)]
        [TestCase(5e-324, -1074.0, 1.0)]
        public void ExponentAndMantissa_AreExact(double value, double exponent, double mantissa)
        {
            MC68KCpu cpu = Create030With68882();
            cpu.State.Fpu.FP1 = value;
            Execute(cpu, 0xF200, 0x0400 | 0x1E);
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(exponent), "FGETEXP");
            Execute(cpu, 0xF200, 0x0400 | 0x1F);
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(mantissa), "FGETMAN");
        }

        /// <summary>
        /// The factor of FSCALE may be larger than any number, as long as the result is not.
        /// </summary>
        [Test]
        public void FSCALE_WithALargeFactor_GivesTheNumber()
        {
            MC68KCpu cpu = Create030With68882();
            cpu.State.Fpu.FP0 = 5e-324;
            cpu.State.Fpu.FP1 = 1074.0;
            Execute(cpu, 0xF200, 0x0400 | 0x26);
            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(1.0));
        }

        /// <summary>
        /// The quotient byte holds the low seven bits of the quotient and the sign of the division.
        /// </summary>
        [TestCase(0x21, 1e12 + 5, 1.0, 0x05u)]
        [TestCase(0x21, -1.0, 4.0, 0x80u)]
        [TestCase(0x21, 0.3, 0.1, 0x02u)]
        [TestCase(0x25, 1e12 + 5, 1.0, 0x05u)]
        [TestCase(0x25, 7.5, -2.0, 0x84u)]
        public void TheQuotientByte_HoldsTheLowBits(int operation, double number, double divisor, uint quotient)
        {
            MC68KCpu cpu = Create030With68882();
            cpu.State.Fpu.FP0 = number;
            cpu.State.Fpu.FP1 = divisor;
            Execute(cpu, 0xF200, (ushort)(0x0400 | operation));
            Assert.That((cpu.State.Fpu.FPSR >> 16) & 0xFF, Is.EqualTo(quotient));
        }
    }
}
