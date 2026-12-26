//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   RISC-V ISA Manual release 20260120, Vol I chapter "RV64I Base Integer Instruction Set"
//   and the "RV64M" section of the M chapter.
//

using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// RV64I and RV64M: the W instructions, doubleword loads and stores, 6-bit shifts and the
/// 64-bit products, each checked against the rule in the manual.
/// </summary>
[TestFixture]
public class CpuRiscVRv64InstructionTests : CpuRiscVTestFixture
{
    private const uint OP = 0x33, OP_IMM = 0x13, OP_32 = 0x3B, OP_IMM_32 = 0x1B, LOAD = 0x03, STORE = 0x23;
    private const uint M_FUNCT7 = 0x01;
    private const uint ILLEGAL_INSTRUCTION = 2, LOAD_ACCESS_FAULT = 5, STORE_ACCESS_FAULT = 7;

    [SetUp]
    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus, CpuLevel.RV64IM);
        _cpu.Reset();
        _cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
    }

    // ── Construction ───────────────────────────────────────────

    [Test]
    public void Rv64Preset_HasRv64Width()
    {
        Assert.That(_cpu.Xlen, Is.EqualTo(Xlen.Rv64));
        Assert.That(_cpu.Instructionset, Is.SameAs(RiscVInstructionset.For(Xlen.Rv64, _cpu.EnabledExtensions)));
        Assert.That(new CpuRiscV(new TestBus(4096)).Xlen, Is.EqualTo(Xlen.Rv32));
    }

    [Test]
    public void Table_ForBothWidthsAtOnce_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RiscVInstructionset.For(Xlen.Any, IsaExtensions.None));
    }

    [TestCase(CpuLevel.RV64GC)]
    public void Rv64Preset_Gc_BuildsAtRv64(CpuLevel level)
    {
        // It threw until F and D were implemented.
        CpuRiscV cpu = new CpuRiscV(new TestBus(4096), level);
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MISA) >> 62, Is.EqualTo(2ul), "misa.MXL = 2, RV64");
    }

    [Test]
    public void Rv32Table_HasNoRv64Instructions()
    {
        RiscVInstructionset rv32 = RiscVInstructionset.For(Xlen.Rv32, IsaExtensions.M);
        Assert.That(rv32.Decode(EncI(OP_IMM_32, 5, 0, 6, 1)), Is.Null, "addiw");
        Assert.That(rv32.Decode(EncI(LOAD, 5, 0b011, 6, 0)), Is.Null, "ld");
        Assert.That(rv32.Decode(EncR(OP_32, 5, 0, 6, 7, M_FUNCT7)), Is.Null, "mulw");
        Assert.That(RiscVInstructionset.For(Xlen.Rv64, IsaExtensions.M).Decode(EncI(LOAD, 5, 0b011, 6, 0))!.Mnemonic, Is.EqualTo("ld"));
    }

    // ── Immediate shifts: 6-bit shamt in RV64, 5-bit in RV32 ────

    [Test]
    public void Slli_Shamt40_ShiftsAll64Bits()
    {
        SetX64(6, 0x1);
        LoadAndExecute(EncI(OP_IMM, 5, 0b001, 6, 40));
        Assert.That(GetX64(5), Is.EqualTo(1ul << 40));
    }

    [Test]
    public void Srai_Shamt63_KeepsOnlyTheSign()
    {
        SetX64(6, 0x8000_0000_0000_0000ul);
        LoadAndExecute(EncI(OP_IMM, 5, 0b101, 6, 0x400 | 63));
        Assert.That(GetX64(5), Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void Srli_Shamt32_ShiftsInZeros()
    {
        SetX64(6, 0xFFFF_FFFF_0000_0000ul);
        LoadAndExecute(EncI(OP_IMM, 5, 0b101, 6, 32));
        Assert.That(GetX64(5), Is.EqualTo(0x0000_0000_FFFF_FFFFul));
    }

    [Test]
    public void Slli_Shamt32_IsIllegalInRv32()
    {
        CpuRiscV cpu = new CpuRiscV(_bus, CpuLevel.RV32IM);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        _bus.WriteMemory32(0, EncI(OP_IMM, 5, 0b001, 6, 32));
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(ILLEGAL_INSTRUCTION));
    }

    // ── 64-bit register-register ───────────────────────────────

    [Test]
    public void Add_CarriesIntoTheUpperWord()
    {
        SetX64(6, 0xFFFF_FFFFul);
        SetX64(7, 1);
        LoadAndExecute(EncR(OP, 5, 0, 6, 7, 0));
        Assert.That(GetX64(5), Is.EqualTo(0x1_0000_0000ul));
    }

    [Test]
    public void Sll_UsesSixBitsOfRs2()
    {
        SetX64(6, 1);
        SetX64(7, 0x7F);   // low 6 bits = 63
        LoadAndExecute(EncR(OP, 5, 0b001, 6, 7, 0));
        Assert.That(GetX64(5), Is.EqualTo(1ul << 63));
    }

    [Test]
    public void Sltu_ComparesAll64Bits()
    {
        SetX64(6, 0x1_0000_0000ul);
        SetX64(7, 0xFFFF_FFFFul);
        LoadAndExecute(EncR(OP, 5, 0b011, 6, 7, 0));
        Assert.That(GetX64(5), Is.EqualTo(0ul));
    }

    [Test]
    public void Lui_SignExtendsTo64Bits()
    {
        LoadAndExecute(EncU(0x37, 5, unchecked((int)0x8000_0000)));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul));
    }

    // ── W instructions: low 32 bits, result sign-extended ────────

    [Test]
    public void Addiw_WrapsAt32BitsAndSignExtends()
    {
        SetX64(6, 0x0000_0001_7FFF_FFFFul);
        LoadAndExecute(EncI(OP_IMM_32, 5, 0, 6, 1));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul));
    }

    [Test]
    public void Addiw_Zero_IsSextW()
    {
        SetX64(6, 0x1234_5678_FFFF_FFFFul);
        LoadAndExecute(EncI(OP_IMM_32, 5, 0, 6, 0));
        Assert.That(GetX64(5), Is.EqualTo(ulong.MaxValue));
    }

    [Test]
    public void Slliw_SignExtendsBit31()
    {
        SetX64(6, 1);
        LoadAndExecute(EncI(OP_IMM_32, 5, 0b001, 6, 31));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul));
    }

    [Test]
    public void Slliw_ImmBit5Set_IsIllegal()
    {
        LoadAndExecute(EncI(OP_IMM_32, 5, 0b001, 6, 32));
        Assert.That(Mcause(), Is.EqualTo(ILLEGAL_INSTRUCTION));
    }

    [Test]
    public void Srliw_IgnoresTheUpperWord()
    {
        SetX64(6, 0xFFFF_FFFF_8000_0000ul);
        LoadAndExecute(EncI(OP_IMM_32, 5, 0b101, 6, 31));
        Assert.That(GetX64(5), Is.EqualTo(1ul));
    }

    [Test]
    public void Srliw_ShamtZero_SignExtends()
    {
        SetX64(6, 0x0000_0000_8000_0000ul);
        LoadAndExecute(EncI(OP_IMM_32, 5, 0b101, 6, 0));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul));
    }

    [Test]
    public void Sraiw_ShiftsInBit31()
    {
        SetX64(6, 0x0000_0000_8000_0000ul);
        LoadAndExecute(EncI(OP_IMM_32, 5, 0b101, 6, 0x400 | 4));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_F800_0000ul));
    }

    [Test]
    public void Addw_And_Subw_Wrap()
    {
        SetX64(6, 0x7FFF_FFFFul);
        SetX64(7, 1);
        LoadAndExecute(EncR(OP_32, 5, 0, 6, 7, 0));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul), "addw");
        LoadAndExecute(EncR(OP_32, 5, 0, 7, 6, 0x20));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0002ul), "subw: 1 - 0x7FFFFFFF");
    }

    [Test]
    public void Sllw_Srlw_Sraw_UseFiveBitsOfRs2()
    {
        SetX64(6, 0x0000_0000_8000_0001ul);
        SetX64(7, 0x21);   // low 5 bits = 1
        LoadAndExecute(EncR(OP_32, 5, 0b001, 6, 7, 0));
        Assert.That(GetX64(5), Is.EqualTo(2ul), "sllw");
        LoadAndExecute(EncR(OP_32, 5, 0b101, 6, 7, 0));
        Assert.That(GetX64(5), Is.EqualTo(0x4000_0000ul), "srlw");
        LoadAndExecute(EncR(OP_32, 5, 0b101, 6, 7, 0x20));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_C000_0000ul), "sraw");
    }

    // ── Loads and stores ───────────────────────────────────────

    [Test]
    public void Sd_Then_Ld_RoundTrips64Bits()
    {
        SetX64(6, 0x100);
        SetX64(7, 0x0123_4567_89AB_CDEFul);
        LoadAndExecute(EncS(STORE, 0b011, 6, 7, 8));
        Assert.That(_bus.ReadMemory32(0x108), Is.EqualTo(0x89AB_CDEFu), "low word first");
        Assert.That(_bus.ReadMemory32(0x10C), Is.EqualTo(0x0123_4567u));
        LoadAndExecute(EncI(LOAD, 5, 0b011, 6, 8));
        Assert.That(GetX64(5), Is.EqualTo(0x0123_4567_89AB_CDEFul));
    }

    [Test]
    public void Lw_SignExtends_Lwu_ZeroExtends()
    {
        _bus.WriteMemory32(0x200, 0x8000_0000u);
        SetX64(6, 0x200);
        LoadAndExecute(EncI(LOAD, 5, 0b010, 6, 0));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul), "lw");
        LoadAndExecute(EncI(LOAD, 5, 0b110, 6, 0));
        Assert.That(GetX64(5), Is.EqualTo(0x0000_0000_8000_0000ul), "lwu");
    }

    [Test]
    public void Ld_Misaligned_LoadsInHardware()
    {
        for (uint i = 0; i < 16; i++) _bus.WriteMemory(0x300 + i, (byte)(0x10 + i));
        SetX64(6, 0x303);
        LoadAndExecute(EncI(LOAD, 5, 0b011, 6, 0));
        Assert.That(GetX64(5), Is.EqualTo(0x1A19_1817_1615_1413ul));
    }

    [Test]
    public void Sd_Misaligned_StoresInHardware()
    {
        SetX64(6, 0x405);
        SetX64(7, 0x8877_6655_4433_2211ul);
        LoadAndExecute(EncS(STORE, 0b011, 6, 7, 0));
        for (uint i = 0; i < 8; i++)
        {
            Assert.That(_bus.ReadMemory(0x405 + i), Is.EqualTo((byte)(0x11 * (i + 1))), "byte " + i);
        }
    }

    [Test]
    public void Load_AboveThe32BitAddressSpace_IsAnAccessFault()
    {
        SetX64(6, 0x1_0000_0000ul);
        SetX64(5, 0x55);
        LoadAndExecute(EncI(LOAD, 5, 0b011, 6, 0));
        Assert.That(Mcause(), Is.EqualTo(LOAD_ACCESS_FAULT));
        Assert.That(GetX64(5), Is.EqualTo(0x55ul), "rd unchanged");
    }

    [Test]
    public void Store_AboveThe32BitAddressSpace_IsAnAccessFault()
    {
        SetX64(6, 0xFFFF_FFFF_FFFF_FFF0ul);
        LoadAndExecute(EncS(STORE, 0b010, 6, 7, 0));
        Assert.That(Mcause(), Is.EqualTo(STORE_ACCESS_FAULT));
    }

    [Test]
    public void Rv32Address_WrapsAt32Bits()
    {
        // In RV32, 0xFFFFFFFC + 8 is 4.
        CpuRiscV cpu = new CpuRiscV(_bus, CpuLevel.RV32IM);
        cpu.Reset();
        _bus.WriteMemory32(4, 0xCAFEF00Du);
        Unsafe.Add(ref cpu.Registers.State.X0, 6) = 0xFFFF_FFFF_FFFF_FFFCul;   // RV32 -4, sign-extended
        _bus.WriteMemory32(0, EncI(LOAD, 5, 0b010, 6, 8));
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();
        Assert.That((uint)cpu.Registers.State.X5, Is.EqualTo(0xCAFEF00Du));
    }

    // ── RV64M ──────────────────────────────────────────────────

    [TestCase(0xFFFF_FFFF_FFFF_FFFFul, 0xFFFF_FFFF_FFFF_FFFFul, 0ul)]
    [TestCase(0x8000_0000_0000_0000ul, 0x8000_0000_0000_0000ul, 0x4000_0000_0000_0000ul)]
    [TestCase(0x7FFF_FFFF_FFFF_FFFFul, 0x7FFF_FFFF_FFFF_FFFFul, 0x3FFF_FFFF_FFFF_FFFFul)]
    public void Mulh_Is128BitSigned(ulong a, ulong b, ulong high)
    {
        SetX64(6, a);
        SetX64(7, b);
        LoadAndExecute(EncR(OP, 5, 0b001, 6, 7, M_FUNCT7));
        Assert.That(GetX64(5), Is.EqualTo(high));
    }

    [TestCase(0xFFFF_FFFF_FFFF_FFFFul, 0xFFFF_FFFF_FFFF_FFFFul, 0xFFFF_FFFF_FFFF_FFFFul)]
    [TestCase(2ul, 0x8000_0000_0000_0000ul, 1ul)]
    public void Mulhsu_SignedTimesUnsigned(ulong a, ulong b, ulong high)
    {
        SetX64(6, a);
        SetX64(7, b);
        LoadAndExecute(EncR(OP, 5, 0b010, 6, 7, M_FUNCT7));
        Assert.That(GetX64(5), Is.EqualTo(high));
    }

    [Test]
    public void Mulhu_IsUnsigned()
    {
        SetX64(6, ulong.MaxValue);
        SetX64(7, ulong.MaxValue);
        LoadAndExecute(EncR(OP, 5, 0b011, 6, 7, M_FUNCT7));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_FFFF_FFFEul));
    }

    [Test]
    public void Div_Overflow_GivesTheDividend()
    {
        SetX64(6, 0x8000_0000_0000_0000ul);
        SetX64(7, ulong.MaxValue);
        LoadAndExecute(EncR(OP, 5, 0b100, 6, 7, M_FUNCT7));
        Assert.That(GetX64(5), Is.EqualTo(0x8000_0000_0000_0000ul));
    }

    [Test]
    public void Mulw_KeepsLow32BitsSignExtended()
    {
        SetX64(6, 0x1_0001_0000ul);
        SetX64(7, 0x8000ul);
        LoadAndExecute(EncR(OP_32, 5, 0, 6, 7, M_FUNCT7));
        Assert.That(GetX64(5), Is.EqualTo(0xFFFF_FFFF_8000_0000ul));
    }

    [TestCase(0b100u, 7ul, 0ul, ulong.MaxValue)]                                     // divw / 0
    [TestCase(0b100u, 0xFFFF_FFFF_8000_0000ul, ulong.MaxValue, 0xFFFF_FFFF_8000_0000ul)] // divw overflow
    [TestCase(0b100u, 0x1_FFFF_FFF9ul, 2ul, 0xFFFF_FFFF_FFFF_FFFDul)]               // divw: -7 / 2 = -3
    [TestCase(0b101u, 7ul, 0ul, ulong.MaxValue)]                                     // divuw / 0
    [TestCase(0b101u, 0xFFFF_FFFF_FFFF_FFFEul, 1ul, 0xFFFF_FFFF_FFFF_FFFEul)]       // divuw sign-extends
    [TestCase(0b110u, 0xFFFF_FFFF_FFFF_FFF9ul, 0ul, 0xFFFF_FFFF_FFFF_FFF9ul)]       // remw / 0 = dividend
    [TestCase(0b110u, 0xFFFF_FFFF_8000_0000ul, ulong.MaxValue, 0ul)]                 // remw overflow
    [TestCase(0b110u, 0xFFFF_FFFF_FFFF_FFF9ul, 2ul, ulong.MaxValue)]                 // remw: -7 % 2 = -1
    [TestCase(0b111u, 0x1_8000_0001ul, 0ul, 0xFFFF_FFFF_8000_0001ul)]               // remuw / 0 = low word, sign-extended
    [TestCase(0b111u, 0x8000_0001ul, 0x10ul, 1ul)]                                   // remuw
    public void DivRemW_FollowTheRules(uint funct3, ulong a, ulong b, ulong expected)
    {
        SetX64(6, a);
        SetX64(7, b);
        LoadAndExecute(EncR(OP_32, 5, funct3, 6, 7, M_FUNCT7));
        Assert.That(GetX64(5), Is.EqualTo(expected));
    }

    [Test]
    public void Mulw_WithoutM_IsIllegal()
    {
        CpuRiscV cpu = new CpuRiscV(_bus, CpuLevel.RV64I);
        cpu.Reset();
        cpu.Registers.State.Csrs.Write(CSRFile.MTVEC, 0x1000);
        _bus.WriteMemory32(0, EncR(OP_32, 5, 0, 6, 7, M_FUNCT7));
        cpu.Registers.State.PC = 0;
        cpu.ExecuteOne();
        Assert.That(cpu.Registers.State.Csrs.Read(CSRFile.MCAUSE), Is.EqualTo(ILLEGAL_INSTRUCTION));
    }

    // ── Helpers ────────────────────────────────────────────────

    private void SetX64(int idx, ulong value) => Unsafe.Add(ref _cpu.Registers.State.X0, idx) = value;

    private ulong GetX64(int idx) => Unsafe.Add(ref _cpu.Registers.State.X0, idx);

    private ulong Mcause() => _cpu.Registers.State.Csrs.Mcause;
}
