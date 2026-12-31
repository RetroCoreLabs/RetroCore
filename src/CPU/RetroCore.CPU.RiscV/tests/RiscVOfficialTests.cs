//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   riscv-tests (https://github.com/riscv-software-src/riscv-tests), commit 3df703cd52d5,
//   env/p/riscv_test.h: RVTEST_PASS / RVTEST_FAIL and the write_tohost loop.
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Abstractions.Paths;
using RetroCore.Common.Format;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The official riscv-tests <c>ui</c>, <c>um</c>, <c>uc</c>, <c>mi</c>, <c>si</c>, <c>uzba</c>,
/// <c>uzbb</c>, <c>uzbs</c> and <c>ua</c> suites for rv32 and rv64, one test per ELF and hart.
/// </summary>
/// <remarks>
/// <para>
/// Each ELF is loaded into RAM at its link address (0x80000000) and run from its entry point
/// until it writes the <c>tohost</c> word. The "p" environment writes 1 for a pass,
/// <c>(n shifted left 1) OR 1</c> when test case n fails, and <c>TESTNUM OR 1337</c> when a
/// trap it cannot handle arrives. Only 1 is a pass.
/// </para>
/// <para>
/// The ui, um and mi ELFs run twice, on IM and on IMC: with C a jump target need only be 2-byte
/// aligned, and ma_fetch and the misa checks take the other path. The uc ELFs need C, so they
/// run on IMC only, and the Zb ELFs run on IMC plus their own extension.
/// </para>
/// <para>
/// The "v" ELFs (<c>rv32ui-v-add</c> and so on) run the same test bodies in U-mode under a small
/// S-mode kernel with paging on: Sv32 on rv32, Sv39 on rv64. Every user page starts unmapped, so
/// each first touch is a page fault the kernel serves. They run on IMC plus S, and plus A for ua.
/// The kernel reports through tohost the same way, 1 for a pass.
/// </para>
/// <para>
/// Two sources:
///  - <c>tests/assets/riscv-tests</c>: a few ELFs committed with the code, so a fresh clone runs some.
///  - The RiscV media root (<c>Machines/RiscV/riscv-tests</c>), filled by <c>src/eng/scripts/riscv/build-guests.ps1</c>:
///    every rv32 and rv64 ui/um/uc/mi/si/uzba/uzbb/uzbs/ua ELF, and the ui/um/ua/uc "v" ELFs. When it is missing that is one failing test that says how to build it, never a skip.
/// </para>
/// </remarks>
[TestFixture]
public class RiscVOfficialTests
{
    private const ushort EmRiscV = 243;
    private const int MaxInstructions = 2_000_000;
    // Steps per RunAhead with the JIT on; tohost is read between them.
    private const int JitSlice = 1000;
    private const ulong MinRam = 0x100000;
    private const string BuildHint = "run src/eng/scripts/riscv/build-guests.ps1 to build the riscv-tests ELFs";

    // An rv32 suite runs on RV32IM, an rv64 suite on RV64IM, each with and without C.
    private static readonly string[] Suites = { "rv32ui-p-", "rv32um-p-", "rv32mi-p-", "rv64ui-p-", "rv64um-p-", "rv64mi-p-" };

    // Suites that need an extension, run once with C and that extension.
    private static readonly string[] ExtensionSuites =
    {
        "rv32uc-p-", "rv64uc-p-", "rv32uzba-p-", "rv64uzba-p-", "rv32uzbb-p-", "rv64uzbb-p-", "rv32uzbs-p-", "rv64uzbs-p-",
        "rv32ua-p-", "rv64ua-p-", "rv32si-p-", "rv64si-p-",
        "rv32ui-v-", "rv64ui-v-", "rv32um-v-", "rv64um-v-", "rv32ua-v-", "rv64ua-v-", "rv32uc-v-", "rv64uc-v-",
        "rv32uf-p-", "rv64uf-p-", "rv32ud-p-", "rv64ud-p-",
        "rv32uf-v-", "rv64uf-v-", "rv32ud-v-", "rv64ud-v-",
    };

