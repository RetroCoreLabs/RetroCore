// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Comprehensive tests for SPARC floating-point instructions.
/// FPop1 (op3=0x34): FADDs, FSUBs, FMULs, FDIVs, FMOVs, FNEGs, FABSs, FSQRTs,
///   FiTOs, FsTOi, FsTOd, FdTOs, FSMULd.
/// FPop2 (op3=0x35): FCMPs, FCMPd, FCMPEs.
/// FP memory: LDF(0x20), LDDF(0x23), STF(0x24), STDF(0x27), LDFSR(0x21), STFSR(0x25).
///
/// FPU must be enabled: PSR_EF for v8, PSTATE_PEF for v9.
/// Reference: SPARC v8 manual Appendix B, Appendix N (IEEE 754).
/// </summary>
[TestFixture]
public class FloatingPointFullTests
{
    private TestBus _bus = null!;
    private SPARCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new SPARCCpu(_bus, CpuLevel.CY7C601);
        _cpu.State.PC = 0x1000;
        _cpu.State.NPC = 0x1004;
        _cpu.State.PSR |= CpuState.PSR_ET | CpuState.PSR_S | CpuState.PSR_EF;
        _cpu.State.TBR = 0xFF000000;
    }

    private void Execute(uint instruction)
    {
        _bus.WriteInstruction(_cpu.State.PC, instruction);
        _cpu.ExecuteOne();
    }

    private static uint EncodeFPop1(int rd, int rs1, int opf, int rs2)
    {
        return (2u << 30) | ((uint)rd << 25) | (0x34u << 19) | ((uint)rs1 << 14) | (((uint)opf & 0x1FF) << 5) | (uint)rs2;
    }

    private static uint EncodeFPop2(int rd, int rs1, int opf, int rs2)
    {
        return (2u << 30) | ((uint)rd << 25) | (0x35u << 19) | ((uint)rs1 << 14) | (((uint)opf & 0x1FF) << 5) | (uint)rs2;
    }

    private static uint EncodeLDF(int rd, int rs1, int offset)
    {
        return (3u << 30) | ((uint)rd << 25) | (0x20u << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)offset & 0x1FFFu);
    }

    private static uint EncodeSTF(int rd, int rs1, int offset)
    {
        return (3u << 30) | ((uint)rd << 25) | (0x24u << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)offset & 0x1FFFu);
    }

    private static uint FloatToUint(float f) => Unsafe.As<float, uint>(ref f);
    private static float UintToFloat(uint u) => Unsafe.As<uint, float>(ref u);

    private void WriteFloat(uint addr, float f)
    {
        uint bits = FloatToUint(f);
        _bus.WriteMemory32(addr, bits);
    }

    #region FPU Disabled Trap

    [Test]
    public void FPop1_FPUDisabled_Traps()
    {
        _cpu.State.PSR &= ~CpuState.PSR_EF; // Disable FPU
        Execute(EncodeFPop1(2, 0, 0x41, 1)); // FADDs
        // TT_FP_DISABLED = 0x04
        Assert.That(_cpu.State.PC, Is.EqualTo(0xFF000040u));
    }

    #endregion

    #region FADDs (opf=0x41) — Single-precision add

    [Test]
    public void FADDs_Basic()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.5f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.5f));
        Execute(EncodeFPop1(2, 0, 0x41, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(4.0f));
    }

    [Test]
    public void FADDs_NegativeNumbers()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(-3.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(1.0f));
        Execute(EncodeFPop1(2, 0, 0x41, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(-2.0f));
    }

    [Test]
    public void FADDs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x41, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fadds %f0, %f1, %f2"));
    }

    #endregion

    #region FSUBs (opf=0x45)

    [Test]
    public void FSUBs_Basic()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(5.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.0f));
        Execute(EncodeFPop1(2, 0, 0x45, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(3.0f));
    }

    [Test]
    public void FSUBs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x45, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fsubs %f0, %f1, %f2"));
    }

    #endregion

    #region FMULs (opf=0x49)

    [Test]
    public void FMULs_Basic()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(3.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(4.0f));
        Execute(EncodeFPop1(2, 0, 0x49, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(12.0f));
    }

    [Test]
    public void FMULs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x49, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fmuls %f0, %f1, %f2"));
    }

    #endregion

    #region FDIVs (opf=0x4D)

    [Test]
    public void FDIVs_Basic()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(10.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.0f));
        Execute(EncodeFPop1(2, 0, 0x4D, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(5.0f));
    }

    [Test]
    public void FDIVs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x4D, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fdivs %f0, %f1, %f2"));
    }

    #endregion

    #region FMOVs (opf=0x01) — unary

    [Test]
    public void FMOVs_CopiesRegister()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(42.0f));
        Execute(EncodeFPop1(2, 0, 0x01, 1)); // FMOVs %f1, %f2
        Assert.That(RegisterAccess.ReadFReg(ref _cpu.State, 2), Is.EqualTo(FloatToUint(42.0f)));
    }

    [Test]
    public void FMOVs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x01, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fmovs %f1, %f2"));
    }

    #endregion

    #region FNEGs (opf=0x05) — unary

    [Test]
    public void FNEGs_NegatesValue()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(3.14f));
        Execute(EncodeFPop1(2, 0, 0x05, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(-3.14f));
    }

    [Test]
    public void FNEGs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x05, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fnegs %f1, %f2"));
    }

    #endregion

    #region FABSs (opf=0x09) — unary

    [Test]
    public void FABSs_AbsoluteValue()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(-7.0f));
        Execute(EncodeFPop1(2, 0, 0x09, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(7.0f));
    }

    [Test]
    public void FABSs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x09, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fabss %f1, %f2"));
    }

    #endregion

    #region FSQRTs (opf=0x29) — unary

    [Test]
    public void FSQRTs_Basic()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(9.0f));
        Execute(EncodeFPop1(2, 0, 0x29, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(3.0f));
    }

    [Test]
    public void FSQRTs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0x29, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fsqrts %f1, %f2"));
    }

    #endregion

    #region FiTOs (opf=0xC4) — Integer to Single conversion

    [Test]
    public void FiTOs_ConvertsIntToFloat()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, 42); // integer 42
        Execute(EncodeFPop1(2, 0, 0xC4, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(42.0f));
    }

    [Test]
    public void FiTOs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0xC4, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fitos %f1, %f2"));
    }

    #endregion

    #region FsTOi (opf=0xD1) — Single to Integer conversion

    [Test]
    public void FsTOi_ConvertsFloatToInt()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(7.9f));
        Execute(EncodeFPop1(2, 0, 0xD1, 1));
        // Truncates toward zero → 7
        Assert.That(RegisterAccess.ReadFReg(ref _cpu.State, 2), Is.EqualTo(7u));
    }

    [Test]
    public void FsTOi_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0xD1, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fstoi %f1, %f2"));
    }

    #endregion

    #region FCMPs (opf=0x51) — Single-precision compare

    // FCC is in FSR bits [11:10]: 0=equal, 1=less, 2=greater, 3=unordered
    private int GetFCC() => (int)((_cpu.State.FSR >> 10) & 0x3);

    [Test]
    public void FCMPs_Equal()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(1.0f));
        Execute(EncodeFPop2(0, 0, 0x51, 1));
        Assert.That(GetFCC(), Is.EqualTo(0)); // 0 = equal
    }

    [Test]
    public void FCMPs_LessThan()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.0f));
        Execute(EncodeFPop2(0, 0, 0x51, 1));
        Assert.That(GetFCC(), Is.EqualTo(1)); // 1 = less than
    }

    [Test]
    public void FCMPs_GreaterThan()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(3.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(1.0f));
        Execute(EncodeFPop2(0, 0, 0x51, 1));
        Assert.That(GetFCC(), Is.EqualTo(2)); // 2 = greater than
    }

    [Test]
    public void FCMPs_DisassemblyV8()
    {
        uint instr = EncodeFPop2(0, 0, 0x51, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fcmps %f0, %f1"));
    }

    #endregion

    #region LDF (op3=0x20) — Load Float

    [Test]
    public void LDF_LoadsSingleFloat()
    {
        WriteFloat(0x2000, 3.14f);
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(EncodeLDF(0, 1, 0));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 0)), Is.EqualTo(3.14f));
    }

    [Test]
    public void LDF_DisassemblyV8()
    {
        uint instr = EncodeLDF(2, 3, 0x10);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldf [%g3 + 0x10], %f2"));
    }

    #endregion

    #region STF (op3=0x24) — Store Float

    [Test]
    public void STF_StoresSingleFloat()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 2, FloatToUint(2.718f));
        RegisterAccess.WriteReg(ref _cpu.State, 1, 0x2000);
        Execute(EncodeSTF(2, 1, 0));
        Assert.That(UintToFloat(_bus.ReadMemory32(0x2000)), Is.EqualTo(2.718f));
    }

    [Test]
    public void STF_DisassemblyV8()
    {
        uint instr = EncodeSTF(2, 3, 0);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stf %f2, [%g3]"));
    }

    #endregion

    #region Disassembly — additional FPop mnemonics

    [Test]
    public void FADDd_DisassemblyV8()
    {
        uint instr = EncodeFPop1(4, 0, 0x42, 2);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("faddd %f0, %f2, %f4"));
    }

    [Test]
    public void FMULd_DisassemblyV8()
    {
        uint instr = EncodeFPop1(4, 0, 0x4A, 2);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fmuld %f0, %f2, %f4"));
    }

    [Test]
    public void FSMULd_DisassemblyV8()
    {
        uint instr = EncodeFPop1(4, 0, 0x69, 2);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fsmuld %f0, %f2, %f4"));
    }

    [Test]
    public void FCMPd_DisassemblyV8()
    {
        uint instr = EncodeFPop2(0, 0, 0x52, 2);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fcmpd %f0, %f2"));
    }

    [Test]
    public void FCMPEs_DisassemblyV8()
    {
        uint instr = EncodeFPop2(0, 0, 0x55, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fcmpes %f0, %f1"));
    }

    [Test]
    public void FsTOd_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0xC9, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fstod %f1, %f2"));
    }

    [Test]
    public void FdTOs_DisassemblyV8()
    {
        uint instr = EncodeFPop1(2, 0, 0xC6, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("fdtos %f1, %f2"));
    }

    [Test]
    public void UnknownFPop_FallsBack()
    {
        // Unknown opf → generic format with opf hex
        uint instr = EncodeFPop1(2, 0, 0xFF, 1);
        string result = InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601);
        Assert.That(result, Does.Contain("opf=0x0FF"));
    }

    #endregion

    #region Double-precision execution

    private static ulong DoubleToUlong(double d) => Unsafe.As<double, ulong>(ref d);
    private static double UlongToDouble(ulong u) => Unsafe.As<ulong, double>(ref u);

    private void WriteDouble(int freg, double val)
    {
        RegisterAccess.WriteFRegDouble(ref _cpu.State, freg, DoubleToUlong(val));
    }

    private double ReadDouble(int freg)
    {
        return UlongToDouble(RegisterAccess.ReadFRegDouble(ref _cpu.State, freg));
    }

    [Test]
    public void FADDd_Execution()
    {
        WriteDouble(0, 1.5);
        WriteDouble(2, 2.5);
        Execute(EncodeFPop1(4, 0, 0x42, 2)); // FADDd %f0, %f2, %f4
        Assert.That(ReadDouble(4), Is.EqualTo(4.0));
    }

    [Test]
    public void FSUBd_Execution()
    {
        WriteDouble(0, 10.0);
        WriteDouble(2, 3.0);
        Execute(EncodeFPop1(4, 0, 0x46, 2)); // FSUBd %f0, %f2, %f4
        Assert.That(ReadDouble(4), Is.EqualTo(7.0));
    }

    [Test]
    public void FMULd_Execution()
    {
        WriteDouble(0, 3.0);
        WriteDouble(2, 4.0);
        Execute(EncodeFPop1(4, 0, 0x4A, 2)); // FMULd %f0, %f2, %f4
        Assert.That(ReadDouble(4), Is.EqualTo(12.0));
    }

    [Test]
    public void FDIVd_Execution()
    {
        WriteDouble(0, 15.0);
        WriteDouble(2, 3.0);
        Execute(EncodeFPop1(4, 0, 0x4E, 2)); // FDIVd %f0, %f2, %f4
        Assert.That(ReadDouble(4), Is.EqualTo(5.0));
    }

    [Test]
    public void FSQRTd_Execution()
    {
        WriteDouble(2, 16.0);
        Execute(EncodeFPop1(4, 0, 0x2A, 2)); // FSQRTd %f2, %f4
        Assert.That(ReadDouble(4), Is.EqualTo(4.0));
    }

    [Test]
    public void FsTOd_Execution()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(3.14f));
        Execute(EncodeFPop1(2, 0, 0xC9, 1)); // FsTOd %f1, %f2
        Assert.That(ReadDouble(2), Is.EqualTo((double)3.14f).Within(0.001));
    }

    [Test]
    public void FdTOs_Execution()
    {
        WriteDouble(2, 2.718);
        Execute(EncodeFPop1(4, 0, 0xC6, 2)); // FdTOs %f2, %f4
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 4)),
            Is.EqualTo(2.718f).Within(0.001f));
    }

    [Test]
    public void FSMULd_Execution()
    {
        // FSMULd: single × single → double
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(3.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(4.0f));
        Execute(EncodeFPop1(2, 0, 0x69, 1)); // FSMULd %f0, %f1, %f2
        Assert.That(ReadDouble(2), Is.EqualTo(12.0));
    }

    #endregion

    #region FCMPs → FBfcc integration sequences

    // Encoding helper for FBfcc
    private static uint EncodeFBfcc(int cond, int disp22Words)
    {
        return ((uint)cond << 25) | (6u << 22) | ((uint)disp22Words & 0x3FFFFFu);
    }

    [Test]
    public void FCMPs_ThenFBE_Taken()
    {
        // Compare equal values, then FBE should branch
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(1.0f));

        // FCMPs at PC=0x1000
        _bus.WriteInstruction(0x1000, EncodeFPop2(0, 0, 0x51, 1));
        // FBE +0x10 at PC=0x1004
        _bus.WriteInstruction(0x1004, EncodeFBfcc(9, 4)); // cond=9=fbe, +16 bytes
        // NOP in delay slot at PC=0x1008
        _bus.WriteInstruction(0x1008, 0x01000000);

        _cpu.ExecuteOne(); // FCMPs → sets FCC=0 (equal)
        _cpu.ExecuteOne(); // FBE → taken, PC=0x1008, NPC=0x1014
        _cpu.ExecuteOne(); // NOP delay slot

        Assert.That(_cpu.State.PC, Is.EqualTo(0x1014u), "FBE should branch after FCMPs equal");
    }

    [Test]
    public void FCMPs_ThenFBL_Taken()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(2.0f));

        _bus.WriteInstruction(0x1000, EncodeFPop2(0, 0, 0x51, 1)); // FCMPs
        _bus.WriteInstruction(0x1004, EncodeFBfcc(4, 4)); // FBL +16
        _bus.WriteInstruction(0x1008, 0x01000000); // NOP

        _cpu.ExecuteOne(); // FCMPs → FCC=1 (less)
        _cpu.ExecuteOne(); // FBL → taken
        _cpu.ExecuteOne(); // NOP

        Assert.That(_cpu.State.PC, Is.EqualTo(0x1014u));
    }

    [Test]
    public void FCMPs_ThenFBG_NotTaken()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(1.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(1.0f)); // equal

        _bus.WriteInstruction(0x1000, EncodeFPop2(0, 0, 0x51, 1)); // FCMPs
        _bus.WriteInstruction(0x1004, EncodeFBfcc(6, 4)); // FBG +16
        _bus.WriteInstruction(0x1008, 0x01000000); // NOP

        _cpu.ExecuteOne(); // FCMPs → FCC=0 (equal, not greater)
        _cpu.ExecuteOne(); // FBG → not taken
        _cpu.ExecuteOne(); // NOP

        Assert.That(_cpu.State.PC, Is.EqualTo(0x100Cu), "FBG should not branch on equal");
    }

    #endregion

    #region FP load/store disassembly

    [Test]
    public void LDDF_DisassemblyV8()
    {
        // LDDF [%g3 + 0x10], %f4: op=11, rd=4, op3=100011, rs1=3, i=1, simm13=0x10
        uint instr = (3u << 30) | (4u << 25) | (0x23u << 19) | (3u << 14) | (1u << 13) | 0x10u;
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("lddf [%g3 + 0x10], %f4"));
    }

    [Test]
    public void STDF_DisassemblyV8()
    {
        // STDF %f4, [%g3]: op=11, rd=4, op3=100111, rs1=3, i=1, simm13=0
        uint instr = (3u << 30) | (4u << 25) | (0x27u << 19) | (3u << 14) | (1u << 13);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stdf %f4, [%g3]"));
    }

    [Test]
    public void LDFSR_DisassemblyV8()
    {
        uint instr = (3u << 30) | (0u << 25) | (0x21u << 19) | (3u << 14) | (1u << 13) | 0x10u;
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("ldfsr [%g3 + 0x10], %f0"));
    }

    [Test]
    public void STFSR_DisassemblyV8()
    {
        uint instr = (3u << 30) | (0u << 25) | (0x25u << 19) | (3u << 14) | (1u << 13);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stfsr %f0, [%g3]"));
    }

    [Test]
    public void STDFQ_DisassemblyV8()
    {
        uint instr = (3u << 30) | (0u << 25) | (0x26u << 19) | (3u << 14) | (1u << 13);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.CY7C601),
            Is.EqualTo("stdfq %f0, [%g3]"));
    }

    #endregion

    #region FP edge cases

    [Test]
    public void FADDs_ZeroPlusZero()
    {
        RegisterAccess.WriteFReg(ref _cpu.State, 0, FloatToUint(0.0f));
        RegisterAccess.WriteFReg(ref _cpu.State, 1, FloatToUint(0.0f));
        Execute(EncodeFPop1(2, 0, 0x41, 1));
        Assert.That(UintToFloat(RegisterAccess.ReadFReg(ref _cpu.State, 2)), Is.EqualTo(0.0f));
    }

    #endregion

    #region v9 FP disassembly — same mnemonics

    [Test]
    public void FADDs_DisassemblyV9_SameName()
    {
        uint instr = EncodeFPop1(2, 0, 0x41, 1);
        Assert.That(InstructionFormatter.Disassemble(0x1000, instr, CpuLevel.STP1030),
            Is.EqualTo("fadds %f0, %f1, %f2"));
    }

    #endregion
}
