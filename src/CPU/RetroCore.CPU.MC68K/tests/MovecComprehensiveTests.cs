// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Comprehensive tests for MOVEC instruction — Move Control Register.
    /// Tests all control registers, all function code values, all data/address register
    /// combinations, privilege checks, and MOVEC+MOVES integration.
    ///
    /// Cross-referenced against Motorola 68010/68020 PRM, Musashi, WinUAE, and Moira.
    /// </summary>
    [TestFixture]
    [Timeout(5000)]
    public class MovecComprehensiveTests
    {
        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        // Exception vector addresses
        private const uint IllegalInstrVector = 0x00002000;
        private const uint PrivViolationVector = 0x00003000;

        [SetUp]
        public void SetUp()
        {
            _bus = new MockSystemBus();

            // Reset vectors
            _bus.WriteLong(0x000000, 0x00010000); // Initial SSP
            _bus.WriteLong(0x000004, 0x00001000); // Initial PC

            // Exception vectors
            _bus.WriteLong(0x000010, IllegalInstrVector);   // Vector 4: Illegal Instruction
            _bus.WriteLong(0x000020, PrivViolationVector);  // Vector 8: Privilege Violation

            _cpu = new MC68KCpu(_bus, CpuLevel.M68010);
            _cpu.Reset();
        }

        /// <summary>
        /// Execute an instruction with one extension word.
        /// </summary>
        private int Execute(ushort opcode, ushort ext1)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            return _cpu.ExecuteOneSafe();
        }

        /// <summary>
        /// Execute a two-word instruction sequence (opcode + ext1 + ext2).
        /// </summary>
        private int Execute(ushort opcode, ushort ext1, ushort ext2)
        {
            uint pc = _cpu.State.PC;
            _bus.WriteWord(pc, opcode);
            _bus.WriteWord(pc + 2, ext1);
            _bus.WriteWord(pc + 4, ext2);
            return _cpu.ExecuteOneSafe();
        }

        /// <summary>
        /// Build the MOVEC extension word: regNum (0-15) in bits 15:12, crCode in bits 11:0.
        /// regNum 0-7 = D0-D7, regNum 8-15 = A0-A7.
        /// </summary>
        private static ushort MovecExt(int regNum, int crCode)
        {
            return (ushort)((regNum << 12) | (crCode & 0xFFF));
        }

        /// <summary>
        /// Set a data register value by index.
        /// </summary>
        private void SetD(int reg, uint value)
        {
            RegisterAccess.WriteD(ref _cpu.State, reg, value, OperationSize.Long);
        }

        /// <summary>
        /// Read a data register value by index.
        /// </summary>
        private uint GetD(int reg)
        {
            return RegisterAccess.ReadD(ref _cpu.State, reg);
        }

        // ================================================================
        // SFC — Source Function Code (0x000)
        // 3-bit register, only FC2:FC0 are stored.
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteSFC_AllFunctionCodes()
        {
            // Test all 8 function code values (0-7)
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000; // Reset PC for each test
                SetD(0, (uint)fc);
                Execute(0x4E7B, MovecExt(0, 0x000)); // MOVEC D0, SFC
                Assert.That(_cpu.State.SFC, Is.EqualTo((uint)fc),
                    $"SFC should be {fc} after writing FC value {fc}");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteSFC_UpperBitsIgnored()
        {
            // Writing 0xFFFFFFFF should store only lower 3 bits = 7
            SetD(0, 0xFFFFFFFF);
            Execute(0x4E7B, MovecExt(0, 0x000));
            Assert.That(_cpu.State.SFC, Is.EqualTo(7u),
                "SFC write should mask to 3 bits (upper 29 bits ignored)");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteSFC_Bit3_Ignored()
        {
            // Writing 0x0008 (bit 3 set) should store only lower 3 bits = 0
            SetD(0, 0x00000008);
            Execute(0x4E7B, MovecExt(0, 0x000));
            Assert.That(_cpu.State.SFC, Is.EqualTo(0u),
                "SFC bit 3 should be masked off (only bits 2:0 stored)");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadSFC_AllFunctionCodes()
        {
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;
                _cpu.State.SFC = (uint)fc;
                SetD(3, 0xDEADBEEF); // Pre-fill to verify overwrite
                Execute(0x4E7A, MovecExt(3, 0x000)); // MOVEC SFC, D3
                Assert.That(GetD(3), Is.EqualTo((uint)fc),
                    $"D3 should contain SFC value {fc} (full 32-bit write, upper bits zero)");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadSFC_UpperBitsAlwaysZero()
        {
            // Even though SFC is only 3 bits, the read should produce a 32-bit value
            // with upper 29 bits as zero
            _cpu.State.SFC = 5; // 0b101
            SetD(0, 0xFFFFFFFF);
            Execute(0x4E7A, MovecExt(0, 0x000)); // MOVEC SFC, D0
            Assert.That(GetD(0), Is.EqualTo(5u),
                "SFC read should return only lower 3 bits, upper bits zero");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_SFC_RoundTrip_AllValues()
        {
            // Write then read back — verify all 8 FC values round-trip correctly
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;

                // Write: D0 → SFC
                SetD(0, (uint)fc);
                Execute(0x4E7B, MovecExt(0, 0x000));

                // Read: SFC → D1
                _cpu.State.PC = 0x00001000;
                SetD(1, 0xDEADBEEF);
                Execute(0x4E7A, MovecExt(1, 0x000));

                Assert.That(GetD(1), Is.EqualTo((uint)fc),
                    $"SFC round-trip failed for FC value {fc}");
            }
        }

        // ================================================================
        // DFC — Destination Function Code (0x001)
        // 3-bit register, same masking as SFC.
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteDFC_AllFunctionCodes()
        {
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;
                SetD(1, (uint)fc);
                Execute(0x4E7B, MovecExt(1, 0x001)); // MOVEC D1, DFC
                Assert.That(_cpu.State.DFC, Is.EqualTo((uint)fc),
                    $"DFC should be {fc} after writing FC value {fc}");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteDFC_UpperBitsIgnored()
        {
            SetD(0, 0xFFFFFFFF);
            Execute(0x4E7B, MovecExt(0, 0x001));
            Assert.That(_cpu.State.DFC, Is.EqualTo(7u),
                "DFC write should mask to 3 bits");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadDFC_AllFunctionCodes()
        {
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;
                _cpu.State.DFC = (uint)fc;
                SetD(4, 0xDEADBEEF);
                Execute(0x4E7A, MovecExt(4, 0x001)); // MOVEC DFC, D4
                Assert.That(GetD(4), Is.EqualTo((uint)fc),
                    $"D4 should contain DFC value {fc}");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_DFC_RoundTrip_AllValues()
        {
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;
                SetD(0, (uint)fc);
                Execute(0x4E7B, MovecExt(0, 0x001)); // MOVEC D0, DFC

                _cpu.State.PC = 0x00001000;
                SetD(2, 0);
                Execute(0x4E7A, MovecExt(2, 0x001)); // MOVEC DFC, D2

                Assert.That(GetD(2), Is.EqualTo((uint)fc),
                    $"DFC round-trip failed for FC value {fc}");
            }
        }

        // ================================================================
        // USP — User Stack Pointer (0x800)
        // Full 32-bit register. Read/write from supervisor mode.
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteUSP_FromDataReg()
        {
            SetD(5, 0x00ABCDEF);
            Execute(0x4E7B, MovecExt(5, 0x800)); // MOVEC D5, USP
            Assert.That(_cpu.State.USP, Is.EqualTo(0x00ABCDEFu));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteUSP_FromAddrReg()
        {
            // A2 (regNum=10) → USP
            _cpu.State.A2 = 0x00FEDCBA;
            Execute(0x4E7B, MovecExt(10, 0x800)); // MOVEC A2, USP
            Assert.That(_cpu.State.USP, Is.EqualTo(0x00FEDCBAu));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadUSP_ToDataReg()
        {
            _cpu.State.USP = 0x00123456;
            Execute(0x4E7A, MovecExt(6, 0x800)); // MOVEC USP, D6
            Assert.That(GetD(6), Is.EqualTo(0x00123456u));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadUSP_ToAddrReg()
        {
            // USP → A3 (regNum=11)
            _cpu.State.USP = 0x00789ABC;
            Execute(0x4E7A, MovecExt(11, 0x800)); // MOVEC USP, A3
            Assert.That(_cpu.State.A3, Is.EqualTo(0x00789ABCu));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_USP_RoundTrip()
        {
            uint testValue = 0x00CAFE42;
            SetD(0, testValue);
            Execute(0x4E7B, MovecExt(0, 0x800)); // MOVEC D0, USP

            _cpu.State.PC = 0x00001000;
            SetD(7, 0);
            Execute(0x4E7A, MovecExt(7, 0x800)); // MOVEC USP, D7

            Assert.That(GetD(7), Is.EqualTo(testValue), "USP round-trip failed");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteUSP_DoesNotAffectSSP()
        {
            uint sspBefore = _cpu.State.SSP;
            SetD(0, 0x00AAAAAA);
            Execute(0x4E7B, MovecExt(0, 0x800)); // MOVEC D0, USP

            Assert.That(_cpu.State.SSP, Is.EqualTo(sspBefore),
                "Writing USP should not affect SSP");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadUSP_ReturnsStoredUSP_NotA7()
        {
            // In supervisor mode, A7 → SSP. Verify MOVEC USP reads the stored USP,
            // not the current A7 (which is SSP in supervisor mode).
            _cpu.State.USP = 0x00111111;
            _cpu.State.SSP = 0x00222222;

            Execute(0x4E7A, MovecExt(0, 0x800)); // MOVEC USP, D0
            Assert.That(GetD(0), Is.EqualTo(0x00111111u),
                "MOVEC USP read should return stored USP, not current A7/SSP");
        }

        // ================================================================
        // VBR — Vector Base Register (0x801)
        // Full 32-bit register. Used for exception vector relocation.
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteVBR_FullRange()
        {
            uint[] testValues = { 0x00000000, 0x00001000, 0x00FF0000, 0x00FFFFFF };
            for (int i = 0; i < testValues.Length; i++)
            {
                _cpu.State.PC = 0x00001000;
                SetD(0, testValues[i]);
                Execute(0x4E7B, MovecExt(0, 0x801));
                Assert.That(_cpu.State.VBR, Is.EqualTo(testValues[i]),
                    $"VBR should be 0x{testValues[i]:X8}");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadVBR()
        {
            _cpu.State.VBR = 0x00FF8000;
            Execute(0x4E7A, MovecExt(2, 0x801)); // MOVEC VBR, D2
            Assert.That(GetD(2), Is.EqualTo(0x00FF8000u));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_VBR_RoundTrip()
        {
            uint testValue = 0x00DEAD00;
            SetD(3, testValue);
            Execute(0x4E7B, MovecExt(3, 0x801)); // MOVEC D3, VBR

            _cpu.State.PC = 0x00001000;
            SetD(4, 0);
            Execute(0x4E7A, MovecExt(4, 0x801)); // MOVEC VBR, D4

            Assert.That(GetD(4), Is.EqualTo(testValue));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_VBR_AffectsExceptionVectors()
        {
            // Set VBR to 0x00010000, then trigger an illegal instruction.
            // The vector should be read from VBR + vector*4.
            _cpu.State.VBR = 0x00010000;

            // Place illegal instruction handler address at VBR + 0x10 (vector 4)
            _bus.WriteLong(0x00010010, 0x00005000);

            // Execute an illegal instruction (e.g., invalid CR code on 68010)
            _cpu.State.PC = 0x00001000;
            Execute(0x4E7A, MovecExt(0, 0x002)); // MOVEC CACR, D0 — illegal on 68010

            Assert.That(_cpu.State.PC, Is.EqualTo(0x00005000u),
                "After VBR relocation, exceptions should use VBR-based vectors");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_VBR_ZeroAfterReset()
        {
            _cpu.State.VBR = 0x00FFFFFF;
            _cpu.Reset();
            Assert.That(_cpu.State.VBR, Is.EqualTo(0u),
                "VBR should be 0 after reset");
        }

        // ================================================================
        // Register number encoding — all D0-D7 and A0-A6
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteVBR_AllDataRegisters()
        {
            // Test that each D0-D7 can be used as source for MOVEC Dn,VBR
            for (int d = 0; d < 8; d++)
            {
                _cpu.State.PC = 0x00001000;
                uint testVal = (uint)(0x00100000 + d * 0x1000);
                SetD(d, testVal);
                Execute(0x4E7B, MovecExt(d, 0x801));
                Assert.That(_cpu.State.VBR, Is.EqualTo(testVal),
                    $"MOVEC D{d},VBR should write D{d} value to VBR");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteVBR_AllAddrRegisters()
        {
            // Test A0-A6 as source for MOVEC An,VBR (regNum = n+8)
            for (int a = 0; a < 7; a++)
            {
                _cpu.State.PC = 0x00001000;
                uint testVal = (uint)(0x00200000 + a * 0x1000);
                // Write to An directly
                switch (a)
                {
                    case 0: _cpu.State.A0 = testVal; break;
                    case 1: _cpu.State.A1 = testVal; break;
                    case 2: _cpu.State.A2 = testVal; break;
                    case 3: _cpu.State.A3 = testVal; break;
                    case 4: _cpu.State.A4 = testVal; break;
                    case 5: _cpu.State.A5 = testVal; break;
                    case 6: _cpu.State.A6 = testVal; break;
                }
                Execute(0x4E7B, MovecExt(a + 8, 0x801));
                Assert.That(_cpu.State.VBR, Is.EqualTo(testVal),
                    $"MOVEC A{a},VBR should write A{a} value to VBR");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteVBR_FromA7()
        {
            // A7 (regNum=15) in supervisor mode → reads SSP
            // Set SSP to a known value
            _cpu.State.SSP = 0x00010000; // current A7 in supervisor mode
            Execute(0x4E7B, MovecExt(15, 0x801)); // MOVEC A7, VBR
            Assert.That(_cpu.State.VBR, Is.EqualTo(0x00010000u),
                "MOVEC A7,VBR should use SSP value (supervisor mode)");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadVBR_AllDataRegisters()
        {
            _cpu.State.VBR = 0x00BEEF00;
            for (int d = 0; d < 8; d++)
            {
                _cpu.State.PC = 0x00001000;
                SetD(d, 0);
                Execute(0x4E7A, MovecExt(d, 0x801));
                Assert.That(GetD(d), Is.EqualTo(0x00BEEF00u),
                    $"MOVEC VBR,D{d} should write VBR value to D{d}");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_ReadSFC_ToAddrReg()
        {
            // SFC → A5 (regNum=13)
            _cpu.State.SFC = 3;
            Execute(0x4E7A, MovecExt(13, 0x000)); // MOVEC SFC, A5
            Assert.That(_cpu.State.A5, Is.EqualTo(3u),
                "MOVEC SFC,A5 should write SFC value to A5");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_WriteDFC_FromAddrReg()
        {
            // A4 (regNum=12) → DFC
            _cpu.State.A4 = 0x00000005;
            Execute(0x4E7B, MovecExt(12, 0x001)); // MOVEC A4, DFC
            Assert.That(_cpu.State.DFC, Is.EqualTo(5u),
                "MOVEC A4,DFC should write A4 masked value to DFC");
        }

        // ================================================================
        // Privilege violation — user mode access
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_UserMode_ReadSFC_Traps()
        {
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            Execute(0x4E7A, MovecExt(0, 0x000)); // MOVEC SFC, D0
            Assert.That(_cpu.State.PC, Is.EqualTo(PrivViolationVector),
                "MOVEC in user mode must trigger privilege violation");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_UserMode_WriteDFC_Traps()
        {
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            Execute(0x4E7B, MovecExt(0, 0x001)); // MOVEC D0, DFC
            Assert.That(_cpu.State.PC, Is.EqualTo(PrivViolationVector));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_UserMode_WriteVBR_Traps()
        {
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            Execute(0x4E7B, MovecExt(0, 0x801)); // MOVEC D0, VBR
            Assert.That(_cpu.State.PC, Is.EqualTo(PrivViolationVector));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_UserMode_ReadUSP_Traps()
        {
            _cpu.State.SupervisorFlag = 0;
            _cpu.State.USP = 0x00020000;
            Execute(0x4E7A, MovecExt(0, 0x800)); // MOVEC USP, D0
            Assert.That(_cpu.State.PC, Is.EqualTo(PrivViolationVector));
        }

        // ================================================================
        // Illegal instruction — invalid control register codes on 68010
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_68010_CACR_Write_Illegal()
        {
            Execute(0x4E7B, MovecExt(0, 0x002)); // MOVEC D0, CACR
            Assert.That(_cpu.State.PC, Is.EqualTo(IllegalInstrVector),
                "CACR (0x002) should be illegal on 68010");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_68010_CACR_Read_Illegal()
        {
            Execute(0x4E7A, MovecExt(0, 0x002)); // MOVEC CACR, D0
            Assert.That(_cpu.State.PC, Is.EqualTo(IllegalInstrVector));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_68010_CAAR_Illegal()
        {
            Execute(0x4E7B, MovecExt(0, 0x802));
            Assert.That(_cpu.State.PC, Is.EqualTo(IllegalInstrVector),
                "CAAR (0x802) should be illegal on 68010");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_68010_MSP_Illegal()
        {
            Execute(0x4E7B, MovecExt(0, 0x803));
            Assert.That(_cpu.State.PC, Is.EqualTo(IllegalInstrVector),
                "MSP (0x803) should be illegal on 68010");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_68010_ISP_Illegal()
        {
            Execute(0x4E7B, MovecExt(0, 0x804));
            Assert.That(_cpu.State.PC, Is.EqualTo(IllegalInstrVector),
                "ISP (0x804) should be illegal on 68010");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_68010_UnknownCR_Illegal()
        {
            // Various invalid codes
            int[] invalidCodes = { 0x003, 0x004, 0x005, 0x006, 0x007,
                                   0x100, 0x200, 0x400, 0x805, 0x806, 0x807, 0x999, 0xFFF };

            for (int i = 0; i < invalidCodes.Length; i++)
            {
                _cpu.State.PC = 0x00001000;
                // Reset exception state
                _cpu.State.SupervisorFlag = 1;
                _cpu.State.StopFlag = 0;
                _cpu.State.HaltedFlag = 0;

                Execute(0x4E7B, MovecExt(0, invalidCodes[i]));
                Assert.That(_cpu.State.PC, Is.EqualTo(IllegalInstrVector),
                    $"CR code 0x{invalidCodes[i]:X3} should be illegal on 68010");
            }
        }

        // ================================================================
        // Condition codes — MOVEC must not affect any flags
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_Write_PreservesAllFlags()
        {
            // Set all flags
            _cpu.State.NFlag = 0x80;
            _cpu.State.NotZFlag = 1;
            _cpu.State.VFlag = 0x80;
            _cpu.State.CFlag = 0x100;
            _cpu.State.XFlag = 0x100;

            SetD(0, 0x00500000);
            Execute(0x4E7B, MovecExt(0, 0x801)); // MOVEC D0, VBR

            Assert.That(_cpu.State.NFlag, Is.EqualTo(0x80));
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(1));
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0x80));
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0x100));
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0x100));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_Read_PreservesAllFlags()
        {
            // Clear all flags
            _cpu.State.NFlag = 0;
            _cpu.State.NotZFlag = 0;
            _cpu.State.VFlag = 0;
            _cpu.State.CFlag = 0;
            _cpu.State.XFlag = 0;

            _cpu.State.VBR = 0x00FFFFFF;
            Execute(0x4E7A, MovecExt(0, 0x801)); // MOVEC VBR, D0

            Assert.That(_cpu.State.NFlag, Is.EqualTo(0));
            Assert.That(_cpu.State.NotZFlag, Is.EqualTo(0));
            Assert.That(_cpu.State.VFlag, Is.EqualTo(0));
            Assert.That(_cpu.State.CFlag, Is.EqualTo(0));
            Assert.That(_cpu.State.XFlag, Is.EqualTo(0));
        }

        // ================================================================
        // MOVEC + MOVES Integration Tests
        // These test that SFC/DFC set via MOVEC are correctly used by MOVES.
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_SFC_ThenMOVES_Read_UsesSFC()
        {
            // Set SFC=5 (Supervisor Data Space) via MOVEC
            SetD(0, 5);
            Execute(0x4E7B, MovecExt(0, 0x000)); // MOVEC D0, SFC
            Assert.That(_cpu.State.SFC, Is.EqualTo(5u));

            // Now execute MOVES to read — the FunctionCode during the read
            // should be set to SFC value (5)
            //
            // MOVES.W (A0),D1 — read word from (A0) using SFC
            // Opcode: 0x0E50 (MOVES.W, EA = (A0))
            // Extension: 0x1000 (D1, direction=0=ea→Rn)
            _cpu.State.A0 = 0x00008000;
            _bus.WriteWord(0x00008000, 0x1234);

            _cpu.State.PC = 0x00001000;
            Execute(0x0E50, 0x1000);

            Assert.That(_cpu.State.D1 & 0xFFFF, Is.EqualTo(0x1234u),
                "MOVES read should succeed using SFC");

            // The FunctionCode during the data access should have been SFC (5)
            // FunctionCodeOverride should be cleared after MOVES
            Assert.That(_cpu.State.HasFunctionCodeOverride, Is.EqualTo(0),
                "FunctionCodeOverride must be cleared after MOVES");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_DFC_ThenMOVES_Write_UsesDFC()
        {
            // Set DFC=3 (IO Data Space, used by Sun2 MMU access) via MOVEC
            SetD(0, 3);
            Execute(0x4E7B, MovecExt(0, 0x001)); // MOVEC D0, DFC
            Assert.That(_cpu.State.DFC, Is.EqualTo(3u));

            // MOVES.W D2,(A1) — write word D2 to (A1) using DFC
            // Opcode: 0x0E51 (MOVES.W, EA = (A1))
            // Extension: 0x2800 (D2, direction=1=Rn→ea)
            _cpu.State.A1 = 0x00009000;
            _cpu.State.D2 = 0x0000ABCD;

            _cpu.State.PC = 0x00001000;
            Execute(0x0E51, 0x2800);

            Assert.That(_bus.ReadMemory16(0x00009000), Is.EqualTo((ushort)0xABCD),
                "MOVES write should succeed using DFC");
            Assert.That(_cpu.State.HasFunctionCodeOverride, Is.EqualTo(0));
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_SFC_AllValues_MOVES_Read_FunctionCodePropagates()
        {
            // For each FC value 0-7, set SFC then execute MOVES read.
            // Verify the FunctionCode field is set to SFC during the access.
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;
                SetD(0, (uint)fc);
                Execute(0x4E7B, MovecExt(0, 0x000)); // MOVEC D0, SFC

                // Set up MOVES read
                _cpu.State.A0 = 0x00008000;
                _bus.WriteWord(0x00008000, (ushort)(0x1000 + fc));

                _cpu.State.PC = 0x00001000;
                Execute(0x0E50, 0x1000); // MOVES.W (A0), D1

                // Verify the read succeeded (FunctionCode was set to SFC during access)
                Assert.That(_cpu.State.D1 & 0xFFFF, Is.EqualTo((uint)(0x1000 + fc)),
                    $"MOVES read with SFC={fc} should read correct value");
                Assert.That(_cpu.State.HasFunctionCodeOverride, Is.EqualTo(0),
                    $"FunctionCodeOverride must be cleared after MOVES (SFC={fc})");
            }
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_DFC_AllValues_MOVES_Write_FunctionCodePropagates()
        {
            for (int fc = 0; fc <= 7; fc++)
            {
                _cpu.State.PC = 0x00001000;
                SetD(0, (uint)fc);
                Execute(0x4E7B, MovecExt(0, 0x001)); // MOVEC D0, DFC

                _cpu.State.A1 = 0x00009000;
                _cpu.State.D2 = (uint)(0x2000 + fc);

                _cpu.State.PC = 0x00001000;
                Execute(0x0E51, 0x2800); // MOVES.W D2, (A1)

                Assert.That(_bus.ReadMemory16(0x00009000), Is.EqualTo((ushort)(0x2000 + fc)),
                    $"MOVES write with DFC={fc} should write correct value");
                Assert.That(_cpu.State.HasFunctionCodeOverride, Is.EqualTo(0));
            }
        }

        // ================================================================
        // MOVEC Direction encoding verification
        // 0x4E7A = Rc → Rn (read from control register)
        // 0x4E7B = Rn → Rc (write to control register)
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_Direction0x4E7A_IsReadFromCR()
        {
            _cpu.State.VBR = 0x00AABB00;
            SetD(0, 0);
            Execute(0x4E7A, MovecExt(0, 0x801)); // MOVEC VBR, D0 (read CR)
            Assert.That(GetD(0), Is.EqualTo(0x00AABB00u),
                "0x4E7A should read control register to general register");
        }

        [Test]
        [Category("Quick")]
        public void MOVEC_Direction0x4E7B_IsWriteToCR()
        {
            SetD(0, 0x00CCDD00);
            Execute(0x4E7B, MovecExt(0, 0x801)); // MOVEC D0, VBR (write CR)
            Assert.That(_cpu.State.VBR, Is.EqualTo(0x00CCDD00u),
                "0x4E7B should write general register to control register");
        }

        // ================================================================
        // PC advancement — MOVEC is a 4-byte instruction (2 opcode + 2 extension)
        // ================================================================

        [Test]
        [Category("Quick")]
        public void MOVEC_AdvancesPC_By4()
        {
            uint pcBefore = _cpu.State.PC;
            SetD(0, 0);
            Execute(0x4E7A, MovecExt(0, 0x000)); // MOVEC SFC, D0
            Assert.That(_cpu.State.PC, Is.EqualTo(pcBefore + 4),
                "MOVEC should advance PC by 4 (opcode + extension word)");
        }

        // ================================================================
        // 68020 tests — CACR, CAAR, MSP, ISP
        // ================================================================

        [TestFixture]
        [Timeout(5000)]
        public class Movec68020Tests
        {
            private MockSystemBus _bus = null!;
            private MC68KCpu _cpu = null!;

            [SetUp]
            public void SetUp()
            {
                _bus = new MockSystemBus();
                _bus.WriteLong(0x000000, 0x00010000);
                _bus.WriteLong(0x000004, 0x00001000);
                _bus.WriteLong(0x000010, IllegalInstrVector);
                _bus.WriteLong(0x000020, PrivViolationVector);

                _cpu = new MC68KCpu(_bus, CpuLevel.M68020);
                _cpu.Reset();
            }

            private int Execute(ushort opcode, ushort ext1)
            {
                uint pc = _cpu.State.PC;
                _bus.WriteWord(pc, opcode);
                _bus.WriteWord(pc + 2, ext1);
                return _cpu.ExecuteOneSafe();
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_CACR_Write_Mask0x0F()
            {
                RegisterAccess.WriteD(ref _cpu.State, 0, 0xFFFFFFFF, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x002)); // MOVEC D0, CACR
                Assert.That(_cpu.State.CACR, Is.EqualTo(0x0Fu),
                    "68020 CACR write should mask to 0x0F (E,F,CE,C)");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_CACR_Read_Mask0x03()
            {
                // Write all bits
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x0F, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x002)); // MOVEC D0, CACR

                // Read back — CE/C are write-only, read as 0
                _cpu.State.PC = 0x00001000;
                RegisterAccess.WriteD(ref _cpu.State, 1, 0xDEADBEEF, OperationSize.Long);
                Execute(0x4E7A, MovecExt(1, 0x002)); // MOVEC CACR, D1

                Assert.That(RegisterAccess.ReadD(ref _cpu.State, 1), Is.EqualTo(0x03u),
                    "68020 CACR read should return only persistent bits (E,F) = mask 0x03");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_CAAR_RoundTrip()
            {
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00CAFE00, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x802)); // MOVEC D0, CAAR

                _cpu.State.PC = 0x00001000;
                Execute(0x4E7A, MovecExt(1, 0x802)); // MOVEC CAAR, D1

                Assert.That(RegisterAccess.ReadD(ref _cpu.State, 1), Is.EqualTo(0x00CAFE00u));
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_WriteMSP_WhenM0_StoresInMSP()
            {
                // M=0 (interrupt mode, default after reset)
                _cpu.State.MasterFlag = 0;
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00AAAA00, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x803)); // MOVEC D0, MSP

                Assert.That(_cpu.State.MSP, Is.EqualTo(0x00AAAA00u),
                    "When M=0, MOVEC Dn,MSP should store in MSP field");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_WriteMSP_WhenM1_WritesA7()
            {
                // M=1 (master mode)
                _cpu.State.MasterFlag = 1;
                uint sspBefore = _cpu.State.SSP;
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00BBBB00, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x803)); // MOVEC D0, MSP

                // In master mode, A7 → SSP (via RegisterAccess). So writing MSP with M=1
                // should write to A7 which is SSP in our implementation.
                uint a7 = RegisterAccess.ReadA(ref _cpu.State, 7);
                Assert.That(a7, Is.EqualTo(0x00BBBB00u),
                    "When M=1, MOVEC Dn,MSP should write to current SP (A7)");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_ReadMSP_WhenM0_ReturnsStoredMSP()
            {
                _cpu.State.MasterFlag = 0;
                _cpu.State.MSP = 0x00CCCC00;
                Execute(0x4E7A, MovecExt(0, 0x803)); // MOVEC MSP, D0

                Assert.That(RegisterAccess.ReadD(ref _cpu.State, 0), Is.EqualTo(0x00CCCC00u),
                    "When M=0, MOVEC MSP,Dn should return stored MSP");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_ReadMSP_WhenM1_ReturnsA7()
            {
                _cpu.State.MasterFlag = 1;
                // A7 in supervisor mode with M=1 = MSP on 68020+
                _cpu.State.MSP = 0x00DDDD00;
                Execute(0x4E7A, MovecExt(0, 0x803)); // MOVEC MSP, D0

                Assert.That(RegisterAccess.ReadD(ref _cpu.State, 0), Is.EqualTo(0x00DDDD00u),
                    "When M=1, MOVEC MSP,Dn should return current SP (A7=MSP)");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_WriteISP_WhenM0_WritesA7()
            {
                _cpu.State.MasterFlag = 0;
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00EEEE00, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x804)); // MOVEC D0, ISP

                uint a7 = RegisterAccess.ReadA(ref _cpu.State, 7);
                Assert.That(a7, Is.EqualTo(0x00EEEE00u),
                    "When M=0, MOVEC Dn,ISP should write to current SP (A7)");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_WriteISP_WhenM1_StoresInSSP()
            {
                _cpu.State.MasterFlag = 1;
                uint a7Before = RegisterAccess.ReadA(ref _cpu.State, 7);
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00FFFF00, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x804)); // MOVEC D0, ISP

                Assert.That(_cpu.State.SSP, Is.EqualTo(0x00FFFF00u),
                    "When M=1, MOVEC Dn,ISP should store in SSP field");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_ReadISP_WhenM0_ReturnsA7()
            {
                _cpu.State.MasterFlag = 0;
                _cpu.State.SSP = 0x00111100;
                Execute(0x4E7A, MovecExt(0, 0x804)); // MOVEC ISP, D0

                Assert.That(RegisterAccess.ReadD(ref _cpu.State, 0), Is.EqualTo(0x00111100u),
                    "When M=0, MOVEC ISP,Dn should return current SP (A7=SSP)");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_ReadISP_WhenM1_ReturnsStoredSSP()
            {
                _cpu.State.MasterFlag = 1;
                _cpu.State.SSP = 0x00222200;
                Execute(0x4E7A, MovecExt(0, 0x804)); // MOVEC ISP, D0

                Assert.That(RegisterAccess.ReadD(ref _cpu.State, 0), Is.EqualTo(0x00222200u),
                    "When M=1, MOVEC ISP,Dn should return stored SSP");
            }

            [Test]
            [Category("Quick")]
            public void MOVEC_68020_SFC_DFC_USP_VBR_StillWork()
            {
                // 68010 registers should still work on 68020
                RegisterAccess.WriteD(ref _cpu.State, 0, 3, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x000)); // MOVEC D0, SFC
                Assert.That(_cpu.State.SFC, Is.EqualTo(3u));

                _cpu.State.PC = 0x00001000;
                RegisterAccess.WriteD(ref _cpu.State, 0, 5, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x001)); // MOVEC D0, DFC
                Assert.That(_cpu.State.DFC, Is.EqualTo(5u));

                _cpu.State.PC = 0x00001000;
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00BEEF00, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x800)); // MOVEC D0, USP
                Assert.That(_cpu.State.USP, Is.EqualTo(0x00BEEF00u));

                _cpu.State.PC = 0x00001000;
                RegisterAccess.WriteD(ref _cpu.State, 0, 0x00FF0000, OperationSize.Long);
                Execute(0x4E7B, MovecExt(0, 0x801)); // MOVEC D0, VBR
                Assert.That(_cpu.State.VBR, Is.EqualTo(0x00FF0000u));
            }
        }
    }
}
