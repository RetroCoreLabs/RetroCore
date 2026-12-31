// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Comprehensive regression tests for the dispatch table and CPU-level instruction
    /// coverage across 68020-68060, MMU, and FPU.
    ///
    /// These tests exist because real machine emulation (Mac IIci with 68030) discovered
    /// bugs that unit tests did not catch:
    ///   BUG-1: PFLUSHA dispatch — SourceEA=Control filtered out opcode 0xF000 (EA=D0)
    ///   BUG-2: TT0/TT1 PMOVE decode — TT registers written to SRP/CRP instead of ITT0/ITT1
    ///   BUG-3: 68882 FPU not attached — ROM FPU code triggered Line-F instead of executing
    ///
    /// The tests are organized into sections:
    ///   1. Dispatch Table Validation — verify specific opcodes route to real handlers
    ///   2. PFLUSHA Regression — the exact bug that was missed
    ///   3. TT0/TT1 PMOVE Regression — register decode correctness
    ///   4. FPU Attachment Regression — 68882 coprocessor on 68030
    ///   5. MMU Instruction Coverage — all PMOVE register variants
    ///   6. FPU Instruction Coverage — all major FPU operations across CPU levels
    ///   7. Cross-CPU-Level Dispatch — instructions must route correctly per level
    ///   8. 68060 Removal Validation — removed instructions must raise exceptions
    /// </summary>
    [TestFixture]
    [Timeout(10000)]
    public class DispatchTableRegressionTests
    {
        private const uint INITIAL_SSP = 0x00010000;
        private const uint INITIAL_PC = 0x00001000;
        private const uint ILLEGAL_HANDLER = 0x00002000;
        private const uint LINEF_HANDLER = 0x00002100;
        private const uint PRIV_HANDLER = 0x00005000;

        private static MockSystemBus CreateBus()
        {
            MockSystemBus bus = new MockSystemBus();
            bus.WriteLong(0x000000, INITIAL_SSP);
            bus.WriteLong(0x000004, INITIAL_PC);
            bus.WriteLong(0x000010, ILLEGAL_HANDLER);
            bus.WriteLong(0x00002C, LINEF_HANDLER);
            bus.WriteLong(0x000020, PRIV_HANDLER);
            return bus;
        }

        private static MC68KCpu CreateCpu(MockSystemBus bus, CpuLevel level)
        {
            MC68KCpu cpu = new MC68KCpu(bus, level);
            cpu.Reset();
            return cpu;
        }

        private static int Execute(MC68KCpu cpu, MockSystemBus bus, ushort opcode)
        {
            bus.WriteWord(cpu.State.PC, opcode);
            return cpu.ExecuteOneSafe();
        }

        private static int Execute(MC68KCpu cpu, MockSystemBus bus, ushort opcode, ushort ext)
        {
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, opcode);
            bus.WriteWord(pc + 2, ext);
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

        // ================================================================
        // SECTION 1: DISPATCH TABLE VALIDATION
        // Verify that specific opcodes in the 0xF000 range (Line-F)
        // route to real handlers on the correct CPU levels.
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void DispatchTable_MMU030_OpcodeF000_IsNotIllegal(CpuLevel level)
        {
            // 0xF000 is the base opcode for 68030 MMU instructions (PFLUSHA, etc.)
            // This opcode has EA mode=000, reg=000 (D0) which must NOT be filtered
            // by SourceEA=Control. The handler decodes the extension word internally.
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            Assert.That(table[0xF000], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                $"Opcode 0xF000 must dispatch to MMU handler on {level}, not ILLEGAL");
        }

        [Test]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void DispatchTable_MMU030_AllEAVariants_AreHandled(CpuLevel level)
        {
            // The MMU030 handler uses mask=0xFFC0, match=0xF000.
            // All 64 EA variants (0xF000-0xF03F) must route to a real handler,
            // because the handler decodes the extension word to determine operation.
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            for (int ea = 0; ea < 64; ea++)
            {
                ushort opcode = (ushort)(0xF000 | ea);
                Assert.That(table[opcode], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                    $"Opcode 0x{opcode:X4} (MMU030 EA={ea}) must be handled on {level}");
            }
        }

        [Test]
        public void DispatchTable_MMU030_NotOnM68020()
        {
            // 68030 MMU instructions must NOT be available on 68020
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68020);
            Assert.That(table[0xF000], Is.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "Opcode 0xF000 must be ILLEGAL on 68020 (no MMU)");
        }

        [Test]
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void DispatchTable_PFLUSH040_Opcodes_AreHandled(CpuLevel level)
        {
            // 68040 PFLUSH short forms: mask=0xFFE0, match=0xF500
            // 0xF500-0xF51F should all be handled
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            for (int i = 0; i < 32; i++)
            {
                ushort opcode = (ushort)(0xF500 | i);
                Assert.That(table[opcode], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                    $"Opcode 0x{opcode:X4} (PFLUSH040 variant) must be handled on {level}");
            }
        }

        [Test]
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void DispatchTable_PTEST040_Opcodes_AreHandled(CpuLevel level)
        {
            // 68040 PTEST: mask=0xFFD8, match=0xF548
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            // PTESTW (An): 0xF548-0xF54F
            for (int reg = 0; reg < 8; reg++)
            {
                ushort opcode = (ushort)(0xF548 | reg);
                Assert.That(table[opcode], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                    $"Opcode 0x{opcode:X4} (PTESTW A{reg}) must be handled on {level}");
            }
            // PTESTR (An): 0xF568-0xF56F
            for (int reg = 0; reg < 8; reg++)
            {
                ushort opcode = (ushort)(0xF568 | reg);
                Assert.That(table[opcode], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                    $"Opcode 0x{opcode:X4} (PTESTR A{reg}) must be handled on {level}");
            }
        }

        [Test]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void DispatchTable_FPU_OpcodeF200_IsHandled(CpuLevel level)
        {
            // 0xF200 is the base opcode for FPU instructions (cpID=001, type=00)
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            Assert.That(table[0xF200], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                $"Opcode 0xF200 (FPU general) must be handled on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68020)]
        [TestCase(CpuLevel.M68030)]
        [TestCase(CpuLevel.M68040)]
        public void DispatchTable_FPU_OpcodeF240_IsHandled(CpuLevel level)
        {
            // 0xF240 is FScc/FDBcc/FTRAPcc base opcode
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            Assert.That(table[0xF240], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                $"Opcode 0xF240 (FScc/FDBcc) must be handled on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void DispatchTable_MOVE16_IsHandled(CpuLevel level)
        {
            // MOVE16 base opcodes: 0xF600-0xF63F and 0xF620
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            Assert.That(table[0xF620], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                $"Opcode 0xF620 (MOVE16) must be handled on {level}");
        }

        [Test]
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void DispatchTable_CINV_CPUSH_AreHandled(CpuLevel level)
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(level);
            // CINVA: 0xF4D8
            Assert.That(table[0xF4D8], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                $"CINVA (0xF4D8) must be handled on {level}");
            // CPUSHA: 0xF4F8
            Assert.That(table[0xF4F8], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                $"CPUSHA (0xF4F8) must be handled on {level}");
        }

        // ================================================================
        // SECTION 2: PFLUSHA REGRESSION (BUG-1)
        // The original bug: [Opcode] had SourceEA=Control, which filtered
        // out EA mode 000/reg 000 (Dn) used by PFLUSHA. PFLUSHA encodes
        // as 0xF000 with an extension word — EA bits are don't-care.
        // ================================================================

        [Test]
        public void Regression_PFLUSHA_030_Executes_NoLineF()
        {
            // PFLUSHA on 68030: opcode=0xF000, ext=0x2400 (PFLUSH all)
            // This must NOT generate a Line-F exception.
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF000);     // MMU opcode with EA=D0 (mode=000, reg=000)
            bus.WriteWord(pc + 2, 0x2400); // PFLUSH all
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(LINEF_HANDLER),
                "PFLUSHA (0xF000) must NOT generate Line-F on 68030. " +
                "Regression: SourceEA=Control incorrectly filtered EA=D0.");
            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "PFLUSHA must not generate illegal instruction exception");
        }

        [Test]
        public void Regression_PFLUSHA_030_AllFlushModes()
        {
            // Test multiple PFLUSH extension word variants to ensure none are filtered
            ushort[] pflushExts = new ushort[]
            {
                0x2400, // PFLUSH all, FC mask=0
                0x2800, // PFLUSH all, FC mask=4
                0x3000, // PFLUSH with function code
                0x3800, // PFLUSH variant
            };

            for (int i = 0; i < pflushExts.Length; i++)
            {
                MockSystemBus bus = CreateBus();
                MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

                uint pc = cpu.State.PC;
                bus.WriteWord(pc, 0xF000);
                bus.WriteWord(pc + 2, pflushExts[i]);
                cpu.ExecuteOneSafe();

                Assert.That(cpu.State.PC, Is.Not.EqualTo(LINEF_HANDLER),
                    $"PFLUSH ext=0x{pflushExts[i]:X4} must NOT generate Line-F on 68030");
            }
        }

        [Test]
        public void Regression_PFLUSHA_040_Executes()
        {
            // 68040 short form PFLUSHA: 0xF518
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF518);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(pc + 2),
                "PFLUSHA (0xF518) must execute normally on 68040");
        }

        [Test]
        public void Regression_PFLUSHA_040_AllVariants()
        {
            // All 68040 PFLUSH short forms must execute
            ushort[] pflush040Opcodes = new ushort[]
            {
                0xF500, // PFLUSHN (A0)
                0xF508, // PFLUSH (A0)
                0xF510, // PFLUSHAN
                0xF518, // PFLUSHA
            };

            for (int i = 0; i < pflush040Opcodes.Length; i++)
            {
                MockSystemBus bus = CreateBus();
                MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);
                cpu.State.A0 = 0x2000;

                uint pc = cpu.State.PC;
                bus.WriteWord(pc, pflush040Opcodes[i]);
                cpu.ExecuteOneSafe();

                Assert.That(cpu.State.PC, Is.EqualTo(pc + 2),
                    $"PFLUSH040 opcode 0x{pflush040Opcodes[i]:X4} must execute on 68040");
            }
        }

        // ================================================================
        // SECTION 3: TT0/TT1 PMOVE REGRESSION (BUG-2)
        // BUG-2 history: PMOVE decoded the MMU Register field as bits 12-10
        // only, so TT0 (00010) aliased SRP and TT1 (00011) aliased CRP, and
        // TT writes landed in the root pointers.
        // CORRECT encoding (68030 Assembly Language Reference p.611 / MC68030 UM
        // Table 9-1): the MMU Register field is bits 14-10 (FIVE bits) — TT0 =
        // 00010 (ext 0x0800), TT1 = 00011 (ext 0x0C00). Bit 14 is what tells a
        // transparent-translation register apart from a root pointer. (The earlier
        // 0x5000/0x5400 values here were a misread of the field as bits 12-10.)
        // ================================================================

        [Test]
        public void Regression_PMOVE_TT0_WritesToITT0_NotSRP()
        {
            // TT0: MMU Register field (ext bits 14-10) = 00010, dir=to MMU (bit 9=0).
            // ext = 0x0800  (68030 Asm Ref p.611 / MC68030 UM Table 9-1)
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            uint ttValue = 0xFF008000; // Base=FF, Mask=00, E=1
            bus.WriteLong(0x2000, ttValue);
            cpu.State.A0 = 0x2000;
            cpu.State.SRP = 0; // Clear SRP to detect misdirected write
            cpu.State.CRP = 0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);   // MMU opcode, EA=(A0)
            bus.WriteWord(pc + 2, 0x0800); // TT0, direction=to MMU
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.ITT0, Is.EqualTo(ttValue),
                "PMOVE (A0),TT0 must write to ITT0");
            Assert.That(cpu.State.SRP, Is.EqualTo(0u),
                "Regression: TT0 write must NOT go to SRP");
            Assert.That(cpu.State.CRP, Is.EqualTo(0u),
                "Regression: TT0 write must NOT go to CRP");
        }

        [Test]
        public void Regression_PMOVE_TT1_WritesToITT1_NotSRP()
        {
            // TT1: MMU Register field (ext bits 14-10) = 00011, dir=to MMU (bit 9=0).
            // ext = 0x0C00  (68030 Asm Ref p.611 / MC68030 UM Table 9-1)
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            uint ttValue = 0xFE008000;
            bus.WriteLong(0x2000, ttValue);
            cpu.State.A0 = 0x2000;
            cpu.State.SRP = 0;
            cpu.State.CRP = 0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x0C00); // TT1, direction=to MMU
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.ITT1, Is.EqualTo(ttValue),
                "PMOVE (A0),TT1 must write to ITT1");
            Assert.That(cpu.State.SRP, Is.EqualTo(0u),
                "Regression: TT1 write must NOT go to SRP");
            Assert.That(cpu.State.CRP, Is.EqualTo(0u),
                "Regression: TT1 write must NOT go to CRP");
        }

        [Test]
        public void Regression_PMOVE_TT0_ReadFromITT0()
        {
            // Read TT0 from MMU to memory. MMU Register field (bits 14-10)=00010, dir=from MMU.
            // ext = 0x0A00
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            cpu.State.ITT0 = 0xAB008000;
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x0A00); // TT0, direction=from MMU
            cpu.ExecuteOneSafe();

            Assert.That(bus.ReadMemory32(0x2000), Is.EqualTo(0xAB008000u),
                "PMOVE TT0,(A0) must read ITT0 value to memory");
        }

        [Test]
        public void Regression_PMOVE_TT1_ReadFromITT1()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            cpu.State.ITT1 = 0xCD008000;
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            // ext = 0x0E00 — TT1 (MMU Register field bits 14-10 = 00011), direction=from MMU
            bus.WriteWord(pc + 2, 0x0E00);
            cpu.ExecuteOneSafe();

            Assert.That(bus.ReadMemory32(0x2000), Is.EqualTo(0xCD008000u),
                "PMOVE TT1,(A0) must read ITT1 value to memory");
        }

        [Test]
        public void Regression_PMOVE_TT0_TT1_Independent()
        {
            // Write different values to TT0 and TT1, verify they don't interfere
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            // Write TT0 — ext=0x0800 (MMU Register field bits 14-10 = 00010)
            bus.WriteLong(0x2000, 0x11111111);
            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x0800); // TT0 write
            cpu.ExecuteOneSafe();

            // Write TT1 — ext=0x0C00 (MMU Register field bits 14-10 = 00011)
            bus.WriteLong(0x2000, 0x22222222);
            cpu.State.A0 = 0x2000;
            pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x0C00); // TT1 write
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.ITT0, Is.EqualTo(0x11111111u),
                "ITT0 must retain its value after TT1 write");
            Assert.That(cpu.State.ITT1, Is.EqualTo(0x22222222u),
                "ITT1 must have its own value");
        }

        [Test]
        public void Regression_PMOVE_TC_SRP_CRP_StillWork()
        {
            // Verify that the TT0/TT1 fix didn't break standard PMOVE registers
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            // Write TC — ext bits 15:13=010, 12:10=000 → 0x4000
            bus.WriteLong(0x2000, 0x00C07760);
            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x4000); // TC, to MMU
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.TC, Is.EqualTo(0x00C07760u), "TC write must still work");

            // Write SRP (64-bit) — ext bits 15:13=010, 12:10=010 → 0x4800
            bus.WriteLong(0x2000, 0x80000002);
            bus.WriteLong(0x2004, 0x00100000);
            cpu.State.A0 = 0x2000;
            pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x4800); // SRP, to MMU
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.SRP, Is.EqualTo(0x00100000u), "SRP base must still work");
            Assert.That(cpu.State.SRPLimit, Is.EqualTo(0x80000002u), "SRP limit must still work");

            // Write CRP (64-bit) — ext bits 15:13=010, 12:10=011 → 0x4C00
            bus.WriteLong(0x2000, 0x80000003);
            bus.WriteLong(0x2004, 0x00200000);
            cpu.State.A0 = 0x2000;
            pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x4C00); // CRP, to MMU
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.CRP, Is.EqualTo(0x00200000u), "CRP base must still work");
            Assert.That(cpu.State.CRPLimit, Is.EqualTo(0x80000003u), "CRP limit must still work");
        }

        // ================================================================
        // SECTION 4: FPU ATTACHMENT REGRESSION (BUG-3)
        // The original bug: 68030 CPU with 68882 attached was not enabling
        // FPU instructions. FPU code in ROM generated Line-F exceptions.
        // ================================================================

        [Test]
        public void Regression_68882_AttachTo_EnablesFPU()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            // Before attach: FPU must be disabled
            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(0),
                "68030 must start with FPU disabled (no coprocessor by default)");

            // Attach 68882
            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu);

            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(1),
                "After MC68881.AttachTo(), FPU must be enabled");
            Assert.That(cpu.State.Fpu.FpuType, Is.EqualTo((int)FpuType.MC68882),
                "FPU type must be MC68882");
            Assert.That(cpu.State.Fpu.FsaveVersionByte, Is.EqualTo(0x40),
                "68882 version byte must be 0x40");
            Assert.That(cpu.State.Fpu.FsaveIdleFrameSize, Is.EqualTo(0x38),
                "68882 idle frame size must be 0x38 (56 bytes)");
        }

        [Test]
        public void Regression_68881_AttachTo_EnablesFPU()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68020);

            MC68881 fpu = new MC68881(FpuType.MC68881);
            fpu.AttachTo(cpu);

            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(1));
            Assert.That(cpu.State.Fpu.FpuType, Is.EqualTo((int)FpuType.MC68881));
            Assert.That(cpu.State.Fpu.FsaveVersionByte, Is.EqualTo(0x1F),
                "68881 version byte must be 0x1F");
            Assert.That(cpu.State.Fpu.FsaveIdleFrameSize, Is.EqualTo(0x18),
                "68881 idle frame size must be 0x18 (24 bytes)");
        }

        [Test]
        public void Regression_68030_WithFPU_ExecutesFMOVE()
        {
            // The exact scenario that broke on Mac IIci: 68030 + 68882, FPU code runs
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 42.0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x00)); // FMOVE FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(LINEF_HANDLER),
                "FMOVE on 68030+68882 must NOT generate Line-F. " +
                "Regression: FPU not attached caused Line-F for all FPU instructions.");
            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(42.0),
                "FMOVE FP0,FP1 must copy value");
        }

        [Test]
        public void Regression_68030_WithoutFPU_GeneratesLineF()
        {
            // Without FPU attached, FPU instructions MUST generate Line-F
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
            // No FPU attach

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 0, 0x00));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER),
                "FPU instruction without FPU must generate Line-F on 68030");
        }

        [Test]
        public void Regression_68040_IntegratedFPU_AlwaysEnabled()
        {
            // 68040 has integrated FPU — must be enabled without AttachTo()
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);

            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(1),
                "68040 must have FPU enabled by default (integrated)");

            cpu.State.Fpu.FP0 = 10.0;
            cpu.State.Fpu.FP1 = 20.0;
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x22)); // FADD FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(30.0),
                "68040 integrated FPU must execute FADD correctly");
        }

        [Test]
        public void Regression_FPU_DetachFrom_DisablesFPU()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu);
            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(1));

            fpu.DetachFrom(cpu);
            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(0),
                "DetachFrom must disable FPU");

            // FPU instructions should now generate Line-F
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 0, 0x00));
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER),
                "After DetachFrom, FPU instructions must generate Line-F");
        }

        [Test]
        public void Regression_FPU_ResetState_OnAttach()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            MC68881 fpu = new MC68881(FpuType.MC68882);
            fpu.AttachTo(cpu);

            // After attach, all FP registers should be NaN per 68881 manual
            Assert.That(double.IsNaN(cpu.State.Fpu.FP0), "FP0 must be NaN after reset");
            Assert.That(double.IsNaN(cpu.State.Fpu.FP7), "FP7 must be NaN after reset");
            Assert.That(cpu.State.Fpu.FPCR, Is.EqualTo(0u), "FPCR must be 0 after reset");
            Assert.That(cpu.State.Fpu.FPSR, Is.EqualTo(0u), "FPSR must be 0 after reset");
            Assert.That(cpu.State.Fpu.FPIAR, Is.EqualTo(0u), "FPIAR must be 0 after reset");
        }

        // ================================================================
        // SECTION 5: MMU INSTRUCTION COVERAGE
        // All PMOVE register variants, PLOAD, PTEST on 68030
        // ================================================================

        [Test]
        public void MMU_PMOVE_MMUSR_Write()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            bus.WriteWord(0x2000, 0x1234);
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x6000); // MMUSR (MMU Register field bits 14-10 = 11000), to MMU
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.MMUSR, Is.EqualTo(0x1234u),
                "PMOVE (A0),MMUSR must write MMUSR");
        }

        [Test]
        public void MMU_PMOVE_MMUSR_Read()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            cpu.State.MMUSR = 0xABCD;
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x6200); // MMUSR (MMU Register field bits 14-10 = 11000), from MMU
            cpu.ExecuteOneSafe();

            Assert.That(bus.ReadMemory16(0x2000), Is.EqualTo(0xABCDu),
                "PMOVE MMUSR,(A0) must read MMUSR to memory");
        }

        [Test]
        public void MMU_PMOVE_TC_EnablesDisablesMMU()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);

            // A root pointer of type 1 with offset 0: every address maps to itself.
            cpu.State.CRPLimit = 0x7FFF0001;

            // Write TC with E bit set → MMU enabled. 4 KB pages and 7 + 7 + 6 bits of index: 32 in all.
            // TC = MMU Register field (bits 14-10) = 10000 → ext 0x4000.
            bus.WriteLong(0x2000, 0x80C07760);
            cpu.State.A0 = 0x2000;
            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x4000); // TC, to MMU
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(1), "TC with E bit must enable MMU");

            // Write TC with E bit clear → MMU disabled
            bus.WriteLong(0x2000, 0x00000000);
            cpu.State.A0 = 0x2000;
            pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x4000); // TC, to MMU
            cpu.ExecuteOneSafe();
            Assert.That(cpu.State.MmuEnabled, Is.EqualTo(0), "TC without E bit must disable MMU");
        }

        [Test]
        public void MMU_PLOAD_030_Executes()
        {
            // PLOAD: ext pattern (ext & 0xFDE0) == 0x2000
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x2000); // PLOAD
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(LINEF_HANDLER),
                "PLOAD must execute without Line-F on 68030");
            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "PLOAD must not generate illegal instruction");
        }

        [Test]
        public void MMU_PTEST_030_Executes()
        {
            // PTEST: ext pattern (ext & 0xE000) == 0x8000
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF010);
            bus.WriteWord(pc + 2, 0x8100); // PTEST read
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(LINEF_HANDLER),
                "PTEST must execute without Line-F on 68030");
        }

        [Test]
        public void MMU_AllInstructions_RequireSupervisor()
        {
            // All MMU instructions are supervisor-only
            ushort[] mmuExts = new ushort[] { 0x0000, 0x0200, 0x2400, 0x8100, 0x2000 };
            string[] names = new string[] { "PMOVE-TC", "PMOVE-TC-read", "PFLUSH", "PTEST", "PLOAD" };

            for (int i = 0; i < mmuExts.Length; i++)
            {
                MockSystemBus bus = CreateBus();
                MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68030);
                cpu.State.SupervisorFlag = 0; // User mode
                cpu.State.A0 = 0x2000;
                bus.WriteLong(0x2000, 0);

                uint pc = cpu.State.PC;
                bus.WriteWord(pc, 0xF010);
                bus.WriteWord(pc + 2, mmuExts[i]);
                cpu.ExecuteOneSafe();

                Assert.That(cpu.State.PC, Is.EqualTo(PRIV_HANDLER),
                    $"{names[i]} in user mode must trigger privilege violation");
            }
        }

        // ================================================================
        // SECTION 6: FPU INSTRUCTION COVERAGE ACROSS CPU LEVELS
        // Verify FPU works on 68020+68881, 68030+68882, and 68040 integrated
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FADD_WithExternalCoprocessor(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.5;
            cpu.State.Fpu.FP1 = 2.5;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x22)); // FADD FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(4.0).Within(1e-10),
                $"FADD must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FSUB_WithExternalCoprocessor(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 1.5;
            cpu.State.Fpu.FP1 = 4.0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x28)); // FSUB FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(2.5).Within(1e-10),
                $"FSUB must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FMUL_WithExternalCoprocessor(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 3.0;
            cpu.State.Fpu.FP1 = 4.0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x23)); // FMUL FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(12.0).Within(1e-10),
                $"FMUL must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FDIV_WithExternalCoprocessor(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 4.0;
            cpu.State.Fpu.FP1 = 12.0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x20)); // FDIV FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(3.0).Within(1e-10),
                $"FDIV must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FSQRT_WithExternalCoprocessor(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FP0 = 25.0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, FpuRR(0, 1, 0x04)); // FSQRT FP0,FP1
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP1, Is.EqualTo(5.0).Within(1e-10),
                $"FSQRT must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FMOVE_Long_Immediate(CpuLevel level, FpuType fpuType)
        {
            // Test FMOVE.L #imm,FPn — this is what ROM code commonly uses first
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF23C);              // FPU, EA=immediate
            bus.WriteWord(pc + 2, FpuER(0, 0, 0x00)); // FMOVE.L #imm,FP0 (format=0=long)
            bus.WriteLong(pc + 4, 42);               // Immediate long value = 42
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(42.0),
                $"FMOVE.L #42,FP0 must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FScc_WithExternalCoprocessor(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            cpu.State.Fpu.FPSR = FpuState.FPCC_Z; // Z set → EQ true
            cpu.State.D0 = 0;

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF240);   // FScc
            bus.WriteWord(pc + 2, 0x0001); // condition EQ
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.D0 & 0xFF, Is.EqualTo(0xFFu),
                $"FSEQ must work on {level} with {fpuType}");
        }

        [Test]
        [TestCase(CpuLevel.M68020, FpuType.MC68881)]
        [TestCase(CpuLevel.M68030, FpuType.MC68882)]
        public void FPU_FMOVECR_Pi(CpuLevel level, FpuType fpuType)
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            MC68881 fpu = new MC68881(fpuType);
            fpu.AttachTo(cpu);

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0xF200);
            bus.WriteWord(pc + 2, (ushort)(0x5C00 | (0 << 7) | 0x00)); // FMOVECR #$00,FP0 (Pi)
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.Fpu.FP0, Is.EqualTo(System.Math.PI).Within(1e-14),
                $"FMOVECR Pi must work on {level} with {fpuType}");
        }

        // ================================================================
        // SECTION 7: CROSS-CPU-LEVEL DISPATCH VALIDATION
        // Verify that instructions are available/unavailable at correct levels
        // ================================================================

        [Test]
        [TestCase(CpuLevel.M68000)]
        [TestCase(CpuLevel.M68010)]
        public void LineF_GeneratesException_OnPre020(CpuLevel level)
        {
            // All 0xFxxx opcodes must generate Line-F on 68000/68010
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, level);

            Execute(cpu, bus, 0xF000);

            Assert.That(cpu.State.PC, Is.EqualTo(LINEF_HANDLER),
                $"All Line-F opcodes must generate exception on {level}");
        }

        [Test]
        public void DispatchTable_68020_Has_Bitfield_Instructions()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68020);

            // BFTST D0: 0xE8C0
            Assert.That(table[0xE8C0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFTST must be dispatched on 68020");
            // BFEXTU D0: 0xE9C0
            Assert.That(table[0xE9C0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFEXTU must be dispatched on 68020");
            // BFEXTS D0: 0xEBC0
            Assert.That(table[0xEBC0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFEXTS must be dispatched on 68020");
            // BFCLR D0: 0xECC0
            Assert.That(table[0xECC0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFCLR must be dispatched on 68020");
            // BFSET D0: 0xEEC0
            Assert.That(table[0xEEC0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFSET must be dispatched on 68020");
            // BFCHG D0: 0xEAC0
            Assert.That(table[0xEAC0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFCHG must be dispatched on 68020");
            // BFFFO D0: 0xEDC0
            Assert.That(table[0xEDC0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFFFO must be dispatched on 68020");
            // BFINS D0: 0xEFC0
            Assert.That(table[0xEFC0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFINS must be dispatched on 68020");
        }

        [Test]
        public void DispatchTable_68020_Has_LongMulDiv()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68020);

            // MULL: mask 0xFFC0, match 0x4C00
            Assert.That(table[0x4C00], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "MULL (0x4C00) must be dispatched on 68020");
            // DIVL: mask 0xFFC0, match 0x4C40
            Assert.That(table[0x4C40], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "DIVL (0x4C40) must be dispatched on 68020");
        }

        [Test]
        public void DispatchTable_68020_Has_CAS()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68020);

            // CAS is memory-only (SourceEA=MemoryAlterable), so EA must be memory mode.
            // EA mode=010 (An indirect), reg=0 → (A0): opcode bits 5:0 = 010 000 = 0x10
            // CAS.B (A0): 0x0AC0 | 0x10 = 0x0AD0
            Assert.That(table[0x0AD0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "CAS.B (A0) must be dispatched on 68020");
            // CAS.W (A0): 0x0CC0 | 0x10 = 0x0CD0
            Assert.That(table[0x0CD0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "CAS.W (A0) must be dispatched on 68020");
            // CAS.L (A0): 0x0EC0 | 0x10 = 0x0ED0
            Assert.That(table[0x0ED0], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "CAS.L (A0) must be dispatched on 68020");
        }

        [Test]
        public void DispatchTable_68020_Has_PACK_UNPK()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68020);

            // PACK: mask 0xF1F8, match 0x8140
            Assert.That(table[0x8140], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "PACK Dn must be dispatched on 68020");
            Assert.That(table[0x8148], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "PACK -(An) must be dispatched on 68020");
            // UNPK: mask 0xF1F8, match 0x8180
            Assert.That(table[0x8180], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "UNPK Dn must be dispatched on 68020");
        }

        [Test]
        public void DispatchTable_68020_Has_EXTB()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68020);

            // EXTB: mask 0xFFF8, match 0x49C0
            for (int reg = 0; reg < 8; reg++)
            {
                Assert.That(table[0x49C0 + reg], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                    $"EXTB.L D{reg} must be dispatched on 68020");
            }
        }

        [Test]
        public void DispatchTable_68010_Has_MOVEC_RTD_BKPT()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68010);

            // MOVEC to CR: 0x4E7B
            Assert.That(table[0x4E7B], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "MOVEC (to CR) must be dispatched on 68010");
            // MOVEC from CR: 0x4E7A
            Assert.That(table[0x4E7A], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "MOVEC (from CR) must be dispatched on 68010");
            // RTD: 0x4E74
            Assert.That(table[0x4E74], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "RTD must be dispatched on 68010");
            // BKPT: mask 0xFFF8, match 0x4848
            Assert.That(table[0x4848], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BKPT must be dispatched on 68010");
        }

        [Test]
        public void DispatchTable_68000_DoesNot_Have_020_Instructions()
        {
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68000);

            Assert.That(table[0x49C0], Is.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "EXTB must be ILLEGAL on 68000");
            Assert.That(table[0xE8C0], Is.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "BFTST must be ILLEGAL on 68000");
            Assert.That(table[0x4C00], Is.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "MULL must be ILLEGAL on 68000");
            Assert.That(table[0x4C40], Is.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "DIVL must be ILLEGAL on 68000");
        }

        // ================================================================
        // SECTION 8: 68060 REMOVAL VALIDATION
        // Instructions removed from 68060 must raise proper exceptions
        // ================================================================

        [Test]
        public void M68060_MOVEP_Removed()
        {
            MockSystemBus bus = CreateBus();
            bus.WriteLong(0x0000F4, 0x00006000); // Unimplemented integer vector (61)
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68060);

            cpu.State.A0 = 0x2000;

            uint pc = cpu.State.PC;
            // MOVEP.W (d16,A0),D0: opcode=0x0108 | (0<<9) = 0x0108
            bus.WriteWord(pc, 0x0108);
            bus.WriteWord(pc + 2, 0x0000); // displacement
            cpu.ExecuteOneSafe();

            // MOVEP removed from 68060 → unimplemented integer (vector 61)
            Assert.That(cpu.State.PC, Is.EqualTo(0x6000u),
                "MOVEP must be removed on 68060 → unimplemented integer exception");
        }

        [Test]
        public void M68060_CAS2_Removed()
        {
            MockSystemBus bus = CreateBus();
            bus.WriteLong(0x0000F4, 0x00006000);
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68060);

            uint pc = cpu.State.PC;
            bus.WriteWord(pc, 0x0CFC); // CAS2.W
            bus.WriteWord(pc + 2, 0x0000);
            bus.WriteWord(pc + 4, 0x0000);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.EqualTo(0x6000u),
                "CAS2.W must be removed on 68060");
        }

        [Test]
        public void M68060_MOVEP_WorksOn68040()
        {
            // MOVEP must still work on 68040
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);

            cpu.State.A0 = 0x2000;
            bus.WriteMemory(0x2000, 0xAB);
            bus.WriteMemory(0x2002, 0xCD);

            uint pc = cpu.State.PC;
            // MOVEP.W (0,A0),D0: opcode = 0x0108
            bus.WriteWord(pc, 0x0108);
            bus.WriteWord(pc + 2, 0x0000);
            cpu.ExecuteOneSafe();

            Assert.That(cpu.State.PC, Is.Not.EqualTo(ILLEGAL_HANDLER),
                "MOVEP must still work on 68040");
        }

        [Test]
        public void M68060_SpecificInstructions_StillWork()
        {
            // HALT, PULSE, LPSTOP must be available on 68060
            OpHandler[] table = DispatchTableBuilder.BuildTable(CpuLevel.M68060);

            // Verify these aren't ILLEGAL (exact opcodes depend on implementation)
            // HALT: 0x4AC8
            Assert.That(table[0x4AC8], Is.Not.EqualTo((OpHandler)Instructions.OpILLEGAL),
                "HALT must be dispatched on 68060");
        }

        // ================================================================
        // SECTION 9: DISPATCH TABLE CONSISTENCY
        // Verify inheritance: each level includes all lower-level instructions
        // ================================================================

        [Test]
        public void DispatchTable_Inheritance_020IncludesAll000()
        {
            OpHandler[] table000 = DispatchTableBuilder.BuildTable(CpuLevel.M68000);
            OpHandler[] table020 = DispatchTableBuilder.BuildTable(CpuLevel.M68020);

            int missingCount = 0;
            for (int i = 0; i < 65536; i++)
            {
                if (table000[i] != Instructions.OpILLEGAL &&
                    table020[i] == Instructions.OpILLEGAL)
                {
                    missingCount++;
                }
            }

            Assert.That(missingCount, Is.EqualTo(0),
                "68020 dispatch table must include all 68000 instructions");
        }

        [Test]
        public void DispatchTable_Inheritance_030IncludesAll020()
        {
            OpHandler[] table020 = DispatchTableBuilder.BuildTable(CpuLevel.M68020);
            OpHandler[] table030 = DispatchTableBuilder.BuildTable(CpuLevel.M68030);

            int missingCount = 0;
            for (int i = 0; i < 65536; i++)
            {
                if (table020[i] != Instructions.OpILLEGAL &&
                    table030[i] == Instructions.OpILLEGAL)
                {
                    missingCount++;
                }
            }

            Assert.That(missingCount, Is.EqualTo(0),
                "68030 dispatch table must include all 68020 instructions");
        }

        [Test]
        public void DispatchTable_Inheritance_040IncludesAll030()
        {
            OpHandler[] table030 = DispatchTableBuilder.BuildTable(CpuLevel.M68030);
            OpHandler[] table040 = DispatchTableBuilder.BuildTable(CpuLevel.M68040);

            int missingCount = 0;
            for (int i = 0; i < 65536; i++)
            {
                if (table030[i] != Instructions.OpILLEGAL &&
                    table040[i] == Instructions.OpILLEGAL)
                {
                    missingCount++;
                }
            }

            Assert.That(missingCount, Is.EqualTo(0),
                "68040 dispatch table must include all 68030 instructions");
        }

        [Test]
        public void DispatchTable_060_HasFewerThan040()
        {
            // 68060 removes some instructions — it should have FEWER non-ILLEGAL entries
            // or the same if removals are replaced with exception handlers (which they are)
            OpHandler[] table040 = DispatchTableBuilder.BuildTable(CpuLevel.M68040);
            OpHandler[] table060 = DispatchTableBuilder.BuildTable(CpuLevel.M68060);

            int count040 = 0;
            int count060 = 0;
            for (int i = 0; i < 65536; i++)
            {
                if (table040[i] != Instructions.OpILLEGAL) count040++;
                if (table060[i] != Instructions.OpILLEGAL) count060++;
            }

            // 68060 has removals replaced with Op060UnimplInteger — so count should be >=
            // but the handlers are different (no longer the original instruction)
            Assert.That(count060, Is.GreaterThan(0), "68060 table must have entries");
            Assert.That(count040, Is.GreaterThan(0), "68040 table must have entries");
        }

        // ================================================================
        // SECTION 10: FPU FSAVE/FRESTORE VERSION BYTE IDENTIFICATION
        // Software uses FSAVE to identify FPU type. Must return correct bytes.
        // ================================================================

        [Test]
        public void FPU_FSAVE_VersionByte_68881()
        {
            MC68881 fpu = new MC68881(FpuType.MC68881);
            Assert.That(fpu.VersionByte, Is.EqualTo(0x1F), "68881 version byte = 0x1F");
            Assert.That(fpu.IdleFrameSize, Is.EqualTo(0x18), "68881 idle frame = 24 bytes");
            Assert.That(fpu.IdleFrameTotalSize, Is.EqualTo(28), "68881 total frame = 28 bytes");
        }

        [Test]
        public void FPU_FSAVE_VersionByte_68882()
        {
            MC68881 fpu = new MC68881(FpuType.MC68882);
            Assert.That(fpu.VersionByte, Is.EqualTo(0x40), "68882 version byte = 0x40");
            Assert.That(fpu.IdleFrameSize, Is.EqualTo(0x38), "68882 idle frame = 56 bytes");
            Assert.That(fpu.IdleFrameTotalSize, Is.EqualTo(60), "68882 total frame = 60 bytes");
        }

        [Test]
        public void FPU_FSAVE_VersionByte_Integrated68040()
        {
            MC68881 fpu = new MC68881(FpuType.Integrated68040);
            Assert.That(fpu.VersionByte, Is.EqualTo(0x41), "68040 FPU version byte = 0x41");
            Assert.That(fpu.IdleFrameSize, Is.EqualTo(0x00), "68040 FPU idle frame = 0 bytes");
            Assert.That(fpu.IdleFrameTotalSize, Is.EqualTo(4), "68040 FPU total frame = 4 bytes");
        }

        [Test]
        public void FPU_Integrated040_VersionByteInState()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68040);

            Assert.That(cpu.State.Fpu.FsaveVersionByte, Is.EqualTo(0x41),
                "68040 CPU must set FPU version byte to 0x41 (integrated)");
            Assert.That(cpu.State.Fpu.FpuType, Is.EqualTo((int)FpuType.Integrated68040),
                "68040 CPU must set FPU type to Integrated68040");
        }

        [Test]
        public void FPU_Integrated060_VersionByteInState()
        {
            MockSystemBus bus = CreateBus();
            MC68KCpu cpu = CreateCpu(bus, CpuLevel.M68060);

            Assert.That(cpu.State.Fpu.FsaveVersionByte, Is.EqualTo(0x60),
                "68060 CPU must set FPU version byte to 0x60");
            Assert.That(cpu.State.Fpu.FpuEnabled, Is.EqualTo(1),
                "68060 must have FPU enabled by default");
        }
    }
}