    private static readonly IsaExtensions[] ExtensionSuiteFlags =
    {
        IsaExtensions.C, IsaExtensions.C, IsaExtensions.C | IsaExtensions.Zba, IsaExtensions.C | IsaExtensions.Zba,
        IsaExtensions.C | IsaExtensions.Zbb, IsaExtensions.C | IsaExtensions.Zbb, IsaExtensions.C | IsaExtensions.Zbs, IsaExtensions.C | IsaExtensions.Zbs,
        IsaExtensions.C | IsaExtensions.A, IsaExtensions.C | IsaExtensions.A,
        IsaExtensions.C | IsaExtensions.S, IsaExtensions.C | IsaExtensions.S,
        IsaExtensions.C | IsaExtensions.S, IsaExtensions.C | IsaExtensions.S, IsaExtensions.C | IsaExtensions.S, IsaExtensions.C | IsaExtensions.S,
        IsaExtensions.C | IsaExtensions.A | IsaExtensions.S, IsaExtensions.C | IsaExtensions.A | IsaExtensions.S,
        IsaExtensions.C | IsaExtensions.S, IsaExtensions.C | IsaExtensions.S,
        IsaExtensions.C | IsaExtensions.F, IsaExtensions.C | IsaExtensions.F,
        IsaExtensions.C | IsaExtensions.F | IsaExtensions.D, IsaExtensions.C | IsaExtensions.F | IsaExtensions.D,
        IsaExtensions.C | IsaExtensions.S | IsaExtensions.F, IsaExtensions.C | IsaExtensions.S | IsaExtensions.F,
        IsaExtensions.C | IsaExtensions.S | IsaExtensions.F | IsaExtensions.D, IsaExtensions.C | IsaExtensions.S | IsaExtensions.F | IsaExtensions.D,
    };

    /// <summary>
    /// The committed ELFs.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF.
    /// </param>
    /// <param name="extra">
    /// Extensions the hart has on top of the suite's IM preset.
    /// </param>
    [TestCaseSource(nameof(CommittedCases))]
    public void Committed(string file, IsaExtensions extra)
    {
        RunAndAssert(file, extra);
    }

    /// <summary>
    /// Every rv32 and rv64 ui/um/uc/mi ELF in the media root.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    /// <param name="extra">
    /// Extensions the hart has on top of the suite's IM preset.
    /// </param>
    [TestCaseSource(nameof(MediaRootCases))]
    public void MediaRoot(string file, IsaExtensions extra)
    {
        if (file.Length == 0)
            Assert.Fail($"no riscv-tests ELFs in {MediaFolder()}: {BuildHint}");
        RunAndAssert(file, extra);
    }

    /// <summary>
    /// Every ELF of <see cref="MediaRoot"/> again with the JIT on and a block made at the first
    /// entry of each start (threshold 1), run through <see cref="CpuRiscV.RunAhead"/>, so the
    /// test bodies run as generated code wherever the translator takes them. x86-64 Windows and Linux only.
    /// </summary>
    /// <param name="file">
    /// Full path of the ELF, or empty when the media root holds none.
    /// </param>
    /// <param name="extra">
    /// Extensions the hart has on top of the suite's IM preset.
    /// </param>
    [TestCaseSource(nameof(MediaRootCases))]
    public void MediaRootWithTheJit(string file, IsaExtensions extra)
    {
        if (file.Length == 0)
            Assert.Fail($"no riscv-tests ELFs in {MediaFolder()}: {BuildHint}");
        RunAndAssert(file, extra, true);
    }

    private static IEnumerable<TestCaseData> CommittedCases()
        => Cases(Path.Combine(AppContext.BaseDirectory, "assets", "riscv-tests"));

    private static IEnumerable<TestCaseData> MediaRootCases()
    {
        List<TestCaseData> cases = Cases(MediaFolder());
        if (cases.Count == 0)
            cases.Add(new TestCaseData("", IsaExtensions.None).SetArgDisplayNames("media-root-missing"));
        return cases;
    }

    private static string MediaFolder()
        => Path.Combine(RetroCorePaths.GetMachineHome("RiscV"), "riscv-tests");

    // The ELFs of the suites, by name. The build also writes .dump listings; those have an extension.
    private static List<TestCaseData> Cases(string folder)
    {
        List<TestCaseData> cases = new List<TestCaseData>();
        if (!Directory.Exists(folder)) return cases;
        string[] files = Directory.GetFiles(folder);
        Array.Sort(files, StringComparer.Ordinal);
        for (int i = 0; i < files.Length; i++)
        {
            string name = Path.GetFileName(files[i]);
            if (Path.HasExtension(name)) continue;
            for (int s = 0; s < Suites.Length; s++)
            {
                if (name.StartsWith(Suites[s], StringComparison.Ordinal))
                {
                    cases.Add(new TestCaseData(files[i], IsaExtensions.None).SetArgDisplayNames(name));
                    cases.Add(new TestCaseData(files[i], IsaExtensions.C).SetArgDisplayNames(name + "+C"));
                    break;
                }
            }
            for (int s = 0; s < ExtensionSuites.Length; s++)
            {
                if (name.StartsWith(ExtensionSuites[s], StringComparison.Ordinal))
                {
                    cases.Add(new TestCaseData(files[i], ExtensionSuiteFlags[s]).SetArgDisplayNames(name));
                    break;
                }
            }
        }
        return cases;
    }

