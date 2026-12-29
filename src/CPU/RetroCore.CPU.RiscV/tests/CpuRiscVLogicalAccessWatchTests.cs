//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// What <see cref="CpuRiscV.WatchLogicalAccesses"/> tells of: the data an instruction is there for, by virtual
/// address, and neither the instruction's own bytes nor the page tables.
/// </summary>
/// <remarks>
/// The page table: root at 0x8000, whose entry 1 points at a level-1 table at 0x9000, whose entry 1 points at a
/// level-0 table at 0xA000, whose entries 1 and 2 both map the page at 0x3000. Root entry 0 maps the bottom 1 GiB to
/// itself, so the code at 0x40 runs in S-mode. Vol II "Sv39".
/// </remarks>
[TestFixture]
public sealed class CpuRiscVLogicalAccessWatchTests
{
    private const uint Code = 0x40;
    private const uint Data = 0x3000;
    private const uint RootTable = 0x8000;
    private const uint Level1Table = 0x9000;
    private const uint Level0Table = 0xA000;
    private const uint Virtual = 0x4020_1000;
    private const uint SameMemory = 0x4020_2000;
    private const uint Leaf = 0xCF;       // V R W X A D
    private const uint Pointer = 0x01;    // V

    private RetroCore.SystemBus.SystemBus _bus = null!;
    private CpuRiscV _cpu = null!;
    private LogicalAccessNotes _notes = null!;

