// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

[TestFixture]
public class V9Tests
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
        // v9: enable traps via PSTATE.IE
        _cpu.State.PSTATE |= CpuState.PSTATE_PEF; // Enable FPU
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private static uint EncodeF3Imm(int op, int rd, int op3, int rs1, int simm13)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF));
    }

    private static uint EncodeF3Reg(int op, int rd, int op3, int rs1, int rs2)
    {
        return (uint)(((uint)op << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (uint)rs2);
    }

    // Format 3 memory: op=11, rd, op3, rs1, i=1, simm13
    private static uint EncodeMemImm(int rd, int op3, int rs1, int simm13)
    {
        return (uint)((3u << 30) | ((uint)rd << 25) | ((uint)op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF));
    }

    [Test]
    public void Version_Is9()
    {
        Assert.That(_cpu.State.Version, Is.EqualTo(9));
        Assert.That(_cpu.State.NWindows, Is.EqualTo(8));
    }

    [Test]
    public void VER_Register()
    {
        // MANUF=0x003E, IMPL=0x0010, MAXWIN=7
        Assert.That((_cpu.State.VER >> 48) & 0xFFFF, Is.EqualTo(0x003Eu));
        Assert.That((_cpu.State.VER >> 32) & 0xFFFF, Is.EqualTo(0x0010u));
        Assert.That(_cpu.State.VER & 0x1F, Is.EqualTo(7u));
    }

    [Test]
    public void MULX_64BitMultiply()
    {
        // MULX %g1, %g2, %g3: g3 = g1 * g2 (64-bit)
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x100000000UL);
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 3);
        Execute(EncodeF3Reg(2, 3, 0x09, 1, 2));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(0x300000000UL));
    }

    [Test]
    public void MULX_SmallValues()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 7);
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 6);
        Execute(EncodeF3Reg(2, 3, 0x09, 1, 2));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(42UL));
    }

    [Test]
    public void SDIVX_Signed64Divide()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, unchecked((ulong)-100L));
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 10);
        Execute(EncodeF3Reg(2, 3, 0x2D, 1, 2));
        Assert.That((long)RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(-10L));
    }

    [Test]
    public void UDIVX_Unsigned64Divide()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0x200000000UL);
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 2);
        Execute(EncodeF3Reg(2, 3, 0x0D, 1, 2));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(0x100000000UL));
    }

    [Test]
    public void POPC_PopulationCount()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0xFF00FF00FF00FF00UL);
        // POPC rs2=%g1: op=10, rd=2, op3=101110, rs1=0, i=0, rs2=1
        Execute(EncodeF3Reg(2, 2, 0x2E, 0, 1));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(32UL));
    }

    [Test]
    public void LDX_Load64()
    {
        // Store a 64-bit value at 0x2000
        _bus.WriteMemory32(0x2000, 0xDEADBEEF);
        _bus.WriteMemory32(0x2004, 0xCAFEBABE);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);

        // LDX [%g1], %g2: op=11, rd=2, op3=001011, rs1=1, i=1, simm13=0
        Execute(EncodeMemImm(2, 0x0B, 1, 0));
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(0xDEADBEEFCAFEBABEUL));
    }

    [Test]
    public void STX_Store64()
    {
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 0x1122334455667788UL);

        // STX %g2, [%g1]: op=11, rd=2, op3=001110, rs1=1, i=1, simm13=0
        Execute(EncodeMemImm(2, 0x0E, 1, 0));
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0x11223344u));
        Assert.That(_bus.ReadMemory32(0x2004), Is.EqualTo(0x55667788u));
    }

    [Test]
    public void BPcc_ICC_BranchTaken()
    {
        // Set ICC Z flag
        _cpu.State.ICC_Z = 1;
        _cpu.State.CCR = (byte)((_cpu.State.CCR & 0xF0) | CpuState.CCR_ICC_Z);

        // BPcc be,icc +16: op=00, a=0, cond=0001(BE), op2=001, cc=00(icc), p=1, disp19=4
        // 00 0 0001 001 00 1 0000000000000000100
        uint bpcc = (0u << 30) | (0u << 29) | (1u << 25) | (1u << 22) | (0u << 20) | (1u << 19) | 4u;
        Execute(bpcc);

        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u)); // 0x1000 + 16
    }

    [Test]
    public void BPcc_XCC_BranchTaken()
    {
        // Set XCC Z flag (bit 6 of CCR)
        _cpu.State.CCR = CpuState.CCR_XCC_Z;

        // BPcc be,xcc +16: op=00, a=0, cond=0001(BE), op2=001, cc=10(xcc), p=1, disp19=4
        uint bpcc = (0u << 30) | (0u << 29) | (1u << 25) | (1u << 22) | (2u << 20) | (1u << 19) | 4u;
        Execute(bpcc);

        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1010u));
    }

    [Test]
    public void BPcc_XCC_NotTaken()
    {
        // XCC Z clear
        _cpu.State.CCR = 0;

        uint bpcc = (0u << 30) | (0u << 29) | (1u << 25) | (1u << 22) | (2u << 20) | (1u << 19) | 4u;
        Execute(bpcc);

        // Should advance normally
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1004u));
        Assert.That(_cpu.State.NPC, Is.EqualTo(0x1008u));
    }

    [Test]
    public void MOVcc_ICC_Taken()
    {
        _cpu.State.ICC_Z = 1;
        _cpu.State.CCR = CpuState.CCR_ICC_Z;

        // MOVcc: op=10, rd=2, op3=101100, cc2=0, cond=0001(E), i=1, cc10=00(icc), simm11=42
        // 10 00010 101100 0 0001 1 00 00000101010
        uint movcc = (2u << 30) | (2u << 25) | (0x2Cu << 19)
            | (0u << 18) | (1u << 14) | (1u << 13) | (0u << 11) | 42u;
        Execute(movcc);

        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(42UL));
    }

    [Test]
    public void MOVcc_ICC_NotTaken()
    {
        _cpu.State.ICC_Z = 0;
        _cpu.State.CCR = 0;
        RegisterAccess.WriteReg64(ref _cpu.State, 2, 99);

        uint movcc = (2u << 30) | (2u << 25) | (0x2Cu << 19)
            | (0u << 18) | (1u << 14) | (1u << 13) | (0u << 11) | 42u;
        Execute(movcc);

        // Value should NOT change
        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 2), Is.EqualTo(99UL));
    }

    [Test]
    public void MOVr_BRZ_Taken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 0); // rs1 = 0 -> BRZ taken

        // MOVr: op=10, rd=3, op3=101111, rs1=1, i=1, rcond=001(BRZ), simm10=77
        // 10 00011 101111 00001 1 001 0001001101
        uint movr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (1u << 10) | 77u;
        Execute(movr);

        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(77UL));
    }

    [Test]
    public void MOVr_BRZ_NotTaken()
    {
        RegisterAccess.WriteReg64(ref _cpu.State, 1, 5); // rs1 != 0 -> BRZ not taken
        RegisterAccess.WriteReg64(ref _cpu.State, 3, 99);

        uint movr = (2u << 30) | (3u << 25) | (0x2Fu << 19)
            | (1u << 14) | (1u << 13) | (1u << 10) | 77u;
        Execute(movr);

        Assert.That(RegisterAccess.ReadReg64(ref _cpu.State, 3), Is.EqualTo(99UL));
    }

    [Test]
    public void CASA_CompareAndSwap_Match()
    {
        _bus.WriteMemory32(0x2000, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000); // rs1 = address
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xAAAAAAAA); // rs2 = compare value
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB); // rd = swap value

        // CASA [%g1] ASI, %g2, %g3: op=11, rd=3, op3=111100, rs1=1, i=0, asi=0x80, rs2=2
        uint casa = (3u << 30) | (3u << 25) | (0x3Cu << 19) | (1u << 14) | (0x80u << 5) | 2u;
        Execute(casa);

        // Memory should have the swap value
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xBBBBBBBBu));
        // rd should have old memory value
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xAAAAAAAAu));
    }

    [Test]
    public void CASA_CompareAndSwap_NoMatch()
    {
        _bus.WriteMemory32(0x2000, 0xAAAAAAAA);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        RegisterAccess.WriteReg(ref _cpu.State, 2, 0xCCCCCCCC); // Different from memory
        RegisterAccess.WriteReg(ref _cpu.State, 3, 0xBBBBBBBB);

        uint casa = (3u << 30) | (3u << 25) | (0x3Cu << 19) | (1u << 14) | (0x80u << 5) | 2u;
        Execute(casa);

        // Memory should NOT change
        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(0xAAAAAAAAu));
        // rd gets old memory value
        Assert.That(RegisterAccess.ReadReg(ref _cpu.State, 3), Is.EqualTo(0xAAAAAAAAu));
    }
}
