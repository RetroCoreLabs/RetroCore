//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The JIT's lockstep test: the same guest on two machines, one with the JIT off and one with it
/// on (threshold 1, so every decoded run goes through generated code), compared after every
/// slice of instructions.
/// </summary>
/// <remarks>
/// <para>
/// Both machines get the same fixed RTC time and the same <c>entropy</c> number, so nothing from
/// the host differs between them; with the JIT off on both they run the same instructions in the
/// same order. After each slice the test compares what the slice returned, the integer and float
/// registers, PC, the privilege, the stop mode, the instruction and cycle counts, the LR
/// reservation and a few CSRs. Every <see cref="FullCompareSlices"/> slices, and at the end, it
/// compares every CSR and the whole of RAM.
/// </para>
/// <para>
/// Agreement here is the regression net for the JIT, not proof it is right: the JIT-off machine is
/// the interpreter, which the arch tests check against the spec. The first difference names the
/// slice; run again to the slice before it and step to find the instruction.
/// </para>
/// </remarks>
[TestFixture]
[Explicit("Two machines in lockstep: the xv6 boot takes about 10 seconds, the desktop boot's first 2 billion instructions several minutes. Run by name: dotnet test --filter FullyQualifiedName~RiscVJitLockstepTests")]
public class RiscVJitLockstepTests
{
    private const int Slice = 10_000;
    private const int FullCompareSlices = 1_000;
    private const string Entropy = "--entropy=20261031";
    private const string RtcBase = "--rtc-base=2026-10-31T00:00:00Z";

    // The CSRs compared after every slice: the ones a block could get wrong without a register
    // showing it at once.
    private static readonly int[] s_sliceCsrs =
    {
        CSRFile.MSTATUS, CSRFile.MIE, CSRFile.MIP, CSRFile.MEPC, CSRFile.MCAUSE, CSRFile.SATP,
        CSRFile.MCYCLE, CSRFile.MINSTRET,
    };

    [Test]
    public void Xv6_Boot_SameWithTheJitOnAsOff()
    {
        string kernel = RiscV64Xv6Machine.KernelPath();
        string fileSystem = RiscV64Xv6Machine.FileSystemPath();
        Assert.That(File.Exists(kernel), Is.True, "image missing: " + kernel + " - run src/eng/scripts/riscv/build-guests.ps1 -Only xv6");
        Assert.That(File.Exists(fileSystem), Is.True, "image missing: " + fileSystem + " - run src/eng/scripts/riscv/build-guests.ps1 -Only xv6");
        Lockstep(new RiscV64Xv6Machine(), new RiscV64Xv6Machine(), 600_000_000);
    }

    /// <summary>
    /// The compare itself: a register changed on one hart, then a byte of RAM, is reported.
    /// </summary>
    [Test]
    public void Differences_ARegisterOrARamByteChangedOnOneMachine_IsReported()
    {
        RiscV64Xv6Machine off = new RiscV64Xv6Machine();
        RiscV64Xv6Machine on = new RiscV64Xv6Machine();
        // Without it each device tree in RAM carries its own rng-seed from the host.
        off.ConfigureFromArgs(new[] { Entropy });
        on.ConfigureFromArgs(new[] { Entropy });
        off.Run(Slice);
        on.Run(Slice);
        Assert.That(Differences(off, on, true), Is.Empty, "two machines that ran the same");

        on.RiscVCpu.State.X5 ^= 1;
        Assert.That(Differences(off, on, false), Does.Contain("x5: "));
        on.RiscVCpu.State.X5 ^= 1;

        ulong at = RiscVVirt.RamBase + 0x1234;
        on.Bus.WriteMemory((uint)at, (byte)(on.Bus.ReadMemory((uint)at) ^ 0x80));
        Assert.That(Differences(off, on, false), Is.Empty, "a slice compare does not look at RAM");
        Assert.That(Differences(off, on, true), Does.Contain($"RAM first differs at 0x{at:X}"));
    }

