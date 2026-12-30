// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Exhaustive trap model tests for v7/v8 and v9.
/// </summary>
[TestFixture]
public class TrapExhaustiveTests
{
    // ── v7/v8 trap model ────────────────────────────────────────────

    [Test]
    public void Trap32_AllSoftwareTrapNumbers()
    {
        var bus = new TestBus(0x100000);

        for (int tn = 0; tn < 128; tn++)
        {
            var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
            cpu.State.PC = 0x1000;
            cpu.State.NPC = 0x1004;
            cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            cpu.State.TBR = 0xFF000000;

            ExceptionHandling.SoftwareTrap32(ref cpu.State, tn);

            byte tt = (byte)((cpu.State.TBR >> 4) & 0xFF);
            Assert.That(tt, Is.EqualTo((byte)(0x80 + tn)),
                $"Software trap {tn}: TT should be 0x{0x80 + tn:X2}, got 0x{tt:X2}");
        }
    }

    [Test]
    public void Trap32_InterruptLevels_1to15()
    {
        var bus = new TestBus(0x100000);

        for (int il = 1; il <= 15; il++)
        {
            var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
            cpu.State.PC = 0x1000;
            cpu.State.NPC = 0x1004;
            cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
            cpu.State.TBR = 0xFF000000;

            ExceptionHandling.InterruptTrap32(ref cpu.State, il);

            byte tt = (byte)((cpu.State.TBR >> 4) & 0xFF);
            Assert.That(tt, Is.EqualTo((byte)(0x10 + il)),
                $"Interrupt level {il}: TT should be 0x{0x10 + il:X2}");
        }
    }

