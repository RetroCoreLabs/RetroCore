// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Tests for 68020-specific instructions.
    /// Each instruction is tested via the full dispatch pipeline on a 68020 CPU instance.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class Instruction68020Tests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();
            // Set up reset vectors
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC
            _bus.WriteLong(0x000010, 0x00002000); // Illegal instruction vector

            _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
            _cpu.Reset();
        }

        // Helper: write opcode at current PC and execute one instruction
        private int Execute(ushort opcode)
        {
            _bus.WriteWord(_cpu.State.PC, opcode);
            return _cpu.ExecuteOneSafe();
        }

        // Helper: write opcode + extension word and execute
        private int Execute(ushort opcode, ushort ext1)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            return _cpu.ExecuteOneSafe();
        }

        // Helper: write opcode + two extension words and execute
        private int Execute(ushort opcode, ushort ext1, ushort ext2)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            _bus.WriteWord(pc + 4, ext2);
            return _cpu.ExecuteOneSafe();
        }

        // ================================================================
        // EXTB.L — Sign-extend byte to long (68020+)
        // Encoding: 0100 1001 1100 0yyy  (0x49C0, mask 0xFFF8)
        // ================================================================

        [Test]
        public void EXTB_PositiveByte_ExtendsToLong()
        {
            // D0 = 0xFFFF007F → EXTB.L D0 → D0 = 0x0000007F
            _cpu.State.D0 = 0xFFFF007F;
            Execute(0x49C0); // EXTB.L D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0x0000007Fu),
                "EXTB.L should sign-extend byte 0x7F to long 0x0000007F");
        }

        [Test]
        public void EXTB_NegativeByte_ExtendsToLong()
        {
            // D0 = 0x00000080 → EXTB.L D0 → D0 = 0xFFFFFF80
            _cpu.State.D0 = 0x00000080;
            Execute(0x49C0); // EXTB.L D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFF80u),
                "EXTB.L should sign-extend byte 0x80 to long 0xFFFFFF80");
        }

        [Test]
        public void EXTB_ZeroByte_ExtendsToZero()
        {
            _cpu.State.D0 = 0xABCD0000;
            Execute(0x49C0); // EXTB.L D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0x00000000u),
                "EXTB.L should sign-extend byte 0x00 to long 0x00000000");
        }

        [Test]
        public void EXTB_FF_ExtendsToMinusOne()
        {
            _cpu.State.D0 = 0x000000FF;
            Execute(0x49C0); // EXTB.L D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0xFFFFFFFFu),
                "EXTB.L should sign-extend byte 0xFF to long 0xFFFFFFFF");
        }

        [Test]
        public void EXTB_SetsNFlag_WhenNegative()
        {
            _cpu.State.D0 = 0x00000080;
            Execute(0x49C0); // EXTB.L D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x08, Is.EqualTo(0x08), "N flag should be set for negative result");
        }

        [Test]
        public void EXTB_ClearsNFlag_WhenPositive()
        {
            _cpu.State.D0 = 0x0000007F;
            Execute(0x49C0); // EXTB.L D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x08, Is.EqualTo(0x00), "N flag should be clear for positive result");
        }

        [Test]
        public void EXTB_SetsZFlag_WhenZero()
        {
            _cpu.State.D0 = 0xABCD0000;
            Execute(0x49C0); // EXTB.L D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag should be set for zero result");
        }

        [Test]
        public void EXTB_ClearsZFlag_WhenNonZero()
        {
            _cpu.State.D0 = 0x00000001;
            Execute(0x49C0); // EXTB.L D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x00), "Z flag should be clear for non-zero result");
        }

        [Test]
        public void EXTB_ClearsVAndC()
        {
            // Pre-set V and C
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;
            _cpu.State.D0 = 0x00000080;
            Execute(0x49C0); // EXTB.L D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.EqualTo(0x00), "V flag should be cleared by EXTB.L");
            Assert.That(sr & 0x01, Is.EqualTo(0x00), "C flag should be cleared by EXTB.L");
        }

        [Test]
        public void EXTB_XFlagUnchanged()
        {
            _cpu.State.XFlag = 0x100; // X set
            _cpu.State.D0 = 0x00000001;
            Execute(0x49C0); // EXTB.L D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x10, Is.EqualTo(0x10), "X flag should be unchanged by EXTB.L");
        }

        [Test]
        public void EXTB_AllRegisters()
        {
            // Test EXTB.L on D0-D7 (opcodes 0x49C0 - 0x49C7)
            for (int reg = 0; reg < 8; reg++)
            {
                // Reset CPU state for each register
                _cpu.Reset();
                RegisterAccess.WriteD(ref _cpu.State, reg, 0xABCD00FE, OperationSize.Long);
                Execute((ushort)(0x49C0 + reg)); // EXTB.L Dn

                uint result = RegisterAccess.ReadD(ref _cpu.State, reg);
                Assert.That(result, Is.EqualTo(0xFFFFFFFEu),
                    $"EXTB.L D{reg} should sign-extend 0xFE to 0xFFFFFFFE");
            }
        }

        [Test]
        public void EXTB_AdvancesPC()
        {
            uint pcBefore = _cpu.State.PC;
            _cpu.State.D0 = 0x00000042;
            Execute(0x49C0); // EXTB.L D0

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 2), "EXTB.L should advance PC by 2");
        }

        [Test]
        public void EXTB_IsIllegalOn68000()
        {
            // Create a 68000 CPU — EXTB.L should trigger illegal instruction
            MockSystemBus bus68k = new MockSystemBus();
            bus68k.WriteLong(0x000000, 0x00010000); // Initial SSP
            bus68k.WriteLong(0x000004, 0x00001000); // Initial PC
            bus68k.WriteLong(0x000010, 0x00002000); // Illegal instruction vector

            MC68KCpu cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
            cpu68k.Reset();

            uint pcBefore = cpu68k.State.PC;
            bus68k.WriteWord(pcBefore, 0x49C0); // EXTB.L D0
            cpu68k.ExecuteOneSafe();

            // Should have vectored to illegal instruction handler at 0x2000
            Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u),
                "EXTB.L on 68000 should trigger illegal instruction exception");
        }

        // ================================================================
        // MULU.L — Unsigned Long Multiply (68020+)
        // Primary opcode: 0x4C00 | EA  (mask 0xFFC0, match 0x4C00)
        // Extension word:
        //   Bits 15:12 = Dd (destination register, gets low 32 bits)
        //   Bit 11 = 0 (unsigned)
        //   Bit 10 = 0 for 32-bit result, 1 for 64-bit result
        //   Bits 2:0 = Dr (high register for 64-bit mode)
        //
        // For Dn source: EA mode=000, reg=n → opcode = 0x4C00 | n
        // Extension word for MULU.L <ea>,Dd: (Dd << 12) | 0x0000
        // Extension word for MULU.L <ea>,Dr:Dd: (Dd << 12) | 0x0400 | Dr
        // ================================================================

        /// <summary>
        /// Build extension word for MULL instruction.
        /// </summary>
        private static ushort MullExt(int dd, bool signed64, bool is64bit, int dr = 0)
        {
            int ext = (dd & 7) << 12;
            if (signed64) ext |= 0x0800;
            if (is64bit) ext |= 0x0400;
            ext |= (dr & 7);
            return (ushort)ext;
        }

        [Test]
        public void MULU_Long_32x32to32_BasicMultiply()
        {
            // D1 = source, D0 = destination
            // MULU.L D1,D0 → D0 = D0 * D1 (unsigned, 32-bit result)
            _cpu.State.D0 = 100;
            _cpu.State.D1 = 200;
            // opcode = 0x4C01 (EA = D1), ext = (0 << 12) | 0x0000 = 0x0000
            Execute(0x4C01, MullExt(0, false, false)); // MULU.L D1,D0

            Assert.That(_cpu.State.D0, Is.EqualTo(20000u), "100 * 200 = 20000");
        }

        [Test]
        public void MULU_Long_32x32to32_LargeValues()
        {
            _cpu.State.D0 = 0x10000; // 65536
            _cpu.State.D1 = 0x10000; // 65536
            Execute(0x4C01, MullExt(0, false, false)); // MULU.L D1,D0

            // 65536 * 65536 = 0x100000000 → truncated to 0x00000000, V should be set
            Assert.That(_cpu.State.D0, Is.EqualTo(0x00000000u), "65536 * 65536 overflows 32 bits");
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.Not.EqualTo(0), "V flag should be set on 32-bit overflow");
        }

        [Test]
        public void MULU_Long_32x32to64_BasicMultiply()
        {
            // MULU.L D1,D2:D0 → D2:D0 = D0 * D1 (unsigned, 64-bit result)
            _cpu.State.D0 = 0x10000;
            _cpu.State.D1 = 0x10000;
            // ext: Dd=0, unsigned, 64-bit, Dr=2
            Execute(0x4C01, MullExt(0, false, true, 2)); // MULU.L D1,D2:D0

            // 65536 * 65536 = 0x100000000 → D2=1, D0=0
            Assert.That(_cpu.State.D0, Is.EqualTo(0x00000000u), "Low 32 bits of 0x100000000");
            Assert.That(_cpu.State.D2, Is.EqualTo(0x00000001u), "High 32 bits of 0x100000000");
        }

        [Test]
        public void MULU_Long_32x32to64_ZeroResult()
        {
            _cpu.State.D0 = 0;
            _cpu.State.D1 = 0xFFFFFFFF;
            Execute(0x4C01, MullExt(0, false, true, 2)); // MULU.L D1,D2:D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0u));
            Assert.That(_cpu.State.D2, Is.EqualTo(0u));
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag should be set for zero result");
        }

        [Test]
        public void MULU_Long_ClearsC()
        {
            _cpu.State.CFlag = 0x100; // Pre-set C
            _cpu.State.D0 = 5;
            _cpu.State.D1 = 3;
            Execute(0x4C01, MullExt(0, false, false));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0), "C flag should always be cleared by MULU.L");
        }

        [Test]
        public void MULU_Long_XUnchanged()
        {
            _cpu.State.XFlag = 0x100;
            _cpu.State.D0 = 5;
            _cpu.State.D1 = 3;
            Execute(0x4C01, MullExt(0, false, false));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x10, Is.EqualTo(0x10), "X flag should be unchanged by MULU.L");
        }

        // ================================================================
        // MULS.L — Signed Long Multiply (68020+)
        // Same encoding as MULU.L but bit 11 of extension word = 1
        // ================================================================

        [Test]
        public void MULS_Long_32x32to32_BasicMultiply()
        {
            // -5 * 3 = -15
            _cpu.State.D0 = unchecked((uint)-5); // 0xFFFFFFFB
            _cpu.State.D1 = 3;
            Execute(0x4C01, MullExt(0, true, false)); // MULS.L D1,D0

            Assert.That(_cpu.State.D0, Is.EqualTo(unchecked((uint)-15)),
                "MULS.L: -5 * 3 = -15 (0xFFFFFFF1)");
        }

        [Test]
        public void MULS_Long_32x32to32_NFlag()
        {
            _cpu.State.D0 = unchecked((uint)-1);
            _cpu.State.D1 = 1;
            Execute(0x4C01, MullExt(0, true, false));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x08, Is.EqualTo(0x08), "N flag should be set for negative result");
        }

        [Test]
        public void MULS_Long_32x32to64_NegativeResult()
        {
            // -1 * 0x7FFFFFFF = -0x7FFFFFFF → 64-bit: 0xFFFFFFFF_80000001
            _cpu.State.D0 = unchecked((uint)-1);  // 0xFFFFFFFF
            _cpu.State.D1 = 0x7FFFFFFF;
            Execute(0x4C01, MullExt(0, true, true, 2)); // MULS.L D1,D2:D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0x80000001u), "Low 32 bits");
            Assert.That(_cpu.State.D2, Is.EqualTo(0xFFFFFFFFu), "High 32 bits (sign-extended)");
        }

        [Test]
        public void MULS_Long_32x32to32_Overflow()
        {
            // 0x10000 * 0x10000 = 0x100000000 → doesn't fit in signed 32
            _cpu.State.D0 = 0x10000;
            _cpu.State.D1 = 0x10000;
            Execute(0x4C01, MullExt(0, true, false)); // MULS.L D1,D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.Not.EqualTo(0), "V flag should be set when result doesn't fit in 32 bits");
        }

        [Test]
        public void MULS_Long_32x32to64_VAlwaysClear()
        {
            _cpu.State.D0 = 0x7FFFFFFF;
            _cpu.State.D1 = 0x7FFFFFFF;
            Execute(0x4C01, MullExt(0, true, true, 2)); // MULS.L D1,D2:D0

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.EqualTo(0), "V flag should always be clear for 64-bit result");
        }

        [Test]
        public void MULL_IsIllegalOn68000()
        {
            MockSystemBus bus68k = new MockSystemBus();
            bus68k.WriteLong(0x000000, 0x00010000);
            bus68k.WriteLong(0x000004, 0x00001000);
            bus68k.WriteLong(0x000010, 0x00002000); // Illegal instruction vector

            MC68KCpu cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
            cpu68k.Reset();

            uint pc = cpu68k.State.PC;
            bus68k.WriteWord(pc, 0x4C01);   // MULL opcode
            bus68k.WriteWord(pc + 2, 0x0000); // Extension word
            cpu68k.ExecuteOneSafe();

            Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u),
                "MULL on 68000 should trigger illegal instruction exception");
        }

        [Test]
        public void MULL_AdvancesPC()
        {
            uint pcBefore = _cpu.State.PC;
            _cpu.State.D0 = 2;
            _cpu.State.D1 = 3;
            Execute(0x4C01, MullExt(0, false, false));

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4),
                "MULL should advance PC by 4 (opcode + extension word)");
        }

        // ================================================================
        // DIVU.L / DIVS.L — Long Division (68020+)
        // Primary opcode: 0100 1100 01mm mMMM  (mask 0xFFC0, match 0x4C40)
        //   mm mMMM = 6-bit EA encoding for divisor source
        //
        // Extension word (same format as MULL):
        //   Bits 15:12 = Dq (quotient register, also low 32 bits of 64-bit dividend)
        //   Bit 11     = sign: 0=unsigned, 1=signed
        //   Bit 10     = size: 0=32÷32, 1=64÷32
        //   Bits 2:0   = Dr (remainder register, also high 32 bits of 64-bit dividend)
        //
        // For Dn source: EA mode=000, reg=n → opcode = 0x4C40 | n
        // ================================================================

        /// <summary>
        /// Build extension word for DIVL instruction.
        /// Same format as MULL extension word.
        /// </summary>
        private static ushort DivlExt(int dq, bool isSigned, bool is64bit, int dr = 0)
        {
            int ext = (dq & 7) << 12;
            if (isSigned) ext |= 0x0800;
            if (is64bit) ext |= 0x0400;
            ext |= (dr & 7);
            return (ushort)ext;
        }

        [Test]
        public void DIVU_Long_32div32_BasicDivide()
        {
            // DIVU.L D1,D0 → D0 = D0 / D1 (unsigned, 32÷32)
            _cpu.State.D0 = 100;
            _cpu.State.D1 = 7;
            Execute(0x4C41, DivlExt(0, false, false, 0)); // DIVU.L D1,D0

            Assert.That(_cpu.State.D0, Is.EqualTo(14u), "100 / 7 = 14");
        }

        [Test]
        public void DIVU_Long_32div32_WithRemainder()
        {
            // DIVU.L D1,D2:D0 → D0 = quotient, D2 = remainder (32÷32, Dr!=Dq)
            _cpu.State.D0 = 100;
            _cpu.State.D1 = 7;
            Execute(0x4C41, DivlExt(0, false, false, 2)); // DIVU.L D1,D2:D0

            Assert.That(_cpu.State.D0, Is.EqualTo(14u), "100 / 7 = 14 (quotient)");
            Assert.That(_cpu.State.D2, Is.EqualTo(2u), "100 % 7 = 2 (remainder)");
        }

        [Test]
        public void DIVU_Long_64div32()
        {
            // DIVU.L D1,D2:D0 → D2:D0 = 64-bit dividend / D1
            // Dividend: D2(high):D0(low) = 0x00000001_00000000 = 4294967296
            _cpu.State.D0 = 0x00000000; // Low 32 bits
            _cpu.State.D2 = 0x00000001; // High 32 bits
            _cpu.State.D1 = 10;
            Execute(0x4C41, DivlExt(0, false, true, 2)); // DIVU.L D1,D2:D0 (64÷32)

            Assert.That(_cpu.State.D0, Is.EqualTo(429496729u), "4294967296 / 10 = 429496729 (quotient)");
            Assert.That(_cpu.State.D2, Is.EqualTo(6u), "4294967296 % 10 = 6 (remainder)");
        }

        [Test]
        public void DIVU_Long_64div32_Overflow()
        {
            // If 64-bit quotient doesn't fit in 32 bits → V set, registers unchanged
            _cpu.State.D0 = 0xFFFFFFFF;
            _cpu.State.D2 = 0xFFFFFFFF;
            _cpu.State.D1 = 1; // Very large dividend / 1 = overflow
            uint d0Before = _cpu.State.D0;
            uint d2Before = _cpu.State.D2;
            Execute(0x4C41, DivlExt(0, false, true, 2));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.Not.EqualTo(0), "V flag should be set on overflow");
            Assert.That(_cpu.State.D0, Is.EqualTo(d0Before), "D0 should be unchanged on overflow");
            Assert.That(_cpu.State.D2, Is.EqualTo(d2Before), "D2 should be unchanged on overflow");
        }

        [Test]
        public void DIVS_Long_32div32_SignedDivide()
        {
            // DIVS.L D1,D0 → D0 = D0 / D1 (signed, 32÷32)
            _cpu.State.D0 = unchecked((uint)-100); // 0xFFFFFF9C
            _cpu.State.D1 = 7;
            Execute(0x4C41, DivlExt(0, true, false, 0)); // DIVS.L D1,D0

            Assert.That(_cpu.State.D0, Is.EqualTo(unchecked((uint)-14)),
                "-100 / 7 = -14 (signed quotient)");
        }

        [Test]
        public void DIVS_Long_32div32_WithRemainder()
        {
            _cpu.State.D0 = unchecked((uint)-100);
            _cpu.State.D1 = 7;
            Execute(0x4C41, DivlExt(0, true, false, 2)); // DIVS.L D1,D2:D0

            Assert.That(_cpu.State.D0, Is.EqualTo(unchecked((uint)-14)),
                "-100 / 7 = -14 (signed quotient)");
            Assert.That(_cpu.State.D2, Is.EqualTo(unchecked((uint)-2)),
                "-100 % 7 = -2 (signed remainder)");
        }

        [Test]
        public void DIVL_DivideByZero_ThrowsTrap()
        {
            // Division by zero should trigger exception (vector 5, offset 0x14)
            _bus.WriteLong(0x000014, 0x00003000); // Divide-by-zero vector
            _cpu.State.D0 = 100;
            _cpu.State.D1 = 0;
            Execute(0x4C41, DivlExt(0, false, false, 0));

            Assert.That(_cpu.State.PC, Is.EqualTo(0x3000u),
                "Division by zero should vector to divide-by-zero handler");
        }

        [Test]
        public void DIVL_ClearsC()
        {
            _cpu.State.CFlag = 0x100;
            _cpu.State.D0 = 15;
            _cpu.State.D1 = 3;
            Execute(0x4C41, DivlExt(0, false, false, 0));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x01, Is.EqualTo(0), "C flag should always be cleared");
        }

        [Test]
        public void DIVL_NFlag()
        {
            _cpu.State.D0 = unchecked((uint)-10);
            _cpu.State.D1 = 1;
            Execute(0x4C41, DivlExt(0, true, false, 0)); // DIVS.L

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x08, Is.EqualTo(0x08), "N flag should be set for negative quotient");
        }

        [Test]
        public void DIVL_ZFlag()
        {
            _cpu.State.D0 = 0;
            _cpu.State.D1 = 42;
            Execute(0x4C41, DivlExt(0, false, false, 0));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x04, Is.EqualTo(0x04), "Z flag should be set for zero quotient");
        }

        [Test]
        public void DIVL_XUnchanged()
        {
            _cpu.State.XFlag = 0x100;
            _cpu.State.D0 = 10;
            _cpu.State.D1 = 3;
            Execute(0x4C41, DivlExt(0, false, false, 0));

            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x10, Is.EqualTo(0x10), "X flag should be unchanged");
        }

        [Test]
        public void DIVSL_IntMinDivNeg1_IsOverflow()
        {
            // Per Motorola DIVSL spec: INT_MIN / -1 = +0x80000000 which exceeds
            // 32-bit signed max (0x7FFFFFFF). Must be overflow: V=1, operands unchanged.
            _cpu.State.D0 = 0x80000000; // INT_MIN
            _cpu.State.D1 = 0xFFFFFFFF; // -1
            Execute(0x4C41, DivlExt(0, true, false, 0)); // DIVS.L D1,D0

            Assert.That(_cpu.State.D0, Is.EqualTo(0x80000000u),
                "DIVSL INT_MIN/-1: operands unchanged per Motorola spec");
            ushort sr = SRHelpers.GetSR(ref _cpu.State);
            Assert.That(sr & 0x02, Is.Not.EqualTo(0), "V flag must be set on overflow");
        }

        [Test]
        public void DIVL_AdvancesPC()
        {
            uint pcBefore = _cpu.State.PC;
            _cpu.State.D0 = 10;
            _cpu.State.D1 = 3;
            Execute(0x4C41, DivlExt(0, false, false, 0));

            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4),
                "DIVL should advance PC by 4 (opcode + extension word)");
        }

        [Test]
        public void DIVL_IsIllegalOn68000()
        {
            MockSystemBus bus68k = new MockSystemBus();
            bus68k.WriteLong(0x000000, 0x00010000);
            bus68k.WriteLong(0x000004, 0x00001000);
            bus68k.WriteLong(0x000010, 0x00002000);

            MC68KCpu cpu68k = new MC68KCpu(bus68k, CpuLevel.M68000);
            cpu68k.Reset();

            uint pc = cpu68k.State.PC;
            bus68k.WriteWord(pc, 0x4C41);
            bus68k.WriteWord(pc + 2, 0x0000);
            cpu68k.ExecuteOneSafe();

            Assert.That(cpu68k.State.PC, Is.EqualTo(0x2000u),
                "DIVL on 68000 should trigger illegal instruction exception");
        }

        // ================================================================
        // T0 Trace-on-Flow-Change
        // ================================================================

        [Test]
        public void T0_Trace_BRA_Plus2_TriggersTrace()
        {
            // BRA +2 branches to the very next instruction — PC looks sequential
            // but it IS a flow change, so T0 trace must fire.
            _bus.WriteLong(0x000024, 0x00005000); // Trace vector (vector 9, offset 0x24)

            _cpu.State.TraceFlagT0 = 1;
            _cpu.State.TraceFlag = 0; // Only T0, not T1
            uint pc = _cpu.State.PC;

            // BRA.B +0 (displacement 0 means branch to PC+2, which is the next instruction)
            // BRA.B encoding: 0x6000 | displacement. disp=0 → 16-bit displacement follows.
            // Use BRA.B with disp=0x00 → means word displacement follows
            // Actually BRA.B disp 0x00 means 16-bit ext word. Use disp 0x02 for +2 from PC.
            // Wait: BRA displacement is relative to PC+2 (after the opcode word).
            // BRA.B with disp8=0 → reads 16-bit ext → BRA.W. disp8=2 → PC = PC + 2 = next instruction.
            // So 0x6002 = BRA.B +2, which goes to the instruction immediately after BRA.
            _bus.WriteWord(pc, 0x6002); // BRA.B +2 (branch to next instruction)
            _bus.WriteWord(pc + 2, 0x4E71); // NOP (the target)

            _cpu.ExecuteOneSafe(); // Execute the BRA

            // T0 should have triggered a trace exception
            Assert.That(_cpu.State.PC, Is.EqualTo(0x5000u),
                "BRA +2 with T0 enabled must trigger trace exception (flow change)");
        }

        [Test]
        public void T0_Trace_NOP_DoesNotTrigger()
        {
            // NOP is NOT a flow change, so T0 should not fire
            _bus.WriteLong(0x000024, 0x00005000); // Trace vector

            _cpu.State.TraceFlagT0 = 1;
            _cpu.State.TraceFlag = 0;
            uint pc = _cpu.State.PC;

            _bus.WriteWord(pc, 0x4E71); // NOP
            _cpu.ExecuteOneSafe();

            // T0 should NOT trigger for NOP
            Assert.That(_cpu.State.PC, Is.EqualTo(pc + 2),
                "NOP with T0 should not trigger trace (no flow change)");
        }

        [Test]
        public void T0_Trace_JMP_TriggersTrace()
        {
            _bus.WriteLong(0x000024, 0x00005000); // Trace vector

            _cpu.State.TraceFlagT0 = 1;
            _cpu.State.TraceFlag = 0;
            _cpu.State.A0 = 0x3000;
            uint pc = _cpu.State.PC;

            // JMP (A0): 0x4ED0
            _bus.WriteWord(pc, 0x4ED0);
            _cpu.ExecuteOneSafe();

            Assert.That(_cpu.State.PC, Is.EqualTo(0x5000u),
                "JMP with T0 enabled must trigger trace exception");
        }

        // ========================================
        // BCD V-flag: on 68020+ the emulator always gives V=0
        // (on 68000/68010 it computes V from the change of bit 7)
        // The M68000 Programmer's Reference Manual calls V undefined
        // here (pages 4-2, 4-141, 4-170); no document found for V=0.
        // See KNOWN-ISSUES.md for full BCD discussion.
        // ========================================

        [Test]
        public void ABCD_VFlag_AlwaysZero_68020()
        {
            // ABCD D1,D0: src=0x38, dst=0x43 → BCD result 0x81
            // On 68000 this produces V=1 (uncorrected sum 0x7B, result 0x81, bit 7 transition 0→1).
            // On 68020+ V must always be 0 for BCD operations.
            _cpu.State.D0 = 0x43; // destination
            _cpu.State.D1 = 0x38; // source
            _cpu.State.XFlag = 0; // X=0
            _cpu.State.NotZFlag = 0; // clear Z for multi-precision tracking

            // ABCD D1,D0: 1100 000 10000 0 001 = 0xC101
            Execute(0xC101);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x81u), "ABCD 0x38+0x43=0x81");
            Assert.That(_cpu.State.VFlag & 0x80, Is.EqualTo(0), "68020 ABCD: V always 0");
        }

        [Test]
        public void SBCD_VFlag_AlwaysZero_68020()
        {
            // SBCD D1,D0: dst=0x00, src=0x01 → BCD result 0x99 (borrow)
            // On 68000 this produces V=1 (dd=0xFF, rr=0x99, MSB transition 1→0).
            // On 68020+ V must always be 0.
            _cpu.State.D0 = 0x00; // destination
            _cpu.State.D1 = 0x01; // source
            _cpu.State.XFlag = 0; // X=0
            _cpu.State.NotZFlag = 0;

            // SBCD D1,D0: 1000 000 10000 0 001 = 0x8101
            Execute(0x8101);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x99u), "SBCD 0x00-0x01=0x99 (borrow)");
            Assert.That(_cpu.State.VFlag & 0x80, Is.EqualTo(0), "68020 SBCD: V always 0");
        }

        [Test]
        public void NBCD_VFlag_AlwaysZero_68020()
        {
            // NBCD D0: dst=0x01 → 0-0x01 = BCD 0x99 (borrow)
            // On 68000 this produces V=1 (dd=0xFF, rr=0x99, MSB transition 1→0).
            // On 68020+ V must always be 0.
            _cpu.State.D0 = 0x01;
            _cpu.State.XFlag = 0; // X=0
            _cpu.State.NotZFlag = 0;

            // NBCD D0: 0100 1000 0000 0000 = 0x4800
            Execute(0x4800);

            Assert.That(_cpu.State.D0 & 0xFF, Is.EqualTo(0x99u), "NBCD 0-0x01=0x99");
            Assert.That(_cpu.State.VFlag & 0x80, Is.EqualTo(0), "68020 NBCD: V always 0");
        }
    }
}
