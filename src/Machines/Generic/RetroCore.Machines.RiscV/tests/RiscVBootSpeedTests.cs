//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// How fast the hart runs a real boot: the first instructions of the Debian desktop boot
/// (OpenSBI, the kernel, then systemd in S- and U-mode with paging and PMP on), and the Linux
/// image from reset to its login prompt.
/// </summary>
/// <remarks>
/// The guest does the same work for the same instruction count every run, so two runs of this
/// test compare two builds of the CPU. It prints the numbers; it asserts only that the boot ran.
/// </remarks>
[TestFixture]
[Explicit("Speed measurement on the desktop image, about a minute. Run by name: dotnet test --filter FullyQualifiedName~RiscVBootSpeedTests")]
public class RiscVBootSpeedTests
{
    private const long Instructions = 2_000_000_000;

    [Test]
    public void DesktopBoot_FirstTwoBillionInstructions_Speed()
    {
        Measure(false, false);
    }

    /// <summary>
    /// The same run with a debugger session attached and no breakpoint set, which is how the
    /// RetroCore app runs every machine.
    /// </summary>
    [Test]
    public void DesktopBoot_FirstTwoBillionInstructions_SpeedWithTheDebuggerAttached()
    {
        Measure(true, false);
    }

    /// <summary>
    /// The same run with the JIT on at its default threshold. Windows x64 only.
    /// </summary>
    [Test]
    public void DesktopBoot_FirstTwoBillionInstructions_SpeedWithTheJitOn()
    {
        Measure(false, true);
    }

    /// <summary>
    /// The JIT on with a debugger session attached and no breakpoint set: the app's own setup
    /// when the machine's jit option is on.
    /// </summary>
    [Test]
    public void DesktopBoot_FirstTwoBillionInstructions_SpeedWithTheDebuggerAttachedAndTheJitOn()
    {
        Measure(true, true);
    }

    /// <summary>
    /// The desktop boot for 40 billion instructions, well into the X server and XFCE, with a
    /// debugger session attached as the app runs it: the speed and the JIT's counts for each
    /// billion, so a slowdown that only a long run shows is seen, and where it starts.
    /// </summary>
    /// <param name="jit">
    /// True to run with the JIT on.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void DesktopBoot_FortyBillionInstructions_SpeedPerBillion(bool jit)
    {
        FortyBillion(jit, 0);
    }

    /// <summary>
    /// The 40-billion run with the JIT on and a block made once its start has been entered
    /// <paramref name="threshold"/> times, to compare thresholds on the same boot.
    /// </summary>
    /// <param name="threshold">The JIT threshold.</param>
    [TestCase(1000u)]
    [TestCase(200u)]
    [TestCase(50u)]
    [TestCase(10u)]
    public void DesktopBoot_FortyBillionInstructions_SpeedPerBillion_JitThreshold(uint threshold)
    {
        FortyBillion(true, threshold);
    }