    [Test]
    public void Trap32_InterruptPriority_PIL()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        // Set PIL = 10
        cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_PIL) | (10u << 8);

        // Raise interrupt at level 5 (below PIL=10, should NOT be taken)
        cpu.RaiseInterrupt(5);
        bus.WriteInstruction(0x1000, 0x01000000); // NOP
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x1004u), "Interrupt 5 <= PIL 10 should not be taken");

        // Raise interrupt at level 15 (above PIL=10, should be taken)
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.RaiseInterrupt(15);
        bus.WriteInstruction(0x1000, 0x01000000);
        cpu.ExecuteOne();
        // If interrupt taken, PC should jump to TBR
        Assert.That(cpu.State.PC, Is.Not.EqualTo(0x1004u), "Interrupt 15 > PIL 10 should be taken");
    }

    [Test]
    public void Trap32_Level15_IsTakenWithPil15_ButNotWithTrapsOff()
    {
        // Level 15 is non-maskable: taken whatever PIL holds, kept out only by ET (SuperSPARC
        // manual, Sun 800-4510-02, pages 119 and 186). Level 14 with PIL 15 stays out.
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        bus.WriteInstruction(0x1000, 0x01000000); // NOP
        cpu.State.TBR = 0x8000;

        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR = cpu.State.PSR | CpuState.PSR_ET | CpuState.PSR_S | CpuState.PSR_PIL;
        cpu.RaiseInterrupt(14);
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x1004u), "level 14 with PIL 15: the NOP runs");

        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR = (cpu.State.PSR | CpuState.PSR_S | CpuState.PSR_PIL) & ~CpuState.PSR_ET;
        cpu.RaiseInterrupt(15);
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x1004u), "level 15 with traps off: the NOP runs");

        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET;
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x8000u + (0x1Fu << 4)), "level 15 with PIL 15 and traps on: taken");
    }

    [Test]
    public void Trap32_InterruptRequest_IsALevel_StillPendingAfterTheTrap_UntilCleared()
    {
        // An interrupt request is a level (Sun-4c: S4 Chip Set CS p235). Taking the trap clears
        // ET, which keeps it out while the handler runs; when traps are enabled again with the
        // line still high the trap is taken again, and once the machine clears the line it is not.
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        bus.WriteInstruction(0x1000, 0x01000000); // NOP
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.TBR = 0x8000;
        cpu.State.PSR = (cpu.State.PSR | CpuState.PSR_ET | CpuState.PSR_S) & ~CpuState.PSR_PIL;

        cpu.RaiseInterrupt(14);
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x8000u + (0x1Eu << 4)), "level 14 taken");
        Assert.That(cpu.PendingInterruptLevel, Is.EqualTo(14), "still requested after the trap");

        // The handler returns with the line still high: taken again.
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET;
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x8000u + (0x1Eu << 4)), "a held level is taken again");

        // The device dropped its line.
        cpu.ClearInterrupt();
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET;
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x1004u), "no request, the NOP runs");
    }

    [Test]
    public void Trap32_AHeldOffInterrupt_IsTakenWhenTheProgramLowersPil_ButAStoreErrorBeforeThat()
    {
        // The processor goes straight on while the PSR keeps the request out, so what lets it in must be
        // looked at in front of each instruction. A data store error does not ask for PIL.
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        bus.WriteInstruction(0x1000, 0x01000000); // NOP
        bus.WriteInstruction(0x1004, 0x01000000); // NOP
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.TBR = 0x8000;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S | CpuState.PSR_PIL;
        cpu.RaiseInterrupt(10);
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x1004u), "PIL 15 holds level 10 off");

        cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_PIL) | (9u << 8);
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x8000u + (0x1Au << 4)), "taken at PIL 9");

        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_PIL;
        cpu.State.SpcFlags |= CpuState.SPC_DATA_STORE_ERROR;
        cpu.ExecuteOne();
        Assert.That(cpu.State.PC, Is.EqualTo(0x8000u + ((uint)ExceptionHandling.TT_DATA_STORE_ERROR << 4)));
    }

    [Test]
    public void TheRecentAddresses_AreKeptForADebuggerWithoutBreakpoints_WithoutTheAnnulledSlot()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        bus.WriteInstruction(0x1000, 0x30800002); // ba,a 0x1008  (its delay slot is annulled)
        bus.WriteInstruction(0x1008, 0x01000000); // NOP
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.Debugger = new Onlooker();

        while (cpu.State.PC != 0x100C) cpu.ExecuteOne();

        uint[] recent = new uint[4];
        Assert.That(cpu.CopyRecentPcs(recent), Is.EqualTo(2));
        Assert.That(recent[0], Is.EqualTo(0x1000u));
        Assert.That(recent[1], Is.EqualTo(0x1008u));
    }

    // A debugger with a client and no breakpoint.
    private sealed class Onlooker : RetroCore.CPU.Base.IDebuggerHost
    {
        public bool HasBreakpoints => false;

        public bool ShouldBreak(uint pc)
        {
            Assert.Fail("asked without a breakpoint");
            return false;
        }

        public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags)
        {
        }
    }

    [Test]
    public void Trap32_InterruptOnAnAnnulledDelaySlot_ReturnsPastIt()
    {
        // SPARC V8 manual, Appendix C.8, execute_trap: when the trap is taken with annul set, the
        // handler gets r[17] = nPC and r[18] = nPC + 4, so its JMPL/RETT return skips the
        // annulled instruction. The OpenBoot 2.9 memory test failed on the SS2 and IPX because a
        // level 14 tick landed here and the return ran the annulled "inc %l6".
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        bus.WriteInstruction(0x1000, 0x20800100); // bn,a  (never taken, delay slot annulled)
        bus.WriteInstruction(0x1004, 0x82006001); // inc %g1  (the annulled delay slot)
        bus.WriteInstruction(0x1008, 0x01000000); // nop
        const uint Handler = 0x8000u + (0x1Eu << 4);
        bus.WriteInstruction(Handler, 0x81C46000);      // jmpl %l1, %g0
        bus.WriteInstruction(Handler + 4, 0x81CCA000);  // rett %l2
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.TBR = 0x8000;
        cpu.State.PSR = (cpu.State.PSR | CpuState.PSR_ET | CpuState.PSR_S) & ~CpuState.PSR_PIL;
        cpu.Registers.G1 = 0;

        cpu.ExecuteOne();                   // bn,a: the next instruction is annulled
        cpu.RaiseInterrupt(14);
        cpu.ExecuteOne();                   // the interrupt arrives before the annulled slot

        Assert.That(cpu.State.PC, Is.EqualTo(Handler), "level 14 taken");
        Assert.That(cpu.Registers.L1, Is.EqualTo(0x1008u), "%l1 = nPC, past the annulled slot");
        Assert.That(cpu.Registers.L2, Is.EqualTo(0x100Cu), "%l2 = nPC + 4");

        cpu.ClearInterrupt();
        cpu.ExecuteOne();                   // jmpl %l1
        cpu.ExecuteOne();                   // rett %l2

        Assert.That(cpu.State.PC, Is.EqualTo(0x1008u), "the handler returns past the annulled slot");
        Assert.That(cpu.Registers.G1, Is.EqualTo(0u), "the annulled inc never ran");
    }

    [Test]
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(3)]
    [TestCase(6)]
    public void Trap32_CWP_Wraps_FromAnyCWP(int startCWP)
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.TBR = 0xFF000000;
        cpu.State.CWP = startCWP;
        cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_CWP) | (uint)startCWP;
        RegisterAccess.UpdateWindowBase(ref cpu.State);

        ExceptionHandling.Trap32(ref cpu.State, 0x02);

        int expectedCWP = (startCWP - 1 + cpu.State.NWindows) % cpu.State.NWindows;
        Assert.That(cpu.State.CWP, Is.EqualTo(expectedCWP),
            $"Trap from CWP={startCWP}: new CWP should be {expectedCWP}");
    }

    [Test]
    public void Trap32_SavesPC_nPC_ToL1L2()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0xDEAD0000;
        cpu.State.NPC = 0xDEAD0004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.CWP = 3;
        cpu.State.PSR = (cpu.State.PSR & ~CpuState.PSR_CWP) | 3u;
        RegisterAccess.UpdateWindowBase(ref cpu.State);
        cpu.State.TBR = 0xFF000000;

        ExceptionHandling.Trap32(ref cpu.State, 0x05);

        // CWP should be 2, and l1/l2 in new window should have old PC/nPC
        Assert.That(cpu.State.CWP, Is.EqualTo(2));
        Assert.That(RegisterAccess.ReadReg(ref cpu.State, 17), Is.EqualTo(0xDEAD0000u), "l1 should be old PC");
        Assert.That(RegisterAccess.ReadReg(ref cpu.State, 18), Is.EqualTo(0xDEAD0004u), "l2 should be old nPC");
    }

    [Test]
    public void Trap32_DisablesTraps_SavesPS_EntersSupervisor()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        // Start in user mode with traps enabled
        cpu.State.PSR = (cpu.State.PSR & ~(CpuState.PSR_S | CpuState.PSR_PS)) | CpuState.PSR_ET;
        cpu.State.TBR = 0xFF000000;

        ExceptionHandling.Trap32(ref cpu.State, 0x02);

        // ET should be 0
        Assert.That(cpu.State.PSR & CpuState.PSR_ET, Is.EqualTo(0u), "ET should be cleared");
        // S should be 1
        Assert.That(cpu.State.PSR & CpuState.PSR_S, Is.Not.EqualTo(0u), "S should be set");
        // PS should be 0 (was in user mode)
        Assert.That(cpu.State.PSR & CpuState.PSR_PS, Is.EqualTo(0u), "PS should be 0 (was user)");
    }

    [Test]
    public void Trap32_FromSupervisor_PS_Is1()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.TBR = 0xFF000000;

        ExceptionHandling.Trap32(ref cpu.State, 0x02);

        Assert.That(cpu.State.PSR & CpuState.PSR_PS, Is.Not.EqualTo(0u), "PS should be 1 (was supervisor)");
    }

    [Test]
    public void Trap32_JumpsToBR_WithCorrectTT()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x1000;
        cpu.State.NPC = 0x1004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.TBR = 0x00040000; // TBA = 0x00040000

        ExceptionHandling.Trap32(ref cpu.State, 0x42);

        uint expectedPC = 0x00040000 | (0x42u << 4);
        Assert.That(cpu.State.PC, Is.EqualTo(expectedPC), $"PC should be TBA|TT<<4 = 0x{expectedPC:X8}");
        Assert.That(cpu.State.NPC, Is.EqualTo(expectedPC + 4));
    }

    // ── RETT full round-trip ────────────────────────────────────────

    [Test]
    public void RETT_FullRoundTrip_TrapThenReturn()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.CY7C601);
        cpu.State.PC = 0x2000;
        cpu.State.NPC = 0x2004;
        cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S;
        cpu.State.TBR = 0xFF000000;
        cpu.State.WIM = 0;
        int originalCWP = cpu.State.CWP;

        // Take a trap
        ExceptionHandling.Trap32(ref cpu.State, 0x80); // Software trap 0

        // l1 = old PC (0x2000), l2 = old nPC (0x2004)
        uint savedPC = RegisterAccess.ReadReg(ref cpu.State, 17);
        uint savedNPC = RegisterAccess.ReadReg(ref cpu.State, 18);
        Assert.That(savedPC, Is.EqualTo(0x2000u));
        Assert.That(savedNPC, Is.EqualTo(0x2004u));

        // Now execute RETT to return
        // RETT is in delay slot of JMPL, but for this test we simulate the state:
        // Set up: ET=0, S=1 (in trap handler)
        // RETT %l1, 0: target = l1 + 0 = old PC
        // But RETT sets nPC = target, not PC. In a real sequence it's:
        //   JMPL %l1, %g0  (sets PC=nPC, NPC=l1)
        //   RETT %l2, 0    (in delay slot, restores CWP/S/ET, sets NPC=l2)

        // For this test, just call RETT directly with the right state
        RegisterAccess.WriteReg(ref cpu.State, 17, savedPC);    // l1 = return PC
        RegisterAccess.WriteReg(ref cpu.State, 18, savedNPC);   // l2 = return nPC

        // RETT %l2, 0: op=10, rd=0, op3=111001, rs1=18(%l2), i=1, simm13=0
        bus.WriteInstruction(cpu.State.PC, (2u << 30) | (0x39u << 19) | (18u << 14) | (1u << 13));
        cpu.ExecuteOne();

        // After RETT: CWP should be restored (incremented), S from PS, ET=1
        Assert.That(cpu.State.CWP, Is.EqualTo(originalCWP), "CWP should be restored");
        Assert.That(cpu.State.PSR & CpuState.PSR_ET, Is.Not.EqualTo(0u), "ET should be re-enabled");
    }

    // ── v9 nested traps ─────────────────────────────────────────────

    [Test]
    public unsafe void V9_ThreeNestedTraps_ThenReturnAll()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.STP1030);
        cpu.State.TBA64 = 0x00040000;

        // Trap 1
        cpu.State.PC64 = 0x1000;
        cpu.State.NPC64 = 0x1004;
        cpu.State.CCR = 0x11;
        ExceptionHandling.Trap64(ref cpu.State, 0x010);
        Assert.That(cpu.State.TL, Is.EqualTo(1));
        Assert.That(cpu.State.TPC[0], Is.EqualTo(0x1000UL));

        // Trap 2
        cpu.State.PC64 = 0x2000;
        cpu.State.NPC64 = 0x2004;
        cpu.State.CCR = 0x22;
        ExceptionHandling.Trap64(ref cpu.State, 0x020);
        Assert.That(cpu.State.TL, Is.EqualTo(2));
        Assert.That(cpu.State.TPC[1], Is.EqualTo(0x2000UL));

        // Trap 3
        cpu.State.PC64 = 0x3000;
        cpu.State.NPC64 = 0x3004;
        cpu.State.CCR = 0x33;
        ExceptionHandling.Trap64(ref cpu.State, 0x030);
        Assert.That(cpu.State.TL, Is.EqualTo(3));

        // RETRY from trap 3 -> returns to trap 2 handler
        ExceptionHandling.ReturnFromTrap64(ref cpu.State, isDone: false);
        Assert.That(cpu.State.TL, Is.EqualTo(2));
        Assert.That(cpu.State.PC, Is.EqualTo(0x3000u)); // Re-execute trap 3 cause
        Assert.That(cpu.State.CCR, Is.EqualTo(0x33));    // Restored

        // DONE from trap 2 -> skips to trap 1 handler
        ExceptionHandling.ReturnFromTrap64(ref cpu.State, isDone: true);
        Assert.That(cpu.State.TL, Is.EqualTo(1));
        Assert.That(cpu.State.PC, Is.EqualTo(0x2004u)); // DONE: PC = TNPC (skip)
        Assert.That(cpu.State.CCR, Is.EqualTo(0x22));

        // RETRY from trap 1
        ExceptionHandling.ReturnFromTrap64(ref cpu.State, isDone: false);
        Assert.That(cpu.State.TL, Is.EqualTo(0));
        Assert.That(cpu.State.PC, Is.EqualTo(0x1000u)); // Re-execute original
        Assert.That(cpu.State.CCR, Is.EqualTo(0x11));
    }

    [Test]
    public void V9_DONE_AtTL0_TrapsIllegal()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.STP1030);
        cpu.State.TL = 0;
        cpu.State.TBA64 = 0x00040000;

        ExceptionHandling.ReturnFromTrap64(ref cpu.State, isDone: true);

        // Should have caused a trap (TL incremented to 1)
        Assert.That(cpu.State.TL, Is.EqualTo(1), "DONE at TL=0 should trap");
    }

    [Test]
    public unsafe void V9_SoftwareTrap_TT_Is_0x100_Plus_Number()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.STP1030);
        cpu.State.TBA64 = 0x00040000;

        ExceptionHandling.SoftwareTrap64(ref cpu.State, 42);

        Assert.That(cpu.State.TL, Is.EqualTo(1));
        Assert.That(cpu.State.TT[0], Is.EqualTo((ushort)(0x100 + 42)),
            "v9 software trap TT should be 0x100 + trap_num");
    }

    [Test]
    public void V9_TrapVector_Address()
    {
        var bus = new TestBus(0x100000);
        var cpu = new SPARCCpu(bus, CpuLevel.STP1030);
        cpu.State.TBA64 = 0x00040000;

        ExceptionHandling.Trap64(ref cpu.State, 0x042);

        // PC = TBA | (TT << 5) = 0x40000 | (0x42 << 5) = 0x40000 | 0x840 = 0x40840
        Assert.That(cpu.State.PC, Is.EqualTo(0x00040840u));
    }
}