    [Test]
    public void DesktopBoot_FirstTwoBillionInstructions_SameWithTheJitOnAsOff()
    {
        string[] files = { RiscV64LinuxMachine.FirmwarePath(), RiscV64DebianDesktopMachine.KernelPath(), RiscV64DebianDesktopMachine.InitrdPath(), RiscV64DebianDesktopMachine.DiskPath() };
        for (int i = 0; i < files.Length; i++)
        {
            Assert.That(File.Exists(files[i]), Is.True, "image missing: " + files[i] + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian-desktop (and -Only opensbi)");
        }
        Lockstep(NewDesktop(), NewDesktop(), 2_000_000_000);
    }

    private static RiscV64DebianDesktopMachine NewDesktop()
    {
        RiscV64DebianDesktopMachine machine = new RiscV64DebianDesktopMachine(true);
        long initrdBytes = new FileInfo(RiscV64DebianDesktopMachine.InitrdPath()).Length;
        machine.SetBootArguments(RiscV64DebianDesktopMachine.BootArgs,
                                 RiscV64DebianMachine.InitrdAddress, RiscV64DebianMachine.InitrdAddress + (ulong)initrdBytes);
        return machine;
    }

    // Runs both machines slice by slice and fails at the first slice after which they differ.
    private static void Lockstep(RiscVVirt off, RiscVVirt on, long instructions)
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
        off.ConfigureFromArgs(new[] { Entropy, RtcBase });
        on.ConfigureFromArgs(new[] { Entropy, RtcBase });
        Assert.That(on.DeviceTree.SequenceEqual(off.DeviceTree), Is.True, "both machines boot with the same device tree");
        on.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
        on.RiscVCpu.JitThreshold = 1;

        long executed = 0;
        long slices = 0;
        while (executed < instructions && !off.PoweredOff)
        {
            long ranOff = off.Run(Slice);
            long ranOn = on.Run(Slice);
            slices++;
            string where = $"slice {slices}, after {executed} instructions";
            Assert.That(ranOn, Is.EqualTo(ranOff), $"{where}: the slice ran a different number of instructions");
            executed += ranOff;
            bool full = slices % FullCompareSlices == 0;
            string differences = Differences(off, on, full);
            Assert.That(differences, Is.Empty, $"{where} ({(full ? "full" : "registers")} compare): JIT off and JIT on differ:\n{differences}");
            Assert.That(on.PoweredOff, Is.EqualTo(off.PoweredOff), $"{where}: one machine powered off and the other did not");
        }
        string last = Differences(off, on, true);
        Assert.That(last, Is.Empty, $"at the end, after {executed} instructions: JIT off and JIT on differ:\n{last}");
        TestContext.Out.WriteLine($"{executed} instructions in {slices} slices, the same on both; JIT on: {on.RiscVCpu.JitBlocksMade} blocks made, {on.RiscVCpu.JitBlockCalls} calls, {on.RiscVCpu.JitSteps} instructions run in generated code");
        Assert.That(on.RiscVCpu.JitBlockCalls, Is.GreaterThan(0), "no generated block was called");
        Assert.That(on.RiscVCpu.JitSteps, Is.GreaterThan(0), "generated code ran no instruction, so nothing translated was compared");
    }

    // What differs between the two harts, one line each; empty when nothing does. With full, every
    // CSR and the whole of RAM as well.
    private static string Differences(RiscVVirt off, RiscVVirt on, bool full)
    {
        StringBuilder text = new StringBuilder();
        ref CpuStateRiscV a = ref off.RiscVCpu.State;
        ref CpuStateRiscV b = ref on.RiscVCpu.State;
        for (int i = 0; i < 32; i++)
        {
            Same(text, "x" + i, Unsafe.Add(ref a.X0, i), Unsafe.Add(ref b.X0, i));
            Same(text, "f" + i, Unsafe.Add(ref a.F0, i), Unsafe.Add(ref b.F0, i));
        }
        Same(text, "pc", a.PC, b.PC);
        Same(text, "privilege", a.PrivMode, b.PrivMode);
        Same(text, "stop mode", (ulong)a.stopMode, (ulong)b.stopMode);
        Same(text, "instructions", (ulong)a.TotalInstructionsExecuted, (ulong)b.TotalInstructionsExecuted);
        Same(text, "cycles", (ulong)off.RiscVCpu.TotalCycles, (ulong)on.RiscVCpu.TotalCycles);
        Same(text, "traps", a.TrapCount, b.TrapCount);
        Same(text, "reservation address", a.ReservationAddress, b.ReservationAddress);
        Same(text, "reservation size", a.ReservationSize, b.ReservationSize);
        if (!full)
        {
            for (int i = 0; i < s_sliceCsrs.Length; i++)
            {
                SameCsr(text, a.Csrs, b.Csrs, s_sliceCsrs[i]);
            }
            return text.ToString();
        }
        for (int csr = 0; csr < 4096; csr++)
        {
            SameCsr(text, a.Csrs, b.Csrs, csr);
        }
        ReadOnlySpan<byte> ramOff = off.Ram;
        ReadOnlySpan<byte> ramOn = on.Ram;
        if (!ramOff.SequenceEqual(ramOn))
        {
            int at = 0;
            while (ramOff[at] == ramOn[at]) at++;
            text.Append($"RAM first differs at 0x{RiscVVirt.RamBase + (ulong)at:X}: 0x{ramOff[at]:X2} off, 0x{ramOn[at]:X2} on\n");
        }
        return text.ToString();
    }

    private static void SameCsr(StringBuilder text, CSRFile a, CSRFile b, int csr)
    {
        bool hasA = a.TryRead(csr, out ulong valueA);
        bool hasB = b.TryRead(csr, out ulong valueB);
        if (hasA != hasB) text.Append($"csr 0x{csr:X3} exists on one hart only\n");
        else if (hasA) Same(text, $"csr 0x{csr:X3}", valueA, valueB);
    }

    private static void Same(StringBuilder text, string name, ulong off, ulong on)
    {
        if (off != on) text.Append($"{name}: 0x{off:X} off, 0x{on:X} on\n");
    }
}
