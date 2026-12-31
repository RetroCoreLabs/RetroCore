//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   riscv-arch-test (https://github.com/riscv/riscv-arch-test), branch act4, README "Running
//   Tests": each ELF checks itself against the Sail reference model's results, prints
//   "RVCP-SUMMARY: TEST PASSED" or "FAILED" and ends through RVMODEL_HALT_PASS / _FAIL.
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.Abstractions.Paths;
using RetroCore.Common.Format;
using RetroCore.CPU.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The official RISC-V architecture tests (riscv-arch-test, ACT4 framework), one test per ELF,
/// on the virt machine with the Debian hart plus Sstc: every ELF in the set.
/// </summary>
/// <remarks>
/// <para>
/// The ELFs are built for this hart by <c>src/eng/scripts/riscv/build-guests.ps1 -Only archtest</c>
/// from the config in <c>src/eng/scripts/riscv/arch-test/retrocore-rv64gc</c>, which states what the
/// hart implements; the Sail model works out every expected value from that config.
/// </para>
/// <para>
/// Each ELF ends by writing <c>tohost</c>: 1 for a pass, 3 for a fail (the config's
/// <c>rvmodel_macros.h</c>). It also prints its verdict and, on a failure, the mismatch on the UART.
/// </para>
/// <para>
/// Each ELF runs on a machine of its own, so the ELFs run in parallel, one per core.
/// <see cref="RiscVArchQuickTests"/> is the short set to run after each change; this one is for
/// before a commit.
/// </para>
/// </remarks>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Explicit("Needs the arch-test ELFs in the media root; runs every ELF, minutes in all. Run by name: dotnet test --filter FullyQualifiedName~RiscVArchTests")]
public class RiscVArchTests : RiscVArchTestRunner
{
    /// <summary>
    /// Runs one arch-test ELF and checks that it passes.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    [TestCaseSource(nameof(AllCases))]
    public void ArchTest(string file)
    {
        RunElf(file);
    }

    private static IEnumerable<TestCaseData> AllCases() => Cases(false);
}

/// <summary>
/// The short set of the architecture tests: the first ELF, by name, of each extension's folder
/// (36 of the 918). For after each change; <see cref="RiscVArchTests"/> runs the
/// whole set.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Explicit("Needs the arch-test ELFs in the media root; about a minute. Run by name: dotnet test --filter FullyQualifiedName~RiscVArchQuickTests")]
public class RiscVArchQuickTests : RiscVArchTestRunner
{
    /// <summary>
    /// Runs one arch-test ELF and checks that it passes.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    [TestCaseSource(nameof(QuickCases))]
    public void ArchTest(string file)
    {
        RunElf(file);
    }

    private static IEnumerable<TestCaseData> QuickCases() => Cases(true);
}

/// <summary>
/// Every architecture test with the JIT on and a block made at the first entry of its start
/// (threshold 1), so every decoded run goes through generated code. Windows x64 only.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Explicit("Needs the arch-test ELFs in the media root; runs every ELF, minutes in all. Run by name: dotnet test --filter FullyQualifiedName~RiscVArchJitTests")]
public class RiscVArchJitTests : RiscVArchTestRunner
{
    /// <summary>
    /// Runs one arch-test ELF with the JIT on and checks that it passes.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    [TestCaseSource(nameof(AllCases))]
    public void ArchTest(string file)
    {
        RunElf(file);
    }

    /// <inheritdoc/>
    protected override bool Jit => true;

    private static IEnumerable<TestCaseData> AllCases() => Cases(false);
}

/// <summary>
/// The short set of the architecture tests (see <see cref="RiscVArchQuickTests"/>) with the JIT
/// on, threshold 1. Windows x64 only.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Explicit("Needs the arch-test ELFs in the media root; about a minute. Run by name: dotnet test --filter FullyQualifiedName~RiscVArchJitQuickTests")]
public class RiscVArchJitQuickTests : RiscVArchTestRunner
{
    /// <summary>
    /// Runs one arch-test ELF with the JIT on and checks that it passes.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    [TestCaseSource(nameof(QuickCases))]
    public void ArchTest(string file)
    {
        RunElf(file);
    }

    /// <inheritdoc/>
    protected override bool Jit => true;

