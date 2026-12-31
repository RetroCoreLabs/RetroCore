// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// The results and condition codes of the add and subtract instructions over the values at the edges
/// of the 32-bit range, with the carry clear and set.
/// </summary>
/// <remarks>
/// SPARC Version 8 manual, appendix B.13 to B.16 and appendix C ("Add Instructions" to "Tagged Subtract
/// Instructions"). The expected values come from 64-bit arithmetic: V is set when the exact signed
/// result does not fit in 32 bits, C when the exact unsigned one does not. That is what the manual's
/// formulas over bit 31 of the operands and the result give.
/// </remarks>
[TestFixture]
public class ConditionCodeRangeTests
{
    private const uint Program = 0x1000;
    private const uint Untouched = 0x5A5A_5A5A;

    private static readonly uint[] s_values =
    {
        0, 1, 2, 3, 4, 0x3FFF_FFFC, 0x4000_0000, 0x7FFF_FFFC, 0x7FFF_FFFE, 0x7FFF_FFFF,
        0x8000_0000, 0x8000_0001, 0x8000_0004, 0xBFFF_FFFF, 0xC000_0000, 0xFFFF_FFFC, 0xFFFF_FFFE, 0xFFFF_FFFF,
    };

    [TestCase(0x00, "ADD")]
    [TestCase(0x10, "ADDcc")]
    [TestCase(0x08, "ADDX")]
    [TestCase(0x18, "ADDXcc")]
    [TestCase(0x04, "SUB")]
    [TestCase(0x14, "SUBcc")]
    [TestCase(0x0C, "SUBX")]
    [TestCase(0x1C, "SUBXcc")]
    [TestCase(0x20, "TADDcc")]
    [TestCase(0x21, "TSUBcc")]
    [TestCase(0x22, "TADDccTV")]
    [TestCase(0x23, "TSUBccTV")]
    public void ResultAndFlags_AreThoseOfTheExactResult(int op3, string name)
    {
        bool tagged = op3 >= 0x20;
        bool traps = op3 >= 0x22;
        bool subtracts = tagged ? (op3 & 1) != 0 : (op3 & 4) != 0;
        bool extended = !tagged && (op3 & 8) != 0;
        bool setsFlags = tagged || (op3 & 0x10) != 0;

        TestBus bus = new TestBus(0x10000);
        SPARCCpu cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        bus.WriteInstruction(Program, (uint)((2 << 30) | (3 << 25) | (op3 << 19) | (1 << 14) | 2));   // op %g1, %g2, %g3
        for (int i = 0; i < s_values.Length; i++)
        {
            for (int j = 0; j < s_values.Length; j++)
            {
                for (uint before = 0; before < 16; before++)
                {
                    uint a = s_values[i];
                    uint b = s_values[j];
                    uint carry = extended ? before & 1 : 0;
                    Start(cpu, a, b, before);
                    cpu.ExecuteOne();

                    long signed = subtracts ? (long)(int)a - (int)b - carry : (long)(int)a + (int)b + carry;
                    long unsigned = subtracts ? (long)a - b - carry : (long)a + b + carry;
                    uint result = (uint)unsigned;
                    bool overflow = signed != (int)signed || (tagged && ((a | b) & 3) != 0);
                    uint flags = ((result >> 31) << 3) | (result == 0 ? 4u : 0u) | (overflow ? 2u : 0u) | (unsigned != result ? 1u : 0u);
                    string what = $"{name} {a:X8}, {b:X8}, flags before {before:X}";
                    if (traps && overflow)
                    {
                        Assert.That(cpu.State.PC, Is.Not.EqualTo(Program + 4), what + ": no trap");
                        Assert.That((cpu.State.TBR >> 4) & 0xFF, Is.EqualTo(0x0A), what + ": tag_overflow");
                        result = Untouched;
                        flags = before;
                    }
                    else
                    {
                        Assert.That(cpu.State.PC, Is.EqualTo(Program + 4), what + ": a trap");
                        if (!setsFlags) flags = before;
                    }
                    Assert.That(RegisterAccess.ReadReg(ref cpu.State, 3), Is.EqualTo(result), what);
                    uint got = (uint)((cpu.State.ICC_N << 3) | (cpu.State.ICC_Z << 2) | (cpu.State.ICC_V << 1) | cpu.State.ICC_C);
                    Assert.That(got, Is.EqualTo(flags), what + ": N Z V C");
                }
            }
        }
    }

    private static void Start(SPARCCpu cpu, uint a, uint b, uint flags)
    {
        ref CpuState state = ref cpu.State;
        state.PC = Program;
        state.NPC = Program + 4;
        state.PSR = (state.PSR & ~(0xFu << 20)) | CpuState.PSR_ET | CpuState.PSR_S | (flags << 20);
        RegisterAccess.SyncICCFromPSR(ref state);
        RegisterAccess.WriteReg(ref state, 1, a);
        RegisterAccess.WriteReg(ref state, 2, b);
        RegisterAccess.WriteReg(ref state, 3, Untouched);
    }
}
