//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Shared base for the per-category instruction fixtures. Encodes the six
/// RISC-V instruction formats and provides a LoadAndExecute helper that
/// resets PC to 0 and runs exactly one instruction.
/// </summary>
public abstract class CpuRiscVTestFixture
{
    /// <summary>Flat 64 KB little-endian RAM bus.</summary>
    protected TestBus _bus = null!;

    /// <summary>CPU under test — re-created in SetUp for every test.</summary>
    protected CpuRiscV _cpu = null!;

    [SetUp]
    public virtual void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus, CpuLevel.RV32I_MAFD_None);
        _cpu.Reset();
    }

    /// <summary>R-type encoding: opcode | rd | funct3 | rs1 | rs2 | funct7.</summary>
    protected static uint EncR(uint opcode, uint rd, uint funct3, uint rs1, uint rs2, uint funct7)
        => opcode | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (rs2 << 20) | (funct7 << 25);

    /// <summary>I-type encoding: opcode | rd | funct3 | rs1 | imm[11:0].</summary>
    protected static uint EncI(uint opcode, uint rd, uint funct3, uint rs1, int imm)
        => opcode | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (((uint)imm & 0xFFFu) << 20);

    /// <summary>S-type encoding: opcode | imm[4:0] | funct3 | rs1 | rs2 | imm[11:5].</summary>
    protected static uint EncS(uint opcode, uint funct3, uint rs1, uint rs2, int imm)
    {
        uint immU = (uint)imm & 0xFFFu;
        return opcode
             | ((immU & 0x1Fu) << 7)
             | (funct3 << 12)
             | (rs1 << 15)
             | (rs2 << 20)
             | (((immU >> 5) & 0x7Fu) << 25);
    }

    /// <summary>B-type encoding: imm[12|10:5|4:1|11], rs1, rs2, funct3, opcode.</summary>
    protected static uint EncB(uint opcode, uint funct3, uint rs1, uint rs2, int imm)
    {
        uint immU = (uint)imm & 0x1FFFu;
        uint bit12 = (immU >> 12) & 0x1u;
        uint bit11 = (immU >> 11) & 0x1u;
        uint bits10_5 = (immU >> 5) & 0x3Fu;
        uint bits4_1 = (immU >> 1) & 0xFu;
        return opcode
             | (bit11 << 7)
             | (bits4_1 << 8)
             | (funct3 << 12)
             | (rs1 << 15)
             | (rs2 << 20)
             | (bits10_5 << 25)
             | (bit12 << 31);
    }

    /// <summary>U-type encoding: imm[31:12] | rd | opcode.</summary>
    protected static uint EncU(uint opcode, uint rd, int imm)
        => opcode | (rd << 7) | ((uint)imm & 0xFFFFF000u);

    /// <summary>J-type encoding: imm[20|10:1|11|19:12], rd, opcode.</summary>
    protected static uint EncJ(uint opcode, uint rd, int imm)
    {
        uint immU = (uint)imm & 0x1FFFFFu;
        uint bit20 = (immU >> 20) & 0x1u;
        uint bits19_12 = (immU >> 12) & 0xFFu;
        uint bit11 = (immU >> 11) & 0x1u;
        uint bits10_1 = (immU >> 1) & 0x3FFu;
        return opcode
             | (rd << 7)
             | (bits19_12 << 12)
             | (bit11 << 20)
             | (bits10_1 << 21)
             | (bit20 << 31);
    }

    /// <summary>Write <paramref name="instr"/> at address 0, reset PC to 0, and execute one instruction.</summary>
    protected void LoadAndExecute(uint instr)
    {
        _bus.WriteMemory32(0, instr);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
    }

    /// <summary>Direct setter — writes ignoring x0-hardwired-zero check (lets tests pre-seed registers without going through an instruction).</summary>
    protected unsafe void SetX(int idx, uint value)
    {
        // RV32 keeps registers sign-extended in their 64-bit slots.
        Unsafe.Add(ref _cpu.Registers.State.X0, idx) = (ulong)(long)(int)value;
    }

    /// <summary>Direct getter — reads x[idx] even for idx==0 (returns the raw slot, not the architectural zero).</summary>
    protected unsafe uint GetX(int idx)
    {
        return (uint)Unsafe.Add(ref _cpu.Registers.State.X0, idx);
    }
}
