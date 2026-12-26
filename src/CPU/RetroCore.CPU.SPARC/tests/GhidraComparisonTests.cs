// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Tests that validate our SPARC disassembler output against real Ghidra disassembly.
/// The reference output was captured from Ghidra (SPARC:BE:32:default) analyzing
/// Sun-4/65 OBP v1.3 PROM (525-1108-05_1.3_ver_4.bin) loaded at 0xFFE80000.
///
/// Note: Ghidra uses no % prefix on registers (e.g. "l4" vs our "%l4").
/// Ghidra uses "sparc:BE:32:default" which is v9-aware so some v7/v8 instructions
/// may show v9 mnemonics (e.g., "rdhpr" instead of "rdpsr").
/// We validate the mnemonic and operand semantics match, not exact string format.
/// </summary>
[TestFixture]
public class GhidraComparisonTests
{
    // ── Reset vector at 0xFFE80000 ──────────────────────────────────
    // Ghidra output:
    //   ffe80000: sethi %hi(0xffe90800), l4
    //   ffe80004: or l4, 0x27c, l4
    //   ffe80008: jmpl l4+g0
    //   ffe8000c: rdhpr %hpstate, l0   [v9 mnemonic; v7/v8 = rdpsr]

    [Test]
    public void ResetVector_0_SETHI()
    {
        string r = InstructionFormatter.Disassemble(0xFFE80000, 0x293FFA42);
        Assert.That(r, Does.StartWith("sethi"));
        Assert.That(r, Does.Contain("FFE90800"));
        Assert.That(r, Does.Contain("%l4"));
    }

    [Test]
    public void ResetVector_4_OR()
    {
        string r = InstructionFormatter.Disassemble(0xFFE80004, 0xA815227C);
        // Ghidra: "or l4, 0x27c, l4"
        // With synthetic detection: rs1=%l4, rs1!=0, so NOT a mov synthetic
        Assert.That(r, Does.StartWith("or"));
        Assert.That(r, Does.Contain("%l4"));
        Assert.That(r, Does.Contain("27C"));
    }

    [Test]
    public void ResetVector_8_JMPL()
    {
        string r = InstructionFormatter.Disassemble(0xFFE80008, 0x81C50000);
        // Ghidra: "jmpl l4+g0"
        Assert.That(r, Does.StartWith("jmpl"));
        Assert.That(r, Does.Contain("%l4"));
    }

    [Test]
    public void ResetVector_C_RDPSR()
    {
        string r = InstructionFormatter.Disassemble(0xFFE8000C, 0xA1480000);
        // Ghidra shows "rdhpr" (v9), we show "rdpsr" (v7/v8) - both correct for their ISA level
        Assert.That(r, Does.Contain("rdpsr").Or.Contains("rdhpr"));
        Assert.That(r, Does.Contain("%l0"));
    }

    // ── obp_reset_entry at 0xFFE90A7C ───────────────────────────────
    // Ghidra output:
    //   ffe90a7c: sethi %hi(0x60000000), l5
    //   ffe90a84: andcc l4, 0x1, g0
    //   ffe90a88: be 0xffe90aa4
    //   ffe90a90: sethi %hi(0x40000000), l5
    //   ffe90a94: add g0, 0x80, l4        [synthetic: mov 0x80, l4]
    //   ffe90a9c: ba 0xffe90308
    //   ffe90aa0: add g0, -0x1, l0        [synthetic: mov -0x1, l0]

    [Test]
    public void Entry_SETHI_60000000()
    {
        string r = InstructionFormatter.Disassemble(0xFFE90A7C, 0x2B180000);
        Assert.That(r, Does.StartWith("sethi"));
        Assert.That(r, Does.Contain("60000000"));
        Assert.That(r, Does.Contain("%l5"));
    }

    [Test]
    public void Entry_ANDCC_AsBTST()
    {
        // Ghidra: "andcc l4, 0x1, g0" — rd=%g0, so this is btst synthetic
        string r = InstructionFormatter.Disassemble(0xFFE90A84, 0x808D2001);
        Assert.That(r, Does.StartWith("btst"), "andcc with rd=%g0 should be btst synthetic");
        Assert.That(r, Does.Contain("0x1"));
    }

    [Test]
    public void Entry_BE()
    {
        string r = InstructionFormatter.Disassemble(0xFFE90A88, 0x02800007);
        Assert.That(r, Does.StartWith("be"));
    }

    [Test]
    public void Entry_MOV_Synthetic()
    {
        // Ghidra: "add g0, 0x80, l4" but this is really "mov 0x80, %l4"
        // 0xA8002080 = op=10, rd=20(%l4), op3=000000(ADD), rs1=0(%g0), i=1, simm13=0x80
        string r = InstructionFormatter.Disassemble(0xFFE90A94, 0xA8002080);
        Assert.That(r, Does.StartWith("mov"), "add %g0, imm, rd should be mov synthetic");
        Assert.That(r, Does.Contain("0x80"));
        Assert.That(r, Does.Contain("%l4"));
    }

    [Test]
    public void Entry_BA()
    {
        string r = InstructionFormatter.Disassemble(0xFFE90A9C, 0x10BFFE1B);
        Assert.That(r, Does.StartWith("ba"));
    }

