// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Exhaustive disassembler validation.
/// Each test encodes a SPARC instruction from known field values, then verifies
/// InstructionFormatter produces the correct mnemonic, register names, and operands.
///
/// Reference: SPARC v8 Architecture Manual, Appendix A (Assembly Syntax) and
/// Appendix F (Opcodes and Condition Codes).
///
/// For PROM instructions: cross-referenced against manual decoding of
/// 525-1108-05_1.3_ver_4.bin (OBP v1.3) reset vector at offset 0x0000.
/// </summary>
[TestFixture]
public class DisassemblerExhaustiveTests
{
    // ── Helper: encode instructions from fields ─────────────────────

    static uint Bicc(int cond, int disp22Words, int annul = 0) =>
        ((uint)(annul & 1) << 29) | ((uint)(cond & 0xF) << 25) | (2u << 22) | ((uint)disp22Words & 0x3FFFFF);

    static uint FBfcc(int cond, int disp22Words, int annul = 0) =>
        ((uint)(annul & 1) << 29) | ((uint)(cond & 0xF) << 25) | (6u << 22) | ((uint)disp22Words & 0x3FFFFF);

    static uint SETHI(int rd, uint imm22) =>
        ((uint)rd << 25) | (4u << 22) | (imm22 & 0x3FFFFF);

    static uint CALL(int disp30) =>
        (1u << 30) | ((uint)disp30 & 0x3FFFFFFF);

