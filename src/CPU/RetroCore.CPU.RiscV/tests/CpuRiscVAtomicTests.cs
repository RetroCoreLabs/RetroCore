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
/// The A extension where the official rv32ua/rv64ua tests do not look: the reservation rules,
/// the trap each kind of atomic raises, the W forms on RV64, and the disassembly.
/// </summary>
/// <remarks>
/// Rules from RISC-V ISA Manual release 20260120, Vol I chapter "A".
/// </remarks>
[TestFixture]
public class CpuRiscVAtomicTests : CpuRiscVTestFixture
{
    private const uint Code = 0x40;
    private const uint MtvecBase = 0x1000;
    private const uint Data = 0x2000;

    // funct5 values from the RV32A / RV64A opcode listing.
    private const uint Lr = 0b00010, Sc = 0b00011, AmoSwap = 0b00001, AmoAdd = 0b00000, AmoMin = 0b10000;
    private const uint W = 0b010, D = 0b011;

    private CSRFile Csrs => _cpu.Registers.State.Csrs;

    [SetUp]
    public override void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        UseCpu(Xlen.Rv32);
    }

    // ── Reservations ─────────────────────────────────────────────────

    [Test]
    public void LrThenSc_Succeeds_StoresAndWritesZero()
    {
        _bus.WriteMemory32(Data, 0x11111111);
        SetX(5, Data);
        SetX(6, 0x22222222);
        Run(Amo(Lr, W, 7, 5, 0), Amo(Sc, W, 8, 5, 6));
        Assert.That(GetX(7), Is.EqualTo(0x11111111u), "LR loaded the word");
        Assert.That(GetX(8), Is.EqualTo(0u), "SC reports success");
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(0x22222222u), "SC stored");
    }

    [Test]
    public void ScWithoutLr_Fails_WritesOne_MemoryUnchanged()
    {
        _bus.WriteMemory32(Data, 0x11111111);
        SetX(5, Data);
        SetX(6, 0x22222222);
        Run(Amo(Sc, W, 8, 5, 6));
        Assert.That(GetX(8), Is.EqualTo(1u));
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(0x11111111u));
    }

    [Test]
    public void Sc_DropsTheReservation_ASecondScFails()
    {
        SetX(5, Data);
        SetX(6, 7);
        Run(Amo(Lr, W, 7, 5, 0), Amo(Sc, W, 8, 5, 6), Amo(Sc, W, 9, 5, 0));
        Assert.That(GetX(8), Is.EqualTo(0u), "first SC");
        Assert.That(GetX(9), Is.EqualTo(1u), "second SC");
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(7u), "only the first SC stored");
    }

    [Test]
    public void Sc_ToAnotherAddress_Fails_AndStillDropsTheReservation()
    {
        SetX(5, Data);
        SetX(10, Data + 8);
        SetX(6, 7);
        Run(Amo(Lr, W, 7, 5, 0), Amo(Sc, W, 8, 10, 6), Amo(Sc, W, 9, 5, 6));
        Assert.That(GetX(8), Is.EqualTo(1u), "SC outside the reservation");
        Assert.That(GetX(9), Is.EqualTo(1u), "the failed SC dropped the reservation");
        Assert.That(_bus.ReadMemory32(Data + 8), Is.EqualTo(0u));
    }

    [Test]
    public void Rv64_ScW_InsideAnLrDReservation_Succeeds()
    {
        UseCpu(Xlen.Rv64);
        SetX(5, Data);
        SetX(10, Data + 4);
        SetX(6, 0x33);
        Run(Amo(Lr, D, 7, 5, 0), Amo(Sc, W, 8, 10, 6));
        Assert.That(GetX(8), Is.EqualTo(0u));
        Assert.That(_bus.ReadMemory32(Data + 4), Is.EqualTo(0x33u));
    }

    [Test]
    public void Rv64_ScD_OnAnLrWReservation_Fails()
    {
        UseCpu(Xlen.Rv64);
        SetX(5, Data);
        SetX(6, 0x33);
        Run(Amo(Lr, W, 7, 5, 0), Amo(Sc, D, 8, 5, 6));
        Assert.That(GetX(8), Is.EqualTo(1u), "the doubleword is wider than the reservation");
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(0u));
    }

    // ── Traps ────────────────────────────────────────────────────────

    [Test]
    public void Lr_Misaligned_IsALoadAddressMisaligned()
    {
        SetX(5, Data + 2);
        SetX(7, 0x55);
        Run(Amo(Lr, W, 7, 5, 0));
        AssertTrap(ExceptionCause.LoadAddressMisaligned, Code, Data + 2);
        Assert.That(GetX(7), Is.EqualTo(0x55u), "rd unchanged");
    }

    [Test]
    public void Sc_Misaligned_IsAStoreAddressMisaligned()
    {
        SetX(5, Data + 2);
        Run(Amo(Sc, W, 8, 5, 6));
        AssertTrap(ExceptionCause.StoreAddressMisaligned, Code, Data + 2);
    }

    [Test]
    public void Amo_Misaligned_IsAStoreAddressMisaligned_NothingWritten()
    {
        _bus.WriteMemory32(Data, 0x11111111);
        _bus.WriteMemory32(Data + 4, 0x22222222);
        SetX(5, Data + 2);
        SetX(6, 0xFFFFFFFF);
        SetX(7, 0x55);
        Run(Amo(AmoSwap, W, 7, 5, 6));
        AssertTrap(ExceptionCause.StoreAddressMisaligned, Code, Data + 2);
        Assert.That(GetX(7), Is.EqualTo(0x55u), "rd unchanged");
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(0x11111111u));
        Assert.That(_bus.ReadMemory32(Data + 4), Is.EqualTo(0x22222222u));
    }

    [Test]
    public void Rv64_AmoAboveTheAddressSpace_IsAStoreAccessFault()
    {
        UseCpu(Xlen.Rv64);
        Unsafe.Add(ref _cpu.Registers.State.X0, 5) = 0x1_0000_0000ul;
        Run(Amo(AmoAdd, W, 7, 5, 6));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)ExceptionCause.StoreAccessFault), "mcause");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo(0x1_0000_0000ul), "mtval");
    }

    [Test]
    public void Rv64_LrAboveTheAddressSpace_IsALoadAccessFault()
    {
        UseCpu(Xlen.Rv64);
        Unsafe.Add(ref _cpu.Registers.State.X0, 5) = 0x1_0000_0000ul;
        Run(Amo(Lr, D, 7, 5, 0));
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)ExceptionCause.LoadAccessFault), "mcause");
    }

    [Test]
    public void WithoutA_Lr_IsIllegal()
    {
        _cpu = new CpuRiscV(_bus, Xlen.Rv32, IsaExtensions.None);
        _cpu.Reset();
        Csrs.Write(CSRFile.MTVEC, MtvecBase);
        SetX(5, Data);
        uint lr = Amo(Lr, W, 7, 5, 0);
        Run(lr);
        AssertTrap(ExceptionCause.IllegalInstruction, Code, lr);
    }

    // ── RV64 word forms ──────────────────────────────────────────────

    [Test]
    public void Rv64_AmoAddW_SignExtendsTheOldWord_StoresOnlyAWord()
    {
        UseCpu(Xlen.Rv64);
        _bus.WriteMemory32(Data, 0x80000000);
        _bus.WriteMemory32(Data + 4, 0x12345678);
        SetX(5, Data);
        Unsafe.Add(ref _cpu.Registers.State.X0, 6) = 0xFFFF_FFFF_0000_0001ul;
        Run(Amo(AmoAdd, W, 7, 5, 6));
        Assert.That(Unsafe.Add(ref _cpu.Registers.State.X0, 7), Is.EqualTo(0xFFFF_FFFF_8000_0000ul), "old word, sign-extended");
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(0x80000001u), "low word of the sum");
        Assert.That(_bus.ReadMemory32(Data + 4), Is.EqualTo(0x12345678u), "the next word is untouched");
    }

    [Test]
    public void Rv64_AmoMinW_ComparesTheLowWordsSigned()
    {
        UseCpu(Xlen.Rv64);
        _bus.WriteMemory32(Data, 5);
        SetX(5, Data);
        // Upper half says "large positive", low word is -1: the W form sees only -1.
        Unsafe.Add(ref _cpu.Registers.State.X0, 6) = 0x7FFF_FFFF_FFFF_FFFFul;
        Run(Amo(AmoMin, W, 7, 5, 6));
        Assert.That(_bus.ReadMemory32(Data), Is.EqualTo(0xFFFFFFFFu));
        Assert.That(Unsafe.Add(ref _cpu.Registers.State.X0, 7), Is.EqualTo(5ul));
    }

    // ── Disassembly ──────────────────────────────────────────────────

    [Test]
    public void Disasm_LrWithAq()
    {
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, Amo(Lr, W, 10, 11, 0, aq: true)),
                    Is.EqualTo("lr.w.aq a0, (a1)"));
    }

    [Test]
    public void Disasm_AmoAddWithAqRl()
    {
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, Amo(AmoAdd, W, 10, 11, 12, aq: true, rl: true)),
                    Is.EqualTo("amoadd.w.aqrl a0, a2, (a1)"));
    }

    [Test]
    public void Disasm_ScWithRl()
    {
        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(0, Amo(Sc, W, 10, 11, 12, rl: true)),
                    Is.EqualTo("sc.w.rl a0, a2, (a1)"));
    }

    // ── Helpers ──────────────────────────────────────────────────────

    // An A-extension instruction: funct5 aq rl rs2 rs1 funct3 rd 0101111.
    private static uint Amo(uint funct5, uint funct3, uint rd, uint rs1, uint rs2, bool aq = false, bool rl = false)
        => 0x2Fu | (rd << 7) | (funct3 << 12) | (rs1 << 15) | (rs2 << 20)
         | ((rl ? 1u : 0u) << 25) | ((aq ? 1u : 0u) << 26) | (funct5 << 27);

    private void UseCpu(Xlen xlen)
    {
        _cpu = new CpuRiscV(_bus, xlen, IsaExtensions.M | IsaExtensions.A);
        _cpu.Reset();
        Csrs.Write(CSRFile.MTVEC, MtvecBase);
    }

    private void Run(params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) _bus.WriteMemory32(Code + (uint)(i * 4), words[i]);
        _cpu.Registers.State.PC = Code;
        for (int i = 0; i < words.Length; i++) _cpu.ExecuteOne();
    }

    private void AssertTrap(ExceptionCause cause, uint mepc, uint mtval)
    {
        Assert.That(Csrs.Read(CSRFile.MCAUSE), Is.EqualTo((ulong)cause), "mcause");
        Assert.That(Csrs.Read(CSRFile.MEPC), Is.EqualTo((ulong)mepc), "mepc");
        Assert.That(Csrs.Read(CSRFile.MTVAL), Is.EqualTo((ulong)mtval), "mtval");
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo((ulong)MtvecBase), "pc = mtvec");
    }
}
