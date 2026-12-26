//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>System + CSR instruction tests (ECALL / EBREAK / MRET / WFI / FENCE / CSRRW etc.).</summary>
[TestFixture]
public class CpuRiscV_SystemCsr_Tests : CpuRiscVTestFixture
{
    private const uint SYS = 0b1110011;

    private static uint EncSystem(uint imm12, uint funct3 = 0)
        => SYS | (funct3 << 12) | ((imm12 & 0xFFFu) << 20);

    [Test]
    public void Ecall_RaisesEnvCallFromMMode()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        LoadAndExecute(EncSystem(0x000));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE),
                    Is.EqualTo((uint)ExceptionCause.EnvironmentCallFromMMode));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x1000u));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MEPC), Is.EqualTo(0u),
            "mepc should hold the address of the ecall instruction.");
    }

    [Test]
    public void Ebreak_RaisesBreakpoint()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x2000);
        LoadAndExecute(EncSystem(0x001));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE),
                    Is.EqualTo((uint)ExceptionCause.Breakpoint));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x2000u));
    }

    [Test]
    public void Mret_RestoresPc()
    {
        // Force MEPC, then MRET should jump there.
        _cpu.Registers.State.Csrs.Write(CSRFile.MEPC, 0x4000);
        LoadAndExecute(EncSystem(0x302));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x4000u));
    }

    [Test]
    public void Wfi_AdvancesPcAndWaits()
    {
        LoadAndExecute(EncSystem(0x105));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
        Assert.That(_cpu.Registers.State.stopMode, Is.EqualTo(RetroCore.CPU.Base.StopMode.WAIT));
    }

    [Test]
    public void Fence_IsNop()
    {
        LoadAndExecute(0b0001111);  // FENCE with everything else zero
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    [Test]
    public void FenceI_IsNop()
    {
        // FENCE.I = funct3 == 1
        LoadAndExecute(0b0001111 | (0b001u << 12));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }

    private static uint EncCSR(uint funct3, uint rd, uint rs1, uint csr)
        => 0b1110011u | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (csr << 20);

    [Test]
    public void Csrrw_SwapsRegisterAndCsr()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MSCRATCH, 0xDEADBEEF);
        SetX(5, 0xCAFEBABE);
        LoadAndExecute(EncCSR(0b001, 6, 5, CSRFile.MSCRATCH));
        Assert.That(GetX(6), Is.EqualTo(0xDEADBEEFu));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MSCRATCH), Is.EqualTo(0xCAFEBABEu));
    }

    [Test]
    public void Csrrs_SetsBits()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MSCRATCH, 0x0000_FF00);
        SetX(5, 0x00F0_0000);
        LoadAndExecute(EncCSR(0b010, 6, 5, CSRFile.MSCRATCH));
        Assert.That(GetX(6), Is.EqualTo(0x0000_FF00u));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MSCRATCH), Is.EqualTo(0x00F0_FF00u));
    }

    [Test]
    public void Csrrc_ClearsBits()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MSCRATCH, 0xFFFFFFFFu);
        SetX(5, 0x00F0_0000);
        LoadAndExecute(EncCSR(0b011, 6, 5, CSRFile.MSCRATCH));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MSCRATCH), Is.EqualTo(0xFF0F_FFFFu));
    }

    [Test]
    public void Csrrwi_WritesImmediate()
    {
        _cpu.Registers.State.Csrs.Write(CSRFile.MSCRATCH, 0xDEADBEEF);
        // imm = 0x1F encoded in rs1 field
        LoadAndExecute(EncCSR(0b101, 6, 0x1F, CSRFile.MSCRATCH));
        Assert.That(GetX(6), Is.EqualTo(0xDEADBEEFu));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MSCRATCH), Is.EqualTo(0x1Fu));
    }

    [Test]
    public void Csrrs_Rs1ZeroDoesNotWriteCsr()
    {
        // Spec §9.1: CSRRS rd, csr, x0 must NOT write the CSR.
        // mscratch, not misa: misa is read-only, so it could not show a write.
        _cpu.Registers.State.Csrs.Write(CSRFile.MSCRATCH, 0xDEAD_BEEF);
        LoadAndExecute(EncCSR(0b010, 6, 0, CSRFile.MSCRATCH));
        Assert.That(GetX(6), Is.EqualTo(0xDEAD_BEEFu));
        Assert.That(_cpu.Registers.State.Csrs.Read(CSRFile.MSCRATCH), Is.EqualTo(0xDEAD_BEEFu));
    }
}