    // jit: run through RunAhead with the JIT on, threshold 1, JitSlice steps at a time, and
    // check that some of it ran as generated code; otherwise one ExecuteOne at a time.
    private static void RunAndAssert(string file, IsaExtensions extra, bool jit = false)
    {
        ElfReader.ElfInfo elf = ElfReader.ParseFile(file);
        Assert.That(elf.Machine, Is.EqualTo(EmRiscV), "e_machine");
        bool rv64 = Path.GetFileName(file).StartsWith("rv64", StringComparison.Ordinal);
        if (rv64)
            Assert.That(elf.Is32Bit, Is.False, "an RV64 test is ELF64");
        else
            Assert.That(elf.Is32Bit, Is.True, "an RV32 test is ELF32");
        Assert.That(elf.TryGetSymbol("tohost", out ElfReader.Symbol tohost), Is.True, "the ELF has a tohost symbol");

        RetroCore.SystemBus.SystemBus bus = BuildBus(elf, out uint ramStart);
        CpuLevel level = rv64 ? CpuLevel.RV64IM : CpuLevel.RV32IM;
        IsaExtensions extensions = level.ToExtensions() | extra;
        CpuRiscV cpu = new CpuRiscV(bus, level.ToXlen(), extensions);
        cpu.Reset();
        cpu.State.PC = elf.EntryPoint;
        if (jit)
        {
            // Generated code reads and writes RAM straight in its array, as on the machines.
            cpu.DirectRam = bus.OpenDirectWindow(ramStart);
            cpu.Use(new CpuOptions { Jit = CpuJit.On });
            cpu.JitThreshold = 1;
        }
        // Only the low 32-bit word of tohost is read. The results are small numbers and RISC-V is
        // little-endian, so a 32-bit or a 64-bit store of one lands in that word.

        uint tohostAddr = (uint)tohost.Value;
        uint result = 0;
        int executed = 0;
        while (executed < MaxInstructions)
        {
            if (jit) executed += cpu.RunAhead(JitSlice);
            else
            {
                cpu.ExecuteOne();
                executed++;
            }
            result = bus.ReadMemory32(tohostAddr);
            if (result != 0) break;
        }

        string where = $"after {executed} instructions, pc=0x{cpu.State.PC:X8}, mcause=0x{cpu.State.Csrs.Mcause:X}, mepc=0x{cpu.State.Csrs.Mepc:X8}";
        Assert.That(result, Is.Not.EqualTo(0u), $"no write to tohost {where}");
        // An unhandled trap writes TESTNUM OR 1337, which can look like a failed case number.
        string meaning = (result & 1337u) == 1337u
            ? $"an unhandled trap (TESTNUM OR 1337), or failed test case {result >> 1}"
            : $"failed test case {result >> 1}";
        Assert.That(result, Is.EqualTo(1u), $"tohost=0x{result:X}: {meaning} {where}");
        // A "v" test must have run with paging on: its kernel writes satp before the first
        // user instruction and never clears it.
        if (Path.GetFileName(file).Contains("-v-", StringComparison.Ordinal))
            Assert.That(cpu.State.Csrs.PagingMode, Is.Not.EqualTo((byte)0), "satp selects a paging mode at the end of a v test");
        if (jit)
            Assert.That(cpu.JitSteps, Is.GreaterThan(0L), $"no instruction ran as generated code {where}");
    }

    // RAM over every PT_LOAD segment, rounded out to 64 KiB and at least 1 MiB, with the file bytes
    // placed and BSS zero. The "v" environment hands out user pages from RAM past its own image,
    // up to 2 x 64 pages of 4 KiB above the link address, so the image alone is not enough.
    private static RetroCore.SystemBus.SystemBus BuildBus(ElfReader.ElfInfo elf, out uint ramStart)
    {
        ulong lo = ulong.MaxValue, hi = 0;
        for (int i = 0; i < elf.LoadSegments.Count; i++)
        {
            ElfReader.LoadSegment seg = elf.LoadSegments[i];
            if (seg.PhysicalAddress < lo) lo = seg.PhysicalAddress;
            if (seg.PhysicalAddress + seg.MemorySize > hi) hi = seg.PhysicalAddress + seg.MemorySize;
        }
        lo &= ~0xFFFFul;
        hi = (hi + 0xFFFF) & ~0xFFFFul;
        if (hi < lo + MinRam) hi = lo + MinRam;
        ramStart = (uint)lo;

        RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.MachineBuilder()
            .Memory().Ram((uint)lo, (uint)(hi - 1), "test RAM")
            .Build();

        for (int i = 0; i < elf.LoadSegments.Count; i++)
        {
            ElfReader.LoadSegment seg = elf.LoadSegments[i];
            uint addr = (uint)seg.PhysicalAddress;
            for (int b = 0; b < seg.Bytes.Length; b++)
                bus.WriteMemory(addr + (uint)b, seg.Bytes[b]);
            for (ulong b = (ulong)seg.Bytes.Length; b < seg.MemorySize; b++)
                bus.WriteMemory(addr + (uint)b, 0);
        }
        return bus;
    }
}
