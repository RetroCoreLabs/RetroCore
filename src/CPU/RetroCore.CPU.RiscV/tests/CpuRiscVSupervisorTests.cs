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
/// S-mode and the Sv32/Sv39 MMU where the official si and "v" tests do not look: trap
/// delegation, SRET, TSR and TVM, the mip.SEIP rule, interrupt order, and the page-table walk.
/// </summary>
/// <remarks>
/// Rules from RISC-V ISA Manual release 20260120, Vol II: section 2.1.1.8 (medeleg and mideleg),
/// 2.1.1.9 (mip and mie), 2.1.3.2 (trap return), the Supervisor-Level ISA chapter, and
/// "Virtual Address Translation Process".
/// </remarks>
[TestFixture]
public class CpuRiscVSupervisorTests : CpuRiscVTestFixture
{
    // Physical layout in the 64 KiB test RAM. The code page is mapped at the same virtual address.
    private const uint Code = 0x40;
    private const uint MtvecBase = 0x1000;
    private const uint StvecBase = 0x1800;
    private const uint DataPage = 0x3000;
    private const uint OtherPage = 0x4000;
    private const uint RootTable = 0x8000;
    private const uint Level1Table = 0x9000;
    private const uint Level0Table = 0xA000;

    // Virtual addresses used by the paging tests.
    private const uint DataVa = 0x5000;
    private const uint MegapageVa = 0x0040_0000;

    // PTE flag bits (Vol II, "Sv32: Page-Based 32-bit Virtual-Memory Systems").
    private const uint V = 1 << 0, R = 1 << 1, W = 1 << 2, X = 1 << 3, U = 1 << 4, A = 1 << 6, D = 1 << 7;

    // Interrupt and exception codes.
    private const ulong Ssi = 1, Mti = 7, Sei = 9;
    private const int IllegalInstruction = 2, EcallFromU = 8, EcallFromS = 9;

