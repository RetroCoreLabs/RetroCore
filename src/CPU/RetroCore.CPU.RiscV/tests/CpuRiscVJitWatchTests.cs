//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Text;
using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using MachineBus = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Somebody starts to watch the hart while it runs generated code: a debugger, a trace, the bus window. Generated code
/// steps aside at once and nothing is missed from then on.
/// </summary>
/// <remarks>
/// The program counts in memory: LW x7,0(x5); ADDI x7,x7,1; SW x7,0(x5); then a jump back. In one shape the jump
/// stays inside the block, in the other it goes through a second block in the next page.
/// </remarks>
[TestFixture]
public sealed class CpuRiscVJitWatchTests : CpuRiscVTestFixture
{
    private const uint Code = 0x1000;
    private const uint SecondCode = 0x2000;
    private const uint Data = 0x3000;
    private const uint LoopInstructions = 4;

    private MachineBus _memoryBus = null!;
    private byte[] _ram = null!;
    private Host _host = null!;
    private int _reads;
    private int _writes;

    /// <summary>
    /// Who watches.
    /// </summary>
    public enum Watcher
    {
        /// <summary>A breakpoint on the store.</summary>
        Breakpoint,

        /// <summary>A stop when a register changes.</summary>
        RegisterWatch,

        /// <summary>A trace of the instructions.</summary>
        Trace,

        /// <summary>A client that wants the list of the last instructions.</summary>
        RecentAddresses,

        /// <summary>A data breakpoint on an address of the program.</summary>
        VirtualData,

        /// <summary>A data breakpoint on an address of the bus.</summary>
        PhysicalData,

        /// <summary>The bus window or the bus trace.</summary>
        BusWindow,

        /// <summary>The user stops the machine.</summary>
        Pause,
    }

