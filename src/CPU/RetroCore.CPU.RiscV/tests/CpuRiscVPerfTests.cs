//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.CPU.Base.Perf;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>1M-instruction perf gate via <see cref="PerfHarness.RunAndRecord"/>.</summary>
[TestFixture, Category("Performance")]
public class CpuRiscVPerfTests
{
    private const string CpuPackage = "RetroCore.CPU.RiscV";
    private const string CpuLevelName = "RV32I";
    private const int InstructionCount = 1_000_000;
    private const double AbsoluteFloor = 1_000_000.0;

    [Test]
    public void Perf_TightAddiLoop_MeetsFloorAndRecordsHistory()
    {
        TestBus bus = new TestBus(64 * 1024);
        CpuRiscV cpu = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None);
        cpu.Reset();

        // Fill first 256 bytes with ADDI x1, x1, 1. PC will be wrapped each cycle
        // by resetting it to 0 inside the loop body.
        // Encoding: opcode=0010011 rd=1 funct3=000 rs1=1 imm=1
        uint addi = 0b0010011u | (1u << 7) | (0u << 12) | (1u << 15) | ((1u & 0xFFFu) << 20);
        for (uint a = 0; a < 256; a += 4) bus.WriteMemory32(a, addi);

        string perfFolder = PerfRecorder.ResolvePerfFolder(
            Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..")));

        PerfRunOutcome outcome = PerfHarness.RunAndRecord(
            cpuPackage: CpuPackage,
            cpuLevel: CpuLevelName,
            benchmarkName: "TightLoopADDI",
            perfFolder: perfFolder,
            executeOne: () => { cpu.Registers.State.PC &= 0xFCu; cpu.ExecuteOne(); },
            instructionCount: InstructionCount);

        TestContext.Out.WriteLine($"RV32I perf: {outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");

        Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
            "RV32I CPU must sustain > 1M instr/sec on commodity hardware.");
    }

    [Test]
    public void Perf_LoadStoreBranchMix_MeetsFloorAndRecordsHistory()
    {
        TestBus bus = new TestBus(64 * 1024);
        CpuRiscV cpu = new CpuRiscV(bus, CpuLevel.RV32I_MAFD_None);
        cpu.Reset();

        // A counter in memory, a loop counter and a branch taken 7 times in 8:
        //   0x00  lw   x2, 0x100(x0)
        //   0x04  addi x2, x2, 1
        //   0x08  sw   x2, 0x100(x0)
        //   0x0C  addi x1, x1, 1
        //   0x10  andi x3, x1, 7
        //   0x14  bne  x3, x0, 0x00
        //   0x18  jal  x0, 0x00
        // Per 8 passes: 8 loads, 8 stores, 8 branches (7 taken), 1 jump, 24 ALU ops.
        uint[] program =
        {
            0x10002103u,   // lw   x2, 0x100(x0)
            0x00110113u,   // addi x2, x2, 1
            0x10202023u,   // sw   x2, 0x100(x0)
            0x00108093u,   // addi x1, x1, 1
            0x0070F193u,   // andi x3, x1, 7
            0xFE0196E3u,   // bne  x3, x0, -20
            0xFE9FF06Fu,   // jal  x0, -24
        };
        for (int i = 0; i < program.Length; i++) bus.WriteMemory32((uint)(i * 4), program[i]);

        // The program must do what the comment says before its speed means anything.
        for (int i = 0; i < 6 * 7 + 7; i++) cpu.ExecuteOne();   // 7 taken passes + 1 fall-through pass + the jal
        Assert.That(bus.ReadMemory32(0x100), Is.EqualTo(8u), "eight increments of the memory counter");
        Assert.That(cpu.Registers.State.PC, Is.EqualTo(0ul), "the jal went back to 0");

        string perfFolder = PerfRecorder.ResolvePerfFolder(
            Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..")));

        PerfRunOutcome outcome = PerfHarness.RunAndRecord(
            cpuPackage: CpuPackage,
            cpuLevel: CpuLevelName,
            benchmarkName: "LoadStoreBranchMix",
            perfFolder: perfFolder,
            executeOne: () => cpu.ExecuteOne(),
            instructionCount: InstructionCount);

        TestContext.Out.WriteLine($"RV32I mix perf: {outcome.Result.InstructionsPerSecond:N0} instr/sec ({outcome.Result.NanosecondsPerInstruction:F2} ns/instr)");

        Assert.That(outcome.Result.InstructionsPerSecond, Is.GreaterThan(AbsoluteFloor),
            "RV32I CPU must sustain > 1M instr/sec on commodity hardware.");
    }
}
