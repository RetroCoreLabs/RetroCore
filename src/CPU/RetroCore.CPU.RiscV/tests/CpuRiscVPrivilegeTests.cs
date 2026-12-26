//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Traps, the CSR file, counters, interrupts and WFI, each test against one spec rule.
/// </summary>
/// <remarks>
/// Rules are from the RISC-V ISA Manual release 20260120. Defect numbers B1-B10 are the
/// ones in section 3 of the RISC-V plan.
/// </remarks>
[TestFixture]
public class CpuRiscVPrivilegeTests : CpuRiscVTestFixture
{
    private RetroCore.SystemBus.SystemBus _physical = null!;

    private const uint MtvecBase = 0x800;
    private const uint Code = 0x40;          // non-zero, so a wrong mepc cannot read as 0
    private const uint NOP = 0x00000013;     // ADDI x0, x0, 0
    private const uint ECALL = 0x00000073;
    private const uint MRET = 0x30200073;
    private const uint WFI = 0x10500073;

    public override void SetUp()
    {
        base.SetUp();
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, MtvecBase);
    }

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    // ── B1: mepc is the trapping instruction ─────────────────────────

    [Test]
    public void IllegalInstruction_MepcIsTheInstruction()
    {
        // Vol II 2.1.1.14: mepc is written with the address of the instruction that encountered the exception.
        Run(Code, 0x0000007Fu);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, 0x0000007Fu);
    }

    // Misaligned loads and stores are done in hardware (decided 2026-10-26), so they trap only
    // when a part of the access faults. Vol II mtval: it holds "the virtual address of the
    // portion of the access that caused the fault".

    [Test]
    public void MisalignedLoad_FaultOnALaterByte_MepcIsTheLoad_MtvalIsThatByte()
    {
        FaultingTranslator t = AttachTranslator();
        t.FaultKind = AccessKind.Read;
        t.FaultAddress = 0x303;                                            // third byte of 0x301..0x304
        _physical.WritePhysical32(Code, 0, EncI(0x03, 6, 0b010, 5, 0));   // LW x6, 0(x5)
        SetX(5, 0x301);
        SetX(6, 0x1234);

        _cpu.Registers.State.PC = Code;
        _cpu.ExecuteOne();

        AssertTrap(ExceptionCause.LoadAccessFault, Code, 0x303);
        Assert.That(GetX(6), Is.EqualTo(0x1234u), "rd unchanged");
    }

    [Test]
    public void MisalignedStore_FaultOnALaterByte_MepcIsTheStore_NothingWritten()
    {
        FaultingTranslator t = AttachTranslator();
        t.FaultKind = AccessKind.Write;
        t.FaultAddress = 0x305;                                            // last byte of 0x302..0x305
        _physical.WritePhysical32(Code, 0, EncS(0x23, 0b010, 5, 6, 0));   // SW x6, 0(x5)
        _physical.WritePhysical32(0x300, 0, 0x11111111);
        _physical.WritePhysical32(0x304, 0, 0x22222222);
        SetX(5, 0x302);
        SetX(6, 0xAABBCCDD);

        _cpu.Registers.State.PC = Code;
        _cpu.ExecuteOne();

        AssertTrap(ExceptionCause.StoreAccessFault, Code, 0x305);
        Assert.That(_physical.ReadPhysical32(0x300, 0), Is.EqualTo(0x11111111u), "no byte written");
        Assert.That(_physical.ReadPhysical32(0x304, 0), Is.EqualTo(0x22222222u), "no byte written");
    }

    [Test]
    public void MisalignedLoadAndStore_ThroughATranslator_Work()
    {
        AttachTranslator();
        _physical.WritePhysical32(Code, 0, EncS(0x23, 0b010, 5, 6, 0));       // SW x6, 0(x5)
        _physical.WritePhysical32(Code + 4, 0, EncI(0x03, 7, 0b010, 5, 0));   // LW x7, 0(x5)
        SetX(5, 0x303);
        SetX(6, 0xAABBCCDD);

        _cpu.Registers.State.PC = Code;
        _cpu.ExecuteOne();
        _cpu.ExecuteOne();

        Assert.That(_physical.ReadPhysical32(0x300, 0), Is.EqualTo(0xDD000000u));
        Assert.That(_physical.ReadPhysical32(0x304, 0), Is.EqualTo(0x00AABBCCu));
        Assert.That(GetX(7), Is.EqualTo(0xAABBCCDDu));
        Assert.That(Csrs.Minstret, Is.EqualTo(2ul), "both retired, no trap");
    }

    [Test]
    public void BranchToMisalignedTarget_MepcIsTheBranch_RdOfJalUnchanged()
    {
        // JAL x1, +2: the target is not 4-byte aligned, so the jump raises and x1 is not written.
        SetX(1, 0x5555);
        Run(Code, EncJ(0x6F, 1, 2));
        AssertTrap(ExceptionCause.InstructionAddressMisaligned, Code, Code + 2);
        Assert.That(GetX(1), Is.EqualTo(0x5555u));
    }

    [Test]
    public void Ecall_MepcIsTheEcall_AndItDoesNotRetire()
    {
        // Vol II 2.1.3.1: mepc is the ECALL itself; ECALL does not retire, so minstret does not count it.
        Run(Code, ECALL);
        AssertTrap(ExceptionCause.EnvironmentCallFromMMode, Code, 0);
        Assert.That(Csrs.Minstret, Is.EqualTo(0ul));
        Assert.That(Csrs.Mcycle, Is.EqualTo(1ul), "the cycle still passed");
    }

    // ── B2 / B3: faults through a translator ─────────────────────────

    [Test]
    public void FetchFault_ExecutesNothing_OneTrapOnly()
    {
        FaultingTranslator t = AttachTranslator();
        t.FaultKind = AccessKind.InstructionFetch;
        t.FaultAddress = Code;
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;

        _cpu.Registers.State.PC = Code;
        _cpu.ExecuteOne();

        AssertTrap(ExceptionCause.InstructionAccessFault, Code, Code);
        Assert.That(Csrs.Mstatus & CSRFile.MSTATUS_MPP, Is.EqualTo(0u),
            "MPP holds U: a second trap from running the 0 word would have stored M");
        Assert.That(Csrs.Minstret, Is.EqualTo(0ul));
    }

    [Test]
    public void LoadAccessFault_LeavesRdUnchanged()
    {
        FaultingTranslator t = AttachTranslator();
        t.FaultKind = AccessKind.Read;
        t.FaultAddress = 0x300;
        _physical.WritePhysical32(Code, 0, EncI(0x03, 6, 0b010, 5, 0));   // LW x6, 0(x5)
        SetX(5, 0x300);
        SetX(6, 0xABCD);

        _cpu.Registers.State.PC = Code;
        _cpu.ExecuteOne();

        AssertTrap(ExceptionCause.LoadAccessFault, Code, 0x300);
        Assert.That(GetX(6), Is.EqualTo(0xABCDu));
    }

    [Test]
    public void Mprv_LoadsUseMppPrivilege_FetchesDoNot()
    {
        // Vol II 2.1.1.6.4: with MPRV = 1 loads and stores run at the privilege in MPP.
        FaultingTranslator t = AttachTranslator();
        _physical.WritePhysical32(Code, 0, EncI(0x03, 6, 0b010, 5, 0));
        SetX(5, 0x300);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MPRV);   // MPP = U

        _cpu.Registers.State.PC = Code;
        _cpu.ExecuteOne();

        Assert.That(t.LastFetchPriv, Is.EqualTo((int)CpuStateRiscV.PRIV_M));
        Assert.That(t.LastDataPriv, Is.EqualTo((int)CpuStateRiscV.PRIV_U));
    }

    // ── B5: CSRs that do not exist, read-only CSRs ───────────────────

    [TestCase(0x302u)]   // medeleg: no S-mode, so it does not exist (Vol II 2.1.1.8)
    [TestCase(0x180u)]   // satp: no S-mode
    [TestCase(0x7B0u)]   // dcsr: debug mode only
    [TestCase(0xC01u)]   // time: no platform timer is attached
    [TestCase(0x001u)]   // fflags: no F
    [TestCase(0x5C0u)]   // reserved
    public void Csrr_OfCsrThatDoesNotExist_IsIllegal(uint csr)
    {
        SetX(6, 0x77);
        uint ir = EncCsr(0b010, 6, 0, csr);
        Run(Code, ir);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, ir);
        Assert.That(GetX(6), Is.EqualTo(0x77u));
    }

    [Test]
    public void Csrrw_ToReadOnlyCsr_IsIllegal()
    {
        uint ir = EncCsr(0b001, 0, 5, CSRFile.MHARTID);
        Run(Code, ir);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, ir);
    }

    [Test]
    public void Csrrs_ReadOnlyCsr_WithX0_IsLegal()
    {
        // Zicsr: rs1 = x0 means no write, so no illegal-instruction on a read-only CSR.
        SetX(6, 0x77);
        Run(Code, EncCsr(0b010, 6, 0, CSRFile.MHARTID));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
        Assert.That(GetX(6), Is.EqualTo(0u));
    }

    [Test]
    public void Csrrs_ReadOnlyCsr_WithRegisterHoldingZero_IsIllegal()
    {
        // Zicsr: any rs1 other than x0 is a write, even when the register holds 0.
        SetX(5, 0);
        uint ir = EncCsr(0b010, 6, 5, CSRFile.MHARTID);
        Run(Code, ir);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, ir);
    }

    [Test]
    public void Csrrci_ReadOnlyCsr_WithZeroImmediate_IsLegal()
    {
        Run(Code, EncCsr(0b111, 6, 0, CSRFile.MVENDORID));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    [Test]
    public void PmpCsrs_KeepWhatIsWritten()
    {
        // 64 PMP entries, four-byte grain: every pmpaddr bit is stored (Vol II 2.1.7.1).
        // The last CSR of each kind, so the whole range is shown to exist. Full rules: CpuRiscVPmpTests.
        SetX(5, 0xFFFFFFFF);
        SetX(8, 0x0F000000);   // entry 63: TOR, X, W, R
        Run(Code,
            EncCsr(0b001, 6, 5, CSRFile.PMPADDR0 + 63), EncCsr(0b010, 7, 0, CSRFile.PMPADDR0 + 63),
            EncCsr(0b001, 0, 8, CSRFile.PMPCFG0 + 15), EncCsr(0b010, 9, 0, CSRFile.PMPCFG0 + 15));
        Assert.That(GetX(7), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(GetX(9), Is.EqualTo(0x0F000000u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 16)));
    }

    // ── B6: WARL fields ──────────────────────────────────────────────

    [TestCase(0b00u, 0b00u)]
    [TestCase(0b01u, 0b00u)]   // S is not implemented
    [TestCase(0b10u, 0b11u)]   // reserved
    [TestCase(0b11u, 0b11u)]
    public void Mstatus_MppHoldsOnlyUOrM(uint written, uint readBack)
    {
        // Vol II 2.1.1.6.1: MPP holds only implemented modes.
        Csrs.Write(CSRFile.MSTATUS, written << CSRFile.MSTATUS_MPP_SHIFT);
        Assert.That((Csrs.Read(CSRFile.MSTATUS) & CSRFile.MSTATUS_MPP) >> CSRFile.MSTATUS_MPP_SHIFT, Is.EqualTo(readBack));
    }

    [Test]
    public void Mstatus_FieldsThatDoNotExist_ReadZero()
    {
        Csrs.Write(CSRFile.MSTATUS, 0xFFFFFFFF);
        uint expected = CSRFile.MSTATUS_MIE | CSRFile.MSTATUS_MPIE | CSRFile.MSTATUS_MPP
                      | CSRFile.MSTATUS_MPRV | CSRFile.MSTATUS_TW;
        Assert.That(Csrs.Read(CSRFile.MSTATUS), Is.EqualTo(expected));
    }

    [Test]
    public void Mepc_LowTwoBitsReadZero()
    {
        // Vol II 2.1.1.14: with IALIGN = 32, mepc[1:0] are always zero.
        SetX(5, 0x1003);
        Run(Code, EncCsr(0b001, 0, 5, CSRFile.MEPC));
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(0x1000u));
    }

    [Test]
    public void Mip_MachineBitsAreReadOnlyToSoftware()
    {
        // Vol II 2.1.1.9: MEIP, MTIP and MSIP are read-only in mip.
        SetX(5, 0xFFFFFFFF);
        Run(Code, EncCsr(0b001, 0, 5, CSRFile.MIP));
        Assert.That(Csrs.Read(CSRFile.MIP), Is.EqualTo(0u));
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Assert.That(Csrs.Read(CSRFile.MIP), Is.EqualTo(CSRFile.MIP_MTIP));
    }

    [Test]
    public void Mie_OnlyMachineEnablesAreWritable()
    {
        Csrs.Write(CSRFile.MIE, 0xFFFFFFFF);
        Assert.That(Csrs.Read(CSRFile.MIE), Is.EqualTo(CSRFile.MIP_MSIP | CSRFile.MIP_MTIP | CSRFile.MIP_MEIP));
    }

    [Test]
    public void Misa_WritesAreIgnored()
    {
        ulong misa = Csrs.Read(CSRFile.MISA);
        SetX(5, 0);
        Run(Code, EncCsr(0b001, 0, 5, CSRFile.MISA));
        Assert.That(Csrs.Read(CSRFile.MISA), Is.EqualTo(misa));
    }

    [TestCase(0x1000u, 0x1000u)]
    [TestCase(0x1001u, 0x1001u)]
    [TestCase(0x1002u, 0x1000u)]   // MODE 2 reserved
    [TestCase(0x1003u, 0x1001u)]   // MODE 3 reserved
    public void Mtvec_ModeHoldsOnlyDirectOrVectored(uint written, uint readBack)
    {
        Csrs.Write(CSRFile.MTVEC, written);
        Assert.That(Csrs.Read(CSRFile.MTVEC), Is.EqualTo(readBack));
    }

    // ── B7: counters ─────────────────────────────────────────────────

    [Test]
    public void Minstret_CountsRetiredInstructions_AndCsrReadSeesTheValueBefore()
    {
        // Zicsr: a CSR read returns the value from before the instruction.
        Run(Code, NOP, NOP, NOP, EncCsr(0b010, 6, 0, CSRFile.INSTRET));
        Assert.That(GetX(6), Is.EqualTo(3u));
        Assert.That(Csrs.Minstret, Is.EqualTo(4ul));
        Assert.That(Csrs.Mcycle, Is.EqualTo(4ul));
    }

    [Test]
    public void Minstret_ExplicitWrite_IsWhatTheNextInstructionReads()
    {
        // Zicsr: "a value written to instret by one instruction will be the value read by the following instruction".
        SetX(5, 100);
        Run(Code, EncCsr(0b001, 0, 5, CSRFile.MINSTRET), EncCsr(0b010, 6, 0, CSRFile.MINSTRET));
        Assert.That(GetX(6), Is.EqualTo(100u));
    }

    [Test]
    public void Mcycle_ExplicitWrite_ReplacesItsOwnCount()
    {
        SetX(5, 500);
        Run(Code, EncCsr(0b001, 0, 5, CSRFile.MCYCLE), EncCsr(0b010, 6, 0, CSRFile.CYCLE));
        Assert.That(GetX(6), Is.EqualTo(500u));
    }

    [Test]
    public void Counters_HighHalves_ReadBits63To32()
    {
        Csrs.Mcycle = 0x0000_0002_FFFF_FFFFul;
        Csrs.Minstret = 0x0000_0007_0000_0000ul;
        Run(Code, NOP, EncCsr(0b010, 6, 0, CSRFile.CYCLEH), EncCsr(0b010, 7, 0, CSRFile.INSTRETH));
        Assert.That(GetX(6), Is.EqualTo(3u), "the NOP carried the low half into the high half");
        Assert.That(GetX(7), Is.EqualTo(7u));
    }

    [Test]
    public void Mcountinhibit_StopsCounting()
    {
        // Vol II 2.1.1.12: IR stops minstret, CY stops mcycle.
        SetX(5, 0b101);
        Run(Code, EncCsr(0b001, 0, 5, CSRFile.MCOUNTINHIBIT), NOP, NOP);
        ulong cycle = Csrs.Mcycle;
        ulong instret = Csrs.Minstret;
        Step(1);   // one more NOP past the program
        Assert.That(Csrs.Mcycle, Is.EqualTo(cycle));
        Assert.That(Csrs.Minstret, Is.EqualTo(instret));
    }

    // ── B8: interrupt enable below M ─────────────────────────────────

    [Test]
    public void Interrupt_TakenInUMode_EvenWithMieClear()
    {
        // Vol II 2.1.1.9: (a) the hart is in M with MIE set, OR below M.
        Csrs.Write(CSRFile.MSTATUS, 0);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;
        Run(Code, NOP);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0x80000007u));
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(Code), "mepc is the instruction that did not run");
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M));
    }

    [Test]
    public void Interrupt_InMMode_WaitsForMie()
    {
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Run(Code, NOP);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    [Test]
    public void Interrupts_PriorityIsExternalThenSoftwareThenTimer()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MSIP | CSRFile.MIP_MTIP | CSRFile.MIP_MEIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MSIP | CSRFile.MIP_MTIP);
        Run(Code, NOP);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(0x80000003u));
    }

    [Test]
    public void Interrupt_VectoredMode_JumpsToBasePlusFourTimesCause()
    {
        Csrs.Write(CSRFile.MTVEC, MtvecBase | 1);
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Run(Code, NOP);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(MtvecBase + 0x1C)));
    }

    // ── B9: misa ─────────────────────────────────────────────────────

    [Test]
    public void Misa_ReportsRv32_IAndU()
    {
        ulong misa = Csrs.Read(CSRFile.MISA);
        Assert.That(misa >> 30, Is.EqualTo(1u), "MXL = 1: RV32");
        Assert.That(misa & (1u << ('I' - 'A')), Is.Not.EqualTo(0u));
        Assert.That(misa & (1u << ('U' - 'A')), Is.Not.EqualTo(0u), "U-mode exists");
        Assert.That(misa & (1u << ('S' - 'A')), Is.EqualTo(0u), "S-mode does not");
    }

    // ── B10: privilege ───────────────────────────────────────────────

    [Test]
    public void UMode_MachineCsrAccess_IsIllegal()
    {
        // Address bits 9:8 = 11: M-mode only.
        EnterUMode();
        uint ir = EncCsr(0b001, 0, 5, CSRFile.MTVEC);
        Run(Code, ir);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, ir);
        Assert.That(Csrs.Read(CSRFile.MTVEC), Is.EqualTo(MtvecBase), "mtvec not written by U-mode");
        Assert.That(Csrs.Mstatus & CSRFile.MSTATUS_MPP, Is.EqualTo(0u), "the trap came from U");
    }

    [Test]
    public void UMode_Mret_IsIllegal()
    {
        // Vol II 2.1.3.2: xRET in a mode below x raises illegal instruction.
        EnterUMode();
        Csrs.Write(CSRFile.MEPC, 0x2000);
        Run(Code, MRET);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, MRET);
    }

    [Test]
    public void UMode_CycleRead_NeedsMcounterenBit()
    {
        // Vol II 2.1.1.11: a clear mcounteren bit makes the U-mode read illegal.
        EnterUMode();
        uint ir = EncCsr(0b010, 6, 0, CSRFile.CYCLE);
        Run(Code, ir);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, ir);

        Csrs.Write(CSRFile.MCOUNTEREN, 0b001);
        EnterUMode();
        Run(Code, ir);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
    }

    [Test]
    public void UMode_Ecall_IsCause8()
    {
        EnterUMode();
        Run(Code, ECALL);
        AssertTrap(ExceptionCause.EnvironmentCallFromUMode, Code, 0);
    }

    [Test]
    public void Mret_ToU_ClearsMprv_AndLeavesMppU_MpieSet()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MPRV);   // MPP = U, MPIE = 0
        Csrs.Write(CSRFile.MEPC, 0x2000);
        Run(Code, MRET);
        ulong mstatus = Csrs.Read(CSRFile.MSTATUS);
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_U));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(0x2000ul));
        Assert.That(mstatus & CSRFile.MSTATUS_MPRV, Is.EqualTo(0u));
        Assert.That(mstatus & CSRFile.MSTATUS_MPIE, Is.Not.EqualTo(0u));
        Assert.That(mstatus & CSRFile.MSTATUS_MIE, Is.EqualTo(0u), "MIE takes the old MPIE (0)");
    }

    [Test]
    public void Trap_SavesMieInMpie_AndClearsMie()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        Run(Code, ECALL);
        ulong mstatus = Csrs.Read(CSRFile.MSTATUS);
        Assert.That(mstatus & CSRFile.MSTATUS_MIE, Is.EqualTo(0u));
        Assert.That(mstatus & CSRFile.MSTATUS_MPIE, Is.Not.EqualTo(0u));
        Assert.That(mstatus & CSRFile.MSTATUS_MPP, Is.EqualTo(CSRFile.MSTATUS_MPP), "came from M");
    }

    // ── WFI ──────────────────────────────────────────────────────────

    [Test]
    public void Wfi_StallsUntilAnEnabledInterruptIsPending()
    {
        Run(Code, WFI);
        Assert.That(_cpu.Registers.State.stopMode, Is.EqualTo(StopMode.WAIT));
        Step(3);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)), "nothing runs while waiting");

        // Pending but not enabled in mie: still waiting.
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Step(1);
        Assert.That(_cpu.Registers.State.stopMode, Is.EqualTo(StopMode.WAIT));
    }

    [Test]
    public void Wfi_WakesWithMieClear_AndContinuesAfterWfi()
    {
        // Vol II 2.1.3.3: WFI resumes on a locally enabled interrupt whatever MIE says; no trap is taken.
        Run(Code, WFI);
        _bus.WriteMemory32(Code + 4, NOP);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Step(1);
        Assert.That(_cpu.Registers.State.stopMode, Is.EqualTo(StopMode.NONE));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 8)));
    }

    [Test]
    public void Wfi_WakeWithMieSet_TrapsWithMepcAfterWfi()
    {
        // Vol II 2.1.3.3: the interrupt trap is taken on the following instruction, mepc = pc + 4.
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        Run(Code, WFI);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Step(1);
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase));
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(Code + 4));
    }

    [Test]
    public void Wfi_InUModeWithTw_IsIllegal()
    {
        Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_TW);
        EnterUMode();
        Run(Code, WFI);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, WFI);
    }

    [Test]
    public void Wfi_WaitingHart_StillUsesUpCycles()
    {
        Run(Code, WFI);
        long before = _cpu.TotalCycles;
        _cpu.ExecuteMany(10);
        Assert.That(_cpu.TotalCycles - before, Is.EqualTo(10));
    }

    [Test]
    public void SkipIdle_WaitingHart_PassesTheCyclesAsSingleSteps()
    {
        // Single idle steps add only TotalCycles; one skip of the same length must leave the
        // hart in the same state.
        Run(Code, WFI);
        long cycles = _cpu.TotalCycles;
        ulong mcycle = Csrs.Mcycle;
        ulong minstret = Csrs.Minstret;
        Assert.That(_cpu.SkipIdle(1000), Is.EqualTo(1000));
        Assert.That(_cpu.TotalCycles - cycles, Is.EqualTo(1000));
        Assert.That(Csrs.Mcycle, Is.EqualTo(mcycle), "WFI counts nothing in mcycle");
        Assert.That(Csrs.Minstret, Is.EqualTo(minstret));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)(Code + 4)));
        Assert.That(_cpu.Registers.State.stopMode, Is.EqualTo(StopMode.WAIT));
    }

    [Test]
    public void SkipIdle_WithAnEnabledInterruptPending_PassesNothing()
    {
        Run(Code, WFI);
        Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        long cycles = _cpu.TotalCycles;
        Assert.That(_cpu.SkipIdle(1000), Is.EqualTo(0));
        Assert.That(_cpu.TotalCycles, Is.EqualTo(cycles));
    }

    [Test]
    public void SkipIdle_PendingButNotEnabled_StillSkips()
    {
        // The same rule as a single step: only pending AND enabled in mie wakes WFI.
        Run(Code, WFI);
        Csrs.SetInterruptPending(CSRFile.MIP_MTIP);
        Assert.That(_cpu.SkipIdle(50), Is.EqualTo(50));
    }

    [Test]
    public void SkipIdle_WithADebuggerAttachedAndNoBreakpoint_StillSkips()
    {
        // The RetroCore app attaches a debugger to every machine; an idle step runs nothing, so
        // with no breakpoint armed there is nothing for single idle steps to check.
        Run(Code, WFI);
        _cpu.Debugger = new IdleDebugger(hasBreakpoints: false);
        Assert.That(_cpu.SkipIdle(1000), Is.EqualTo(1000));
    }

    [Test]
    public void SkipIdle_WithABreakpointArmed_PassesNothing()
    {
        Run(Code, WFI);
        _cpu.Debugger = new IdleDebugger(hasBreakpoints: true);
        long cycles = _cpu.TotalCycles;
        Assert.That(_cpu.SkipIdle(1000), Is.EqualTo(0), "every idle step is checked for a breakpoint");
        Assert.That(_cpu.TotalCycles, Is.EqualTo(cycles));
    }

    [Test]
    public void SkipIdle_RunningHart_PassesNothing()
    {
        Run(Code, NOP);
        long cycles = _cpu.TotalCycles;
        Assert.That(_cpu.SkipIdle(1000), Is.EqualTo(0));
        Assert.That(_cpu.TotalCycles, Is.EqualTo(cycles));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    private static uint EncCsr(uint funct3, uint rd, uint rs1, uint csr)
        => 0b1110011u | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (csr << 20);

    // Writes the words at addr, points PC there and executes one instruction per word.
    private void Run(uint addr, params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) _bus.WriteMemory32(addr + (uint)(i * 4), words[i]);
        _cpu.Registers.State.PC = addr;
        Step(words.Length);
    }

    // With PMP entries implemented, U-mode reaches no memory until M-mode grants it (Vol II
    // 2.1.7.1.3). This grants everything, as boot firmware does: entry 0, NAPOT over the whole
    // address space (pmpaddr all ones), R, W and X.
    private void EnterUMode()
    {
        Csrs.Write(CSRFile.PMPADDR0, 0xFFFFFFFF);
        Csrs.Write(CSRFile.PMPCFG0, (uint)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        _cpu.Registers.State.PrivMode = CpuStateRiscV.PRIV_U;
    }

    private void Step(int count)
    {
        for (int i = 0; i < count; i++) _cpu.ExecuteOne();
    }

    private void AssertTrap(ExceptionCause cause, uint mepc, uint mtval)
    {
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((uint)cause), "mcause");
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo(mepc), "mepc");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo(mtval), "mtval");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase), "pc = mtvec");
        Assert.That(_cpu.Registers.State.PrivMode, Is.EqualTo(CpuStateRiscV.PRIV_M));
    }

    private FaultingTranslator AttachTranslator()
    {
        _physical = new RetroCore.SystemBus.MachineBuilder()
            .Memory().Space(0, "RAM").Ram(0x0000, 0xFFFF, "phys RAM")
            .Build();
        FaultingTranslator t = new FaultingTranslator();
        _cpu.Registers.State.Translator = t;
        _cpu.Registers.State.PhysicalBus = _physical;
        return t;
    }

    // Identity map that faults one access kind at one address, and records the privilege it was given.
    private sealed class FaultingTranslator : IAddressTranslator
    {
        public AccessKind FaultKind = AccessKind.Read;
        public uint FaultAddress = 0xFFFF_FFFF;
        public int LastFetchPriv = -1;
        public int LastDataPriv = -1;

#pragma warning disable CS0067 // never raised by this stub
        public event MemoryAccessedHandler? VirtualMemoryAccessed;
#pragma warning restore CS0067

        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            if (kind == AccessKind.InstructionFetch) LastFetchPriv = sideChannel;
            else LastDataPriv = sideChannel;
            physicalAddr = virtualAddr;
            space = 0;
            if (kind == FaultKind && virtualAddr == FaultAddress)
            {
                fault = TranslationFault.ProtectionError;
                return false;
            }
            fault = TranslationFault.None;
            return true;
        }

        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public void Flush(FlushScope scope, int context, uint virtualAddr) { }

        public void Reset() { }
    }

    // A debugger host that never breaks, with or without breakpoints set.
    private sealed class IdleDebugger : IDebuggerHost
    {
        private readonly bool _hasBreakpoints;

        public IdleDebugger(bool hasBreakpoints)
        {
            _hasBreakpoints = hasBreakpoints;
        }

        public bool HasBreakpoints => _hasBreakpoints;

        public bool ShouldBreak(uint pc) => false;

        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }
    }
}