    [SetUp]
    public override void SetUp()
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
        _reads = 0;
        _writes = 0;
        _host = new Host();
        _cpu = NewHart(out _memoryBus, out _ram);
        _cpu.Debugger = _host;
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
    }

    /// <summary>
    /// Generated code that would go on for two thousand million instructions leaves as soon as another thread starts
    /// to watch.
    /// </summary>
    /// <param name="watcher">
    /// Who watches.
    /// </param>
    /// <param name="twoBlocks">
    /// True for the loop through two blocks.
    /// </param>
    [Test]
    public void WhileItRuns_GeneratedCodeLeavesAtOnce([Values] Watcher watcher, [Values] bool twoBlocks)
    {
        PutLoop(_ram, twoBlocks);
        WarmUp();
        Exception? failure = null;
        Thread machine = new Thread(() =>
        {
            try
            {
                _cpu.RunAhead(int.MaxValue);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        uint before = Count();
        machine.Start();
        SpinWait.SpinUntil(() => Count() - before > 10_000);
        StartWatching(watcher);
        uint watched = Count();
        machine.Join();

        Assert.That(failure, Is.Null);
        Assert.That(Count() - watched, Is.LessThanOrEqualTo(3u), "rounds after the watching had started");
        WatchedFromTheNextInstruction(watcher);
    }

    /// <summary>
    /// The machine stands still when the watching starts: the next instruction is watched.
    /// </summary>
    /// <param name="watcher">
    /// Who watches.
    /// </param>
    [Test]
    public void WhileItStandsStill_TheNextInstructionIsWatched([Values] Watcher watcher)
    {
        PutLoop(_ram, twoBlocks: false);
        WarmUp();
        StartWatching(watcher);
        WatchedFromTheNextInstruction(watcher);
    }

    /// <summary>
    /// While somebody watches the data, the hart uses a page that generated code has not used before.
    /// </summary>
    /// <param name="watcher">
    /// Who watches.
    /// </param>
    [TestCase(Watcher.VirtualData)]
    [TestCase(Watcher.PhysicalData)]
    [TestCase(Watcher.BusWindow)]
    public void WhileTheDataIsWatched_ANewPageCanBeUsed(Watcher watcher)
    {
        const uint NewPage = 0x5000;
        PutLoop(_ram, twoBlocks: false);
        WarmUp();
        StartWatching(watcher);
        _cpu.State.X5 = NewPage;
        for (uint i = 0; i < 10 * LoopInstructions; i++) _cpu.RunAhead(100);
        Assert.That(_ram[NewPage], Is.EqualTo(10));
        StopWatching(watcher);
        for (int i = 0; i < 20; i++) _cpu.RunAhead(100);
        Assert.That(BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)NewPage)), Is.GreaterThan(400u));
    }

    /// <summary>
    /// The debugger's thread sets and takes away data breakpoints while the hart goes in and out of generated code.
    /// </summary>
    /// <param name="watcher">
    /// Who watches.
    /// </param>
    [TestCase(Watcher.VirtualData)]
    [TestCase(Watcher.PhysicalData)]
    public void WatchingThatComesAndGoes_DoesNotDisturbTheProgram(Watcher watcher)
    {
        PutLoop(_ram, twoBlocks: true);
        WarmUp();
        uint count = Count();
        long ran = _cpu.TotalInstructionsExecuted;
        bool done = false;
        Thread debugger = new Thread(() =>
        {
            for (int i = 0; i < 100_000; i++)
            {
                StartWatching(watcher);
                StopWatching(watcher);
            }
            Volatile.Write(ref done, true);
        });
        debugger.Start();
        Exception? failure = null;
        try
        {
            while (!Volatile.Read(ref done)) _cpu.RunAhead(20);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        debugger.Join();
        Assert.That(failure, Is.Null);

        // Five instructions a round, and the round that is running.
        Assert.That(Count() - count, Is.EqualTo((_cpu.TotalInstructionsExecuted - ran) / 5).Within(1));
    }

    /// <summary>
    /// When the watching ends the hart goes on in generated code.
    /// </summary>
    /// <param name="watcher">
    /// Who watched.
    /// </param>
    [Test]
    public void Afterwards_GeneratedCodeGoesOn([Values] Watcher watcher)
    {
        PutLoop(_ram, twoBlocks: false);
        WarmUp();
        StartWatching(watcher);
        for (int i = 0; i < 20; i++) _cpu.RunAhead(100);
        StopWatching(watcher);
        long steps = _cpu.JitSteps;
        for (int i = 0; i < 20; i++) _cpu.RunAhead(100);
        Assert.That(_cpu.JitSteps, Is.GreaterThan(steps));
    }

    /// <summary>
    /// The list of the last instructions has every one, with generated code on, and with the runs that are decoded once.
    /// </summary>
    /// <param name="jit">
    /// Whether generated code is on.
    /// </param>
    [Test]
    public void TheRecentAddresses_HaveNoGaps([Values] bool jit)
    {
        _cpu.Use(new CpuOptions { Jit = jit ? CpuJit.On : CpuJit.Off });
        PutLoop(_ram, twoBlocks: true);
        CpuRiscV single = NewHart(out _, out byte[] singleRam);
        PutLoop(singleRam, twoBlocks: true);
        single.Debugger = new Host { WantsRecentAddresses = true };
        WarmUp();
        for (long i = _cpu.TotalInstructionsExecuted; i > 0; i--) single.ExecuteOne();
        _cpu.ClearRecentPcs();
        single.ClearRecentPcs();

        StartWatching(Watcher.RecentAddresses);
        const int Steps = 100;
        for (int done = 0; done < Steps;) done += _cpu.RunAhead(Steps - done);
        for (int i = 0; i < Steps; i++) single.ExecuteOne();

        uint[] recent = new uint[CpuBase.PcHistoryCapacity];
        uint[] expected = new uint[CpuBase.PcHistoryCapacity];
        Assert.That(single.CopyRecentPcs(expected), Is.EqualTo(Steps));
        Assert.That(_cpu.CopyRecentPcs(recent), Is.EqualTo(Steps));
        Assert.That(recent, Is.EqualTo(expected));
    }

    /// <summary>
    /// A computer that gives no memory for generated code: the hart runs the program the normal way and says so in
    /// one line, which goes when generated code is switched off.
    /// </summary>
    [Test]
    public void WithoutMemoryForCode_TheHartRunsTheNormalWay()
    {
        _cpu.Use(new CpuOptions { Jit = CpuJit.Off });
        _cpu.CodeMemory = _ => throw new PlatformNotSupportedException("no code here");
        PutLoop(_ram, twoBlocks: false);

        _cpu.Use(new CpuOptions { Jit = CpuJit.On });

        Assert.That(_cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
        Assert.That(_cpu.RunsAs.Why, Does.StartWith("RISC-V: this computer cannot run generated code").And.Contain("no code here"));
        int ran = 0;
        while (ran < 400) ran += _cpu.RunAhead(400 - ran);
        Assert.That(Count(), Is.EqualTo(100u));
        Assert.That(_cpu.JitSteps, Is.Zero);

        _cpu.Use(new CpuOptions { Jit = CpuJit.Off });
        Assert.That(_cpu.RunsAs.Why, Is.Empty);
        _cpu.CodeMemory = null;
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        Assert.That(_cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        Assert.That(_cpu.RunsAs.Why, Is.Empty);
    }

    private void StartWatching(Watcher watcher)
    {
        switch (watcher)
        {
            case Watcher.Breakpoint:
                _host.At = Code + 8;
                _cpu.DebuggerNeedsChanged();
                break;
            case Watcher.RegisterWatch:
                _cpu.ArmRegisterWatch(new RegisterWatch { RegisterName = "x7", Mode = RegisterWatchMode.AnyChange, Read = regs => (uint)((RiscVRegisters)regs).State.X7 });
                break;
            case Watcher.Trace:
                _cpu.Tracer = _host;
                _cpu.TracingEnabled = true;
                break;
            case Watcher.RecentAddresses:
                _host.WantsRecentAddresses = true;
                _cpu.DebuggerNeedsChanged();
                break;
            case Watcher.VirtualData:
                Assert.That(_cpu.WatchLogicalAccesses(NoteAccess), Is.True);
                break;
            case Watcher.PhysicalData:
                _memoryBus.MemoryAccessed += NoteAccess;
                break;
            case Watcher.BusWindow:
                _memoryBus.MemoryStreamer = _host;
                break;
            default:
                _cpu.EnterStopMode(StopMode.PAUSED, "user pause");
                break;
        }
    }

    private void StopWatching(Watcher watcher)
    {
        _host.At = null;
        _host.WantsRecentAddresses = false;
        _cpu.ClearRegisterWatches();
        _cpu.TracingEnabled = false;
        _cpu.DebuggerNeedsChanged();
        if (watcher == Watcher.VirtualData) _cpu.WatchLogicalAccesses(null);
        if (watcher == Watcher.PhysicalData) _memoryBus.MemoryAccessed -= NoteAccess;
        _memoryBus.MemoryStreamer = null;
        _cpu.ClearStopMode();
    }

    // From here on, every instruction of twenty rounds has to be seen by whoever watches.
    private void WatchedFromTheNextInstruction(Watcher watcher)
    {
        const uint Rounds = 20;
        long jitSteps = _cpu.JitSteps;
        _reads = 0;
        _writes = 0;
        _host.Reads = 0;
        _host.Writes = 0;
        _host.Traced = 0;
        _cpu.ClearRecentPcs();
        uint count = Count();
        long ran = _cpu.TotalInstructionsExecuted;
        if (watcher is Watcher.Breakpoint or Watcher.RegisterWatch or Watcher.Pause)
        {
            for (uint i = 0; i < Rounds * LoopInstructions && _cpu.StopMode == StopMode.NONE; i++) _cpu.RunAhead(100);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(Count() - count, Is.LessThanOrEqualTo(1u), "it stops in the first round");
            if (watcher == Watcher.Breakpoint) Assert.That(_cpu.State.PC, Is.EqualTo((ulong)(Code + 8)));
        }
        else
        {
            for (uint i = 0; i < 1000 && Count() - count < Rounds; i++) _cpu.RunAhead(100);
            ran = _cpu.TotalInstructionsExecuted - ran;
            switch (watcher)
            {
                case Watcher.Trace:
                    Assert.That(_host.Traced, Is.EqualTo(ran));
                    break;
                case Watcher.RecentAddresses:
                    Assert.That(_cpu.CopyRecentPcs(new uint[CpuBase.PcHistoryCapacity]), Is.EqualTo(ran));
                    break;
                case Watcher.BusWindow:
                    Assert.That(_host.Writes, Is.EqualTo(Rounds));
                    Assert.That(_host.Reads, Is.InRange(Rounds - 1, Rounds));
                    break;
                default:
                    Assert.That(_writes, Is.EqualTo(Rounds * 4), "each byte of the word");
                    Assert.That(_reads, Is.InRange((Rounds - 1) * 4, Rounds * 4));
                    break;
            }
        }
        // A client that only looks on leaves generated code running: the code keeps the list itself.
        if (watcher == Watcher.RecentAddresses) Assert.That(_cpu.JitSteps, Is.GreaterThan(jitSteps), "generated code goes on");
        else Assert.That(_cpu.JitSteps, Is.EqualTo(jitSteps), "no generated code while somebody watches");
    }

    private void NoteAccess(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
    {
        if ((address & ~3u) != Data) return;
        if (isWrite) _writes++;
        else _reads++;
    }

    private void WarmUp()
    {
        for (int i = 0; i < 20; i++) _cpu.RunAhead(100);
        if (_cpu.RunsAs.Jit == CpuJitState.On) Assert.That(_cpu.JitSteps, Is.GreaterThan(0), "the loop runs in generated code");
    }

    private uint Count() => Volatile.Read(ref System.Runtime.CompilerServices.Unsafe.As<byte, uint>(ref _ram[Data]));

    private static CpuRiscV NewHart(out MachineBus bus, out byte[] ram)
    {
        bus = new MachineBus();
        ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV cpu = new CpuRiscV(bus, CpuLevel.RV64GC);
        cpu.Reset();
        cpu.DirectRam = bus.OpenDirectWindow(0);
        cpu.State.PC = Code;
        cpu.State.X5 = Data;
        return cpu;
    }

    private static void PutLoop(byte[] ram, bool twoBlocks)
    {
        Put(ram, Code, EncI(0x03, 7, 2, 5, 0));
        Put(ram, Code + 4, EncI(0x13, 7, 0, 7, 1));
        Put(ram, Code + 8, EncS(0x23, 2, 5, 7, 0));
        Put(ram, Code + 12, EncJ(0x6F, 0, twoBlocks ? (int)(SecondCode - Code - 12) : -12));
        Put(ram, SecondCode, EncJ(0x6F, 0, (int)Code - (int)SecondCode));
    }

    private static void Put(byte[] ram, uint address, uint word) => BinaryPrimitives.WriteUInt32LittleEndian(ram.AsSpan((int)address), word);

    // The debugger, the trace and the bus window in one. It wants nothing until the test says so.
    private sealed class Host : IDebuggerHost, ICpuTracer, IMemoryStreamer
    {
        public uint? At { get; set; }

        public bool HasBreakpoints => At != null;

        public bool WantsRecentAddresses { get; set; }

        public long Traced { get; set; }

        public uint Reads { get; set; }

        public uint Writes { get; set; }

        public bool IsEnabled => true;

        public bool ShouldBreak(uint pc) => pc == At;

        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }

        public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
        {
            if (stage == CpuTraceStage.AfterExecution) Traced++;
        }

        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType)
        {
            if (address != Data) return;
            if (accessType == MemoryAccessType.Write) Writes++;
            else Reads++;
        }

        public void RecordMemoryAccess(uint address, uint value, MemoryAccessType accessType, int space) => RecordMemoryAccess(address, value, accessType);
    }
}
