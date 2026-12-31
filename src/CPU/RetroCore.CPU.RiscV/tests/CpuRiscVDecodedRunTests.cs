//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Memory;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using MachineBus = RetroCore.SystemBus.SystemBus;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// <see cref="CpuRiscV.RunAhead"/>: runs of decoded instructions must do exactly what the
/// same instructions do one <see cref="CpuRiscV.ExecuteOne"/> at a time, and must end where
/// the rules say a run ends.
/// </summary>
/// <remarks>
/// The hart runs on a real <see cref="MachineBus"/> with its RAM window open, as on the
/// machines: runs are only used for code in that window. A second range at
/// <see cref="OtherBase"/> is outside the window, so the hart reaches it through the bus.
/// </remarks>
[TestFixture]
public class CpuRiscVDecodedRunTests : CpuRiscVTestFixture
{
    private const uint OtherBase = 0x0002_0000;
    private const uint Mtvec = 0x0100;

    private const uint Nop = 0x00000013u;   // ADDI x0, x0, 0

    private byte[] _ram = null!;
    private MachineBus _systemBus = null!;

    [SetUp]
    public override void SetUp()
    {
        _cpu = NewHart(CpuLevel.RV32GC, out _systemBus, out _ram);
    }

    [Test]
    public void ARun_EndsAfterTheBranch_AndCountsEachInstruction()
    {
        Put(0x00, Addi(10, 0, 1));
        Put(0x04, Addi(10, 10, 2));
        Put(0x08, Addi(10, 10, 3));
        Put(0x0C, EncJ(0x6F, 0, 0x40));   // JAL x0, +0x40
        Put(0x10, Addi(10, 10, 100));    // not reached

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(4));
        Assert.That(GetX(10), Is.EqualTo(6u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x4Cul));
        Assert.That(_cpu.State.Csrs.Minstret, Is.EqualTo(4ul));
        Assert.That(_cpu.State.Csrs.Mcycle, Is.EqualTo(4ul));
        Assert.That(_cpu.TotalCycles, Is.EqualTo(4L));
    }

    [Test]
    public void ARun_StopsAtTheStepLimit()
    {
        for (uint a = 0; a < 0x40; a += 4) Put(a, Addi(10, 10, 1));

        int steps = _cpu.RunAhead(3);

        Assert.That(steps, Is.EqualTo(3));
        Assert.That(GetX(10), Is.EqualTo(3u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x0Cul));
    }

    [Test]
    public void ARun_IsTheSameAsSingleSteps_OverALoopWithCInstructionsMemoryAndATrap()
    {
        CpuRiscV reference = NewHart(CpuLevel.RV32GC, out _, out byte[] referenceRam);
        uint[] words = LoopProgram();
        for (int k = 0; k < 2; k++)
        {
            byte[] target = k == 0 ? _ram : referenceRam;
            for (int i = 0; i < words.Length; i += 2) WriteAt(target, words[i], words[i + 1]);
        }
        const int Steps = 2000;

        for (int i = 0; i < Steps; i++) reference.ExecuteOne();
        int done = 0;
        while (done < Steps)
        {
            int left = Steps - done;
            done += left > 1 ? _cpu.RunAhead(left) : _cpu.ExecuteOne();
        }

        Assert.That(done, Is.EqualTo(Steps));
        for (int r = 1; r < 32; r++)
        {
            Assert.That(GetX(_cpu, r), Is.EqualTo(GetX(reference, r)), "x" + r);
        }
        Assert.That(_cpu.State.PC, Is.EqualTo(reference.State.PC), "pc");
        Assert.That(_cpu.State.Csrs.Minstret, Is.EqualTo(reference.State.Csrs.Minstret), "minstret");
        Assert.That(_cpu.State.Csrs.Mcycle, Is.EqualTo(reference.State.Csrs.Mcycle), "mcycle");
        Assert.That(_cpu.State.Csrs.Mepc, Is.EqualTo(reference.State.Csrs.Mepc), "mepc");
        Assert.That(_cpu.State.TrapCount, Is.EqualTo(reference.State.TrapCount), "traps");
        Assert.That(_cpu.TotalCycles, Is.EqualTo(reference.TotalCycles), "cycles");
        Assert.That(GetX(_cpu, 15), Is.GreaterThan(0u), "the ecall handler ran");
    }

    [Test]
    public void ARun_SeesCodeChangedInRamSinceItWasDecoded()
    {
        Put(0x00, Addi(10, 10, 1));
        Put(0x04, EncJ(0x6F, 0, -4));   // JAL x0, -4: back to 0x00
        _cpu.RunAhead(100);          // decodes and runs the run at 0x00
        Assert.That(GetX(10), Is.EqualTo(1u));

        // Written straight into the array, as a DMA device does: nothing tells the cache.
        Put(0x00, Addi(10, 10, 0x10));
        _cpu.RunAhead(100);

        Assert.That(GetX(10), Is.EqualTo(0x11u));
    }

    // The instruction that runs is the one the bus gives, not the one decoded ahead.
    [Test]
    public void AStoreIntoTheRunBeingExecuted_IsSeenByTheNextInstruction()
    {
        Put(0x00, EncU(0x37, 6, 0x1000));          // LUI x6, 1
        Put(0x04, EncI(0x03, 7, 2, 6, 0));         // LW x7, 0(x6)
        Put(0x08, EncS(0x23, 2, 0, 7, 0x10));      // SW x7, 0x10(x0)
        Put(0x0C, Addi(10, 10, 1));
        Put(0x10, Addi(10, 10, 1));
        Put(0x1000, Addi(10, 10, 0x20));

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(5));
        Assert.That(GetX(10), Is.EqualTo(0x21u));
    }

    [Test]
    public void ARun_EndsAfterAnAccessOutsideRam()
    {
        Put(0x00, EncU(0x37, 6, (int)OtherBase));   // LUI x6, OtherBase
        Put(0x04, EncS(0x23, 2, 6, 10, 0));        // SW x10, 0(x6)
        Put(0x08, Addi(10, 10, 1));
        Put(0x0C, Addi(10, 10, 1));

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(2), "the run ends after the store that left RAM");
        Assert.That(_cpu.State.PC, Is.EqualTo(0x08ul));
        Assert.That(_cpu.RunAhead(100), Is.GreaterThanOrEqualTo(2), "the next run starts after it");
        Assert.That(GetX(10), Is.EqualTo(2u));
    }

    [Test]
    public void ARun_EndsAtThePageEnd()
    {
        for (uint a = 0xFF0; a < 0x1010; a += 4) Put(a, Addi(10, 10, 1));
        _cpu.State.PC = 0xFF0;

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(4));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1000ul));
    }

    [Test]
    public void AnInstructionAcrossThePageEnd_RunsAsASingleStep()
    {
        // A C instruction at 0xFFC, then a 32-bit ADDI in the last two bytes and the next page.
        WriteAt(_ram, 0xFFC, 0x0505u);           // C.ADDI x10, 1
        WriteAt(_ram, 0xFFE, Addi(10, 10, 4));
        _cpu.State.PC = 0xFFE;

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(1));
        Assert.That(GetX(10), Is.EqualTo(4u));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x1002ul));
    }

    [Test]
    public void ATrapInARun_EndsIt_WithTheTrappingInstructionInMepc()
    {
        // mstatus.FS is Off after reset, so the FADD.S traps as illegal when it runs.
        _cpu.State.Csrs.Write(CSRFile.MTVEC, Mtvec);
        Put(0x00, Addi(10, 10, 1));
        Put(0x04, Addi(10, 10, 1));
        Put(0x08, 0x00000053u);   // FADD.S f0, f0, f0
        Put(0x0C, Addi(10, 10, 1));

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(3));
        Assert.That(_cpu.State.Csrs.Mcause, Is.EqualTo((ulong)ExceptionCause.IllegalInstruction));
        Assert.That(_cpu.State.Csrs.Mepc, Is.EqualTo(0x08ul));
        Assert.That(_cpu.State.Csrs.Mtval, Is.EqualTo(0x00000053ul));
        Assert.That(_cpu.State.PC, Is.EqualTo((ulong)Mtvec));
        Assert.That(_cpu.State.Csrs.Minstret, Is.EqualTo(2ul), "the trapping instruction does not retire");
        Assert.That(GetX(10), Is.EqualTo(2u));
    }

    [Test]
    public void ARun_StopsAtABreakpointInsideIt()
    {
        for (uint a = 0; a < 0x20; a += 4) Put(a, Addi(10, 10, 1));
        _cpu.Debugger = new OneBreakpoint(0x08, hasBreakpoints: true);

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(2));
        Assert.That(_cpu.State.PC, Is.EqualTo(0x08ul));
        Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
    }

    [Test]
    public void ARun_DoesNotAskADebuggerWithNoBreakpoints()
    {
        for (uint a = 0; a < 0x20; a += 4) Put(a, Addi(10, 10, 1));
        OneBreakpoint host = new OneBreakpoint(0x08, hasBreakpoints: false);
        _cpu.Debugger = host;

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.GreaterThan(2));
        Assert.That(host.Asked, Is.Zero);
    }

    [Test]
    public void ATraceSwitchedOnInTheMiddleOfARun_BeginsWithTheNextInstruction()
    {
        for (uint a = 0; a < 0x20; a += 4) Put(a, Addi(10, 10, 1));
        AddressTracer tracer = new AddressTracer();
        _cpu.Tracer = tracer;
        _cpu.Debugger = new OneBreakpoint(0x100, hasBreakpoints: true, whenAskedAt8: () => _cpu.TracingEnabled = true);

        int steps = _cpu.RunAhead(100);
        Assert.That(steps, Is.InRange(2, 3), "the run ends where the trace begins");
        _cpu.RunAhead(1);

        Assert.That(tracer.First, Is.EqualTo(4u * (uint)steps));
    }

    [Test]
    public void APendingInterrupt_IsTakenBeforeTheRun()
    {
        Put(0x00, Addi(10, 10, 1));
        Put(0x04, Addi(10, 10, 1));
        _cpu.RunAhead(2);   // decode the run while nothing is pending
        _cpu.State.PC = 0;
        _cpu.State.Csrs.Write(CSRFile.MTVEC, Mtvec);
        _cpu.State.Csrs.Write(CSRFile.MSTATUS, CSRFile.MSTATUS_MIE);
        _cpu.State.Csrs.Write(CSRFile.MIE, CSRFile.MIP_MTIP);
        _cpu.State.Csrs.SetInterruptPending(CSRFile.MIP_MTIP);

        int steps = _cpu.RunAhead(100);

        Assert.That(steps, Is.EqualTo(1));
        Assert.That(_cpu.State.PC, Is.EqualTo((ulong)Mtvec));
        Assert.That(_cpu.State.Csrs.Mepc, Is.EqualTo(0ul));
    }

    [Test]
    public void WhileSomebodyListensOnTheBus_EachCallIsOneSingleStep()
    {
        for (uint a = 0; a < 0x20; a += 4) Put(a, Addi(10, 10, 1));
        MemoryAccessedHandler watcher = (uint address, int space, byte value, bool isWrite, string region, MemoryAccessType type) => { };
        _systemBus.MemoryAccessed += watcher;

        int steps = _cpu.RunAhead(100);

        _systemBus.MemoryAccessed -= watcher;
        Assert.That(steps, Is.EqualTo(1));
        Assert.That(GetX(10), Is.EqualTo(1u));
    }

    // The JIT (plan step J3): every block is the "leave at once" block, so runs with it on must be
    // exactly runs with it off, and the blocks must really be made and called.
    [Test]
    public void WithTheJitOn_RunsAreTheSameAsSingleSteps_AndBlocksAreCalled()
    {
        RequireJitHost();
        // RV64: an RV32 hart's blocks translate nothing, and code that runs nothing is not called.
        CpuRiscV cpu = NewHart(CpuLevel.RV64GC, out _, out byte[] ram);
        CpuRiscV reference = NewHart(CpuLevel.RV64GC, out _, out byte[] referenceRam);
        uint[] words = LoopProgram();
        for (int k = 0; k < 2; k++)
        {
            byte[] target = k == 0 ? ram : referenceRam;
            for (int i = 0; i < words.Length; i += 2) WriteAt(target, words[i], words[i + 1]);
        }
        cpu.Use(new CpuOptions { Jit = CpuJit.On });
        cpu.JitThreshold = 1;
        const int Steps = 2000;

        for (int i = 0; i < Steps; i++) reference.ExecuteOne();
        int done = 0;
        while (done < Steps)
        {
            int left = Steps - done;
            done += left > 1 ? cpu.RunAhead(left) : cpu.ExecuteOne();
        }

        Assert.That(done, Is.EqualTo(Steps));
        for (int r = 1; r < 32; r++)
        {
            Assert.That(GetX(cpu, r), Is.EqualTo(GetX(reference, r)), "x" + r);
        }
        Assert.That(cpu.State.PC, Is.EqualTo(reference.State.PC), "pc");
        Assert.That(cpu.State.Csrs.Minstret, Is.EqualTo(reference.State.Csrs.Minstret), "minstret");
        Assert.That(cpu.State.Csrs.Mcycle, Is.EqualTo(reference.State.Csrs.Mcycle), "mcycle");
        Assert.That(cpu.State.Csrs.Mepc, Is.EqualTo(reference.State.Csrs.Mepc), "mepc");
        Assert.That(cpu.State.TrapCount, Is.EqualTo(reference.State.TrapCount), "traps");
        Assert.That(cpu.TotalCycles, Is.EqualTo(reference.TotalCycles), "cycles");
        // The loop's runs start at 0x000, 0x008, 0x01A, 0x01E and 0x100 (the handler) and after
        // the CSR instructions in it; one block each, called on every run entry after that.
        Assert.That(cpu.JitBlocksMade, Is.GreaterThanOrEqualTo(5), "a block for each run start");
        Assert.That(cpu.JitBlockCalls, Is.GreaterThan(cpu.JitBlocksMade), "blocks called again once made");
        Assert.That(cpu.JitSteps, Is.GreaterThan(0), "instructions ran in generated code");
    }

    [Test]
    public void WithTheJitOn_ABlockIsMadeOnlyOnceItsStartIsEnteredThresholdTimes()
    {
        RequireJitHost();
        // RV64: an RV32 hart's blocks translate nothing, and code that runs nothing is not called.
        CpuRiscV cpu = NewHart(CpuLevel.RV64GC, out _, out byte[] ram);
        WriteAt(ram, 0x00, Addi(10, 10, 1));
        WriteAt(ram, 0x04, EncJ(0x6F, 0, -4));   // JAL x0, -4: back to 0x00
        cpu.Use(new CpuOptions { Jit = CpuJit.On });
        cpu.JitThreshold = 3;

        cpu.RunAhead(100);
        cpu.RunAhead(100);
        Assert.That(cpu.JitBlocksMade, Is.EqualTo(0), "entered twice: not yet");
        cpu.RunAhead(100);
        Assert.That(cpu.JitBlocksMade, Is.EqualTo(1), "the third entry makes it");
        Assert.That(cpu.JitBlockCalls, Is.EqualTo(1));
        cpu.RunAhead(100);
        Assert.That(cpu.JitBlocksMade, Is.EqualTo(1), "made once");
        Assert.That(cpu.JitBlockCalls, Is.EqualTo(2), "called on every entry after");
        // Two decoded runs of 2 instructions, then two calls that each run the loop to the budget.
        Assert.That(cpu.JitSteps, Is.EqualTo(200), "the two calls ran their whole budget");
        Assert.That(GetX(cpu, 10), Is.EqualTo(2u + 100u), "every run still ran its instructions");
    }

    [Test]
    public void WithTheJitOn_NoBlockIsCalledWhileBreakpointChecksAreArmed()
    {
        RequireJitHost();
        for (uint a = 0; a < 0x20; a += 4) Put(a, Addi(10, 10, 1));
        _cpu.Debugger = new OneBreakpoint(0x40, hasBreakpoints: true);
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;

        _cpu.RunAhead(100);

        Assert.That(_cpu.JitBlockCalls, Is.EqualTo(0));
        Assert.That(_cpu.JitBlocksMade, Is.EqualTo(0));
    }

    [Test]
    public void JitThreshold_ZeroIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _cpu.JitThreshold = 0);
    }

    [Test]
    public void Jit_SwitchedOffAndOnAgain_StartsWithNoBlocks()
    {
        RequireJitHost();
        Put(0x00, Addi(10, 10, 1));
        Put(0x04, EncJ(0x6F, 0, -4));
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.JitThreshold = 1;
        _cpu.RunAhead(100);
        long made = _cpu.JitBlocksMade;
        _cpu.Use(new CpuOptions { Jit = CpuJit.Off });
        _cpu.RunAhead(100);
        Assert.That(_cpu.JitBlocksMade, Is.EqualTo(made), "nothing made while off");
        _cpu.Use(new CpuOptions { Jit = CpuJit.On });
        _cpu.RunAhead(100);
        Assert.That(_cpu.JitBlocksMade, Is.EqualTo(made + 1), "the block is made again: the old cache went with the old pages");
    }

    // A loop of 32-bit and C instructions with a store and a load each time round, then an
    // ECALL whose handler steps mepc past it and returns, then the loop again.
    //   0x000 ADDI x10, x0, 0
    //   0x004 ADDI x11, x0, 7
    //   0x008 C.ADDI x10, 1
    //   0x00A SW   x10, 0x400(x0)
    //   0x00E LW   x12, 0x400(x0)
    //   0x012 ADD  x13, x13, x12
    //   0x016 BLT  x10, x11, 0x008
    //   0x01A ECALL
    //   0x01E JAL  x0, 0x000
    //   0x100 CSRRS x14, mepc, x0 / ADDI x14, x14, 4 / CSRRW x0, mepc, x14 / ADDI x15, x15, 1 / MRET
    private static uint[] LoopProgram()
    {
        return new uint[]
        {
            0x000, Addi(10, 0, 0),
            0x004, Addi(11, 0, 7),
            0x008, 0x0505u,
            0x00A, EncS(0x23, 2, 0, 10, 0x400),
            0x00E, EncI(0x03, 12, 2, 0, 0x400),
            0x012, EncR(0x33, 13, 0, 13, 12, 0),
            0x016, EncB(0x63, 4, 10, 11, 0x008 - 0x016),
            0x01A, 0x00000073u,
            0x01E, EncJ(0x6F, 0, -0x1E),
            0x100, EncI(0x73, 14, 2, 0, 0x341),
            0x104, Addi(14, 14, 4),
            0x108, EncI(0x73, 0, 1, 14, 0x341),
            0x10C, Addi(15, 15, 1),
            0x110, 0x30200073u,
        };
    }

    private static CpuRiscV NewHart(CpuLevel level, out MachineBus bus, out byte[] ram)
    {
        bus = new MachineBus();
        ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        bus.InstallFastMemory(OtherBase, OtherBase + 0xFFF, new byte[0x1000], false, "Other");
        CpuRiscV cpu = new CpuRiscV(bus, level);
        cpu.Reset();
        cpu.DirectRam = bus.OpenDirectWindow(0);
        cpu.State.Csrs.Write(CSRFile.MTVEC, Mtvec);
        return cpu;
    }

    private static uint Addi(uint rd, uint rs1, int imm) => EncI(0x13, rd, 0, rs1, imm);

    private static void RequireJitHost()
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
    }

    private void Put(uint address, uint word) => WriteAt(_ram, address, word);

    // Little-endian: two bytes for a C instruction (bits 1:0 not 11), four for any other.
    private static void WriteAt(byte[] ram, uint address, uint value)
    {
        ram[address] = (byte)value;
        ram[address + 1] = (byte)(value >> 8);
        if ((value & 0x3u) == 0x3u)
        {
            ram[address + 2] = (byte)(value >> 16);
            ram[address + 3] = (byte)(value >> 24);
        }
    }

    private static unsafe uint GetX(CpuRiscV cpu, int idx)
    {
        fixed (ulong* x = &cpu.State.X0) return (uint)x[idx];
    }

    // Keeps the address of the first instruction traced.
    private sealed class AddressTracer : ICpuTracer
    {
        public uint? First { get; private set; }

        public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, System.Text.StringBuilder output)
        {
            First ??= evt.Pc;
        }
    }

    // A debugger host with one breakpoint, that counts how often it is asked.
    private sealed class OneBreakpoint : IDebuggerHost
    {
        private readonly uint _at;
        private readonly bool _hasBreakpoints;

        private readonly System.Threading.ThreadStart? _whenAskedAt8;

        public OneBreakpoint(uint at, bool hasBreakpoints, System.Threading.ThreadStart? whenAskedAt8 = null)
        {
            _at = at;
            _hasBreakpoints = hasBreakpoints;
            _whenAskedAt8 = whenAskedAt8;
        }

        public int Asked { get; private set; }

        public bool HasBreakpoints => _hasBreakpoints;

        public bool ShouldBreak(uint pc)
        {
            Asked++;
            if (pc == 8) _whenAskedAt8?.Invoke();
            return pc == _at;
        }

        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }
    }
}