    // threshold 0 keeps the hart's default.
    private static void FortyBillion(bool jit, uint threshold)
    {
        RiscV64DebianDesktopMachine machine = NewDesktop();
        using DapDebugSession session = new DapDebugSession();
        session.Attach(machine);
        if (jit) machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
        if (threshold != 0) machine.RiscVCpu.JitThreshold = threshold;

        const long Window = 1_000_000_000;
        long executed = 0;
        long mark = Window;
        long lastMade = 0, lastCalls = 0, lastSteps = 0, lastClears = 0, lastTakeovers = 0, lastChanged = 0, lastLookups = 0, lastRunSteps = 0, lastMode = 0, lastCode = 0, lastChains = 0;
        long[] lastD = new long[4];
        // The process's CPU time as well as the wall time: on a busy machine the wall time grows
        // with the other programs' load, the CPU time much less.
        TimeSpan cpuAtStart = Process.GetCurrentProcess().TotalProcessorTime;
        Stopwatch watch = Stopwatch.StartNew();
        Stopwatch window = Stopwatch.StartNew();
        while (executed < 40 * Window && !machine.PoweredOff)
        {
            executed += machine.Run(1_000_000);
            if (executed < mark) continue;
            mark += Window;
            CpuRiscV cpu = machine.RiscVCpu;
            double rate = Window / window.Elapsed.TotalSeconds / 1e6;
            long runSteps = cpu.GetDecodedRunStatistics(0).Steps;
            // Single steps, by why: the hart's state, code a run may not be used for, and each
            // device deadline due within a cycle (CLINT, UART, stimecmp, RTC).
            long modeSteps = cpu.BlockStepsForMode, codeSteps = cpu.BlockStepsForCode;
            long d0 = machine.DeadlineSteps(0), d1 = machine.DeadlineSteps(1), d2 = machine.DeadlineSteps(2), d3 = machine.DeadlineSteps(3);
            TestContext.Out.WriteLine($"{executed / Window,2} billion: single steps for state {modeSteps - lastMode}, for code {codeSteps - lastCode}, for a deadline: clint {d0 - lastD[0]} uart {d1 - lastD[1]} stimecmp {d2 - lastD[2]} rtc {d3 - lastD[3]}");
            lastMode = modeSteps;
            lastCode = codeSteps;
            lastD[0] = d0;
            lastD[1] = d1;
            lastD[2] = d2;
            lastD[3] = d3;
            TestContext.Out.WriteLine($"{executed / Window,2} billion: {rate,6:F1} million a second, guest time {machine.Clint.Mtime / RiscVVirt.ClockHz:F1} s, {100.0 * (runSteps - lastRunSteps) / Window:F1}% in decoded runs"
                + (jit ? $"; this billion: {cpu.JitBlocksMade - lastMade} blocks made, {cpu.JitBlockCalls - lastCalls} calls, {100.0 * (cpu.JitSteps - lastSteps) / Window:F1}% in generated code"
                       + $", {cpu.JitCodeClears - lastClears} code clears, {cpu.JitSlotTakeovers - lastTakeovers} slot takeovers, {cpu.JitBytesChanged - lastChanged} byte changes, {cpu.JitLookups - lastLookups} lookups"
                       + $", {cpu.JitChains - lastChains} chained entries, {(cpu.JitBlocksMade == 0 ? 0 : cpu.JitGuestBytesMade / cpu.JitBlocksMade)} guest bytes per block made so far" : ""));
            lastChains = cpu.JitChains;
            lastRunSteps = runSteps;
            lastLookups = cpu.JitLookups;
            lastClears = cpu.JitCodeClears;
            lastTakeovers = cpu.JitSlotTakeovers;
            lastChanged = cpu.JitBytesChanged;
            lastMade = cpu.JitBlocksMade;
            lastCalls = cpu.JitBlockCalls;
            lastSteps = cpu.JitSteps;
            window.Restart();
        }
        watch.Stop();
        TestContext.Out.WriteLine($"{executed} instructions in {watch.Elapsed.TotalSeconds:F1} s: {executed / watch.Elapsed.TotalSeconds / 1e6:F1} million per second; "
            + $"process CPU time {(Process.GetCurrentProcess().TotalProcessorTime - cpuAtStart).TotalSeconds:F1} s");
        if (jit) PrintLookupOutcomes(machine.RiscVCpu);
        PrintHottestRuns(machine, executed);
        Assert.That(executed, Is.GreaterThanOrEqualTo(40 * Window), "the boot stopped early");
    }

    /// <summary>
    /// The Debian desktop boot from reset to the serial console's login prompt: the wall time, to
    /// set against another emulator booting the same images with the same command line to the
    /// same prompt.
    /// </summary>
    /// <remarks>
    /// Measured 2026-11-01, Release, one run each: the JIT on 99.1 s without a debugger and 82.2 s
    /// with one, off 213.8 s and 190.6 s (about 18.1 billion instructions, 18.3 s of machine time).
    /// The two debugger cases differ by less than this host's run-to-run spread.
    /// </remarks>
    /// <param name="jit">
    /// True to run with the JIT on.
    /// </param>
    /// <param name="debuggerAttached">
    /// True to attach a debugger session with no breakpoint, as the app does with every machine.
    /// </param>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void DesktopBoot_ToTheSerialLoginPrompt_Speed(bool jit, bool debuggerAttached)
    {
        RiscV64DebianDesktopMachine machine = NewDesktop();
        using DapDebugSession session = new DapDebugSession();
        if (debuggerAttached) session.Attach(machine);
        if (jit) machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
        const string Prompt = "localhost login: ";
        // Machine time, as the desktop gate allows.
        ulong limit = 5000ul * (ulong)RiscVVirt.ClockHz;

        bool reached = false;
        Stopwatch watch = Stopwatch.StartNew();
        while (!reached && machine.Clint.Mtime < limit && !machine.PoweredOff)
        {
            machine.Run(1_000_000);
            reached = text.Length >= Prompt.Length && text.ToString(text.Length - Prompt.Length, Prompt.Length) == Prompt;
        }
        watch.Stop();

        long executed = machine.RiscVCpu.TotalInstructionsExecuted;
        TestContext.Out.WriteLine($"login prompt after {watch.Elapsed.TotalSeconds:F1} s wall time, guest time {machine.Clint.Mtime / RiscVVirt.ClockHz:F1} s, {executed} instructions ({executed / watch.Elapsed.TotalSeconds / 1e6:F1} million per second)");
        if (jit) TestContext.Out.WriteLine($"JIT: {machine.RiscVCpu.JitBlocksMade} blocks made, {machine.RiscVCpu.JitSteps} instructions run in generated code");
        Assert.That(reached, Is.True, "no login prompt within 5000 s of machine time:\n" + text.ToString(Math.Max(0, text.Length - 2000), Math.Min(2000, text.Length)));
    }