    // Instruction words.
    private const uint Ecall = 0x00000073, Sret = 0x10200073, SfenceVma = 0x12000073, Nop = 0x00000013;

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        UseCpu(Xlen.Rv32);
    }

    // ── Trap delegation ──────────────────────────────────────────────

    [Test]
    public void Medeleg_AllOnes_ReadsBackTheCausesThisHartRaises()
    {
        // medeleg is WARL (Vol II "Machine Trap Delegation Registers"): bits 0-9, 12, 13 and 15
        // are the causes this hart raises; 11 (ecall from M) is read-only zero, and so is 18
        // (software check, Zicfilp/Zicfiss), which this hart does not implement. QEMU's hart
        // keeps 18; that is the one line of OpenSBI's report that differs.
        Csrs.Write(CSRFile.MEDELEG, ulong.MaxValue);
        Assert.That(Csrs.Read(CSRFile.MEDELEG), Is.EqualTo(0xB3FFul));
        Csrs.Write(CSRFile.MEDELEG, 1ul << 18);
        Assert.That(Csrs.Read(CSRFile.MEDELEG), Is.EqualTo(0ul), "bit 18 stays zero until software-check exceptions exist");
    }

    [Test]
    public void Ecall_FromU_Delegated_GoesToS()
    {
        Csrs.Write(CSRFile.MEDELEG, 1ul << EcallFromU);
        SetPriv(CpuStateRiscV.PRIV_U);
        Run(Ecall);
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo((ulong)EcallFromU), "scause");
        Assert.That(Csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)Code), "sepc");
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0ul), "M-mode saw nothing");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)StvecBase), "pc = stvec");
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_S));
        Assert.That(Csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_SPP, Is.EqualTo(0ul), "SPP = U");
    }

    [Test]
    public void Ecall_FromS_WithOnlyTheUBitDelegated_GoesToM_AndMppIsS()
    {
        Csrs.Write(CSRFile.MEDELEG, 1ul << EcallFromU);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Ecall);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)EcallFromS));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase));
        Assert.That((Csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_MPP) >> CSRFile.MSTATUS_MPP_SHIFT,
                    Is.EqualTo((ulong)CpuStateRiscV.PRIV_S), "MPP = S");
    }

    [Test]
    public void DelegatedException_InM_StaysInM()
    {
        Csrs.Write(CSRFile.MEDELEG, 1ul << IllegalInstruction);
        Run(0u);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)IllegalInstruction));
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo(0ul), "a trap never goes to a lower privilege");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase));
    }

    [Test]
    public void SupervisorTrap_SavesSieInSpie_AndClearsSie()
    {
        Csrs.Write(CSRFile.MEDELEG, 1ul << EcallFromS);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_SIE);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Ecall);
        ulong mstatus = Csrs.Read(CSRFile.MSTATUS);
        Assert.That(mstatus & CSRFile.MSTATUS_SIE, Is.EqualTo(0ul), "SIE cleared");
        Assert.That(mstatus & CSRFile.MSTATUS_SPIE, Is.Not.EqualTo(0ul), "SPIE = old SIE");
        Assert.That(mstatus & CSRFile.MSTATUS_SPP, Is.Not.EqualTo(0ul), "SPP = S");
    }

    // ── SRET, TSR, TVM ───────────────────────────────────────────────

    [Test]
    public void Sret_ReturnsToSpp_RestoresSie_AndResetsTheStack()
    {
        Csrs.Write(CSRFile.SEPC, 0x300);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_SPIE);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Sret);
        ulong mstatus = Csrs.Read(CSRFile.MSTATUS);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x300ul), "pc = sepc");
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_U), "SPP was U");
        Assert.That(mstatus & CSRFile.MSTATUS_SIE, Is.Not.EqualTo(0ul), "SIE = SPIE");
        Assert.That(mstatus & CSRFile.MSTATUS_SPIE, Is.Not.EqualTo(0ul), "SPIE = 1");
        Assert.That(mstatus & CSRFile.MSTATUS_SPP, Is.EqualTo(0ul), "SPP = U");
    }

    [Test]
    public void Sret_ClearsMprv()
    {
        Csrs.Write(CSRFile.SEPC, 0x300);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MPRV | CSRFile.MSTATUS_SPP);
        Run(Sret);
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_S));
        Assert.That(Csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_MPRV, Is.EqualTo(0ul));
    }

    [Test]
    public void Sret_InU_IsIllegal()
    {
        SetPriv(CpuStateRiscV.PRIV_U);
        Run(Sret);
        AssertMTrap(IllegalInstruction, Code, Sret);
    }

    [Test]
    public void Sret_InS_WithTsr_IsIllegal()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_TSR);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Sret);
        AssertMTrap(IllegalInstruction, Code, Sret);
    }

    [Test]
    public void Satp_InS_WithTvm_IsIllegal()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_TVM);
        SetPriv(CpuStateRiscV.PRIV_S);
        uint csrr = Csr(2, 5, 0, CSRFile.SATP);
        Run(csrr);
        AssertMTrap(IllegalInstruction, Code, csrr);
    }

    [Test]
    public void SfenceVma_InS_WithTvm_IsIllegal()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_TVM);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(SfenceVma);
        AssertMTrap(IllegalInstruction, Code, SfenceVma);
    }

    [Test]
    public void SfenceVma_InU_IsIllegal()
    {
        SetPriv(CpuStateRiscV.PRIV_U);
        Run(SfenceVma);
        AssertMTrap(IllegalInstruction, Code, SfenceVma);
    }

    [Test]
    public void Sstatus_IsAWindowOnMstatus()
    {
        Csrs.Write(CSRFile.SSTATUS, 0xFFFF_FFFF);
        ulong mstatus = Csrs.Read(CSRFile.MSTATUS);
        Assert.That(mstatus & CSRFile.MSTATUS_MIE, Is.EqualTo(0ul), "MIE is not in sstatus");
        Assert.That(mstatus & CSRFile.MSTATUS_TSR, Is.EqualTo(0ul), "TSR is not in sstatus");
        Assert.That(mstatus & CSRFile.MSTATUS_SIE, Is.Not.EqualTo(0ul));
        Assert.That(mstatus & CSRFile.MSTATUS_SUM, Is.Not.EqualTo(0ul));
        Assert.That(Csrs.Read(CSRFile.SSTATUS) & CSRFile.MSTATUS_MPP, Is.EqualTo(0ul), "MPP does not show in sstatus");
    }

    [Test]
    public void Mideleg_MachineInterruptBits_AreReadOnlyZero()
    {
        Csrs.Write(CSRFile.MIDELEG, 0xFFFF_FFFF);
        ulong mideleg = Csrs.Read(CSRFile.MIDELEG);
        Assert.That(mideleg & (CSRFile.MIP_MSIP | CSRFile.MIP_MTIP | CSRFile.MIP_MEIP), Is.EqualTo(0ul));
        Assert.That(mideleg & (CSRFile.MIP_SSIP | CSRFile.MIP_STIP | CSRFile.MIP_SEIP),
                    Is.EqualTo((ulong)(CSRFile.MIP_SSIP | CSRFile.MIP_STIP | CSRFile.MIP_SEIP)));
    }

    // ── mip.SEIP: the software bit ORed with the platform line ───────

    [Test]
    public void Seip_ReadsTheLine_ButARmwKeepsOnlyTheSoftwareBit()
    {
        Csrs.SetSupervisorExternalLine(true);
        SetX(6, CSRFile.MIP_SSIP);
        Run(Csr(2, 7, 0, CSRFile.MIP), Csr(2, 0, 6, CSRFile.MIP));   // csrr x7, mip; csrs mip, x6 (x6 = SSIP)
        Assert.That(GetX(7) & CSRFile.MIP_SEIP, Is.Not.EqualTo(0u), "the line shows in a read");
        Csrs.SetSupervisorExternalLine(false);
        ulong mip = Csrs.Read(CSRFile.MIP);
        Assert.That(mip & CSRFile.MIP_SEIP, Is.EqualTo(0ul), "csrs did not latch the line into the software bit");
        Assert.That(mip & CSRFile.MIP_SSIP, Is.Not.EqualTo(0ul), "csrs set SSIP");
    }

    [Test]
    public void Seip_SoftwareBit_StaysAfterTheLineDrops()
    {
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_SEIP);
        Csrs.SetSupervisorExternalLine(true);
        Csrs.SetSupervisorExternalLine(false);
        Assert.That(Csrs.Read(CSRFile.MIP) & CSRFile.MIP_SEIP, Is.Not.EqualTo(0ul));
    }

    // ── Interrupts ───────────────────────────────────────────────────

    [Test]
    public void MachineInterrupt_ComesBeforeSupervisorInterrupt()
    {
        Csrs.Write(CSRFile.MIDELEG, CSRFile.MIP_SEIP);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP | CSRFile.MIP_SEIP);
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_SEIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        SetPriv(CpuStateRiscV.PRIV_U);
        Run(Nop);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(InterruptBit() | Mti));
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M));
    }

    [Test]
    public void SupervisorExternal_ComesBeforeSupervisorSoftware()
    {
        Csrs.Write(CSRFile.MIDELEG, CSRFile.MIP_SSIP | CSRFile.MIP_SEIP);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_SSIP | CSRFile.MIP_SEIP);
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_SSIP | CSRFile.MIP_SEIP);
        SetPriv(CpuStateRiscV.PRIV_U);
        Run(Nop);
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo(InterruptBit() | Sei));
        Assert.That(Csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)Code), "sepc = the instruction not yet run");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)StvecBase));
    }

    [Test]
    public void DelegatedInterrupt_IsNeverTakenInM()
    {
        Csrs.Write(CSRFile.MIDELEG, CSRFile.MIP_SSIP);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_SSIP);
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_SSIP);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE | CSRFile.MSTATUS_SIE);
        Run(Nop);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)Code + 4), "the NOP ran");
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo(0ul));
    }

    [Test]
    public void DelegatedInterrupt_InS_WaitsForSie()
    {
        Csrs.Write(CSRFile.MIDELEG, CSRFile.MIP_SSIP);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_SSIP);
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_SSIP);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Nop);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)Code + 4), "SIE = 0: the NOP ran");

        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_SIE);
        Run(Nop);
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo(InterruptBit() | Ssi), "SIE = 1: taken");
    }

    [Test]
    public void UndelegatedInterrupt_InS_IsTakenEvenWithMieClear()
    {
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_SSIP);
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_SSIP);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Nop);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(InterruptBit() | Ssi));
    }

    // ── Sv32 ─────────────────────────────────────────────────────────

    [Test]
    public void Sv32_Load_WalksBothLevels()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(DataPage + 8, 0x12345678);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 8));
        Assert.That(GetX(7), Is.EqualTo(0x12345678u));
    }

    [Test]
    public void Sv32_Store_SetsAAndD_Load_SetsOnlyA()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W);
        MapSv32(DataVa + 0x1000, OtherPage, V | R | W);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        SetX(6, 0xAB);
        SetX(8, DataVa + 0x1000);
        Run(Sw(5, 6, 0), Lw(7, 8, 0));
        Assert.That(_bus.ReadMemory32(DataPage), Is.EqualTo(0xABu), "the store landed");
        Assert.That(LeafSv32(DataVa) & (A | D), Is.EqualTo(A | D), "store: A and D set");
        Assert.That(LeafSv32(DataVa + 0x1000) & (A | D), Is.EqualTo(A), "load: only A set");
    }

    // Svadu: with menvcfg.ADUE clear the hart behaves as Svade - a PTE whose A bit (or D bit,
    // for a store) is clear raises a page fault and the PTE is left as it was.
    [Test]
    public void Sv32_AdueClear_LoadWithAClear_IsALoadPageFault()
    {
        Sv32Setup();
        Csrs.Write(CSRFile.MENVCFGH, 0);
        MapSv32(DataVa, DataPage, V | R | W);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        AssertMTrap((int)ExceptionCause.LoadPageFault, Code, DataVa);
        Assert.That(LeafSv32(DataVa) & (A | D), Is.EqualTo(0u), "the PTE is unchanged");
    }

    [Test]
    public void Sv32_AdueClear_StoreWithDClear_IsAStorePageFault()
    {
        Sv32Setup();
        Csrs.Write(CSRFile.MENVCFGH, 0);
        MapSv32(DataVa, DataPage, V | R | W | A);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Sw(5, 6, 0));
        AssertMTrap((int)ExceptionCause.StorePageFault, Code, DataVa);
        Assert.That(LeafSv32(DataVa) & D, Is.EqualTo(0u), "D still clear");
    }

    [Test]
    public void Sv32_AdueClear_PteWithAAndDSet_StillWorks()
    {
        Sv32Setup();
        Csrs.Write(CSRFile.MENVCFGH, 0);
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        SetX(6, 0x5A);
        Run(Sw(5, 6, 0), Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(0x5Au));
    }

    [Test]
    public void Sv32_StoreToReadOnlyPage_IsAStorePageFault()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | A | D);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Sw(5, 6, 4));
        AssertMTrap((int)ExceptionCause.StorePageFault, Code, DataVa + 4);
    }

    [Test]
    public void Sv32_UnmappedPage_IsALoadPageFault_DelegatedToS()
    {
        Sv32Setup();
        Csrs.Write(CSRFile.MEDELEG, 1ul << (int)ExceptionCause.LoadPageFault);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo((ulong)ExceptionCause.LoadPageFault));
        Assert.That(Csrs.Read(CSRFile.STVAL), Is.EqualTo((ulong)DataVa), "stval = the virtual address");
        Assert.That(Csrs.Read(CSRFile.SEPC), Is.EqualTo((ulong)Code));
    }

    [Test]
    public void Sv32_UserPage_FromS_NeedsSum()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | U | A | D);
        _bus.WriteMemory32(DataPage, 0x77);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        AssertMTrap((int)ExceptionCause.LoadPageFault, Code, DataVa);

        UseCpu(Xlen.Rv32);
        Sv32Setup();
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_SUM);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(0x77u), "with SUM the load goes through");
    }

    [Test]
    public void Sv32_UserCodePage_FromS_IsAnInstructionPageFault_EvenWithSum()
    {
        Sv32Setup(codeFlags: V | R | X | U | A);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_SUM);
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Nop);
        AssertMTrap((int)ExceptionCause.InstructionPageFault, Code, Code);
    }

    [Test]
    public void Sv32_SupervisorPage_FromU_IsAPageFault()
    {
        Sv32Setup(codeFlags: V | R | X | U | A);
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        SetPriv(CpuStateRiscV.PRIV_U);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        AssertMTrap((int)ExceptionCause.LoadPageFault, Code, DataVa);
    }

    [Test]
    public void Sv32_ExecuteOnlyPage_LoadsOnlyWithMxr()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | X | A);
        _bus.WriteMemory32(DataPage, 0x99);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        AssertMTrap((int)ExceptionCause.LoadPageFault, Code, DataVa);

        UseCpu(Xlen.Rv32);
        Sv32Setup();
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MXR);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(0x99u), "MXR makes X readable");
    }

    [Test]
    public void Sv32_NonLeafWithABitSet_IsAPageFault()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(RootTable, ((Level0Table >> 12) << 10) | V | A);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Nop);
        AssertMTrap((int)ExceptionCause.InstructionPageFault, Code, Code);
    }

    [Test]
    public void Sv32_WriteWithoutRead_IsReserved_AndFaults()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | W | A | D);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Sw(5, 6, 0));
        AssertMTrap((int)ExceptionCause.StorePageFault, Code, DataVa);
    }

    [Test]
    public void Sv32_AlignedMegapage_Maps4MiB()
    {
        Sv32Setup();
        _bus.WriteMemory32(RootTable + 4, (0u << 10) | V | R | W | A | D);   // VA 4 MiB..8 MiB -> PA 0
        _bus.WriteMemory32(DataPage + 0x10, 0x4242);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, MegapageVa + DataPage);
        Run(Lw(7, 5, 0x10));
        Assert.That(GetX(7), Is.EqualTo(0x4242u));
    }

    [Test]
    public void Sv32_MisalignedMegapage_IsAPageFault()
    {
        Sv32Setup();
        _bus.WriteMemory32(RootTable + 4, (1u << 10) | V | R | W | A | D);   // PPN 1: not 4 MiB aligned
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, MegapageVa);
        Run(Lw(7, 5, 0));
        AssertMTrap((int)ExceptionCause.LoadPageFault, Code, MegapageVa);
    }

    [Test]
    public void Sv32_SfenceVma_PicksUpAChangedPte()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(DataPage, 1);
        _bus.WriteMemory32(OtherPage, 2);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(1u));

        MapSv32(DataVa, OtherPage, V | R | W | A | D);
        Run(SfenceVma, Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(2u), "after SFENCE.VMA the new PTE is used");
    }

    // SFENCE.VMA with rs1 naming an address orders the leaf PTE for that address only (Vol II,
    // "Supervisor Memory-Management Fence Instruction"); the hart then forgets just that page.
    [Test]
    public void Sv32_SfenceVmaOfTheAddress_PicksUpItsChangedPte()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(DataPage, 1);
        _bus.WriteMemory32(OtherPage, 2);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(1u));

        MapSv32(DataVa, OtherPage, V | R | W | A | D);
        Run(SfenceVma | (5u << 15), Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(2u), "after SFENCE.VMA of the address the new PTE is used");
    }

    // The leaf PTE for an address inside a megapage is the megapage's, and the hart caches a
    // megapage one 4 KiB piece at a time: a fence naming one address in it must also drop the
    // pieces cached for the megapage's other addresses.
    [Test]
    public void Sv32_SfenceVmaOfOneAddressInAMegapage_DropsTheWholeMegapage()
    {
        Sv32Setup();
        _bus.WriteMemory32(RootTable + 4, (0u << 10) | V | R | W | A | D);   // VA 4 MiB..8 MiB -> PA 0
        _bus.WriteMemory32(DataPage, 1);
        _bus.WriteMemory32(OtherPage, 2);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, MegapageVa + DataPage);
        SetX(6, MegapageVa + OtherPage);
        Run(Lw(7, 5, 0), Lw(8, 6, 0));
        Assert.That(GetX(7), Is.EqualTo(1u));
        Assert.That(GetX(8), Is.EqualTo(2u));

        // Split the megapage: a level-0 table that maps both addresses to DataPage.
        const uint splitTable = 0xD000;
        _bus.WriteMemory32(splitTable + ((DataPage >> 12) & 0x3FF) * 4, ((DataPage >> 12) << 10) | V | R | W | A | D);
        _bus.WriteMemory32(splitTable + ((OtherPage >> 12) & 0x3FF) * 4, ((DataPage >> 12) << 10) | V | R | W | A | D);
        _bus.WriteMemory32(RootTable + 4, ((splitTable >> 12) << 10) | V);
        Run(SfenceVma | (5u << 15), Lw(8, 6, 0));
        Assert.That(GetX(8), Is.EqualTo(1u), "the other piece of the megapage was still used after the fence");
    }

    [Test]
    public void Sv32_SatpWrite_PicksUpANewTable()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(DataPage, 1);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(1u));

        // A second root at 0xB000 that shares the code mapping but maps DataVa elsewhere.
        const uint secondRoot = 0xB000, secondLevel0 = 0xC000;
        _bus.WriteMemory32(secondRoot, ((secondLevel0 >> 12) << 10) | V);
        _bus.WriteMemory32(secondLevel0, _bus.ReadMemory32(Level0Table));
        _bus.WriteMemory32(secondLevel0 + 5 * 4, ((OtherPage >> 12) << 10) | V | R | W | A | D);
        _bus.WriteMemory32(OtherPage, 2);
        Csrs.Write(CSRFile.SATP, (1ul << 31) | (secondRoot >> 12));
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(2u), "a satp write empties the translation cache");
    }

    // The hart remembers the page it last fetched from (TranslationCache.FetchTag). These check
    // it is forgotten whenever its answer can change: SFENCE.VMA, a PMP write, another privilege.
    [Test]
    public void Sv32_Fetch_AfterSfenceVma_FollowsAChangedCodePte()
    {
        Sv32Setup();
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Nop);
        _bus.WriteMemory32(OtherPage + Code + 4, EncI(0x13, 7, 0, 0, 5));   // addi x7, x0, 5
        MapSv32(0, OtherPage, V | R | X | A);
        Run(SfenceVma, Nop);
        Assert.That(GetX(7), Is.EqualTo(5u), "the fetch after SFENCE.VMA comes from the new page");
    }

    [Test]
    public void Sv32_Fetch_AfterAPmpWrite_ChecksTheCodePageAgain()
    {
        Sv32Setup();
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Nop);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)Code + 4), "the first fetch ran");

        Csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W));
        Run(Nop);
        AssertMTrap((int)ExceptionCause.InstructionAccessFault, Code, Code);
    }

    [Test]
    public void Sv32_Fetch_FromU_AfterS_ChecksThePteAgain()
    {
        Sv32Setup();
        SetPriv(CpuStateRiscV.PRIV_S);
        Run(Nop);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)Code + 4), "S runs its own page");

        SetPriv(CpuStateRiscV.PRIV_U);
        Run(Nop);
        AssertMTrap((int)ExceptionCause.InstructionPageFault, Code, Code);
    }

    [Test]
    public void Sv32_MachineMode_IsNotTranslated_UnlessMprv()
    {
        Sv32Setup();
        MapSv32(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(DataVa, 0x11);
        _bus.WriteMemory32(DataPage, 0x22);
        SetX(5, DataVa);
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(0x11u), "M-mode: physical");

        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MPRV | (1ul << CSRFile.MSTATUS_MPP_SHIFT));
        Run(Lw(7, 5, 0));
        Assert.That(GetX(7), Is.EqualTo(0x22u), "MPRV with MPP = S: translated");
    }

    [Test]
    public void Satp_Rv32_KeepsOnlyBareOrSv32()
    {
        Csrs.Write(CSRFile.SATP, (1ul << 31) | 0x12345);
        Assert.That(Csrs.Read(CSRFile.SATP), Is.EqualTo((1ul << 31) | 0x12345));
        Assert.That(Csrs.PagingMode, Is.EqualTo(CSRFile.SATP_MODE_SV32));
    }

    // ── Sv39 ─────────────────────────────────────────────────────────

    [Test]
    public void Sv39_Load_WalksThreeLevels()
    {
        Sv39Setup();
        MapSv39(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(DataPage + 16, 0xCAFE);
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Ld(7, 5, 16));
        Assert.That(GetX(7), Is.EqualTo(0xCAFEu));
    }

    [Test]
    public void Sv39_NonCanonicalAddress_IsAPageFault()
    {
        Sv39Setup();
        SetPriv(CpuStateRiscV.PRIV_S);
        ulong va = 1ul << 39;   // bit 39 set, bit 38 clear
        SetX64(5, va);
        Run(Ld(7, 5, 0));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)ExceptionCause.LoadPageFault));
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo(va));
    }

    [Test]
    public void Sv39_ReservedHighPteBits_AreAPageFault()
    {
        Sv39Setup();
        MapSv39(DataVa, DataPage, V | R | W | A | D);
        _bus.WriteMemory32(Level0Table + 5 * 8 + 4, 1u << (60 - 32));   // bit 60 of the leaf
        SetPriv(CpuStateRiscV.PRIV_S);
        SetX(5, DataVa);
        Run(Ld(7, 5, 0));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)ExceptionCause.LoadPageFault));
    }

    [Test]
    public void Satp_Rv64_IgnoresAnUnsupportedMode()
    {
        UseCpu(Xlen.Rv64);
        Csrs.Write(CSRFile.SATP, (9ul << 60) | 0x10);   // Sv48
        Assert.That(Csrs.Read(CSRFile.SATP), Is.EqualTo(0ul), "the write is ignored");
        Assert.That(Csrs.PagingMode, Is.EqualTo((byte)0));
    }

    // ── Debugger register view ───────────────────────────────────────

    [Test]
    public void RegisterView_SupervisorCsrs_WriteThrough()
    {
        _cpu.Registers.SAtp = (1ul << 31) | 0x8;
        _cpu.Registers.MEDeleg = 1ul << EcallFromU;
        Assert.That(Csrs.Read(CSRFile.SATP), Is.EqualTo((1ul << 31) | 0x8));
        Assert.That(_cpu.Registers.MEDeleg, Is.EqualTo(1ul << EcallFromU));
    }

    [Test]
    public void RegisterView_WithoutS_ReadsZero_AndIgnoresWrites()
    {
        _cpu = new CpuRiscV(_bus, Xlen.Rv32, IsaExtensions.M);
        _cpu.Reset();
        Assert.DoesNotThrow(() => _cpu.Registers.SAtp = 0x8000_0001ul);
        Assert.That(_cpu.Registers.SAtp, Is.EqualTo(0ul));
        Assert.That(_cpu.Registers.SStatus, Is.EqualTo(0ul));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // M, S and U with PMP entry 0 opening the whole address space to S and U, as an M-mode
    // kernel must: with PMP entries present and none matching, S and U accesses fail.
    private void UseCpu(Xlen xlen)
    {
        _cpu = new CpuRiscV(_bus, xlen, IsaExtensions.M | IsaExtensions.S);
        _cpu.Reset();
        Csrs.Write(CSRFile.MTVEC, MtvecBase);
        Csrs.Write(CSRFile.STVEC, StvecBase);
        Csrs.Write(CSRFile.PMPADDR0, xlen == Xlen.Rv32 ? 0xFFFF_FFFFul : 0x003F_FFFF_FFFF_FFFFul);
        Csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
    }

    private void SetPriv(byte priv) => _cpu.Registers.State.PrivMode = priv;

    private unsafe void SetX64(int idx, ulong value) => Unsafe.Add(ref _cpu.Registers.State.X0, idx) = value;

    private ulong InterruptBit() => Csrs.Xlen == Xlen.Rv32 ? 1ul << 31 : 1ul << 63;

    // Root at RootTable, its entry 0 pointing at Level0Table, and the code page (VA 0) mapped to PA 0.
    private void Sv32Setup(uint codeFlags = V | R | X | A)
    {
        _bus.WriteMemory32(RootTable, ((Level0Table >> 12) << 10) | V);
        _bus.WriteMemory32(Level0Table, codeFlags);
        Csrs.Write(CSRFile.SATP, (1ul << 31) | (RootTable >> 12));
    }

    private void MapSv32(uint va, uint pa, uint flags)
        => _bus.WriteMemory32(Level0Table + ((va >> 12) & 0x3FF) * 4, ((pa >> 12) << 10) | flags);

    private uint LeafSv32(uint va) => _bus.ReadMemory32(Level0Table + ((va >> 12) & 0x3FF) * 4);

    // RV64 with root -> Level1Table -> Level0Table for the bottom 2 MiB, and the code page mapped to PA 0.
    private void Sv39Setup()
    {
        UseCpu(Xlen.Rv64);
        _bus.WriteMemory32(RootTable, ((Level1Table >> 12) << 10) | V);
        _bus.WriteMemory32(Level1Table, ((Level0Table >> 12) << 10) | V);
        _bus.WriteMemory32(Level0Table, V | R | X | A);
        Csrs.Write(CSRFile.SATP, (8ul << 60) | (RootTable >> 12));
    }

    // The low word of the 8-byte PTE; the high word stays 0 for these small addresses.
    private void MapSv39(uint va, uint pa, uint flags)
        => _bus.WriteMemory32(Level0Table + ((va >> 12) & 0x1FF) * 8, ((pa >> 12) << 10) | flags);

    private static uint Lw(uint rd, uint rs1, int imm) => EncI(0x03, rd, 2, rs1, imm);

    private static uint Ld(uint rd, uint rs1, int imm) => EncI(0x03, rd, 3, rs1, imm);

    private static uint Sw(uint rs1, uint rs2, int imm) => EncS(0x23, 2, rs1, rs2, imm);

    // A Zicsr instruction: csr rs1 funct3 rd 1110011.
    private static uint Csr(uint funct3, uint rd, uint rs1, int csr) => EncI(0x73, rd, funct3, rs1, csr);

    // Writes the words at Code and runs them; a trap ends the run early.
    private void Run(params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) _bus.WriteMemory32(Code + (uint)(i * 4), words[i]);
        _cpu.Registers.State.PC = Code;
        for (int i = 0; i < words.Length; i++)
        {
            ulong before = _cpu.Registers.State.TrapCount;
            _cpu.ExecuteOne();
            if (_cpu.Registers.State.TrapCount != before) return;
        }
    }

    private void AssertMTrap(int cause, uint mepc, ulong mtval)
    {
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)cause), "mcause");
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)mepc), "mepc");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo(mtval), "mtval");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase), "pc = mtvec");
    }
}