    private static IEnumerable<TestCaseData> QuickCases() => Cases(true);
}

/// <summary>
/// Runs one arch-test ELF on its own virt machine; shared by <see cref="RiscVArchTests"/>,
/// <see cref="RiscVArchQuickTests"/> and their JIT-on copies.
/// </summary>
public abstract class RiscVArchTestRunner
{
    private const string Config = "retrocore-rv64gc";
    private const long MaxInstructions = 200_000_000;
    private const int Slice = 100_000;
    private const uint RamBytes = 64u * 1024 * 1024;
    private const string BuildHint = "run src/eng/scripts/riscv/build-guests.ps1 -Only archtest to build the arch-test ELFs";

    /// <summary>
    /// The hart under test: the Debian machine's, with Sstc.
    /// </summary>
    public const IsaExtensions Extensions = RiscV64DebianMachine.Extensions | IsaExtensions.Sstc;

    /// <summary>
    /// True to run the ELF with the JIT on and a block made at the first entry (threshold 1).
    /// </summary>
    protected virtual bool Jit => false;

    /// <summary>
    /// The ELFs to run, sorted by path: all of them, or the first of each folder.
    /// </summary>
    /// <param name="firstOfEachFolder">True for the short set.</param>
    /// <returns>One case per ELF, or one empty case when the media root holds none.</returns>
    protected static IEnumerable<TestCaseData> Cases(bool firstOfEachFolder)
    {
        List<TestCaseData> cases = new List<TestCaseData>();
        string folder = Folder();
        if (Directory.Exists(folder))
        {
            string[] files = Directory.GetFiles(folder, "*.elf", SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            string lastFolder = "";
            for (int i = 0; i < files.Length; i++)
            {
                string from = Path.GetDirectoryName(files[i]) ?? "";
                if (firstOfEachFolder && from == lastFolder) continue;
                lastFolder = from;
                string name = Path.GetRelativePath(folder, files[i]).Replace('\\', '/');
                cases.Add(new TestCaseData(files[i]).SetArgDisplayNames(name));
            }
        }
        if (cases.Count == 0)
            cases.Add(new TestCaseData("").SetArgDisplayNames("media-root-missing"));
        return cases;
    }

    /// <summary>
    /// Runs one ELF to its <c>tohost</c> write and checks that it reports a pass.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    protected void RunElf(string file)
    {
        if (file.Length == 0)
            Assert.Fail($"no arch-test ELFs in {Folder()}: {BuildHint}");

        ElfReader.ElfInfo elf = ElfReader.ParseFile(file);
        Assert.That(elf.TryGetSymbol("tohost", out ElfReader.Symbol tohost), Is.True, "the ELF has a tohost symbol");

        ArchVirt machine = new ArchVirt();
        if (Jit)
        {
            machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
            machine.RiscVCpu.JitThreshold = 1;
        }
        StringBuilder uart = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => uart.Append((char)b);
        Assert.That(machine.TryLoadFile(file), Is.True, file);

        uint address = (uint)tohost.Value;
        uint result = 0;
        long executed = 0;
        while (executed < MaxInstructions)
        {
            executed += machine.Run(Slice);
            result = machine.Bus.ReadMemory32(address);
            if (result != 0) break;
        }

        CpuStateRiscV s = machine.RiscVCpu.State;
        string where = $"after {executed} instructions, pc=0x{s.PC:X}, mcause=0x{s.Csrs.Mcause:X}, mepc=0x{s.Csrs.Mepc:X}, mtval=0x{s.Csrs.Mtval:X}\nUART:\n{uart}";
        Assert.That(result, Is.Not.EqualTo(0u), $"no write to tohost {where}");
        Assert.That(result, Is.EqualTo(1u), $"tohost={result} (1 = pass, 3 = fail) {where}");
        if (Jit)
            Assert.That(machine.RiscVCpu.JitBlockCalls, Is.GreaterThan(0), $"no generated block was called {where}");
    }

    private static string Folder()
        => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), "riscv-arch-test", Config);

    // The virt machine with the hart under test and 64 MiB of RAM, as link.ld and sail.json say.
    private sealed class ArchVirt : RiscVVirt
    {
        public ArchVirt()
            : base(Xlen.Rv64, Extensions, RamBytes)
        {
        }
    }
}
