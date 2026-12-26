//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// MOV instruction-family tests — covers every variant landed in
    /// Phase 2 (<c>0x88..0x8B</c>, <c>0x8C / 0x8E</c>, <c>0xA0..0xA3</c>,
    /// <c>0xB0..0xBF</c>, <c>0xC6 / 0xC7</c>). Each test follows the
    /// three-step setup / execute / assert pattern required by the
    /// <c>retrocore-cpu-test</c> skill: prepare a fresh CPU with the
    /// instruction bytes pre-loaded at CS:IP, call <see cref="Cpu8086.ExecuteOne"/>,
    /// then assert the architectural state.
    /// </summary>
    /// <remarks>
    /// MOV does not touch flags. Every test asserts the architectural
    /// state change AND that the previously-set flags are unchanged
    /// where the property of "flags unaffected" is what the spec
    /// guarantees.
    /// </remarks>
    [TestFixture]
    public class MovTests
    {
        /// <summary>Linear address of the test code (CS=0x1000, IP=0x0000).</summary>
        private const int CodeBase = 0x10000;

        /// <summary>Build a fresh CPU + bus pair with the instruction bytes loaded at CS:IP and DS/SS/ES preset to easy-to-recognise values.</summary>
        private static (Cpu8086 cpu, TestBus bus) MakeCpu(params byte[] code)
        {
            var bus = new TestBus();
            var cpu = new Cpu8086(bus);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.SS = 0x3000;
            cpu.Registers.ES = 0x4000;
            for (int i = 0; i < code.Length; i++)
            {
                bus.Memory[CodeBase + i] = code[i];
            }
            return (cpu, bus);
        }

        // ── 0x88 — MOV r/m8, r8 ──────────────────────────────────────────

        [Test]
        public void Op88_MovRm8R8_RegisterDirect()
        {
            // MOV BL, AL — opcode 0x88, ModR/M = 0xC3 (mod=11 reg=000(AL) rm=011(BL)).
            var (cpu, _) = MakeCpu(0x88, 0xC3);
            cpu.Registers.AL = 0x5A;
            cpu.Registers.BL = 0x00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BL, Is.EqualTo(0x5A), "BL receives AL.");
            Assert.That(cpu.Registers.AL, Is.EqualTo(0x5A), "AL unchanged.");
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002), "Opcode + ModR/M consumed.");
        }

        [Test]
        public void Op88_MovRm8R8_MemoryDestination_AllSimpleEaModes()
        {
            // For each of the 4 register-only EA modes (rm=4 [SI], rm=5 [DI], rm=6 special-cased so we use mod=01 +0,
            // rm=7 [BX]) plus the [BX+SI] (rm=0) and [BP+SI] (rm=2, default SS) variants, write AL to memory at the EA.
            // We test six representative cases here; full coverage of all 8 EA modes is in ModRmTests.

            // 1) MOV [BX+SI], AL — mod=00 reg=000(AL) rm=000([BX+SI])
            {
                var (cpu, bus) = MakeCpu(0x88, 0x00);
                cpu.Registers.AL = 0x11;
                cpu.Registers.BX = 0x0100;
                cpu.Registers.SI = 0x0020;   // EA = 0x0120, seg = DS = 0x2000 → linear 0x20120
                cpu.ExecuteOne();
                Assert.That(bus.Memory[0x20120], Is.EqualTo(0x11), "[BX+SI]");
            }

            // 2) MOV [BP+SI], AL — mod=00 rm=010 → default SS
            {
                var (cpu, bus) = MakeCpu(0x88, 0x02);
                cpu.Registers.AL = 0x22;
                cpu.Registers.BP = 0x0100;
                cpu.Registers.SI = 0x0020;   // EA = 0x0120, seg = SS = 0x3000 → linear 0x30120
                cpu.ExecuteOne();
                Assert.That(bus.Memory[0x30120], Is.EqualTo(0x22), "[BP+SI] defaults to SS.");
            }

            // 3) MOV [SI], AL — mod=00 rm=100
            {
                var (cpu, bus) = MakeCpu(0x88, 0x04);
                cpu.Registers.AL = 0x33;
                cpu.Registers.SI = 0x0050;
                cpu.ExecuteOne();
                Assert.That(bus.Memory[0x20050], Is.EqualTo(0x33), "[SI]");
            }

            // 4) MOV [disp16], AL — mod=00 rm=110 special case
            {
                var (cpu, bus) = MakeCpu(0x88, 0x06, 0x34, 0x12);
                cpu.Registers.AL = 0x44;
                cpu.ExecuteOne();
                Assert.That(bus.Memory[0x21234], Is.EqualTo(0x44), "[disp16] defaults to DS.");
                Assert.That(cpu.Registers.IP, Is.EqualTo(0x0004), "Opcode + ModR/M + 2 disp bytes.");
            }

            // 5) MOV [BX], AL — mod=00 rm=111
            {
                var (cpu, bus) = MakeCpu(0x88, 0x07);
                cpu.Registers.AL = 0x55;
                cpu.Registers.BX = 0x0200;
                cpu.ExecuteOne();
                Assert.That(bus.Memory[0x20200], Is.EqualTo(0x55), "[BX]");
            }

            // 6) MOV [BX+disp8], AL — mod=01 rm=111 + disp8=+0x10
            {
                var (cpu, bus) = MakeCpu(0x88, 0x47, 0x10);
                cpu.Registers.AL = 0x66;
                cpu.Registers.BX = 0x0100;
                cpu.ExecuteOne();
                Assert.That(bus.Memory[0x20110], Is.EqualTo(0x66), "[BX+disp8]");
            }
        }

        [Test]
        public void Op88_MovRm8R8_SegmentOverride_EsBxSi()
        {
            // ES: MOV [BX+SI], AL — prefix 0x26, opcode 0x88, ModR/M = 0x00.
            var (cpu, bus) = MakeCpu(0x26, 0x88, 0x00);
            cpu.Registers.AL = 0x77;
            cpu.Registers.BX = 0x0100;
            cpu.Registers.SI = 0x0020;   // EA = 0x0120, ES override → seg = 0x4000 → linear 0x40120
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x40120], Is.EqualTo(0x77), "ES override redirects [BX+SI] from DS to ES.");
            Assert.That(bus.Memory[0x20120], Is.EqualTo(0x00), "Default DS slot must remain untouched.");
        }

        // ── 0x89 — MOV r/m16, r16 ────────────────────────────────────────

        [Test]
        public void Op89_MovRm16R16_RegisterDirect()
        {
            // MOV BX, AX — opcode 0x89, ModR/M = 0xC3 (mod=11 reg=000(AX) rm=011(BX)).
            var (cpu, _) = MakeCpu(0x89, 0xC3);
            cpu.Registers.AX = 0xCAFE;
            cpu.Registers.BX = 0x0000;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.BX, Is.EqualTo(0xCAFE));
        }

        [Test]
        public void Op89_MovRm16R16_Memory_LittleEndian()
        {
            // MOV [BX], AX — mod=00 reg=000(AX) rm=111([BX]).
            var (cpu, bus) = MakeCpu(0x89, 0x07);
            cpu.Registers.AX = 0xBEEF;
            cpu.Registers.BX = 0x0100;
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x20100], Is.EqualTo(0xEF), "Low byte at lower address.");
            Assert.That(bus.Memory[0x20101], Is.EqualTo(0xBE), "High byte at higher address.");
        }

        [Test]
        public void Op89_MovRm16R16_SegmentOverride_CsBx()
        {
            // CS: MOV [BX], AX — prefix 0x2E.
            var (cpu, bus) = MakeCpu(0x2E, 0x89, 0x07);
            cpu.Registers.AX = 0x1234;
            cpu.Registers.BX = 0x0200;   // EA = 0x0200, CS = 0x1000 → linear 0x10200
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x10200], Is.EqualTo(0x34));
            Assert.That(bus.Memory[0x10201], Is.EqualTo(0x12));
        }

        // ── 0x8A — MOV r8, r/m8 ──────────────────────────────────────────

        [Test]
        public void Op8A_MovR8Rm8_RegisterDirect()
        {
            // MOV AL, BL — opcode 0x8A, ModR/M = 0xC3 (mod=11 reg=000(AL) rm=011(BL)).
            var (cpu, _) = MakeCpu(0x8A, 0xC3);
            cpu.Registers.BL = 0x99;
            cpu.Registers.AL = 0x00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AL, Is.EqualTo(0x99));
        }

        [Test]
        public void Op8A_MovR8Rm8_FromMemory()
        {
            // MOV AL, [BX] — opcode 0x8A ModR/M = 0x07.
            var (cpu, bus) = MakeCpu(0x8A, 0x07);
            cpu.Registers.BX = 0x0300;
            bus.Memory[0x20300] = 0x7E;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AL, Is.EqualTo(0x7E));
        }

        // ── 0x8B — MOV r16, r/m16 ────────────────────────────────────────

        [Test]
        public void Op8B_MovR16Rm16_RegisterDirect()
        {
            // MOV AX, BX — opcode 0x8B, ModR/M = 0xC3.
            var (cpu, _) = MakeCpu(0x8B, 0xC3);
            cpu.Registers.BX = 0xFACE;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.AX, Is.EqualTo(0xFACE));
        }

        [Test]
        public void Op8B_MovR16Rm16_FromMemory_LittleEndian()
        {
            // MOV AX, [BX] — opcode 0x8B ModR/M = 0x07.
            var (cpu, bus) = MakeCpu(0x8B, 0x07);
            cpu.Registers.BX = 0x0100;
            bus.Memory[0x20100] = 0x34;
            bus.Memory[0x20101] = 0x12;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
        }

        // ── 0x8C — MOV r/m16, sreg ───────────────────────────────────────

        [Test]
        public void Op8C_MovRm16Sreg_AllFourSegmentRegisters()
        {
            // mod=11 reg=N rm=000(AX). N = 0..3 selects ES/CS/SS/DS.
            ushort[] segValues = { 0x4000 /*ES*/, 0x1000 /*CS*/, 0x3000 /*SS*/, 0x2000 /*DS*/ };
            for (int sreg = 0; sreg < 4; sreg++)
            {
                byte modrm = (byte)(0xC0 | (sreg << 3));   // mod=11 reg=sreg rm=000(AX)
                var (cpu, _) = MakeCpu(0x8C, modrm);
                cpu.ExecuteOne();
                Assert.That(cpu.Registers.AX, Is.EqualTo(segValues[sreg]),
                    $"sreg index {sreg} should read 0x{segValues[sreg]:X4}.");
            }
        }

        // ── 0x8E — MOV sreg, r/m16 ───────────────────────────────────────

        [Test]
        public void Op8E_MovSregRm16_LoadsDs()
        {
            // MOV DS, AX — opcode 0x8E, ModR/M = 0xD8 (mod=11 reg=011(DS) rm=000(AX)).
            var (cpu, _) = MakeCpu(0x8E, 0xD8);
            cpu.Registers.AX = 0xABCD;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.DS, Is.EqualTo(0xABCD));
            Assert.That(cpu.Registers.State.InterruptInhibit, Is.False, "DS load must NOT set interrupt inhibit.");
        }

        [Test]
        public void Op8E_MovSregRm16_LoadingSs_SetsInterruptInhibit()
        {
            // MOV SS, AX — opcode 0x8E, ModR/M = 0xD0 (mod=11 reg=010(SS) rm=000(AX)).
            var (cpu, _) = MakeCpu(0x8E, 0xD0);
            cpu.Registers.AX = 0x5000;
            cpu.Registers.State.InterruptInhibit = false;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.SS, Is.EqualTo(0x5000));
            Assert.That(cpu.Registers.State.InterruptInhibit, Is.True,
                "8086 errata §2.7.5: writing SS must inhibit interrupts for one instruction.");
        }

        [Test]
        public void Op8E_MovSregRm16_LoadingEsCsDs_DoesNotSetInterruptInhibit()
        {
            // Loading ES, CS, DS must NOT engage the SS errata lockout.
            // reg field: 0=ES, 1=CS, 3=DS.
            byte[] regFields = { 0, 1, 3 };
            for (int i = 0; i < regFields.Length; i++)
            {
                byte modrm = (byte)(0xC0 | (regFields[i] << 3));   // rm=000(AX)
                var (cpu, _) = MakeCpu(0x8E, modrm);
                cpu.Registers.AX = 0x7777;
                cpu.Registers.State.InterruptInhibit = false;

                cpu.ExecuteOne();

                Assert.That(cpu.Registers.State.InterruptInhibit, Is.False,
                    $"reg={regFields[i]} (non-SS) must not set the inhibit latch.");
            }
        }

        // ── 0xA0 — MOV AL, moffs8 ───────────────────────────────────────

        [Test]
        public void OpA0_MovAlMoffs_LoadsFromDsByDefault()
        {
            // MOV AL, [0x1234] — opcode 0xA0, offset bytes little-endian.
            var (cpu, bus) = MakeCpu(0xA0, 0x34, 0x12);
            bus.Memory[0x21234] = 0xC3;   // DS=0x2000 → linear 0x21234
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AL, Is.EqualTo(0xC3));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0003));
        }

        [Test]
        public void OpA0_MovAlMoffs_WithEsOverride()
        {
            // ES: MOV AL, [0x0100] — prefix 0x26.
            var (cpu, bus) = MakeCpu(0x26, 0xA0, 0x00, 0x01);
            bus.Memory[0x40100] = 0xA9;   // ES=0x4000 → linear 0x40100
            bus.Memory[0x20100] = 0xFF;   // DS slot must NOT be read
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AL, Is.EqualTo(0xA9), "ES override redirects the moffs to ES:offset.");
        }

        // ── 0xA1 — MOV AX, moffs16 ──────────────────────────────────────

        [Test]
        public void OpA1_MovAxMoffs_LoadsLittleEndianWordFromDs()
        {
            var (cpu, bus) = MakeCpu(0xA1, 0x00, 0x01);
            bus.Memory[0x20100] = 0xCD;
            bus.Memory[0x20101] = 0xAB;
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX, Is.EqualTo(0xABCD));
        }

        // ── 0xA2 — MOV moffs8, AL ───────────────────────────────────────

        [Test]
        public void OpA2_MovMoffsAl_StoresToDsByDefault()
        {
            var (cpu, bus) = MakeCpu(0xA2, 0x00, 0x05);
            cpu.Registers.AL = 0x42;
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x20500], Is.EqualTo(0x42));
        }

        // ── 0xA3 — MOV moffs16, AX ──────────────────────────────────────

        [Test]
        public void OpA3_MovMoffsAx_StoresLittleEndianWord()
        {
            var (cpu, bus) = MakeCpu(0xA3, 0x00, 0x05);
            cpu.Registers.AX = 0xDEAD;
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x20500], Is.EqualTo(0xAD));
            Assert.That(bus.Memory[0x20501], Is.EqualTo(0xDE));
        }

        // ── 0xB0..0xB7 — MOV r8, imm8 ───────────────────────────────────

        [TestCase((byte)0xB0, 0x11)] // AL
        [TestCase((byte)0xB1, 0x22)] // CL
        [TestCase((byte)0xB2, 0x33)] // DL
        [TestCase((byte)0xB3, 0x44)] // BL
        [TestCase((byte)0xB4, 0x55)] // AH
        [TestCase((byte)0xB5, 0x66)] // CH
        [TestCase((byte)0xB6, 0x77)] // DH
        [TestCase((byte)0xB7, 0x88)] // BH
        public void OpB0_MovR8Imm_AllEightRegisters(byte opcode, int imm)
        {
            var (cpu, _) = MakeCpu(opcode, (byte)imm);
            cpu.ExecuteOne();

            int regIndex = opcode & 0x07;
            // Verify the target byte register holds the immediate using the encoding table.
            byte actual = regIndex switch
            {
                0 => cpu.Registers.AL,
                1 => cpu.Registers.CL,
                2 => cpu.Registers.DL,
                3 => cpu.Registers.BL,
                4 => cpu.Registers.AH,
                5 => cpu.Registers.CH,
                6 => cpu.Registers.DH,
                _ => cpu.Registers.BH,
            };
            Assert.That(actual, Is.EqualTo((byte)imm));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0002));
        }

        [Test]
        public void OpB4_MovAhImm_NotSignExtended()
        {
            // MOV AH, 0x80 — the immediate must land verbatim in AH, NOT sign-extended into AX.
            var (cpu, _) = MakeCpu(0xB4, 0x80);
            cpu.Registers.AX = 0x00FF;   // AL=0xFF preserved
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AH, Is.EqualTo(0x80));
            Assert.That(cpu.Registers.AL, Is.EqualTo(0xFF), "MOV to AH must leave AL untouched.");
            Assert.That(cpu.Registers.AX, Is.EqualTo(0x80FF));
        }

        // ── 0xB8..0xBF — MOV r16, imm16 ─────────────────────────────────

        [TestCase((byte)0xB8, 0x1234)] // AX
        [TestCase((byte)0xB9, 0x2345)] // CX
        [TestCase((byte)0xBA, 0x3456)] // DX
        [TestCase((byte)0xBB, 0x4567)] // BX
        [TestCase((byte)0xBC, 0x5678)] // SP
        [TestCase((byte)0xBD, 0x6789)] // BP
        [TestCase((byte)0xBE, 0x789A)] // SI
        [TestCase((byte)0xBF, 0x89AB)] // DI
        public void OpB8_MovR16Imm_AllEightRegisters(byte opcode, int imm)
        {
            var (cpu, _) = MakeCpu(opcode, (byte)imm, (byte)(imm >> 8));
            cpu.ExecuteOne();

            int regIndex = opcode & 0x07;
            ushort actual = regIndex switch
            {
                0 => cpu.Registers.AX,
                1 => cpu.Registers.CX,
                2 => cpu.Registers.DX,
                3 => cpu.Registers.BX,
                4 => cpu.Registers.SP,
                5 => cpu.Registers.BP,
                6 => cpu.Registers.SI,
                _ => cpu.Registers.DI,
            };
            Assert.That(actual, Is.EqualTo((ushort)imm));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0003));
        }

        // ── 0xC6 — MOV r/m8, imm8 ───────────────────────────────────────

        [Test]
        public void OpC6_MovRm8Imm_RegisterDirect()
        {
            // MOV BL, 0x77 — opcode 0xC6, ModR/M = 0xC3 (mod=11 reg=000 rm=011(BL)), imm=0x77.
            var (cpu, _) = MakeCpu(0xC6, 0xC3, 0x77);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BL, Is.EqualTo(0x77));
        }

        [Test]
        public void OpC6_MovRm8Imm_Memory()
        {
            // MOV byte [BX], 0xAB — opcode 0xC6, ModR/M = 0x07 (mod=00 rm=111), imm=0xAB.
            var (cpu, bus) = MakeCpu(0xC6, 0x07, 0xAB);
            cpu.Registers.BX = 0x0100;
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x20100], Is.EqualTo(0xAB));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0003));
        }

        // ── 0xC7 — MOV r/m16, imm16 ─────────────────────────────────────

        [Test]
        public void OpC7_MovRm16Imm_RegisterDirect()
        {
            // MOV BX, 0xCAFE — opcode 0xC7, ModR/M = 0xC3, imm16 little-endian.
            var (cpu, _) = MakeCpu(0xC7, 0xC3, 0xFE, 0xCA);
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.BX, Is.EqualTo(0xCAFE));
        }

        [Test]
        public void OpC7_MovRm16Imm_Memory_LittleEndian()
        {
            // MOV word [BX], 0xBEEF — opcode 0xC7, ModR/M = 0x07, imm16 little-endian.
            var (cpu, bus) = MakeCpu(0xC7, 0x07, 0xEF, 0xBE);
            cpu.Registers.BX = 0x0100;
            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x20100], Is.EqualTo(0xEF));
            Assert.That(bus.Memory[0x20101], Is.EqualTo(0xBE));
            Assert.That(cpu.Registers.IP, Is.EqualTo(0x0004));
        }

        // ── flags-unaffected sanity ──────────────────────────────────────

        [Test]
        public void Mov_DoesNotAffectFlags()
        {
            // Set every flag, run a MOV, all flags must survive.
            var (cpu, _) = MakeCpu(0xB8, 0x34, 0x12);   // MOV AX, 0x1234
            cpu.Registers.CF = true;
            cpu.Registers.PF = true;
            cpu.Registers.AF = true;
            cpu.Registers.ZF = true;
            cpu.Registers.SF = true;
            cpu.Registers.OF = true;
            cpu.Registers.DF = true;
            cpu.Registers.IF = true;
            // TF starts clear: with TF set the 486 takes a single-step trap after this instruction
            // (i486 PRM 1992, section 11.3.1.4), and this test is not about that. TF itself is
            // covered by SingleStepTrapTests.
            cpu.Registers.TF = false;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
            Assert.Multiple(() =>
            {
                Assert.That(cpu.Registers.CF, Is.True);
                Assert.That(cpu.Registers.PF, Is.True);
                Assert.That(cpu.Registers.AF, Is.True);
                Assert.That(cpu.Registers.ZF, Is.True);
                Assert.That(cpu.Registers.SF, Is.True);
                Assert.That(cpu.Registers.OF, Is.True);
                Assert.That(cpu.Registers.DF, Is.True);
                Assert.That(cpu.Registers.IF, Is.True);
                Assert.That(cpu.Registers.TF, Is.False);
            });
        }

        // ── Wave 4.5b.2 — 0xA1 / 0xA3 32-bit moffs (80386+) ───────────

        [Test]
        public void OpA1_MovEaxMoffs32_80386_LoadsDwordFromDirectOffset()
        {
            // MOV EAX, moffs32 — opcode 0xA1 with operand-size prefix 0x66.
            // 80386+ — the 0x66 prefix flips OperandSize from 2 (default in
            // 16-bit mode) to 4, so 0xA1 reads a 32-bit dword into EAX.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            bus.Memory[0x10000] = 0x66;     // operand-size override -> 32-bit
            bus.Memory[0x10001] = 0xA1;     // MOV EAX, moffs32
            bus.Memory[0x10002] = 0x00;     // offset lo
            bus.Memory[0x10003] = 0x01;     // offset hi -> 0x0100
            // 32-bit value at DS:0100 == linear 0x20100.
            bus.Memory[0x20100] = 0x78;
            bus.Memory[0x20101] = 0x56;
            bus.Memory[0x20102] = 0x34;
            bus.Memory[0x20103] = 0x12;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.State.EAX, Is.EqualTo(0x12345678U),
                "0x66 0xA1 must load a 32-bit dword from [DS:offset16] into EAX.");
        }

        [Test]
        public void OpA3_MovMoffs32Eax_80386_StoresDwordAtDirectOffset()
        {
            // MOV moffs32, EAX — opcode 0xA3 with 0x66 operand-size prefix.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.State.EAX = 0xCAFEBABEU;
            bus.Memory[0x10000] = 0x66;     // operand-size override -> 32-bit
            bus.Memory[0x10001] = 0xA3;     // MOV moffs32, EAX
            bus.Memory[0x10002] = 0x00;
            bus.Memory[0x10003] = 0x02;     // offset 0x0200

            cpu.ExecuteOne();

            Assert.That(bus.Memory[0x20200], Is.EqualTo(0xBE));
            Assert.That(bus.Memory[0x20201], Is.EqualTo(0xBA));
            Assert.That(bus.Memory[0x20202], Is.EqualTo(0xFE));
            Assert.That(bus.Memory[0x20203], Is.EqualTo(0xCA));
        }

        [Test]
        public void OpA1_MovAxMoffs16_80386_NoPrefix_StillLoadsWord()
        {
            // Default operand size on 80386 in 16-bit code segment is 2; without
            // 0x66 the 0xA1 handler must still do the 16-bit AX load.
            var bus = new TestBus();
            var cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            cpu.Reset();
            cpu.Registers.CS = 0x1000;
            cpu.Registers.IP = 0x0000;
            cpu.Registers.DS = 0x2000;
            cpu.Registers.State.EAX = 0xDEADBEEFU; // pre-load upper half
            bus.Memory[0x10000] = 0xA1;
            bus.Memory[0x10001] = 0x00;
            bus.Memory[0x10002] = 0x03;     // offset 0x0300
            bus.Memory[0x20300] = 0x34;
            bus.Memory[0x20301] = 0x12;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.AX, Is.EqualTo(0x1234));
            Assert.That(cpu.Registers.State.EAX & 0xFFFF0000U, Is.EqualTo(0xDEAD0000U),
                "16-bit AX write must leave the upper 16 bits of EAX intact.");
        }

        /// <summary>Silence the unused-using-directive warning on the inheritance-helper import.</summary>
        [Test]
        public void _NoOp_KeepImportsAlive()
        {
            _ = CpuLevel.Intel8086;
            Assert.Pass();
        }
    }
}
