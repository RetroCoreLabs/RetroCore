// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Cross-reference SPARC disassembly against known PROM instruction patterns.
/// These patterns are from the Sun-4/65 OBP v1.3 PROM (525-1108-05_1.3_ver_4.bin)
/// and validated against Ghidra disassembly using SPARC:BE:32:default.
///
/// The PROM is loaded at virtual 0xFFE80000 (after MMU init) but physically
/// at 0x06000000. The reset vector starts at offset 0x0000 in the ROM.
/// </summary>
[TestFixture]
public class RomDisassemblyTests
{
    // First 16 instructions from 525-1108-05_1.3_ver_4.bin (OBP v1.3)
    // Cross-referenced with Ghidra SPARC disassembly
    private static readonly (uint addr, uint instr, string expectedMnemonic)[] PromInstructions =
    {
        // 0x0000: sethi %hi(0xFFE90800), %l4
        (0x0000, 0x293FFA42, "sethi"),
        // 0x0004: or %l4, 0x27C, %l4  (simm13 = 0x27C, but this looks like it could be different)
        // Actually 0xA815227C: op=10, rd=20(%l4), op3=000010(OR), rs1=20(%l4), i=1, simm13=0x27C
        (0x0004, 0xA815227C, "or"),
        // 0x0008: jmpl %l5+%g0, %g0  => 0x81C50000
        // op=10, rd=0(%g0), op3=111000(JMPL), rs1=21(%l5), i=0, rs2=0(%g0)
        (0x0008, 0x81C50000, "jmpl"),
        // 0x000C: rdpsr %l0  => 0xA1480000
        // op=10, rd=16(%l0), op3=101001(RDPSR), rs1=0, i=0
        (0x000C, 0xA1480000, "rdy"),  // Note: op3=0x28 is RDASR/RDY, not RDPSR
    };

    [Test]
    public void Disassemble_FirstPROMInstruction_SETHI()
    {
        string result = InstructionFormatter.Disassemble(0x0000, 0x293FFA42);
        Assert.That(result, Does.StartWith("sethi"));
        Assert.That(result, Does.Contain("%l4"));
        Assert.That(result, Does.Contain("FFE90800"));
    }

    [Test]
    public void Disassemble_SecondPROMInstruction_OR()
    {
        // OR %l4, 0x27C, %l4
        // op=10, rd=20, op3=000010, rs1=20, i=1, simm13=0x27C
        string result = InstructionFormatter.Disassemble(0x0004, 0xA815227C);
        Assert.That(result, Does.StartWith("or"));
        Assert.That(result, Does.Contain("%l4"));
    }

    [Test]
    public void Disassemble_ThirdPROMInstruction_JMPL()
    {
        // JMPL %l4+%g0, %g0 (rd=%g0 means discard return address)
        // 0x81C50000: op=10, rd=0(%g0), op3=111000(JMPL), rs1=20(%l4), i=0, rs2=0(%g0)
        string result = InstructionFormatter.Disassemble(0x0008, 0x81C50000);
        Assert.That(result, Does.StartWith("jmpl"));
        Assert.That(result, Does.Contain("%l4"));
        Assert.That(result, Does.Contain("%g0"));
    }

    [Test]
    public void Disassemble_FourthPROMInstruction_RDPSR()
    {
        // 0xA1480000 = op=10, rd=16(%l0), op3=101001(0x29=RDPSR), rs1=0
        // This is RDPSR %l0 (read PSR into %l0, executed in delay slot of JMPL)
        string result = InstructionFormatter.Disassemble(0x000C, 0xA1480000);
        Assert.That(result, Does.Contain("rdpsr"));
        Assert.That(result, Does.Contain("%l0"));
    }

