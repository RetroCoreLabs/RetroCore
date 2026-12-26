//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Sstc: the stimecmp CSR, menvcfg.STCE, STIP as time against stimecmp, and who may reach
/// stimecmp.
/// </summary>
/// <remarks>
/// Rules from RISC-V ISA Manual release 20260120, Vol II, chapter "Sstc" (stimecmp, the
/// unsigned compare, STCE and mcounteren.TM) and "Machine Environment Configuration Register"
/// (menvcfg.STCE, menvcfgh on RV32).
/// </remarks>
[TestFixture]
public class CpuRiscVSstcTests : CpuRiscVTestFixture
{
    private const uint Code = 0x40;
    private const uint MtvecBase = 0x1000;
    private const uint StvecBase = 0x1800;
    private const int IllegalInstruction = 2;
    private const ulong Sti = 5;
    private const uint Nop = 0x00000013;

    private ulong _time;

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        UseCpu(Xlen.Rv64, IsaExtensions.M | IsaExtensions.S | IsaExtensions.Sstc);
    }

    [Test]
    public void Sstc_WithoutS_IsRefused()
    {
        Assert.Throws<System.ArgumentException>(() => new CpuRiscV(_bus, Xlen.Rv64, IsaExtensions.M | IsaExtensions.Sstc));
    }

    [Test]
    public void WithoutSstc_StimecmpDoesNotExist_AndStceStaysZero()
    {
        UseCpu(Xlen.Rv64, IsaExtensions.M | IsaExtensions.S);
        Assert.That(Csrs.TryRead(CSRFile.STIMECMP, out _), Is.False, "stimecmp");
        Csrs.Write(CSRFile.MENVCFG, ulong.MaxValue);
        // FIOM and ADUE stay: S-mode with paging makes them writable (see CpuRiscVEnvcfgTests).
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(CSRFile.ENVCFG_FIOM | CSRFile.MENVCFG_ADUE), "menvcfg");
    }

    [Test]
    public void Menvcfg_AllOnes_ReadsBackFiomAdueAndStce()
    {
        Csrs.Write(CSRFile.MENVCFG, ulong.MaxValue);
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(CSRFile.MENVCFG_STCE | CSRFile.MENVCFG_ADUE | CSRFile.ENVCFG_FIOM));
    }

    [Test]
    public void Stip_FollowsTimeAgainstStimecmp()
    {
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Csrs.Write(CSRFile.STIMECMP, 1000);
        _time = 999;
        Csrs.UpdateSupervisorTimer();
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(0u), "time below stimecmp");
        _time = 1000;
        Csrs.UpdateSupervisorTimer();
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(CSRFile.MIP_STIP), "time equal to stimecmp");
        // Writing a later compare value takes the interrupt away at once.
        Csrs.Write(CSRFile.STIMECMP, 2000);
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(0u), "stimecmp moved past time");
    }

    [Test]
    public void Stip_ComparesUnsigned()
    {
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        // As a signed number this compare value is negative and every time would be past it.
        Csrs.Write(CSRFile.STIMECMP, 0x8000_0000_0000_0000ul);
        _time = 5;
        Csrs.UpdateSupervisorTimer();
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(0u));
    }

    [Test]
    public void SettingStce_PostsAnOverdueCompareAtOnce()
    {
        Csrs.Write(CSRFile.STIMECMP, 10);
        _time = 50;
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(0u), "STCE clear: the compare does nothing");
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(CSRFile.MIP_STIP));
    }

    [Test]
    public void Stce_MakesStipReadOnlyToMachineSoftware()
    {
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_STIP);
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(CSRFile.MIP_STIP), "STCE clear: M-mode writes STIP");
        Csrs.Write(CSRFile.MIP, 0);

        Csrs.Write(CSRFile.STIMECMP, ulong.MaxValue);
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Csrs.Write(CSRFile.MIP, CSRFile.MIP_STIP | CSRFile.MIP_SSIP);
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(0u), "STCE set: the write is ignored");
        Assert.That(Csrs.Mip & CSRFile.MIP_SSIP, Is.EqualTo(CSRFile.MIP_SSIP), "SSIP stays writable");
    }

    [Test]
    public void Deadline_IsStimecmp_OnlyWhileStceIsSetAndStipIsClear()
    {
        Csrs.Write(CSRFile.STIMECMP, 300);
        Assert.That(Csrs.SupervisorTimerDeadline(), Is.EqualTo(ulong.MaxValue), "STCE clear");
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Assert.That(Csrs.SupervisorTimerDeadline(), Is.EqualTo(300ul), "waiting for the compare");
        _time = 300;
        Csrs.UpdateSupervisorTimer();
        Assert.That(Csrs.SupervisorTimerDeadline(), Is.EqualTo(ulong.MaxValue), "STIP already pending");
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void StimecmpFromS_NeedsStceAndTm(bool stce, bool tm)
    {
        if (stce) Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        if (tm) Csrs.Write(CSRFile.MCOUNTEREN, 0x2);
        SetPriv(CpuStateRiscV.PRIV_S);
        uint csrr = Csr(2, 5, 0, CSRFile.STIMECMP);
        Run(csrr);
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)IllegalInstruction), "mcause");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo((ulong)csrr), "mtval");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase), "pc = mtvec");
    }

    [Test]
    public void StimecmpFromS_WithStceAndTm_ReadsAndWrites()
    {
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Csrs.Write(CSRFile.MCOUNTEREN, 0x2);
        Csrs.Write(CSRFile.STIMECMP, 0x1234);
        SetPriv(CpuStateRiscV.PRIV_S);
        _cpu.Registers.State.X6 = 0x5678;
        Run(Csr(2, 5, 0, CSRFile.STIMECMP), Csr(1, 0, 6, CSRFile.STIMECMP));
        Assert.That(_cpu.Registers.State.X5, Is.EqualTo(0x1234ul), "read");
        Assert.That(Csrs.Stimecmp, Is.EqualTo(0x5678ul), "written");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)Code + 8), "no trap");
    }

    [Test]
    public void StimecmpFromU_IsIllegal()
    {
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Csrs.Write(CSRFile.MCOUNTEREN, 0x2);
        SetPriv(CpuStateRiscV.PRIV_U);
        Run(Csr(2, 5, 0, CSRFile.STIMECMP));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)IllegalInstruction));
    }

    [Test]
    public void SupervisorTimer_IsTakenInS_WhenDelegatedAndEnabled()
    {
        Csrs.Write(CSRFile.MIDELEG, CSRFile.MIP_STIP);
        Csrs.Write(CSRFile.SIE, CSRFile.MIP_STIP);
        Csrs.Write(CSRFile.SSTATUS, CSRFile.MSTATUS_SIE);
        Csrs.Write(CSRFile.MENVCFG, CSRFile.MENVCFG_STCE);
        Csrs.Write(CSRFile.STIMECMP, 100);
        SetPriv(CpuStateRiscV.PRIV_S);
        _time = 100;
        Csrs.UpdateSupervisorTimer();
        Run(Nop);
        Assert.That(Csrs.Read(CSRFile.SCAUSE), Is.EqualTo((1ul << 63) | Sti), "scause");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)StvecBase), "pc = stvec");
    }

    [Test]
    public void Rv32_StimecmphHoldsTheHighHalf_AndTheCompareUsesAll64Bits()
    {
        UseCpu(Xlen.Rv32, IsaExtensions.M | IsaExtensions.S | IsaExtensions.Sstc);
        Csrs.Write(CSRFile.MENVCFGH, CSRFile.MENVCFG_STCE >> 32);
        Assert.That(Csrs.Read(CSRFile.MENVCFGH), Is.EqualTo(CSRFile.MENVCFG_STCE >> 32), "menvcfgh.STCE");
        Assert.That(Csrs.Read(CSRFile.MENVCFG), Is.EqualTo(0ul), "menvcfg low half");
        Csrs.Write(CSRFile.STIMECMP, 0x10);
        Csrs.Write(CSRFile.STIMECMPH, 0x1);
        Assert.That(Csrs.Stimecmp, Is.EqualTo(0x1_0000_0010ul));
        _time = 0x20;
        Csrs.UpdateSupervisorTimer();
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(0u), "the high half keeps the compare in the future");
        _time = 0x1_0000_0010;
        Csrs.UpdateSupervisorTimer();
        Assert.That(Csrs.Mip & CSRFile.MIP_STIP, Is.EqualTo(CSRFile.MIP_STIP));
    }

    [Test]
    public void Rv64_HasNoStimecmph()
    {
        Assert.That(Csrs.TryRead(CSRFile.STIMECMPH, out _), Is.False);
    }

    // M, S and U, with PMP entry 0 opening everything to S and U, and the test's time source.
    private void UseCpu(Xlen xlen, IsaExtensions extensions)
    {
        _cpu = new CpuRiscV(_bus, xlen, extensions);
        _cpu.Reset();
        Csrs.Time = () => _time;
        Csrs.Write(CSRFile.MTVEC, MtvecBase);
        Csrs.Write(CSRFile.STVEC, StvecBase);
        Csrs.Write(CSRFile.PMPADDR0, xlen == Xlen.Rv32 ? 0xFFFF_FFFFul : 0x003F_FFFF_FFFF_FFFFul);
        Csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
    }

    private void SetPriv(byte priv) => _cpu.Registers.State.PrivMode = priv;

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
}
