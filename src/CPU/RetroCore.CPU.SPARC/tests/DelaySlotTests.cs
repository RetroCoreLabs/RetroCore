// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Tests for SPARC delay slot behavior - the most tricky part of SPARC execution.
/// Branch delay slots: after a branch instruction, the instruction at nPC executes
/// before the branch takes effect. The annul bit can suppress the delay slot.
/// </summary>
[TestFixture]
public class DelaySlotTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.MB86900);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET;
    }

    private static uint EncodeF3Imm(int op, int rd, int op3, int rs1, int simm13)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF));
    }

    private static uint EncodeBicc(int cond, int disp22Words, int annul = 0)
    {
        uint a = (uint)(annul & 1) << 29;
        uint c = (uint)(cond & 0xF) << 25;
        uint op2 = 0x2u << 22;
        uint d = (uint)(disp22Words & 0x3FFFFF);
        return a | c | op2 | d;
    }

    [Test]
    public void DelaySlot_ExecutesAfterBranch()
    {
        // BA +16 (target = 0x1000 + 16 = 0x1010)
        _bus.WriteInstruction(0x1000, EncodeBicc(ConditionCodes.COND_A, 4));
        // Delay slot: ADD %g0, 42, %g1
        _bus.WriteInstruction(0x1004, EncodeF3Imm(2, 1, 0x00, 0, 42));

        // Execute branch instruction
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u)); // Now at delay slot
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u)); // Branch target queued

        // Execute delay slot
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(42u)); // Delay slot executed
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1010u)); // Now at branch target
    }

    [Test]
    public void DelaySlot_BranchNotTaken_ContinuesSequentially()
    {
        // BE (branch if Z=1), but Z=0 -> not taken
        _cpu.State.ICC_Z = 0;

        _bus.WriteInstruction(0x1000, EncodeBicc(ConditionCodes.COND_E, 4));
        // Delay slot: ADD %g0, 99, %g2
        _bus.WriteInstruction(0x1004, EncodeF3Imm(2, 2, 0x00, 0, 99));

        // Execute branch (not taken)
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u)); // Sequential

        // Execute delay slot (always executes when not annulled)
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(99u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1008u)); // Continues past delay slot
    }

    [Test]
    public void AnnulBit_NotTaken_SkipsDelaySlot()
    {
        // BE,a (branch if Z=1, annul), Z=0 -> not taken, delay slot annulled
        _cpu.State.ICC_Z = 0;

        _bus.WriteInstruction(0x1000, EncodeBicc(ConditionCodes.COND_E, 4, annul: 1));
        // Delay slot that should be skipped:
        _bus.WriteInstruction(0x1004, EncodeF3Imm(2, 3, 0x00, 0, 77));
        // Instruction after delay slot:
        _bus.WriteInstruction(0x1008, EncodeF3Imm(2, 4, 0x00, 0, 88));

        // Execute branch (not taken, annul)
        _cpu.ExecuteOne();

        // Execute annulled delay slot (should be skipped)
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0u)); // NOT executed

        // Execute next instruction after delay slot
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 4), Is.EqualTo(88u)); // This executes
    }

    [Test]
    public void CALL_DelaySlot()
    {
        // CALL: op=01, disp30=2 (target = 0x1000 + 8 = 0x1008)
        _bus.WriteInstruction(0x1000, (1u << 30) | 2u);
        // Delay slot: ADD %g0, 55, %g1
        _bus.WriteInstruction(0x1004, EncodeF3Imm(2, 1, 0x00, 0, 55));

        // Execute CALL
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 15), Is.EqualTo(0x1000u)); // o7 = PC of CALL

        // Execute delay slot
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 1), Is.EqualTo(55u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1008u)); // At call target
    }

    [Test]
    public void JMPL_DelaySlot()
    {
        // Setup: %g1 = 0x2000 (target)
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // JMPL %g1, %o7: op=10, rd=15, op3=111000, rs1=1, i=1, simm13=0
        _bus.WriteInstruction(0x1000, (2u << 30) | (15u << 25) | (0x38u << 19) | (1u << 14) | (1u << 13));
        // Delay slot: ADD %g0, 33, %g2
        _bus.WriteInstruction(0x1004, EncodeF3Imm(2, 2, 0x00, 0, 33));

        // Execute JMPL
        _cpu.ExecuteOne();

        // Execute delay slot
        _cpu.ExecuteOne();
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 2), Is.EqualTo(33u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x2000u)); // At jump target
    }

    [Test]
    public void SequentialExecution_PC_NPC_Advance()
    {
        // Three NOPs
        _bus.WriteInstruction(0x1000, 0x01000000);
        _bus.WriteInstruction(0x1004, 0x01000000);
        _bus.WriteInstruction(0x1008, 0x01000000);

        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));

        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1008u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x100Cu));

        _cpu.ExecuteOne();
        Assert.That(_cpu.State.PC, Is.EqualTo(0x100Cu));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }
}
