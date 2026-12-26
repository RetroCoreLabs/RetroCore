// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class V9TrapTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.STP1030);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSTATE |= CpuState.PSTATE_IE; // Enable interrupts
        _cpu.State.TBA64 = 0x00040000; // Trap base address
        _cpu.State.CCR = 0;
        _cpu.State.ASI = 0x80;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    [Test]
    public void Trap64_IncrementsTL()
    {
        Assert.That(_cpu.State.TL, Is.EqualTo(0));

        ExceptionHandling.Trap64(ref _cpu.State, 0x010); // illegal_instruction

        Assert.That(_cpu.State.TL, Is.EqualTo(1));
    }

    [Test]
    public unsafe void Trap64_SavesTPC_TNPC()
    {
        _cpu.State.PC64 = 0x1000;
        _cpu.State.NPC64 = 0x1004;

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);

        Assert.That(_cpu.State.TPC[0], Is.EqualTo(0x1000UL));
        Assert.That(_cpu.State.TNPC[0], Is.EqualTo(0x1004UL));
    }

    [Test]
    public unsafe void Trap64_SavesTSTATE()
    {
        _cpu.State.CCR = 0xAB;
        _cpu.State.ASI = 0x80;
        _cpu.State.PSTATE = CpuState.PSTATE_PRIV | CpuState.PSTATE_IE;
        _cpu.State.CWP = 3;

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);

        ulong tstate = _cpu.State.TSTATE[0];
        byte savedCCR = (byte)(tstate >> 32);
        byte savedASI = (byte)(tstate >> 24);
        uint savedPSTATE = (uint)((tstate >> 8) & 0xFFF);
        int savedCWP = (int)(tstate & 0x1F);

        Assert.That(savedCCR, Is.EqualTo(0xAB));
        Assert.That(savedASI, Is.EqualTo(0x80));
        Assert.That(savedPSTATE, Is.EqualTo(CpuState.PSTATE_PRIV | CpuState.PSTATE_IE));
        Assert.That(savedCWP, Is.EqualTo(3));
    }

    [Test]
    public void Trap64_EntersPrivMode_DisablesIE()
    {
        _cpu.State.PSTATE = CpuState.PSTATE_IE; // User mode with interrupts

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);

        Assert.That((_cpu.State.PSTATE & CpuState.PSTATE_PRIV), Is.Not.EqualTo(0u));
        Assert.That((_cpu.State.PSTATE & CpuState.PSTATE_IE), Is.EqualTo(0u));
    }

    [Test]
    public void Trap64_JumpsToTBAVector()
    {
        _cpu.State.TBA64 = 0x00040000;

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);

        // PC = TBA | (TT << 5) = 0x40000 | (0x010 << 5) = 0x40000 | 0x200 = 0x40200
        Assert.That(_cpu.State.PC, Is.EqualTo(0x00040200u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x00040204u));
    }

    [Test]
    public unsafe void Trap64_SavesTT()
    {
        ExceptionHandling.Trap64(ref _cpu.State, 0x042);

        Assert.That(_cpu.State.TT[0], Is.EqualTo(0x42));
    }

    [Test]
    public void Trap64_NestedTraps()
    {
        _cpu.State.PC64 = 0x1000;
        _cpu.State.NPC64 = 0x1004;

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);
        Assert.That(_cpu.State.TL, Is.EqualTo(1));

        // Second trap
        _cpu.State.PC64 = 0x2000;
        _cpu.State.NPC64 = 0x2004;
        ExceptionHandling.Trap64(ref _cpu.State, 0x030);
        Assert.That(_cpu.State.TL, Is.EqualTo(2));
    }

    [Test]
    public void Trap64_ExceedsMaxTL_Halts()
    {
        // Fill all trap levels
        for (int i = 0; i < _cpu.State.MaxTL; i++)
        {
            ExceptionHandling.Trap64(ref _cpu.State, 0x010);
        }

        Assert.That(_cpu.State.TL, Is.EqualTo(_cpu.State.MaxTL));

        // One more trap should halt
        ExceptionHandling.Trap64(ref _cpu.State, 0x010);
        Assert.That(_cpu.State.HaltedFlag, Is.EqualTo(1));
    }

    [Test]
    public unsafe void ReturnFromTrap_DONE()
    {
        // Set up: take a trap first
        _cpu.State.PC64 = 0x1000;
        _cpu.State.NPC64 = 0x1004;
        _cpu.State.CCR = 0x55;
        _cpu.State.PSTATE = CpuState.PSTATE_PRIV | CpuState.PSTATE_IE;

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);
        Assert.That(_cpu.State.TL, Is.EqualTo(1));

        // DONE: PC = TNPC, NPC = TNPC + 4
        ExceptionHandling.ReturnFromTrap64(ref _cpu.State, isDone: true);

        Assert.That(_cpu.State.TL, Is.EqualTo(0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u)); // TNPC
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u)); // TNPC + 4
        Assert.That(_cpu.State.CCR, Is.EqualTo(0x55)); // Restored
        Assert.That((_cpu.State.PSTATE & CpuState.PSTATE_IE), Is.Not.EqualTo(0u)); // Restored
    }

    [Test]
    public unsafe void ReturnFromTrap_RETRY()
    {
        _cpu.State.PC64 = 0x1000;
        _cpu.State.NPC64 = 0x1004;

        ExceptionHandling.Trap64(ref _cpu.State, 0x010);

        // RETRY: PC = TPC, NPC = TNPC
        ExceptionHandling.ReturnFromTrap64(ref _cpu.State, isDone: false);

        Assert.That(_cpu.State.TL, Is.EqualTo(0));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1000u)); // TPC (re-execute)
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1004u)); // TNPC
    }

    [Test]
    public void RDPR_ReadsTL()
    {
        _cpu.State.TL = 3;

        // RDPR %tl, %g1: op=10, rd=1, op3=101001, rs1=7(pr#7=TL)
        uint instr = (2u << 30) | (1u << 25) | (0x29u << 19) | (7u << 14);
        Execute(instr);

        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 1), Is.EqualTo(3UL));
    }

    [Test]
    public void RDPR_ReadsPSTATE()
    {
        _cpu.State.PSTATE = CpuState.PSTATE_PRIV | CpuState.PSTATE_PEF;

        // RDPR %pstate, %g1: op=10, rd=1, op3=101001, rs1=6(pr#6=PSTATE)
        uint instr = (2u << 30) | (1u << 25) | (0x29u << 19) | (6u << 14);
        Execute(instr);

        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 1),
            Is.EqualTo((ulong)(CpuState.PSTATE_PRIV | CpuState.PSTATE_PEF)));
    }

    [Test]
    public void WRPR_WritesTL()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 2);

        // WRPR %g1, 0, %tl: op=10, rd=7(pr#7=TL), op3=110010, rs1=1, i=1, simm13=0
        uint instr = (2u << 30) | (7u << 25) | (0x32u << 19) | (1u << 14) | (1u << 13);
        Execute(instr);

        Assert.That(_cpu.State.TL, Is.EqualTo(2));
    }

    [Test]
    public void WRPR_WritesTBA()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x00080000);

        // WRPR %g1, 0, %tba: op=10, rd=5(pr#5=TBA), op3=110010, rs1=1, i=1, simm13=0
        uint instr = (2u << 30) | (5u << 25) | (0x32u << 19) | (1u << 14) | (1u << 13);
        Execute(instr);

        Assert.That(_cpu.State.TBA64, Is.EqualTo(0x00080000UL));
    }

    [Test]
    public void SpillTrap_WhenCANSAVEZero()
    {
        _cpu.State.CANSAVE = 0;
        _cpu.State.WSTATE = 0; // Normal = 0

        // SAVE %g0, %g0, %g0
        Execute(0x81E00000);

        // Should have generated a spill trap (TT = 0x080 + 4*0 = 0x080)
        Assert.That(_cpu.State.TL, Is.EqualTo(1));
    }

    [Test]
    public void FillTrap_WhenCANRESTOREZero()
    {
        _cpu.State.CANRESTORE = 0;
        _cpu.State.WSTATE = 0;

        // RESTORE %g0, %g0, %g0
        Execute(0x81E80000);

        // Should have generated a fill trap (TT = 0x0C0 + 4*0 = 0x0C0)
        Assert.That(_cpu.State.TL, Is.EqualTo(1));
    }

    [Test]
    public void V9_SAVE_DecrementsCWP_UpdatesCANSAVE()
    {
        int oldCWP = _cpu.State.CWP;
        byte oldCanSave = _cpu.State.CANSAVE;
        byte oldCanRestore = _cpu.State.CANRESTORE;

        // SAVE %g0, %g0, %g0
        Execute(0x81E00000);

        Assert.That(_cpu.State.CWP, Is.EqualTo((oldCWP - 1 + _cpu.State.NWindows) % _cpu.State.NWindows));
        Assert.That(_cpu.State.CANSAVE, Is.EqualTo(oldCanSave - 1));
        Assert.That(_cpu.State.CANRESTORE, Is.EqualTo(oldCanRestore + 1));
    }

    [Test]
    public void V9_RESTORE_IncrementsCWP_UpdatesCANRESTORE()
    {
        // First do a SAVE to have something to RESTORE
        Execute(0x81E00000); // SAVE

        int cwpAfterSave = _cpu.State.CWP;
        byte canSaveAfterSave = _cpu.State.CANSAVE;
        byte canRestoreAfterSave = _cpu.State.CANRESTORE;

        // RESTORE %g0, %g0, %g0
        _bus.WriteInstruction(_cpu.State.PC, 0x81E80000);
        _cpu.ExecuteOne();

        Assert.That(_cpu.State.CWP, Is.EqualTo((cwpAfterSave + 1) % _cpu.State.NWindows));
        Assert.That(_cpu.State.CANSAVE, Is.EqualTo(canSaveAfterSave + 1));
        Assert.That(_cpu.State.CANRESTORE, Is.EqualTo(canRestoreAfterSave - 1));
    }
}
