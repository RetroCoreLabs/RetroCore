//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gates for plan Phase 3: xv6-riscv boots to its shell and runs programs from its file system.
/// </summary>
/// <remarks>
/// The expected text is QEMU 11's, from the same kernel and fs.img (xv6-riscv commit e93dabe,
/// built by build-guests.ps1 -Only xv6): the Makefile's own QEMUOPTS,
/// qemu-system-riscv64 -machine virt -bios none -kernel kernel -m 128M -smp 1 -nographic
/// -global virtio-mmio.force-legacy=false, with fs.img on virtio-blk in the first slot.
/// </remarks>
[TestFixture(false)]
[TestFixture(true)]
[Explicit("Each test boots xv6: the boot tests take 5 to 10 seconds apiece, usertests about 16 minutes from a Release build (2026-10-31). Run by name: dotnet test --filter FullyQualifiedName~RiscVXv6Tests")]
public class RiscVXv6Tests
{
    // Slices of one million instructions for a boot: kinit alone fills the 128 MiB one byte at
    // a time, about 400 million instructions, before the banner's second line.
    private const int BootSlices = 3000;

    private const string BootExpected =
        "\n" +
        "xv6 kernel is booting\n" +
        "\n" +
        "init: starting sh\n" +
        "$ ";

    private const string LsExpected =
        "ls\n" +
        ".              1 1 1024\n" +
        "..             1 1 1024\n" +
        "README         2 2 2441\n" +
        "cat            2 3 35952\n" +
        "echo           2 4 34824\n" +
        "forktest       2 5 16816\n" +
        "grep           2 6 39272\n" +
        "init           2 7 35264\n" +
        "kill           2 8 34808\n" +
        "ln             2 9 34640\n" +
        "ls             2 10 37848\n" +
        "mkdir          2 11 34896\n" +
        "rm             2 12 34888\n" +
        "sh             2 13 57352\n" +
        "stressfs       2 14 35608\n" +
        "usertests      2 15 201504\n" +
        "grind          2 16 50824\n" +
        "wc             2 17 36928\n" +
        "zombie         2 18 34272\n" +
        "logstress      2 19 36648\n" +
        "forphan        2 20 35584\n" +
        "dorphan        2 21 35064\n" +
        "sync           2 22 34376\n" +
        "console        3 23 0\n" +
        "$ ";

    private readonly bool _jit;

    /// <summary>
    /// Creates the fixture; every test runs twice, with the JIT off and with it on.
    /// </summary>
    /// <param name="jit">
    /// True to run with the JIT on and a block made at the first entry of its start (threshold 1),
    /// so every decoded run goes through generated code. x86-64 Windows and Linux only.
    /// </param>
    public RiscVXv6Tests(bool jit)
    {
        _jit = jit;
    }

    [Test]
    public void Xv6_BootsToTheShell_AndListsItsFileSystem()
    {
        RiscV64Xv6Machine machine = NewMachine();
        StringBuilder text = Capture(machine);

        Assert.That(RunUntil(machine, text, BootExpected, BootSlices), Is.True, "boot text so far:\n" + text + "\n" + Hart(machine));
        Assert.That(text.ToString(), Is.EqualTo(BootExpected));

        text.Clear();
        Type(machine, "ls\n");
        Assert.That(RunUntil(machine, text, LsExpected, 200), Is.True, "ls text so far:\n" + text);
        Assert.That(text.ToString(), Is.EqualTo(LsExpected));

        text.Clear();
        Type(machine, "echo hi\n");
        Assert.That(RunUntil(machine, text, "echo hi\nhi\n$ ", 100), Is.True, "echo text so far:\n" + text);
        if (_jit)
            Assert.That(machine.RiscVCpu.JitBlockCalls, Is.GreaterThan(0), "no generated block was called");
    }

    [Test]
    public void Xv6_WritesToItsDisk_InTheCopyOnly()
    {
        RiscV64Xv6Machine machine = NewMachine();
        StringBuilder text = Capture(machine);
        Assert.That(RunUntil(machine, text, BootExpected, BootSlices), Is.True, "boot text so far:\n" + text);

        text.Clear();
        Type(machine, "echo retrocore > note\n");
        Assert.That(RunUntil(machine, text, "echo retrocore > note\n$ ", 200), Is.True, text.ToString());
        text.Clear();
        Type(machine, "cat note\n");
        Assert.That(RunUntil(machine, text, "cat note\nretrocore\n$ ", 200), Is.True, text.ToString());

        // A fresh machine mounts the image from the media root again: the file is not there.
        RiscV64Xv6Machine second = NewMachine();
        StringBuilder secondText = Capture(second);
        Assert.That(RunUntil(second, secondText, BootExpected, BootSlices), Is.True);
        secondText.Clear();
        Type(second, "cat note\n");
        Assert.That(RunUntil(second, secondText, "cat note\ncat: cannot open note\n$ ", 200), Is.True, secondText.ToString());
    }

