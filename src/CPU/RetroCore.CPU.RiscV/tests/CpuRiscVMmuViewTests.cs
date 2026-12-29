//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Cpu;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The debugger's view of the Sv39 MMU (<see cref="IMmuInspectable"/>) and the debugger's
/// memory reads and writes, which must see what a load sees and change nothing on the way.
/// </summary>
/// <remarks>
/// The page table: root at 0x8000, entry 1 pointing at a level-1 table at 0x9000, whose entry
/// 1 points at a level-0 table at 0xA000, whose entry 1 maps VA 0x4020_1000 (VPN 1, 1, 1) to
/// the page at 0x3000. Root entry 0 maps the bottom 1 GiB to itself, so the code at 0x40 runs
/// in S-mode. Vol II "Sv39" and "Virtual Address Translation Process".
/// </remarks>
[TestFixture]
public class CpuRiscVMmuViewTests
{
    private const uint Code = 0x40;
    private const uint DataPage = 0x3000;
    private const uint RootTable = 0x8000;
    private const uint Level1Table = 0x9000;
    private const uint Level0Table = 0xA000;
    private const uint Va = 0x4020_1000;

    private const uint V = 1 << 0, R = 1 << 1, W = 1 << 2, X = 1 << 3, A = 1 << 6, D = 1 << 7;

