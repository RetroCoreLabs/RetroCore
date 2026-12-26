//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol II sections 3.1.1 (misa), 3.1.6 (mstatus, UXL),
//   3.1.15 (mcause), 3.1.11 (mcycle / minstret), 3.7.1 (PMP CSRs), and the Sdtrig chapter (mcontrol).
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The machine CSRs on an RV64 hart: 64-bit values, the RV64 field positions, and the RV32-only
/// CSRs that do not exist. Also the debugger register view at both widths.
/// </summary>
[TestFixture]
public class CpuRiscVRv64CsrTests : CpuRiscVTestFixture
{
    private const uint ILLEGAL_INSTRUCTION = 2;
    private const uint MACHINE_TIMER_INTERRUPT = 7;

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus, CpuLevel.RV64IM);
        _cpu.Reset();
        Csrs.Write(CSRFile.MTVEC, 0x1000);
    }

    // ── misa and mstatus ────────────────────────────────────────

    [Test]
    public void Misa_MxlIs2InBits63To62()
    {
        ulong misa = Csrs.Read(CSRFile.MISA);
        Assert.That(misa >> 62, Is.EqualTo(2ul), "MXL");
        Assert.That(misa & (1ul << 8), Is.Not.EqualTo(0ul), "I");
        Assert.That(misa & (1ul << 12), Is.Not.EqualTo(0ul), "M");
        Assert.That((misa >> 26) & 0xF_FFFF_FFFFul, Is.EqualTo(0ul), "bits 61:26 are zero");
    }

    [Test]
    public void Mstatus_UxlReads2AndIgnoresWrites()
    {
        Assert.That((Csrs.Read(CSRFile.MSTATUS) >> 32) & 3, Is.EqualTo(2ul));
        Csrs.Write(CSRFile.MSTATUS, ulong.MaxValue);
        Assert.That((Csrs.Read(CSRFile.MSTATUS) >> 32) & 3, Is.EqualTo(2ul));
        Assert.That(Csrs.Read(CSRFile.MSTATUS) >> 34, Is.EqualTo(0ul), "SXL and the fields above are 0 with no S-mode");
    }

    // ── 64-bit CSR values ───────────────────────────────────────

    [Test]
    public void Csrrw_MovesAll64Bits()
    {
        SetX64(5, 0x1234_5678_9ABC_DEF0ul);
        Csrs.Write(CSRFile.MSCRATCH, 0xFEDC_BA98_7654_3210ul);
        LoadAndExecute(EncCsr(0b001, 6, 5, CSRFile.MSCRATCH));
        Assert.That(GetX64(6), Is.EqualTo(0xFEDC_BA98_7654_3210ul));
        Assert.That(Csrs.Read(CSRFile.MSCRATCH), Is.EqualTo(0x1234_5678_9ABC_DEF0ul));
    }

    [Test]
    public void Mepc_Holds64BitsWithTheLowTwoClear()
    {
        Csrs.Write(CSRFile.MEPC, 0x8000_0001_2345_6787ul);
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(0x8000_0001_2345_6784ul));
    }

    [Test]
    public void Mcycle_IsWrittenWhole()
    {
        Csrs.Write(CSRFile.MCYCLE, 0x0000_0012_3456_789Aul);
        Assert.That(Csrs.Mcycle, Is.EqualTo(0x0000_0012_3456_789Aul));
        Assert.That(Csrs.Read(CSRFile.MCYCLE), Is.EqualTo(0x0000_0012_3456_789Aul));
    }

    // ── CSRs that exist only on RV32 ────────────────────────────

    [TestCase(CSRFile.MSTATUSH)]
    [TestCase(CSRFile.MENVCFGH)]
    [TestCase(CSRFile.MCYCLEH)]
    [TestCase(CSRFile.CYCLEH)]
    [TestCase(CSRFile.PMPCFG0 + 1)]
    [TestCase(CSRFile.PMPCFG0 + 15)]
    public void Rv32OnlyCsr_DoesNotExist(int csr)
    {
        Assert.That(Csrs.TryRead(csr, out ulong _), Is.False);
        LoadAndExecute(EncCsr(0b010, 6, 0, (uint)csr));   // csrr x6, csr
        Assert.That(Csrs.Mcause, Is.EqualTo((ulong)ILLEGAL_INSTRUCTION));
    }

    [Test]
    public void Rv32OnlyCsr_ExistsOnRv32()
    {
        CpuRiscV rv32 = new CpuRiscV(new TestBus(4096), CpuLevel.RV32IM);
        rv32.Reset();
        Assert.That(rv32.Registers.State.Csrs.TryRead(CSRFile.MCYCLEH, out ulong _), Is.True);
        Assert.That(rv32.Registers.State.Csrs.TryRead(CSRFile.PMPCFG0 + 1, out ulong _), Is.True);
    }

    // ── PMP ─────────────────────────────────────────────────────

    [Test]
    public void Pmpcfg0_HoldsEntries0To7()
    {
        // Entry 7 = R, A = OFF. The byte lands in bits 63:56.
        Csrs.Write(CSRFile.PMPCFG0, 1ul << 56);
        Assert.That(Csrs.Read(CSRFile.PMPCFG0), Is.EqualTo(1ul << 56));
        // pmpcfg2 holds entries 8-15: entry 8 is its low byte.
        Csrs.Write(CSRFile.PMPCFG0 + 2, 1ul);
        Assert.That(Csrs.Read(CSRFile.PMPCFG0 + 2), Is.EqualTo(1ul));
        Assert.That(Csrs.Read(CSRFile.PMPCFG0), Is.EqualTo(1ul << 56), "pmpcfg0 is untouched");
    }

    [Test]
    public void Pmpaddr_Holds54Bits()
    {
        Csrs.Write(CSRFile.PMPADDR0, ulong.MaxValue);
        Assert.That(Csrs.Read(CSRFile.PMPADDR0), Is.EqualTo((1ul << 54) - 1));
    }

    // ── mcause and the trap vector ──────────────────────────────

    [Test]
    public void Interrupt_SetsMcauseBit63()
    {
        Csrs.Write(CSRFile.MTVEC, 0x200);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        _bus.WriteMemory32(0, 0x13u);   // NOP
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((1ul << 63) | MACHINE_TIMER_INTERRUPT));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x200ul));
    }

    [Test]
    public void VectoredInterrupt_UsesTheCauseNotTheInterruptBit()
    {
        Csrs.Write(CSRFile.MTVEC, 0x201);   // base 0x200, vectored
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        _bus.WriteMemory32(0, 0x13u);
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x200ul + 4 * MACHINE_TIMER_INTERRUPT));
    }

    [Test]
    public void Exception_LeavesMcauseBit63Clear()
    {
        LoadAndExecute(0x0000007Fu);   // unknown opcode
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)ILLEGAL_INSTRUCTION));
    }

    // ── Sdtrig ──────────────────────────────────────────────────

    [Test]
    public void Tdata1_TypeIsInBits63To60()
    {
        ulong tdata1 = Csrs.Read(CSRFile.TDATA1);
        Assert.That(tdata1 >> 60, Is.EqualTo(2ul), "type 2 = mcontrol");
        Assert.That((tdata1 >> 28) & 0xF, Is.EqualTo(0ul), "nothing left at the RV32 type position");
    }

    // ── Register view ───────────────────────────────────────────

    [Test]
    public void RegisterView_Rv64_ShowsXRegistersAndPcAs64Bits()
    {
        SetX64(1, 0x8000_0000_0000_0001ul);
        RegisterInfo info = _cpu.Registers.GetRegisterInfo();
        Assert.That(info.Registers["ra"].registerBits, Is.EqualTo(64));
        Assert.That(info.Registers["ra"].registerValue, Is.EqualTo(0x8000_0000_0000_0001ul));
        Assert.That(info.Registers["PC"].registerBits, Is.EqualTo(64));
        Assert.That(info.Registers["misa"].registerValue >> 62, Is.EqualTo(2ul));
        Assert.That(info.Registers["mcounteren"].registerBits, Is.EqualTo(32), "mcounteren is 32 bits at both widths");
    }

    [Test]
    public void RegisterView_Rv64_LeavesOutTheOddPmpcfg()
    {
        RegisterInfo info = _cpu.Registers.GetRegisterInfo();
        Assert.That(info.Registers.ContainsKey("pmpcfg0"), Is.True);
        Assert.That(info.Registers.ContainsKey("pmpcfg1"), Is.False);
        Assert.That(info.Registers.ContainsKey("pmpcfg15"), Is.False);
        Assert.That(info.Registers.ContainsKey("pmpcfg14"), Is.True);
    }

    [Test]
    public void RegisterView_Rv32_ShowsXRegistersAs32Bits()
    {
        CpuRiscV rv32 = new CpuRiscV(new TestBus(4096), CpuLevel.RV32IM);
        rv32.Reset();
        rv32.Registers.X1 = 0xFFFF_FFFFul;
        Assert.That(rv32.Registers.State.X1, Is.EqualTo(ulong.MaxValue), "RV32 keeps x registers sign-extended");
        RegisterInfo info = rv32.Registers.GetRegisterInfo();
        Assert.That(info.Registers["ra"].registerBits, Is.EqualTo(32));
        Assert.That(info.Registers["ra"].registerValue, Is.EqualTo(0xFFFF_FFFFul));
        Assert.That(info.Registers["PC"].registerBits, Is.EqualTo(32));
        Assert.That(info.Registers["mcycle"].registerBits, Is.EqualTo(64), "mcycle is 64 bits at both widths");
        Assert.That(info.Registers.ContainsKey("pmpcfg1"), Is.True);
    }

    [Test]
    public void RegisterView_Rv64_WritesAll64Bits()
    {
        _cpu.Registers.X5 = 0x1234_5678_9ABC_DEF0ul;
        Assert.That(GetX64(5), Is.EqualTo(0x1234_5678_9ABC_DEF0ul));
        _cpu.Registers.ProgramCounter = 0x1_0000_0000ul;
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x1_0000_0000ul));
    }

    [Test]
    public void RegisterWatch_OnPc_ReadsAll64Bits()
    {
        Assert.That(_cpu.Registers.TryBuildLiveAccessor("PC", out RegisterReadAccessor read, out int _), Is.True);
        _cpu.Registers.State.PC = 0x1_0000_0040ul;
        Assert.That(read(_cpu.Registers), Is.EqualTo(0x1_0000_0040ul));
    }

    private static uint EncCsr(uint funct3, uint rd, uint rs1, uint csr)
        => 0b1110011u | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (csr << 20);

    private void SetX64(int idx, ulong value) => Unsafe.Add(ref _cpu.Registers.State.X0, idx) = value;

    private ulong GetX64(int idx) => Unsafe.Add(ref _cpu.Registers.State.X0, idx);
}