    /// <summary>
    /// The Linux image (OpenSBI, Linux, a BusyBox shell) from reset to its login prompt, with the
    /// JIT off and with it on at its default threshold, as the app runs it. The Linux gates run
    /// the JIT at threshold 1 instead, which says nothing about its speed. The JIT case is Windows
    /// x64 only.
    /// </summary>
    /// <param name="jit">
    /// True to run with the JIT on.
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void LinuxBoot_ToTheLoginPrompt_Speed(bool jit)
    {
        string firmware = RiscV64LinuxMachine.FirmwarePath();
        string kernel = RiscV64LinuxMachine.KernelPath();
        Assert.That(File.Exists(firmware), Is.True, "image missing: " + firmware + " - run src/eng/scripts/riscv/build-guests.ps1 -Only opensbi");
        Assert.That(File.Exists(kernel), Is.True, "image missing: " + kernel + " - run src/eng/scripts/riscv/build-guests.ps1 -Only linux");
        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        if (jit) machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
        const string Prompt = "retrocore login: ";

        bool reached = false;
        Stopwatch watch = Stopwatch.StartNew();
        // The same slices as the Linux gate's boot test, and the same 6000-slice limit.
        for (int slice = 0; slice < 6000 && !reached; slice++)
        {
            machine.Run(1_000_000);
            machine.Ethernet.Poll();
            reached = text.Length >= Prompt.Length && text.ToString(text.Length - Prompt.Length, Prompt.Length) == Prompt;
        }
        watch.Stop();

        long executed = machine.RiscVCpu.TotalInstructionsExecuted;
        double seconds = watch.Elapsed.TotalSeconds;
        TestContext.Out.WriteLine($"login prompt after {executed} instructions in {seconds:F1} s: {executed / seconds / 1e6:F1} million per second; guest time {machine.Clint.Mtime / RiscVVirt.ClockHz:F1} s");
        if (jit) TestContext.Out.WriteLine($"JIT: {machine.RiscVCpu.JitBlocksMade} blocks made, {machine.RiscVCpu.JitBlockCalls} calls to generated code, {machine.RiscVCpu.JitSteps} instructions run in generated code");
        Assert.That(reached, Is.True, "no login prompt within 6000 slices");
    }

    // The desktop machine on a scratch copy of its disk, with its boot arguments, as the speed
    // tests run it.
    internal static RiscV64DebianDesktopMachine NewDesktop()
    {
        string[] files = { RiscV64LinuxMachine.FirmwarePath(), RiscV64DebianDesktopMachine.KernelPath(), RiscV64DebianDesktopMachine.InitrdPath(), RiscV64DebianDesktopMachine.DiskPath() };
        for (int i = 0; i < files.Length; i++)
        {
            Assert.That(File.Exists(files[i]), Is.True, "image missing: " + files[i] + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian-desktop (and -Only opensbi)");
        }
        RiscV64DebianDesktopMachine machine = new RiscV64DebianDesktopMachine(true);
        long initrdBytes = new FileInfo(RiscV64DebianDesktopMachine.InitrdPath()).Length;
        machine.SetBootArguments(RiscV64DebianDesktopMachine.BootArgs,
                                 RiscV64DebianMachine.InitrdAddress, RiscV64DebianMachine.InitrdAddress + (ulong)initrdBytes);
        return machine;
    }

    private static void Measure(bool debuggerAttached, bool jit)
    {
        RiscV64DebianDesktopMachine machine = NewDesktop();
        using DapDebugSession session = new DapDebugSession();
        if (debuggerAttached) session.Attach(machine);
        if (jit) machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });

        long executed = 0;
        Stopwatch watch = Stopwatch.StartNew();
        while (executed < Instructions && !machine.PoweredOff)
        {
            executed += machine.Run(1_000_000);
        }
        watch.Stop();

        double seconds = watch.Elapsed.TotalSeconds;
        double guestSeconds = machine.Clint.Mtime / RiscVVirt.ClockHz;
        TestContext.Out.WriteLine($"{executed} instructions in {seconds:F1} s: {executed / seconds / 1e6:F1} million per second; guest time {guestSeconds:F1} s; decoded-run cache refilled {machine.RiscVCpu.DecodedRunRefills} times");
        if (jit) TestContext.Out.WriteLine($"JIT: {machine.RiscVCpu.JitBlocksMade} blocks made, {machine.RiscVCpu.JitBlockCalls} calls to generated code");
        PrintHottestRuns(machine, executed);
        Assert.That(executed, Is.GreaterThanOrEqualTo(Instructions), "the boot stopped early");
    }

    // What the JIT's lookups found: a block called, a block not hot yet, or a block that
    // translates nothing, by the major opcode of the instruction it starts at.
    private static void PrintLookupOutcomes(CpuRiscV cpu)
    {
        TestContext.Out.WriteLine($"returns from generated code with budget left (next block with code / without): at a load or store {cpu.JitReturns(1)} / {cpu.JitReturns(0)}, "
            + $"to the same page {cpu.JitReturns(3)} / {cpu.JitReturns(2)}, to another page {cpu.JitReturns(5)} / {cpu.JitReturns(4)}");
        TestContext.Out.WriteLine($"of the returns at a load or store, the page's table slot held: the page {cpu.JitMemoryExits(0)}, another page {cpu.JitMemoryExits(1)}, nothing {cpu.JitMemoryExits(2)}");
        long made = cpu.JitBlocksMade;
        if (made != 0)
        {
            double ms = cpu.JitMakeTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            TestContext.Out.WriteLine($"blocks made {made}: translating took {ms:F0} ms in all, {ms * 1000.0 / made:F1} us a block, "
                + $"{cpu.JitInstructionsMade / (double)made:F1} guest instructions and {cpu.JitCodeBytesMade / (double)made:F0} code bytes a block, "
                + $"{(cpu.JitInstructionsMade == 0 ? 0 : cpu.JitCodeBytesMade / (double)cpu.JitInstructionsMade):F1} code bytes a guest instruction, "
                + $"{(cpu.JitInstructionsMade == 0 ? 0 : cpu.JitHostInstructionsMade / (double)cpu.JitInstructionsMade):F1} host instructions a guest instruction; "
                + $"{100.0 * cpu.JitLayoutTicks / Math.Max(1, cpu.JitMakeTicks):F0}% of the time in the exits, encoding and layout, "
                + $"{(cpu.JitHostInstructionsMade == 0 ? 0 : cpu.JitMakeTicks * 1e9 / System.Diagnostics.Stopwatch.Frequency / cpu.JitHostInstructionsMade):F0} ns a host instruction");
        }
        long untranslated = 0;
        long[] counts = new long[128];
        int[] opcodes = new int[128];
        for (int i = 0; i < 128; i++)
        {
            counts[i] = -cpu.JitUntranslated(i);
            opcodes[i] = i;
            untranslated -= counts[i];
        }
        Array.Sort(counts, opcodes);
        TestContext.Out.WriteLine($"lookups {cpu.JitLookups}: generated code called {cpu.JitBlockCalls}, block not hot yet {cpu.JitLookupsNotHot}, block translates nothing {untranslated}");
        for (int k = 0; k < 12 && counts[k] != 0; k++)
        {
            TestContext.Out.WriteLine($"  starts at {MajorOpcodeName(opcodes[k]),-10} (0x{opcodes[k]:X2}): {-counts[k]}");
        }
        (long lostBlocks, long lostEntries) = cpu.JitCountsLost;
        TestContext.Out.WriteLine($"blocks without code that lost their entry count to another start in their set: {lostBlocks}, with {lostEntries} entries counted");
        // The SYSTEM instructions blocks start at, by funct3 and CSR number (funct12 for funct3 0).
        long[] system = new long[8 * 4096];
        int[] keys = new int[system.Length];
        for (int i = 0; i < system.Length; i++)
        {
            system[i] = -cpu.JitUntranslatedSystem(i);
            keys[i] = i;
        }
        Array.Sort(system, keys);
        string[] funct3 = { "funct3 0 (ECALL/EBREAK/xRET/WFI/SFENCE)", "CSRRW", "CSRRS", "CSRRC", "funct3 4", "CSRRWI", "CSRRSI", "CSRRCI" };
        for (int k = 0; k < 15 && system[k] != 0; k++)
        {
            TestContext.Out.WriteLine($"  SYSTEM {funct3[keys[k] >> 12]}, bits 31:20 = 0x{keys[k] & 0xFFF:X3}: {-system[k]}");
        }
    }

    // The base-ISA name of a major opcode (Vol I, "RV32/64G Instruction Set Listings").
    private static string MajorOpcodeName(int opcode) => opcode switch
    {
        0x03 => "LOAD",
        0x07 => "LOAD-FP",
        0x0F => "MISC-MEM",
        0x13 => "OP-IMM",
        0x17 => "AUIPC",
        0x1B => "OP-IMM-32",
        0x23 => "STORE",
        0x27 => "STORE-FP",
        0x2F => "AMO",
        0x33 => "OP",
        0x37 => "LUI",
        0x3B => "OP-32",
        0x43 => "MADD",
        0x47 => "MSUB",
        0x4B => "NMSUB",
        0x4F => "NMADD",
        0x53 => "OP-FP",
        0x57 => "OP-V",
        0x63 => "BRANCH",
        0x67 => "JALR",
        0x6F => "JAL",
        0x73 => "SYSTEM",
        _ => "other",
    };

    // How hot the decoded runs are, after a run of executed instructions.
    private static void PrintHottestRuns(RiscV64DebianDesktopMachine machine, long executed)
    {
        // How hot the decoded runs are, for the JIT plan: the cache's own counts, then the runs it
        // holds at the end by how often each was entered since it was decoded.
        DecodedRunStatistics all = machine.RiscVCpu.GetDecodedRunStatistics(0);
        TestContext.Out.WriteLine($"runs decoded {all.Decodes}, entered {all.Entries}, steps in runs {all.Steps} ({100.0 * all.Steps / executed:F1}% of all), held at the end {all.Held} (entered {all.HotEntries} times since they were decoded)");
        uint[] levels = { 1_000, 10_000, 100_000, 1_000_000 };
        for (int i = 0; i < levels.Length; i++)
        {
            DecodedRunStatistics hot = machine.RiscVCpu.GetDecodedRunStatistics(levels[i]);
            TestContext.Out.WriteLine($"  entered at least {levels[i]} times: {hot.Hot} runs, {hot.HotEntries} entries, at most {hot.HotSteps} steps");
        }
        // The hottest runs with their instructions, for picking a block to measure as generated code.
        DecodedRunInfo[] hottest = new DecodedRunInfo[8];
        int found = machine.RiscVCpu.GetHottestDecodedRuns(hottest);
        for (int i = 0; i < found; i++)
        {
            DecodedRunInfo run = hottest[i];
            TestContext.Out.WriteLine($"run {i + 1}: pa 0x{run.PhysicalAddress:X8}, entered {run.Entries} times ({100.0 * run.Entries / all.HotEntries:F1}% of entries held), {run.Instructions} instructions");
            uint at = run.PhysicalAddress;
            for (int k = 0; k < run.Instructions; k++)
            {
                uint word = machine.Bus.ReadMemory16(at);
                if ((word & 3u) == 3u) word |= (uint)machine.Bus.ReadMemory16(at + 2) << 16;
                TestContext.Out.WriteLine($"    {at:X8}  {word:X8}  {machine.RiscVCpu.Disassembler.DisassembleSingleInstruction(at, word)}");
                at += (word & 3u) == 3u ? 4u : 2u;
            }
        }
    }
}