    private TestBus _bus = null!;
    private CpuRiscV _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus, Xlen.Rv64, IsaExtensions.M | IsaExtensions.S);
        _cpu.Reset();
        CSRFile csrs = _cpu.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        _bus.WriteMemory32(RootTable, V | R | W | X | A | D);                                   // gigapage 0 -> PA 0
        _bus.WriteMemory32(RootTable + 8, ((Level1Table >> 12) << 10) | V);
        _bus.WriteMemory32(Level1Table + 8, ((Level0Table >> 12) << 10) | V);
        _bus.WriteMemory32(Level0Table + 8, ((DataPage >> 12) << 10) | V | R);                 // read-only, A and D clear
        _bus.WriteMemory32(DataPage + 0x10, 0x1122_3344);
        csrs.Write(CSRFile.SATP, (8ul << 60) | (RootTable >> 12));
    }

    [Test]
    public void Status_ShowsSatpModeRootAndWhetherDataIsTranslated()
    {
        IMmuInspectable mmu = _cpu;
        Assert.That(mmu.MmuName, Is.EqualTo("RISC-V Sv39"));
        Assert.That(mmu.MmuEnabled, Is.True);
        IReadOnlyList<MmuStatusEntry> lines = mmu.GetMmuStatus();
        Assert.That(lines[0].Name + "=" + lines[0].Value, Is.EqualTo("satp=0x8000000000000008"));
        Assert.That(lines[1].Value, Is.EqualTo("Sv39"));
        Assert.That(lines[2].Value, Is.EqualTo("0x8000"), "root table");
        Assert.That(lines[3].Value, Is.EqualTo("M"));
        Assert.That(lines[4].Value, Is.EqualTo("no"), "M-mode is never translated");
        Assert.That(lines[5].Value, Is.EqualTo("0 of 256"));

        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        Assert.That(mmu.GetMmuStatus()[4].Value, Is.EqualTo("yes"));
    }

    [Test]
    public void Translate_WalksThreeLevels_WithoutSettingA()
    {
        IMmuInspectable mmu = _cpu;
        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        Assert.That(mmu.TryTranslateForDebug(Va + 0x10, out MmuTranslationResult r), Is.True);
        Assert.That(r.PhysicalAddress, Is.EqualTo((ulong)DataPage + 0x10));
        Assert.That(r.Kind, Is.EqualTo("4 KiB page"));
        Assert.That(r.Detail, Is.EqualTo("leaf at level 0, V R"));

        Assert.That(mmu.TryTranslateForDebug(0x10_0000, out r), Is.True);
        Assert.That(r.PhysicalAddress, Is.EqualTo(0x10_0000ul));
        Assert.That(r.Kind, Is.EqualTo("1 GiB gigapage"));
        Assert.That(r.Detail, Is.EqualTo("leaf at level 2, V R W X A D"));

        Assert.That(mmu.TryTranslateForDebug(Va + 0x1000, out r), Is.False, "level-0 entry 2 is empty");
        Assert.That(r.Kind, Is.EqualTo("unmapped"));

        Assert.That(_bus.ReadMemory32(Level0Table + 8) & A, Is.EqualTo(0u), "the debugger's walk set no A bit");
        Assert.That(mmu.GetMmuMappings().Count, Is.EqualTo(0), "and filled no TLB slot");
    }

    [Test]
    public void Translate_InMMode_IsTheSameAddress()
    {
        IMmuInspectable mmu = _cpu;
        Assert.That(mmu.TryTranslateForDebug(Va, out MmuTranslationResult r), Is.True);
        Assert.That(r.PhysicalAddress, Is.EqualTo((ulong)Va));
        Assert.That(r.Detail, Is.EqualTo("M-mode: no translation"));
    }

    [Test]
    public void DebuggerRead_InSMode_SeesWhatALoadSees()
    {
        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        Assert.That(_cpu.ReadByteForDebugger(Va + 0x10), Is.EqualTo((byte)0x44));
        Assert.That(_cpu.ReadByteForDebugger(Va + 0x13), Is.EqualTo((byte)0x11));
        Assert.That(_cpu.ReadByteForDebugger(Va + 0x1000), Is.EqualTo((byte)0xFF), "unmapped");
        Assert.That(_bus.ReadMemory32(Level0Table + 8) & A, Is.EqualTo(0u), "no A bit set");

        _cpu.WriteByteForDebugger(Va + 0x10, 0x99);
        Assert.That(_bus.ReadMemory(DataPage + 0x10), Is.EqualTo((byte)0x99), "the write reached the physical page");
        Assert.That(_bus.ReadMemory32(Level0Table + 8) & D, Is.EqualTo(0u), "no D bit set");
        _cpu.WriteByteForDebugger(Va + 0x1000, 0x55);   // unmapped: dropped, no trap
        Assert.That(_cpu.State.TrapPending, Is.EqualTo(0u));
    }

    [Test]
    public void DebuggerRead_InMMode_IsPhysical_UnlessMprvPointsBelowM()
    {
        // M-mode: the address is physical.
        _bus.WriteMemory(0x1010, 0x77);
        Assert.That(_cpu.ReadByteForDebugger(0x1010), Is.EqualTo((byte)0x77));
        Assert.That(_cpu.ReadByteForDebugger(Va + 0x10), Is.EqualTo(_bus.ReadMemory(Va + 0x10)), "the bus at that physical address, not the page");

        // MPRV with MPP = S: M-mode loads are translated as S-mode loads, and so is the debugger's read.
        _cpu.State.Csrs.Mstatus |= CSRFile.MSTATUS_MPRV | (1u << CSRFile.MSTATUS_MPP_SHIFT);
        Assert.That(_cpu.ReadByteForDebugger(Va + 0x10), Is.EqualTo((byte)0x44));
    }

    /// <summary>
    /// A listing shows the instructions the hart would fetch at the virtual addresses now, sets no A bit, fills no
    /// TLB slot and raises no trap; an address no page maps reads as all ones.
    /// </summary>
    [Test]
    public void Disassembly_InSMode_ShowsThePage_AndChangesNothing()
    {
        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        _bus.WriteMemory32(DataPage + 0x20, 0x0102_B383);
        _bus.WriteMemory16(DataPage + 0x24, 0x0001);

        string wide = _cpu.Disassembler.DisassembleSingleInstruction(Va + 0x20);
        string narrow = _cpu.Disassembler.DisassembleSingleInstruction(Va + 0x24);
        string unmapped = _cpu.Disassembler.DisassembleSingleInstruction(Va + 0x1000);

        Assert.That(wide, Is.EqualTo(_cpu.Disassembler.DisassembleSingleInstruction(Va + 0x20, 0x0102_B383)));
        Assert.That(narrow, Is.EqualTo(_cpu.Disassembler.DisassembleSingleInstruction(Va + 0x24, 0x0001)));
        Assert.That(unmapped, Is.EqualTo(_cpu.Disassembler.DisassembleSingleInstruction(Va + 0x1000, 0xFFFF_FFFF)));
        Assert.That(_bus.ReadMemory32(Level0Table + 8) & A, Is.EqualTo(0u), "no A bit set");
        Assert.That(((IMmuInspectable)_cpu).GetMmuMappings().Count, Is.EqualTo(0), "no TLB slot filled");
        Assert.That(_cpu.State.TrapPending, Is.EqualTo(0u));
    }

    /// <summary>
    /// mstatus.MPRV changes loads and stores, not instruction fetches (Vol II "Memory Privilege in mstatus
    /// Register"): a listing in M-mode stays physical while the debugger's data read is translated.
    /// </summary>
    [Test]
    public void Disassembly_InMMode_IsPhysical_AlsoWithMprv()
    {
        _bus.WriteMemory32(Va + 0x20, 0x0102_B383);
        _cpu.State.Csrs.Mstatus |= CSRFile.MSTATUS_MPRV | (1u << CSRFile.MSTATUS_MPP_SHIFT);

        Assert.That(_cpu.Disassembler.DisassembleSingleInstruction(Va + 0x20),
            Is.EqualTo(_cpu.Disassembler.DisassembleSingleInstruction(Va + 0x20, 0x0102_B383)));
        Assert.That(_cpu.ReadByteForDebugger(Va + 0x20), Is.EqualTo(_bus.ReadMemory(DataPage + 0x20)), "a load goes to the page");
    }

    [Test]
    public void Map_ListsTheTlb_InVirtualOrder_AndSfenceEmptiesIt()
    {
        IMmuInspectable mmu = _cpu;
        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        // ld x7, 16(x5) with x5 = Va, then ld x8, 0(x0): two pages cached.
        _bus.WriteMemory32(Code, 0x0102_B383);
        _bus.WriteMemory32(Code + 4, 0x0000_3403);
        _cpu.State.X5 = Va;
        _cpu.State.PC = Code;
        _cpu.ExecuteOne();
        _cpu.ExecuteOne();
        Assert.That(_cpu.State.X7, Is.EqualTo(0x1122_3344ul), "the load went through the walk");

        IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();
        Assert.That(map.Count, Is.EqualTo(2), "the code page (fetch and the load of 0) and the data page");
        Assert.That(map[0].LogicalStart, Is.EqualTo(0ul));
        Assert.That(map[1].LogicalStart, Is.EqualTo((ulong)Va));
        Assert.That(map[1].LogicalEnd, Is.EqualTo((ulong)Va + 0xFFF));
        Assert.That(map[1].PhysicalStart, Is.EqualTo((ulong)DataPage));
        Assert.That(map[1].Kind, Is.EqualTo("TLB"));
        Assert.That(map[1].Detail, Is.EqualTo("V R A"), "the walk set A");
        Assert.That(mmu.GetMmuStatus()[5].Value, Is.EqualTo("2 of 256"));

        // sfence.vma zero, zero
        _bus.WriteMemory32(Code + 8, 0x1200_0073);
        _cpu.ExecuteOne();
        Assert.That(mmu.GetMmuMappings().Count, Is.EqualTo(0));
    }
}
