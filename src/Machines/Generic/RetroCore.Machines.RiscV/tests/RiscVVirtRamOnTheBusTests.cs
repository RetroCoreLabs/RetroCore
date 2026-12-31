//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The hart reads and writes RAM over the bus, watched or not.
/// </summary>
[TestFixture]
public class RiscVVirtRamOnTheBusTests
{
    private const uint Code = RiscVVirt.RamBase;
    private const uint Data = RiscVVirt.RamBase + 0x2000;

    // ld x5, 0(x6)
    private const uint LdX5 = 0x00033283;
    // sw x5, 0(x6)
    private const uint SwX5 = 0x00532023;

    private SmallVirt _machine = null!;
    private int _dataReads;
    private int _dataWrites;

    private ref CpuStateRiscV State => ref _machine.RiscVCpu.State;

    [SetUp]
    public void SetUp()
    {
        _machine = new SmallVirt();
        _dataReads = 0;
        _dataWrites = 0;
        State.X6 = Data;
    }

    // The bus puts other memory in front of RAM; only a hart that asks the bus finds it.
    [TestCase(false)]
    [TestCase(true)]
    public void WithNobodyWatching_TheHartGetsWhatTheBusAnswers(bool inRuns)
    {
        const uint covered = Data & ~0xFFFu;
        byte[] front = new byte[0x1000];
        front[0] = 0x55;
        _machine.Bus.WriteMemory32(Data, 0xCAFE);
        ((SystemBus.SystemBus)_machine.Bus).InstallOverlay(covered, covered + 0xFFF, front, false, "Front", true);
        _machine.Bus.WriteMemory32(Code, LdX5);
        _machine.Bus.WriteMemory32(Code + 4, SwX5);
        State.PC = Code;

        if (inRuns) Assert.That(_machine.RiscVCpu.ExecuteBlock(2), Is.EqualTo(2));
        else RunOne(LdX5);

        Assert.That(State.X5, Is.EqualTo(0x55ul));
    }

    [Test]
    public void AWatcher_SeesEveryRamAccessOfTheHart_UntilItLeaves()
    {
        MemoryAccessedHandler watcher = CountDataAccesses;
        _machine.Bus.MemoryAccessed += watcher;

        RunOne(LdX5);
        State.X5 = 0x11223344;
        RunOne(SwX5);
        Assert.That(_dataReads, Is.EqualTo(8), "the doubleword load, byte by byte");
        Assert.That(_dataWrites, Is.EqualTo(4), "the word store, byte by byte");

        _machine.Bus.MemoryAccessed -= watcher;
        RunOne(LdX5);
        Assert.That(_dataReads, Is.EqualTo(8), "no events once nobody watches");
        Assert.That(State.X5, Is.EqualTo(0x11223344ul), "the load still sees the stored word");
    }

    private void CountDataAccesses(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
    {
        if (address < Data || address >= Data + 8) return;
        if (isWrite) _dataWrites++; else _dataReads++;
    }

    private void RunOne(uint instruction)
    {
        _machine.Bus.WriteMemory32(Code, instruction);
        State.PC = Code;
        _machine.RiscVCpu.ExecuteOne();
    }

    private sealed class SmallVirt : RiscVVirt
    {
        public SmallVirt()
            : base(Xlen.Rv64, RiscV64DebianMachine.Extensions, 16u * 1024 * 1024)
        {
        }
    }
}