    // ── post_trap_handler_generic at 0xFFE80290 ─────────────────────
    // Ghidra output:
    //   ffe80290: save sp, -0x60, sp
    //   ffe80298: or o0, 0x128, o0
    //   ffe8029c: call 0xffe861dc
    //   ffe802a0: mov 0x9c, o1       [synthetic: or %g0, 0x9c, %o1]
    //   ffe802a4: ret                 [synthetic: jmpl %i7+8, %g0]
    //   ffe802a8: restore g0, 0x0, o0 [synthetic: restore]

    [Test]
    public void TrapHandler_SAVE()
    {
        string r = InstructionFormatter.Disassemble(0xFFE80290, 0x9DE3BFA0);
        Assert.That(r, Does.StartWith("save"));
        Assert.That(r, Does.Contain("%sp"));
    }

    [Test]
    public void TrapHandler_CALL()
    {
        string r = InstructionFormatter.Disassemble(0xFFE8029C, 0x400017D0);
        Assert.That(r, Does.StartWith("call"));
    }

    [Test]
    public void TrapHandler_MOV_Synthetic()
    {
        // 0x921020 9C: op=10, rd=9(%o1), op3=000010(OR), rs1=0(%g0), i=1, simm13=0x9C
        // Ghidra: "mov 0x9c, o1"
        string r = InstructionFormatter.Disassemble(0xFFE802A0, 0x9210209C);
        Assert.That(r, Does.StartWith("mov"), "or %g0, imm, rd should be mov");
        Assert.That(r, Does.Contain("0x9C"));
        Assert.That(r, Does.Contain("%o1"));
    }

    [Test]
    public void TrapHandler_RET_Synthetic()
    {
        // 0x81C7E008: op=10, rd=0(%g0), op3=111000(JMPL), rs1=31(%i7), i=1, simm13=8
        // Ghidra: "ret"
        string r = InstructionFormatter.Disassemble(0xFFE802A4, 0x81C7E008);
        Assert.That(r, Is.EqualTo("ret"), "jmpl %i7+8, %g0 must be 'ret'");
    }

    [Test]
    public void TrapHandler_RESTORE()
    {
        // 0x91E82000: op=10, rd=8(%o0), op3=111101(RESTORE), rs1=0(%g0), i=1, simm13=0
        string r = InstructionFormatter.Disassemble(0xFFE802A8, 0x91E82000);
        Assert.That(r, Does.StartWith("restore"));
    }

    // ── post_trap_handler_window at 0xFFE802AC ──────────────────────
    // Ghidra output:
    //   ffe802b4: orcc g0, i0, g0    [synthetic: tst %i0]
    //   ffe802bc: be 0xffe802ec
    //   ffe802c0: cmp i0, 0x1        [synthetic: subcc %i0, 1, %g0]
    //   ffe802c4: be 0xffe80318
    //   ffe802c8: cmp i0, 0x2
    //   ffe802cc: be,a 0xffe80344

    [Test]
    public void Window_TST_Synthetic()
    {
        // 0x80900018: op=10, rd=0(%g0), op3=010010(ORcc), rs1=0(%g0), i=0, rs2=24(%i0)
        // Ghidra: "orcc g0, i0, g0" — but this is tst %i0
        string r = InstructionFormatter.Disassemble(0xFFE802B4, 0x80900018);
        Assert.That(r, Does.StartWith("tst"), "orcc %g0, rs2, %g0 should be tst synthetic");
        Assert.That(r, Does.Contain("%i0"));
    }

    [Test]
    public void Window_CMP_Synthetic()
    {
        // 0x80A62001: op=10, rd=0(%g0), op3=010100(SUBcc), rs1=24(%i0), i=1, simm13=1
        // Ghidra: "cmp i0, 0x1"
        string r = InstructionFormatter.Disassemble(0xFFE802C0, 0x80A62001);
        Assert.That(r, Does.StartWith("cmp"), "subcc rs1, imm, %g0 should be cmp synthetic");
        Assert.That(r, Does.Contain("%i0"));
        Assert.That(r, Does.Contain("0x1"));
    }

    [Test]
    public void Window_BE_Annul()
    {
        // 0x2280001E: op=00, a=1, cond=0001(BE), op2=010(Bicc), disp22
        // Ghidra: "be,a 0xffe80344"
        string r = InstructionFormatter.Disassemble(0xFFE802CC, 0x2280001E);
        Assert.That(r, Does.StartWith("be,a"), "BE with annul bit should show be,a");
    }

    // ── NOP detection (add %g0, %g0, %g0) ───────────────────────────
    // Ghidra shows: "add g0, g0, g0" for 0x80000000
    // This is NOT a NOP (NOP is SETHI with rd=0,imm22=0 = 0x01000000)
    // 0x80000000 is ADD %g0, %g0, %g0 which is functionally a NOP but not the canonical NOP

    [Test]
    public void ADD_G0_G0_G0_NotCanonicalNOP()
    {
        // Ghidra: "add g0, g0, g0" — this is a valid ADD, not NOP
        string r = InstructionFormatter.Disassemble(0, 0x80000000);
        Assert.That(r, Does.Not.StartWith("nop"), "ADD %g0,%g0,%g0 is NOT the canonical NOP");
        Assert.That(r, Does.Contain("add").Or.Contains("mov")); // add or mov synthetic
    }

    [Test]
    public void CanonicalNOP()
    {
        // Real NOP: SETHI 0, %g0 = 0x01000000
        string r = InstructionFormatter.Disassemble(0, 0x01000000);
        Assert.That(r, Is.EqualTo("nop"));
    }
}