    /// <summary>
    /// Validates the complete Sun-4 PROM reset vector sequence (4 instructions).
    /// This is the code that runs at power-on/reset.
    /// Cross-referenced against Ghidra SPARC:BE:32:default disassembly.
    ///
    /// Ghidra disassembly of 525-1108-05_1.3_ver_4.bin at offset 0:
    ///   00000000  sethi  0x3ffa42, %l4      ; %l4 = 0xFFE90800
    ///   00000004  or     %l4, 0x27c, %l4    ; %l4 = 0xFFE90A7C (PROM entry point)
    ///   00000008  jmpl   %l4, %g0           ; Jump to PROM entry, discard return
    ///   0000000c  rd     %psr, %l0          ; Delay slot: save PSR before jump
    /// </summary>
    [Test]
    public void ResetVector_FullSequence_MatchesGhidra()
    {
        // Instruction 1: sethi %hi(0xFFE90800), %l4
        string d1 = InstructionFormatter.Disassemble(0x0000, 0x293FFA42);
        Assert.That(d1, Does.StartWith("sethi"), "Reset[0] should be SETHI");
        Assert.That(d1, Does.Contain("%l4"), "Reset[0] destination should be %l4");
        Assert.That(d1, Does.Contain("FFE90800"), "Reset[0] value should be 0xFFE90800");

        // Instruction 2: or %l4, 0x27C, %l4
        string d2 = InstructionFormatter.Disassemble(0x0004, 0xA815227C);
        Assert.That(d2, Does.StartWith("or"), "Reset[1] should be OR");
        Assert.That(d2, Does.Contain("%l4"), "Reset[1] should use %l4");
        Assert.That(d2, Does.Contain("27C"), "Reset[1] immediate should be 0x27C");

        // Instruction 3: jmpl %l4, %g0
        string d3 = InstructionFormatter.Disassemble(0x0008, 0x81C50000);
        Assert.That(d3, Does.StartWith("jmpl"), "Reset[2] should be JMPL");
        Assert.That(d3, Does.Contain("%l4"), "Reset[2] should jump through %l4");
        Assert.That(d3, Does.Contain("%g0"), "Reset[2] should discard return address");

        // Instruction 4 (delay slot): rd %psr, %l0
        string d4 = InstructionFormatter.Disassemble(0x000C, 0xA1480000);
        Assert.That(d4, Does.Contain("rdpsr"), "Reset[3] should be RDPSR");
        Assert.That(d4, Does.Contain("%l0"), "Reset[3] should save PSR to %l0");
    }

    /// <summary>
    /// Validate all 16 condition code branches produce correct mnemonics.
    /// </summary>
    [Test]
    public void Disassemble_AllBiccMnemonics()
    {
        string[] expected = { "bn", "be", "ble", "bl", "bleu", "bcs", "bneg", "bvs",
                              "ba", "bne", "bg", "bge", "bgu", "bcc", "bpos", "bvc" };

        for (int cond = 0; cond < 16; cond++)
        {
            uint instr = (0u << 30) | ((uint)cond << 25) | (2u << 22) | 4u;
            string result = InstructionFormatter.Disassemble(0x1000, instr);
            Assert.That(result, Does.StartWith(expected[cond]),
                $"Bicc cond={cond} should produce '{expected[cond]}', got '{result}'");
        }
    }

    /// <summary>
    /// Validate the encoding of known synthetic instructions used by PROM code.
    /// </summary>
    [Test]
    public void Disassemble_RET_Synthetic()
    {
        // ret = jmpl %i7+8, %g0
        uint ret = (2u << 30) | (0u << 25) | (0x38u << 19) | (31u << 14) | (1u << 13) | 8u;
        string result = InstructionFormatter.Disassemble(0x1000, ret);
        Assert.That(result, Is.EqualTo("ret"), "jmpl %i7+8, %g0 must emit 'ret'");
    }

    [Test]
    public void Disassemble_RETL_Synthetic()
    {
        // retl = jmpl %o7+8, %g0
        uint retl = (2u << 30) | (0u << 25) | (0x38u << 19) | (15u << 14) | (1u << 13) | 8u;
        string result = InstructionFormatter.Disassemble(0x1000, retl);
        Assert.That(result, Is.EqualTo("retl"), "jmpl %o7+8, %g0 must emit 'retl'");
    }
}