    /// <summary>
    /// The whole of xv6's own test program, on the fs.img copy.
    /// </summary>
    /// <remarks>
    /// QEMU 11 with the same kernel, fs.img and options prints "ALL TESTS PASSED" after 353
    /// seconds on one hart (2026-10-29). Several tests make user faults on purpose, so the text
    /// carries "usertrap(): unexpected scause" lines on QEMU too; the verdict is xv6's own last
    /// line, not the text in between, whose pids and order depend on timer timing. This machine
    /// prints ALL TESTS PASSED after 47 m 35 s from a Release build (2026-10-29).
    /// </remarks>
    [Test]
    public void Xv6_UserTests_AllPass()
    {
        RiscV64Xv6Machine machine = NewMachine();
        StringBuilder text = Capture(machine);
        Assert.That(RunUntil(machine, text, BootExpected, BootSlices), Is.True, "boot text so far:\n" + text);

        text.Clear();
        Type(machine, "usertests\n");
        string log = Path.Combine(TestContext.CurrentContext.WorkDirectory, "xv6-usertests-console.txt");
        string verdict = "";
        // A ceiling of 500 billion instructions; xv6 ends either way with its own verdict line.
        for (int slice = 0; slice < 500_000 && verdict.Length == 0; slice++)
        {
            machine.Run(1_000_000);
            string so = text.ToString();
            // The console so far, every billion instructions, so a long run can be watched.
            if (slice % 1000 == 999) File.WriteAllText(log, so);
            if (so.EndsWith("ALL TESTS PASSED\n$ ", System.StringComparison.Ordinal)) verdict = "passed";
            else if (so.Contains("SOME TESTS FAILED", System.StringComparison.Ordinal)) verdict = "failed";
        }
        File.WriteAllText(log, text.ToString());
        TestContext.Out.WriteLine("console saved to " + log);
        Assert.That(verdict, Is.EqualTo("passed"), "usertests text so far (end):\n" + Tail(text.ToString(), 4000) + "\n" + Hart(machine));
    }

    private static string Tail(string text, int length)
    {
        return text.Length <= length ? text : text.Substring(text.Length - length);
    }

    private RiscV64Xv6Machine NewMachine()
    {
        string kernel = RiscV64Xv6Machine.KernelPath();
        string fileSystem = RiscV64Xv6Machine.FileSystemPath();
        Assert.That(File.Exists(kernel), Is.True, "image missing: " + kernel + " - run src/eng/scripts/riscv/build-guests.ps1 -Only xv6");
        Assert.That(File.Exists(fileSystem), Is.True, "image missing: " + fileSystem + " - run src/eng/scripts/riscv/build-guests.ps1 -Only xv6");
        RiscV64Xv6Machine machine = new RiscV64Xv6Machine();
        if (_jit)
        {
            machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
            machine.RiscVCpu.JitThreshold = 1;
        }
        return machine;
    }

    private static StringBuilder Capture(RiscVVirt machine)
    {
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
        return text;
    }

    private static void Type(RiscVVirt machine, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(machine.PrimaryConsole.TryWriteByte(bytes[i]), Is.True, "console took byte " + i);
        }
    }

    // Where the hart is, for a failure message.
    private static string Hart(RiscVVirt machine)
    {
        RetroCore.CPU.RiscV.CpuStateRiscV s = machine.RiscVCpu.State;
        return "pc=" + s.PC.ToString("X") + " priv=" + s.PrivMode + " stop=" + s.stopMode +
               " minstret=" + s.Csrs.Minstret + " mcycle=" + s.Csrs.Mcycle +
               " mcause=" + s.Csrs.Mcause.ToString("X") + " mepc=" + s.Csrs.Mepc.ToString("X") + " mtval=" + s.Csrs.Mtval.ToString("X") +
               " scause=" + s.Csrs.Scause.ToString("X") + " sepc=" + s.Csrs.Sepc.ToString("X") + " stval=" + s.Csrs.Stval.ToString("X") +
               " satp=" + s.Csrs.Satp.ToString("X") + " mstatus=" + s.Csrs.Read(0x300).ToString("X") +
               " mip=" + s.Csrs.Read(0x344).ToString("X") + " mie=" + s.Csrs.Read(0x304).ToString("X") +
               " mideleg=" + s.Csrs.Read(0x303).ToString("X") + " mtime=" + machine.Clint.Mtime +
               " ra=" + s.X1.ToString("X") + " sp=" + s.X2.ToString("X") +
               " vda.status=" + machine.VirtioSlot(0).Status.ToString("X") +
               " vda.isr=" + machine.VirtioSlot(0).InterruptStatus.ToString("X") +
               " vda.line=" + machine.VirtioSlot(0).IsInterruptAsserted +
               " plic.s=" + machine.Plic.IsAsserted(1) + " plic.m=" + machine.Plic.IsAsserted(0) +
               " uart.iir=" + machine.Uart.PeekByte(RiscVVirt.UartBase + 2).ToString("X");
    }

    // Runs one million instructions at a time until the text ends with what is expected.
    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, int slices)
    {
        for (int slice = 0; slice < slices; slice++)
        {
            machine.Run(1_000_000);
            if (text.ToString().EndsWith(expected, System.StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