    static uint F3Reg(int op, int rd, int op3, int rs1, int rs2) =>
        ((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (uint)rs2;

    static uint F3Imm(int op, int rd, int op3, int rs1, int simm13) =>
        ((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF);

    static uint MemImm(int rd, int op3, int rs1, int simm13) => F3Imm(3, rd, op3, rs1, simm13);
    static uint MemReg(int rd, int op3, int rs1, int rs2) => F3Reg(3, rd, op3, rs1, rs2);

    // ── Format 1: CALL ──────────────────────────────────────────────

    [Test]
    public void CALL_ForwardTarget()
    {
        string r = InstructionFormatter.Disassemble(0x1000, CALL(0x100));
        Assert.That(r, Does.StartWith("call"));
        Assert.That(r, Does.Contain("1400")); // 0x1000 + 0x100*4 = 0x1400
    }

    [Test]
    public void CALL_BackwardTarget()
    {
        // disp30 = -4 (0x3FFFFFFC) => target = 0x1000 + (-4)*4 = 0x1000 - 16 = 0xFF0
        string r = InstructionFormatter.Disassemble(0x1000, CALL(0x3FFFFFFC));
        Assert.That(r, Does.StartWith("call"));
        Assert.That(r, Does.Contain("FF0"));
    }

    // ── Format 2: SETHI / NOP ───────────────────────────────────────

    [Test]
    public void NOP_IsSethi0ToG0()
    {
        Assert.That(InstructionFormatter.Disassemble(0, SETHI(0, 0)), Is.EqualTo("nop"));
    }

    [Test]
    public void SETHI_AllRegisters()
    {
        string[] regs = { "%g0","%g1","%g2","%g3","%g4","%g5","%g6","%g7",
                          "%o0","%o1","%o2","%o3","%o4","%o5","%sp","%o7",
                          "%l0","%l1","%l2","%l3","%l4","%l5","%l6","%l7",
                          "%i0","%i1","%i2","%i3","%i4","%i5","%fp","%i7" };

        for (int rd = 1; rd < 32; rd++)
        {
            string r = InstructionFormatter.Disassemble(0, SETHI(rd, 0x12345));
            Assert.That(r, Does.StartWith("sethi"), $"rd={rd}");
            Assert.That(r, Does.Contain(regs[rd]), $"rd={rd} should show {regs[rd]}");
        }
    }

    // ── Format 2: Bicc ──────────────────────────────────────────────

    [Test]
    public void Bicc_AllMnemonics()
    {
        string[] mn = { "bn","be","ble","bl","bleu","bcs","bneg","bvs",
                        "ba","bne","bg","bge","bgu","bcc","bpos","bvc" };

        for (int c = 0; c < 16; c++)
        {
            string r = InstructionFormatter.Disassemble(0x1000, Bicc(c, 4));
            Assert.That(r, Does.StartWith(mn[c]), $"cond={c} should produce {mn[c]}");
        }
    }

    [Test]
    public void Bicc_Annul_ShowsCommaA()
    {
        string r = InstructionFormatter.Disassemble(0x1000, Bicc(8, 4, annul: 1));
        Assert.That(r, Does.Contain(",a"), "Annul bit should show ',a'");
    }

    [Test]
    public void Bicc_TargetAddress()
    {
        // BA +0x100 (64 words): target = 0x1000 + 64*4 = 0x1100
        string r = InstructionFormatter.Disassemble(0x1000, Bicc(8, 64));
        Assert.That(r, Does.Contain("1100"));
    }

    // ── Format 2: FBfcc ─────────────────────────────────────────────

    [Test]
    public void FBfcc_AllMnemonics()
    {
        string[] mn = { "fbn","fbne","fblg","fbul","fbl","fbug","fbg","fbu",
                        "fba","fbe","fbue","fbge","fbuge","fble","fbule","fbo" };

        for (int c = 0; c < 16; c++)
        {
            string r = InstructionFormatter.Disassemble(0x1000, FBfcc(c, 4));
            Assert.That(r, Does.StartWith(mn[c]), $"FBfcc cond={c} should produce {mn[c]}");
        }
    }

    // ── Format 3: ALU register + register ───────────────────────────

    [Test]
    [TestCase(0x00, "add")]
    [TestCase(0x10, "addcc")]
    [TestCase(0x04, "sub")]
    [TestCase(0x14, "subcc")]
    [TestCase(0x01, "and")]
    [TestCase(0x11, "andcc")]
    [TestCase(0x02, "or")]
    [TestCase(0x12, "orcc")]
    [TestCase(0x03, "xor")]
    [TestCase(0x13, "xorcc")]
    [TestCase(0x05, "andn")]
    [TestCase(0x15, "andncc")]
    [TestCase(0x06, "orn")]
    [TestCase(0x16, "orncc")]
    [TestCase(0x07, "xnor")]
    [TestCase(0x17, "xnorcc")]
    [TestCase(0x08, "addx")]
    [TestCase(0x18, "addxcc")]
    [TestCase(0x0C, "subx")]
    [TestCase(0x1C, "subxcc")]
    [TestCase(0x25, "sll")]
    [TestCase(0x26, "srl")]
    [TestCase(0x27, "sra")]
    [TestCase(0x24, "mulscc")]
    [TestCase(0x0A, "umul")]
    [TestCase(0x1A, "umulcc")]
    [TestCase(0x0B, "smul")]
    [TestCase(0x1B, "smulcc")]
    [TestCase(0x0E, "udiv")]
    [TestCase(0x1E, "udivcc")]
    [TestCase(0x0F, "sdiv")]
    [TestCase(0x1F, "sdivcc")]
    [TestCase(0x20, "taddcc")]
    [TestCase(0x21, "tsubcc")]
    [TestCase(0x22, "taddcctv")]
    [TestCase(0x23, "tsubcctv")]
    public void ALU_RegisterForm_Mnemonic(int op3, string expectedMnemonic)
    {
        // op=10, rd=2(%g2), op3, rs1=1(%g1), i=0, rs2=3(%g3)
        string r = InstructionFormatter.Disassemble(0, F3Reg(2, 2, op3, 1, 3));
        Assert.That(r, Does.StartWith(expectedMnemonic), $"op3=0x{op3:X2}");
        Assert.That(r, Does.Contain("%g1"), $"op3=0x{op3:X2} rs1");
        Assert.That(r, Does.Contain("%g3"), $"op3=0x{op3:X2} rs2");
        Assert.That(r, Does.Contain("%g2"), $"op3=0x{op3:X2} rd");
    }

    [Test]
    public void ALU_ImmediateForm()
    {
        // ADD %g1, 10, %g2
        string r = InstructionFormatter.Disassemble(0, F3Imm(2, 2, 0x00, 1, 10));
        Assert.That(r, Is.EqualTo("add %g1, 0xA, %g2"));
    }

    [Test]
    public void ALU_NegativeImmediate()
    {
        // SUB %g1, -1, %g2 (simm13 = 0x1FFF = -1)
        string r = InstructionFormatter.Disassemble(0, F3Imm(2, 2, 0x04, 1, -1));
        Assert.That(r, Does.StartWith("sub"));
        Assert.That(r, Does.Contain("-0x1"));
    }

    // ── Format 3: JMPL / RETT / Ticc ────────────────────────────────

    [Test]
    public void JMPL_RegisterPlusRegister()
    {
        // JMPL %o7 + %g0, %g0 (retl = jmpl %o7+8, %g0 but with reg form)
        string r = InstructionFormatter.Disassemble(0, F3Reg(2, 0, 0x38, 15, 0));
        Assert.That(r, Does.StartWith("jmpl"));
        Assert.That(r, Does.Contain("%o7"));
    }

    [Test]
    public void JMPL_RegisterPlusImmediate_IsSyntheticRet()
    {
        // JMPL %i7 + 8, %g0 = ret (synthetic)
        string r = InstructionFormatter.Disassemble(0, F3Imm(2, 0, 0x38, 31, 8));
        Assert.That(r, Is.EqualTo("ret"), "jmpl %i7+8, %g0 should emit 'ret' synthetic");
    }

    [Test]
    public void Ticc_Mnemonics()
    {
        string[] mn = { "tbn","tbe","tble","tbl","tbleu","tbcs","tbneg","tbvs",
                        "tba","tbne","tbg","tbge","tbgu","tbcc","tbpos","tbvc" };

        for (int c = 0; c < 16; c++)
        {
            // Ticc: op=10, rd=cond, op3=0x3A, rs1=0, i=1, simm13=0
            string r = InstructionFormatter.Disassemble(0, F3Imm(2, c, 0x3A, 0, 0));
            Assert.That(r, Does.Contain(mn[c]), $"Ticc cond={c} should contain {mn[c]}");
        }
    }

    // ── Format 3: System registers ──────────────────────────────────

    [Test]
    public void RDY()
    {
        string r = InstructionFormatter.Disassemble(0, F3Reg(2, 1, 0x28, 0, 0));
        Assert.That(r, Does.Contain("%y"));
        Assert.That(r, Does.Contain("%g1"));
    }

    [Test]
    public void RDPSR()
    {
        string r = InstructionFormatter.Disassemble(0, F3Reg(2, 1, 0x29, 0, 0));
        Assert.That(r, Does.Contain("rdpsr"));
    }

    [Test]
    public void SAVE_WithStack()
    {
        // save %sp, -96, %sp
        string r = InstructionFormatter.Disassemble(0, F3Imm(2, 14, 0x3C, 14, -96));
        Assert.That(r, Does.StartWith("save"));
        Assert.That(r, Does.Contain("%sp"));
    }

    [Test]
    public void RESTORE_Trivial()
    {
        // restore %g0, %g0, %g0
        string r = InstructionFormatter.Disassemble(0, F3Reg(2, 0, 0x3D, 0, 0));
        Assert.That(r, Does.StartWith("restore"));
    }

    // ── Format 3b: Load/Store ───────────────────────────────────────

    [Test]
    [TestCase(0x00, "ld")]
    [TestCase(0x01, "ldub")]
    [TestCase(0x02, "lduh")]
    [TestCase(0x03, "ldd")]
    [TestCase(0x09, "ldsb")]
    [TestCase(0x0A, "ldsh")]
    [TestCase(0x04, "st")]
    [TestCase(0x05, "stb")]
    [TestCase(0x06, "sth")]
    [TestCase(0x07, "std")]
    [TestCase(0x0D, "ldstub")]
    [TestCase(0x0F, "swap")]
    public void Memory_Mnemonics(int op3, string expectedMnemonic)
    {
        string r = InstructionFormatter.Disassemble(0, MemImm(2, op3, 1, 0));
        Assert.That(r, Does.StartWith(expectedMnemonic) | Does.Contain(expectedMnemonic),
            $"Memory op3=0x{op3:X2} should produce '{expectedMnemonic}'");
    }

    [Test]
    public void LD_WithDisplacement()
    {
        // ld [%g1 + 0x10], %g2
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x00, 1, 0x10));
        Assert.That(r, Does.Contain("%g1 + 0x10"));
        Assert.That(r, Does.Contain("%g2"));
    }

    [Test]
    public void LD_ZeroOffset()
    {
        // ld [%g1], %g2
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x00, 1, 0));
        Assert.That(r, Does.Contain("%g1"));
        Assert.That(r, Does.Not.Contain("+")); // No offset
    }

    [Test]
    public void LD_RegisterPlusRegister()
    {
        // ld [%g1 + %g2], %g3
        string r = InstructionFormatter.Disassemble(0, MemReg(3, 0x00, 1, 2));
        Assert.That(r, Does.Contain("%g1 + %g2"));
    }

    [Test]
    public void ST_Format()
    {
        // st %g2, [%g1 + 4]
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x04, 1, 4));
        Assert.That(r, Does.StartWith("st"));
        Assert.That(r, Does.Contain("%g2"));
        Assert.That(r, Does.Contain("%g1"));
    }

    // ── FP load/store ───────────────────────────────────────────────

    [Test]
    public void LDF_Format()
    {
        // ldf [%g1], %f2
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x20, 1, 0));
        Assert.That(r, Does.Contain("ldf"));
        Assert.That(r, Does.Contain("%f2"));
    }

    [Test]
    public void STF_Format()
    {
        // stf %f2, [%g1]
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x24, 1, 0));
        Assert.That(r, Does.Contain("stf"));
        Assert.That(r, Does.Contain("%f2"));
    }

    // ── Alternate space ─────────────────────────────────────────────

    [Test]
    public void LDA_Format()
    {
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x10, 1, 0));
        Assert.That(r, Does.Contain("lda"));
    }

    [Test]
    public void STA_Format()
    {
        string r = InstructionFormatter.Disassemble(0, MemImm(2, 0x14, 1, 0));
        Assert.That(r, Does.Contain("sta"));
    }

    // ── PROM reset vector validation ────────────────────────────────
    // These are the actual bytes from 525-1108-05_1.3_ver_4.bin (OBP v1.3)
    // Verified against manual bit-field decoding.

    [Test]
    public void PROM_ResetVector_Instruction0_SETHI()
    {
        // 0x293FFA42: sethi %hi(0xFFE90800), %l4
        string r = InstructionFormatter.Disassemble(0, 0x293FFA42);
        Assert.That(r, Does.StartWith("sethi"));
        Assert.That(r, Does.Contain("%l4"));
        Assert.That(r, Does.Contain("FFE90800"));
    }

    [Test]
    public void PROM_ResetVector_Instruction1_OR()
    {
        // 0xA815227C: or %l4, 0x27C, %l4
        string r = InstructionFormatter.Disassemble(4, 0xA815227C);
        Assert.That(r, Does.StartWith("or"));
        Assert.That(r, Does.Contain("%l4"));
        Assert.That(r, Does.Contain("27C"));
    }

    [Test]
    public void PROM_ResetVector_Instruction2_JMPL()
    {
        // 0x81C50000: jmpl %l4, %g0
        string r = InstructionFormatter.Disassemble(8, 0x81C50000);
        Assert.That(r, Does.StartWith("jmpl"));
        Assert.That(r, Does.Contain("%l4"));
        Assert.That(r, Does.Contain("%g0"));
    }

    [Test]
    public void PROM_ResetVector_Instruction3_RDPSR()
    {
        // 0xA1480000: rd %psr, %l0
        string r = InstructionFormatter.Disassemble(0xC, 0xA1480000);
        Assert.That(r, Does.Contain("rdpsr"));
        Assert.That(r, Does.Contain("%l0"));
    }

    // ── Verify disassembler doesn't crash on any random opcode ──────

    [Test]
    public void NoExceptionOnAnyOpcode()
    {
        // Test a sampling of opcodes across the encoding space
        uint[] testValues = {
            0x00000000, 0xFFFFFFFF, 0x80000000, 0x40000000,
            0xC0000000, 0x01000000, 0x10800004, 0x9DE3BF90,
            0x81C3E008, 0x91D02001, 0xD0040000, 0xF027BFF4,
            0x293FFA42, 0xA815227C, 0x81C50000, 0xA1480000,
        };

        for (int i = 0; i < testValues.Length; i++)
        {
            Assert.DoesNotThrow(() => InstructionFormatter.Disassemble(0x1000, testValues[i]),
                $"Disassembler crashed on 0x{testValues[i]:X8}");
        }
    }

    // ── Register name encoding ──────────────────────────────────────

    [Test]
    public void SpecialRegisterNames_SP_FP()
    {
        // %sp = %o6 = register 14
        string r1 = InstructionFormatter.Disassemble(0, F3Imm(2, 14, 0x00, 14, 0));
        Assert.That(r1, Does.Contain("%sp"), "Register 14 should be %sp");

        // %fp = %i6 = register 30
        string r2 = InstructionFormatter.Disassemble(0, F3Imm(2, 30, 0x00, 30, 0));
        Assert.That(r2, Does.Contain("%fp"), "Register 30 should be %fp");
    }
}
