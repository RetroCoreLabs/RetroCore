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
/// The hart reads and writes RAM straight in its array through the bus's
/// <see cref="SystemBus.DirectMemoryWindow"/>, and goes back through the bus the moment anyone
/// watches memory, so a debugger's watch sees every access.
/// </summary>
[TestFixture]
public class RiscVVirtDirectRamTests
{
    private const uint Code = RiscVVirt.RamBase;
    private const uint Data = RiscVVirt.RamBase + 0x2000;

    // ld x5, 0(x6)
    private const uint LdX5 = 0x00033283;
    // sw x5, 0(x6)
    private const uint SwX5 = 0x00532023;

    private DirectRamVirt _machine = null!;
    private int _dataReads;
    private int _dataWrites;

    private ref CpuStateRiscV State => ref _machine.RiscVCpu.State;

    [SetUp]
    public void SetUp()
    {
        _machine = new DirectRamVirt();
        _dataReads = 0;
        _dataWrites = 0;
        State.X6 = Data;
    }

    [Test]
    public void WithNobodyWatching_TheHartWorksInTheRamArray()
    {
        Assert.That(_machine.RiscVCpu.DirectRam, Is.Not.Null, "the machine opens the window");
        Assert.That(_machine.RiscVCpu.DirectRam!.Data, Is.Not.Null, "and nothing closes it");

        _machine.Bus.WriteMemory32(Data, 0xCAFE);
        RunOne(LdX5);
        Assert.That(State.X5, Is.EqualTo(0xCAFEul), "a load sees what the bus wrote");

        State.X5 = 0xBEEF;
        RunOne(SwX5);
        Assert.That(_machine.Bus.ReadMemory32(Data), Is.EqualTo(0xBEEFu), "the bus sees what the hart stored");
    }

    [Test]
    public void AWatcher_SeesEveryRamAccessOfTheHart_UntilItLeaves()
    {
        MemoryAccessedHandler watcher = CountDataAccesses;
        _machine.Bus.MemoryAccessed += watcher;
        Assert.That(_machine.RiscVCpu.DirectRam!.Data, Is.Null, "the window closes");

        RunOne(LdX5);
        State.X5 = 0x11223344;
        RunOne(SwX5);
        Assert.That(_dataReads, Is.EqualTo(8), "the doubleword load, byte by byte");
        Assert.That(_dataWrites, Is.EqualTo(4), "the word store, byte by byte");

        _machine.Bus.MemoryAccessed -= watcher;
        Assert.That(_machine.RiscVCpu.DirectRam!.Data, Is.Not.Null, "the window opens again");
        RunOne(LdX5);
        Assert.That(_dataReads, Is.EqualTo(8), "no events once nobody watches");
        Assert.That(State.X5, Is.EqualTo(0x11223344ul), "the load still sees the stored word");
    }

    [Test]
    public void ResettingTheCpu_KeepsTheWindow()
    {
        _machine.RiscVCpu.Reset();
        Assert.That(State.DirectRam, Is.SameAs(_machine.RiscVCpu.DirectRam));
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

    private sealed class DirectRamVirt : RiscVVirt
    {
        public DirectRamVirt()
            : base(Xlen.Rv64, RiscV64DebianMachine.Extensions, 16u * 1024 * 1024)
        {
        }
    }
}