    /// <summary>
    /// An RV64 hart with its RAM open for direct access, as in the machines.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        _bus = new RetroCore.SystemBus.SystemBus();
        _bus.InstallFastMemory(0, 0xFFFF, new byte[0x10000], false, "RAM");
        _cpu = new CpuRiscV(_bus, Xlen.Rv64, IsaExtensions.M | IsaExtensions.A | IsaExtensions.S) { DirectRam = _bus.TryOpenDirectWindow(0, 0x10000) };
        Assert.That(_cpu.DirectRam, Is.Not.Null);
        _bus.WriteMemory32(Data, 0xA3A2_A1A0);
        _bus.WriteMemory32(Data + 4, 0xA7A6_A5A4);
        Start();
        _notes = new LogicalAccessNotes();
    }

    private void Start()
    {
        _cpu.Reset();
        _cpu.State.PC = Code;
        _cpu.State.X5 = Data;
        _cpu.State.X6 = 0x1122_3344_5566_7788;
    }

    private string RunOne(uint instruction)
    {
        _bus.WriteMemory32(Code, instruction);
        _cpu.State.PC = Code;
        _cpu.ExecuteBlock(100);
        return _notes.Take();
    }

    /// <summary>
    /// One instruction in M-mode, watched and then no longer watched.
    /// </summary>
    /// <param name="instruction">
    /// The instruction.
    /// </param>
    /// <param name="accesses">
    /// What is told, in order.
    /// </param>
    [TestCase(0x0012_8293u, "")]   // ADDI x5,x5,1
    [TestCase(0x0002_C383u, "R3000=A0")]   // LBU x7,0(x5)
    [TestCase(0x0022_9383u, "R3002=A2 R3003=A3")]   // LH x7,2(x5)
    [TestCase(0x0012_9383u, "R3001=A1 R3002=A2")]   // LH x7,1(x5): not aligned
    [TestCase(0x0002_A383u, "R3000=A0 R3001=A1 R3002=A2 R3003=A3")]   // LW x7,0(x5)
    [TestCase(0x0002_B383u, "R3000=A0 R3001=A1 R3002=A2 R3003=A3 R3004=A4 R3005=A5 R3006=A6 R3007=A7")]   // LD x7,0(x5)
    [TestCase(0x0062_8023u, "W3000=88")]   // SB x6,0(x5)
    [TestCase(0x0062_90A3u, "W3001=88 W3002=77")]   // SH x6,1(x5): not aligned
    [TestCase(0x0062_A023u, "W3000=88 W3001=77 W3002=66 W3003=55")]   // SW x6,0(x5)
    [TestCase(0x0862_A3AFu, "R3000=A0 R3001=A1 R3002=A2 R3003=A3 W3000=88 W3001=77 W3002=66 W3003=55")]   // AMOSWAP.W x7,x6,(x5)
    [TestCase(0x0000_006Fu, "")]   // J *
    public void OneInstruction(uint instruction, string accesses)
    {
        Assert.That(_cpu.WatchLogicalAccesses(_notes.Note), Is.True);

        Assert.That(RunOne(instruction), Is.EqualTo(accesses));

        _cpu.WatchLogicalAccesses(null);
        Assert.That(RunOne(instruction), Is.Empty, "nothing is told after the end");
        Assert.That(_cpu.State.Csrs.TriggerArm, Is.Zero, "and nothing is left to look at");
    }

    /// <summary>
    /// With paging on, the address is the virtual one, also when two pages are the same memory. The page table walk
    /// is not told.
    /// </summary>
    [Test]
    public void WithPaging_TheAddressIsTheVirtualOne()
    {
        _bus.WriteMemory32(RootTable, Leaf);
        _bus.WriteMemory32(RootTable + 8, ((Level1Table >> 12) << 10) | Pointer);
        _bus.WriteMemory32(Level1Table + 8, ((Level0Table >> 12) << 10) | Pointer);
        _bus.WriteMemory32(Level0Table + 8, ((Data >> 12) << 10) | Leaf);
        _bus.WriteMemory32(Level0Table + 16, ((Data >> 12) << 10) | Leaf);
        CSRFile csrs = _cpu.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        csrs.Write(CSRFile.SATP, (8ul << 60) | (RootTable >> 12));
        _cpu.State.PrivMode = CpuStateRiscV.PRIV_S;
        _cpu.WatchLogicalAccesses(_notes.Note);

        _cpu.State.X5 = Virtual;
        Assert.That(RunOne(0x0002_C383u), Is.EqualTo("R40201000=A0"));
        _cpu.State.X5 = SameMemory;
        Assert.That(RunOne(0x0062_8023u), Is.EqualTo("W40202000=88"));
        _cpu.State.X5 = Virtual + 0xFFF;
        Assert.That(RunOne(0x0062_9023u), Is.EqualTo("W40201FFF=88 W40202000=77"), "SH across the end of a page");
    }

    /// <summary>
    /// A reset leaves the watch as it is.
    /// </summary>
    [Test]
    public void Reset_KeepsTheWatch()
    {
        _cpu.WatchLogicalAccesses(_notes.Note);
        Start();

        Assert.That(RunOne(0x0002_C383u), Is.EqualTo("R3000=A0"));
    }

    /// <summary>
    /// With an address translator of the machine's own the watch is refused.
    /// </summary>
    [Test]
    public void WithATranslator_TheWatchIsRefused()
    {
        _cpu.State.Translator = new NoTranslation();

        Assert.That(_cpu.WatchLogicalAccesses(_notes.Note), Is.False);
        Assert.That(_cpu.WatchLogicalAccesses(null), Is.True, "the end is never refused");
    }

    private sealed class NoTranslation : RetroCore.Abstractions.Cpu.IAddressTranslator
    {
        public event RetroCore.Abstractions.Bus.MemoryAccessedHandler? VirtualMemoryAccessed
        {
            add { }
            remove { }
        }

        public bool Translate(uint virtualAddr, RetroCore.Abstractions.Cpu.AccessKind kind, int sideChannel, out uint physicalAddr, out int space, out RetroCore.Abstractions.Cpu.TranslationFault fault)
        {
            physicalAddr = virtualAddr;
            space = 0;
            fault = RetroCore.Abstractions.Cpu.TranslationFault.None;
            return true;
        }

        public bool TranslateAtContext(uint virtualAddr, RetroCore.Abstractions.Cpu.AccessKind kind, int sideChannel, int contextOverride, out uint physicalAddr, out int space, out RetroCore.Abstractions.Cpu.TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public bool TestAddress(uint virtualAddr, RetroCore.Abstractions.Cpu.AccessKind kind, int sideChannel, out uint physicalAddr, out int space, out RetroCore.Abstractions.Cpu.TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        public void Flush(RetroCore.Abstractions.Cpu.FlushScope scope, int context, uint virtualAddr)
        {
        }

        public void Reset()
        {
        }
    }
}
