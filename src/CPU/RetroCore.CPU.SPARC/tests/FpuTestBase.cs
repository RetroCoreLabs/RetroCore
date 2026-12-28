// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// A CPU with one floating-point unit, and short ways to give it instructions and operands.
/// </summary>
public abstract class FpuTestBase
{
    protected const uint Tbr = 0x0001_0000;
    protected const uint FsrNvm = 1u << 27;
    protected const uint FsrOfm = 1u << 26;
    protected const uint FsrUfm = 1u << 25;
    protected const uint FsrQne = 1u << 13;

    protected TestBus _bus = null!;
    protected SPARCCpu _cpu = null!;

    private readonly SparcFpuModel _model;

    /// <summary>
    /// Creates the tests of one FPU.
    /// </summary>
    /// <param name="model">
    /// The FPU on the CPU.
    /// </param>
    protected FpuTestBase(SparcFpuModel model) => _model = model;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.Fpu = _model;
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.TBR = Tbr;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_EF | CpuState.PSR_S;
    }

    protected void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    protected void RunAt(uint pc, uint instruction)
    {
        _cpu.State.PC = pc;
        _cpu.State.NPC = pc + 4;
        Execute(instruction);
    }

    /// <summary>
    /// The FSR version field is read-only on the chip; a test that sets the FSR directly keeps it.
    /// </summary>
    protected uint WithVersion(uint fsr) => fsr | (_cpu.State.FSR & (7u << 17));

    protected int Ftt() => (int)((_cpu.State.FSR >> 14) & 7);

    protected void WriteS(int reg, uint bits) => RegisterAccess.WriteFReg(ref _cpu.State, reg, bits);

    protected uint ReadS(int reg) => RegisterAccess.ReadFReg(ref _cpu.State, reg);

    protected void WriteD(int reg, ulong bits) => RegisterAccess.WriteFRegDouble(ref _cpu.State, reg, bits);

    protected ulong ReadD(int reg) => RegisterAccess.ReadFRegDouble(ref _cpu.State, reg);

    protected static uint FPop1(int rd, int rs1, int opf, int rs2)
        => (uint)((2 << 30) | (rd << 25) | (0x34 << 19) | (rs1 << 14) | ((opf & 0x1FF) << 5) | rs2);

    protected static uint FPop2(int rd, int rs1, int opf, int rs2)
        => (uint)((2 << 30) | (rd << 25) | (0x35 << 19) | (rs1 << 14) | ((opf & 0x1FF) << 5) | rs2);

    protected static uint Store(int op3, int rd, int rs1, int simm13)
        => (uint)((3 << 30) | (rd << 25) | (op3 << 19) | (rs1 << 14) | (1 << 13) | (simm13 & 0x1FFF));

    protected static uint Load(int op3, int rd, int rs1, int simm13) => Store(op3, rd, rs1, simm13);

    // FBfcc: op 0, op2 6, cond in bits 28:25, displacement in words.
    protected static uint Fbfcc(int cond, int dispWords)
        => (uint)((cond << 25) | (6 << 22) | (dispWords & 0x3F_FFFF));
}
